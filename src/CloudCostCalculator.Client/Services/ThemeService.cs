using Microsoft.JSInterop;

namespace CloudCostCalculator.Client.Services;

public sealed class ThemeService(IJSRuntime js)
{
    public ValueTask<string> GetAsync() => js.InvokeAsync<string>("appTheme.get");

    public ValueTask SetAsync(string theme) => js.InvokeVoidAsync("appTheme.set", theme);
}
