namespace Pressing.Core;

public sealed record Ticket(
    Guid Id,
    string TicketNumber,
    Guid ClientId,
    DateTimeOffset CreatedAt,
    bool IsExpress,
    IReadOnlyList<TicketItem> Items);

public sealed record TicketItem(
    Guid Id,
    string Category,
    string Description,
    decimal UnitPrice,
    DateTimeOffset DepositedAt,
    DateTimeOffset ExpectedPickupAt,
    ItemStatus Status);

public enum ItemStatus
{
    Deposited,
    InProgress,
    Ready,
    PickedUp
}
