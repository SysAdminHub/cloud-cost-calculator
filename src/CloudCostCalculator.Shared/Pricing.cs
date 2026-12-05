namespace CloudCostCalculator.Shared;

public static class Pricing
{
    public static decimal ToMonthly(decimal price, BillingCycle billing) =>
        billing == BillingCycle.Yearly ? price / 12m : price;

    public static decimal MonthlyTotal(IEnumerable<SubmissionItemDto> items) =>
        items.Sum(i => ToMonthly(i.Price, i.Billing));
}
