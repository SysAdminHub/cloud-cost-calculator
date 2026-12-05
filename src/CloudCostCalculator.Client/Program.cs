using CloudCostCalculator.Client;
using CloudCostCalculator.Client.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// BaseAddress is ".../calc/", so relative calls like "api/stats" go to /calc/api/stats.
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<UsageTracker>();
builder.Services.AddScoped<ThemeService>();

await builder.Build().RunAsync();
