using Pressing.Lan.Desktop;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Tests;

/// <summary>
/// Tests unitaires pour le calcul des totaux et le formatage des reçus/tickets.
/// </summary>
public sealed class ReceiptAndBillingTests
{
    private static TicketReceiptRecord SampleReceipt() => new(
        Guid.NewGuid(),
        "TK-20261205-ABCD1234",
        DateTime.Now,
        true,
        1000m,
        "Client régulier",
        "Jean Dupont",
        "+237699001122",
        "Keyce Pressing",
        "Bastos, Yaoundé",
        "+237600000000",
        "FCFA",
        [
            new TicketReceiptItemRecord("Costume", "Noir 2 pièces", 3, 5000m, DateTime.Today.AddDays(2), "Ready", ["Lavage", "Repassage"])
        ],
        [
            new TicketReceiptPaymentRecord(10000m, "Cash", DateTime.Now)
        ],
        16000m,
        10000m,
        6000m);

    [Fact]
    public void MoneyFormatting_UsesPlainAsciiSpaceWithoutQuestionMarks()
    {
        var receipt = SampleReceipt();

        var formatted = TicketDocumentService.Money(15000m, receipt);

        Assert.Equal("15 000 FCFA", formatted);
        Assert.DoesNotContain('?', formatted);
        Assert.DoesNotContain('\u202F', formatted);
    }

    [Fact]
    public void PdfEscape_NormalizesTypographicCharactersForLatin1()
    {
        var input = "15\u202F000 — Chemise d’été (blanche)…";
        var escaped = TicketDocumentService.PdfEscape(input);

        Assert.Equal("15 000 - Chemise d'été \\(blanche\\)...", escaped);
        Assert.DoesNotContain('?', escaped);
    }

    [Fact]
    public void TicketSummary_ComputesBalanceCorrectly()
    {
        var summary = new TicketSummary(
            Guid.NewGuid(),
            "TK-20261205-0001",
            "Alice",
            DateTime.Now,
            15000m,
            5000m,
            3,
            "Deposited,Ready",
            DateTime.Today.AddDays(2),
            "");

        Assert.Equal(10000m, summary.Balance);
        Assert.Contains("Déposé", summary.DisplayStatuses);
        Assert.Contains("Prêt", summary.DisplayStatuses);
    }
}
