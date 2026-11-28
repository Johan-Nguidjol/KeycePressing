namespace Pressing.Core;

public sealed record Payment(
    Guid Id,
    Guid TicketId,
    decimal Amount,
    string CurrencyCode,
    DateTimeOffset PaidAt,
    PaymentMethod Method);

public enum PaymentMethod
{
    Cash,
    MobileMoney,
    BankTransfer,
    Other
}
