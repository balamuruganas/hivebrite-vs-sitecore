using System;
using System.Collections.Generic;
using System.Linq;
using Feature.Event.Calendar.Services;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.Data.Items;
using Sitecore.Diagnostics;
using Sitecore.SecurityModel;
using Sitecore.Tasks;

namespace Feature.Event.Calendar.Tasks
{
    /// <summary>
    /// Rolls the occurrence window forward, so open-ended recurring events always have
    /// occurrences up to HorizonDays ahead. Usable in two ways:
    ///
    /// 1) Config agent  (App_Config, <scheduling><agent ... method="Run">)
    ///      <agent type="Feature.Event.Calendar.Tasks.RollCalendarOccurrencesAgent, Feature.Event.Calendar"
    ///             method="Run" interval="1.00:00:00">
    ///        <param desc="database">master</param>
    ///        <param desc="rootPath">/sitecore/content/Shared Content/Calendar/Calendar Events</param>
    ///        <HorizonDays>365</HorizonDays>
    ///      </agent>
    ///
    /// 2) Scheduled task (items under /sitecore/system/Tasks)
    ///      Command : Type   = Feature.Event.Calendar.Tasks.RollCalendarOccurrencesAgent, Feature.Event.Calendar
    ///                Method = Execute
    ///      Schedule: Items  = the "Calendar Events" folder(s)   (empty = DefaultRootPath)
    ///                Schedule = 20261123|99991231|127|1.00:00:00
    ///
    /// Use one of the two, not both, or occurrences are regenerated twice.
    /// </summary>
    public class RollCalendarOccurrencesAgent
    {
        public const string DefaultDatabase = "master";
        public const string DefaultRootPath = "/sitecore/content/Shared Content/Calendar/Calendar Events";

        private readonly string _database;
        private readonly string _rootPath;

        /// <summary>Used by the scheduled task (Sitecore creates the command type without arguments).</summary>
        public RollCalendarOccurrencesAgent() : this(DefaultDatabase, DefaultRootPath)
        {
        }

        /// <summary>Used by the config agent (&lt;param&gt; values).</summary>
        public RollCalendarOccurrencesAgent(string database, string rootPath)
        {
            _database = string.IsNullOrWhiteSpace(database) ? DefaultDatabase : database;
            _rootPath = string.IsNullOrWhiteSpace(rootPath) ? DefaultRootPath : rootPath;
        }

        public int HorizonDays { get; set; } = 365;

        // ------------------------------------------------------------------ config agent

        public void Run()
        {
            var db = Factory.GetDatabase(_database, false);
            if (db == null) { Log.Warn($"[Calendar] Database '{_database}' not found.", this); return; }

            using (new SecurityDisabler())
            {
                var root = db.GetItem(_rootPath);
                if (root == null) { Log.Warn($"[Calendar] Root '{_rootPath}' not found in '{_database}'.", this); return; }

                Roll(new[] { root }, "agent");
            }
        }

        // ------------------------------------------------------------------ scheduled task

        /// <summary>Entry point for a Sitecore scheduled task (Command item Method = "Execute").</summary>
        public void Execute(Item[] items, CommandItem command, ScheduleItem schedule)
        {
            using (new SecurityDisabler())
            {
                var roots = (items ?? Array.Empty<Item>()).Where(i => i != null).ToList();

                if (roots.Count == 0)
                {
                    // No Items on the schedule item: use the default root in the schedule's database
                    var db = schedule?.InnerItem?.Database ?? Factory.GetDatabase(_database, false);
                    var root = db?.GetItem(_rootPath);
                    if (root != null) roots.Add(root);
                }

                if (roots.Count == 0)
                {
                    Log.Warn($"[Calendar] Task '{schedule?.Name}': no Items on the schedule and '{_rootPath}' not found.", this);
                    return;
                }

                Roll(roots, $"task '{schedule?.Name}'");
            }
        }

        // ------------------------------------------------------------------ shared

        private void Roll(IEnumerable<Item> roots, string source)
        {
            var started = DateTime.Now;
            var service = new CalendarOccurrenceSyncService { HorizonDays = HorizonDays };
            var seen = new HashSet<ID>();
            int ok = 0, failed = 0;

            // Plain tree walk instead of Sitecore query: query results are capped by the
            // Query.MaxItems setting (100 by default), which would silently skip events.
            foreach (var item in roots.SelectMany(FindEvents))
            {
                if (!seen.Add(item.ID)) continue;   // overlapping roots

                try
                {
                    var result = service.Sync(item);
                    ok++;
                    Log.Info($"[Calendar] Rolled {item.Paths.FullPath}: {result}", this);
                }
                catch (Exception ex)
                {
                    failed++;
                    Log.Error($"[Calendar] Roll failed for {item.Paths.FullPath}", ex, this);
                }
            }

            Log.Info($"[Calendar] Roll ({source}) finished in {(DateTime.Now - started).TotalSeconds:0}s: " +
                     $"{ok} event(s) synced, {failed} failed.", this);
        }

        private static IEnumerable<Item> FindEvents(Item root)
        {
            var stack = new Stack<Item>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                var current = stack.Pop();

                // Generated occurrences – nothing to find in there.
                if (current.TemplateID == CalendarTemplates.CalendarEventOccurrenceFolder.TemplateId) continue;

                if (CalendarEventReader.IsCalendarEvent(current))
                {
                    if (current.Versions.Count > 0) yield return current;
                    continue; // below an event there is only its occurrence folder
                }

                if (!current.HasChildren) continue;
                foreach (Item child in current.GetChildren())
                    stack.Push(child);
            }
        }
    }
}