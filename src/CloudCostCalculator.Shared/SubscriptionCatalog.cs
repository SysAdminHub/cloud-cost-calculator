namespace CloudCostCalculator.Shared;

/// <summary>
/// Built-in list of common subscriptions. Default prices are example values per month:
/// approximate German list prices in EUR and approximate US list prices in USD.
/// They only serve as a starting point - users can adjust every price.
/// </summary>
public static class SubscriptionCatalog
{
    /// <summary>When the example prices were last compared with the providers' price lists. Update it with the prices.</summary>
    public const string PricesUpdated = "December 2026";

    /// <summary>
    /// Service id for the visitor's own entries in a submission: all of them as one combined amount, without names.
    /// It is not part of the catalog and never shows up in the stats.
    /// </summary>
    public const string CustomId = "custom";

    public static IReadOnlyList<SubscriptionInfo> All { get; } =
    [
        //  id               name                                       category            EUR      USD
        new("google-one", "Google One (2 TB, incl. Google Photos)", "Storage & Photos", 9.99m, 9.99m,
            new("Immich", "Self-hosted photo and video backup with face recognition, albums and mobile apps - a close match for Google Photos.", "https://immich.app", Effort.Medium)),
        new("icloud-plus", "iCloud+ (200 GB)", "Storage & Photos", 2.99m, 2.99m,
            new("Nextcloud", "File sync, calendar, contacts and photo upload from your iPhone, all on your own server.", "https://nextcloud.com", Effort.Medium)),
        new("dropbox", "Dropbox Plus", "Storage", 11.99m, 11.99m,
            new("Nextcloud", "File sync and sharing with desktop and mobile clients, plus many add-on apps.", "https://nextcloud.com", Effort.Medium)),
        new("microsoft-365", "Microsoft 365 Personal", "Office", 10.00m, 9.99m,
            new("Nextcloud + Collabora Online", "Browser-based office suite for documents, spreadsheets and slides, integrated into Nextcloud.", "https://www.collaboraonline.com", Effort.Advanced)),
        new("notion", "Notion Plus", "Notes", 11.50m, 12.00m,
            new("AFFiNE", "Docs, whiteboards and databases in one workspace - an open-source take on Notion you can run yourself.", "https://affine.pro", Effort.Medium)),
        new("todoist", "Todoist Pro", "Tasks", 7.00m, 7.00m,
            new("Vikunja", "To-do lists, projects, Kanban boards and reminders, with a clean web UI and mobile apps.", "https://vikunja.io", Effort.Easy)),
        new("chatgpt-plus", "ChatGPT Plus", "AI", 23.00m, 20.00m,
            new("Open WebUI + Ollama", "A ChatGPT-like web interface for open models running on your own hardware. Smaller models, but your chats stay at home.", "https://openwebui.com", Effort.Medium)),
        new("netflix", "Netflix Standard", "Video", 13.99m, 17.99m,
            new("Jellyfin", "Free media server that streams your own movie and TV library to every device.", "https://jellyfin.org", Effort.Easy)),
        new("plex-pass", "Plex Pass", "Video", 6.99m, 6.99m,
            new("Jellyfin", "Fully free and open source - hardware transcoding, remote streaming and mobile apps without a paid pass.", "https://jellyfin.org", Effort.Easy)),
        new("spotify", "Spotify Premium", "Music", 11.99m, 11.99m,
            new("Navidrome", "Lightweight music server for your own collection, compatible with many Subsonic apps.", "https://www.navidrome.org", Effort.Easy)),
        new("audible", "Audible Premium", "Audiobooks", 9.95m, 14.95m,
            new("Audiobookshelf", "Audiobook and podcast server with mobile apps, progress sync and offline listening.", "https://www.audiobookshelf.org", Effort.Easy)),
        new("password-manager", "Password manager (1Password, Bitwarden, LastPass, ...)", "Passwords", 2.99m, 2.99m,
            new("Vaultwarden", "Lightweight Bitwarden-compatible password server - use the official Bitwarden apps and browser extensions.", "https://github.com/dani-garcia/vaultwarden", Effort.Medium)),
        new("ring-protect", "Ring Protect Basic", "Smart Home", 3.99m, 4.99m,
            new("Frigate", "Network video recorder with local AI object detection - camera recordings stay on your own disks.", "https://frigate.video", Effort.Advanced)),
        new("squarespace", "Squarespace Basic", "Website", 25.00m, 25.00m,
            new("Ghost", "Modern publishing platform for websites, blogs and newsletters - self-hosted with Docker.", "https://ghost.org", Effort.Medium)),
    ];

    private static readonly Dictionary<string, SubscriptionInfo> ById = All.ToDictionary(s => s.Id);

    public static SubscriptionInfo? Find(string id) => ById.GetValueOrDefault(id);
}
