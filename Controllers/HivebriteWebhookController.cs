using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;
using Aha.Feature.Event.Models;
using Aha.Feature.Event.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sitecore.Configuration;
using Sitecore.Diagnostics;

namespace Aha.Feature.Event.Controllers
{
    /// <summary>
    /// Receives Sitecore webhooks: POST /api/hivebrite/webhook
    ///
    /// Set up in Sitecore (CM):
    ///  1. /sitecore/system/Webhooks/Authorizations → add an "API Key" authorization:
    ///       Header = X-Api-Key (or the Webhook.ApiKeyHeader setting), Key = the Webhook.ApiKey setting value.
    ///  2. /sitecore/system/Webhooks → add a "Webhook Event Handler":
    ///       Events = publish:end, URL = https://{cm-host}/api/hivebrite/webhook,
    ///       Serialization type = JSON, Authorization = the item from step 1, Enabled = ticked.
    ///
    /// publish:end for the content database (web) and language (en) is queued and answered with 202;
    /// the Stroke Groups are read from the publish target and sent to Hivebrite in the background
    /// (<see cref="HivebritePublishQueue"/>). Other events / targets / languages are acknowledged (200) and ignored.
    /// </summary>
    [RoutePrefix("api/hivebrite")]
    public class HivebriteWebhookController : ApiController
    {
        [HttpPost, Route("webhook")]
        //[HivebriteWebhookAuthorize]
        public async Task<IHttpActionResult> Receive()
        {
            var body = await Request.Content.ReadAsStringAsync();

            SitecoreWebhookPayload payload;
            try
            {
                payload = JObject.Parse(body).ToObject<SitecoreWebhookPayload>();
            }
            catch (JsonException ex)
            {
                Log.Warn($"[Hivebrite] Webhook body is not valid JSON: {ex.Message}", this);
                return BadRequest("Body must be the JSON serialization of a Sitecore webhook.");
            }

            var eventName = payload?.EventName ?? string.Empty;
            if (!string.Equals(eventName, "publish:end", StringComparison.OrdinalIgnoreCase))
            {
                Log.Info($"[Hivebrite] Webhook event '{eventName}' ignored (only publish:end is handled).", this);
                return Ok(new { accepted = false, reason = $"Event '{eventName}' is not handled." });
            }

            var publish = payload.PublisherOptions;
            if (publish == null)
                return BadRequest("publish:end payload has no PublisherOptions.");

            var options = HivebriteSyncOptions.FromSettings();
            var target = string.IsNullOrWhiteSpace(publish.TargetDatabaseName) ? options.ContentDatabase : publish.TargetDatabaseName;
            if (!string.Equals(target, options.ContentDatabase, StringComparison.OrdinalIgnoreCase))
                return Ok(new { accepted = false, reason = $"Target '{target}' is not the content database '{options.ContentDatabase}'." });

            var languages = (publish.Languages ?? Enumerable.Empty<string>())
                .Concat(new[] { publish.LanguageName })
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToList();
            if (languages.Count > 0 && !languages.Any(l => string.Equals(l, options.Language, StringComparison.OrdinalIgnoreCase)))
                return Ok(new { accepted = false, reason = $"Language(s) {string.Join(", ", languages)} not synced (only '{options.Language}')." });

            var notification = new PublishNotification
            {
                RootItemId = string.IsNullOrWhiteSpace(publish.RootItemId) ? null : publish.RootItemId,
                Deep = publish.Deep,
                TargetDatabase = target,
                Language = options.Language,
                Mode = publish.Mode,
                UserName = publish.UserName,
            };

            HivebritePublishQueue.Enqueue(notification);
            Log.Info($"[Hivebrite] Webhook queued: {notification}", this);

            return Content(HttpStatusCode.Accepted, new { accepted = true, queued = notification.ToString(), pending = HivebritePublishQueue.Pending });
        }
    }

    /// <summary>
    /// Checks the API key Sitecore sends with the webhook (Authorization item of type "API Key").
    /// Fails closed: when no key is configured every call is rejected.
    /// </summary>
    public class HivebriteWebhookAuthorizeAttribute : AuthorizationFilterAttribute
    {
        public const string ApiKeySetting = "Aha.Feature.Event.Hivebrite.Webhook.ApiKey";
        public const string ApiKeyHeaderSetting = "Aha.Feature.Event.Hivebrite.Webhook.ApiKeyHeader";

        public override void OnAuthorization(HttpActionContext actionContext)
        {
            var expected = Settings.GetSetting(ApiKeySetting, string.Empty);
            if (string.IsNullOrWhiteSpace(expected))
            {
                Log.Error($"[Hivebrite] Webhook rejected: setting '{ApiKeySetting}' is empty.", this);
                actionContext.Response = actionContext.Request.CreateResponse(HttpStatusCode.ServiceUnavailable,
                    new { accepted = false, reason = "Webhook API key is not configured." });
                return;
            }

            var header = Settings.GetSetting(ApiKeyHeaderSetting, "X-Api-Key");
            var request = actionContext.Request;
            var provided = request.Headers.Contains(header) ? request.Headers.GetValues(header).FirstOrDefault() : null;

            if (string.IsNullOrEmpty(provided) || !FixedTimeEquals(provided.Trim(), expected.Trim()))
            {
                Log.Warn($"[Hivebrite] Webhook rejected: missing or wrong '{header}' header.", this);
                actionContext.Response = actionContext.Request.CreateResponse(HttpStatusCode.Unauthorized,
                    new { accepted = false, reason = "Invalid API key." });
            }
        }

        private static bool FixedTimeEquals(string a, string b)
        {
            using (var sha = SHA256.Create())
            {
                var x = sha.ComputeHash(Encoding.UTF8.GetBytes(a));
                var y = sha.ComputeHash(Encoding.UTF8.GetBytes(b));
                var diff = 0;
                for (var i = 0; i < x.Length; i++) diff |= x[i] ^ y[i];
                return diff == 0;
            }
        }
    }
}
