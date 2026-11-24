using System;
using System.Text.RegularExpressions;
using Sitecore;
using Sitecore.Buckets.Util;
using Sitecore.Data;
using Sitecore.Diagnostics;

namespace Feature.Event.Calendar.Buckets
{
    /// <summary>
    /// Global bucket folder path resolver (setting BucketConfiguration.DynamicBucketFolderPath).
    ///
    /// Calendar Event Occurrence items  ->  year folder:  Occurrences/2027/2027-01-21 0330
    ///   1. year from the item name ("2027-01-21 0330"; known at creation time, no DB lookup)
    ///   2. otherwise year of the item's Start Date field
    /// Every other bucketable item      ->  Sitecore's default resolver (rules in
    ///                                      Item Buckets Settings + BucketFolderPath setting).
    /// </summary>
    public class OccurrenceYearBucketFolderPath : IDynamicBucketFolderPath
    {
        // /sitecore/templates/Feature/Event/Calendar/Content Types/Calendar Event Occurrence
        private static readonly ID OccurrenceTemplateId = new ID("{FF2439BF-191D-4A60-97DA-0C23918BCE2E}");

        // Calendar Event Occurrence > Dates > Start Date
        private static readonly ID StartDateFieldId = new ID("{82C3371C-4D85-4070-83F2-F49E00EF8CEF}");

        private static readonly Regex YearPrefix = new Regex(@"^(?<year>(19|20)\d{2})-\d{2}-\d{2}", RegexOptions.Compiled);

        private readonly IDynamicBucketFolderPath _default = new BucketFolderPathResolver();

        public string GetFolderPath(Database database, string name, ID templateId, ID newItemId, ID parentItemId, DateTime creationDateOfNewItem)
        {
            if (templateId == OccurrenceTemplateId)
            {
                var year = YearFromName(name) ?? YearFromStartDate(database, newItemId);
                if (year != null)
                {
                    Log.Info($"[Calendar.Bucket] occurrence '{name}' ({newItemId}) -> {year}", this);
                    return year;
                }

                Log.Warn($"[Calendar.Bucket] occurrence '{name}' ({newItemId}): no year in name or Start Date, " +
                         $"using creation year {creationDateOfNewItem:yyyy}", this);
                return creationDateOfNewItem.ToString("yyyy");
            }

            return _default.GetFolderPath(database, name, templateId, newItemId, parentItemId, creationDateOfNewItem);
        }

        private static string YearFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var match = YearPrefix.Match(name.Trim());
            return match.Success ? match.Groups["year"].Value : null;
        }

        private static string YearFromStartDate(Database database, ID itemId)
        {
            var item = database?.GetItem(itemId);
            var raw = item?[StartDateFieldId];
            if (string.IsNullOrEmpty(raw)) return null;

            var date = DateUtil.IsoDateToDateTime(raw, DateTime.MinValue);
            return date == DateTime.MinValue ? null : date.ToString("yyyy");
        }
    }
}
