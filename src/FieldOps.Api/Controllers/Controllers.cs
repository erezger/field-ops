using System.Security.Claims;
using FieldOps.Api.Auth;
using FieldOps.Api.Realtime;
using FieldOps.Application.Abstractions;
using FieldOps.Application.Events;
using FieldOps.Domain.Events;
using FieldOps.Domain.Notifications;
using FieldOps.Domain.Users;
using FieldOps.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FieldOps.Api.Controllers;

public record LoginRequest(string Username, string Password);
public record LoginResponse(string Token, DateTime ExpiresUtc, Guid UserId, string DisplayName, string Role);

[ApiController, Route("api/auth")]
public class AuthController(IUserRepository users, IPasswordHasher hasher, JwtTokenService tokens) : ControllerBase
{
    [HttpPost("login"), AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest req, CancellationToken ct)
    {
        var user = await users.FindByUsernameAsync(req.Username, ct);
        // Same response for unknown user and wrong password (no user enumeration).
        if (user is null || !hasher.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new { error = "Invalid credentials" });
        var (token, exp) = tokens.Create(user);
        return Ok(new LoginResponse(token, exp, user.Id, user.DisplayName, user.Role.ToString()));
    }
}

/// <summary>Entry point for the Agent. Authenticated with the Agent API key, not a user token.</summary>
[ApiController, Route("api/ingest"), Authorize(Policy = "Agent")]
public class IngestController(IEventService svc, IEventRepository repo) : ControllerBase
{
    [HttpPost("events")]
    public async Task<IActionResult> Ingest(IngestEventRequest req, CancellationToken ct)
    {
        if (req.ExternalId == Guid.Empty || string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Source))
            return BadRequest(new { error = "ExternalId, Title and Source are required" });
        try
        {
            var dto = await svc.IngestAsync(req, ct);
            return Ok(dto);   // 200 for both new and already-seen (idempotent) events: the Agent can safely retry
        }
        catch (DuplicateEventException)
        {
            var existing = await repo.GetByExternalIdAsync(req.ExternalId, ct);
            return Ok(existing!.ToDto());
        }
    }
}

