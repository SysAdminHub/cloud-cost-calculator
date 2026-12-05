using System.Net.Http.Json;
using CloudCostCalculator.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace CloudCostCalculator.Client.Services;

/// <summary>
/// Reports page views and (de)selected services to the usage log.
/// Only the event kind and the page key or service id are sent – no prices, no visitor data.
/// </summary>
public sealed class UsageTracker(HttpClient http, NavigationManager nav) : IDisposable
{
    private bool _started;

    public void Start()
    {
        if (_started) return;
        _started = true;
        nav.LocationChanged += OnLocationChanged;
        TrackPage(nav.Uri);
    }

    public void TrackService(string serviceId, bool selected) =>
        _ = SendAsync(new UsageEventRequest(selected ? UsageEventKind.ServiceSelected : UsageEventKind.ServiceDeselected, serviceId));

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => TrackPage(e.Location);

    private void TrackPage(string uri) =>
        _ = SendAsync(new UsageEventRequest(UsageEventKind.PageView, TrackedPages.Normalize(nav.ToBaseRelativePath(uri))));

    private async Task SendAsync(UsageEventRequest request)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/events", request);
        }
        catch
        {
            // The usage log must never break the app.
        }
    }

    public void Dispose() => nav.LocationChanged -= OnLocationChanged;
}
