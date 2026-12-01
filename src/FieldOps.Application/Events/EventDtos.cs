using FieldOps.Domain.Events;

namespace FieldOps.Application.Events;

public record IngestEventRequest(Guid ExternalId, string Title, string Description, string Source,
    string? Location, EventPriority Priority, DateTime? OccurredAtUtc);

public record EventDto(Guid Id, string Title, string Description, string Source, string? Location,
    EventPriority Priority, EventStatus Status, Guid? AssignedTechnicianId, DateTime CreatedAtUtc);

public record StatusHistoryDto(EventStatus? From, EventStatus To, string ActorName, string? Note, DateTime AtUtc);

public static class EventMapping
{
    public static EventDto ToDto(this FieldEvent e) => new(e.Id, e.Title, e.Description, e.Source,
        e.Location, e.Priority, e.Status, e.AssignedTechnicianId, e.CreatedAtUtc);
}
