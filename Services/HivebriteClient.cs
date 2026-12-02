using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Aha.Feature.Event.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aha.Feature.Event.Services
{
    public interface IHivebriteClient
    {
        Task<UploadResult> PostEventAsync(NetworkEventRow row, CancellationToken ct = default(CancellationToken));
        Task<UploadResult> UpdateEventAsync(string eventId, NetworkEventRow row, CancellationToken ct = default(CancellationToken));
        Task<UploadResult> DeleteEventAsync(string eventId, CancellationToken ct = default(CancellationToken));
    }

    /// <summary>
    /// Talks to Hivebrite's /api/admin/v2/network_events endpoint – create (POST multipart/form-data),
    /// update (PUT {id}) and delete (DELETE {id}).
    ///
    ///  - Endpoint: NetworkEventUrl from the Hivebrite settings item, or BaseUrl + /api/admin/v2/network_events.
    ///  - Auth: bearer token from <see cref="IHivebriteTokenClient"/> (generated before the first call,
    ///    cached, renewed when expired). A 401 renews the token once and repeats the call.
    ///  - Retries: 408 / 429 / 5xx / network errors / timeouts, MaxRetries times, honouring Retry-After,
    ///    otherwise DelayMilliseconds * 2^(attempt-1) (max 30s) plus jitter.
    ///  - Thread-safe: one shared HttpClient; per-request state is local to each call.
    /// </summary>
    public class HivebriteClient : IHivebriteClient
    {
        public const string DefaultNetworkEventsPath = "/api/admin/v2/network_events";

        private static readonly HttpClient Http = CreateHttpClient();
        private static readonly Random Random = new Random();
        private static readonly object RandomLock = new object();

        private readonly IHivebriteTokenClient _tokenClient;
        private readonly IHivebriteSettingsProvider _settingsProvider;

        public HivebriteClient(IHivebriteTokenClient tokenClient, IHivebriteSettingsProvider settingsProvider)
        {
            _tokenClient = tokenClient ?? throw new ArgumentNullException(nameof(tokenClient));
            _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
        }

        // ------------------------------------------------------------------ form

        /// <summary>
        /// Multipart form for an event. Used for create and update (update sends the full form so
        /// every Sitecore change reaches Hivebrite). Only non-empty values are sent, except
        /// published_at which is sent whenever it is not null ("" = unpublish).
        /// </summary>
        public static MultipartFormDataContent BuildForm(NetworkEventRow row, CoverPicture cover)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent("false"), "network_event[display_price_tag]" }
            };

            Action<string, string> add = (field, value) =>
            {
                if (!string.IsNullOrEmpty(value)) form.Add(new StringContent(value), field);
            };

            add("network_event[title]", row.Title);
            add("network_event[description]", string.IsNullOrEmpty(row.Description) ? row.Title : row.Description);
            add("network_event[start_date]", row.StartDate);
            add("network_event[end_date]", row.EndDate);
            add("network_event[timezone]", row.Timezone);
            add("network_event[registration_type]", row.RegistrationType);
            add("network_event[public]", row.Public);
            add("network_event[attendance_mode]", row.AttendanceMode);
            add("network_event[venue]", row.Venue);

            add("network_event[location][address]", row.Address);
            add("network_event[location][city]", row.City);
            add("network_event[location][state]", row.State);
            add("network_event[location][zip_code]", row.ZipCode);
            add("network_event[location][lat]", row.Lat);
            add("network_event[location][lng]", row.Lng);

            add("network_event[organizer]", row.Organizer);
            add("network_event[contact_email]", row.ContactEmail);
            add("network_event[contact_phone_number]", row.ContactPhoneNumber);
            add("network_event[total_tickets]", row.TotalTickets);
            add("network_event[webinar_url]", row.WebinarUrl);

            if (row.RegistrationType == "external_registration")
                add("network_event[external_registration_url]", row.ExternalRegistrationUrl);

            foreach (var id in row.NetworkCategoryIds ?? new List<string>())
                add("network_event[network_category_ids][]", id);

            foreach (var id in row.TopicIds ?? new List<string>())
                add("network_event[topic_ids][]", id);

            if (row.PublishedAt != null)
                form.Add(new StringContent(row.PublishedAt), "network_event[published_at]");

            if (cover != null && cover.Bytes != null && cover.Bytes.Length > 0)
            {
                var image = new ByteArrayContent(cover.Bytes);
                image.Headers.ContentType = new MediaTypeHeaderValue(cover.MimeType ?? "application/octet-stream");
                form.Add(image, "network_event[cover_picture]", cover.FileName ?? "cover.jpg");
            }

            return form;
        }

        // ------------------------------------------------------------------ calls

        public Task<UploadResult> PostEventAsync(NetworkEventRow row, CancellationToken ct = default(CancellationToken))
        {
            var url = GetEventsUrl();
            return SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Post, url) { Content = BuildForm(row, row.Cover) },
                (status, body) => new UploadResult { Success = true, StatusCode = status, EventId = TryExtractId(body), Message = "Created" },
                null,
                ct);
        }

        public Task<UploadResult> UpdateEventAsync(string eventId, NetworkEventRow row, CancellationToken ct = default(CancellationToken))
        {
            var url = BuildEventUrl(eventId);
            return SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Put, url) { Content = BuildForm(row, row.Cover) },
                (status, body) => new UploadResult { Success = true, StatusCode = status, EventId = eventId, Message = "Updated" },
                eventId,
                ct);
        }

        /// <summary>A 404 is reported as a failure (not retried); callers may treat it as "already gone".</summary>
        public Task<UploadResult> DeleteEventAsync(string eventId, CancellationToken ct = default(CancellationToken))
        {
            var url = BuildEventUrl(eventId);
            return SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Delete, url),
                (status, body) => new UploadResult { Success = true, StatusCode = status, EventId = eventId, Message = "Deleted" },
                eventId,
                ct);
        }

        // ------------------------------------------------------------------ retry loop

        /// <summary>
        /// The request is rebuilt on every attempt (an HttpRequestMessage cannot be sent twice).
        /// Caller cancellation is never retried.
        /// </summary>
        private async Task<UploadResult> SendWithRetryAsync(
            Func<HttpRequestMessage> requestFactory,
            Func<int, string, UploadResult> onSuccess,
            string eventId,
            CancellationToken ct)
        {
            var settings = _settingsProvider.GetSettings();
            var maxAttempts = Math.Max(1, settings.MaxRetries + 1);
            var tokenRenewed = false;
            Exception lastException = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                TimeSpan delay;
                try
                {
                    var token = await _tokenClient.GetAccessTokenAsync(false, ct).ConfigureAwait(false);

                    using (var request = requestFactory())
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                        using (var response = await Http.SendAsync(request, ct).ConfigureAwait(false))
                        {
                            var body = response.Content == null
                                ? string.Empty
                                : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            var status = (int)response.StatusCode;

                            if (response.IsSuccessStatusCode)
                                return onSuccess(status, body);

                            // Expired / revoked token: renew once and repeat (does not count as a retry).
                            if (response.StatusCode == HttpStatusCode.Unauthorized && !tokenRenewed)
                            {
                                tokenRenewed = true;
                                _tokenClient.Invalidate();
                                attempt--;
                                continue;
                            }

                            var transient = status == 408 || status == 429 || status >= 500;
                            if (!transient || attempt == maxAttempts)
                                return Failure(status, Truncate(body, 500), eventId);

                            delay = GetRetryDelay(response, attempt, settings.DelayMilliseconds);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (HivebriteTokenException ex)
                {
                    // Token endpoint already retried; no point retrying the API call.
                    return Failure((int?)ex.StatusCode ?? 0, ex.Message, eventId);
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
                {
                    // Network error or HttpClient timeout.
                    lastException = ex;
                    if (attempt == maxAttempts) break;
                    delay = BackoffDelay(attempt, settings.DelayMilliseconds);
                }

                Sitecore.Diagnostics.Log.Warn(
                    $"[Hivebrite] Attempt {attempt}/{maxAttempts} failed, retrying in {delay.TotalMilliseconds:0} ms.", this);
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }

            return Failure(0, $"Failed after {maxAttempts} attempt(s): {lastException?.Message}", eventId);
        }

        private static UploadResult Failure(int status, string message, string eventId) =>
            new UploadResult { Success = false, StatusCode = status, EventId = eventId, Message = message };

        private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt, int baseDelayMs)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter?.Delta != null && retryAfter.Delta.Value > TimeSpan.Zero)
                return retryAfter.Delta.Value + Jitter();

            if (retryAfter?.Date != null)
            {
                var wait = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero) return wait + Jitter();
            }

            return BackoffDelay(attempt, baseDelayMs);
        }

        /// <summary>base, 2x, 4x ... capped at 30s, plus jitter so parallel callers don't retry in sync.</summary>
        private static TimeSpan BackoffDelay(int attempt, int baseDelayMs)
        {
            var baseMs = Math.Min(Math.Max(baseDelayMs, 100) * Math.Pow(2, attempt - 1), 30000);
            return TimeSpan.FromMilliseconds(baseMs) + Jitter();
        }

        private static TimeSpan Jitter()
        {
            lock (RandomLock) return TimeSpan.FromMilliseconds(Random.Next(0, 500));
        }

        // ------------------------------------------------------------------ helpers

        public string GetEventsUrl()
        {
            var settings = _settingsProvider.GetSettings();
            if (!string.IsNullOrWhiteSpace(settings.NetworkEventUrl))
                return settings.NetworkEventUrl.Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(settings.BaseUrl))
                return settings.BaseUrl.Trim().TrimEnd('/') + DefaultNetworkEventsPath;

            throw new InvalidOperationException(
                $"[Hivebrite] Neither NetworkEventUrl nor BaseUrl is set on '{Templates.HivebriteSettings.ItemPath}'.");
        }

        private string BuildEventUrl(string eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId)) throw new ArgumentException("Event id is required.", nameof(eventId));
            return GetEventsUrl() + "/" + Uri.EscapeDataString(eventId.Trim());
        }

        /// <summary>POST response: {"event": {"id": ...}} – also accepts "network_event" or a top-level id.</summary>
        public static string TryExtractId(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            try
            {
                var root = JToken.Parse(body) as JObject;
                if (root == null) return null;
                var id = root.SelectToken("event.id") ?? root.SelectToken("network_event.id") ?? root["id"];
                return id == null || id.Type == JTokenType.Null ? null : Convert.ToString(((JValue)id).Value, CultureInfo.InvariantCulture);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "...(truncated)";

        private static HttpClient CreateHttpClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            return new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(60) };
        }
    }

    /// <summary>Cover image sent as network_event[cover_picture].</summary>
    public class CoverPicture
    {
        public byte[] Bytes { get; set; }
        public string FileName { get; set; }
        public string MimeType { get; set; }
    }
}
