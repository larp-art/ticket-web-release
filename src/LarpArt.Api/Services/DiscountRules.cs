using System.Security.Claims;
using System.Text.Json;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Services;

// Wer eine Rabattoption nutzen darf (EventDiscountOption): nur mit Konto (RequiresLogin) bzw. nur mit einer der Rollen
// (AllowedRolesJson, z.B. eine eigene Rolle "Vereinsmitglied" aus der Rollen-Matrix). Die Rollen werden frisch aus der
// Datenbank gelesen, nicht aus dem Token — eine gerade vergebene Rolle wirkt so ohne neues Einloggen.
public static class DiscountRules
{
    public const string NeedsLogin = "login";
    public const string MissingRole = "role";
    public const int MaxReasonLength = 1000;
    public const int MaxCodeLength = 64;
    // Gründe, warum ein richtiger Rabattcode nicht (mehr) einlösbar ist
    public const string CodeExpired = "expired";
    public const string CodeUsedUp = "used_up";

    public record Account(bool LoggedIn, IReadOnlySet<string> Roles)
    {
        public static readonly Account Anonymous = new(false, new HashSet<string>());
    }

    public static async Task<Account> LoadAccountAsync(ClaimsPrincipal user, UserManager<ApplicationUser> users)
    {
        if (user.Identity?.IsAuthenticated != true || !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return Account.Anonymous;
        var account = await users.FindByIdAsync(id.ToString());
        if (account == null) return Account.Anonymous;
        return new Account(true, (await users.GetRolesAsync(account)).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    // null = darf die Option nutzen, sonst NeedsLogin oder MissingRole
    public static string? Restriction(EventDiscountOption option, Account account)
    {
        var roles = AllowedRoles(option);
        if ((option.RequiresLogin || roles.Count > 0) && !account.LoggedIn) return NeedsLogin;
        if (roles.Count > 0 && !roles.Any(account.Roles.Contains)) return MissingRole;
        return null;
    }

    public static List<string> AllowedRoles(EventDiscountOption option)
    {
        if (string.IsNullOrWhiteSpace(option.AllowedRolesJson)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(option.AllowedRolesJson)?.Where(r => !string.IsNullOrWhiteSpace(r)).ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    public static Dictionary<Guid, decimal> CategoryAmounts(EventDiscountOption option)
    {
        if (string.IsNullOrWhiteSpace(option.CategoryAmountsJson)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<Guid, decimal>>(option.CategoryAmountsJson) ?? []; }
        catch (JsonException) { return []; }
    }

    // Betrag der Option für die Ticketart; null = für diese Ticketart nicht angeboten
    public static decimal? AmountFor(EventDiscountOption option, Guid? categoryId)
    {
        if (!option.PerCategory) return option.Amount is > 0 ? option.Amount : null;
        return categoryId is Guid id && CategoryAmounts(option).TryGetValue(id, out var amount) && amount > 0 ? amount : null;
    }

    // ── Rabattcodes ──────────────────────────────────────────────────────────

    // Groß-/Kleinschreibung egal, Leerzeichen außen ignoriert; leer = kein Code
    public static string? NormalizeCode(string? code)
    {
        var trimmed = code?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.ToUpperInvariant();
    }

    // Option mit genau diesem Code (Codes sind je Veranstaltung eindeutig, siehe EventsController.DiscountCodeProblem)
    public static EventDiscountOption? FindByCode(IEnumerable<EventDiscountOption> options, string? code) =>
        NormalizeCode(code) is { Length: <= MaxCodeLength } normalized ? options.FirstOrDefault(o => o.Code == normalized) : null;

    // null = einlösbar, sonst CodeExpired oder CodeUsedUp. redeemed = aktive Anmeldungen, die den Rabatt schon haben.
    public static string? CodeProblem(EventDiscountOption option, int redeemed, DateTime utcNow)
    {
        if (option.CodeValidUntil is { } until && GermanDate(utcNow) > until.Date) return CodeExpired;
        if (option.MaxRedemptions is int max && redeemed >= max) return CodeUsedUp;
        return null;
    }

    public static string CodeProblemMessage(string problem) => problem == CodeExpired
        ? L.T("pricing.discount.codeExpired")
        : L.T("pricing.discount.codeUsedUp");

    // Einlösungen je Rabattoption: Rabatte auf aktiven Anmeldungen (nicht storniert, übertragen oder gelöscht) — auch solche,
    // die die Orga von Hand vergeben hat. Fehlende Optionen haben 0.
    public static async Task<Dictionary<Guid, int>> RedemptionCountsAsync(AppDbContext db, Guid eventId, CancellationToken ct) =>
        await ActiveDiscounts(db, eventId)
            .Where(d => d.DiscountOptionId != null)
            .GroupBy(d => d.DiscountOptionId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    public static Task<int> RedemptionCountAsync(AppDbContext db, Guid eventId, Guid optionId, CancellationToken ct) =>
        ActiveDiscounts(db, eventId).CountAsync(d => d.DiscountOptionId == optionId, ct);

    private static IQueryable<RegistrationDiscount> ActiveDiscounts(AppDbContext db, Guid eventId) => db.Registrations
        .Where(r => r.EventId == eventId && !r.IsDeleted && r.Status != "Cancelled" && r.Status != "Transferred")
        .SelectMany(r => r.Discounts);

    // "Gültig bis" meint den Kalendertag in Deutschland, nicht in UTC
    private static readonly TimeZoneInfo Berlin = FindBerlin();

    private static TimeZoneInfo FindBerlin()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    private static DateTime GermanDate(DateTime utcNow) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), Berlin).Date;
}
