using LarpArt.Application.Interfaces;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace LarpArt.Infrastructure.Services;

public class EmailConfigService(AppDbContext db) : IEmailConfigService
{
    public static readonly Dictionary<string, EmailRule> Defaults = new()
    {
        ["Confirmation"]                  = new(true,  true),
        ["StatusChange:Pending"]          = new(false, false),
        ["StatusChange:Confirmed"]        = new(true,  false),
        ["StatusChange:Waitlisted"]       = new(true,  false),
        ["StatusChange:Paid"]             = new(true,  false),
        ["StatusChange:PartialPayment"]   = new(false, false),
        ["StatusChange:Cancelled"]        = new(true,  false),
        ["StatusChange:Transferred"]      = new(false, false),
        ["ApplicationRequired"]           = new(true,  true),
        ["ApplicationDecision:Accepted"]  = new(true,  false),
        ["ApplicationDecision:Rejected"]  = new(true,  false),
        // Zulassung nach der Zusage, z. B. nach einer Losung ("Annehmen und zulassen" in einem Schritt ist :Accepted)
        ["ApplicationDecision:Admitted"]  = new(true,  false),
        ["PaymentRequest"]                = new(false, false),
        ["PaymentRequest:AddonBooking"]   = new(false, false),
        // Erinnerung vor dem Ende einer Preisstufe; ob und wann, stellt jede Veranstaltung ein (Event.StageReminderMode)
        ["PaymentStageReminder"]          = new(true,  false),
    };

    public async Task<EmailRule> GetRuleAsync(string key, CancellationToken ct = default)
    {
        var all = await GetAllRulesAsync(ct);
        return all.GetValueOrDefault(key, Defaults.GetValueOrDefault(key, new(true, false)));
    }

    public async Task<Dictionary<string, EmailRule>> GetAllRulesAsync(CancellationToken ct = default)
    {
        var settings = await db.SiteSettings.FirstOrDefaultAsync(ct);
        if (settings?.EmailConfigJson == null)
            return new Dictionary<string, EmailRule>(Defaults);

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, JsonRuleEntry>>(settings.EmailConfigJson) ?? [];
            var result = new Dictionary<string, EmailRule>(Defaults);
            foreach (var (k, v) in raw)
                result[k] = new(v.Enabled, v.SendImmediately);
            return result;
        }
        catch
        {
            return new Dictionary<string, EmailRule>(Defaults);
        }
    }

    private record JsonRuleEntry(bool Enabled, bool SendImmediately);
}
