namespace LarpArt.Application.Interfaces;

public interface IFileStorageService
{
    /// <summary>Speichert einen Bildstream. Gibt die relative URL zurück oder null bei ungültigem Typ.</summary>
    Task<string?> SaveImageAsync(Stream? stream, string? originalFileName, string subfolder, CancellationToken ct = default);

    void TryDelete(string? relativeUrl);
}
