using System.Text.Json.Serialization;

namespace CloudCostCalculator.Shared;

[JsonConverter(typeof(JsonStringEnumConverter<BillingCycle>))]
public enum BillingCycle
{
    Monthly,
    Yearly
}

/// <summary>Supported currencies. Amounts in different currencies are never added up or converted.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Currency>))]
public enum Currency
{
    EUR,
    USD
}

/// <summary>A cloud subscription from the catalog, with example monthly prices per currency and its self-hosted alternative.</summary>
public sealed record SubscriptionInfo(
    string Id,
    string Name,
    string Category,
    decimal DefaultMonthlyPriceEur,
    decimal DefaultMonthlyPriceUsd,
    SelfHostedAlternative? Alternative)
{
    public decimal DefaultMonthlyPrice(Currency currency) =>
        currency == Currency.USD ? DefaultMonthlyPriceUsd : DefaultMonthlyPriceEur;
}

public sealed record SelfHostedAlternative(string Name, string Description, string Url);

/// <summary>One selected service in an anonymous submission. Price refers to the chosen billing cycle.</summary>
public sealed record SubmissionItemDto(string ServiceId, decimal Price, BillingCycle Billing);

public sealed record SubmissionRequest(List<SubmissionItemDto> Items, decimal YearlyTotal, Currency Currency = Currency.EUR);

public sealed record SubmissionResponse(long Id, decimal MonthlyTotal, decimal YearlyTotal, Currency Currency);

public sealed record Amount(Currency Currency, decimal Value);

public sealed record ServiceCount(string ServiceId, string Name, int Count);

/// <summary>YearlySpend holds one sum per currency, because EUR and USD are never mixed.</summary>
public sealed record ReplaceableService(string ServiceId, string Name, string AlternativeName, int Count, List<Amount> YearlySpend);

public sealed record CurrencyStats(Currency Currency, int Submissions, decimal AverageYearlyTotal);

public sealed record StatsDto(
    int Submissions,
    List<CurrencyStats> ByCurrency,
    List<ServiceCount> MostCommon,
    ReplaceableService? MostReplaceable);

/// <summary>Usage events are only counted per day - no timestamps, amounts, IPs or other visitor data.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UsageEventKind>))]
public enum UsageEventKind
{
    PageView,
    ServiceSelected,
    ServiceDeselected
}

/// <summary>Target is the page ("/", "/stats", ...) for page views, or the service id for (de)selections.</summary>
public sealed record UsageEventRequest(UsageEventKind Kind, string Target);

public sealed record UsageCount(string Day, UsageEventKind Kind, string Target, int Count);

public static class TrackedPages
{
    public const string Other = "other";

    public static IReadOnlyList<string> All { get; } = ["/", "/stats", "/imprint", "/privacy"];

    /// <summary>Maps a base-relative path ("stats?x=1") to a known page key, so only a fixed set of values is stored.</summary>
    public static string Normalize(string? relativePath)
    {
        var path = "/" + (relativePath ?? "").Split('?', '#')[0].Trim('/').ToLowerInvariant();
        return All.Contains(path) ? path : Other;
    }
}

public sealed record AdminSubmissionDto(
    long Id,
    string CreatedOn,
    Currency Currency,
    decimal MonthlyTotal,
    decimal YearlyTotal,
    List<SubmissionItemDto> Items);

/// <summary>Imprint or privacy policy, rendered from the operator's Markdown on the server.</summary>
public sealed record LegalPageDto(string Html);
