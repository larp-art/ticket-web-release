using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using LarpArt.Domain.Entities;
using LarpArt.Localization;
using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace LarpArt.Infrastructure.Services;

// Erzeugt QR-Code und Strichcode (Code128) einer Ticketkennung als SVG (Webseite) oder PNG
// (eingebettetes Bild in E-Mails — SVG zeigen viele Mailprogramme nicht an). ZXing liefert nur
// die Modulmatrix; SVG und PNG schreiben wir selbst, damit dafür keine Bildbibliothek nötig ist.
public static class TicketCodeRenderer
{
    private const int BarcodeHeightModules = 60;

    // utf8: Inhalt als UTF-8-Bytes ohne ECI-Kennung (Überweisungs-QR, siehe TransferQr — Banking-Apps erwarten das so)
    public static string QrSvg(string content, bool utf8 = false) => ToSvg(QrMatrix(content, utf8), 1);

    public static string BarcodeSvg(string content) => ToSvg(BarcodeMatrix(content), BarcodeHeightModules);

    public static byte[] QrPng(string content, int scale = 8, bool utf8 = false) => ToPng(QrMatrix(content, utf8), 1, scale);

    public static byte[] BarcodePng(string content, int scale = 3) => ToPng(BarcodeMatrix(content), BarcodeHeightModules, scale);

    private static BitMatrix QrMatrix(string content, bool utf8 = false)
    {
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M,
            [EncodeHintType.MARGIN] = 4,
        };
        if (utf8)
        {
            hints[EncodeHintType.CHARACTER_SET] = "UTF-8";
            hints[EncodeHintType.DISABLE_ECI] = true;
        }
        return new MultiFormatWriter().encode(content, BarcodeFormat.QR_CODE, 0, 0, hints);
    }

    // Höhe 1: eine einzige Zeile Balken, die beim Ausgeben auf BarcodeHeightModules gestreckt wird.
    private static BitMatrix BarcodeMatrix(string content) =>
        new MultiFormatWriter().encode(content, BarcodeFormat.CODE_128, 0, 1, new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.MARGIN] = 10,
        });

    // rowHeight > 1 bei Strichcodes: jede Matrixzeile wird so hoch gezeichnet.
    private static string ToSvg(BitMatrix m, int rowHeight)
    {
        var height = m.Height * rowHeight;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {m.Width} {height}\" shape-rendering=\"crispEdges\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{m.Width}\" height=\"{height}\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
        for (var y = 0; y < m.Height; y++)
        {
            var x = 0;
            while (x < m.Width)
            {
                if (!m[x, y]) { x++; continue; }
                var start = x;
                while (x < m.Width && m[x, y]) x++;
                sb.Append(CultureInfo.InvariantCulture, $"M{start} {y * rowHeight}h{x - start}v{rowHeight}h-{x - start}z");
            }
        }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    private static byte[] ToPng(BitMatrix m, int rowHeight, int scale)
    {
        var width = m.Width * scale;
        var height = m.Height * rowHeight * scale;

        // 8-Bit-Graustufen, jede Zeile mit Filterbyte 0
        var raw = new byte[(width + 1) * height];
        for (var py = 0; py < height; py++)
        {
            var my = py / (rowHeight * scale);
            var offset = py * (width + 1);
            raw[offset] = 0;
            for (var px = 0; px < width; px++)
                raw[offset + 1 + px] = m[px / scale, my] ? (byte)0 : (byte)255;
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;  // Bittiefe
        ihdr[9] = 0;  // Graustufen
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = Crc32(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] type, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}

// Ticketkennung in E-Mails: Der Text verweist per cid: auf die Bilder, erzeugt werden sie erst
// beim Versand (SmtpEmailService) aus dem dann aktuellen Token. Im Postausgang steht so nur die
// Anmeldungs-Id, und ein zwischenzeitlich neu ausgestellter Token landet richtig in der Mail.
public static class TicketCodeEmail
{
    public static readonly System.Text.RegularExpressions.Regex CidPattern =
        new(@"cid:(ticketcode-(qr|barcode)-([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}))",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string Html(Guid registrationId, string format, int? ticketNumber)
    {
        var sb = new StringBuilder();
        sb.Append("""<div style="margin:24px 0;padding:16px;border:1px solid #ddd;border-radius:6px;text-align:center;">""");
        sb.Append($"""<p style="margin:0 0 12px 0;font-weight:bold;">{L.T("mail.ticketCode.title")}</p>""");
        if (TicketCode.ShowsQr(format))
            sb.Append(CultureInfo.InvariantCulture, $"""<img src="cid:ticketcode-qr-{registrationId}" alt="{L.T("mail.ticketCode.qrAlt")}" width="220" height="220" style="display:block;margin:0 auto 12px auto;">""");
        if (TicketCode.ShowsBarcode(format))
            sb.Append(CultureInfo.InvariantCulture, $"""<img src="cid:ticketcode-barcode-{registrationId}" alt="{L.T("mail.ticketCode.barcodeAlt")}" width="400" style="display:block;margin:0 auto 12px auto;max-width:100%;">""");
        if (ticketNumber.HasValue)
            sb.Append(CultureInfo.InvariantCulture, $"""<p style="margin:0;font-size:1.1em;">{L.T("mail.ticketCode.ticketNumber", ("number", $"<strong>#{ticketNumber}</strong>"))}</p>""");
        sb.Append($"""<p style="margin:8px 0 0 0;font-size:0.8em;color:#777;">{L.T("mail.ticketCode.hint")}</p>""");
        sb.Append("</div>");
        return sb.ToString();
    }
}
