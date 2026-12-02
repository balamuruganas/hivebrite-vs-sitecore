using Sitecore.Data;

namespace Aha.Feature.Event
{
    public struct Templates
    {
        public struct Event
        {
            public static ID ID = ID.Parse("{4D3EFF2F-8488-44F4-80BB-ADFF3B340847}");
            public struct IndexFields
            {
                public const string IsTBD = "is_tbd_b";
                public const string NoDates = "no_dates_b";
                public const string EventStartDate = "start date_tdt";
                public const string EventTitle = "title_t";
                public const string EventLocation = "location_name_t";
                public const string EventEndDate = "end date";
                public const string EventCity = "event_city_t";
                public const string EventState = "event_state_t";
                public const string EventZip = "event_zip";
                public const string EventLongitude = "longitude";
                public const string EventLatitude = "latitude";
                public const string EventId = "event_id_t";
                public const string SourceTypeId = "source_type_t";
            }

            public struct Fields
            {
                public static readonly ID Longitude = new ID("{38732912-D8C3-46C3-9E23-6933552429FA}");
                public static readonly ID Latitude = new ID("{1DF37811-7355-4EE2-B1C7-ECBD6BE8DF44}");
                public static readonly ID EventZipCode = new ID("{7951C868-D2B6-497D-B139-03465CF7A0BC}");
                public static readonly ID EventZipCodeOverride = new ID("{96040324-8C35-413E-AFA0-7A64DF09174E}");
                public static readonly ID EventLocation = new ID("{3D970A30-89D1-4783-BD86-9912699FDAB0}");
                public static readonly ID EventId = new ID("{B968B227-8664-4CD1-BB50-07C9821BB00E}");
                public static readonly ID SourceTypeId = new ID("{C225C841-3E45-405C-BA3A-41B729B6761F}");
                public static readonly ID EventCity = new ID("{AAA63EB4-3699-432A-9793-74345348FDF1}");
                public static readonly ID EventState = new ID("{8984E125-6F7A-486A-A182-682221D0CD99}");
                public static readonly ID Status = new ID("{7A596374-7683-4FFE-B93C-FCA63437408E}");
            }
        }

        public struct EventPromo
        {
            public static ID EventRoot = ID.Parse("{D20897CB-4DF2-4593-9AE3-117BE39597F8}");

            //Rendering Parameters
            public struct Fields
            {
                public static readonly ID EventCount = new ID("{5B009421-9CAC-47F2-B65A-D458526E311C}");
                public static readonly string EventCountFieldName = "Event Count";

                public static readonly ID ZipCodeOverride = new ID("{F4CA105C-ACE4-47AD-9913-BFC954941388}");
                public static readonly string ZipCodeOverrideFieldName = "ZipCode Override";

                public static readonly ID SearchRadius = new ID("{2AE6B186-DB09-4002-A063-2D253D065347}");
                public static readonly string SearchRadiusFieldName = "Search Radius";

                public static readonly ID EventTeaser = new ID("{CCC406FE-833F-429A-82C7-690A571AFA39}");
                public static readonly string EventTeaserFieldName = "Event Teaser";

                public static readonly ID EventDisplayType = new ID("{DDC08FEF-FB3A-4A45-8E6D-AD77470BB63E}");
                public static readonly string EventDisplayTypeFieldName = "Event Display Type";

                public static readonly ID EventFullWidthListDisplay = new ID("{A689EEF6-8123-441F-A649-F5558B5D7FD2}");
                public static readonly ID EventContainedListDisplay = new ID("{B9875BE8-219C-41ED-8D63-F183AC04F364}");
                public static readonly ID EventCardViewDisplay = new ID("{48A60A15-5196-49DD-B581-1BF7B141D09B}");

            }
        }

        public struct LocalPage
        {
            public static ID ID = ID.Parse("{05AE6451-D9EE-402D-A2FF-CDB8DF2B88B5}");

