using FieldOps.Application.Abstractions;
using FieldOps.Application.Events;
using FieldOps.Domain.Events;
using FieldOps.Domain.Users;
using Xunit;

namespace FieldOps.Application.Tests;

#region fakes
internal sealed class FakeRepo : IEventRepository
{
    public List<FieldEvent> Events = [];
    public List<EventNote> Notes = [];
    public Task<FieldEvent?> GetByIdAsync(Guid id, CancellationToken ct) => Task.FromResult(Events.FirstOrDefault(e => e.Id == id));
    public Task<FieldEvent?> GetByExternalIdAsync(Guid id, CancellationToken ct) => Task.FromResult(Events.FirstOrDefault(e => e.ExternalId == id));
    public Task<IReadOnlyList<FieldEvent>> ListActiveAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldEvent>>(Events.Where(e => e.IsActive).ToList());
    public Task<IReadOnlyList<FieldEvent>> ListForTechnicianAsync(Guid t, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldEvent>>(Events.Where(e => e.AssignedTechnicianId == t).ToList());
    public Task<IReadOnlyList<FieldEvent>> ListAvailableAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldEvent>>(Events.Where(e => e.Status == EventStatus.New).ToList());
    public Task<IReadOnlyList<EventNote>> ListNotesAsync(Guid id, CancellationToken ct) => Task.FromResult<IReadOnlyList<EventNote>>(Notes.Where(n => n.EventId == id).ToList());
    public Task AddNoteAsync(EventNote n, CancellationToken ct) { Notes.Add(n); return Task.CompletedTask; }
    public Task AddAsync(FieldEvent e, CancellationToken ct) { Events.Add(e); return Task.CompletedTask; }
    public Task SaveChangesAsync(CancellationToken ct) => Task.CompletedTask;
}

internal sealed class FakeRealtime : IRealtimeNotifier
{
    public List<string> Calls = [];
    public Task EventCreatedAsync(EventDto e, CancellationToken ct) { Calls.Add("created"); return Task.CompletedTask; }
    public Task AvailableEventAddedAsync(EventDto e, CancellationToken ct) { Calls.Add("avail+"); return Task.CompletedTask; }
    public Task AvailableEventRemovedAsync(Guid id, CancellationToken ct) { Calls.Add("avail-"); return Task.CompletedTask; }
    public Task EventAssignedAsync(EventDto e, Guid t, CancellationToken ct) { Calls.Add($"assigned:{t}"); return Task.CompletedTask; }
    public Task EventUpdatedAsync(EventDto e, CancellationToken ct) { Calls.Add("updated"); return Task.CompletedTask; }
    public Task EventTransferredAsync(EventDto e, Guid from, Guid to, CancellationToken ct) { Calls.Add($"transferred:{from}>{to}"); return Task.CompletedTask; }
    public Task NoteAddedAsync(EventDto e, NoteDto n, CancellationToken ct) { Calls.Add($"note:{n.Kind}"); return Task.CompletedTask; }
    public Task TechnicianStatusChangedAsync(EventDto e, string tech, CancellationToken ct) { Calls.Add($"techstatus:{e.Status}"); return Task.CompletedTask; }
}

internal sealed class FakePush : IPushNotifier
{
    public List<string> Calls = [];
    public Task NotifyUserAsync(Guid u, string title, string body, string url, CancellationToken ct) { Calls.Add($"user:{u}"); return Task.CompletedTask; }
    public Task NotifyRoleAsync(UserRole r, string title, string body, string url, CancellationToken ct) { Calls.Add($"role:{r}"); return Task.CompletedTask; }
}

internal sealed class FakePresence(params Guid[] online) : IPresenceTracker
{
    public bool IsOnline(Guid u) => online.Contains(u);
    public IReadOnlyCollection<Guid> OnlineUsers() => online;
}
#endregion

public class EventServiceTests
{
    private static readonly Guid Disp = Guid.NewGuid(), Tech1 = Guid.NewGuid(), Tech2 = Guid.NewGuid();
    private readonly FakeRepo _repo = new();
    private readonly FakeRealtime _rt = new();
    private readonly FakePush _push = new();

