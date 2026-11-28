namespace Pressing.Core;

public sealed record ReceiptDocument(
    string ClientName,
    string ClientPhone,
    string TicketNumber,
    DateTimeOffset CreatedAt,
    bool IsExpress,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal Balance,
    IReadOnlyList<ReceiptLine> Items,
    string BusinessName = "L’Atelier du Lavage",
    string BusinessAddress = "",
    string BusinessPhone = "",
    string BusinessEmail = "");

public sealed record ReceiptLine(
    string Category,
    string Description,
    decimal UnitPrice,
    DateTimeOffset DepositedAt,
    DateTimeOffset ExpectedPickupAt,
    string Status);
