using FieldOps.Application.Events;
using FieldOps.Domain.Events;
using FieldOps.Domain.Notifications;
using FieldOps.Domain.Users;

namespace FieldOps.Application.Abstractions;

public interface IEventRepository
{
    Task<FieldEvent?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<FieldEvent?> GetByExternalIdAsync(Guid externalId, CancellationToken ct);
    Task<IReadOnlyList<FieldEvent>> ListActiveAsync(CancellationToken ct);
    Task<IReadOnlyList<FieldEvent>> ListForTechnicianAsync(Guid technicianId, CancellationToken ct);
    Task<IReadOnlyList<FieldEvent>> ListAvailableAsync(CancellationToken ct);
    Task<IReadOnlyList<EventNote>> ListNotesAsync(Guid eventId, CancellationToken ct);
    Task AddNoteAsync(EventNote n, CancellationToken ct);
    Task AddAsync(FieldEvent e, CancellationToken ct);
    Task SaveChangesAsync(CancellationToken ct);
}

public interface IUserRepository
{
    Task<User?> FindByUsernameAsync(string username, CancellationToken ct);
    Task<IReadOnlyList<User>> ListTechniciansAsync(CancellationToken ct);
}

public interface IPushSubscriptionRepository
{
    Task<IReadOnlyList<PushSubscription>> ListForUserAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<PushSubscription>> ListForRoleAsync(UserRole role, CancellationToken ct);
    Task UpsertAsync(PushSubscription s, CancellationToken ct);
    /// <summary>Deletes a subscription. When userId is given only that user's own subscription can be removed.</summary>
    Task RemoveAsync(string endpoint, CancellationToken ct, Guid? userId = null);
}

/// <summary>Real-time channel for CONNECTED users (SignalR). Implemented in the Api project.</summary>
public interface IRealtimeNotifier
{
    Task EventCreatedAsync(EventDto e, CancellationToken ct);
    Task EventAssignedAsync(EventDto e, Guid technicianId, CancellationToken ct);
    Task EventUpdatedAsync(EventDto e, CancellationToken ct);
    /// <summary>Both the previous and the new technician (and dispatchers) get an immediate update.</summary>
    Task EventTransferredAsync(EventDto e, Guid fromTechnicianId, Guid toTechnicianId, CancellationToken ct);
    /// <summary>A free event appeared (technicians see free events so they can ask to take them).</summary>
    Task AvailableEventAddedAsync(EventDto e, CancellationToken ct);
    /// <summary>A free event is no longer free (assigned or cancelled).</summary>
    Task AvailableEventRemovedAsync(Guid eventId, CancellationToken ct);
    /// <summary>A technician changed the status of an event (started, waiting for info, closed...): dispatchers get an alert.</summary>
    Task TechnicianStatusChangedAsync(EventDto e, string technicianName, CancellationToken ct);
    /// <summary>A technician note or claim request reached the dispatchers.</summary>
    Task NoteAddedAsync(EventDto e, NoteDto note, CancellationToken ct);
}

/// <summary>Out-of-band channel for DISCONNECTED users (Web Push). Stub in this delivery.</summary>
public interface IPushNotifier
{
    Task NotifyUserAsync(Guid userId, string title, string body, string url, CancellationToken ct);
    Task NotifyRoleAsync(UserRole role, string title, string body, string url, CancellationToken ct);
}

/// <summary>Who is online right now. Fed by the SignalR hub.</summary>
public interface IPresenceTracker
{
    bool IsOnline(Guid userId);
    IReadOnlyCollection<Guid> OnlineUsers();
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}
