using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

public class RegistrationEntityTests
{
    private static Registration MakeRegistration() => new()
    {
        Id = Guid.NewGuid(),
        EventId = Guid.NewGuid(),
        FirstName = "Max",
        LastName = "Müller",
        Email = "max@example.com",
        Address = "Musterstr. 1",
        BirthDate = new DateTime(1990, 1, 1),
        ParticipantCategoryId = Guid.NewGuid(),
        CryptCode = "ABCD1234",
        Status = "Pending",
    };

    // ── UpdateStatus: gültige Statuswerte ─────────────────────────────────

    [Theory]
    [InlineData("Pending")]
    [InlineData("Confirmed")]
    [InlineData("Waitlisted")]
    [InlineData("Paid")]
    [InlineData("PartialPayment")]
    [InlineData("Cancelled")]
    [InlineData("Transferred")]
    public void UpdateStatus_ValidStatus_SetsStatus(string status)
    {
        var reg = MakeRegistration();
        reg.UpdateStatus(status);
        Assert.Equal(status, reg.Status);
    }

    // ── UpdateStatus: ungültiger Status ───────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("pending")]   // case-sensitive
    [InlineData("CONFIRMED")] // case-sensitive
    [InlineData("Deleted")]
    public void UpdateStatus_InvalidStatus_ThrowsArgumentException(string status)
    {
        var reg = MakeRegistration();
        Assert.Throws<ArgumentException>(() => reg.UpdateStatus(status));
    }

    [Fact]
    public void UpdateStatus_InvalidStatus_DoesNotChangeStatus()
    {
        var reg = MakeRegistration();
        try { reg.UpdateStatus("Ungültig"); } catch { }
        Assert.Equal("Pending", reg.Status);
    }

    // ── UpdateStatus: TransferNote ─────────────────────────────────────────

    [Fact]
    public void UpdateStatus_WithTransferNote_SetsTransferNote()
    {
        var reg = MakeRegistration();
        reg.UpdateStatus("Transferred", "Erika Muster <erika@example.com>");
        Assert.Equal("Erika Muster <erika@example.com>", reg.TransferNote);
    }

    [Fact]
    public void UpdateStatus_WithoutTransferNote_LeavesTransferNoteUnchanged()
    {
        var reg = MakeRegistration();
        reg.TransferNote = "Vorher gesetzt";
        reg.UpdateStatus("Cancelled");
        Assert.Equal("Vorher gesetzt", reg.TransferNote);
    }

    [Fact]
    public void UpdateStatus_NullTransferNote_LeavesTransferNoteUnchanged()
    {
        var reg = MakeRegistration();
        reg.TransferNote = "Vorher";
        reg.UpdateStatus("Paid", null);
        Assert.Equal("Vorher", reg.TransferNote);
    }

    // ── Initialwerte ─────────────────────────────────────────────────────

    [Fact]
    public void NewRegistration_DefaultStatusIsPending()
    {
        var reg = new Registration();
        Assert.Equal("Pending", reg.Status);
    }

    [Fact]
    public void NewRegistration_CheckedInIsFalse()
    {
        var reg = new Registration();
        Assert.False(reg.CheckedIn);
    }

    [Fact]
    public void NewRegistration_CheckedInAtIsNull()
    {
        var reg = new Registration();
        Assert.Null(reg.CheckedInAt);
    }

    [Fact]
    public void NewRegistration_TicketNumberIsNull()
    {
        var reg = new Registration();
        Assert.Null(reg.TicketNumber);
    }

    [Fact]
    public void NewRegistration_CreatedAtIsSetToUtcNow()
    {
        var before = DateTime.UtcNow;
        var reg = new Registration();
        var after = DateTime.UtcNow;

        Assert.InRange(reg.CreatedAt, before, after);
    }
}
