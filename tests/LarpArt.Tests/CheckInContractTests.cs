using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Wächter für den Versionsvertrag der Check-In-API mit der Check-In-App (CheckInApiContract, docs/checkin-api.lock).
/// Ändert sich eine vertragsrelevante Stelle, schlägt der Test fehl, bis jemand bewusst entscheidet: Vertragsnummer erhöhen
/// (App muss angepasst werden) oder nur die Prüfsumme erneuern (abwärtskompatibel) — beides mit scripts/checkin-contract-update.sh.
/// Mit CHECKIN_CONTRACT_WRITE=1 schreibt der Test die Lock-Datei neu (nutzt das Skript).
/// </summary>
public class CheckInContractTests
{
    // Vertragsrelevant: alles, was die App direkt nutzt. Ganze Dateien, wo die Datei nur Schnittstelle ist; aus großen Dateien nur
    // die Antwort-/Anfrage-Records bzw. die Routen der App-Endpunkte (interne Logik soll die Prüfung nicht auslösen).
    // Nicht erfasst: Antwortformen, die als anonyme Objekte in Methoden entstehen (z. B. die Login-Antwort) — die stehen in
    // docs/checkin-app-api.md, deren Änderung erfasst wird.
    internal static readonly (string Path, Func<string, string> Select)[] Sources =
    [
        ("src/LarpArt.Api/Controllers/CheckInV2Controller.cs", Whole),
        ("src/LarpArt.Api/Services/CheckInSecurity.cs", Whole),
        ("src/LarpArt.Api/Services/CheckInSyncService.cs", text => Records(text, _ => true)),
        ("src/LarpArt.Api/Controllers/AuthController.cs", text =>
            Lines(text, l => l.Contains("[Http") && (l.Contains("\"login") || l.Contains("\"change-password")))
            + Records(text, name => name is "LoginRequest" or "TwoFactorLoginRequest" or "TwoFactorResendRequest" or "ChangePasswordRequest")),
        ("docs/checkin-app-api.md", Whole),
    ];

    const string LockPath = "docs/checkin-api.lock";

    static string Whole(string text) => text;

    static string Lines(string text, Func<string, bool> keep) =>
        string.Concat(text.Split('\n').Where(keep).Select(l => l.Trim() + "\n"));

    // Record-Deklarationen (auch mehrzeilig, bis zur Zeile mit ");") mit passendem Namen
    static string Records(string text, Func<string, bool> name)
    {
        var sb = new StringBuilder();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var m = Regex.Match(lines[i], @"^\s*public (sealed )?record (\w+)\(");
            if (!m.Success || !name(m.Groups[2].Value)) continue;
            for (; i < lines.Length; i++)
            {
                sb.Append(lines[i].Trim()).Append('\n');
                if (lines[i].TrimEnd().EndsWith(");")) break;
            }
        }
        return sb.ToString();
    }

    // Zeilenenden und Leerzeichen am Zeilenende vereinheitlichen, damit Windows und Linux dieselbe Prüfsumme bekommen
    static string Normalize(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd());
        return string.Join('\n', lines).TrimEnd('\n') + "\n";
    }

    internal static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "LarpArt.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Repository-Wurzel (LarpArt.slnx) nicht gefunden.");
    }

    internal static string ComputeHash(string root)
    {
        var sb = new StringBuilder();
        foreach (var (path, select) in Sources)
        {
            var text = Normalize(File.ReadAllText(Path.Combine(root, path)));
            sb.Append("== ").Append(path).Append('\n').Append(Normalize(select(text)));
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    static Dictionary<string, string> ReadLock(string root) =>
        File.ReadAllLines(Path.Combine(root, LockPath))
            .Where(l => l.Contains('=') && !l.TrimStart().StartsWith('#'))
            .Select(l => l.Split('=', 2))
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());

    [Fact]
    public void Lock_file_matches_contract()
    {
        var root = RepoRoot();
        var hash = ComputeHash(root);

        if (Environment.GetEnvironmentVariable("CHECKIN_CONTRACT_WRITE") == "1")
        {
            File.WriteAllText(Path.Combine(root, LockPath),
                "# Versionsvertrag der Check-In-API mit der Check-In-App (CheckInApiContract, CheckInContractTests).\n" +
                "# Nicht von Hand ändern: scripts/checkin-contract-update.sh (--bump erhöht die Vertragsnummer).\n" +
                $"version={CheckInApiContract.Version}\nminAppVersion={CheckInApiContract.MinAppVersion}\nsha256={hash}\n");
            return;
        }

        var lockFile = ReadLock(root);
        Assert.True(lockFile.GetValueOrDefault("version") == CheckInApiContract.Version.ToString()
                    && lockFile.GetValueOrDefault("minAppVersion") == CheckInApiContract.MinAppVersion,
            "docs/checkin-api.lock passt nicht zu CheckInApiContract — scripts/checkin-contract-update.sh ausführen und committen.");
        Assert.True(lockFile.GetValueOrDefault("sha256") == hash,
            "Die Check-In-API (vertragsrelevante Stellen, siehe CheckInContractTests.Sources) hat sich geändert. Muss die Check-In-App " +
            "angepasst werden: scripts/checkin-contract-update.sh --bump (erhöht die Vertragsnummer; Apps mit alter Nummer verlangen dann " +
            "ein Update — erst die neue App veröffentlichen, dann ausrollen). Sonst (abwärtskompatibel): scripts/checkin-contract-update.sh. " +
            $"Neue Prüfsumme: {hash}");
    }

    [Fact]
    public void Contract_endpoint_returns_version_and_min_app_version()
    {
        var result = Assert.IsType<OkObjectResult>(new CheckInV2Controller(null!, null!, null!, null!).GetContract());
        var json = JsonSerializer.Serialize(result.Value);
        Assert.Contains($"\"version\":{CheckInApiContract.Version}", json);
        Assert.Contains($"\"minAppVersion\":\"{CheckInApiContract.MinAppVersion}\"", json);
    }

    [Fact]
    public void Contract_sources_exist_and_select_something()
    {
        var root = RepoRoot();
        foreach (var (path, select) in Sources)
        {
            var file = Path.Combine(root, path);
            Assert.True(File.Exists(file), $"Vertragsquelle fehlt: {path} — CheckInContractTests.Sources anpassen.");
            Assert.False(string.IsNullOrWhiteSpace(select(Normalize(File.ReadAllText(file)))), $"Aus {path} wird nichts erfasst.");
        }
    }

    [Fact]
    public void Line_endings_do_not_change_the_hash()
    {
        Assert.Equal(Normalize("a\nb  \n\n"), Normalize("﻿a\r\nb\r\n"));
    }
}
