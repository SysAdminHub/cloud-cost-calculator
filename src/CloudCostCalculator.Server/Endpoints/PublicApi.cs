using CloudCostCalculator.Server.Legal;
using CloudCostCalculator.Server.Storage;
using CloudCostCalculator.Shared;

namespace CloudCostCalculator.Server.Endpoints;

/// <summary>Public API under /calc/api.</summary>
public static class PublicApi
{
    public const string SubmitPolicy = "submit";
    public const string EventPolicy = "events";
    public const string FeedbackPolicy = "feedback";

    private const decimal MaxPrice = 100_000m;
    /// <summary>The combined own entries: up to 10 entries with a yearly price of up to 12 x MaxPrice each.</summary>
    private const decimal MaxCustomTotal = MaxPrice * 12 * 10;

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

        // Feedback: "suggest a service" or "report a wrong price". Short structured fields only, no contact data.
        api.MapPost("/feedback", (FeedbackRequest request, Database db) =>
        {
            // Honeypot filled in -> almost certainly a bot. Answer as if it worked, but store nothing.
            if (!string.IsNullOrEmpty(request.Website)) return Results.NoContent();

            if (CleanFeedback(request) is not { } feedback)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["feedback"] = ["Please check your entries."]
                });

            db.AddFeedback(feedback);
            return Results.NoContent();
        }).RequireRateLimiting(FeedbackPolicy);

        // Unknown API routes must return 404 instead of falling back to the Blazor index.html.
        api.Map("{**rest}", () => Results.NotFound());

        return api;
    }

    /// <summary>Returns the feedback with trimmed texts and only the fields of its kind, or null if it is invalid.</summary>
    private static FeedbackRequest? CleanFeedback(FeedbackRequest request)
    {
        if (!Enum.IsDefined(request.Currency)) return null;

        switch (request.Kind)
        {
            case FeedbackKind.SuggestService:
                var name = CleanText(request.ServiceName);
                var alternative = CleanText(request.Alternative);
                if (name is not { Length: >= 2 }) return null;
                return new FeedbackRequest(FeedbackKind.SuggestService, name, alternative, Currency: request.Currency);

            case FeedbackKind.WrongPrice:
                if (SubscriptionCatalog.Find(request.ServiceId ?? "") is null) return null;
                if (request.CurrentPrice is < 0 or > MaxPrice) return null;
                return new FeedbackRequest(FeedbackKind.WrongPrice, ServiceId: request.ServiceId,
                    Currency: request.Currency, CurrentPrice: request.CurrentPrice);

            default:
                return null;
        }
    }

    /// <summary>One line of plain text: control characters removed, whitespace collapsed, length limited.</summary>
    private static string? CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = string.Join(' ', new string(text.Where(c => !char.IsControl(c)).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) return null;
        return clean.Length > FeedbackRequest.MaxTextLength ? clean[..FeedbackRequest.MaxTextLength] : clean;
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

        // Own entries arrive as one combined item (id "custom") - one more than the catalog size.
        if (items.Count > SubscriptionCatalog.All.Count + 1)
            errors["items"] = ["Too many services."];
        else if (items.Any(i => i.ServiceId != SubscriptionCatalog.CustomId && SubscriptionCatalog.Find(i.ServiceId) is null))
            errors["items"] = ["Unknown service."];
        else if (items.Select(i => i.ServiceId).Distinct().Count() != items.Count)
            errors["items"] = ["Each service may only appear once."];
        else if (items.Any(i => i.Price < 0 || i.Price > (i.ServiceId == SubscriptionCatalog.CustomId ? MaxCustomTotal : MaxPrice)))
            errors["items"] = [$"Prices must be between 0 and {MaxPrice:0}."];
        else if (items.Any(i => !Enum.IsDefined(i.Billing)))
            errors["items"] = ["Unknown billing cycle."];

        return errors;
    }
}
