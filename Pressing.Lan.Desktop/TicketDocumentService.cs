using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using System.Windows;
using Pressing.Lan.Desktop.Services;
using QRCoder;

namespace Pressing.Lan.Desktop;

/// <summary>

/// Service de génération et d'impression des reçus/tickets de pressing.

/// </summary>

public sealed record SavedTicketDocuments(string PdfPath,string WordPath);

public static class TicketDocumentService
{
    public static async Task<SavedTicketDocuments> SaveBothAsync(PressingApiClient api,Guid ticketId,CancellationToken ct=default)
    {
        var receipt=await api.LoadTicketReceiptAsync(ticketId,ct);var directory=GetDirectory();Directory.CreateDirectory(directory);var stem=SafeName(receipt.TicketNumber);
        var pdf=Path.Combine(directory,stem+".pdf");var word=Path.Combine(directory,stem+".docx");
        await File.WriteAllBytesAsync(pdf,CreatePdf(receipt),ct);await File.WriteAllBytesAsync(word,CreateDocx(receipt),ct);
        return new(pdf,word);
    }
    public static async Task<string> SavePdfAsync(PressingApiClient api,Guid ticketId,CancellationToken ct=default)
    {
        var receipt=await api.LoadTicketReceiptAsync(ticketId,ct);var directory=GetDirectory();Directory.CreateDirectory(directory);var path=Path.Combine(directory,SafeName(receipt.TicketNumber)+".pdf");await File.WriteAllBytesAsync(path,CreatePdf(receipt),ct);return path;
    }
    public static async Task<string> SaveWordAsync(PressingApiClient api,Guid ticketId,CancellationToken ct=default)
    {
        var receipt=await api.LoadTicketReceiptAsync(ticketId,ct);var directory=GetDirectory();Directory.CreateDirectory(directory);var path=Path.Combine(directory,SafeName(receipt.TicketNumber)+".docx");await File.WriteAllBytesAsync(path,CreateDocx(receipt),ct);return path;
    }

