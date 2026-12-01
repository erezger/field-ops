namespace FieldOps.Domain.Events;

public enum NoteKind { Note = 0, ClaimRequest = 1 }

/// <summary>A message from a technician to the dispatcher about an event (update note or request to take a free event).</summary>
public class EventNote
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EventId { get; private set; }
    public NoteKind Kind { get; private set; }
    public Guid AuthorUserId { get; private set; }
    public string AuthorName { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTime AtUtc { get; private set; } = DateTime.UtcNow;

    private EventNote() { }
    public EventNote(Guid eventId, NoteKind kind, Guid authorId, string authorName, string text)
    { EventId = eventId; Kind = kind; AuthorUserId = authorId; AuthorName = authorName; Text = text; }
}
