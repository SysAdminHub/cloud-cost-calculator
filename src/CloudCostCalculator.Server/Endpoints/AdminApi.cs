using System.Security.Claims;
using CloudCostCalculator.Server.Admin;
using CloudCostCalculator.Server.Legal;
using CloudCostCalculator.Server.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using QRCoder;

namespace CloudCostCalculator.Server.Endpoints;

/// <summary>
/// Admin area: pages under /admin, API under /api/admin.
/// Login = password + TOTP code. Before the first login the admin account is created on /admin/setup
/// with a one-time token from the log.
/// </summary>
public static class AdminApi
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string Policy = "admin";
    public const string LoginRateLimit = "admin-login";

    /// <summary>Every POST/DELETE to the admin API must carry this header. A foreign site cannot send it without a CORS preflight.</summary>
    public const string CsrfHeader = "X-Admin-Request";

    private const int MinPasswordLength = 12;
    private const string Issuer = "Cloud Cost Calculator";

    public sealed record SetupStartRequest(string? Token);
    public sealed record SetupStartResponse(string Secret, string QrCodeSvgDataUri);
    public sealed record SetupCompleteRequest(string? Token, string? Password, string? Code);
    public sealed record LoginRequest(string? Password, string? Code);
    public sealed record LegalText(string? Markdown);

    public static void AddAdminAuth(this IServiceCollection services)
    {
        services.AddAuthentication(Scheme).AddCookie(Scheme, options =>
        {
            // __Host- prefix: the browser only accepts the cookie over HTTPS, for this exact host and path "/".
            options.Cookie.Name = "__Host-ccc-admin";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;

            // Pages are redirected to the login form, API calls simply get 401/403.
            options.Events.OnRedirectToLogin = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                else ctx.Response.Redirect("/admin/login");
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorizationBuilder().AddPolicy(Policy, p => p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser());
    }

    /// <summary>
    /// Runs before routing for everything under /admin and /api/admin:
    /// strict security headers, and only the setup is reachable until an admin account exists.
    /// </summary>
    public static void UseAdminGate(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (!path.StartsWithSegments("/admin") && !path.StartsWithSegments("/api/admin"))
            {
                await next();
                return;
            }

            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XFrameOptions = "DENY";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'";

            var store = context.RequestServices.GetRequiredService<AdminStore>();
            var isSetup = path.StartsWithSegments("/admin/setup") || path.StartsWithSegments("/api/admin/setup");

            if (!store.IsConfigured && !isSetup)
            {
                // No admin yet: nothing but the setup is reachable.
                if (path.StartsWithSegments("/api")) context.Response.StatusCode = StatusCodes.Status404NotFound;
                else context.Response.Redirect("/admin/setup");
                return;
            }

            if (store.IsConfigured && isSetup)
            {
                // Setup is done once and then disabled for good.
                if (path.StartsWithSegments("/api")) context.Response.StatusCode = StatusCodes.Status404NotFound;
                else context.Response.Redirect("/admin/login");
                return;
            }

            await next();
        });
    }

    public static WebApplication MapAdmin(this WebApplication app)
    {
        var ui = Path.Combine(AppContext.BaseDirectory, "AdminUi");
        IResult Page(string file) => Results.File(Path.Combine(ui, file), "text/html; charset=utf-8");

        // ---------- Pages ----------
        app.MapGet("/admin/setup", () => Page("setup.html"));
        app.MapGet("/admin/login", () => Page("login.html"));
        app.MapGet("/admin", () => Page("admin.html")).RequireAuthorization(Policy);
        app.MapGet("/admin/log", () => Page("log.html")).RequireAuthorization(Policy);
        app.MapGet("/admin/legal", () => Page("legal.html")).RequireAuthorization(Policy);
        app.MapGet("/admin/feedback", () => Page("feedback.html")).RequireAuthorization(Policy);

        // ---------- Setup (only while no admin exists, see UseAdminGate) ----------
        var setup = app.MapGroup("/api/admin/setup").AddEndpointFilter(RequireCsrfHeader).RequireRateLimiting(LoginRateLimit);

        setup.MapPost("/start", (SetupStartRequest request, AdminStore store) =>
        {
            if (store.StartSetup(request.Token) is not { } secret) return Results.Unauthorized();

            var uri = Totp.BuildUri(secret, Issuer, "admin");
            using var qrData = new QRCodeGenerator().CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
            var svg = new SvgQRCode(qrData).GetGraphic(6);
            var dataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));
            return Results.Ok(new SetupStartResponse(secret, dataUri));
        });

        setup.MapPost("/complete", async (SetupCompleteRequest request, AdminStore store, HttpContext http) =>
        {
            if (request.Password is not { Length: >= MinPasswordLength })
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["password"] = [$"The password needs at least {MinPasswordLength} characters."]
                });

            if (!store.CompleteSetup(request.Token, request.Password, request.Code))
                return Results.Unauthorized();

            await SignInAsync(http);
            return Results.NoContent();
        });

        // ---------- Login / logout ----------
        app.MapPost("/api/admin/login", async (LoginRequest request, AdminStore store, HttpContext http) =>
        {
            if (!store.VerifyLogin(request.Password, request.Code)) return Results.Unauthorized();
            await SignInAsync(http);
            return Results.NoContent();
        }).AddEndpointFilter(RequireCsrfHeader).RequireRateLimiting(LoginRateLimit);

        app.MapPost("/api/admin/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(Scheme);
            return Results.NoContent();
        }).AddEndpointFilter(RequireCsrfHeader);

        // ---------- Protected admin API ----------
        var api = app.MapGroup("/api/admin").RequireAuthorization(Policy).AddEndpointFilter(RequireCsrfHeader);
        api.MapGet("/submissions", (Database db, int? limit) => db.ListSubmissions(Math.Clamp(limit ?? 500, 1, 5000)));
        api.MapDelete("/submissions/{id:long}", (long id, Database db) =>
            db.DeleteSubmission(id) ? Results.NoContent() : Results.NotFound());
        api.MapGet("/log", (Database db, int? days) => db.ListUsage(Math.Clamp(days ?? 30, 1, 3650)));
        api.MapGet("/feedback", (Database db, int? limit) => db.ListFeedback(Math.Clamp(limit ?? 500, 1, 5000)));
        api.MapDelete("/feedback/{id:long}", (long id, Database db) =>
            db.DeleteFeedback(id) ? Results.NoContent() : Results.NotFound());

        // Imprint and privacy policy (Markdown, stored in the data directory)
        api.MapGet("/legal/{page}", (string page, LegalStore legal) =>
            LegalStore.IsKnown(page) ? Results.Ok(new LegalText(legal.GetMarkdown(page) ?? "")) : Results.NotFound());
        api.MapPut("/legal/{page}", (string page, LegalText request, LegalStore legal) =>
        {
            if (!LegalStore.IsKnown(page)) return Results.NotFound();
            if (request.Markdown is { Length: > LegalStore.MaxLength })
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["markdown"] = [$"The text may have at most {LegalStore.MaxLength:N0} characters."]
                });
            legal.Save(page, request.Markdown ?? "");
            return Results.NoContent();
        });

        return app;
    }

    private static Task SignInAsync(HttpContext http) =>
        http.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], Scheme)));

    /// <summary>Rejects state-changing requests (anything but GET) without the custom header.</summary>
    private static async ValueTask<object?> RequireCsrfHeader(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && request.Headers[CsrfHeader] != "1")
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        return await next(context);
    }
}
