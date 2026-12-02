using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Aha.Feature.Event.Models;
using Sitecore;
using Sitecore.Data;
using Sitecore.Data.Fields;
using Sitecore.Data.Items;
using Sitecore.Data.Managers;
using Sitecore.Links;
using Sitecore.Resources.Media;
using SG = Aha.Feature.Event.Templates.StrokeGroup.Fields;
using OccurrenceFields = Aha.Feature.Event.Templates.CalendarEventOccurrence.Fields;

namespace Aha.Feature.Event.Services
{
    /// <summary>
    /// Reads a Stroke Group item, its Calendar Event and the Calendar Event Occurrences into
    /// <see cref="NetworkEventRow"/>s (one per occurrence). Sitecore-only: no HTTP calls.
    ///
    ///   Stroke Group (Shared Content/Stroke Groups/a/...)
    ///     Calendar Event field ─► Calendar Event (Shared Content/Calendar/Calendar Events/...)
    ///                               └─ Occurrences / 2026-12-07 0630, 2027-01-04 0630, ...
    ///
    /// Field mapping (Stroke Group → network_event[...]):
    ///   title                 Group Name (fallback: display name)
    ///   description           disclaimer + Meeting Title + schedule + Agenda (+ Virtual Meeting Short Description) + contact
    ///   start_date / end_date occurrence Start Date / End Date, ISO 8601 with the event time zone's offset
    ///   timezone              Calendar Event Time Zone (IANA), fallback Stroke Group Time Zone
    ///   attendance_mode       in_person, or online when there is no meeting/group address but virtual meeting data
    ///   venue                 Meeting Location (fallback Meeting Title)
    ///   location[...]         Meeting Address 1/2, City, State, Zip (fallback Address 1/2, City, State, Zip), Latitude, Longitude
    ///   organizer             Group Name
    ///   contact_email         Primary Email Address → Group Email → Secondary Email Address
    ///   contact_phone_number  Primary Phone → Secondary Phone
    ///   external_registration_url  Website (only when RegistrationType = external_registration)
    ///   network_category_ids  Categories (Hivebrite id of each selected item)
    ///   topic_ids             Groups     (Hivebrite id of each selected item)
    /// </summary>
    public class StrokeGroupEventMapper
    {
        /// <summary>Fields on a Category/Group lookup item that may hold its Hivebrite id, in this order.</summary>
        public static readonly string[] HivebriteIdFieldNames =
            { "Hivebrite Id", "HivebriteId", "Hivebrite ID", "Id", "ID", "Value", "Code", "Key" };

        private static readonly string[] StateFieldNames = { "Abbreviation", "Code", "Value", "Text", "Title" };
        private static readonly string[] TextFieldNames = { "Value", "Code", "Key", "Text", "Title", "Name" };

        private readonly HivebriteSyncOptions _options;
        private readonly CalendarOccurrenceSyncService _occurrenceService = new CalendarOccurrenceSyncService();

