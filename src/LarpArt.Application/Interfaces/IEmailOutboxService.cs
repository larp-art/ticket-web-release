namespace LarpArt.Application.Interfaces;

public interface IEmailOutboxService
{
    Task QueueAsync(string to, string subject, string htmlBody, string label, Guid? registrationId = null, string? emailType = null, bool sendImmediately = false, CancellationToken ct = default);
    Task<int> GetPendingCountAsync(CancellationToken ct = default);
}
