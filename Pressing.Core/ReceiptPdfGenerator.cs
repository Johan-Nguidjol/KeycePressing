using System.Globalization;
using System.Text;

namespace Pressing.Core;

public static class ReceiptPdfGenerator
{
    public static byte[] Create(ReceiptDocument receipt)
    {
        var lines = new List<(string Text, int Size, bool Bold)>
        {
            (Trim(receipt.BusinessName.ToUpperInvariant(), 48), 20, true)
        };
        if (!string.IsNullOrWhiteSpace(receipt.BusinessAddress)) lines.Add((Trim(receipt.BusinessAddress, 72), 9, false));
        if (!string.IsNullOrWhiteSpace(receipt.BusinessPhone)) lines.Add((Trim(receipt.BusinessPhone, 72), 9, false));
        if (!string.IsNullOrWhiteSpace(receipt.BusinessEmail)) lines.Add((Trim(receipt.BusinessEmail, 72), 9, false));
        lines.AddRange([
            ("RECU CLIENT", 12, true),
            ($"Ticket : {receipt.TicketNumber}", 11, true),
            ($"Date : {receipt.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}", 10, false),
            ($"Client : {receipt.ClientName}", 10, false),
            ($"Telephone : {receipt.ClientPhone}", 10, false),
            (receipt.IsExpress ? "Traitement express" : "Traitement standard", 10, false),
            ("", 10, false),
            ("ARTICLES", 11, true)
        ]);

        foreach (var item in receipt.Items)
        {
            var label = string.IsNullOrWhiteSpace(item.Description) ? item.Category : $"{item.Category} - {item.Description}";
            lines.Add(($"{Trim(label, 44)}  {item.UnitPrice.ToString("N0", CultureInfo.InvariantCulture)} FCFA", 10, false));
            lines.Add(($"  Depose {item.DepositedAt.ToLocalTime():dd/MM/yyyy} | Retrait prevu {item.ExpectedPickupAt.ToLocalTime():dd/MM/yyyy} | {TranslateStatus(item.Status)}", 8, false));
        }

        var itemTotal = receipt.Items.Sum(x => x.UnitPrice);
        var surcharge = Math.Max(0, receipt.TotalAmount - itemTotal);
        if (surcharge > 0) lines.Add(($"Supplement express  {surcharge.ToString("N0", CultureInfo.InvariantCulture)} FCFA", 10, false));
        lines.Add(("", 10, false));
        lines.Add(($"TOTAL : {receipt.TotalAmount.ToString("N0", CultureInfo.InvariantCulture)} FCFA", 13, true));
        lines.Add(($"Paye : {receipt.PaidAmount.ToString("N0", CultureInfo.InvariantCulture)} FCFA", 10, false));
        lines.Add(($"Reste a payer : {receipt.Balance.ToString("N0", CultureInfo.InvariantCulture)} FCFA", 11, true));
        lines.Add(("", 10, false));
        lines.Add(("Merci de votre confiance.", 10, false));

        var content = new StringBuilder();
        var y = 790;
        foreach (var line in lines)
        {
            if (line.Text.Length == 0) { y -= 12; continue; }
            content.Append("BT /").Append(line.Bold ? "F2" : "F1").Append(' ')
                .Append(line.Size).Append(" Tf 48 ").Append(y)
                .Append(" Td (").Append(PdfEscape(line.Text)).AppendLine(") Tj ET");
            y -= line.Size + 9;
        }

        var streamBytes = Encoding.Latin1.GetBytes(content.ToString());
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            Join(Ascii($"<< /Length {streamBytes.Length} >>\nstream\n"), streamBytes, Ascii("endstream"))
        };

        using var pdf = new MemoryStream();
        Write(pdf, Ascii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n"));
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Position);
            Write(pdf, Ascii($"{i + 1} 0 obj\n"));
            Write(pdf, objects[i]);
            Write(pdf, Ascii("\nendobj\n"));
        }

        var xrefOffset = pdf.Position;
        Write(pdf, Ascii($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets.Skip(1)) Write(pdf, Ascii($"{offset:0000000000} 00000 n \n"));
        Write(pdf, Ascii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF"));
        return pdf.ToArray();
    }

    private static string TranslateStatus(string status) => status switch
    {
        "Deposited" => "Depose", "InProgress" => "En traitement", "Ready" => "Pret", "PickedUp" => "Retire", _ => status
    };

    private static string PdfEscape(string value)
    {
        var safe = new string(value.Select(c => c <= 255 && !char.IsControl(c) ? c : '?').ToArray());
        return safe.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..(max - 3)] + "...";
    private static byte[] Ascii(string value) => Encoding.Latin1.GetBytes(value);
    private static byte[] Join(params byte[][] parts) => parts.SelectMany(x => x).ToArray();
    private static void Write(Stream stream, byte[] bytes) => stream.Write(bytes, 0, bytes.Length);
}
