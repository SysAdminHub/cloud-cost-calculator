using System.Globalization;
using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Client.Services;

public static class Money
{
    public static string Symbol(Currency currency) => currency == Currency.USD ? "$" : "€";

    public static string Format(decimal value, Currency currency) =>
        Symbol(currency) + value.ToString("N2", CultureInfo.InvariantCulture);
}
