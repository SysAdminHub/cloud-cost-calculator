using System.Globalization;
using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Client.Services;

/// <summary>One ticked service in a link: a catalog id, or the name of an own entry.</summary>
public sealed record LinkItem(string? ServiceId, string? CustomName, decimal Price, BillingCycle Billing);

/// <summary>Everything the calculator needs to show the same result again.</summary>
public sealed record LinkState(Currency Currency, List<LinkItem> Items, string? Setup);

/// <summary>
/// Keeps the calculator in the part of the address after "#", for example
/// <c>#c=EUR&amp;s=google-one:9.99:m,dropbox:119.88:y&amp;x=Disney%2B:8.99:m</c>.
/// Browsers never send that part to the server, so the result can be bookmarked and shared without storing anything.
/// </summary>
public static class CalculatorLink
{
    private const int MaxItems = 40;

    public static string Encode(LinkState state)
    {
        var parts = new List<string>();
        if (state.Items.Count == 0 && state.Setup is null) return "";

        parts.Add("c=" + state.Currency);

        var catalog = state.Items.Where(i => i.ServiceId is not null).Select(i => $"{i.ServiceId}:{Item(i)}");
        var custom = state.Items.Where(i => i.ServiceId is null).Select(i => $"{Uri.EscapeDataString(i.CustomName ?? "")}:{Item(i)}");
        if (catalog.Any()) parts.Add("s=" + string.Join(',', catalog));
        if (custom.Any()) parts.Add("x=" + string.Join(',', custom));
        if (state.Setup is not null) parts.Add("h=" + state.Setup);

        return string.Join('&', parts);
    }

    /// <summary>Reads a link back. Anything that does not fit is skipped instead of failing.</summary>
    public static LinkState? Decode(string? fragment)
    {
        if (string.IsNullOrWhiteSpace(fragment)) return null;

        var values = fragment.TrimStart('#').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0])
            .ToDictionary(g => g.Key, g => g.First()[1]);

        var currency = values.TryGetValue("c", out var c) && Enum.TryParse<Currency>(c, out var parsed) && Enum.IsDefined(parsed)
            ? parsed : Currency.EUR;

        var items = new List<LinkItem>();
        foreach (var entry in Split(values.GetValueOrDefault("s")))
        {
            if (ParseItem(entry) is not { } item || SubscriptionCatalog.Find(item.Key) is null) continue;
            if (items.Any(i => i.ServiceId == item.Key)) continue;
            items.Add(new LinkItem(item.Key, null, item.Price, item.Billing));
        }
        foreach (var entry in Split(values.GetValueOrDefault("x")))
        {
            if (ParseItem(entry) is not { } item) continue;
            items.Add(new LinkItem(null, Unescape(item.Key), item.Price, item.Billing));
        }

        return new LinkState(currency, items.Take(MaxItems).ToList(), values.GetValueOrDefault("h"));
    }

    private static string Item(LinkItem i) =>
        $"{i.Price.ToString("0.##", CultureInfo.InvariantCulture)}:{(i.Billing == BillingCycle.Yearly ? "y" : "m")}";

    private static IEnumerable<string> Split(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(MaxItems);

    private static (string Key, decimal Price, BillingCycle Billing)? ParseItem(string entry)
    {
        var f = entry.Split(':');
        if (f.Length != 3 || f[0].Length == 0) return null;
        if (!decimal.TryParse(f[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var price)) return null;
        var billing = f[2] == "y" ? BillingCycle.Yearly : BillingCycle.Monthly;
        return (f[0], price, billing);
    }

    private static string Unescape(string value)
    {
        try { return Uri.UnescapeDataString(value); }
        catch (UriFormatException) { return value; }
    }
}
