using System;
using Sitecore;
using Sitecore.Buckets.Rules.Bucketing;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.Diagnostics;
using Sitecore.Rules.Actions;

namespace Feature.Event.Calendar.Buckets
{
    /// <summary>
    /// Bucket folder = year of the occurrence's own "Start Date" field.
    ///   /Occurrences/2027/2027-01-19 0530
    /// Action item Type: Feature.Event.Calendar.Buckets.OccurrenceStartDateYearPathAction, Feature.Event.Calendar
    /// </summary>
    public class OccurrenceStartDateYearPath<T> : RuleAction<T> where T : BucketingRuleContext
    {
        // /sitecore/templates/Feature/Event/Calendar/Content Types/Calendar Event Occurrence
        private static readonly ID OccurrenceTemplateId = new ID("{FF2439BF-191D-4A60-97DA-0C23918BCE2E}");

        // Calendar Event Occurrence > Dates > Start Date (shared)
        private static readonly ID StartDateFieldId = new ID("{82C3371C-4D85-4070-83F2-F49E00EF8CEF}");

        public override void Apply(T ruleContext)
        {
            Assert.ArgumentNotNull(ruleContext, nameof(ruleContext));

            var database = ruleContext.Database
                           ?? Context.ContentDatabase
                           ?? Factory.GetDatabase("master", false);
            var item = database?.GetItem(ruleContext.NewItemId);

            // Template from the item itself – NewItemTemplateId can be empty during a bucket Sync.
            var templateId = item != null ? item.TemplateID : ruleContext.NewItemTemplateId;

            Log.Info($"[Calendar.Bucket] Apply: item={ruleContext.NewItemId} path={item?.Paths.FullPath ?? "(not found)"} " +
                     $"template={templateId}", this);

            if (templateId != OccurrenceTemplateId)
                return;   // not an occurrence: leave the path to other rules / default

            var raw = item?[StartDateFieldId];
            var startDate = string.IsNullOrEmpty(raw)
                ? DateTime.MinValue
                : DateUtil.IsoDateToDateTime(raw, DateTime.MinValue);

            if (startDate == DateTime.MinValue)
            {
                ruleContext.ResolvedPath = ruleContext.CreationDate.ToString("yyyy");
                Log.Warn($"[Calendar.Bucket] {ruleContext.NewItemId}: Start Date empty -> creation year {ruleContext.ResolvedPath}", this);
                return;
            }

            ruleContext.ResolvedPath = startDate.ToString("yyyy");
            Log.Info($"[Calendar.Bucket] {item.Paths.FullPath}: Start Date {startDate:yyyy-MM-dd} -> {ruleContext.ResolvedPath}", this);
        }
    }

    /// <summary>Non-generic class for the action item's Type field.</summary>
    public class OccurrenceStartDateYearPathAction : OccurrenceStartDateYearPath<BucketingRuleContext>
    {
    }
}