    private static string GetDirectory()=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"PressingPro","Tickets");
    private static byte[] LoadLogo(){var resource=Application.GetResourceStream(new Uri("pack://application:,,,/Resources/keyce-pressing-logo.jpg",UriKind.Absolute))??throw new FileNotFoundException("Le logo Keyce Pressing est introuvable dans l’application.");using var input=resource.Stream;using var output=new MemoryStream();input.CopyTo(output);return output.ToArray();}
    private static string SafeName(string name)=>string.Concat(name.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'_':ch));
    private static readonly NumberFormatInfo MoneyNumberFormat = CreateMoneyNumberFormat();

    private static NumberFormatInfo CreateMoneyNumberFormat()
    {
        var nfi = (NumberFormatInfo)CultureInfo.GetCultureInfo("fr-FR").NumberFormat.Clone();
        nfi.NumberGroupSeparator = " ";
        nfi.CurrencyGroupSeparator = " ";
        return nfi;
    }

    internal static string Money(decimal value, TicketReceiptRecord r) =>
        value.ToString("N0", MoneyNumberFormat) + " " + r.CurrencyCode;

    private static byte[] CreatePdf(TicketReceiptRecord r)
    {
        var lines=new List<(string Text,int Size,bool Bold)>();
        if(r.IsExpress)lines.Add(("Lavage express : oui ("+Money(r.ExpressSurcharge,r)+")",10,false));
        lines.Add(("ARTICLES",11,true));
        foreach(var item in r.Items)lines.Add((item.Quantity+" x "+item.Category+(string.IsNullOrWhiteSpace(item.Description)?"":" — "+item.Description)+(item.Treatments.Count>0?" | Opérations : "+string.Join(", ",item.Treatments):"")+" | "+Money(item.UnitPrice,r)+" / pièce | "+Money(item.LineTotal,r)+" | retrait "+item.ExpectedPickupAt.ToString("dd/MM/yyyy"),9,false));
        if(!string.IsNullOrWhiteSpace(r.Notes)){lines.Add(("Observations :",10,true));foreach(var part in Wrap(r.Notes,90))lines.Add((part,9,false));}
        if(r.DiscountAmount>0)lines.Add(("REMISE : -"+Money(r.DiscountAmount,r)+(string.IsNullOrWhiteSpace(r.DiscountReason)?"":" ("+r.DiscountReason+")"),10,false));
        if(r.CreditUsed>0)lines.Add(("AVOIR UTILISE : -"+Money(r.CreditUsed,r),10,false));
        lines.Add(("TOTAL NET : "+Money(r.Total,r),12,true));lines.Add(("PAYE : "+Money(r.Paid,r),10,false));lines.Add(("RESTE A PAYER : "+Money(r.Balance,r),11,true));
        if(r.Payments.Count>0){lines.Add(("PAIEMENTS",10,true));foreach(var p in r.Payments.Take(8))lines.Add((p.PaidAt.ToString("dd/MM/yyyy HH:mm")+" · "+PaymentName(p.Method)+" · "+Money(p.Amount,r),9,false));if(r.Payments.Count>8)lines.Add(("Autres paiements inclus dans le total payé.",9,false));}
        lines.Add(("Conservez ce ticket pour le retrait des articles.",9,false));
        using var content=new MemoryStream();var logo=LoadLogo();WriteLatin(content,"q 72 0 0 82 48 690 cm /Im1 Do Q\n");
        void Draw(string text,int size,bool bold,int x,int y){var font=bold?"F2":"F1";WriteLatin(content,$"BT /{font} {size} Tf {x} {y} Td ({PdfEscape(text)}) Tj ET\n");}
        Draw(r.BusinessName,17,true,135,790);if(!string.IsNullOrWhiteSpace(r.BusinessAddress))Draw(r.BusinessAddress,9,false,135,769);if(!string.IsNullOrWhiteSpace(r.BusinessPhone))Draw("Téléphone : "+r.BusinessPhone,9,false,135,753);
        Draw("TICKET / REÇU DE PRESSING",12,true,135,723);Draw("Référence : "+r.TicketNumber+"   Dépôt : "+r.CreatedAt.ToString("dd/MM/yyyy HH:mm"),9,true,135,705);Draw("Client : "+r.ClientName+"   Téléphone : "+r.ClientPhone,9,false,135,688);
        using(var qrGenerator=new QRCodeGenerator())using(var qrData=qrGenerator.CreateQrCode(r.TicketNumber,QRCodeGenerator.ECCLevel.M))
        {
            var matrix=qrData.ModuleMatrix;const double cell=2.0;const double originX=477;const double originY=780;WriteLatin(content,"q 0 g\n");
            for(var row=0;row<matrix.Count;row++)for(var col=0;col<matrix[row].Length;col++)if(matrix[row][col])WriteLatin(content,$"{originX+col*cell:0.##} {originY-(row+1)*cell:0.##} {cell} {cell} re f\n");
            WriteLatin(content,"Q\n");
        }
        Draw("QR · "+r.TicketNumber,7,false,477,720);
        var y=654;foreach(var line in lines){Draw(line.Text,line.Size,line.Bold,48,y);y-=line.Size+6;}
        var stream=content.ToArray();using var pdf=new MemoryStream();WriteLatin(pdf,"%PDF-1.4\n%âãÏÓ\n");var offsets=new List<long>{0};
        void Obj(int id,string body){offsets.Add(pdf.Position);WriteLatin(pdf,$"{id} 0 obj\n{body}\nendobj\n");}
        Obj(1,"<< /Type /Catalog /Pages 2 0 R >>");Obj(2,"<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Obj(3,"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> /XObject << /Im1 7 0 R >> >> /Contents 6 0 R >>");
        Obj(4,"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");Obj(5,"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        offsets.Add(pdf.Position);WriteLatin(pdf,$"6 0 obj\n<< /Length {stream.Length} >>\nstream\n");pdf.Write(stream);WriteLatin(pdf,"endstream\nendobj\n");
        offsets.Add(pdf.Position);WriteLatin(pdf,$"7 0 obj\n<< /Type /XObject /Subtype /Image /Width 360 /Height 410 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {logo.Length} >>\nstream\n");pdf.Write(logo);WriteLatin(pdf,"\nendstream\nendobj\n");
        var xref=pdf.Position;WriteLatin(pdf,"xref\n0 8\n0000000000 65535 f \n");for(var i=1;i<offsets.Count;i++)WriteLatin(pdf,offsets[i].ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");WriteLatin(pdf,$"trailer\n<< /Size 8 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");return pdf.ToArray();
    }

    private static byte[] CreateDocx(TicketReceiptRecord r)
    {
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";XNamespace rel="http://schemas.openxmlformats.org/package/2006/relationships";XNamespace ct="http://schemas.openxmlformats.org/package/2006/content-types";XNamespace wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";XNamespace a="http://schemas.openxmlformats.org/drawingml/2006/main";XNamespace pic="http://schemas.openxmlformats.org/drawingml/2006/picture";XNamespace officeRel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var logo=LoadLogo();byte[] qrPng;
        using(var qrGenerator=new QRCodeGenerator())using(var qrData=qrGenerator.CreateQrCode(r.TicketNumber,QRCodeGenerator.ECCLevel.M))qrPng=new PngByteQRCode(qrData).GetGraphic(5);
        var body=new XElement(w+"body");
        void Paragraph(string text,bool bold=false,int size=22){var run=new XElement(w+"r",new XElement(w+"rPr",bold?new XElement(w+"b"):null,new XElement(w+"sz",new XAttribute(w+"val",size))),new XElement(w+"t",new XAttribute(XNamespace.Xml+"space","preserve"),text));body.Add(new XElement(w+"p",run));}
        body.Add(CreateImageParagraph(w,rel,wp,a,pic,officeRel,"rIdLogo","Keyce Pressing",658368,750568));
        body.Add(CreateImageParagraph(w,rel,wp,a,pic,officeRel,"rIdQr","QR ticket "+r.TicketNumber,800000,800000));
        Paragraph(r.BusinessName,true,34);if(!string.IsNullOrWhiteSpace(r.BusinessAddress))Paragraph(r.BusinessAddress);if(!string.IsNullOrWhiteSpace(r.BusinessPhone))Paragraph("Téléphone : "+r.BusinessPhone);
        Paragraph("TICKET / REÇU DE PRESSING",true,28);Paragraph("Référence : "+r.TicketNumber+"    Dépôt : "+r.CreatedAt.ToString("dd/MM/yyyy HH:mm"));Paragraph("Client : "+r.ClientName+"    Téléphone : "+r.ClientPhone);
        if(r.IsExpress)Paragraph("Lavage express : oui — "+Money(r.ExpressSurcharge,r));Paragraph("ARTICLES",true,24);
        foreach(var item in r.Items)Paragraph(item.Quantity+" x "+item.Category+(string.IsNullOrWhiteSpace(item.Description)?"":" — "+item.Description)+(item.Treatments.Count>0?" | Opérations : "+string.Join(", ",item.Treatments):"")+" | "+Money(item.UnitPrice,r)+" / pièce | "+Money(item.LineTotal,r)+" | retrait "+item.ExpectedPickupAt.ToString("dd/MM/yyyy"));
        if(!string.IsNullOrWhiteSpace(r.Notes))Paragraph("Observations : "+r.Notes);
        if(r.DiscountAmount>0)Paragraph("REMISE : -"+Money(r.DiscountAmount,r)+(string.IsNullOrWhiteSpace(r.DiscountReason)?"":" ("+r.DiscountReason+")"));
        if(r.CreditUsed>0)Paragraph("AVOIR UTILISÉ : -"+Money(r.CreditUsed,r));
        Paragraph("TOTAL NET : "+Money(r.Total,r),true,26);Paragraph("PAYÉ : "+Money(r.Paid,r));Paragraph("RESTE À PAYER : "+Money(r.Balance,r),true,24);
        if(r.Payments.Count>0){Paragraph("PAIEMENTS",true,22);foreach(var p in r.Payments)Paragraph(p.PaidAt.ToString("dd/MM/yyyy HH:mm")+" — "+PaymentName(p.Method)+" — "+Money(p.Amount,r));}
        Paragraph("Conservez ce ticket pour le retrait des articles.");body.Add(new XElement(w+"sectPr",new XElement(w+"pgSz",new XAttribute(w+"w",11906),new XAttribute(w+"h",16838)),new XElement(w+"pgMar",new XAttribute(w+"top",1000),new XAttribute(w+"right",1000),new XAttribute(w+"bottom",1000),new XAttribute(w+"left",1000))));
        var document=new XDocument(new XDeclaration("1.0","UTF-8","yes"),new XElement(w+"document",new XAttribute(XNamespace.Xmlns+"w",w),body));
        using var output=new MemoryStream();using(var archive=new ZipArchive(output,ZipArchiveMode.Create,true))
        {
            AddXml(archive,"[Content_Types].xml",new XDocument(new XElement(ct+"Types",new XAttribute(XNamespace.Xmlns+"",ct),new XElement(ct+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),new XElement(ct+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),new XElement(ct+"Default",new XAttribute("Extension","jpg"),new XAttribute("ContentType","image/jpeg")),new XElement(ct+"Default",new XAttribute("Extension","png"),new XAttribute("ContentType","image/png")),new XElement(ct+"Override",new XAttribute("PartName","/word/document.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")))));
            AddXml(archive,"_rels/.rels",new XDocument(new XElement(rel+"Relationships",new XAttribute(XNamespace.Xmlns+"",rel),new XElement(rel+"Relationship",new XAttribute("Id","rId1"),new XAttribute("Type","http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),new XAttribute("Target","word/document.xml")))));
            AddXml(archive,"word/_rels/document.xml.rels",new XDocument(new XElement(rel+"Relationships",new XAttribute(XNamespace.Xmlns+"",rel),new XElement(rel+"Relationship",new XAttribute("Id","rIdLogo"),new XAttribute("Type","http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),new XAttribute("Target","media/keyce-pressing-logo.jpg")),new XElement(rel+"Relationship",new XAttribute("Id","rIdQr"),new XAttribute("Type","http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"),new XAttribute("Target","media/ticket-qr.png")))));
            AddXml(archive,"word/document.xml",document);
            AddBinary(archive,"word/media/keyce-pressing-logo.jpg",logo);AddBinary(archive,"word/media/ticket-qr.png",qrPng);
        }
        return output.ToArray();
    }

    private static XElement CreateImageParagraph(XNamespace w,XNamespace rel,XNamespace wp,XNamespace a,XNamespace pic,XNamespace officeRel,string relation,string name,long cx,long cy)
    {
        var id=relation=="rIdLogo"?1:2;
        var picture=new XElement(pic+"pic",
            new XElement(pic+"nvPicPr",new XElement(pic+"cNvPr",new XAttribute("id",id),new XAttribute("name",name)),new XElement(pic+"cNvPicPr",new XElement(a+"picLocks",new XAttribute("noChangeAspect",1)))),
            new XElement(pic+"blipFill",new XElement(a+"blip",new XAttribute(officeRel+"embed",relation)),new XElement(a+"stretch",new XElement(a+"fillRect"))),
            new XElement(pic+"spPr",new XElement(a+"xfrm",new XElement(a+"off",new XAttribute("x",0),new XAttribute("y",0)),new XElement(a+"ext",new XAttribute("cx",cx),new XAttribute("cy",cy))),new XElement(a+"prstGeom",new XAttribute("prst","rect"),new XElement(a+"avLst"))));
        var graphic=new XElement(a+"graphic",new XElement(a+"graphicData",new XAttribute("uri",pic.NamespaceName),picture));
        var inline=new XElement(wp+"inline",new XAttribute("distT",0),new XAttribute("distB",0),new XAttribute("distL",0),new XAttribute("distR",0),new XElement(wp+"extent",new XAttribute("cx",cx),new XAttribute("cy",cy)),new XElement(wp+"docPr",new XAttribute("id",id),new XAttribute("name",name)),new XElement(wp+"cNvGraphicFramePr",new XElement(a+"graphicFrameLocks",new XAttribute("noChangeAspect",1))),graphic);
        return new XElement(w+"p",new XElement(w+"r",new XElement(w+"drawing",inline)));
    }

    private static void AddXml(ZipArchive archive,string name,XDocument document){var entry=archive.CreateEntry(name,CompressionLevel.Optimal);using var stream=entry.Open();document.Save(stream);}
    private static void AddBinary(ZipArchive archive,string name,byte[] data){var entry=archive.CreateEntry(name,CompressionLevel.Optimal);using var stream=entry.Open();stream.Write(data,0,data.Length);}
    private static IEnumerable<string> Wrap(string value,int width){var line=new StringBuilder();foreach(var word in value.Split(' ',StringSplitOptions.RemoveEmptyEntries)){if(line.Length+word.Length+1>width&&line.Length>0){yield return line.ToString();line.Clear();}if(line.Length>0)line.Append(' ');line.Append(word);}if(line.Length>0)yield return line.ToString();}
    internal static string PdfEscape(string value)
    {
        var normalized = value
            .Replace('\u202F', ' ')
            .Replace('\u00A0', ' ')
            .Replace('\u2014', '-')
            .Replace('\u2013', '-')
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"')
            .Replace("\u2026", "...")
            .Replace("\r", " ")
            .Replace("\n", " ");
        return normalized.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    }
    private static string PaymentName(string method)=>method switch{"Cash"=>"Espèces","MobileMoney"=>"Mobile Money","BankTransfer"=>"Virement","Other"=>"Autre",_=>method};
    private static void WriteLatin(Stream output,string value){var bytes=Encoding.Latin1.GetBytes(value);output.Write(bytes,0,bytes.Length);}
}
