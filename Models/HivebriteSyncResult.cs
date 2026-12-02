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

        /// <summary>Skipped because another sync of the same Stroke Group was running (the queue retries it).</summary>
        public bool AlreadyRunning { get; set; }
        public DateTime? FinishedUtc { get; set; }

        public List<OccurrenceSyncItem> Items { get; set; } = new List<OccurrenceSyncItem>();

        public int Created => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Create);
        public int Updated => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Update);
        public int Deleted => Items.Count(i => i.Success && i.Action == HivebriteSyncAction.Delete);
        public int Failed => Items.Count(i => !i.Success);
    }
}
