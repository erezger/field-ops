namespace FieldOps.Domain.Events;

/// <summary>
/// Single source of truth for legal event lifecycle transitions.
/// Pure and stateless so it can be unit-tested without infrastructure.
/// </summary>
public static class EventStateMachine
{
    private static readonly IReadOnlyDictionary<EventStatus, EventStatus[]> Transitions =
        new Dictionary<EventStatus, EventStatus[]>
        {
            [EventStatus.New]            = [EventStatus.Assigned, EventStatus.Cancelled],
            [EventStatus.Assigned]       = [EventStatus.InProgress, EventStatus.Assigned, EventStatus.Cancelled],
            [EventStatus.InProgress]     = [EventStatus.WaitingForInfo, EventStatus.Closed, EventStatus.Assigned, EventStatus.Cancelled],
            [EventStatus.WaitingForInfo] = [EventStatus.InProgress, EventStatus.Closed, EventStatus.Assigned, EventStatus.Cancelled],
            [EventStatus.Closed]         = [],
            [EventStatus.Cancelled]      = []
        };

    public static bool CanTransition(EventStatus from, EventStatus to) =>
        Transitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public static IReadOnlyCollection<EventStatus> GetAllowedTransitions(EventStatus from) =>
        Transitions.TryGetValue(from, out var allowed) ? allowed : [];

    public static bool IsTerminal(EventStatus status) => GetAllowedTransitions(status).Count == 0;

    public static void EnsureCanTransition(EventStatus from, EventStatus to)
    {
        if (!CanTransition(from, to))
            throw new InvalidStateTransitionException(from, to);
    }
}

public sealed class InvalidStateTransitionException(EventStatus from, EventStatus to)
    : InvalidOperationException($"Illegal transition {from} -> {to}")
{
    public EventStatus From { get; } = from;
    public EventStatus To { get; } = to;
}