            public struct Fields
            {
                public static readonly ID AffiliateDivision = new ID("{BC49716F-DC3C-42AE-BA15-2B8CC525C837}");
                public static readonly ID AffiliateEvents = new ID("{57A1F4ED-7563-42AA-8BCE-571AA668DB44}");
            }
        }

        public struct Division
        {
            public static ID ID = new ID("{70387B50-1559-4A0B-AB44-3E25AF245B51}");
            public struct Fields
            {
                public static readonly ID Zip = new ID("{53DE8531-E8F5-4471-96FB-F1E802E3C570}");
            }
        }
        public struct WebinarSearchBox
        {
            public static ID ID = ID.Parse("{18FC4BAD-F6FA-49AD-BC00-075DB335BB21}");

            public struct Fields
            {
                public static readonly ID Title = new ID("{67E6DD60-F8A6-452B-AEB2-4A1B77E08A51}");
                public static readonly ID SubTitle = new ID("{9437A095-64E8-4918-90B7-196B5067515D}");
                public static readonly ID Image = new ID("{45E3DF1B-7408-4678-AA72-2669BEA2200F}");
                public static readonly ID CategoryDefaultText = new ID("{ABAE75CD-3D62-467D-ADA4-9EA3D4F7B1CD}");
                public static readonly ID Categories = new ID("{1EF14F04-D57B-4A0D-BDA7-20FEB579FE4C}");
                public static readonly ID SearchButtonText = new ID("{C640075A-337C-489B-A07B-9C5C62A98FA9}");
            }
        }

        public struct SearchBox
        {
            public static ID ID = new ID("{595E9AC2-1E47-497D-9898-97BCC357C193}");

            public struct Fields
            {
                public static readonly ID SearchPage = new ID("{82A4BF1D-2BE9-421D-8A22-AD44320C00DB}");
                public static readonly ID PlaceholderText = new ID("{77871726-3EF0-40C0-8C03-9E0A6288BF98}");
            }
        }
        public readonly struct WebinarCoveoSearchHubSettings
        {
            public static readonly ID ID = ID.Parse("{10F23816-9A02-4B52-9B06-3DC06C14212F}");
            public readonly struct Fields
            {
                public static readonly ID SearchHubType = ID.Parse("{585BD954-2B95-4C52-BAF0-ABA62B66177B}");
                public static readonly ID SecretKeyName = ID.Parse("{875BAC2A-90A5-4849-A75F-11D6B89BE8FC}");
                public static readonly ID SearchHubName = ID.Parse("{5933DC88-CB38-43C0-B449-6BAD9CD01033}");
                public static readonly ID IndexName = ID.Parse("{B1024639-F3A8-4390-8B54-971D44B5400E}");
                public static readonly ID TemplateId = ID.Parse("{86E3C375-7726-47CC-B87B-DDE0F9DB04F7}");
                public static readonly ID SeachBoxSettings = ID.Parse("{6CE1E3B4-F049-4022-95ED-9E62CC87EB0D}");
                public static readonly ID Facets = ID.Parse("{9E5EF19E-02F9-4B30-B63C-5D3BC6E7E7FD}");
            }
        }

        public struct Webinar
        {
            public static ID ID = new ID("{B9B93F2B-65B8-47B0-9D31-80519B4F2D32}");

            public struct Fields
            {
                public static readonly ID Categories = new ID("{B6D1425D-353C-4A08-876C-2D948504A76E}");
                public static readonly ID RegistrationLink = new ID("{8D1B912D-2EB4-4E0E-BFF9-6123D43D9C6C}");
            }
        }
        /// <summary>
        /// /sitecore/templates/Feature/Event/Hivebrite/Hivebrite Settings
        /// Item: /sitecore/content/Global Settings/Hivebrite Client Settings
        /// </summary>
        public static class HivebriteSettings
        {
            public static readonly ID TemplateId = new ID("{D689D682-A5AF-450A-9B5F-6386109F1A93}");
            public const string ItemPath = "/sitecore/content/Global Settings/Hivebrite Client Settings";

