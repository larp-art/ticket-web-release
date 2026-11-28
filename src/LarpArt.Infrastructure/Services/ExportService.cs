using ClosedXML.Excel;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace LarpArt.Infrastructure.Services;

public class ExportService(AppDbContext db) : IExportService
{
    public async Task<byte[]> ExportOrdersToExcelAsync(Guid eventId, CancellationToken ct = default)
    {
        var orders = await db.Orders
            .Include(o => o.Tickets).ThenInclude(t => t.TicketType)
            .Where(o => o.Tickets.Any(t => t.TicketType.EventId == eventId))
            .OrderBy(o => o.CreatedAt)
            .ToListAsync(ct);

        var userIds = orders.Select(o => o.UserId).Distinct().ToList();
        var users = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, ct);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Bestellungen");

        ws.Cell(1, 1).Value = "Bestellnummer";
        ws.Cell(1, 2).Value = "Vorname";
        ws.Cell(1, 3).Value = "Nachname";
        ws.Cell(1, 4).Value = "E-Mail";
        ws.Cell(1, 5).Value = "Tickettyp";
        ws.Cell(1, 6).Value = "Kategorie";
        ws.Cell(1, 7).Value = "Ticketcode";
        ws.Cell(1, 8).Value = "Bestellt am";
        ws.Cell(1, 9).Value = "Status";

