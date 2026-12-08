using ClosedXML.Excel;
using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using LarpArt.Localization;

namespace LarpArt.Infrastructure.Services;

public class ExportService(AppDbContext db) : IExportService
{
    public async Task<byte[]> ExportUsersToExcelAsync(CancellationToken ct = default)
    {
        var users = await db.Users.OrderBy(u => u.LastName).ToListAsync(ct);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(L.T("export.users.sheet"));

        ws.Cell(1, 1).Value = L.T("export.column.firstName");
        ws.Cell(1, 2).Value = L.T("export.column.lastName");
        ws.Cell(1, 3).Value = L.T("export.column.email");
        ws.Cell(1, 4).Value = L.T("export.users.registeredOn");
        ws.Cell(1, 5).Value = L.T("export.users.unlimitedTickets");

        var row = 2;
        foreach (var user in users)
        {
            ws.Cell(row, 1).Value = user.FirstName;
            ws.Cell(row, 2).Value = user.LastName;
            ws.Cell(row, 3).Value = user.Email;
            ws.Cell(row, 4).Value = L.Date(user.CreatedAt);
            ws.Cell(row, 5).Value = Labels.YesNo(user.UnlimitedTickets);
            row++;
        }

        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // Status, Ticketart, Zusatzbuchungen und Charaktertyp stehen in der Sprache des Abrufs in der Tabelle (Bezeichnungen aus
    // dem Textkatalog bzw. Übersetzungen der eigenen Inhalte), nicht als Kennung aus der Datenbank.
    public async Task<byte[]> ExportRegistrationsToExcelAsync(Guid eventId, CancellationToken ct = default)
    {
        var regs = await db.Registrations
            .Where(r => r.EventId == eventId && !r.IsDeleted)
            .OrderBy(r => r.TicketNumber).ThenBy(r => r.LastName).ThenBy(r => r.FirstName)
            .ToListAsync(ct);

        var categories = await db.EventParticipantCategories
            .Where(c => c.EventId == eventId)
            .ToDictionaryAsync(c => c.Id, c => L.Content(c.Name), ct);

        var addons = await db.EventAdditionalBookings
            .Where(a => a.EventId == eventId)
            .ToDictionaryAsync(a => a.Id, a => L.Content(a.Name), ct);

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
        var ws = wb.Worksheets.Add(L.T("export.registrations.sheet"));

        string[] headers = [
            L.T("export.column.number"), L.T("export.column.firstName"), L.T("export.column.lastName"), L.T("export.column.email"),
            L.T("export.column.birthDate"), L.T("export.column.address"),
            L.T("export.column.category"), L.T("export.column.status"), L.T("export.column.paid"), L.T("export.column.addons"),
            L.T("export.column.characterName"), L.T("export.column.characterGroup"), L.T("export.column.characterType"),
            L.T("export.column.assignedGroup"), L.T("export.column.assignedRoom"),
            L.T("export.column.checkedIn"), L.T("export.column.checkedInAt"), L.T("export.column.importantInfo"), L.T("export.column.registeredAt")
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
            ws.Cell(row, 5).Value  = L.Date(reg.BirthDate);
            ws.Cell(row, 6).Value  = reg.Address;
            ws.Cell(row, 7).Value  = categories.GetValueOrDefault(reg.ParticipantCategoryId, "?");
            ws.Cell(row, 8).Value  = Labels.RegistrationStatus(reg.Status);
            ws.Cell(row, 9).Value  = reg.PaidAmount.HasValue ? (double)reg.PaidAmount.Value : 0d;
            ws.Cell(row, 10).Value = addonNames;
            ws.Cell(row, 11).Value = reg.CharacterName ?? "";
            ws.Cell(row, 12).Value = reg.CharacterGroup ?? "";
            ws.Cell(row, 13).Value = L.Content(reg.CharacterType);
            ws.Cell(row, 14).Value = reg.AssignedGroup ?? "";
            ws.Cell(row, 15).Value = reg.AssignedRoom ?? "";
            ws.Cell(row, 16).Value = Labels.YesNo(reg.CheckedIn);
            ws.Cell(row, 17).Value = (reg.CheckedInAt is { } checkedInAt ? L.DateAndTime(checkedInAt) : "");
            ws.Cell(row, 18).Value = reg.ImportantInfo ?? "";
            ws.Cell(row, 19).Value = L.DateAndTime(reg.CreatedAt);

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
