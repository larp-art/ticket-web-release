namespace LarpArt.Domain.Entities;

public class RegistrationAddon
{
    public Guid Id { get; set; }
    public Guid RegistrationId { get; set; }
    public Registration Registration { get; set; } = null!;
    public Guid AdditionalBookingId { get; set; }
    public EventAdditionalBooking AdditionalBooking { get; set; } = null!;

    // "Booked" oder "Waitlisted"
    public string Status { get; set; } = "Booked";
    public int? WaitlistPosition { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
