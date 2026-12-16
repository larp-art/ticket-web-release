using System.Buffers.Binary;
using System.IO.Compression;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Services;
using ZXing;
using ZXing.Common;
using Xunit;

namespace LarpArt.Tests;

public class TicketCodeTests
{
    [Fact]
    public void Encode_Decode_RoundTrip()
    {
        for (var i = 0; i < 1000; i++)
        {
            var token = Guid.NewGuid();
            var digits = TicketCode.Encode(token);
            Assert.Equal(TicketCode.Length, digits.Length);
            Assert.All(digits, c => Assert.True(char.IsAsciiDigit(c)));
            Assert.True(TicketCode.TryDecode(digits, out var decoded));
            Assert.Equal(token, decoded);
        }
    }

    [Fact]
    public void Encode_HandlesExtremes()
    {
        var max = new Guid(Enumerable.Repeat((byte)0xFF, 16).ToArray());
        Assert.True(TicketCode.TryDecode(TicketCode.Encode(max), out var m));
        Assert.Equal(max, m);
        Assert.True(TicketCode.TryDecode(TicketCode.Encode(Guid.Empty), out var e));
        Assert.Equal(Guid.Empty, e);
    }

    [Fact]
    public void Decode_AcceptsSeparators()
    {
        var token = Guid.NewGuid();
        var digits = TicketCode.Encode(token);
        var spaced = string.Join(' ', digits.Chunk(4).Select(c => new string(c))) + "\r\n";
        Assert.True(TicketCode.TryDecode(spaced, out var decoded));
        Assert.Equal(token, decoded);
    }

    [Fact]
    public void Decode_RejectsTyposAndForeignCodes()
    {
        var digits = TicketCode.Encode(Guid.NewGuid());
        // jede einzelne falsche Ziffer fällt durch die Prüfziffer
        for (var i = 0; i < digits.Length; i++)
        {
            var wrong = digits.ToCharArray();
            wrong[i] = (char)('0' + (wrong[i] - '0' + 3) % 10);
            Assert.False(TicketCode.TryDecode(new string(wrong), out _));
        }
        Assert.False(TicketCode.TryDecode("4006381333931", out _));      // EAN-13 einer Ware
        Assert.False(TicketCode.TryDecode("123", out _));                // Ticketnummer
        Assert.False(TicketCode.TryDecode("A" + digits[1..], out _));
        Assert.False(TicketCode.TryDecode(null, out _));
    }

    [Theory]
    [InlineData(BarcodeFormat.QR_CODE)]
    [InlineData(BarcodeFormat.CODE_128)]
    public void Png_IsScannable(BarcodeFormat format)
    {
        var digits = TicketCode.Encode(Guid.NewGuid());
        var png = format == BarcodeFormat.QR_CODE ? TicketCodeRenderer.QrPng(digits) : TicketCodeRenderer.BarcodePng(digits);

        var (width, height, gray) = DecodeGrayPng(png);
        var source = new RGBLuminanceSource(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        var result = new MultiFormatReader().decode(new BinaryBitmap(new HybridBinarizer(source)),
            new Dictionary<DecodeHintType, object> { [DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat> { format } });

        Assert.NotNull(result);
        Assert.Equal(digits, result.Text);
    }

    [Fact]
    public void Svg_ContainsPath()
    {
        var digits = TicketCode.Encode(Guid.NewGuid());
        Assert.StartsWith("<svg", TicketCodeRenderer.QrSvg(digits));
        Assert.Contains("<path", TicketCodeRenderer.BarcodeSvg(digits));
    }

    [Fact]
    public void EmailCid_MatchesHtml()
    {
        var id = Guid.NewGuid();
        var html = TicketCodeEmail.Html(id, TicketCode.FormatQrAndBarcode, 17);
        var matches = TicketCodeEmail.CidPattern.Matches(html);
        Assert.Equal(2, matches.Count);
        Assert.All(matches, m => Assert.Equal(id.ToString(), m.Groups[3].Value));
        Assert.Contains("#17", html);
    }

    // Minimaler Leser für die vom Renderer erzeugten PNGs (8-Bit-Graustufen, Filter 0)
    private static (int Width, int Height, byte[] Gray) DecodeGrayPng(byte[] png)
    {
        var pos = 8;
        int width = 0, height = 0;
        using var idat = new MemoryStream();
        while (pos < png.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = png.AsSpan(pos + 8, len);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
            }
            else if (type == "IDAT") idat.Write(data);
            pos += 12 + len;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var gray = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(0, bytes[y * (width + 1)]);
            Array.Copy(bytes, y * (width + 1) + 1, gray, y * width, width);
        }
        return (width, height, gray);
    }
}
