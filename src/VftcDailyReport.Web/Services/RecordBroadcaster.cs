using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Web.Services;

/// <summary>
/// Live updates over SignalR at <c>/hubs/records</c>: every saved, edited or deleted record is announced as
/// "RecordChanged" so dashboards and entry pages refresh by themselves. Signed-in users only.
/// </summary>
[Authorize]
public sealed class RecordsHub : Hub;

/// <summary>
/// Tells everyone about a change: the open Blazor pages on this server (directly, no round trip) and any other
/// SignalR client connected to <see cref="RecordsHub"/> (an office TV display, a future phone app…).
/// </summary>
public sealed class RecordBroadcaster(IHubContext<RecordsHub> hub, ILogger<RecordBroadcaster> log)
{
    public event Action<RecordChange>? Changed;

    /// <summary>An admin changed the items or the तपसिल setup ("SetupChanged" to SignalR clients).</summary>
    public event Action<SetupChange>? SetupChanged;

    public Task PublishAsync(RecordChange change) => SendAsync(Changed, change, "RecordChanged");

    public Task PublishSetupAsync(SetupChange change) => SendAsync(SetupChanged, change, "SetupChanged");

    private async Task SendAsync<T>(Action<T>? listeners, T change, string method)
    {
        foreach (var handler in listeners?.GetInvocationList().Cast<Action<T>>() ?? [])
        {
            try { handler(change); }
            catch (Exception ex) { log.LogWarning(ex, "A live-update listener failed"); }
        }
        try
        {
            await hub.Clients.All.SendAsync(method, change);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not send the live update to SignalR clients");
        }
    }
}