    private EventService Svc(params Guid[] online) => new(_repo, _rt, _push, new FakePresence(online));
    private static IngestEventRequest Req(Guid? id = null) =>
        new(id ?? Guid.NewGuid(), "Pump failure", "desc", "manual", "Haifa", EventPriority.High, null);

    [Fact]
    public async Task Ingest_saves_and_notifies_dispatchers_on_both_channels()
    {
        var dto = await Svc().IngestAsync(Req(), default);
        Assert.Equal(EventStatus.New, dto.Status);
        Assert.Single(_repo.Events);
        Assert.Contains("created", _rt.Calls);
        Assert.Contains("role:Dispatcher", _push.Calls);
    }

    [Fact]
    public async Task Ingest_is_idempotent_on_ExternalId()
    {
        var id = Guid.NewGuid();
        var a = await Svc().IngestAsync(Req(id), default);
        var b = await Svc().IngestAsync(Req(id), default);
        Assert.Equal(a.Id, b.Id);
        Assert.Single(_repo.Events);
        Assert.Equal(2, _rt.Calls.Count);   // one delivery (dispatchers + technicians); the retry sent nothing more
    }

    [Fact]
    public async Task Assign_to_offline_technician_sends_push_and_online_does_not()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);               // Tech1 offline
        Assert.Contains($"user:{Tech1}", _push.Calls);