        public StrokeGroupEventMapper(HivebriteSyncOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        // ------------------------------------------------------------------ stroke group

        public static bool IsStrokeGroup(Item item)
        {
            if (item == null) return false;
            if (item.TemplateID == Templates.StrokeGroup.TemplateId) return true;
            var template = TemplateManager.GetTemplate(item);
            return template != null && template.InheritsFrom(Templates.StrokeGroup.TemplateId);
        }

        public static bool IsSyncEnabled(Item strokeGroup) =>
            MainUtil.GetBool(FindField(strokeGroup, SG.Sync, SG.SyncName)?.Value, false);

        public static string GetName(Item strokeGroup)
        {
            var name = Text(strokeGroup, SG.GroupName);
            return string.IsNullOrEmpty(name) ? strokeGroup.DisplayName : name;
        }

        /// <summary>
        /// The Calendar Event selected in the Stroke Group's "Calendar Event" field. If that field is
        /// empty or doesn't point to a Calendar Event, the Calendar Event whose "Datasource Item
        /// Reference" points back to this Stroke Group is used (link database).
        /// </summary>
        public Item GetCalendarEvent(Item strokeGroup, out string note)
        {
            note = null;
            var field = strokeGroup.Fields[SG.CalendarEvent];
            var target = field == null || string.IsNullOrEmpty(field.Value) ? null : ((ReferenceField)field).TargetItem;

            if (target != null && CalendarEventReader.IsCalendarEvent(target))
                return target;

            if (target != null)
                note = $"'Calendar Event' points to {target.Paths.FullPath}, which is not a Calendar Event.";

            var referrer = FindCalendarEventByDatasource(strokeGroup);
            if (referrer != null)
            {
                note = (note == null ? string.Empty : note + " ") + $"Using {referrer.Paths.FullPath} (its Datasource Item Reference points to this Stroke Group).";
                return referrer;
            }

            note = note ?? "'Calendar Event' is empty and no Calendar Event references this Stroke Group.";
            return null;
        }

        private static Item FindCalendarEventByDatasource(Item strokeGroup)
        {
            var links = Globals.LinkDatabase?.GetReferrers(strokeGroup) ?? new ItemLink[0];
            return links
                .Where(l => l.SourceFieldID == Templates.CalendarEvent.Fields.DatasourceItemReference &&
                            string.Equals(l.SourceDatabaseName, strokeGroup.Database.Name, StringComparison.OrdinalIgnoreCase))
                .Select(l => strokeGroup.Database.GetItem(l.SourceItemID, strokeGroup.Language))
                .FirstOrDefault(CalendarEventReader.IsCalendarEvent);
        }

        // ------------------------------------------------------------------ occurrences

        /// <summary>All Calendar Event Occurrence items under the event (any folder depth), ordered by start.</summary>
        public IList<Item> GetOccurrences(Item calendarEvent)
        {
            var root = _occurrenceService.GetEventFolder(calendarEvent, create: false) ?? calendarEvent;
            return root.Axes.GetDescendants()
                .Where(i => i.TemplateID == Templates.CalendarEventOccurrence.TemplateId)
                .OrderBy(i => CalendarEventReader.GetDate(i, OccurrenceFields.StartDate) ?? DateTime.MaxValue)
                .ToList();
        }

        /// <summary>
        /// Hivebrite id of an occurrence, read from <paramref name="idDatabase"/> (master): the id is
        /// written to master after a publish, so the published (web) copy may not have it yet.
        /// </summary>
        public static string GetHivebriteId(Item occurrence, Database idDatabase)
        {
            var source = idDatabase == null || occurrence.Database.Name == idDatabase.Name
                ? occurrence
                : idDatabase.GetItem(occurrence.ID, occurrence.Language);
            return source == null ? string.Empty : (source[OccurrenceFields.ExternalReferenceId] ?? string.Empty).Trim();
        }

        /// <summary>
        /// Stroke Groups linked to a Calendar Event: its Datasource Item Reference, plus any Stroke Group
        /// whose "Calendar Event" field points to it.
        /// </summary>
        public static IList<Item> GetStrokeGroupsForCalendarEvent(Item calendarEvent)
        {
            var result = new List<Item>();

            var field = calendarEvent.Fields[Templates.CalendarEvent.Fields.DatasourceItemReference];
            var datasource = field == null || string.IsNullOrEmpty(field.Value) ? null : ((ReferenceField)field).TargetItem;
            if (IsStrokeGroup(datasource)) result.Add(datasource);

            var links = Globals.LinkDatabase?.GetReferrers(calendarEvent) ?? new ItemLink[0];
            foreach (var link in links.Where(l => l.SourceFieldID == SG.CalendarEvent &&
                                                  string.Equals(l.SourceDatabaseName, calendarEvent.Database.Name, StringComparison.OrdinalIgnoreCase)))
            {
                var group = calendarEvent.Database.GetItem(link.SourceItemID, calendarEvent.Language);
                if (IsStrokeGroup(group) && result.All(g => g.ID != group.ID)) result.Add(group);
            }

            return result;
        }

        /// <summary>The Calendar Event an item belongs to: itself, or the nearest Calendar Event ancestor (occurrences, folders).</summary>
        public static Item GetOwningCalendarEvent(Item item)
        {
            for (var current = item; current != null; current = current.Parent)
            {
                if (CalendarEventReader.IsCalendarEvent(current)) return current;
                if (current.Paths.FullPath.Length <= "/sitecore/content".Length) break;
            }
            return null;
        }

        /// <summary>
        /// Time zone (IANA) the occurrence wall-clock times are in: the Calendar Event's Time Zone,
        /// otherwise the Stroke Group's Time Zone droplink. null = unknown (dates sent without offset).
        /// </summary>
        public static string GetTimeZoneId(Item strokeGroup, Item calendarEvent)
        {
            var tz = calendarEvent == null ? null : CalendarEventReader.GetTimeZoneId(calendarEvent);
            if (tz != null) return tz;

            var lookup = Droplink(strokeGroup, SG.TimeZone);
            if (lookup == null)
                return RecurrenceEngine.NormalizeTimeZoneId(strokeGroup[SG.TimeZone]);

            return LookupTexts(lookup, TextFieldNames)
                .Select(RecurrenceEngine.NormalizeTimeZoneId)
                .FirstOrDefault(id => id != null);
        }

        // ------------------------------------------------------------------ mapping

        /// <summary>
        /// Group-level values shared by every occurrence (title, description, location, contact, ids).
        /// <paramref name="warnings"/> collects problems that don't stop the sync.
        /// </summary>
        public NetworkEventRow MapGroup(Item strokeGroup, Item calendarEvent, IList<string> warnings)
        {
            var hasMeetingAddress = !string.IsNullOrEmpty(Text(strokeGroup, SG.MeetingAddress1)) ||
                                    !string.IsNullOrEmpty(Text(strokeGroup, SG.MeetingCity));
            var hasGroupAddress = !string.IsNullOrEmpty(Text(strokeGroup, SG.Address1)) ||
                                  !string.IsNullOrEmpty(Text(strokeGroup, SG.City));
            var hasVirtual = !string.IsNullOrEmpty(Text(strokeGroup, SG.VirtualMeetingTitle)) ||
                             !string.IsNullOrEmpty(Text(strokeGroup, SG.VirtualMeetingStartTime)) ||
                             !string.IsNullOrEmpty(StripHtml(strokeGroup[SG.VirtualMeetingShortDescription]));
            var isVirtual = hasVirtual && !hasMeetingAddress && !hasGroupAddress;

            var name = GetName(strokeGroup);
            try
            {
                var row = new NetworkEventRow
                {
                    StrokeGroupId = strokeGroup.ID.ToString(),
                    StrokeGroupPath = strokeGroup.Paths.FullPath,
                    CalendarEventId = calendarEvent?.ID.ToString(),
                    Title = name,
                    Description = BuildDescription(strokeGroup, isVirtual),
                    Timezone = GetTimeZoneId(strokeGroup, calendarEvent),
                    RegistrationType = NullIfEmpty(_options.RegistrationType),
                    Public = NullIfEmpty(_options.Public),
                    AttendanceMode = isVirtual ? "online" : "in_person",
                    IsVirtual = isVirtual,
                    Venue = FirstNonEmpty(LookupOrText(strokeGroup, SG.MeetingLocation), Text(strokeGroup, SG.MeetingTitle)),
                    Lat = Number(strokeGroup, SG.Latitude),
                    Lng = Number(strokeGroup, SG.Longitude),
                    Organizer = name,
                    ContactEmail = FirstNonEmpty(Text(strokeGroup, SG.PrimaryEmailAddress), Text(strokeGroup, SG.GroupEmail), Text(strokeGroup, SG.SecondaryEmailAddress)),
                    ContactPhoneNumber = FirstNonEmpty(Text(strokeGroup, SG.PrimaryPhone), Text(strokeGroup, SG.SecondaryPhone)),
                    ExternalRegistrationUrl = LinkUrl(strokeGroup, SG.Website),
                    NetworkCategoryIds = HivebriteIds(FindField(strokeGroup, SG.Categories, SG.CategoriesName), SG.CategoriesName, warnings),
                    TopicIds = HivebriteIds(FindField(strokeGroup, SG.Groups, SG.GroupsName), SG.GroupsName, warnings),
                };



                if (hasMeetingAddress)
                {
                    row.Address = JoinNonEmpty(", ", Text(strokeGroup, SG.MeetingAddress1), Text(strokeGroup, SG.MeetingAddress2));
                    row.City = Text(strokeGroup, SG.MeetingCity);
                    row.State = StateText(strokeGroup, SG.MeetingState);
                    row.ZipCode = Text(strokeGroup, SG.MeetingZip);
                }
                else if (hasGroupAddress)
                {
                    row.Address = JoinNonEmpty(", ", Text(strokeGroup, SG.Address1), Text(strokeGroup, SG.Address2));
                    row.City = Text(strokeGroup, SG.City);
                    row.State = StateText(strokeGroup, SG.State);
                    row.ZipCode = Text(strokeGroup, SG.Zip);
                }

                if (row.Timezone == null)
                    warnings.Add("No time zone on the Calendar Event or Stroke Group: dates are sent without a UTC offset.");

                row.Cover = LoadCover(strokeGroup.Database, isVirtual ? FirstNonEmpty(_options.CoverImageVirtual, _options.CoverImageInPerson) : _options.CoverImageInPerson, warnings);

                return row;
            }
            catch (Exception ex)
            {
                return new NetworkEventRow();
            }
        }

        /// <summary>Copy of the group row with the occurrence's dates and Hivebrite id. null when it has no Start Date.</summary>
        public NetworkEventRow MapOccurrence(NetworkEventRow group, Item occurrence, Item calendarEvent)
        {
            var start = CalendarEventReader.GetDate(occurrence, OccurrenceFields.StartDate);
            if (start == null) return null;

            var end = CalendarEventReader.GetDate(occurrence, OccurrenceFields.EndDate);
            if (end == null || end.Value <= start.Value)
            {
                var schedule = calendarEvent == null ? null : CalendarEventReader.Read(calendarEvent);
                var duration = schedule != null && schedule.Duration > TimeSpan.Zero ? schedule.Duration : TimeSpan.FromHours(1);
                end = start.Value + duration;
            }

            var row = group.Clone();
            row.OccurrenceId = occurrence.ID.ToString();
            row.OccurrencePath = occurrence.Paths.FullPath;
            row.HivebriteEventId = NullIfEmpty(GetHivebriteId(occurrence, GetIdDatabase()));
            row.StartDate = FormatDate(start.Value, group.Timezone);
            row.EndDate = FormatDate(end.Value, group.Timezone);
            row.OccurrenceEndUtc = ToUtc(end.Value, group.Timezone);
            return row;
        }

        /// <summary>Database holding the Hivebrite ids (master).</summary>
        public Database GetIdDatabase() => Sitecore.Configuration.Factory.GetDatabase(_options.Database, false);

        /// <summary>ISO 8601 with the zone's offset at that moment, e.g. 2026-12-07T06:30:00-05:00.</summary>
        public static string FormatDate(DateTime wallClock, string tzId)
        {
            var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
            if (string.IsNullOrEmpty(tzId))
                return local.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

            var offset = local - RecurrenceEngine.ToUtc(local, tzId);
            return new DateTimeOffset(local, offset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        private static DateTime ToUtc(DateTime wallClock, string tzId) =>
            string.IsNullOrEmpty(tzId)
                ? DateTime.SpecifyKind(wallClock, DateTimeKind.Local).ToUniversalTime()
                : RecurrenceEngine.ToUtc(wallClock, tzId);

        private string BuildDescription(Item sg, bool isVirtual)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(_options.Disclaimer)) parts.Add(_options.Disclaimer.Trim());

            var meetingTitle = Text(sg, isVirtual ? SG.VirtualMeetingTitle : SG.MeetingTitle);
            if (!string.IsNullOrEmpty(meetingTitle)) parts.Add($"<strong>{Encode(meetingTitle)}</strong>");

            var schedule = isVirtual
                ? JoinNonEmpty(" ", Text(sg, SG.VirtualMeetingFrequency), TimeRange(Text(sg, SG.VirtualMeetingStartTime), Text(sg, SG.VirtualMeetingEndTime)))
                : JoinNonEmpty(" ", Text(sg, SG.MeetingFrequency), Text(sg, SG.MeetingDay), TimeRange(Text(sg, SG.MeetingStartTime), Text(sg, SG.MeetingEndTime)));
            if (!string.IsNullOrEmpty(schedule)) parts.Add("Meets: " + Encode(schedule));

            AddHtml(parts, sg[SG.Agenda]);
            if (isVirtual) AddHtml(parts, sg[SG.VirtualMeetingShortDescription]);

            var contact = JoinNonEmpty(" ", Text(sg, SG.PrimaryContactFirstName), Text(sg, SG.PrimaryContactLastName));
            if (!string.IsNullOrEmpty(contact)) parts.Add("Contact: " + Encode(contact));

            return string.Join("<br/>", parts);
        }

        // ------------------------------------------------------------------ cover picture

        private static readonly Dictionary<string, CoverPicture> CoverCache = new Dictionary<string, CoverPicture>();

        private static CoverPicture LoadCover(Database database, string pathOrId, IList<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(pathOrId)) return null;

            var item = database.GetItem(pathOrId.Trim());
            if (item == null)
            {
                warnings.Add($"Cover picture '{pathOrId}' not found in '{database.Name}'.");
                return null;
            }

            var key = item.ID + "|" + item.Statistics.Revision;
            lock (CoverCache)
            {
                CoverPicture cached;
                if (CoverCache.TryGetValue(key, out cached)) return cached;
            }

            var media = new MediaItem(item);
            using (var stream = media.GetMediaStream())
            {
                if (stream == null)
                {
                    warnings.Add($"Cover picture {item.Paths.FullPath} has no media blob.");
                    return null;
                }

                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    var cover = new CoverPicture
                    {
                        Bytes = buffer.ToArray(),
                        FileName = $"{item.Name}.{media.Extension}",
                        MimeType = string.IsNullOrEmpty(media.MimeType) ? "application/octet-stream" : media.MimeType,
                    };
                    lock (CoverCache) CoverCache[key] = cover;
                    return cover;
                }
            }
        }