        var row = 2;
        foreach (var order in orders)
        {
            users.TryGetValue(order.UserId, out var user);
            foreach (var ticket in order.Tickets)
            {
                ws.Cell(row, 1).Value = order.Id.ToString()[..8].ToUpper();
                ws.Cell(row, 2).Value = user?.FirstName ?? "";
                ws.Cell(row, 3).Value = user?.LastName ?? "";
                ws.Cell(row, 4).Value = user?.Email ?? "";
                ws.Cell(row, 5).Value = ticket.TicketType.Name;
                ws.Cell(row, 6).Value = ticket.Category.ToString();
                ws.Cell(row, 7).Value = ticket.TicketCode;
                ws.Cell(row, 8).Value = order.CreatedAt.ToString("dd.MM.yyyy HH:mm");
                ws.Cell(row, 9).Value = order.Status.ToString();
                row++;
            }
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportUsersToExcelAsync(CancellationToken ct = default)
    {
        var users = await db.Users.OrderBy(u => u.LastName).ToListAsync(ct);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Benutzer");

        ws.Cell(1, 1).Value = "Vorname";
        ws.Cell(1, 2).Value = "Nachname";
        ws.Cell(1, 3).Value = "E-Mail";
        ws.Cell(1, 4).Value = "Registriert am";
        ws.Cell(1, 5).Value = "Unbegrenzte Tickets";

        var row = 2;
        foreach (var user in users)
        {
            ws.Cell(row, 1).Value = user.FirstName;
            ws.Cell(row, 2).Value = user.LastName;
            ws.Cell(row, 3).Value = user.Email;
            ws.Cell(row, 4).Value = user.CreatedAt.ToString("dd.MM.yyyy");
            ws.Cell(row, 5).Value = user.UnlimitedTickets ? "Ja" : "Nein";
            row++;
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportApplicationsToExcelAsync(Guid eventId, CancellationToken ct = default)
    {
        var applications = await db.TicketApplications
            .Include(a => a.PrimaryTicketType)
            .Include(a => a.SecondaryTicketType)
            .Include(a => a.FallbackStandardTicketType)
            .Where(a => a.PrimaryTicketType.EventId == eventId)
            .OrderBy(a => a.SubmittedAt)
            .ToListAsync(ct);

        var userIds = applications.Select(a => a.UserId).Distinct().ToList();
        var users = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, ct);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Bewerbungen");

        ws.Cell(1, 1).Value = "Vorname";
        ws.Cell(1, 2).Value = "Nachname";
        ws.Cell(1, 3).Value = "E-Mail";
        ws.Cell(1, 4).Value = "Primärwunsch";
        ws.Cell(1, 5).Value = "Sekundärwunsch";
        ws.Cell(1, 6).Value = "Standard-Fallback";
        ws.Cell(1, 7).Value = "Status";
        ws.Cell(1, 8).Value = "Eingereicht am";
        ws.Cell(1, 9).Value = "Entschieden am";
        ws.Cell(1, 10).Value = "Admin-Notizen";

        var row = 2;
        foreach (var app in applications)
        {
            users.TryGetValue(app.UserId, out var user);
            ws.Cell(row, 1).Value = user?.FirstName ?? "";
            ws.Cell(row, 2).Value = user?.LastName ?? "";
            ws.Cell(row, 3).Value = user?.Email ?? "";
            ws.Cell(row, 4).Value = app.PrimaryTicketType.Name;
            ws.Cell(row, 5).Value = app.SecondaryTicketType?.Name ?? "-";
            ws.Cell(row, 6).Value = app.FallbackStandardTicketType?.Name ?? "-";
            ws.Cell(row, 7).Value = app.Status.ToString();
            ws.Cell(row, 8).Value = app.SubmittedAt.ToString("dd.MM.yyyy HH:mm");
            ws.Cell(row, 9).Value = app.DecidedAt?.ToString("dd.MM.yyyy HH:mm") ?? "-";
            ws.Cell(row, 10).Value = app.AdminNotes ?? "";
            row++;
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportRegistrationsToExcelAsync(Guid eventId, CancellationToken ct = default)
    {
        var regs = await db.Registrations
            .Where(r => r.EventId == eventId && !r.IsDeleted)
            .OrderBy(r => r.TicketNumber).ThenBy(r => r.LastName).ThenBy(r => r.FirstName)
            .ToListAsync(ct);

        var categories = await db.EventParticipantCategories
            .Where(c => c.EventId == eventId)
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var addons = await db.EventAdditionalBookings
            .Where(a => a.EventId == eventId)
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var regAddons = await db.RegistrationAddons
            .Where(a => addons.Keys.Contains(a.AdditionalBookingId) && a.Status == "Booked")
            .ToListAsync(ct);

        // Zusatzbuchungen kommen aus zwei Quellen: bei der Anmeldung gewählt (AdditionalBookingIdsJson)
        // und nachträglich per Self-Service gebucht (RegistrationAddons) — beide müssen kombiniert werden.
        var addonsByReg = new Dictionary<Guid, List<string>>();

        foreach (var reg in regs)
        {
            if (string.IsNullOrEmpty(reg.AdditionalBookingIdsJson)) continue;
            try
            {
                var ids = JsonSerializer.Deserialize<List<Guid>>(reg.AdditionalBookingIdsJson) ?? [];
                addonsByReg[reg.Id] = ids.Select(id => addons.GetValueOrDefault(id, "?")).ToList();
            }
            catch { /* ungültiges JSON ignorieren */ }
        }

        foreach (var a in regAddons)
        {
            if (!addonsByReg.TryGetValue(a.RegistrationId, out var list))
                addonsByReg[a.RegistrationId] = list = [];
            list.Add(addons.GetValueOrDefault(a.AdditionalBookingId, "?"));
        }

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Anmeldungen");

        string[] headers = [
            "Nr.", "Vorname", "Nachname", "E-Mail", "Geburtsdatum", "Adresse",
            "Kategorie", "Status", "Bezahlt (€)", "Zusatzbuchungen",
            "Charaktername", "Charaktergruppe", "Charaktertyp",
            "Zugew. Gruppe", "Zugew. Zimmer",
            "Eingecheckt", "Eingecheckt am", "Wichtige Info", "Angemeldet am"
        ];

        for (var c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1a3060");
            cell.Style.Font.FontColor = XLColor.White;
        }

        var row = 2;
        foreach (var reg in regs)
        {
            var addonNames = addonsByReg.TryGetValue(reg.Id, out var names)
                ? string.Join(", ", names)
                : "";

            ws.Cell(row, 1).Value  = reg.TicketNumber?.ToString() ?? "";
            ws.Cell(row, 2).Value  = reg.FirstName;
            ws.Cell(row, 3).Value  = reg.LastName;
            ws.Cell(row, 4).Value  = reg.Email;
            ws.Cell(row, 5).Value  = reg.BirthDate.ToString("dd.MM.yyyy");
            ws.Cell(row, 6).Value  = reg.Address;
            ws.Cell(row, 7).Value  = categories.GetValueOrDefault(reg.ParticipantCategoryId, "?");
            ws.Cell(row, 8).Value  = reg.Status;
            ws.Cell(row, 9).Value  = reg.PaidAmount.HasValue ? (double)reg.PaidAmount.Value : 0d;
            ws.Cell(row, 10).Value = addonNames;
            ws.Cell(row, 11).Value = reg.CharacterName ?? "";
            ws.Cell(row, 12).Value = reg.CharacterGroup ?? "";
            ws.Cell(row, 13).Value = reg.CharacterType ?? "";
            ws.Cell(row, 14).Value = reg.AssignedGroup ?? "";
            ws.Cell(row, 15).Value = reg.AssignedRoom ?? "";
            ws.Cell(row, 16).Value = reg.CheckedIn ? "Ja" : "Nein";
            ws.Cell(row, 17).Value = reg.CheckedInAt?.ToString("dd.MM.yyyy HH:mm") ?? "";
            ws.Cell(row, 18).Value = reg.ImportantInfo ?? "";
            ws.Cell(row, 19).Value = reg.CreatedAt.ToString("dd.MM.yyyy HH:mm");

            if (reg.Status is "Cancelled" or "Transferred")
                ws.Row(row).Style.Font.FontColor = XLColor.Gray;

            row++;
        }

        ws.Columns().AdjustToContents();
        ws.Column(6).Width = Math.Min(ws.Column(6).Width, 40); // Adresse nicht zu breit
        ws.Column(18).Width = Math.Min(ws.Column(18).Width, 50); // Wichtige Info

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
