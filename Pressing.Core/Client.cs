namespace Pressing.Core;

public sealed record Client(
    Guid Id,
    string LastName,
    string FirstName,
    string PhoneNumber,
    string? WhatsAppNumber,
    DateTimeOffset CreatedAt)
{
    public string FullName => $"{FirstName} {LastName}";
}
