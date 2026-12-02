using System.Collections.Generic;
using Aha.Feature.Event.Services;
using Newtonsoft.Json;

namespace Aha.Feature.Event.Models
{
    /// <summary>
    /// One Hivebrite network event = one Calendar Event Occurrence of a Stroke Group.
    /// Values are already formatted for the multipart form (strings, ISO dates, "true"/"false").
    /// Replaces the CSV row of the bulk upload tool.
    /// </summary>
    public class NetworkEventRow
    {
        // --- Sitecore source (not sent) ---
        public string StrokeGroupId { get; set; }
        public string StrokeGroupPath { get; set; }
        public string CalendarEventId { get; set; }
        public string OccurrenceId { get; set; }
        public string OccurrencePath { get; set; }

        /// <summary>Existing Hivebrite event id (from the occurrence); empty = create.</summary>
        public string HivebriteEventId { get; set; }

        // --- Hivebrite form ---
        public string Title { get; set; }
        public string Description { get; set; }
        public string StartDate { get; set; }
        public string EndDate { get; set; }
        public string Timezone { get; set; }
        public string RegistrationType { get; set; } = "rsvp";
        public string Public { get; set; }
        public string AttendanceMode { get; set; }
        public string Venue { get; set; }
        public string Address { get; set; }
        public string City { get; set; }
        public string State { get; set; }
        public string ZipCode { get; set; }
        public string Lat { get; set; }
        public string Lng { get; set; }
        public string Organizer { get; set; }
        public string ContactEmail { get; set; }
        public string ContactPhoneNumber { get; set; }
        public string TotalTickets { get; set; } = "0";
        public string WebinarUrl { get; set; }
        public string ExternalRegistrationUrl { get; set; }
        public IList<string> NetworkCategoryIds { get; set; } = new List<string>();
        public IList<string> TopicIds { get; set; } = new List<string>();

        /// <summary>null = not sent (keeps Hivebrite's value), "" = unpublish, ISO date = publish.</summary>
        public string PublishedAt { get; set; }

        public bool IsVirtual { get; set; }

        /// <summary>Optional cover picture (media library); never serialized into API responses.</summary>
        [JsonIgnore]
        public CoverPicture Cover { get; set; }

        /// <summary>Shown in dry-run output instead of the image bytes.</summary>
        public string CoverPictureFile => Cover?.FileName;

        /// <summary>End of the occurrence in UTC (used to skip past occurrences; not sent).</summary>
        public System.DateTime? OccurrenceEndUtc { get; set; }

        public NetworkEventRow Clone()
        {
            var copy = (NetworkEventRow)MemberwiseClone();
            copy.NetworkCategoryIds = new List<string>(NetworkCategoryIds ?? new List<string>());
            copy.TopicIds = new List<string>(TopicIds ?? new List<string>());
            return copy;
        }
    }
}
