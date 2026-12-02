using System;
using System.Globalization;
using Aha.Feature.Event.Models;
using Sitecore;
using Sitecore.Configuration;
using Sitecore.Data;
using Sitecore.Data.Items;
using Sitecore.SecurityModel;
using Fields = Aha.Feature.Event.Templates.HivebriteSettings.Fields;

namespace Aha.Feature.Event.Services
{
    public interface IHivebriteSettingsProvider
    {
        /// <summary>Reads the settings item. Throws when the item cannot be found.</summary>
        HivebriteSettings GetSettings();
    }

    /// <summary>
    /// Reads <see cref="Templates.HivebriteSettings.ItemPath"/>.
    ///
    /// Database: the Sitecore setting "Aha.Feature.Event.Hivebrite.SettingsDatabase" when set,
    /// otherwise the context content database / context database (skipping "core"),
    /// otherwise "master", then "web". Scheduled agents have no useful context database,
    /// so they end up on master (CM) or web (CD).
    /// </summary>
    public class HivebriteSettingsProvider : IHivebriteSettingsProvider
    {
        public const string DatabaseSettingName = "Aha.Feature.Event.Hivebrite.SettingsDatabase";

        public HivebriteSettings GetSettings()
        {
            var database = ResolveDatabase();
            if (database == null)
                throw new InvalidOperationException("[Hivebrite] No Sitecore database available to read the Hivebrite settings from.");

            Item item;
            using (new SecurityDisabler())
            {
                item = database.GetItem(Templates.HivebriteSettings.ItemPath);
            }

            if (item == null)
                throw new InvalidOperationException(
                    $"[Hivebrite] Settings item '{Templates.HivebriteSettings.ItemPath}' not found in database '{database.Name}'.");

            if (item.TemplateID != Templates.HivebriteSettings.TemplateId)
                Sitecore.Diagnostics.Log.Warn(
                    $"[Hivebrite] Settings item {item.Paths.FullPath} is not based on the Hivebrite Settings template.", this);

            return Read(item);
        }

        public static HivebriteSettings Read(Item item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));

            var scope = Text(item, Fields.Scope);
            return new HivebriteSettings
            {
                BaseUrl = Text(item, Fields.BaseUrl),
                TokenUrl = Text(item, Fields.TokenUrl),
                NetworkEventUrl = Text(item, Fields.NetworkEventUrl),
                ClientId = Text(item, Fields.ClientId),
                ClientSecret = Text(item, Fields.ClientSecret),
                Scope = string.IsNullOrEmpty(scope) ? HivebriteSettings.DefaultScope : scope,
                AdminEmail = Text(item, Fields.AdminEmail),
                Password = item[Fields.Password], // not trimmed: whitespace may be part of a password
                MaxRetries = Integer(item, Fields.MaxRetries, HivebriteSettings.DefaultMaxRetries, 0, 10),
                DelayMilliseconds = Integer(item, Fields.DelayMilliseconds, HivebriteSettings.DefaultDelayMilliseconds, 0, 60000),
            };
        }

        private static Database ResolveDatabase()
        {
            var configured = Settings.GetSetting(DatabaseSettingName, string.Empty);
            if (!string.IsNullOrWhiteSpace(configured))
                return Factory.GetDatabase(configured, false);

            var db = Context.ContentDatabase ?? Context.Database;
            if (db != null && !db.Name.Equals("core", StringComparison.OrdinalIgnoreCase))
                return db;

            return Factory.GetDatabase("master", false) ?? Factory.GetDatabase("web", false);
        }

        private static string Text(Item item, ID fieldId) => (item[fieldId] ?? string.Empty).Trim();

        private static int Integer(Item item, ID fieldId, int fallback, int min, int max)
        {
            int value;
            if (!int.TryParse(item[fieldId], NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return fallback;
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
