using LarpArt.Domain.Enums;

namespace LarpArt.Application.Interfaces;

public interface IApplicationService
{
    Task<SubmitApplicationResult> SubmitAsync(SubmitApplicationRequest request, CancellationToken ct = default);
    Task<bool> DecideAsync(Guid applicationId, ApplicationStatus decision, string? adminNotes, CancellationToken ct = default);
}

public record SubmitApplicationRequest(
    Guid UserId,
    Guid PrimaryTicketTypeId,
    Guid? SecondaryTicketTypeId,
    Guid? FallbackStandardTicketTypeId,
    string? ApplicationText
);

public record SubmitApplicationResult(bool Success, Guid? ApplicationId, string? Error);
