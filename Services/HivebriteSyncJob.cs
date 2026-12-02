using System;
using System.Linq;
using System.Threading.Tasks;
using Aha.Feature.Event.Models;
using Microsoft.Extensions.DependencyInjection;
using Sitecore.DependencyInjection;
using Sitecore.Diagnostics;
using Sitecore.Jobs;

namespace Aha.Feature.Event.Services
{
    /// <summary>
    /// Runs "sync all Stroke Groups" as a Sitecore job, so the HTTP request returns at once and the
    /// sync is not cut off by request timeouts. One run at a time; the last summary is kept in memory
    /// (per server, lost on app pool recycle – the Sitecore log has the full history).
    ///
    /// Can also be called from a scheduled task / SPE:
    ///   [Aha.Feature.Event.Services.HivebriteSyncJob]::Start($false)
    /// </summary>
    public class HivebriteSyncJob
    {
        public const string JobName = "Hivebrite: sync all Stroke Groups";
        public const string JobCategory = "Hivebrite";

        private static readonly object StartLock = new object();
        private static HivebriteSyncSummary _current;

        public static bool IsRunning => JobManager.IsJobRunning(JobName);

        /// <summary>Starts the job; returns false when one is already running.</summary>
        public static bool Start(bool dryRun)
        {
            lock (StartLock)
            {
                if (IsRunning) return false;

                var summary = new HivebriteSyncSummary { StartedUtc = DateTime.UtcNow, DryRun = dryRun };
                _current = summary;

                var options = new DefaultJobOptions(JobName, JobCategory, "shell", new HivebriteSyncJob(), nameof(Run), new object[] { summary, dryRun })
                {
                    AtomicExecution = true,
                };
                JobManager.Start(options);
                return true;
            }
        }

        /// <summary>Copy of the current/last run, safe to serialize while the job is still adding results.</summary>
        public static HivebriteSyncSummary GetSnapshot()
        {
            var summary = _current;
            if (summary == null) return null;

            lock (summary.Results)
            {
                return new HivebriteSyncSummary
                {
                    StartedUtc = summary.StartedUtc,
                    FinishedUtc = summary.FinishedUtc,
                    DryRun = summary.DryRun,
                    Error = summary.Error,
                    Total = summary.Total,
                    Results = summary.Results.ToList(),
                };
            }
        }

        /// <summary>Job entry point (called by Sitecore on the job thread).</summary>
        public void Run(HivebriteSyncSummary summary, bool dryRun)
        {
            try
            {
                var service = ServiceLocator.ServiceProvider.GetRequiredService<IHivebriteStrokeGroupSyncService>();
                Task.Run(() => service.SyncAllAsync(summary, dryRun)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Log.Error("[Hivebrite] Sync all failed", ex, this);
                summary.Error = ex.Message;
            }
            finally
            {
                if (summary.FinishedUtc == null) summary.FinishedUtc = DateTime.UtcNow;
            }
        }
    }
}
