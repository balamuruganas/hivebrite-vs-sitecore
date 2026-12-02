using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Aha.Feature.Event.Models;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.Data.Items;
using Sitecore.Diagnostics;
using Sitecore.Globalization;
using Sitecore.SecurityModel;
using EventFields = Aha.Feature.Event.Templates.CalendarEvent.Fields;
using OccurrenceFields = Aha.Feature.Event.Templates.CalendarEventOccurrence.Fields;

namespace Aha.Feature.Event.Services
{
    public interface IHivebriteStrokeGroupSyncService
    {
        /// <summary>All Stroke Group items under /sitecore/content/Shared Content/Stroke Groups.</summary>
        IList<Item> GetStrokeGroups();

        /// <param name="contentDatabase">Database to read the Stroke Group from (publish target); null = ContentDatabase setting.</param>
        Task<StrokeGroupSyncResult> SyncStrokeGroupAsync(ID strokeGroupId, bool dryRun, string contentDatabase = null, CancellationToken ct = default(CancellationToken));

        /// <summary>Syncs every Stroke Group (only those with Sync ticked send anything) into <paramref name="summary"/>.</summary>
        Task SyncAllAsync(HivebriteSyncSummary summary, bool dryRun, CancellationToken ct = default(CancellationToken));
    }

    /// <summary>
    /// Sends Stroke Groups to Hivebrite as network events – one event per Calendar Event Occurrence.
    /// Normally triggered by the publish:end webhook (<see cref="HivebritePublishQueue"/>).
    ///
    ///  1. Only Stroke Groups with "Sync" ticked are sent; others are reported as Skipped.
    ///  2. The Stroke Group's Calendar Event and its occurrences are read from the publish target
    ///     (web) – see <see cref="StrokeGroupEventMapper"/>. Hivebrite ids are read from master.
    ///  3. The Hivebrite access token is generated before any network event is sent; if that fails
    ///     the Stroke Group fails with the token error and nothing is sent.
    ///  4. Per occurrence: no Hivebrite id → POST and store the returned id on the occurrence's
    ///     "External Reference Id"; with an id → PUT (a 404 there re-creates the event).
    ///     Occurrences that already ended are left alone unless IncludePastOccurrences is on.
    ///  5. The Calendar Event's "Event Id" field keeps the list of Hivebrite ids created for it
    ///     (pipe separated). Ids that no longer belong to any occurrence (the occurrence was removed
    ///     in Sitecore) are DELETEd in Hivebrite when DeleteRemovedEvents is on.
    ///
    /// Sitecore reads/writes happen synchronously inside SecurityDisabler blocks and never span an
    /// await, so the service works from Web API requests (thread-pool continuations) and Sitecore jobs.
    /// The id write-backs are silent edits: they don't fire item:saved, so occurrences are not regenerated.
    /// </summary>
    public class HivebriteStrokeGroupSyncService : IHivebriteStrokeGroupSyncService
    {
        /// <summary>Stroke Groups currently being synced – prevents two runs creating duplicate events.</summary>
        private static readonly ConcurrentDictionary<Guid, bool> InProgress = new ConcurrentDictionary<Guid, bool>();

        private readonly IHivebriteClient _client;
        private readonly IHivebriteTokenClient _tokenClient;

        public HivebriteStrokeGroupSyncService(IHivebriteClient client, IHivebriteTokenClient tokenClient)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _tokenClient = tokenClient ?? throw new ArgumentNullException(nameof(tokenClient));
        }

        // ------------------------------------------------------------------ list

        public IList<Item> GetStrokeGroups()
        {
            var options = HivebriteSyncOptions.FromSettings();
            using (new SecurityDisabler())
            {
                var root = GetDatabase(options.ContentDatabase).GetItem(Templates.StrokeGroup.RootPath, GetLanguage(options));
                if (root == null)
                    throw new InvalidOperationException($"[Hivebrite] Stroke Groups folder '{Templates.StrokeGroup.RootPath}' not found.");

                return root.Axes.GetDescendants().Where(StrokeGroupEventMapper.IsStrokeGroup).ToList();
            }
        }

        // ------------------------------------------------------------------ all

