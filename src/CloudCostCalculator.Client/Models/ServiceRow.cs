using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Client.Models;

/// <summary>
/// One line in the calculator: either a service from the catalog or an entry the visitor added ("custom").
/// Holds what the visitor picked and typed; nothing of it leaves the browser unless they share it.
/// </summary>
public sealed class ServiceRow
{
    public const int MaxNameLength = 60;
    public const decimal MaxPrice = 100_000m;

    private static int _nextCustomKey;
    private decimal _price;
    private string _name;

    private ServiceRow(string key, SubscriptionInfo? info, string name, decimal price)
    {
        Key = key;
        Info = info;
        _name = name;
        _price = price;
    }

    public static ServiceRow FromCatalog(SubscriptionInfo info, Currency currency) =>
        new(info.Id, info, info.Name, info.DefaultMonthlyPrice(currency));

    /// <summary>A new own entry is ticked right away – the visitor added it because they pay for it.</summary>
    public static ServiceRow Custom(string name = "", decimal price = 0, BillingCycle billing = BillingCycle.Monthly) =>
        new($"custom-{++_nextCustomKey}", null, Clean(name), Math.Clamp(price, 0, MaxPrice))
        {
            Selected = true,
            Billing = billing,
            IsCustomPrice = true,
        };

    /// <summary>Stable key for Blazor's @key: the catalog id, or "custom-N".</summary>
    public string Key { get; }

    /// <summary>The catalog entry; null for an own entry.</summary>
    public SubscriptionInfo? Info { get; }

    public bool IsCustom => Info is null;

    public string Name
    {
        get => _name;
        set { if (IsCustom) _name = Clean(value); }
    }

    public string Category => Info?.Category ?? "Your own entry";

    public bool Selected { get; set; }
    public BillingCycle Billing { get; private set; } = BillingCycle.Monthly;

    /// <summary>True once the visitor typed a price; such a price is no longer replaced by example prices.</summary>
    public bool IsCustomPrice { get; private set; }

    /// <summary>Only the input field writes here, so every set is a user edit.</summary>
    public decimal Price
    {
        get => _price;
        set
        {
            _price = Math.Clamp(value, 0, MaxPrice);
            IsCustomPrice = true;
        }
    }

    public decimal MonthlyPrice => Pricing.ToMonthly(Price, Billing);

    /// <summary>Restores a price and billing cycle from a shared link.</summary>
    public void Restore(decimal price, BillingCycle billing)
    {
        Billing = billing;
        Price = price;
    }

    public void Reset(Currency currency)
    {
        if (Info is null) return;
        IsCustomPrice = false;
        Billing = BillingCycle.Monthly;
        _price = Info.DefaultMonthlyPrice(currency);
    }

    public void ApplyCurrency(Currency currency)
    {
        if (IsCustomPrice || Info is null) return;
        var monthly = Info.DefaultMonthlyPrice(currency);
        _price = Billing == BillingCycle.Yearly ? monthly * 12 : monthly;
    }

    /// <summary>Switching the cycle converts the price, so the total stays the same until the visitor enters the real price.</summary>
    public bool SetBilling(BillingCycle billing)
    {
        if (billing == Billing) return false;
        _price = billing == BillingCycle.Yearly ? Math.Round(_price * 12, 2) : Math.Round(_price / 12, 2);
        Billing = billing;
        return true;
    }

    private static string Clean(string? name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }
}
