using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aha.Feature.Event.Models;
using Microsoft.Extensions.DependencyInjection;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.Data.Items;
using Sitecore.DependencyInjection;
using Sitecore.Diagnostics;
using Sitecore.Globalization;
using Sitecore.Jobs;
using Sitecore.SecurityModel;

namespace Aha.Feature.Event.Services
{
    /// <summary>
    /// Turns publish:end webhook notifications into Stroke Group syncs, in a background Sitecore job
    /// so the webhook is answered at once.
    ///
    /// Which Stroke Groups a publish affects (read from the publish target database):
    ///  - a Stroke Group (or anything inside one)                      → that Stroke Group
    ///  - a folder under Stroke Groups, with subitems                    → the Stroke Groups below it
    ///  - Stroke Groups root or an ancestor of it, with subitems         → all Stroke Groups
    ///  - a Calendar Event, its Occurrences folder or an occurrence      → the Stroke Group(s) linked to the event
    ///  - a folder of Calendar Events, with subitems                     → the Stroke Groups linked to those events
    ///  - site-wide publish (no root item)                               → all, only when SyncAllOnSitePublish = true
    /// Only Stroke Groups with "Sync" ticked are queued.
    ///
    /// Notifications are processed one at a time by a single worker job; Stroke Groups hit by several
    /// publishes in a row are synced once per batch. In-memory: notifications still queued when the
    /// app pool recycles are lost (publish the item again).
    /// </summary>
    public static class HivebritePublishQueue
    {
        public const string JobName = "Hivebrite: publish sync";
        private const int MaxRecentResults = 200;
        private const int MaxAttempts = 5;

        private static readonly ConcurrentQueue<PublishNotification> Queue = new ConcurrentQueue<PublishNotification>();
        private static readonly LinkedList<StrokeGroupSyncResult> Recent = new LinkedList<StrokeGroupSyncResult>();
        private static readonly object WorkerLock = new object();
        private static bool _workerRunning;
        private static DateTime? _lastRunUtc;

        public static int Pending => Queue.Count;

        public static void Enqueue(PublishNotification notification)
        {
            if (notification == null) return;
            Queue.Enqueue(notification);
            EnsureWorker();
        }

        public static object GetStatus()
        {
            lock (Recent)
            {
                return new
                {
                    pending = Queue.Count,
                    running = _workerRunning,
                    lastRunUtc = _lastRunUtc,
                    recent = Recent.ToList(),
                };
            }
        }

        private static void EnsureWorker()
        {
            lock (WorkerLock)
            {
                if (_workerRunning) return;
                _workerRunning = true;
            }

            try
            {
                JobManager.Start(new DefaultJobOptions(JobName, "Hivebrite", "shell", new Worker(), nameof(Worker.Run), new object[0]));
            }
            catch
            {
                lock (WorkerLock) _workerRunning = false;
                throw;
            }
        }

        /// <summary>Job object (Sitecore calls Run on the job thread).</summary>
        public class Worker
        {
            public void Run()
            {
                try
                {
                    var service = ServiceLocator.ServiceProvider.GetRequiredService<IHivebriteStrokeGroupSyncService>();
                    while (true)
                    {
                        var batch = new List<PublishNotification>();
                        PublishNotification next;
                        while (Queue.TryDequeue(out next)) batch.Add(next);

                        if (batch.Count == 0)
                        {
                            lock (WorkerLock)
                            {
                                if (Queue.IsEmpty)
                                {
                                    _workerRunning = false;
                                    return;
                                }
                            }
                            continue;
                        }

                        ProcessBatch(service, batch);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("[Hivebrite] Publish sync worker failed", ex, typeof(HivebritePublishQueue));
                    lock (WorkerLock) _workerRunning = false;
                    if (!Queue.IsEmpty) EnsureWorker();
                }
            }
        }