            public static class Fields
            {
                public static readonly ID BaseUrl = new ID("{A139E36A-5C1F-444F-9D63-5FFC19123EE2}");
                public static readonly ID TokenUrl = new ID("{F3D1F359-9966-4B52-A791-2C9F822FF36F}");
                public static readonly ID NetworkEventUrl = new ID("{0D8E13FF-F494-4A05-91AA-4CD0FB1F952C}");
                public static readonly ID ClientId = new ID("{02EAFFE2-8A55-4B54-A134-3D8AF38102D0}");
                public static readonly ID ClientSecret = new ID("{64E118F1-1D9A-4529-9FD1-8B71747A9F36}");
                public static readonly ID Scope = new ID("{9AAD3CEE-8864-425E-B8DB-25254163D6C3}");
                public static readonly ID AdminEmail = new ID("{7739C4A1-B9F5-4216-823B-9875555F4123}");
                public static readonly ID Password = new ID("{31DB5A36-FD5A-461E-B75C-F5334EAF0947}");
                public static readonly ID MaxRetries = new ID("{9E85A0D6-FB89-4C6D-A2C7-6DB494FF1597}");
                public static readonly ID DelayMilliseconds = new ID("{76643593-1167-4F72-B464-2E20E91E9B42}");
            }
        }

        /// <summary>Calendar (parent of the events), e.g. "Shared Content/Calendar/Calendar Events".</summary>
        public static class CalendarItem
        {
            public static readonly ID TemplateId = new ID("{87B8E9AF-B49B-4BEB-820C-854588A2B817}");
        }

        /// <summary>
        /// Folder that groups Calendar Events below the Calendar – used for the source folder
        /// and for the letter folders under it:
        ///   Calendar Events / Stroke Groups / a / {Calendar Event}
        /// Insert options: Calendar Event Folder, Calendar Event.
        /// </summary>
        public static class CalendarEventFolder
        {
            // TODO: replace with the ID of /sitecore/templates/Feature/Event/Calendar/.../Calendar Event Folder
            public static readonly ID TemplateId = new ID("{00000000-0000-0000-0000-000000000000}");
        }

        /// <summary>
        /// Folder created under each Calendar Event that holds its occurrences, optionally split
        /// into year folders (same template):
        ///   {Event} / Occurrences / 2026 / 2026-12-07-1200
        /// Insert options: Calendar Event Occurrence Folder, Calendar Event Occurrence.
        /// </summary>
        public static class CalendarEventOccurrenceFolder
        {
            public static readonly ID TemplateId = new ID("{23BACE65-B688-497D-9548-E4AF0B450F97}");
            public const string DefaultItemName = "Occurrences";
        }

        /// <summary>/sitecore/templates/Feature/Event/Calendar/Content Types/Calendar Event</summary>
        public static class CalendarEvent
        {
            public static readonly ID TemplateId = new ID("{F72BD9A9-C224-4784-8124-909667D8B5AB}");

            public static class Fields
            {
                // Dates
                public static readonly ID StartDate = new ID("{82C3371C-4D85-4070-83F2-F49E00EF8CEF}");
                public static readonly ID EndDate = new ID("{73E4BDB8-54C4-411F-A183-8AE997C0B5FC}");

                // Event
                /// <summary>Left empty – not read or written by this module.</summary>
                public static readonly ID EventId = new ID("{BC442045-C13C-4B85-9F5F-16B2C2CFE788}");

                /// <summary>
                /// Reference to the source item (e.g. the Stroke Group) the event was created from.
                /// Replaces the old "Url" field ({56053474-639E-4591-8CAB-CD5F9990A3F6}).
                /// </summary>
                public static readonly ID DatasourceItemReference = new ID("{C0DC5174-080B-4F7A-9790-11992E270271}");
                public static readonly ID Duration = new ID("{CED556C2-8D45-4AE0-925E-25A5011910BE}");
                public static readonly ID IsActive = new ID("{BFAC7A5F-0A66-4431-89E7-FA8CAC84CEC1}");

