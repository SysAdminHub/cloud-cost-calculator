using System.Threading.RateLimiting;
using CloudCostCalculator.Server.Admin;
using CloudCostCalculator.Server.Storage;
using CloudCostCalculator.Server.Endpoints;
using CloudCostCalculator.Server.Legal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// ---------- Reverse proxy ----------
// Behind a reverse proxy, every request comes from the proxy's IP. When the forwarded header is trusted, the app takes
// the client IP from X-Forwarded-For instead (only the last entry, i.e. what the nearest proxy set).
// Only trust it when a proxy always sets this header - otherwise clients could fake their IP.
// The IP is only used for rate limiting in memory; it is never stored.
//   TRUST_FORWARDED_HEADERS=true/false  -> explicit setting, works everywhere
//   not set + BOTTLE_APP_ID present     -> running on Cloud in a Bottle, whose router always sets the header
var trustSetting = Environment.GetEnvironmentVariable("TRUST_FORWARDED_HEADERS");
var trustForwardedHeaders = string.IsNullOrWhiteSpace(trustSetting)
    ? !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BOTTLE_APP_ID"))
    : string.Equals(trustSetting, "true", StringComparison.OrdinalIgnoreCase);
if (trustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        options.ForwardLimit = 1;
        // The proxy's address is not known in advance (container network), so accept the header from any sender.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

// ---------- Database location ----------
var dataDir = Environment.GetEnvironmentVariable("BOTTLE_APP_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDir)) dataDir = "./data";
dataDir = Path.GetFullPath(dataDir);
Directory.CreateDirectory(dataDir);
builder.Services.AddSingleton(new Database(Path.Combine(dataDir, "calc.db")));
// Imprint and privacy policy: Markdown files in <data>/legal, edited on /admin/legal (not in Git - they contain personal details)
builder.Services.AddSingleton(new LegalStore(dataDir));

// ---------- Admin login ----------
// Credentials live in the data directory (admin.json). The keys that encrypt the login cookie are stored there too,
// so a restart or an update does not log the admin out.
builder.Services.AddSingleton(sp => new AdminStore(dataDir, sp.GetRequiredService<ILogger<AdminStore>>()));
builder.Services.AddDataProtection()
    .SetApplicationName("CloudCostCalculator")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")));
builder.Services.AddAdminAuth();

// ---------- Rate limits (in memory only, nothing is persisted) ----------
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(PublicApi.SubmitPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(PublicApi.EventPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
    // Feedback: 5 per 10 minutes per IP is plenty for a person, and keeps spam small.
    options.AddPolicy(PublicApi.FeedbackPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10) }));
    // Login and setup: 5 attempts per 15 minutes per IP against guessing passwords and codes.
    options.AddPolicy(AdminApi.LoginRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(15) }));
});

var app = builder.Build();

var db = app.Services.GetRequiredService<Database>();
db.Initialize();
app.Logger.LogInformation("Using database {Path}", db.FilePath);

if (trustForwardedHeaders)
{
    // Must run first, so rate limiting sees the real client IP.
    app.UseForwardedHeaders();
    app.Logger.LogInformation("Client IP is taken from X-Forwarded-For (rate limiting only).");
}

app.Services.GetRequiredService<AdminStore>().AnnounceSetupIfNeeded();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}

app.UseAdminGate();

// "/" and "/calc" (without trailing slash) redirect to the app root.
// A routed endpoint for "/calc" would also match "/calc/" and cause a redirect loop.
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value is "" or "/" or "/calc")
    {
        context.Response.Redirect("/calc/" + context.Request.QueryString);
        return;
    }
    await next();
});

// The Blazor client is published with StaticWebAssetBasePath=calc, so all its files live under /calc.
app.UseBlazorFrameworkFiles("/calc");
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", (Database database) =>
    database.Ping() ? Results.Ok(new { status = "ok" }) : Results.Problem("Database not reachable", statusCode: 503));

app.MapGroup("/calc/api").MapPublicApi();
app.MapAdmin();

// Client-side routes (/calc/stats, /calc/imprint, ...) are answered with the Blazor index.html.
app.MapFallbackToFile("calc/{*path:nonfile}", "calc/index.html");

app.Run();