        private static void ProcessBatch(IHivebriteStrokeGroupSyncService service, List<PublishNotification> batch)
        {
            var options = HivebriteSyncOptions.FromSettings();

            // Stroke Group id → (content database, notification that triggered it), first wins.
            var targets = new Dictionary<ID, Tuple<string, PublishNotification>>();
            var onlyRetries = batch.All(n => n.Attempt > 0);

            foreach (var notification in batch)
            {
                try
                {
                    foreach (var id in ResolveStrokeGroups(notification, options))
                        if (!targets.ContainsKey(id))
                            targets[id] = Tuple.Create(notification.TargetDatabase, notification);
                }
                catch (Exception ex)
                {
                    Log.Error($"[Hivebrite] Could not resolve Stroke Groups for {notification}", ex, typeof(HivebritePublishQueue));
                }
            }

            if (onlyRetries && targets.Count > 0) Thread.Sleep(TimeSpan.FromSeconds(5)); // wait for the busy sync

            foreach (var pair in targets)
            {
                var notification = pair.Value.Item2;
                StrokeGroupSyncResult result;
                try
                {
                    result = Task.Run(() => service.SyncStrokeGroupAsync(pair.Key, false, pair.Value.Item1)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Log.Error($"[Hivebrite] Sync failed for Stroke Group {pair.Key}", ex, typeof(HivebritePublishQueue));
                    result = new StrokeGroupSyncResult
                    {
                        StrokeGroupId = pair.Key.ToString(),
                        Status = StrokeGroupSyncStatus.Failed,
                        Message = ex.Message,
                        FinishedUtc = DateTime.UtcNow,
                    };
                }

                result.Trigger = notification.ToString();

                if (result.AlreadyRunning && notification.Attempt < MaxAttempts)
                {
                    Queue.Enqueue(new PublishNotification
                    {
                        RootItemId = pair.Key.ToString(),
                        Deep = false,
                        TargetDatabase = pair.Value.Item1,
                        Language = notification.Language,
                        Mode = "Retry",
                        UserName = notification.UserName,
                        Attempt = notification.Attempt + 1,
                    });
                    continue;
                }

                AddRecent(result);
            }

            _lastRunUtc = DateTime.UtcNow;
        }

        private static void AddRecent(StrokeGroupSyncResult result)
        {
            lock (Recent)
            {
                Recent.AddFirst(result);
                while (Recent.Count > MaxRecentResults) Recent.RemoveLast();
            }
        }

        // ------------------------------------------------------------------ resolution

        public static IList<ID> ResolveStrokeGroups(PublishNotification notification, HivebriteSyncOptions options)
        {
            var result = new List<ID>();
            var database = Factory.GetDatabase(notification.TargetDatabase ?? options.ContentDatabase, false);
            if (database == null)
            {
                Log.Warn($"[Hivebrite] Database '{notification.TargetDatabase}' not found; {notification} ignored.", typeof(HivebritePublishQueue));
                return result;
            }

            Language language;
            if (!Language.TryParse(notification.Language ?? options.Language, out language)) language = Language.Parse(options.Language);

            using (new SecurityDisabler())
            {
                var groupsRoot = database.GetItem(Templates.StrokeGroup.RootPath, language);
                IEnumerable<Item> groups;

                if (string.IsNullOrEmpty(notification.RootItemId))
                {
                    if (!options.SyncAllOnSitePublish)
                    {
                        Log.Info($"[Hivebrite] Site-wide publish ignored (SyncAllOnSitePublish=false): {notification}", typeof(HivebritePublishQueue));
                        return result;
                    }
                    groups = AllStrokeGroups(groupsRoot);
                }
                else
                {
                    ID rootId;
                    if (!ID.TryParse(notification.RootItemId, out rootId)) return result;

                    var root = GetItemWithRetry(database, rootId, language);
                    if (root == null)
                    {
                        // Unpublished or deleted: its Hivebrite events are left as they are.
                        Log.Info($"[Hivebrite] {rootId} is not in '{database.Name}' after the publish (unpublished/deleted?); nothing sent.", typeof(HivebritePublishQueue));
                        return result;
                    }

                    groups = Affected(root, notification.Deep, groupsRoot);
                }

                foreach (var group in groups)
                {
                    if (StrokeGroupEventMapper.IsSyncEnabled(group) && !result.Contains(group.ID))
                        result.Add(group.ID);
                }
            }

            Log.Info($"[Hivebrite] {notification}: {result.Count} Stroke Group(s) with Sync ticked queued.", typeof(HivebritePublishQueue));
            return result;
        }

        private static IEnumerable<Item> Affected(Item root, bool deep, Item groupsRoot)
        {
            // Inside the Stroke Groups tree.
            if (groupsRoot != null && (root.ID == groupsRoot.ID || groupsRoot.Axes.IsAncestorOf(root)))
            {
                var owner = OwningStrokeGroup(root);
                if (owner != null) return new[] { owner };
                return deep ? root.Axes.GetDescendants().Where(StrokeGroupEventMapper.IsStrokeGroup) : Enumerable.Empty<Item>();
            }

            // Above the Stroke Groups tree (e.g. Shared Content with subitems).
            if (groupsRoot != null && root.Axes.IsAncestorOf(groupsRoot))
                return deep ? AllStrokeGroups(groupsRoot) : Enumerable.Empty<Item>();

            // Calendar side: event / occurrences folder / occurrence.
            var calendarEvent = StrokeGroupEventMapper.GetOwningCalendarEvent(root);
            if (calendarEvent != null)
                return StrokeGroupEventMapper.GetStrokeGroupsForCalendarEvent(calendarEvent);

            // Folder of Calendar Events published with subitems.
            if (deep)
                return root.Axes.GetDescendants()
                    .Where(i => i.TemplateID == Templates.CalendarEvent.TemplateId || CalendarEventReader.IsCalendarEvent(i))
                    .SelectMany(StrokeGroupEventMapper.GetStrokeGroupsForCalendarEvent);

            return Enumerable.Empty<Item>();
        }

        private static IEnumerable<Item> AllStrokeGroups(Item groupsRoot) =>
            groupsRoot == null ? Enumerable.Empty<Item>() : groupsRoot.Axes.GetDescendants().Where(StrokeGroupEventMapper.IsStrokeGroup);

        private static Item OwningStrokeGroup(Item item)
        {
            for (var current = item; current != null; current = current.Parent)
            {
                if (StrokeGroupEventMapper.IsStrokeGroup(current)) return current;
                if (string.Equals(current.Paths.FullPath, Templates.StrokeGroup.RootPath, StringComparison.OrdinalIgnoreCase)) break;
            }
            return null;
        }

        /// <summary>The webhook may arrive a moment before the target database shows the item.</summary>
        private static Item GetItemWithRetry(Database database, ID id, Language language)
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                var item = database.GetItem(id, language);
                if (item != null) return item;
                if (attempt < 3) Thread.Sleep(TimeSpan.FromSeconds(1));
            }
            return null;
        }
    }
}