[ApiController, Route("api/events"), Authorize(Policy = "AnyUser")]
public class EventsController(IEventService svc, IEventRepository repo) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string UserName => User.FindFirstValue(ClaimTypes.Name)!;
    private UserRole Role => Enum.Parse<UserRole>(User.FindFirstValue(ClaimTypes.Role)!);

    /// <summary>Dispatcher: all active events. Technician: only events assigned to them (server-side filter).</summary>
    [HttpGet]
    public async Task<IReadOnlyList<EventDto>> List(CancellationToken ct) => await svc.ListForAsync(UserId, Role, ct);

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, CancellationToken ct)
    {
        var e = await repo.GetByIdAsync(id, ct);
        if (e is null) return NotFound();
        if (Role == UserRole.Technician && e.AssignedTechnicianId != UserId) return Forbid();
        return Ok(e.History.OrderBy(h => h.AtUtc)
            .Select(h => new StatusHistoryDto(h.FromStatus, h.ToStatus, h.ActorName, h.Note, h.AtUtc)));
    }

    public record AssignRequest(Guid TechnicianId);
    [HttpPost("{id:guid}/assign"), Authorize(Policy = "Dispatcher")]
    public async Task<EventDto> Assign(Guid id, AssignRequest r, CancellationToken ct) =>
        await svc.AssignAsync(id, r.TechnicianId, UserId, UserName, ct);

    public record StatusRequest(EventStatus Status, string? Note);
    [HttpPost("{id:guid}/status")]
    public async Task<EventDto> ChangeStatus(Guid id, StatusRequest r, CancellationToken ct) =>
        await svc.ChangeStatusAsync(id, r.Status, UserId, UserName, Role, r.Note, ct);

    public record PriorityRequest(EventPriority Priority);
    /// <summary>Dispatcher marks the priority of an active event.</summary>
    [HttpPost("{id:guid}/priority"), Authorize(Policy = "Dispatcher")]
    public async Task<EventDto> SetPriority(Guid id, PriorityRequest r, CancellationToken ct) =>
        await svc.SetPriorityAsync(id, r.Priority, ct);

    /// <summary>Free (unassigned) events a technician may ask to take.</summary>
    [HttpGet("available"), Authorize(Policy = "Technician")]
    public async Task<IReadOnlyList<EventDto>> Available(CancellationToken ct) => await svc.ListAvailableAsync(ct);

    /// <summary>Technician asks to take over an unassigned event; dispatchers are notified.</summary>
    [HttpPost("{id:guid}/claim-request"), Authorize(Policy = "Technician")]
    public async Task<NoteDto> RequestClaim(Guid id, CancellationToken ct) =>
        await svc.RequestClaimAsync(id, UserId, UserName, ct);

    public record NoteRequest(string Text);
    /// <summary>Technician sends a note to the dispatcher on an active event assigned to them.</summary>
    [HttpPost("{id:guid}/notes"), Authorize(Policy = "Technician")]
    public async Task<IActionResult> AddNote(Guid id, NoteRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Text) || r.Text.Length > 1000) return BadRequest(new { error = "Text is required (max 1000 chars)" });
        return Ok(await svc.AddNoteAsync(id, r.Text, UserId, UserName, ct));
    }

    [HttpGet("{id:guid}/notes"), Authorize(Policy = "Dispatcher")]
    public async Task<IEnumerable<NoteDto>> Notes(Guid id, CancellationToken ct) =>
        (await repo.ListNotesAsync(id, ct)).Select(n => n.ToDto());

    /// <summary>Dispatcher moves an event from one technician to another; both technicians get an immediate update.</summary>
    [HttpPost("{id:guid}/transfer"), Authorize(Policy = "Dispatcher")]
    public async Task<EventDto> Transfer(Guid id, AssignRequest r, CancellationToken ct) =>
        await svc.TransferAsync(id, r.TechnicianId, UserId, UserName, ct);
}

[ApiController, Route("api/technicians"), Authorize(Policy = "Dispatcher")]
public class TechniciansController(IUserRepository users, IPresenceTracker presence) : ControllerBase
{
    public record TechnicianDto(Guid Id, string DisplayName, bool Online);

    [HttpGet]
    public async Task<IEnumerable<TechnicianDto>> List(CancellationToken ct) =>
        (await users.ListTechniciansAsync(ct)).Select(t => new TechnicianDto(t.Id, t.DisplayName, presence.IsOnline(t.Id)));
}

[ApiController, Route("api/push"), Authorize(Policy = "AnyUser")]
public class PushController(IPushSubscriptionRepository subs, FieldOps.Infrastructure.Notifications.PushOptions options) : ControllerBase
{
    public record SubscribeRequest(string Endpoint, string P256dh, string Auth);

    public record UnsubscribeRequest(string Endpoint);

    /// <summary>Removes this browser's subscription for the current user (called on logout).</summary>
    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe(UnsubscribeRequest r, CancellationToken ct)
    {
        await subs.RemoveAsync(r.Endpoint, ct, Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
        return NoContent();
    }

    /// <summary>VAPID public key the browser needs to create a subscription (the private key never leaves the server).</summary>
    [HttpGet("public-key")]
    public IActionResult PublicKey() =>
        options.IsConfigured ? Ok(new { publicKey = options.PublicKey }) : StatusCode(503, new { error = "Web Push is not configured" });

    /// <summary>Stores the browser's Web Push subscription so the server can reach the user while offline.</summary>
    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe(SubscribeRequest r, CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await subs.UpsertAsync(new PushSubscription { UserId = userId, Endpoint = r.Endpoint, P256dh = r.P256dh, Auth = r.Auth }, ct);
        return NoContent();
    }
}
