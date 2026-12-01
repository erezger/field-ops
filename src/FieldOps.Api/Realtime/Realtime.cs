using System.Collections.Concurrent;
using System.Security.Claims;
using FieldOps.Application.Abstractions;
using FieldOps.Application.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FieldOps.Api.Realtime;

public static class Groups
{
    public const string Dispatchers = "dispatchers";
    public const string Technicians = "technicians";
    public static string User(Guid id) => $"user:{id}";
}

/// <summary>
/// Tracks connection counts per user. A user is "online" while they have at least one live SignalR connection
/// (several tabs/devices are possible). Single-node, in-memory: a Redis backplane / shared presence store is
/// needed to scale out (documented as a trade-off).
/// </summary>
public class PresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<Guid, int> _connections = new();

    /// <summary>Returns true when this is the user's FIRST live connection (offline -> online).</summary>
    public bool Connected(Guid userId) => _connections.AddOrUpdate(userId, 1, (_, n) => n + 1) == 1;

    /// <summary>Returns true when the user's LAST connection closed (online -> offline).</summary>
    public bool Disconnected(Guid userId)
    {
        var left = _connections.AddOrUpdate(userId, 0, (_, n) => Math.Max(0, n - 1));
        if (left != 0) return false;
        _connections.TryRemove(new KeyValuePair<Guid, int>(userId, 0));
        return true;
    }

    public bool IsOnline(Guid userId) => _connections.ContainsKey(userId);
    public IReadOnlyCollection<Guid> OnlineUsers() => _connections.Keys.ToList();
}

[Authorize(Policy = "AnyUser")]
public class EventsHub(PresenceTracker presence) : Hub
{
    private Guid UserId => Guid.Parse(Context.User!.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public override async Task OnConnectedAsync()
    {
        var cameOnline = presence.Connected(UserId);
        await Groups.AddToGroupAsync(Context.ConnectionId, FieldOps.Api.Realtime.Groups.User(UserId));
        if (Context.User!.IsInRole("Dispatcher"))
            await Groups.AddToGroupAsync(Context.ConnectionId, FieldOps.Api.Realtime.Groups.Dispatchers);
        if (Context.User!.IsInRole("Technician"))
            await Groups.AddToGroupAsync(Context.ConnectionId, FieldOps.Api.Realtime.Groups.Technicians);
        await base.OnConnectedAsync();
        // Live technician board: dispatchers learn immediately when a technician comes online / goes offline.
        if (cameOnline && Context.User!.IsInRole("Technician"))
            await Clients.Group(FieldOps.Api.Realtime.Groups.Dispatchers).SendAsync("PresenceChanged", UserId, true);
    }

    /// <summary>
    /// No-op the client calls right after connecting. SignalR only dispatches hub calls after OnConnectedAsync has
    /// finished (i.e. after the group memberships above exist), so when this call returns the client is guaranteed to
    /// receive every later broadcast. Without it, a message sent in the first milliseconds after connect could be missed.
    /// </summary>
    public Task Ready() => Task.CompletedTask;

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var wentOffline = presence.Disconnected(UserId);
        await base.OnDisconnectedAsync(exception);
        if (wentOffline && Context.User!.IsInRole("Technician"))
            await Clients.Group(FieldOps.Api.Realtime.Groups.Dispatchers).SendAsync("PresenceChanged", UserId, false);
    }
}

public class SignalRRealtimeNotifier(IHubContext<EventsHub> hub) : IRealtimeNotifier
{
    public Task EventCreatedAsync(EventDto e, CancellationToken ct) =>
        hub.Clients.Group(Groups.Dispatchers).SendAsync("EventCreated", e, ct);

    public Task AvailableEventAddedAsync(EventDto e, CancellationToken ct) =>
        hub.Clients.Group(Groups.Technicians).SendAsync("AvailableEventAdded", e, ct);

    public Task AvailableEventRemovedAsync(Guid eventId, CancellationToken ct) =>
        hub.Clients.Group(Groups.Technicians).SendAsync("AvailableEventRemoved", eventId, ct);

    public Task EventAssignedAsync(EventDto e, Guid technicianId, CancellationToken ct) =>
        Task.WhenAll(
            hub.Clients.Group(Groups.User(technicianId)).SendAsync("EventAssigned", e, ct),
            hub.Clients.Group(Groups.Dispatchers).SendAsync("EventUpdated", e, ct));

    public Task EventTransferredAsync(EventDto e, Guid fromTechnicianId, Guid toTechnicianId, CancellationToken ct) =>
        Task.WhenAll(
            hub.Clients.Group(Groups.User(fromTechnicianId)).SendAsync("EventTransferredAway", e, ct),
            hub.Clients.Group(Groups.User(toTechnicianId)).SendAsync("EventAssigned", e, ct),
            hub.Clients.Group(Groups.Dispatchers).SendAsync("EventUpdated", e, ct));

    public Task TechnicianStatusChangedAsync(EventDto e, string technicianName, CancellationToken ct) =>
        hub.Clients.Group(Groups.Dispatchers).SendAsync("TechnicianStatusChanged", e, technicianName, ct);

    public Task NoteAddedAsync(EventDto e, NoteDto note, CancellationToken ct) =>
        hub.Clients.Group(Groups.Dispatchers).SendAsync("NoteAdded", note, e, ct);

    public Task EventUpdatedAsync(EventDto e, CancellationToken ct) =>
        e.AssignedTechnicianId is { } t
            ? Task.WhenAll(hub.Clients.Group(Groups.Dispatchers).SendAsync("EventUpdated", e, ct),
                           hub.Clients.Group(Groups.User(t)).SendAsync("EventUpdated", e, ct))
            : Task.WhenAll(hub.Clients.Group(Groups.Dispatchers).SendAsync("EventUpdated", e, ct),
                           // e.g. a free event was cancelled: it must disappear from every technician's "available" list
                           hub.Clients.Group(Groups.Technicians).SendAsync("AvailableEventRemoved", e.Id, ct));
}
