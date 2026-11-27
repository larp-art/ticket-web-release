using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LarpArt.Api.Services;
using Xunit;

namespace LarpArt.Tests;

// Signatur der Aktionen der Check-In-App: nur wer den Sitzungsschlüssel kennt, kann Aktionen im Namen einer Person einreichen
public class CheckInSecurityTests
{
    private static readonly string Key = CheckInSecurity.NewSigningKey();

    private static OperationDto Op(object? data = null, Guid? user = null) => new(
        Guid.NewGuid(), user ?? Guid.NewGuid(), "MarkPaid", Guid.NewGuid(), new DateTime(2027, 6, 1, 9, 14, 0, 123, DateTimeKind.Utc), true,
        data == null ? null : JsonSerializer.SerializeToElement(data));

    private static OperationDto Signed(OperationDto op, string key) => op with
    {
        Signature = Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key), Encoding.UTF8.GetBytes(CheckInSecurity.Canonical(op)))),
    };

    [Fact]
    public void ValidSignature_IsAccepted()
    {
        var op = Signed(Op(new { amount = 130, waiveSurcharge = false, note = "Zelt für Jürgen" }), Key);
        Assert.True(CheckInSecurity.VerifySignature(op, Key));
    }

    [Fact]
    public void ChangedAmount_OtherKey_OrOtherUser_AreRejected()
    {
        var op = Signed(Op(new { amount = 130 }), Key);
        Assert.False(CheckInSecurity.VerifySignature(op with { Data = JsonSerializer.SerializeToElement(new { amount = 1 }) }, Key));
        Assert.False(CheckInSecurity.VerifySignature(op, CheckInSecurity.NewSigningKey()));
        Assert.False(CheckInSecurity.VerifySignature(op with { UserId = Guid.NewGuid() }, Key));
        Assert.False(CheckInSecurity.VerifySignature(op with { Signature = null }, Key));
        Assert.False(CheckInSecurity.VerifySignature(op with { Signature = "kein-base64!" }, Key));
    }

    // Derselbe feste Prüfwert steht in der App (Larp-Art-Desktop, SecurityTests) — beide müssen exakt gleich signieren
    [Fact]
    public void Canonical_MatchesApp()
    {
        var op = new OperationDto(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "MarkPaid", Guid.Parse("33333333-3333-3333-3333-333333333333"), new DateTime(2027, 6, 1, 9, 14, 0, 123, DateTimeKind.Utc), true,
            JsonSerializer.SerializeToElement(new { amount = 130, note = "Zelt für Jürgen" }, CheckInSyncService.Json));
        Assert.Equal(
            @"11111111111111111111111111111111|22222222222222222222222222222222|MarkPaid|33333333333333333333333333333333|1811841240123|{""amount"":130,""note"":""Zelt f\u00FCr J\u00FCrgen""}",
            CheckInSecurity.Canonical(op));
    }

    [Fact]
    public void Canonical_IsStableAcrossJsonRoundTrip()
    {
        // Wie auf dem Weg App → HTTP → Server: das Element wird als Text übertragen und neu gelesen
        var op = Op(new { amount = 130.5m, text = "Ümlaut \"quoted\"" });
        var wire = JsonSerializer.Serialize(op, CheckInSyncService.Json);
        var received = JsonSerializer.Deserialize<OperationDto>(wire, CheckInSyncService.Json)!;
        Assert.Equal(CheckInSecurity.Canonical(op), CheckInSecurity.Canonical(received));
    }
}