        public async Task SyncAllAsync(HivebriteSyncSummary summary, bool dryRun, CancellationToken ct = default(CancellationToken))
        {
            if (summary == null) throw new ArgumentNullException(nameof(summary));

            var ids = GetStrokeGroups().Select(i => i.ID).ToList();
            summary.Total = ids.Count;
            summary.DryRun = dryRun;
            Log.Info($"[Hivebrite] Sync all: {ids.Count} Stroke Group(s){(dryRun ? " (dry run)" : string.Empty)}.", this);

            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                StrokeGroupSyncResult result;
                try
                {
                    result = await SyncStrokeGroupAsync(id, dryRun, null, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Error($"[Hivebrite] Sync failed for Stroke Group {id}", ex, this);
                    result = new StrokeGroupSyncResult { StrokeGroupId = id.ToString(), Status = StrokeGroupSyncStatus.Failed, Message = ex.Message, DryRun = dryRun };
                }

                lock (summary.Results) summary.Results.Add(result);
            }

            summary.FinishedUtc = DateTime.UtcNow;
            Log.Info($"[Hivebrite] Sync all finished: synced={summary.Synced}, partial={summary.PartiallySynced}, skipped={summary.Skipped}, " +
                     $"failed={summary.Failed}, events created={summary.EventsCreated}, updated={summary.EventsUpdated}, " +
                     $"deleted={summary.EventsDeleted}, failed={summary.EventsFailed}.", this);
        }

        // ------------------------------------------------------------------ one

