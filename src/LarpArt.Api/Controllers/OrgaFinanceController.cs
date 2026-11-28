using LarpArt.Api.Authorization;
using LarpArt.Infrastructure.Services;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// Orga-Finanzen: Budget-Kategorien, Buchungen (mit Beleg) und Auswertung eines Themenbereichs
// der Art "finance". Eigenes Recht "Orga-Finanzen" (Policy "OrgaFinance").
[ApiController]
[Route("api/orga/finance/{areaId:guid}")]
[Authorize(Policy = "OrgaFinance")]
[RequireFeature(FeatureFlagService.OrgaAreaKey)]
public class OrgaFinanceController(AppDbContext db, OrgaFinanceService finance, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    private static readonly HashSet<string> Kinds = ["expense", "income"];
    private static readonly HashSet<string> ReceiptExtensions = [".pdf", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".heic"];
    private const long MaxReceiptSize = 20_000_000;
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string StorageDir => Path.Combine(
        config["UploadsPath"] ?? Path.Combine(env.ContentRootPath, "uploads"), "_orga");

    private Task<bool> IsFinanceAreaAsync(Guid areaId, CancellationToken ct) =>
        db.OrgaAreas.AnyAsync(a => a.Id == areaId && a.Kind == "finance", ct);

    [HttpGet]
    public async Task<IActionResult> Get(Guid areaId, CancellationToken ct)
    {
        if (!await IsFinanceAreaAsync(areaId, ct)) return NotFound();
        var summary = await finance.GetSummaryAsync(areaId, ct);
        var entries = await db.OrgaFinanceEntries.AsNoTracking()
            .Where(e => e.AreaId == areaId)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt)
            .Select(e => new
            {
                e.Id, e.Kind, e.Date, e.Amount, e.Description, e.Counterparty, e.CategoryId,
                CategoryName = e.Category != null ? e.Category.Name : null,
                e.ReceiptFileName, HasReceipt = e.ReceiptStoredName != null, e.CreatedAt,
            })
            .ToListAsync(ct);
        return Ok(new { summary.Categories, summary.RegistrationIncome, summary.Totals, Entries = entries });
    }

    // ── Kategorien ───────────────────────────────────────────────────────────

    [HttpPost("categories")]
    public async Task<IActionResult> CreateCategory(Guid areaId, [FromBody] FinanceCategoryRequest request, CancellationToken ct)
    {
        if (!await IsFinanceAreaAsync(areaId, ct)) return NotFound();
        var error = Validate(request);
        if (error != null) return BadRequest(new { error });
        var maxOrder = await db.OrgaFinanceCategories.Where(c => c.AreaId == areaId).MaxAsync(c => (int?)c.SortOrder, ct) ?? -1;
        var category = new OrgaFinanceCategory
        {
            Id = Guid.NewGuid(), AreaId = areaId, Name = request.Name.Trim(), Kind = request.Kind,
            PlannedAmount = Round(request.PlannedAmount), SortOrder = request.SortOrder ?? maxOrder + 1,
        };
        db.OrgaFinanceCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { category.Id });
    }

    [HttpPut("categories/{id:guid}")]
    public async Task<IActionResult> UpdateCategory(Guid areaId, Guid id, [FromBody] FinanceCategoryRequest request, CancellationToken ct)
    {
        var category = await db.OrgaFinanceCategories.FirstOrDefaultAsync(c => c.Id == id && c.AreaId == areaId, ct);
        if (category == null) return NotFound();
        var error = Validate(request);
        if (error != null) return BadRequest(new { error });
        category.Name = request.Name.Trim();
        category.Kind = request.Kind;
        category.PlannedAmount = Round(request.PlannedAmount);
        if (request.SortOrder.HasValue) category.SortOrder = request.SortOrder.Value;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // Buchungen der Kategorie bleiben erhalten (Kategorie wird dort entfernt).
    [HttpDelete("categories/{id:guid}")]
    public async Task<IActionResult> DeleteCategory(Guid areaId, Guid id, CancellationToken ct)
    {
        var category = await db.OrgaFinanceCategories.FirstOrDefaultAsync(c => c.Id == id && c.AreaId == areaId, ct);
        if (category == null) return NotFound();
        db.OrgaFinanceCategories.Remove(category);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Buchungen ────────────────────────────────────────────────────────────

    [HttpPost("entries")]
    [RequestSizeLimit(MaxReceiptSize + 1_000_000)]
    public async Task<IActionResult> CreateEntry(Guid areaId, [FromForm] FinanceEntryRequest request, CancellationToken ct)
    {
        if (!await IsFinanceAreaAsync(areaId, ct)) return NotFound();
        var entry = new OrgaFinanceEntry { Id = Guid.NewGuid(), AreaId = areaId, CreatedByUserId = UserId };
        var error = await ApplyAsync(entry, request, ct);
        if (error != null) return BadRequest(new { error });
        if (request.Receipt != null)
        {
            var receiptError = await SaveReceiptAsync(entry, request.Receipt, ct);
            if (receiptError != null) return BadRequest(new { error = receiptError });
        }
        db.OrgaFinanceEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new { entry.Id });
    }

    [HttpPut("entries/{id:guid}")]
    [RequestSizeLimit(MaxReceiptSize + 1_000_000)]
    public async Task<IActionResult> UpdateEntry(Guid areaId, Guid id, [FromForm] FinanceEntryRequest request, CancellationToken ct)
    {
        var entry = await db.OrgaFinanceEntries.FirstOrDefaultAsync(e => e.Id == id && e.AreaId == areaId, ct);
        if (entry == null) return NotFound();
        var error = await ApplyAsync(entry, request, ct);
        if (error != null) return BadRequest(new { error });

        if (request.Receipt != null || request.RemoveReceipt)
        {
            var old = entry.ReceiptStoredName;
            entry.ReceiptFileName = entry.ReceiptStoredName = entry.ReceiptContentType = null;
            if (request.Receipt != null)
            {
                var receiptError = await SaveReceiptAsync(entry, request.Receipt, ct);
                if (receiptError != null) return BadRequest(new { error = receiptError });
            }
            if (old != null) TryDeleteFile(old);
        }
        entry.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("entries/{id:guid}")]
    public async Task<IActionResult> DeleteEntry(Guid areaId, Guid id, CancellationToken ct)
    {
        var entry = await db.OrgaFinanceEntries.FirstOrDefaultAsync(e => e.Id == id && e.AreaId == areaId, ct);
        if (entry == null) return NotFound();
        db.OrgaFinanceEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        if (entry.ReceiptStoredName != null) TryDeleteFile(entry.ReceiptStoredName);
        return NoContent();
    }

    [HttpGet("entries/{id:guid}/receipt")]
    public async Task<IActionResult> GetReceipt(Guid areaId, Guid id, CancellationToken ct)
    {
        var entry = await db.OrgaFinanceEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.AreaId == areaId, ct);
        if (entry?.ReceiptStoredName == null) return NotFound();
        var path = Path.Combine(StorageDir, entry.ReceiptStoredName);
        if (!System.IO.File.Exists(path)) return NotFound();
        return PhysicalFile(path, entry.ReceiptContentType ?? "application/octet-stream", entry.ReceiptFileName ?? entry.ReceiptStoredName);
    }

    // CSV für Excel (Semikolon, deutsches Zahlenformat, UTF-8 mit BOM): alle Buchungen und
    // als eigene Zeilen die Einnahmen aus Anmeldungen je Veranstaltung (Ist).
    [HttpGet("export.csv")]
    public async Task<IActionResult> Export(Guid areaId, CancellationToken ct)
    {
        var area = await db.OrgaAreas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == areaId && a.Kind == "finance", ct);
        if (area == null) return NotFound();
        var summary = await finance.GetSummaryAsync(areaId, ct);
        var entries = await db.OrgaFinanceEntries.AsNoTracking().Include(e => e.Category)
            .Where(e => e.AreaId == areaId).OrderBy(e => e.Date).ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("Datum;Art;Kategorie;Beschreibung;Gegenpartei;Betrag;Beleg");
        foreach (var e in entries)
        {
            var signed = e.Kind == "expense" ? -e.Amount : e.Amount;
            sb.AppendLine(string.Join(';',
                e.Date.ToString("dd.MM.yyyy", De), e.Kind == "expense" ? "Ausgabe" : "Einnahme",
                Csv(e.Category?.Name), Csv(e.Description), Csv(e.Counterparty),
                signed.ToString("0.00", De), Csv(e.ReceiptFileName)));
        }
        foreach (var r in summary.RegistrationIncome)
            sb.AppendLine(string.Join(';', "", "Einnahme", "Anmeldungen", Csv($"{r.Title} ({r.Registrations} Anmeldungen, Soll {r.Expected.ToString("0.00", De)})"),
                "", r.Paid.ToString("0.00", De), ""));
        sb.AppendLine(string.Join(';', "", "", "", "Saldo (Ist)", "", summary.Totals.Balance.ToString("0.00", De), ""));

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        var safeName = string.Concat(area.Title.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        return File(bytes, "text/csv; charset=utf-8", $"finanzen_{safeName}.csv");
    }

    // ── Hilfen ───────────────────────────────────────────────────────────────

    private static string? Validate(FinanceCategoryRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return "Name ist ein Pflichtfeld.";
        if (!Kinds.Contains(r.Kind)) return "Art muss Ausgabe oder Einnahme sein.";
        if (r.PlannedAmount is < 0) return "Der Planbetrag darf nicht negativ sein.";
        return null;
    }

    private async Task<string?> ApplyAsync(OrgaFinanceEntry entry, FinanceEntryRequest r, CancellationToken ct)
    {
        if (!Kinds.Contains(r.Kind)) return "Art muss Ausgabe oder Einnahme sein.";
        if (r.ParsedAmount is not > 0) return "Der Betrag muss größer als 0 sein.";
        if (string.IsNullOrWhiteSpace(r.Description)) return "Beschreibung ist ein Pflichtfeld.";
        if (r.CategoryId.HasValue && !await db.OrgaFinanceCategories.AnyAsync(c => c.Id == r.CategoryId && c.AreaId == entry.AreaId && c.Kind == r.Kind, ct))
            return "Kategorie nicht gefunden oder passt nicht zur Art (Ausgabe/Einnahme).";
        entry.Kind = r.Kind;
        entry.Amount = Math.Round(r.ParsedAmount!.Value, 2);
        entry.Date = DateTime.SpecifyKind(r.Date.Date, DateTimeKind.Utc);
        entry.Description = r.Description.Trim();
        entry.Counterparty = string.IsNullOrWhiteSpace(r.Counterparty) ? null : r.Counterparty.Trim();
        entry.CategoryId = r.CategoryId;
        return null;
    }

    private async Task<string?> SaveReceiptAsync(OrgaFinanceEntry entry, IFormFile file, CancellationToken ct)
    {
        if (file.Length == 0) return "Der Beleg ist leer.";
        if (file.Length > MaxReceiptSize) return "Der Beleg ist größer als 20 MB.";
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!ReceiptExtensions.Contains(ext)) return "Belege bitte als PDF oder Bild hochladen.";
        Directory.CreateDirectory(StorageDir);
        var storedName = $"{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(StorageDir, storedName)))
            await file.CopyToAsync(stream, ct);
        entry.ReceiptFileName = Path.GetFileName(file.FileName);
        entry.ReceiptStoredName = storedName;
        entry.ReceiptContentType = new FileExtensionContentTypeProvider().TryGetContentType(file.FileName, out var t) ? t : "application/octet-stream";
        return null;
    }

    private static decimal? Round(decimal? v) => v.HasValue ? Math.Round(v.Value, 2) : null;

    // Für Excel: Felder mit ; " oder Zeilenumbruch in Anführungszeichen; führende = + - @ entschärfen
    // (sonst wertet Excel sie als Formel aus).
    private static string Csv(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if ("=+-@".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    private void TryDeleteFile(string storedName)
    {
        try { System.IO.File.Delete(Path.Combine(StorageDir, Path.GetFileName(storedName))); } catch { }
    }
}

public record FinanceCategoryRequest(string Name, string Kind, decimal? PlannedAmount, int? SortOrder = null);

public class FinanceEntryRequest
{
    [FromForm] public string Kind { get; set; } = "expense";
    [FromForm] public DateTime Date { get; set; }
    // Als Text, damit "12.50" und "12,50" unabhängig von der Server-Kultur gleich gelesen werden
    // (die Formular-Bindung von ASP.NET nutzt sonst CurrentCulture).
    [FromForm] public string? Amount { get; set; }

    public decimal? ParsedAmount =>
        decimal.TryParse(Amount?.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    [FromForm] public string Description { get; set; } = string.Empty;
    [FromForm] public string? Counterparty { get; set; }
    [FromForm] public Guid? CategoryId { get; set; }
    [FromForm] public bool RemoveReceipt { get; set; }
    public IFormFile? Receipt { get; set; }
}
