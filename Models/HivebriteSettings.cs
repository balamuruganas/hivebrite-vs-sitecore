using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Aha.Feature.Event.Models
{
    /// <summary>
    /// Values of the "Hivebrite Client Settings" item
    /// (/sitecore/content/Global Settings/Hivebrite Client Settings).
    /// </summary>
    public class HivebriteSettings
    {
        public const string DefaultScope = "admin";
        public const int DefaultMaxRetries = 3;
        public const int DefaultDelayMilliseconds = 1000;

        public string BaseUrl { get; set; }
        public string TokenUrl { get; set; }
        public string NetworkEventUrl { get; set; }
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }
        public string Scope { get; set; } = DefaultScope;
        public string AdminEmail { get; set; }
        public string Password { get; set; }
        public int MaxRetries { get; set; } = DefaultMaxRetries;
        public int DelayMilliseconds { get; set; } = DefaultDelayMilliseconds;

        public const string DefaultTokenPath = "/api/oauth/token";
        public const string DefaultNetworkEventsPath = "/api/admin/v2/network_events";

        /// <summary>BaseUrl + TokenUrl (path, e.g. /api/oauth/token; empty = /api/oauth/token).</summary>
        public string ResolveTokenUrl() => CombineWithBaseUrl(TokenUrl, DefaultTokenPath);

        /// <summary>BaseUrl + NetworkEventUrl (path, e.g. /api/admin/v2/network_events; empty = that default).</summary>
        public string ResolveNetworkEventsUrl() => CombineWithBaseUrl(NetworkEventUrl, DefaultNetworkEventsPath);

        /// <summary>
        /// Prefixes <paramref name="path"/> with BaseUrl. A value that is already an absolute URL is used as is.
        /// Returns null when BaseUrl is empty and the path is not absolute.
        /// </summary>
        private string CombineWithBaseUrl(string path, string defaultPath)
        {
            path = string.IsNullOrWhiteSpace(path) ? defaultPath : path.Trim();

            if (Uri.TryCreate(path, UriKind.Absolute, out var absolute)
                && (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp))
                return path.TrimEnd('/');

            if (string.IsNullOrWhiteSpace(BaseUrl)) return null;
            return BaseUrl.Trim().TrimEnd('/') + "/" + path.TrimStart('/').TrimEnd('/');
        }

        /// <summary>Names of required fields that are empty (never their values).</summary>
        public IList<string> GetMissingFields()
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(ResolveTokenUrl())) missing.Add(nameof(BaseUrl));
            if (string.IsNullOrWhiteSpace(ClientId)) missing.Add(nameof(ClientId));
            if (string.IsNullOrWhiteSpace(ClientSecret)) missing.Add(nameof(ClientSecret));
            if (string.IsNullOrWhiteSpace(AdminEmail)) missing.Add(nameof(AdminEmail));
            if (string.IsNullOrWhiteSpace(Password)) missing.Add(nameof(Password));
            return missing;
        }

        /// <summary>
        /// Hash of everything that affects the issued token. When an editor changes any of these
        /// fields the cached token no longer matches and a new one is requested.
        /// Secrets are hashed, never kept in plain text in the fingerprint.
        /// </summary>
        public string GetCredentialFingerprint()
        {
            var raw = string.Join("\u001f", ResolveTokenUrl(), ClientId, ClientSecret, Scope, AdminEmail, Password);
            using (var sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(raw)));
            }
        }
    }
}
