using System;
using System.Collections.Generic;

namespace Aha.Feature.Event.Models
{
    /// <summary>
    /// Body of a Sitecore Webhook Event Handler call (JSON serialization), e.g. for publish:end:
    /// {
    ///   "EventName": "publish:end",
    ///   "PublisherOptions": {
    ///     "Deep": true, "LanguageName": "en", "Mode": "SingleItem", "PublishRelatedItems": false,
    ///     "RootItemId": "{...}", "SourceDatabaseName": "master", "TargetDatabaseName": "web",
    ///     "UserName": "sitecore\\admin", ...
    ///   },
    ///   "WebhookItemId": "{...}", "WebhookItemName": "Hivebrite publish"
    /// }
    /// Only the properties used here are mapped; deserialization is case-insensitive.
    /// </summary>
    public class SitecoreWebhookPayload
    {
        public string EventName { get; set; }
        public PublisherOptionsPayload PublisherOptions { get; set; }
        public string WebhookItemId { get; set; }
        public string WebhookItemName { get; set; }
    }

    public class PublisherOptionsPayload
    {
        public string RootItemId { get; set; }
        public bool Deep { get; set; }
        public string Mode { get; set; }
        public bool PublishRelatedItems { get; set; }
        public string SourceDatabaseName { get; set; }
        public string TargetDatabaseName { get; set; }
        public string LanguageName { get; set; }

        /// <summary>Not in the standard payload; accepted in case a custom serializer sends several.</summary>
        public List<string> Languages { get; set; }

        public string UserName { get; set; }
    }

    /// <summary>One published item (or site publish) waiting to be turned into Stroke Group syncs.</summary>
    public class PublishNotification
    {
        /// <summary>Published root item; null = site-wide publish.</summary>
        public string RootItemId { get; set; }
        public bool Deep { get; set; }
        public string TargetDatabase { get; set; }
        public string Language { get; set; }
        public string Mode { get; set; }
        public string UserName { get; set; }
        public DateTime ReceivedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>Set when a single Stroke Group is re-queued (it was busy).</summary>
        public int Attempt { get; set; }

        public override string ToString() =>
            $"publish:end {Mode} root={RootItemId ?? "(site)"} deep={Deep} target={TargetDatabase} lang={Language} by {UserName}";
    }
}
