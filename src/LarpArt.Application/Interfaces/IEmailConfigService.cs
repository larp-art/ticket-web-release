namespace LarpArt.Application.Interfaces;

public record EmailRule(bool Enabled, bool SendImmediately);

public interface IEmailConfigService
{
    Task<EmailRule> GetRuleAsync(string key, CancellationToken ct = default);
    Task<Dictionary<string, EmailRule>> GetAllRulesAsync(CancellationToken ct = default);
}
