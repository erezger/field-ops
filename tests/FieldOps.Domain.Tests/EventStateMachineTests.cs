using FieldOps.Domain.Events;
using Xunit;

namespace FieldOps.Domain.Tests;

public class EventStateMachineTests
{
    [Theory]
    [InlineData(EventStatus.New, EventStatus.Assigned)]
    [InlineData(EventStatus.New, EventStatus.Cancelled)]
    [InlineData(EventStatus.Assigned, EventStatus.InProgress)]
    [InlineData(EventStatus.Assigned, EventStatus.Assigned)] // reassignment
    [InlineData(EventStatus.InProgress, EventStatus.WaitingForInfo)]
    [InlineData(EventStatus.WaitingForInfo, EventStatus.InProgress)]
    [InlineData(EventStatus.InProgress, EventStatus.Closed)]
    [InlineData(EventStatus.WaitingForInfo, EventStatus.Closed)] // e.g. the dispatcher closes an event whose information never arrives
    public void Legal_transitions_are_allowed(EventStatus from, EventStatus to)
    {
        Assert.True(EventStateMachine.CanTransition(from, to));
        EventStateMachine.EnsureCanTransition(from, to);
    }

    [Theory]
    [InlineData(EventStatus.New, EventStatus.Closed)]
    [InlineData(EventStatus.New, EventStatus.InProgress)]
    [InlineData(EventStatus.Assigned, EventStatus.Closed)]
    [InlineData(EventStatus.Closed, EventStatus.InProgress)]
    [InlineData(EventStatus.Cancelled, EventStatus.New)]
    public void Illegal_transitions_throw(EventStatus from, EventStatus to)
    {
        Assert.False(EventStateMachine.CanTransition(from, to));
        var ex = Assert.Throws<InvalidStateTransitionException>(() => EventStateMachine.EnsureCanTransition(from, to));
        Assert.Equal(from, ex.From);
        Assert.Equal(to, ex.To);
    }

    [Theory]
    [InlineData(EventStatus.Closed)]
    [InlineData(EventStatus.Cancelled)]
    public void Terminal_states_have_no_exits(EventStatus status)
    {
        Assert.True(EventStateMachine.IsTerminal(status));
        foreach (var to in Enum.GetValues<EventStatus>())
            Assert.False(EventStateMachine.CanTransition(status, to));
    }

    [Fact]
    public void Every_status_is_defined_in_the_transition_table()
    {
        foreach (var s in Enum.GetValues<EventStatus>())
            _ = EventStateMachine.GetAllowedTransitions(s); // must not throw
    }
}
