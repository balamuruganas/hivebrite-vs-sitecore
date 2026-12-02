using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Aha.Feature.Event.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sitecore.Diagnostics;

namespace Aha.Feature.Event.Services
{
    public interface IHivebriteTokenClient
    {
        /// <summary>
        /// Returns a valid bearer token. A cached token is reused until shortly before it expires,
        /// then renewed (refresh_token grant if Hivebrite returned one, otherwise password grant).
        /// </summary>
        Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default(CancellationToken));

        /// <summary>Synchronous wrapper for pipelines, agents and SPE scripts.</summary>
        string GetAccessToken(bool forceRefresh = false);

        /// <summary>Drops the cached token, e.g. after an API call returned 401.</summary>
        void Invalidate();
    }

    /// <summary>
    /// Exchanges the Hivebrite admin credentials from the "Hivebrite Client Settings" item for a
    /// bearer access token using the OAuth2 "password" grant:
    ///
    ///   POST {TokenUrl}   (application/x-www-form-urlencoded)
    ///     grant_type=password &amp; client_id &amp; client_secret &amp; scope &amp; admin_email &amp; password
    ///
    /// Renewal ("update") uses grant_type=refresh_token when a refresh token is available and falls
    /// back to the password grant if that fails.
    ///
    /// Transient failures (network errors, timeouts, 408, 429, 5xx) are retried MaxRetries times,
    /// waiting DelayMilliseconds * attempt (or Retry-After when sent). 400/401/403 are not retried.
    ///
    /// Register as a singleton – the token cache lives on the instance.
    /// </summary>
    public class HivebriteTokenClient : IHivebriteTokenClient
    {
        /// <summary>Renew this long before the token actually expires.</summary>
        private static readonly TimeSpan ExpirySkew = TimeSpan.FromSeconds(60);

        /// <summary>Lifetime assumed when the response has no expires_in.</summary>
        private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(15);

        // One HttpClient per AppDomain avoids socket exhaustion.
        private static readonly HttpClient Http = CreateHttpClient();

        private readonly IHivebriteSettingsProvider _settingsProvider;
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        private volatile CachedToken _cached;

        public HivebriteTokenClient(IHivebriteSettingsProvider settingsProvider)
        {
            _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
        }

        public string GetAccessToken(bool forceRefresh = false) =>
            // Task.Run avoids deadlocking on the ASP.NET synchronization context.
            Task.Run(() => GetAccessTokenAsync(forceRefresh)).GetAwaiter().GetResult();

        public void Invalidate() => _cached = null;

        public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default(CancellationToken))
        {
            var settings = _settingsProvider.GetSettings();
            var missing = settings.GetMissingFields();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"[Hivebrite] Settings item '{Templates.HivebriteSettings.ItemPath}' is missing: {string.Join(", ", missing)}.");

            var fingerprint = settings.GetCredentialFingerprint();

            var cached = _cached;
            if (!forceRefresh && IsUsable(cached, fingerprint)) return cached.AccessToken;

            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Another caller may have renewed the token while we waited.
                cached = _cached;
                if (!forceRefresh && IsUsable(cached, fingerprint)) return cached.AccessToken;

                CachedToken token = null;

                // "Update": renew with the refresh token when we have one for the same credentials.
                if (cached != null && cached.Fingerprint == fingerprint && !string.IsNullOrEmpty(cached.RefreshToken))
                {
                    try
                    {
                        token = await RequestTokenAsync(settings, RefreshForm(settings, cached.RefreshToken), "refresh_token", ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
                    {
                        Log.Warn($"[Hivebrite] Refresh token grant failed, falling back to password grant: {ex.Message}", this);
                    }
                }

                // "Create": password grant.
                if (token == null)
                    token = await RequestTokenAsync(settings, PasswordForm(settings), "password", ct).ConfigureAwait(false);

                token.Fingerprint = fingerprint;
                _cached = token;
                return token.AccessToken;
            }
            finally
            {
                _lock.Release();
            }
        }

        #region Request

        private static Dictionary<string, string> PasswordForm(HivebriteSettings s) => new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = s.ClientId,
            ["client_secret"] = s.ClientSecret,
            ["scope"] = s.Scope,
            ["admin_email"] = s.AdminEmail,
            ["password"] = s.Password,
        };

        private static Dictionary<string, string> RefreshForm(HivebriteSettings s, string refreshToken) => new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = s.ClientId,
            ["client_secret"] = s.ClientSecret,
            ["refresh_token"] = refreshToken,
        };

        private async Task<CachedToken> RequestTokenAsync(
            HivebriteSettings settings, Dictionary<string, string> form, string grant, CancellationToken ct)
        {
            var url = settings.ResolveTokenUrl();
            var attempts = settings.MaxRetries + 1;

            for (var attempt = 1; ; attempt++)
            {
                TimeSpan? retryAfter = null;
                Exception failure;

                try
                {
                    // FormUrlEncodedContent URL-encodes every value, like curl --data-urlencode.
                    using (var content = new FormUrlEncodedContent(form))
                    using (var response = await Http.PostAsync(url, content, ct).ConfigureAwait(false))
                    {
                        var body = response.Content == null
                            ? string.Empty
                            : await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        if (response.IsSuccessStatusCode)
                        {
                            var token = Parse(body);
                            Log.Info($"[Hivebrite] Access token obtained ({grant} grant, expires {token.ExpiresUtc:u}).", this);
                            return token;
                        }

                        // Never log the request (it contains the password) – only a truncated response.
                        var message = $"[Hivebrite] Token request failed ({(int)response.StatusCode} {response.ReasonPhrase}): {Truncate(body, 500)}";
                        if (!IsTransient(response.StatusCode))
                            throw new HivebriteTokenException(message, response.StatusCode);

                        failure = new HivebriteTokenException(message, response.StatusCode);
                        retryAfter = response.Headers.RetryAfter?.Delta;
                    }
                }
                catch (HttpRequestException ex)
                {
                    failure = ex;
                }
                catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    failure = new TimeoutException($"[Hivebrite] Token request timed out after {Http.Timeout.TotalSeconds:0}s.", ex);
                }

                if (attempt >= attempts)
                    throw failure is HivebriteTokenException
                        ? failure
                        : new HivebriteTokenException($"[Hivebrite] Token request failed after {attempt} attempt(s): {failure.Message}", failure);

                var delay = retryAfter ?? TimeSpan.FromMilliseconds((double)settings.DelayMilliseconds * attempt);
                Log.Warn($"[Hivebrite] Token request attempt {attempt}/{attempts} failed ({failure.Message}). Retrying in {delay.TotalMilliseconds:0} ms.", this);
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }

        private static CachedToken Parse(string body)
        {
            JObject json;
            try
            {
                json = JObject.Parse(body);
            }
            catch (JsonException ex)
            {
                throw new HivebriteTokenException($"[Hivebrite] Could not parse token response as JSON: {ex.Message}");
            }

            var accessToken = (string)json["access_token"];
            if (string.IsNullOrWhiteSpace(accessToken))
                throw new HivebriteTokenException("[Hivebrite] Token response did not contain an 'access_token' field.");

            var lifetime = DefaultLifetime;
            var expiresIn = json["expires_in"];
            if (expiresIn != null && expiresIn.Type != JTokenType.Null)
            {
                double seconds;
                if (double.TryParse(expiresIn.ToString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out seconds) && seconds > 0)
                    lifetime = TimeSpan.FromSeconds(seconds);
            }

            return new CachedToken
            {
                AccessToken = accessToken,
                RefreshToken = (string)json["refresh_token"],
                ExpiresUtc = DateTime.UtcNow + lifetime,
            };
        }

        #endregion

        #region Helpers

        private static bool IsUsable(CachedToken token, string fingerprint) =>
            token != null && token.Fingerprint == fingerprint && DateTime.UtcNow < token.ExpiresUtc - ExpirySkew;

        private static bool IsTransient(HttpStatusCode status) =>
            status == HttpStatusCode.RequestTimeout || (int)status == 429 || (int)status >= 500;

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "...(truncated)";

        private static HttpClient CreateHttpClient()
        {
            // .NET Framework may still default to TLS 1.0/1.1 depending on machine config.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        }

        private sealed class CachedToken
        {
            public string AccessToken { get; set; }
            public string RefreshToken { get; set; }
            public DateTime ExpiresUtc { get; set; }
            public string Fingerprint { get; set; }
        }

        #endregion
    }

    public class HivebriteTokenException : Exception
    {
        public HttpStatusCode? StatusCode { get; }

        public HivebriteTokenException(string message, HttpStatusCode? statusCode = null) : base(message)
        {
            StatusCode = statusCode;
        }

        public HivebriteTokenException(string message, Exception inner) : base(message, inner)
        {
        }
    }
}
