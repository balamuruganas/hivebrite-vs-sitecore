using Sitecore.Configuration;

namespace Aha.Feature.Event.Services
{
    /// <summary>
    /// Sync behaviour, from the "Aha.Feature.Event.Hivebrite.*" settings in
    /// App_Config/Include/Feature/Feature.Event.Hivebrite.config.
    /// </summary>
    public class HivebriteSyncOptions
    {
        private const string Prefix = "Aha.Feature.Event.Hivebrite.";

        public const string DefaultDisclaimer =
            "It’s important that you use the contact information provided to check for meeting schedule changes before trying to attend any meeting.";

        /// <summary>
        /// Database the Hivebrite ids are read from and written to (occurrence External Reference Id,
        /// Calendar Event Event Id). Always master: ids written after a publish are not in web yet.
        /// </summary>
        public string Database { get; set; } = "master";

        /// <summary>
        /// Database the Stroke Group content is read from – the publish target, so only published
        /// content reaches Hivebrite. The publish:end webhook uses the target database of the publish.
        /// </summary>
        public string ContentDatabase { get; set; } = "web";

        /// <summary>
        /// Site-wide publishes (no root item: incremental / smart / republish) give no item list.
        /// true = sync every Stroke Group with Sync ticked; false = ignore them (publish the item instead).
        /// </summary>
        public bool SyncAllOnSitePublish { get; set; }

        /// <summary>Language the (versioned) Stroke Group fields are read in.</summary>
        public string Language { get; set; } = "en";

        /// <summary>network_event[registration_type]; empty = not sent (Hivebrite default).</summary>
        public string RegistrationType { get; set; } = string.Empty;

        /// <summary>network_event[public]: "true" / "false"; empty = not sent.</summary>
        public string Public { get; set; } = "true";

        /// <summary>Send published_at = now when an event is created (false = created unpublished).</summary>
        public bool PublishOnCreate { get; set; } = true;

        /// <summary>false = occurrences that already ended are neither created nor updated.</summary>
        public bool IncludePastOccurrences { get; set; }

        /// <summary>Delete Hivebrite events whose occurrence no longer exists in Sitecore.</summary>
        public bool DeleteRemovedEvents { get; set; } = true;

        /// <summary>Text put first in every description; empty = none.</summary>
        public string Disclaimer { get; set; } = DefaultDisclaimer;

        /// <summary>Media library path or ID of the cover picture for in-person events; empty = none.</summary>
        public string CoverImageInPerson { get; set; } = string.Empty;

        /// <summary>Media library path or ID of the cover picture for virtual events; empty = in-person image.</summary>
        public string CoverImageVirtual { get; set; } = string.Empty;

        public static HivebriteSyncOptions FromSettings()
        {
            var d = new HivebriteSyncOptions();
            return new HivebriteSyncOptions
            {
                Database = Settings.GetSetting(Prefix + "Database", d.Database),
                ContentDatabase = Settings.GetSetting(Prefix + "ContentDatabase", d.ContentDatabase),
                SyncAllOnSitePublish = Settings.GetBoolSetting(Prefix + "SyncAllOnSitePublish", d.SyncAllOnSitePublish),
                Language = Settings.GetSetting(Prefix + "Language", d.Language),
                RegistrationType = Settings.GetSetting(Prefix + "RegistrationType", d.RegistrationType),
                Public = Settings.GetSetting(Prefix + "Public", d.Public),
                PublishOnCreate = Settings.GetBoolSetting(Prefix + "PublishOnCreate", d.PublishOnCreate),
                IncludePastOccurrences = Settings.GetBoolSetting(Prefix + "IncludePastOccurrences", d.IncludePastOccurrences),
                DeleteRemovedEvents = Settings.GetBoolSetting(Prefix + "DeleteRemovedEvents", d.DeleteRemovedEvents),
                Disclaimer = Settings.GetSetting(Prefix + "Disclaimer", d.Disclaimer),
                CoverImageInPerson = Settings.GetSetting(Prefix + "CoverImage.InPerson", d.CoverImageInPerson),
                CoverImageVirtual = Settings.GetSetting(Prefix + "CoverImage.Virtual", d.CoverImageVirtual),
            };
        }
    }
}