        public async Task<StrokeGroupSyncResult> SyncStrokeGroupAsync(ID strokeGroupId, bool dryRun, string contentDatabase = null, CancellationToken ct = default(CancellationToken))
        {
            var result = new StrokeGroupSyncResult { StrokeGroupId = strokeGroupId.ToString(), DryRun = dryRun };

            if (!InProgress.TryAdd(strokeGroupId.Guid, true))
            {
                result.AlreadyRunning = true;
                return Finish(result, StrokeGroupSyncStatus.Skipped, "A sync of this Stroke Group is already running.");
            }

            try
            {
                var options = HivebriteSyncOptions.FromSettings();
                if (!string.IsNullOrWhiteSpace(contentDatabase)) options.ContentDatabase = contentDatabase;

                var plan = BuildPlan(strokeGroupId, options, result);
                if (plan == null) return result; // skipped / failed, already described

                // Generate (or reuse a still-valid) Hivebrite token before sending any network event.
                var needsHivebrite = plan.Rows.Count > 0 || (options.DeleteRemovedEvents && plan.TrackedIds.Count > 0);
                if (!dryRun && needsHivebrite)
                {
                    try
                    {
                        await _tokenClient.GetAccessTokenAsync(false, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
                    {
                        Log.Error($"[Hivebrite] Token generation failed; {result.StrokeGroupPath} not sent.", ex, this);
                        return Finish(result, StrokeGroupSyncStatus.Failed, "Could not generate the Hivebrite access token: " + ex.Message);
                    }
                }

                foreach (var row in plan.Rows)
                {
                    ct.ThrowIfCancellationRequested();
                    result.Items.Add(await SyncOccurrenceAsync(row, options, dryRun, ct).ConfigureAwait(false));
                }

                // Ids of events that exist for this Calendar Event after this run.
                var currentIds = new HashSet<string>(plan.PastIds, StringComparer.Ordinal);
                foreach (var item in result.Items.Where(i => !string.IsNullOrEmpty(i.HivebriteEventId)))
                    currentIds.Add(item.HivebriteEventId);

                var keep = new HashSet<string>(currentIds, StringComparer.Ordinal);
                if (options.DeleteRemovedEvents)
                {
                    foreach (var orphan in plan.TrackedIds.Where(id => !currentIds.Contains(id)))
                    {
                        var deleted = await DeleteAsync(orphan, dryRun, ct).ConfigureAwait(false);
                        result.Items.Add(deleted);
                        if (!deleted.Success) keep.Add(orphan); // retry next time
                    }
                }
                else
                {
                    keep.UnionWith(plan.TrackedIds);
                }

                if (!dryRun)
                    WriteCalendarEventIds(plan.CalendarEvent, options, string.Join("|", keep.OrderBy(i => i, StringComparer.Ordinal)));

                var failed = result.Items.Count(i => !i.Success);
                var ok = result.Items.Count - failed;
                var status = failed == 0 ? StrokeGroupSyncStatus.Synced
                           : ok == 0 ? StrokeGroupSyncStatus.Failed
                           : StrokeGroupSyncStatus.PartiallySynced;

                var message = plan.Rows.Count == 0
                    ? "No upcoming occurrences to send."
                    : $"{result.Created} created, {result.Updated} updated, {result.Deleted} deleted, {failed} failed.";
                if (plan.Warnings.Count > 0) message += " Warnings: " + string.Join(" ", plan.Warnings);

                Log.Info($"[Hivebrite] {result.StrokeGroupPath}: {message}{(dryRun ? " (dry run)" : string.Empty)}", this);
                return Finish(result, status, message);
            }
            finally
            {
                bool removed;
                InProgress.TryRemove(strokeGroupId.Guid, out removed);
            }
        }

        // ------------------------------------------------------------------ plan (Sitecore reads)

        private sealed class SyncPlan
        {
            public Item CalendarEvent;
            public List<NetworkEventRow> Rows = new List<NetworkEventRow>();
            /// <summary>Hivebrite ids on occurrences that were not sent this time (past ones).</summary>
            public List<string> PastIds = new List<string>();
            /// <summary>Ids from the Calendar Event's Event Id field (created by earlier runs).</summary>
            public List<string> TrackedIds = new List<string>();
            public List<string> Warnings = new List<string>();
        }

        /// <summary>All Sitecore reads, synchronously. Returns null when there is nothing to send.</summary>
        private SyncPlan BuildPlan(ID strokeGroupId, HivebriteSyncOptions options, StrokeGroupSyncResult result)
        {
            using (new SecurityDisabler())
            {
                var item = GetDatabase(options.ContentDatabase).GetItem(strokeGroupId, GetLanguage(options));
                if (item == null)
                {
                    Finish(result, StrokeGroupSyncStatus.Skipped, $"Item {strokeGroupId} is not published to '{options.ContentDatabase}'.");
                    return null;
                }

                result.StrokeGroupPath = item.Paths.FullPath;
                result.Name = StrokeGroupEventMapper.IsStrokeGroup(item) ? StrokeGroupEventMapper.GetName(item) : item.DisplayName;

                if (!StrokeGroupEventMapper.IsStrokeGroup(item))
                {
                    Finish(result, StrokeGroupSyncStatus.Failed, "Item is not a Stroke Group.");
                    return null;
                }

                if (!StrokeGroupEventMapper.IsSyncEnabled(item))
                {
                    Finish(result, StrokeGroupSyncStatus.Skipped, "'Sync' is not checked.");
                    return null;
                }

                var mapper = new StrokeGroupEventMapper(options);
                var plan = new SyncPlan();

                string note;
                plan.CalendarEvent = mapper.GetCalendarEvent(item, out note);
                if (note != null) plan.Warnings.Add(note);
                if (plan.CalendarEvent == null)
                {
                    Finish(result, StrokeGroupSyncStatus.Failed, note);
                    return null;
                }

                result.CalendarEventId = plan.CalendarEvent.ID.ToString();
                // Ids live in master (written after earlier publishes, maybe not published yet).
                var masterEvent = GetDatabase(options.Database).GetItem(plan.CalendarEvent.ID, plan.CalendarEvent.Language);
                plan.TrackedIds = ParseIds((masterEvent ?? plan.CalendarEvent)[EventFields.EventId]);

                var group = mapper.MapGroup(item, plan.CalendarEvent, plan.Warnings);
                var nowUtc = DateTime.UtcNow;

                foreach (var occurrence in mapper.GetOccurrences(plan.CalendarEvent))
                {
                    var row = mapper.MapOccurrence(group, occurrence, plan.CalendarEvent);
                    if (row == null)
                    {
                        plan.Warnings.Add($"Occurrence {occurrence.Paths.FullPath} has no Start Date.");
                        continue;
                    }

                    var isPast = row.OccurrenceEndUtc.HasValue && row.OccurrenceEndUtc.Value < nowUtc;
                    if (isPast && !options.IncludePastOccurrences)
                    {
                        if (!string.IsNullOrEmpty(row.HivebriteEventId)) plan.PastIds.Add(row.HivebriteEventId);
                        continue;
                    }

                    plan.Rows.Add(row);
                }

                return plan;
            }
        }

        // ------------------------------------------------------------------ Hivebrite calls

        private async Task<OccurrenceSyncItem> SyncOccurrenceAsync(NetworkEventRow row, HivebriteSyncOptions options, bool dryRun, CancellationToken ct)
        {
            var isCreate = string.IsNullOrEmpty(row.HivebriteEventId);
            var item = new OccurrenceSyncItem
            {
                OccurrenceId = row.OccurrenceId,
                OccurrencePath = row.OccurrencePath,
                StartDate = row.StartDate,
                EndDate = row.EndDate,
                HivebriteEventId = row.HivebriteEventId,
                Action = isCreate ? HivebriteSyncAction.Create : HivebriteSyncAction.Update,
                Payload = row,
            };

            // published_at only on create, so editors' publish state in Hivebrite is kept on update.
            row.PublishedAt = isCreate && options.PublishOnCreate
                ? DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
                : null;

            if (dryRun)
            {
                item.Success = true;
                item.Message = "Dry run – not sent.";
                return item;
            }

            UploadResult upload;
            if (isCreate)
            {
                upload = await _client.PostEventAsync(row, ct).ConfigureAwait(false);
            }
            else
            {
                upload = await _client.UpdateEventAsync(row.HivebriteEventId, row, ct).ConfigureAwait(false);
                if (!upload.Success && upload.StatusCode == 404)
                {
                    // Deleted in Hivebrite: create it again.
                    var oldId = row.HivebriteEventId;
                    row.PublishedAt = options.PublishOnCreate
                        ? DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
                        : null;
                    upload = await _client.PostEventAsync(row, ct).ConfigureAwait(false);
                    item.Action = HivebriteSyncAction.Create;
                    if (upload.Success) upload.Message = $"Re-created (event {oldId} was not found in Hivebrite).";
                    isCreate = true;
                }
            }

            item.Success = upload.Success;
            item.StatusCode = upload.StatusCode;
            item.Message = upload.Message;

            if (upload.Success && isCreate)
            {
                if (string.IsNullOrEmpty(upload.EventId))
                {
                    item.Success = false;
                    item.Message = "Created, but the response had no event id – it could not be stored and the next sync would create a duplicate.";
                }
                else
                {
                    item.HivebriteEventId = upload.EventId;
                    WriteOccurrenceId(row, upload.EventId);
                }
            }

            return item;
        }

        private async Task<OccurrenceSyncItem> DeleteAsync(string hivebriteId, bool dryRun, CancellationToken ct)
        {
            var item = new OccurrenceSyncItem { HivebriteEventId = hivebriteId, Action = HivebriteSyncAction.Delete };
            if (dryRun)
            {
                item.Success = true;
                item.Message = "Dry run – its occurrence no longer exists; would be deleted.";
                return item;
            }

            var result = await _client.DeleteEventAsync(hivebriteId, ct).ConfigureAwait(false);
            item.Success = result.Success || result.StatusCode == 404;
            item.StatusCode = result.StatusCode;
            item.Message = result.StatusCode == 404 ? "Already deleted in Hivebrite." : result.Message;
            return item;
        }

        // ------------------------------------------------------------------ Sitecore writes

        private void WriteOccurrenceId(NetworkEventRow row, string hivebriteId)
        {
            var options = HivebriteSyncOptions.FromSettings();
            using (new SecurityDisabler())
            {
                var occurrence = GetDatabase(options.Database).GetItem(ID.Parse(row.OccurrenceId), GetLanguage(options));
                if (occurrence == null)
                {
                    Log.Warn($"[Hivebrite] Occurrence {row.OccurrencePath} disappeared; Hivebrite id {hivebriteId} not stored.", this);
                    return;
                }
                WriteField(occurrence, OccurrenceFields.ExternalReferenceId, hivebriteId);
            }
        }

        private void WriteCalendarEventIds(Item calendarEvent, HivebriteSyncOptions options, string ids)
        {
            using (new SecurityDisabler())
            {
                var master = GetDatabase(options.Database).GetItem(calendarEvent.ID, calendarEvent.Language);
                if (master == null)
                {
                    Log.Warn($"[Hivebrite] Calendar Event {calendarEvent.Paths.FullPath} not found in '{options.Database}'; Hivebrite ids not stored.", this);
                    return;
                }
                WriteField(master, EventFields.EventId, ids);
            }
        }

        /// <summary>Silent edit (no item:saved) of one field; adds a version when a versioned field has none.</summary>
        private void WriteField(Item item, ID fieldId, string value)
        {
            using (new SecurityDisabler())
            {
                var target = item.Database.GetItem(item.ID, item.Language) ?? item;
                var field = target.Fields[fieldId];
                if (field == null)
                {
                    Log.Warn($"[Hivebrite] {target.Paths.FullPath} has no field {fieldId}; value not stored.", this);
                    return;
                }

                if (target.Versions.Count == 0 && !field.Shared)
                    target = target.Versions.AddVersion();

                if (target[fieldId] == value) return;

                using (new EditContext(target, updateStatistics: false, silent: true))
                    target[fieldId] = value;
            }
        }

        // ------------------------------------------------------------------ helpers

        private static List<string> ParseIds(string raw) =>
            string.IsNullOrWhiteSpace(raw)
                ? new List<string>()
                : Regex.Split(raw, @"[|,;\s]+").Where(s => Regex.IsMatch(s, @"^\d+$")).Distinct().ToList();

        private static StrokeGroupSyncResult Finish(StrokeGroupSyncResult result, StrokeGroupSyncStatus status, string message)
        {
            result.Status = status;
            result.Message = message;
            result.FinishedUtc = DateTime.UtcNow;
            return result;
        }

        private static Database GetDatabase(string name)
        {
            var db = Factory.GetDatabase(name, false);
            if (db == null) throw new InvalidOperationException($"[Hivebrite] Database '{name}' not found.");
            return db;
        }

        private static Language GetLanguage(HivebriteSyncOptions options)
        {
            Language language;
            return Language.TryParse(options.Language, out language) ? language : Language.Parse("en");
        }
    }
}