        // ------------------------------------------------------------------ field helpers

        /// <summary>Field by ID if known, otherwise by name (Hivebrite section fields have no IDs yet).</summary>
        private static Field FindField(Item item, ID fieldId, string name) =>
            !ID.IsNullOrEmpty(fieldId) && item.Fields[fieldId] != null ? item.Fields[fieldId] : item.Fields[name];

        private static IList<string> HivebriteIds(Field field, string fieldName, IList<string> warnings)
        {
            var ids = new List<string>();
            if (field == null || string.IsNullOrEmpty(field.Value)) return ids;

            foreach (var raw in field.Value.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ID itemId;
                if (!ID.TryParse(raw, out itemId)) continue;

                var lookup = field.Item.Database.GetItem(itemId, field.Item.Language);
                if (lookup == null)
                {
                    warnings.Add($"{fieldName}: selected item {raw} not found.");
                    continue;
                }

                var hivebriteId = LookupTexts(lookup, HivebriteIdFieldNames).FirstOrDefault(IsHivebriteId);
                if (hivebriteId == null)
                    warnings.Add($"{fieldName}: '{lookup.DisplayName}' ({lookup.Paths.FullPath}) has no Hivebrite id " +
                                 $"(expected a numeric value in one of: {string.Join(", ", HivebriteIdFieldNames)}, or a numeric item name).");
                else if (!ids.Contains(hivebriteId))
                    ids.Add(hivebriteId);
            }
            return ids;
        }

