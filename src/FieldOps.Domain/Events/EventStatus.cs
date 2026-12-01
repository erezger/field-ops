namespace FieldOps.Domain.Events;

public enum EventStatus
{
    New = 0,
    Assigned = 1,
    InProgress = 2,
    WaitingForInfo = 3,
    Closed = 4,
    Cancelled = 5
}
