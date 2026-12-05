using CloudCostCalculator.Server.Legal;
using CloudCostCalculator.Server.Storage;
using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Server.Endpoints;

/// <summary>Public API under /calc/api.</summary>
public static class PublicApi
{
    public const string SubmitPolicy = "submit";
    public const string EventPolicy = "events";

    private const decimal MaxPrice = 100_000m;

    public static RouteGroupBuilder MapPublicApi(this RouteGroupBuilder api)
    {
        api.MapGet("/subscriptions", () => SubscriptionCatalog.All);

        api.MapPost("/submissions", (SubmissionRequest request, Database db) =>
        {
            var errors = Validate(request);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            // Totals are recalculated on the server; the client total only serves as a consistency check.
            var monthly = Math.Round(Pricing.MonthlyTotal(request.Items), 2);
            var yearly = Math.Round(Pricing.MonthlyTotal(request.Items) * 12, 2);
            if (Math.Abs(yearly - request.YearlyTotal) > 0.05m)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["yearlyTotal"] = ["The total does not match the selected services."]
                });

            var id = db.AddSubmission(request.Items, request.Currency, monthly, yearly);
            return Results.Created($"/calc/api/submissions/{id}", new SubmissionResponse(id, monthly, yearly, request.Currency));
        }).RequireRateLimiting(SubmitPolicy);

        api.MapGet("/stats", (Database db) => db.GetStats(top: 10));

        // Imprint and privacy policy: 404 until the operator has entered them on /admin/legal.
        api.MapGet("/legal/{page}", (string page, LegalStore legal) =>
            LegalStore.IsKnown(page) && legal.GetHtml(page) is { } html
                ? Results.Ok(new LegalPageDto(html))
                : Results.NotFound());

        // Usage log: only whitelisted values are stored (known page keys and catalog ids), never free text.
        api.MapPost("/events", (UsageEventRequest request, Database db) =>
        {
            string? target = request.Kind switch
            {
                UsageEventKind.PageView => TrackedPages.Normalize(request.Target),
                UsageEventKind.ServiceSelected or UsageEventKind.ServiceDeselected
                    => SubscriptionCatalog.Find(request.Target ?? "")?.Id,
                _ => null
            };
            if (target is null) return Results.BadRequest();

            db.CountEvent(request.Kind, target);
            return Results.NoContent();
        }).RequireRateLimiting(EventPolicy);

        // Unknown API routes must return 404 instead of falling back to the Blazor index.html.
        api.Map("{**rest}", () => Results.NotFound());

        return api;
    }

    private static Dictionary<string, string[]> Validate(SubmissionRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is not null && !Enum.IsDefined(request.Currency))
            errors["currency"] = ["Unknown currency."];

        if (request?.Items is not { Count: > 0 } items)
        {
            errors["items"] = ["Select at least one service."];
            return errors;
        }

        if (items.Count > SubscriptionCatalog.All.Count)
            errors["items"] = ["Too many services."];
        else if (items.Any(i => SubscriptionCatalog.Find(i.ServiceId) is null))
            errors["items"] = ["Unknown service."];
        else if (items.Select(i => i.ServiceId).Distinct().Count() != items.Count)
            errors["items"] = ["Each service may only appear once."];
        else if (items.Any(i => i.Price < 0 || i.Price > MaxPrice))
            errors["items"] = [$"Prices must be between 0 and {MaxPrice:0}."];
        else if (items.Any(i => !Enum.IsDefined(i.Billing)))
            errors["items"] = ["Unknown billing cycle."];

        return errors;
    }
}