                // Recurrence
                public static readonly ID IsRecurring = new ID("{5ECA79E9-E4DC-4EE2-8E32-EB62AD72F537}");
                public static readonly ID Frequency = new ID("{5FA18D21-CA09-469A-A998-683BCD7483B1}");     // Droplink
                public static readonly ID DayOfTheWeek = new ID("{B29952AA-CEC2-4387-A3ED-4CD0E2A2B947}");  // Checklist
                public static readonly ID Interval = new ID("{39FEFCD7-3B84-4D66-A439-A5DD25851976}");      // Droplink
                public static readonly ID Until = new ID("{E95E3E4F-DB9F-484A-9832-0B88CC789BC6}");
                public static readonly ID DayOfTheMonth = new ID("{C99CCDDA-8B74-44BF-A60E-5F09A9467B98}"); // Checklist

                /// <summary>
                /// Weeks of the Month (First, Second, Third, Forth, Last) – NOT on the template yet.
                /// Add a Checklist/Droplink field with source "Weeks of the Month" and put its ID here;
                /// until then the field is looked up by one of <see cref="WeekOfTheMonthNames"/>.
                /// </summary>
                public static readonly ID WeekOfTheMonth = null;

                /// <summary>
                /// Time Zone of the event (Single-Line Text). Accepts an IANA id
                /// ("Europe/Copenhagen", "America/New_York"), a Windows id ("Eastern Standard Time")
                /// or a Windows display name ("(UTC-05:00) Eastern Time (US &amp; Canada)").
                /// </summary>
                public static readonly ID TimeZone = new ID("{DF993BD7-E149-4DA6-9E0C-3A09F6C858C1}");
                public static readonly string[] WeekOfTheMonthNames =
                    { "WeekOfTheMonth", "WeeksOfTheMonth", "Week Of The Month", "Weeks Of The Month" };
            }

            /// <summary>Datasource folders of the lookup fields (for reference / validation).</summary>
            public static class Sources
            {
                public static readonly ID Frequency = new ID("{2851E1DA-8D9D-4606-A573-697593602AED}");
                public static readonly ID DayOfTheWeek = new ID("{AE90AE5B-F7ED-437C-8F12-ABFE250A8B02}");
                public static readonly ID Interval = new ID("{1403B74D-BCC3-48C7-8FD2-99A6A2E26EC2}");
                public static readonly ID DayOfTheMonth = new ID("{2AC2685F-75E1-4ED6-93D0-D047205E2B1B}");
            }
        }

        /// <summary>/sitecore/templates/Feature/Event/Calendar/Content Types/Calendar Event Occurrence</summary>
        public static class CalendarEventOccurrence
        {
            public static readonly ID TemplateId = new ID("{FF2439BF-191D-4A60-97DA-0C23918BCE2E}");

            public static class Fields
            {
                // Dates (shared, same IDs as on Calendar Event – from _Start Date / _End Date)
                public static readonly ID StartDate = new ID("{82C3371C-4D85-4070-83F2-F49E00EF8CEF}");
                public static readonly ID EndDate = new ID("{73E4BDB8-54C4-411F-A183-8AE997C0B5FC}");

                // Event
                public static readonly ID Uid = new ID("{AB2A83A8-A3CE-4901-8E42-88F288703B43}");
                /// <summary>Not written by the sync (Event Id is left empty).</summary>
                public static readonly ID ExternalReferenceId = new ID("{47CD7915-AC4D-4027-A438-9ED3D1F77D30}");

                /// <summary>
                /// Copied by the sync from the Calendar Event's Datasource Item Reference (same field ID).
                /// </summary>
                public static readonly ID DatasourceItemReference = new ID("{C0DC5174-080B-4F7A-9790-11992E270271}");

                /// <summary>
                /// NOTE: second "End Date" field in the Event section (versioned). It duplicates the shared
                /// Dates/End Date by name, so item["End Date"] is ambiguous. The sync service writes both
                /// to keep them consistent – consider deleting this field from the template.
                /// </summary>
                public static readonly ID EventEndDate = new ID("{30F869A4-3A92-4C80-B978-CC32B3A77A1A}");
            }
        }
    }
}