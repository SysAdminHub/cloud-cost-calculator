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

/// <summary>How much work it is to run an alternative yourself – a rough guide for viewers, not a promise.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Effort>))]
public enum Effort
{
    /// <summary>One container, works out of the box.</summary>
    Easy,
    /// <summary>Several containers, a reverse proxy with HTTPS or some configuration.</summary>
    Medium,
    /// <summary>Needs special hardware, careful setup or regular care.</summary>
    Advanced
}

/// <param name="VideoUrl">Optional link to a video about this alternative on the channel.</param>
public sealed record SelfHostedAlternative(string Name, string Description, string Url, Effort Effort, string? VideoUrl = null);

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

// ---------- Feedback ----------

[JsonConverter(typeof(JsonStringEnumConverter<FeedbackKind>))]
public enum FeedbackKind
{
    /// <summary>A service that is missing from the catalog, optionally with a self-hosted alternative.</summary>
    SuggestService,
    /// <summary>An example price in the catalog that is out of date.</summary>
    WrongPrice
}

/// <summary>
/// Feedback from the calculator. Only short, structured fields – no email, no free-form message.
/// Website is a honeypot: a hidden field that people never fill in, but spam bots do.
/// </summary>
public sealed record FeedbackRequest(
    FeedbackKind Kind,
    string? ServiceName = null,
    string? Alternative = null,
    string? ServiceId = null,
    Currency Currency = Currency.EUR,
    decimal? CurrentPrice = null,
    string? Website = null)
{
    public const int MaxTextLength = 80;
}

public sealed record AdminFeedbackDto(
    long Id,
    string CreatedOn,
    FeedbackKind Kind,
    string? ServiceName,
    string? Alternative,
    string? ServiceId,
    Currency Currency,
    decimal? CurrentPrice);
