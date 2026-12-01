using FieldOps.Application.Abstractions;
using FieldOps.Domain.Events;
using FieldOps.Domain.Users;

namespace FieldOps.Application.Events;

public interface IEventService
{
    /// <summary>Idempotent: the same ExternalId returns the already-stored event.</summary>
    Task<EventDto> IngestAsync(IngestEventRequest req, CancellationToken ct);
    Task<IReadOnlyList<EventDto>> ListForAsync(Guid userId, UserRole role, CancellationToken ct);
    Task<IReadOnlyList<EventDto>> ListAvailableAsync(CancellationToken ct);
    Task<EventDto> AssignAsync(Guid eventId, Guid technicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct);
    Task<EventDto> SetPriorityAsync(Guid eventId, EventPriority priority, CancellationToken ct);
    Task<EventDto> TransferAsync(Guid eventId, Guid toTechnicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct);
    Task<EventDto> ChangeStatusAsync(Guid eventId, EventStatus to, Guid actorId, string actorName, UserRole role, string? note, CancellationToken ct);
    Task<NoteDto> AddNoteAsync(Guid eventId, string text, Guid technicianId, string technicianName, CancellationToken ct);
    Task<NoteDto> RequestClaimAsync(Guid eventId, Guid technicianId, string technicianName, CancellationToken ct);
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
        await realtime.AvailableEventAddedAsync(dto, ct);   // technicians can see free events and ask to take them
        await push.NotifyRoleAsync(UserRole.Dispatcher, "🆕 New event", e.Title, $"/dispatcher?event={e.Id}", ct); // closed browsers (Web Push)
        return dto;
    }

    public async Task<IReadOnlyList<EventDto>> ListForAsync(Guid userId, UserRole role, CancellationToken ct)
    {
        var list = role == UserRole.Dispatcher
            ? await events.ListActiveAsync(ct)
            : await events.ListForTechnicianAsync(userId, ct);   // technicians see ONLY their events (server-enforced)
        return list.Select(e => e.ToDto()).ToList();
    }

    /// <summary>Free (unassigned) events a technician may ask to take. Contains no assigned events of others.</summary>
    public async Task<IReadOnlyList<EventDto>> ListAvailableAsync(CancellationToken ct) =>
        (await events.ListAvailableAsync(ct)).Select(e => e.ToDto()).ToList();

    public async Task<EventDto> AssignAsync(Guid eventId, Guid technicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct)
    {
        var e = await Load(eventId, ct);
        e.Assign(technicianId, dispatcherId, dispatcherName);
        await events.SaveChangesAsync(ct);
        var dto = e.ToDto();
        await realtime.EventAssignedAsync(dto, technicianId, ct);
        await realtime.AvailableEventRemovedAsync(e.Id, ct);   // no longer free for the other technicians
        // Assignment must reach the technician regardless of connection state.
        if (!presence.IsOnline(technicianId))
            await push.NotifyUserAsync(technicianId, "📌 New assignment", e.Title, $"/technician?event={e.Id}", ct);
        return dto;
    }

    public async Task<EventDto> SetPriorityAsync(Guid eventId, EventPriority priority, CancellationToken ct)
    {
        var e = await Load(eventId, ct);
        if (!e.IsActive) throw new InvalidOperationException("Event is no longer active");
        e.SetPriority(priority);
        await events.SaveChangesAsync(ct);
        var dto = e.ToDto();
        await realtime.EventUpdatedAsync(dto, ct);
        return dto;
    }

    public async Task<EventDto> TransferAsync(Guid eventId, Guid toTechnicianId, Guid dispatcherId, string dispatcherName, CancellationToken ct)
    {
        var e = await Load(eventId, ct);
        var from = e.Transfer(toTechnicianId, dispatcherId, dispatcherName);
        await events.SaveChangesAsync(ct);
        var dto = e.ToDto();
        await realtime.EventTransferredAsync(dto, from, toTechnicianId, ct);   // both sides + dispatchers, immediately
        if (!presence.IsOnline(toTechnicianId))
            await push.NotifyUserAsync(toTechnicianId, "📌 Event transferred to you", e.Title, $"/technician?event={e.Id}", ct);
        if (!presence.IsOnline(from))
            await push.NotifyUserAsync(from, "🔀 Event moved to another technician", e.Title, "/technician", ct);
        return dto;
    }

    public async Task<EventDto> ChangeStatusAsync(Guid eventId, EventStatus to, Guid actorId, string actorName,
        UserRole role, string? note, CancellationToken ct)
    {
        var e = await Load(eventId, ct);
        if (role == UserRole.Technician && e.AssignedTechnicianId != actorId)
            throw new UnauthorizedAccessException("Event is not assigned to this technician");
        e.ChangeStatus(to, actorId, actorName, note);
        await events.SaveChangesAsync(ct);   // persist first, notify afterwards
        var dto = e.ToDto();
        await realtime.EventUpdatedAsync(dto, ct);

        if (role == UserRole.Technician)
        {
            // Requirement: the dispatcher is alerted when a technician sends an update on an active event.
            await realtime.TechnicianStatusChangedAsync(dto, actorName, ct);                       // dispatcher has the app open
            await push.NotifyRoleAsync(UserRole.Dispatcher, $"{actorName}: {Describe(to)}", e.Title,
                $"/dispatcher?event={e.Id}", ct);                                                  // browser closed (suppressed by the SW when visible)
        }
        else if (e.AssignedTechnicianId is { } techId && !presence.IsOnline(techId))
        {
            // The dispatcher (e.g. cancelled/closed an event) changed something under a technician who is offline.
            await push.NotifyUserAsync(techId, $"Event {Describe(to)}", e.Title, $"/technician?event={e.Id}", ct);
        }
        return dto;
    }

    public async Task<NoteDto> AddNoteAsync(Guid eventId, string text, Guid technicianId, string technicianName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Note text is required");
        var e = await Load(eventId, ct);
        if (e.AssignedTechnicianId != technicianId) throw new UnauthorizedAccessException("Event is not assigned to this technician");
        if (!e.IsActive) throw new InvalidOperationException("Event is no longer active");
        return await SaveNoteAsync(e, NoteKind.Note, text.Trim(), technicianId, technicianName, $"💬 Message from {technicianName}", ct);
    }

    public async Task<NoteDto> RequestClaimAsync(Guid eventId, Guid technicianId, string technicianName, CancellationToken ct)
    {
        var e = await Load(eventId, ct);
        if (e.Status != EventStatus.New) throw new InvalidOperationException("Event is not available");
        return await SaveNoteAsync(e, NoteKind.ClaimRequest, $"{technicianName} asks to take this event", technicianId, technicianName,
            $"✋ {technicianName} asks to take an event", ct);
    }

    private async Task<NoteDto> SaveNoteAsync(FieldEvent e, NoteKind kind, string text, Guid authorId, string authorName,
        string pushTitle, CancellationToken ct)
    {
        var note = new EventNote(e.Id, kind, authorId, authorName, text);
        await events.AddNoteAsync(note, ct);
        await events.SaveChangesAsync(ct);
        var dto = note.ToDto();
        await realtime.NoteAddedAsync(e.ToDto(), dto, ct);
        await push.NotifyRoleAsync(UserRole.Dispatcher, pushTitle, e.Title, $"/dispatcher?event={e.Id}", ct);
        return dto;
    }

    private static string Describe(EventStatus s) => s switch
    {
        EventStatus.InProgress => "▶ started working",
        EventStatus.WaitingForInfo => "⏸ needs information",
        EventStatus.Closed => "✅ closed the event",
        EventStatus.Cancelled => "🚫 cancelled",
        EventStatus.Assigned => "assigned",
        _ => s.ToString()
    };

    private async Task<FieldEvent> Load(Guid id, CancellationToken ct) =>
        await events.GetByIdAsync(id, ct) ?? throw new KeyNotFoundException("Event not found");
}