        private static bool IsHivebriteId(string value) => !string.IsNullOrEmpty(value) && Regex.IsMatch(value, @"^\d+$");

        private static IEnumerable<string> LookupTexts(Item lookup, IEnumerable<string> fieldNames)
        {
            foreach (var name in fieldNames)
            {
                var value = lookup.Fields[name]?.Value;
                if (!string.IsNullOrWhiteSpace(value)) yield return value.Trim();
            }
            if (!string.IsNullOrWhiteSpace(lookup.DisplayName)) yield return lookup.DisplayName.Trim();
            yield return lookup.Name;
        }

        private static Item Droplink(Item item, ID fieldId)
        {
            var field = item.Fields[fieldId];
            if (field == null || string.IsNullOrEmpty(field.Value)) return null;
            ID id;
            return ID.TryParse(field.Value, out id) ? item.Database.GetItem(id, item.Language) : null;
        }

        private static string StateText(Item item, ID fieldId)
        {
            var lookup = Droplink(item, fieldId);
            return lookup == null ? Text(item, fieldId) : LookupTexts(lookup, StateFieldNames).FirstOrDefault();
        }

        /// <summary>Meeting Location has no field type: accept an item ID (→ display name) or plain text.</summary>
        private static string LookupOrText(Item item, ID fieldId)
        {
            var lookup = Droplink(item, fieldId);
            return lookup != null ? LookupTexts(lookup, TextFieldNames).FirstOrDefault() : StripHtml(item[fieldId]);
        }

