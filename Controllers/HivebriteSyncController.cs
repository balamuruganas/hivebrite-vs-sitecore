using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;
using Aha.Feature.Event.Services;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.SecurityModel;

namespace Aha.Feature.Event.Controllers
{
    /// <summary>
    /// Hivebrite admin API (Sitecore CM) – monitoring and manual backfill. The normal trigger is the
    /// publish:end webhook (<see cref="HivebriteWebhookController"/>). Everything here reads the
    /// published (web) content, like the webhook. All routes need a logged-in Sitecore user who is an
    /// administrator or member of the role in "Aha.Feature.Event.Hivebrite.SyncRole".
    ///
    ///   GET  /sitecore/api/hivebrite/publish-queue/status              webhook queue: pending + last results
    ///   GET  /sitecore/api/hivebrite/stroke-groups                     list Stroke Groups (Sync flag, Calendar Event, occurrences)
    ///   POST /sitecore/api/hivebrite/stroke-groups/{id}/sync[?dryRun=true]   sync one Stroke Group (waits for the result)
    ///   POST /sitecore/api/hivebrite/stroke-groups/sync-all[?dryRun=true]    start syncing all (background job, 202)
    ///   GET  /sitecore/api/hivebrite/stroke-groups/sync-all/status     progress / result of the last "sync all"
    ///
    /// dryRun=true reads Sitecore and returns what would be sent, without calling Hivebrite or
    /// writing anything back.
    /// </summary>
    [RoutePrefix("sitecore/api/hivebrite")]
    [HivebriteSyncAuthorize]
    public class HivebriteSyncController : ApiController
    {
        private readonly IHivebriteStrokeGroupSyncService _syncService;

        public HivebriteSyncController(IHivebriteStrokeGroupSyncService syncService)
        {
            _syncService = syncService;
        }

        /// <summary>Webhook (publish:end) queue: pending notifications and the last results.</summary>
        [HttpGet, Route("publish-queue/status")]
        public IHttpActionResult PublishQueueStatus() => Ok(HivebritePublishQueue.GetStatus());

        [HttpGet, Route("stroke-groups")]
        public IHttpActionResult GetStrokeGroups(bool syncOnly = false)
        {
            var mapper = new StrokeGroupEventMapper(HivebriteSyncOptions.FromSettings());
            var idDatabase = mapper.GetIdDatabase();
            using (new SecurityDisabler())
            {
                var groups = _syncService.GetStrokeGroups()
                    .Select(item =>
                    {
                        string note;
                        var calendarEvent = mapper.GetCalendarEvent(item, out note);
                        var occurrences = calendarEvent == null ? null : mapper.GetOccurrences(calendarEvent);
                        return new
                        {
                            id = item.ID.ToString(),
                            name = StrokeGroupEventMapper.GetName(item),
                            path = item.Paths.FullPath,
                            sync = StrokeGroupEventMapper.IsSyncEnabled(item),
                            calendarEvent = calendarEvent?.Paths.FullPath,
                            calendarEventNote = note,
                            occurrences = occurrences?.Count ?? 0,
                            occurrencesInHivebrite = occurrences?.Count(o => !string.IsNullOrEmpty(StrokeGroupEventMapper.GetHivebriteId(o, idDatabase))) ?? 0,
                        };
                    })
                    .Where(g => !syncOnly || g.sync)
                    .ToList();

                return Ok(new { total = groups.Count, syncEnabled = groups.Count(g => g.sync), items = groups });
            }
        }

        [HttpPost, Route("stroke-groups/{id:guid}/sync")]
        public async Task<IHttpActionResult> SyncOne(Guid id, bool dryRun = false, CancellationToken ct = default(CancellationToken))
        {
            var result = await _syncService.SyncStrokeGroupAsync(new ID(id), dryRun, null, ct);
            return Ok(result);
        }

        [HttpPost, Route("stroke-groups/sync-all")]
        public IHttpActionResult SyncAll(bool dryRun = false)
        {
            var started = HivebriteSyncJob.Start(dryRun);
            var status = Url.Content("~/sitecore/api/hivebrite/stroke-groups/sync-all/status");

            if (!started)
                return Content(HttpStatusCode.Conflict, new { started = false, message = "A sync is already running.", statusUrl = status });

            return Content(HttpStatusCode.Accepted, new { started = true, dryRun, job = HivebriteSyncJob.JobName, statusUrl = status });
        }

        [HttpGet, Route("stroke-groups/sync-all/status")]
        public IHttpActionResult SyncAllStatus()
        {
            var snapshot = HivebriteSyncJob.GetSnapshot();
            if (snapshot == null)
                return Ok(new { message = "No sync has run since the application started." });
            return Ok(snapshot);
        }
    }

    /// <summary>
    /// Requires an authenticated Sitecore user who is an administrator or in the configured role.
    /// State-changing requests (POST) must not come from another origin (CSRF protection for the
    /// cookie-based Sitecore login).
    /// </summary>
    public class HivebriteSyncAuthorizeAttribute : AuthorizationFilterAttribute
    {
        public const string RoleSettingName = "Aha.Feature.Event.Hivebrite.SyncRole";

        public override void OnAuthorization(HttpActionContext actionContext)
        {
            var user = Sitecore.Context.User;
            if (user == null || !user.IsAuthenticated)
            {
                actionContext.Response = Error(actionContext, HttpStatusCode.Unauthorized, "Log in to Sitecore first.");
                return;
            }

            var role = Settings.GetSetting(RoleSettingName, string.Empty);
            var allowed = user.IsAdministrator || (!string.IsNullOrWhiteSpace(role) && user.IsInRole(role));
            if (!allowed)
            {
                actionContext.Response = Error(actionContext, HttpStatusCode.Forbidden, "Not allowed to run the Hivebrite sync.");
                return;
            }

            var request = actionContext.Request;
            if (request.Method != HttpMethod.Get && !IsSameOrigin(request))
                actionContext.Response = Error(actionContext, HttpStatusCode.Forbidden, "Cross-origin request rejected.");
        }

        private static bool IsSameOrigin(HttpRequestMessage request)
        {
            var origin = request.Headers.Contains("Origin") ? request.Headers.GetValues("Origin").FirstOrDefault() : null;
            if (string.IsNullOrEmpty(origin) || origin == "null")
                return origin == null; // no Origin header (curl, server-to-server) is fine; "null" is not

            Uri originUri;
            return Uri.TryCreate(origin, UriKind.Absolute, out originUri) &&
                   string.Equals(originUri.Authority, request.RequestUri.Authority, StringComparison.OrdinalIgnoreCase);
        }

        private static HttpResponseMessage Error(HttpActionContext context, HttpStatusCode status, string message) =>
            context.Request.CreateResponse(status, new { success = false, message });
    }
}
