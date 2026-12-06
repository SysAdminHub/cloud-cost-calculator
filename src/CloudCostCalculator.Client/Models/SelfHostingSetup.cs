using System.Globalization;
using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Client.Models;

/// <summary>The visitor's self-hosted setup: starts from a preset, every value can be changed.</summary>
public sealed class SelfHostingSetup
{
    private decimal _hardware;
    private int _watts;
    private decimal _powerPrice;
    private decimal _vpsMonthly;
    private decimal _otherPerYear;

    public SelfHostingSetup(Currency currency) => ApplyPreset(SelfHosting.DefaultPreset, currency);

    public SelfHostingPreset Preset { get; private set; } = SelfHosting.DefaultPreset;

    /// <summary>True once the visitor changed a value; then a currency switch no longer replaces the values.</summary>
    public bool IsEdited { get; private set; }

    public bool IsHome => Preset.Kind == SetupKind.Home;

    public decimal Hardware { get => _hardware; set { _hardware = Math.Clamp(value, 0, 100_000); IsEdited = true; } }
    public int Watts { get => _watts; set { _watts = Math.Clamp(value, 0, 2_000); IsEdited = true; } }
    public decimal PowerPrice { get => _powerPrice; set { _powerPrice = Math.Clamp(value, 0, 10); IsEdited = true; } }
    public decimal VpsMonthly { get => _vpsMonthly; set { _vpsMonthly = Math.Clamp(value, 0, 10_000); IsEdited = true; } }
    public decimal OtherPerYear { get => _otherPerYear; set { _otherPerYear = Math.Clamp(value, 0, 100_000); IsEdited = true; } }

    /// <summary>Hardware is only counted at home; a VPS has no one-time cost.</summary>
    public decimal OneTimeCost => IsHome ? Hardware : 0;

    public decimal PowerPerYear => IsHome ? SelfHosting.PowerCostPerYear(Watts, PowerPrice) : 0;

    public decimal RunningPerYear => PowerPerYear + (IsHome ? 0 : VpsMonthly * 12) + OtherPerYear;

    public void ApplyPreset(SelfHostingPreset preset, Currency currency)
    {
        Preset = preset;
        _hardware = preset.Hardware(currency);
        _watts = preset.Watts;
        _powerPrice = SelfHosting.DefaultPowerPrice(currency);
        _vpsMonthly = preset.VpsMonthly(currency);
        _otherPerYear = 0;
        IsEdited = false;
    }

    public void ApplyCurrency(Currency currency)
    {
        if (!IsEdited) ApplyPreset(Preset, currency);
    }

    // ---------- Link (part after "#") ----------
    // Format: preset:hardware:watts:powerPrice:vpsMonthly:otherPerYear, e.g. "mini-pc:250:12:0.35:0:0"

    /// <summary>Null while the default preset is untouched, so the link stays short.</summary>
    public string? ToLink()
    {
        if (!IsEdited && Preset == SelfHosting.DefaultPreset) return null;
        return string.Join(':', Preset.Id, Num(_hardware), _watts, Num(_powerPrice), Num(_vpsMonthly), Num(_otherPerYear));
    }

    public void LoadLink(string? value, Currency currency)
    {
        var f = (value ?? "").Split(':');
        if (f.Length != 6 || SelfHosting.FindPreset(f[0]) is not { } preset) return;

        ApplyPreset(preset, currency);
        if (TryNum(f[1], out var hardware)) Hardware = hardware;
        if (int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var watts)) Watts = watts;
        if (TryNum(f[3], out var power)) PowerPrice = power;
        if (TryNum(f[4], out var vps)) VpsMonthly = vps;
        if (TryNum(f[5], out var other)) OtherPerYear = other;
    }

    private static string Num(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryNum(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}
