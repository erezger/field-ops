using FieldOps.Application.Abstractions;
using FieldOps.Domain.Events;
using FieldOps.Domain.Users;

namespace FieldOps.Application.Events;

public interface IEventService
{
    /// <summary>Idempotent: the same ExternalId returns the already-stored event.</summary>
    Task<EventDto> IngestAsync(IngestEventRequest req, CancellationToken ct);
    Task<IReadOnlyList<EventDto>> ListForAsync(Guid userId, UserRole role, CancellationToken ct);
    Task<EventDto> AssignAsync(Guid eventId, Guid technicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct);
    Task<EventDto> ChangeStatusAsync(Guid eventId, EventStatus to, Guid actorId, string actorName, UserRole role, string? note, CancellationToken ct);
}

public class EventService(IEventRepository events, IRealtimeNotifier realtime, IPushNotifier push,
    IPresenceTracker presence) : IEventService
{
    public async Task<EventDto> IngestAsync(IngestEventRequest r, CancellationToken ct)
    {
        var existing = await events.GetByExternalIdAsync(r.ExternalId, ct);
        if (existing is not null) return existing.ToDto();

        var e = FieldEvent.Create(r.ExternalId, r.Title, r.Description, r.Source, r.Location, r.Priority, r.OccurredAtUtc);
        await events.AddAsync(e, ct);
        await events.SaveChangesAsync(ct);   // persist FIRST; notifications are best-effort afterwards

        var dto = e.ToDto();
        await realtime.EventCreatedAsync(dto, ct);   // connected dispatchers (SignalR)
        await push.NotifyRoleAsync(UserRole.Dispatcher, "New event", e.Title, $"/dispatcher/events/{e.Id}", ct); // closed browsers (Web Push)
        return dto;
    }

    public async Task<IReadOnlyList<EventDto>> ListForAsync(Guid userId, UserRole role, CancellationToken ct)
    {
        var list = role == UserRole.Dispatcher
            ? await events.ListActiveAsync(ct)
            : await events.ListForTechnicianAsync(userId, ct);   // technicians see ONLY their events (server-enforced)
        return list.Select(e => e.ToDto()).ToList();
    }

    public async Task<EventDto> AssignAsync(Guid eventId, Guid technicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct)
    {
        var e = await events.GetByIdAsync(eventId, ct) ?? throw new KeyNotFoundException("Event not found");
        e.Assign(technicianId, dispatcherId, dispatcherName);
        await events.SaveChangesAsync(ct);
        var dto = e.ToDto();
        await realtime.EventAssignedAsync(dto, technicianId, ct);
        // Assignment must reach the technician regardless of connection state.
        if (!presence.IsOnline(technicianId))
            await push.NotifyUserAsync(technicianId, "New assignment", e.Title, $"/technician/events/{e.Id}", ct);
        return dto;
    }

    public async Task<EventDto> ChangeStatusAsync(Guid eventId, EventStatus to, Guid actorId, string actorName,
        UserRole role, string? note, CancellationToken ct)
    {
        var e = await events.GetByIdAsync(eventId, ct) ?? throw new KeyNotFoundException("Event not found");
        if (role == UserRole.Technician && e.AssignedTechnicianId != actorId)
            throw new UnauthorizedAccessException("Event is not assigned to this technician");
        e.ChangeStatus(to, actorId, actorName, note);
        await events.SaveChangesAsync(ct);
        var dto = e.ToDto();
        await realtime.EventUpdatedAsync(dto, ct);
        return dto;
    }
}