        var ev2 = await Svc().IngestAsync(Req(), default);
        _push.Calls.Clear();
        await Svc(online: Tech2).AssignAsync(ev2.Id, Tech2, Disp, "Dana", default); // Tech2 online
        Assert.DoesNotContain($"user:{Tech2}", _push.Calls);
        Assert.Contains($"assigned:{Tech2}", _rt.Calls);
    }

    [Fact]
    public async Task Transfer_updates_both_technicians_and_records_history()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        var moved = await Svc().TransferAsync(ev.Id, Tech2, Disp, "Dana", default);

        Assert.Equal(Tech2, moved.AssignedTechnicianId);
        Assert.Contains($"transferred:{Tech1}>{Tech2}", _rt.Calls);
        Assert.Equal(3, _repo.Events[0].History.Count);   // New, Assigned, Assigned(transfer)
    }

    [Fact]
    public async Task Transfer_of_unassigned_event_or_to_same_technician_is_rejected()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc().TransferAsync(ev.Id, Tech1, Disp, "Dana", default));
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc().TransferAsync(ev.Id, Tech1, Disp, "Dana", default));
    }

    [Fact]
    public async Task Technician_cannot_change_status_of_an_event_assigned_to_someone_else()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            Svc().ChangeStatusAsync(ev.Id, EventStatus.InProgress, Tech2, "Tali", UserRole.Technician, null, default));
    }

    [Fact]
    public async Task Technician_status_change_alerts_dispatchers_on_both_channels()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        _rt.Calls.Clear(); _push.Calls.Clear();

        await Svc().ChangeStatusAsync(ev.Id, EventStatus.InProgress, Tech1, "Tom", UserRole.Technician, null, default);

        Assert.Contains("techstatus:InProgress", _rt.Calls);   // open browser
        Assert.Contains("role:Dispatcher", _push.Calls);       // closed browser
    }

    [Fact]
    public async Task Dispatcher_status_change_does_not_alert_dispatchers_but_pushes_to_an_offline_technician()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        _rt.Calls.Clear(); _push.Calls.Clear();

        await Svc().ChangeStatusAsync(ev.Id, EventStatus.Cancelled, Disp, "Dana", UserRole.Dispatcher, null, default);

        Assert.DoesNotContain(_rt.Calls, c => c.StartsWith("techstatus"));
        Assert.DoesNotContain("role:Dispatcher", _push.Calls);
        Assert.Contains($"user:{Tech1}", _push.Calls);          // technician is offline in this test

        // an ONLINE technician only gets the live update, no push
        var ev2 = await Svc().IngestAsync(Req(), default);
        await Svc(online: Tech1).AssignAsync(ev2.Id, Tech1, Disp, "Dana", default);
        _push.Calls.Clear();
        await Svc(online: Tech1).ChangeStatusAsync(ev2.Id, EventStatus.Cancelled, Disp, "Dana", UserRole.Dispatcher, null, default);
        Assert.DoesNotContain($"user:{Tech1}", _push.Calls);
    }

    [Fact]
    public async Task Technicians_are_told_when_a_free_event_appears_and_when_it_stops_being_free()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        Assert.Contains("avail+", _rt.Calls);              // shows up in every technician's "available" list
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        Assert.Contains("avail-", _rt.Calls);              // and disappears once somebody owns it
    }

    [Fact]
    public async Task Dispatcher_can_change_priority_of_an_active_event_only()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        var changed = await Svc().SetPriorityAsync(ev.Id, EventPriority.Critical, default);
        Assert.Equal(EventPriority.Critical, changed.Priority);
        Assert.Contains("updated", _rt.Calls);

        await Svc().ChangeStatusAsync(ev.Id, EventStatus.Cancelled, Disp, "Dana", UserRole.Dispatcher, null, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc().SetPriorityAsync(ev.Id, EventPriority.Low, default));
    }

    [Fact]
    public async Task Dispatcher_can_close_an_event_that_is_waiting_for_information()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);
        await Svc().ChangeStatusAsync(ev.Id, EventStatus.InProgress, Tech1, "Tom", UserRole.Technician, null, default);
        await Svc().ChangeStatusAsync(ev.Id, EventStatus.WaitingForInfo, Tech1, "Tom", UserRole.Technician, null, default);
        var closed = await Svc().ChangeStatusAsync(ev.Id, EventStatus.Closed, Disp, "Dana", UserRole.Dispatcher, "no answer", default);
        Assert.Equal(EventStatus.Closed, closed.Status);
    }

    [Fact]
    public async Task Illegal_transition_through_service_is_rejected()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Assert.ThrowsAsync<InvalidStateTransitionException>(() =>
            Svc().ChangeStatusAsync(ev.Id, EventStatus.Closed, Disp, "Dana", UserRole.Dispatcher, null, default));
    }

    [Fact]
    public async Task Technician_only_sees_own_events()
    {
        var a = await Svc().IngestAsync(Req(), default);
        await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(a.Id, Tech1, Disp, "Dana", default);
        Assert.Single(await Svc().ListForAsync(Tech1, UserRole.Technician, default));
        Assert.Empty(await Svc().ListForAsync(Tech2, UserRole.Technician, default));
        Assert.Equal(2, (await Svc().ListForAsync(Disp, UserRole.Dispatcher, default)).Count);
    }

    [Fact]
    public async Task Note_requires_ownership_and_active_event_and_notifies_dispatchers()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        await Svc().AssignAsync(ev.Id, Tech1, Disp, "Dana", default);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Svc().AddNoteAsync(ev.Id, "hi", Tech2, "Tali", default));
        await Assert.ThrowsAsync<ArgumentException>(() => Svc().AddNoteAsync(ev.Id, "  ", Tech1, "Tom", default));

        _push.Calls.Clear();
        var n = await Svc().AddNoteAsync(ev.Id, "On my way", Tech1, "Tom", default);
        Assert.Equal("Note", n.Kind);
        Assert.Contains("note:Note", _rt.Calls);
        Assert.Contains("role:Dispatcher", _push.Calls);

        await Svc().ChangeStatusAsync(ev.Id, EventStatus.InProgress, Tech1, "Tom", UserRole.Technician, null, default);
        await Svc().ChangeStatusAsync(ev.Id, EventStatus.Closed, Tech1, "Tom", UserRole.Technician, null, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc().AddNoteAsync(ev.Id, "late", Tech1, "Tom", default));
    }

    [Fact]
    public async Task Claim_request_only_for_unassigned_events()
    {
        var ev = await Svc().IngestAsync(Req(), default);
        var n = await Svc().RequestClaimAsync(ev.Id, Tech1, "Tom", default);
        Assert.Equal("ClaimRequest", n.Kind);
        await Svc().AssignAsync(ev.Id, Tech2, Disp, "Dana", default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Svc().RequestClaimAsync(ev.Id, Tech1, "Tom", default));
    }
}
