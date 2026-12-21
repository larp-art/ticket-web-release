namespace LarpArt.Application.Interfaces;

public record FeatureFlagDefinition(string Key, string Name, string Description, bool DefaultEnabled = true);

public interface IFeatureFlagService
{
    Task<bool> IsEnabledAsync(string key, CancellationToken ct = default);
    Task<Dictionary<string, bool>> GetAllStatesAsync(CancellationToken ct = default);
}
