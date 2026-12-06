namespace CloudCostCalculator.Shared;

public enum SetupKind
{
    /// <summary>Own hardware at home: one-time purchase plus electricity.</summary>
    Home,
    /// <summary>Rented server: a monthly fee, no hardware, no electricity.</summary>
    Vps
}

/// <summary>A starting point for the self-hosting costs. All values are examples per currency and can be changed.</summary>
public sealed record SelfHostingPreset(
    string Id,
    string Name,
    string Description,
    SetupKind Kind,
    decimal HardwareEur,
    decimal HardwareUsd,
    int Watts,
    decimal VpsMonthlyEur,
    decimal VpsMonthlyUsd)
{
    public decimal Hardware(Currency currency) => currency == Currency.USD ? HardwareUsd : HardwareEur;
    public decimal VpsMonthly(Currency currency) => currency == Currency.USD ? VpsMonthlyUsd : VpsMonthlyEur;
}

/// <summary>
/// What self-hosting costs, to compare it with the cloud subscriptions.
/// The visitor's own time is deliberately not part of the numbers – the page explains it in a note instead.
/// </summary>
public static class SelfHosting
{
    public const int Years = 5;
    private const decimal HoursPerYear = 8760m;

    public static IReadOnlyList<SelfHostingPreset> Presets { get; } =
    [
        //  id               name                  description                                                         kind            HW EUR  HW USD  W   VPS EUR VPS USD
        new("raspberry-pi", "Raspberry Pi 5", "8 GB model with case, power supply and a 1 TB SSD", SetupKind.Home, 180m, 180m, 7, 0m, 0m),
        new("mini-pc", "Mini PC", "Intel N100 class, 16 GB RAM, 1 TB SSD – enough for most of the services here", SetupKind.Home, 250m, 250m, 12, 0m, 0m),
        new("own-hardware", "Hardware you own", "An old PC or NAS you already have – only the electricity counts", SetupKind.Home, 0m, 0m, 30, 0m, 0m),
        new("vps", "Rented VPS", "4 vCPU, 8 GB RAM, 80 GB disk – more disk space costs extra", SetupKind.Vps, 0m, 0m, 0, 8m, 12m),
    ];

    public static SelfHostingPreset DefaultPreset => Presets[1];

    public static SelfHostingPreset? FindPreset(string id) => Presets.FirstOrDefault(p => p.Id == id);

    /// <summary>Example electricity price per kWh: roughly the German average in EUR, the US average in USD.</summary>
    public static decimal DefaultPowerPrice(Currency currency) => currency == Currency.USD ? 0.17m : 0.35m;

    /// <summary>A device running 24/7: watts x 8,760 hours / 1,000 = kWh per year.</summary>
    public static decimal PowerCostPerYear(int watts, decimal pricePerKwh) => watts * HoursPerYear / 1000m * pricePerKwh;

    /// <summary>
    /// Compares the cloud costs with a self-hosted setup over <see cref="Years"/> years.
    /// The hardware is bought once at the start; everything else is a running cost.
    /// </summary>
    public static SavingsResult Compare(decimal cloudMonthly, decimal oneTime, decimal runningPerYear)
    {
        var selfHostedTotal = oneTime + runningPerYear * Years;
        var cloudTotal = cloudMonthly * 12 * Years;
        var runningMonthly = runningPerYear / 12;

        // The month in which the money saved every month has paid for the hardware.
        int? breakEven = cloudMonthly > runningMonthly
            ? Math.Max(1, (int)Math.Ceiling(oneTime / (cloudMonthly - runningMonthly)))
            : null;

        return new SavingsResult(selfHostedTotal, cloudTotal - selfHostedTotal, breakEven);
    }
}

/// <param name="SelfHostedTotal">Hardware plus all running costs over the whole period.</param>
/// <param name="Savings">Cloud total minus self-hosted total; negative when self-hosting costs more.</param>
/// <param name="BreakEvenMonth">Month in which self-hosting has paid for itself; null if it never does.</param>
public sealed record SavingsResult(decimal SelfHostedTotal, decimal Savings, int? BreakEvenMonth);
