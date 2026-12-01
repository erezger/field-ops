using FieldOps.Application.Abstractions;
using FieldOps.Domain.Events;
using FieldOps.Domain.Notifications;
using FieldOps.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace FieldOps.Infrastructure.Persistence;

public class EventRepository(FieldOpsDbContext db) : IEventRepository
{
    public Task<FieldEvent?> GetByIdAsync(Guid id, CancellationToken ct) =>
        db.Events.Include(e => e.History).FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<FieldEvent?> GetByExternalIdAsync(Guid externalId, CancellationToken ct) =>
        db.Events.FirstOrDefaultAsync(e => e.ExternalId == externalId, ct);

    public async Task<IReadOnlyList<FieldEvent>> ListActiveAsync(CancellationToken ct) =>
        await db.Events.AsNoTracking()
            .Where(e => e.Status != EventStatus.Closed && e.Status != EventStatus.Cancelled)
            .OrderByDescending(e => e.CreatedAtUtc).ToListAsync(ct);

    public async Task<IReadOnlyList<FieldEvent>> ListForTechnicianAsync(Guid technicianId, CancellationToken ct) =>
        await db.Events.AsNoTracking()
            .Where(e => e.AssignedTechnicianId == technicianId)
            .OrderByDescending(e => e.CreatedAtUtc).ToListAsync(ct);

    public async Task<IReadOnlyList<FieldEvent>> ListAvailableAsync(CancellationToken ct) =>
        await db.Events.AsNoTracking().Where(e => e.Status == EventStatus.New)
            .OrderByDescending(e => e.CreatedAtUtc).ToListAsync(ct);

    public async Task<IReadOnlyList<EventNote>> ListNotesAsync(Guid eventId, CancellationToken ct) =>
        await db.EventNotes.AsNoTracking().Where(n => n.EventId == eventId).OrderBy(n => n.AtUtc).ToListAsync(ct);

    public async Task AddNoteAsync(EventNote n, CancellationToken ct) => await db.EventNotes.AddAsync(n, ct);

    public async Task AddAsync(FieldEvent e, CancellationToken ct) => await db.Events.AddAsync(e, ct);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_Events_ExternalId") == true)
        {
            // Two concurrent deliveries of the same event: the unique index wins; treat as success upstream.
            throw new DuplicateEventException(ex);
        }
    }
}

public class DuplicateEventException(Exception inner) : Exception("Event already ingested", inner);

public class UserRepository(FieldOpsDbContext db) : IUserRepository
{
    public Task<User?> FindByUsernameAsync(string username, CancellationToken ct) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == username, ct);

    public async Task<IReadOnlyList<User>> ListTechniciansAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Role == UserRole.Technician).OrderBy(u => u.DisplayName).ToListAsync(ct);
}

public class PushSubscriptionRepository(FieldOpsDbContext db) : IPushSubscriptionRepository
{
    public async Task<IReadOnlyList<PushSubscription>> ListForUserAsync(Guid userId, CancellationToken ct) =>
        await db.PushSubscriptions.AsNoTracking().Where(s => s.UserId == userId).ToListAsync(ct);

    public async Task<IReadOnlyList<PushSubscription>> ListForRoleAsync(UserRole role, CancellationToken ct)
    {
        var ids = db.Users.Where(u => u.Role == role).Select(u => u.Id);
        return await db.PushSubscriptions.AsNoTracking().Where(s => ids.Contains(s.UserId)).ToListAsync(ct);
    }

    public async Task UpsertAsync(PushSubscription s, CancellationToken ct)
    {
        var existing = await db.PushSubscriptions.FirstOrDefaultAsync(x => x.Endpoint == s.Endpoint, ct);
        if (existing is null) db.PushSubscriptions.Add(s);
        else { existing.UserId = s.UserId; existing.P256dh = s.P256dh; existing.Auth = s.Auth; }
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(string endpoint, CancellationToken ct, Guid? userId = null) =>
        await db.PushSubscriptions.Where(x => x.Endpoint == endpoint && (userId == null || x.UserId == userId)).ExecuteDeleteAsync(ct);
}
