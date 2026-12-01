using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

public class ApplicationService(AppDbContext db) : IApplicationService
{
    public async Task<SubmitApplicationResult> SubmitAsync(SubmitApplicationRequest request, CancellationToken ct = default)
    {
        var primary = await db.TicketTypes.FindAsync([request.PrimaryTicketTypeId], ct);
        if (primary == null || !primary.RequiresApplication)
            return new SubmitApplicationResult(false, null, "Primärer Tickettyp erfordert kein Bewerbungsverfahren.");

        var existing = await db.TicketApplications
            .AnyAsync(a => a.UserId == request.UserId
                && a.PrimaryTicketTypeId == request.PrimaryTicketTypeId
                && a.Status == ApplicationStatus.Pending, ct);

        if (existing)
            return new SubmitApplicationResult(false, null, "Es liegt bereits eine offene Bewerbung vor.");

        var application = new TicketApplication
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            PrimaryTicketTypeId = request.PrimaryTicketTypeId,
            SecondaryTicketTypeId = request.SecondaryTicketTypeId,
            FallbackStandardTicketTypeId = request.FallbackStandardTicketTypeId,
            ApplicationText = request.ApplicationText,
            Status = ApplicationStatus.Pending
        };

        db.TicketApplications.Add(application);
        await db.SaveChangesAsync(ct);

        return new SubmitApplicationResult(true, application.Id, null);
    }

    public async Task<bool> DecideAsync(Guid applicationId, ApplicationStatus decision, string? adminNotes, CancellationToken ct = default)
    {
        var application = await db.TicketApplications.FindAsync([applicationId], ct);
        if (application == null) return false;

        application.Status = decision;
        application.AdminNotes = adminNotes;
        application.DecidedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return true;
    }
}
