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

    public void Connected(Guid userId) => _connections.AddOrUpdate(userId, 1, (_, n) => n + 1);

    public void Disconnected(Guid userId)
    {
        _connections.AddOrUpdate(userId, 0, (_, n) => Math.Max(0, n - 1));
        if (_connections.TryGetValue(userId, out var n) && n == 0) _connections.TryRemove(new(userId, 0));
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
        presence.Connected(UserId);
        await Groups.AddToGroupAsync(Context.ConnectionId, FieldOps.Api.Realtime.Groups.User(UserId));
        if (Context.User!.IsInRole("Dispatcher"))
            await Groups.AddToGroupAsync(Context.ConnectionId, FieldOps.Api.Realtime.Groups.Dispatchers);
        await base.OnConnectedAsync();
        // TODO(stub): broadcast "TechnicianPresenceChanged" to dispatchers for the live technician board.
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        presence.Disconnected(UserId);
        return base.OnDisconnectedAsync(exception);
    }
}

public class SignalRRealtimeNotifier(IHubContext<EventsHub> hub) : IRealtimeNotifier
{
    public Task EventCreatedAsync(EventDto e, CancellationToken ct) =>
        hub.Clients.Group(Groups.Dispatchers).SendAsync("EventCreated", e, ct);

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
            : hub.Clients.Group(Groups.Dispatchers).SendAsync("EventUpdated", e, ct);
}