        private static string LinkUrl(Item item, ID fieldId)
        {
            var field = item.Fields[fieldId];
            if (field == null || string.IsNullOrEmpty(field.Value)) return null;
            var link = (LinkField)field;
            if (link.IsInternal && link.TargetItem != null)
                return LinkManager.GetItemUrl(link.TargetItem, new Sitecore.Links.UrlBuilders.ItemUrlBuilderOptions { AlwaysIncludeServerUrl = true });
            return NullIfEmpty(link.GetFriendlyUrl());
        }

        private static string Number(Item item, ID fieldId)
        {
            double value;
            return double.TryParse(item[fieldId], NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value != 0
                ? value.ToString(CultureInfo.InvariantCulture)
                : null;
        }

        private static string Text(Item item, ID fieldId) => (item[fieldId] ?? string.Empty).Trim();

        private static void AddHtml(List<string> parts, string html)
        {
            if (!string.IsNullOrWhiteSpace(StripHtml(html))) parts.Add(html.Trim());
        }

        private static string StripHtml(string html) =>
            string.IsNullOrEmpty(html) ? string.Empty : System.Net.WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")).Trim();

        private static string Encode(string text) => System.Net.WebUtility.HtmlEncode(text);

        private static string TimeRange(string start, string end) =>
            string.IsNullOrEmpty(start) ? end : string.IsNullOrEmpty(end) ? start : $"{start} - {end}";

        private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        private static string JoinNonEmpty(string separator, params string[] values) =>
            string.Join(separator, values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()));

        private static string NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
