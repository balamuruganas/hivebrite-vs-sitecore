using System;
using System.Collections.Generic;
using System.Linq;

namespace Aha.Feature.Event.Models
{
    /// <summary>Result of one Hivebrite call (POST / PUT / DELETE).</summary>
    public class UploadResult
    {
        public bool Success { get; set; }
        public int StatusCode { get; set; }
        public string EventId { get; set; }
        public string Message { get; set; }
    }

    public enum HivebriteSyncAction
    {
        Create,
        Update,
        Delete,
        Skip,
    }

    /// <summary>What happened to one occurrence (or one removed Hivebrite event).</summary>
    public class OccurrenceSyncItem
    {
        public string OccurrenceId { get; set; }
        public string OccurrencePath { get; set; }
        public string StartDate { get; set; }
        public string EndDate { get; set; }
        public string HivebriteEventId { get; set; }
        public HivebriteSyncAction Action { get; set; }
        public bool Success { get; set; }
        public int StatusCode { get; set; }
        public string Message { get; set; }

        /// <summary>Form values that were (or, in a dry run, would be) sent.</summary>
        public NetworkEventRow Payload { get; set; }
    }

    public enum StrokeGroupSyncStatus
    {
        Synced,
        PartiallySynced,
        Skipped,
        Failed,
    }

    public class StrokeGroupSyncResult
    {
        public string StrokeGroupId { get; set; }
        public string StrokeGroupPath { get; set; }
        public string Name { get; set; }
        public string CalendarEventId { get; set; }
        public StrokeGroupSyncStatus Status { get; set; }
        public string Message { get; set; }
        public bool DryRun { get; set; }

        /// <summary>Skipped because another sync of the same Stroke Group was running (the queue retries it).</summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool AlreadyRunning { get; set; }

        /// <summary>What triggered the sync (e.g. "publish:end by sitecore\admin").</summary>
        public string Trigger { get; set; }
        public DateTime? FinishedUtc { get; set; }

        public List<OccurrenceSyncItem> Items { get; set; } = new List<OccurrenceSyncItem>();

        public int Created => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Create);
        public int Updated => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Update);
        public int Deleted => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Delete);
        public int Failed => Items.Count(i => !i.Success);
    }

    public class HivebriteSyncSummary
    {
        public DateTime StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
        public bool DryRun { get; set; }
        public bool IsRunning => FinishedUtc == null;
        /// <summary>Set when the whole run failed (e.g. settings or token problem).</summary>
        public string Error { get; set; }
        public int Total { get; set; }
        public int Processed => Results.Count;
        public int Synced => Results.Count(r => r.Status == StrokeGroupSyncStatus.Synced);
        public int PartiallySynced => Results.Count(r => r.Status == StrokeGroupSyncStatus.PartiallySynced);
        public int Skipped => Results.Count(r => r.Status == StrokeGroupSyncStatus.Skipped);
        public int Failed => Results.Count(r => r.Status == StrokeGroupSyncStatus.Failed);
        public int EventsCreated => Results.Sum(r => r.Created);
        public int EventsUpdated => Results.Sum(r => r.Updated);
        public int EventsDeleted => Results.Sum(r => r.Deleted);
        public int EventsFailed => Results.Sum(r => r.Failed);
        public List<StrokeGroupSyncResult> Results { get; set; } = new List<StrokeGroupSyncResult>();
    }
}
