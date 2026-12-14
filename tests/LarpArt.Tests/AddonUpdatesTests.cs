using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using LarpArt.Api.Plugins;
using LarpArt.PluginContracts.Licensing;
using LarpArt.PluginContracts.Packages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using AddonManifest = LarpArt.PluginContracts.Packages.AddonManifest;

namespace LarpArt.Tests;

/// <summary>Automatische Addon-Installation in web: Einsetzen beim Start (mit Sicherung), nächtliches Fenster, Ordnerschutz, Abholen.</summary>
public sealed class AddonUpdatesTests : IDisposable
{
    private static readonly (string Private, string Public) Key = NewKey();
    private readonly string work = Path.Combine(Path.GetTempPath(), "addon-updates-" + Guid.NewGuid().ToString("N"));
    private readonly string plugins;
    private readonly AddonPackageVerifier verifier = new([Key.Public]);

    public AddonUpdatesTests()
    {
        plugins = Path.Combine(work, "plugins");
        Directory.CreateDirectory(plugins);
    }

    public void Dispose()
    {
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
    }

    private static (string, string) NewKey()
    {
        using var rsa = RSA.Create(3072);
        return (rsa.ExportPkcs8PrivateKeyPem(), rsa.ExportSubjectPublicKeyInfoPem());
    }

    private string Pack(string version, string key = "SlotMachine")
    {
        var source = Path.Combine(work, $"src-{key}-{version}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, $"{key}.Plugin.dll"), $"dll {version}");
        var zip = Path.Combine(work, $"{key}-{version}-{Guid.NewGuid():N}.lap");
        AddonPackageBuilder.Build(source, new AddonManifest
        {
            Key = key, Version = version, Hosts = ["web"], Assembly = $"{key}.Plugin.dll", ContractsApi = 1,
        }, Key.Private, zip);
        return zip;
    }

    private AddonUpdateOptions Options(bool backup = true) => new()
    {
        PluginsPath = plugins, BackupPath = Path.Combine(plugins, ".sicherung"), BackupBeforeApply = backup,
    };

    private async Task Stage(string zip)
    {
        await using var s = File.OpenRead(zip);
        await new AddonPackageInstaller(plugins, "web", verifier).StageAsync(s);
    }

    private static Func<Task<AddonBackupInfo>> Backup(string? error = null) =>
        () => Task.FromResult(new AddonBackupInfo(DateTime.UtcNow, error == null ? "vor-addon-update-x.dump" : null, error));

    [Fact]
    public async Task Startup_applies_staged_package_after_backup_and_records_it()
    {
        await Stage(Pack("1.0.0"));
        var backupRan = false;
        var applied = await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance,
            () => { backupRan = true; return Backup()(); });

        Assert.True(backupRan);
        Assert.Equal("SlotMachine", Assert.Single(applied).Key);
        Assert.True(File.Exists(Path.Combine(plugins, "SlotMachine", "SlotMachine.Plugin.dll")));
        var status = new AddonUpdateStore(plugins).Read();
        Assert.Equal("1.0.0", Assert.Single(status.LastApplied).Version);
        Assert.Equal("vor-addon-update-x.dump", status.LastBackup?.FileName);
        Assert.Empty(status.ApplyErrors);
    }

    [Fact]
    public async Task Without_successful_backup_nothing_is_applied_and_package_keeps_waiting()
    {
        await Stage(Pack("1.0.0"));
        var applied = await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance, Backup("connection refused"));

        Assert.Empty(applied);
        Assert.False(Directory.Exists(Path.Combine(plugins, "SlotMachine")));
        Assert.Equal("1.0.0", new AddonPackageInstaller(plugins, "web", verifier).Staged()["SlotMachine"]);
        var status = new AddonUpdateStore(plugins).Read();
        Assert.Equal("backupFailed", status.ApplyErrors["SlotMachine"]);
        Assert.Equal("connection refused", status.LastBackup?.Error);
    }

    [Fact]
    public async Task Nothing_waiting_means_no_backup()
    {
        var applied = await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance,
            () => throw new InvalidOperationException("darf nicht laufen"));
        Assert.Empty(applied);
    }

    [Fact]
    public async Task Package_changed_after_staging_is_rejected_and_removed()
    {
        await Stage(Pack("1.0.0"));
        File.WriteAllText(Path.Combine(plugins, AddonPackages.StagingFolder, "SlotMachine", "SlotMachine.Plugin.dll"), "untergeschoben");

        var applied = await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance, Backup());

        Assert.Empty(applied);
        Assert.False(Directory.Exists(Path.Combine(plugins, "SlotMachine")));
        Assert.False(Directory.Exists(Path.Combine(plugins, AddonPackages.StagingFolder, "SlotMachine")));   // keine Neustart-Schleife
        Assert.Equal("fileChanged", new AddonUpdateStore(plugins).Read().ApplyErrors["SlotMachine"]);
    }

    [Fact]
    public async Task Scheduled_rollback_runs_on_start_after_backup()
    {
        await Stage(Pack("1.0.0"));
        await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance, Backup());
        await Stage(Pack("1.1.0"));
        await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance, Backup());
        var installer = new AddonPackageInstaller(plugins, "web", verifier);
        Assert.True(installer.ScheduleRollBack("SlotMachine"));

        var backups = 0;
        var applied = await AddonStartup.ApplyStagedAsync(Options(), "Host=x", verifier, NullLogger.Instance,
            () => { backups++; return Backup()(); });

        Assert.Equal(1, backups);
        Assert.Equal(("1.0.0", "1.1.0"), (Assert.Single(applied).Version, applied[0].PreviousVersion));
        Assert.Equal("dll 1.0.0", File.ReadAllText(Path.Combine(plugins, "SlotMachine", "SlotMachine.Plugin.dll")));
        Assert.Empty(installer.ScheduledRollBacks());
    }

    [Theory]
    [InlineData("03:30", "2026-11-27T03:30:00", true)]
    [InlineData("03:30", "2026-11-27T03:44:00", true)]
    [InlineData("03:30", "2026-11-27T03:45:00", false)]
    [InlineData("03:30", "2026-11-27T03:29:00", false)]
    [InlineData("03:30", "2026-11-27T15:30:00", false)]
    [InlineData("23:55", "2026-11-27T00:05:00", true)]   // Fenster über Mitternacht
    [InlineData("23:55", "2026-11-27T23:56:00", true)]
    [InlineData("23:55", "2026-11-27T00:15:00", false)]
    public void Restart_window(string time, string localNow, bool expected)
    {
        var options = new AddonUpdateOptions { PluginsPath = plugins, BackupPath = plugins, RestartTime = TimeOnly.Parse(time) };
        Assert.Equal(expected, options.InRestartWindow(DateTime.Parse(localNow)));
    }

    [Fact]
    public void Options_from_configuration()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Addons:AutoUpdate"] = "false", ["Addons:RestartTime"] = "04:15", ["Addons:BackupBeforeApply"] = "false",
        }).Build();
        var options = AddonUpdateOptions.From(config, plugins);
        Assert.False(options.AutoUpdate);
        Assert.Equal(new TimeOnly(4, 15), options.RestartTime);
        Assert.False(options.BackupBeforeApply);
        Assert.Equal(Path.Combine(plugins, ".sicherung"), options.BackupPath);
        Assert.False(options.RequireSignature);
        Assert.False(options.ApplyImmediately);
        Assert.Equal(TimeSpan.FromHours(6), options.CheckInterval);
    }

    [Theory]
    [InlineData("2", 2)]
    [InlineData("0", 1)]
    [InlineData("100000", 1440)]
    public void Options_for_immediate_updates(string minutes, int expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Addons:ApplyImmediately"] = "true", ["Addons:CheckMinutes"] = minutes,
        }).Build();
        var options = AddonUpdateOptions.From(config, plugins);
        Assert.True(options.ApplyImmediately);
        Assert.Equal(TimeSpan.FromMinutes(expected), options.CheckInterval);
    }

    private static readonly DateTime Noon = new(2026, 12, 8, 12, 0, 0);
    private static readonly DateTime Night = new(2026, 12, 8, 3, 35, 0);

    private AddonUpdateWorker.RestartDecision? Decide(bool immediate, int uptimeMinutes, DateTime localNow, string? signature,
        string? lastImmediate = null) =>
        AddonUpdateWorker.Decide(new AddonUpdateOptions { PluginsPath = plugins, BackupPath = plugins, ApplyImmediately = immediate },
            TimeSpan.FromMinutes(uptimeMinutes), localNow, () => signature != null, () => signature, () => lastImmediate);

    [Fact]
    public void Restart_at_night_as_before()
    {
        Assert.Null(Decide(false, 120, Noon, "slotmachine=1.1.0"));
        Assert.Null(Decide(false, 10, Night, "slotmachine=1.1.0"));   // erst 30 Minuten laufen
        Assert.Null(Decide(false, 120, Night, null));
        var d = Decide(false, 120, Night, "slotmachine=1.1.0");
        Assert.NotNull(d);
        Assert.Null(d.Signature);
        // Nachts auch, was sofort schon einmal versucht wurde
        Assert.NotNull(Decide(true, 120, Night, "slotmachine=1.1.0", "slotmachine=1.1.0"));
    }

    [Fact]
    public void Restart_immediately_once_per_pending_state()
    {
        Assert.Null(Decide(true, 2, Noon, "slotmachine=1.1.0"));      // erst 3 Minuten laufen
        Assert.Null(Decide(true, 120, Noon, null));
        var d = Decide(true, 3, Noon, "slotmachine=1.1.0");
        Assert.Equal("slotmachine=1.1.0", d?.Signature);
        // Wartet nach dem Neustart dasselbe noch (gescheitert, Sicherung fehlgeschlagen), bleibt es bei der Nacht
        Assert.Null(Decide(true, 120, Noon, "slotmachine=1.1.0", "slotmachine=1.1.0"));
        // Eine neue Version dagegen gleich
        Assert.Equal("slotmachine=1.1.1", Decide(true, 120, Noon, "slotmachine=1.1.1", "slotmachine=1.1.0")?.Signature);
    }

    [Fact]
    public async Task Pending_signature_names_waiting_packages()
    {
        var service = new AddonUpdateService(Options(), verifier, Substitute.For<ILicenseStatus>(),
            new ConfigurationBuilder().Build(), Substitute.For<IHttpClientFactory>(), NullLogger<AddonUpdateService>.Instance);
        Assert.Null(service.PendingSignature());
        await Stage(Pack("1.1.0"));
        await Stage(Pack("1.0.0", "QrCode"));
        Assert.Equal("qrcode=1.0.0;slotmachine=1.1.0", service.PendingSignature());
    }

    [Fact]
    public void Plugins_folder_belongs_to_the_first_instance()
    {
        var store = new AddonUpdateStore(plugins);
        Assert.Null(store.ForeignInstance("a.larp-art.eu"));
        Assert.Null(store.ForeignInstance("A.larp-art.eu"));
        Assert.Equal("a.larp-art.eu", store.ForeignInstance("b.larp-art.eu"));
        store.ClaimInstance("b.larp-art.eu");
        Assert.Null(store.ForeignInstance("b.larp-art.eu"));
    }

    [Fact]
    public void Plugin_loader_ignores_folders_of_the_installer()
    {
        Directory.CreateDirectory(Path.Combine(plugins, AddonPackages.StagingFolder, "SlotMachine"));
        Directory.CreateDirectory(Path.Combine(plugins, ".sicherung"));
        var logger = new ListLogger<PluginLoader>();
        Assert.Empty(new PluginLoader(plugins, logger).LoadPlugins());
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task Required_signature_skips_hand_installed_addons()
    {
        var hand = Path.Combine(plugins, "Handarbeit");
        Directory.CreateDirectory(hand);
        File.WriteAllText(Path.Combine(hand, "Handarbeit.Plugin.dll"), "keine echte dll");
        var logger = new ListLogger<PluginLoader>();
        Assert.Empty(new PluginLoader(plugins, logger, verifier).LoadPlugins());
        Assert.Contains(logger.Warnings, w => w.Contains("unsigned"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Service_fetches_entitled_packages_and_skips_held_ones()
    {
        var slot = Pack("1.2.0");
        var qr = Pack("1.0.0", "QrCode");
        var downloads = new List<string>();
        var handler = new StubHandler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/available"))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { Offer("SlotMachine", "1.2.0", slot), Offer("QrCode", "1.0.0", qr) }),
                };
            var body = await request.Content!.ReadFromJsonAsync<Dictionary<string, string>>();
            downloads.Add(body!["key"]);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(body["key"] == "QrCode" ? qr : slot)) };
        });
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(AddonUpdateService.HttpClientName).Returns(_ => new HttpClient(handler));
        var license = Substitute.For<ILicenseStatus>();
        license.State.Returns(LicenseState.Licensed);
        license.EntitledAddonKeys.Returns(new HashSet<string> { "*" });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = "LART-TEST", ["Licensing:Domain"] = "test.larp-art.eu", ["Licensing:BaseUrl"] = "https://lizenz.example",
        }).Build();
        var service = new AddonUpdateService(Options(), verifier, license, config, factory, NullLogger<AddonUpdateService>.Instance);
        service.Store.Update(s => s.Held.Add("QrCode"));

        Assert.Equal(1, await service.CheckAsync(default));
        Assert.Equal(["SlotMachine"], downloads);
        Assert.True(service.RestartPending);
        var status = service.Store.Read();
        Assert.Null(status.LastCheckError);
        Assert.Equal(2, status.Available.Count);
        Assert.Equal("test.larp-art.eu", File.ReadAllText(Path.Combine(plugins, AddonUpdateStore.InstanceFileName)));
    }

    [Fact]
    public async Task Service_does_nothing_without_license_or_trusted_keys()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        var license = Substitute.For<ILicenseStatus>();
        license.State.Returns(LicenseState.NotLicensed);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = "LART-TEST", ["Licensing:Domain"] = "test.larp-art.eu",
        }).Build();

        var unlicensed = new AddonUpdateService(Options(), verifier, license, config, factory, NullLogger<AddonUpdateService>.Instance);
        Assert.Equal(0, await unlicensed.CheckAsync(default));
        Assert.Equal("notLicensed", unlicensed.Store.Read().LastCheckError);

        var noKeys = new AddonUpdateService(Options(), new AddonPackageVerifier([]), license, config, factory, NullLogger<AddonUpdateService>.Instance);
        Assert.False(noKeys.Enabled);
        Assert.Equal(0, await noKeys.CheckAsync(default));
        Assert.Equal("noTrustedKeys", noKeys.Store.Read().LastCheckError);
        factory.DidNotReceiveWithAnyArgs().CreateClient(default!);
    }

    [Fact]
    public async Task Waiting_package_is_discarded_when_withdrawn_or_license_rejected()
    {
        object[] offers = [];
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(offers) }));
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(AddonUpdateService.HttpClientName).Returns(_ => new HttpClient(handler));
        var license = Substitute.For<ILicenseStatus>();
        license.State.Returns(LicenseState.Licensed);
        license.EntitledAddonKeys.Returns(new HashSet<string> { "SlotMachine" });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = "LART-TEST", ["Licensing:Domain"] = "test.larp-art.eu", ["Licensing:BaseUrl"] = "https://lizenz.example",
        }).Build();
        var service = new AddonUpdateService(Options(), verifier, license, config, factory, NullLogger<AddonUpdateService>.Instance);

        // Zurückgezogen: Server bietet nichts mehr an, das wartende Paket verfällt, kein Neustart mehr nötig
        await Stage(Pack("1.0.0"));
        Assert.True(service.RestartPending);
        Assert.Equal(0, await service.CheckAsync(default));
        Assert.False(service.RestartPending);
        Assert.Empty(service.Installer.Staged());

        // Lizenz abgelehnt: ebenso, ohne den Server zu fragen
        await Stage(Pack("1.0.0"));
        license.State.Returns(LicenseState.NotLicensed);
        Assert.Equal(0, await service.CheckAsync(default));
        Assert.Equal("notLicensed", service.Store.Read().LastCheckError);
        Assert.False(service.RestartPending);
    }

    [Fact]
    public void Changed_entitlement_of_an_installed_addon_asks_for_a_restart_once_the_license_is_confirmed()
    {
        Directory.CreateDirectory(Path.Combine(plugins, "Webmail")); // von Hand installiert, beim Start nicht freigeschaltet
        var license = Substitute.For<ILicenseStatus>();
        license.EntitledAddonKeys.Returns(new HashSet<string> { "Webmail" });
        license.LastSuccessfulCheckUtc.Returns((DateTime?)null);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Licensing:Key"] = "LART-TEST", ["Licensing:Domain"] = "test.larp-art.eu",
        }).Build();
        var boot = AddonBootState.Create(new HashSet<string>(), []);
        var service = new AddonUpdateService(Options(), verifier, license, config, Substitute.For<IHttpClientFactory>(),
            NullLogger<AddonUpdateService>.Instance, boot);

        // Lizenzserver hat in diesem Lauf noch nicht geantwortet: Stand unbekannt, kein Neustart
        Assert.False(service.RestartPending);

        license.LastSuccessfulCheckUtc.Returns(DateTime.UtcNow);
        Assert.True(service.RestartPending);
        Assert.Equal(["Webmail"], service.ActivationChanges().Activate);

        // Ohne Stand beim Start (z. B. ältere Aufrufer) nie
        Assert.False(new AddonUpdateService(Options(), verifier, license, config, Substitute.For<IHttpClientFactory>(),
            NullLogger<AddonUpdateService>.Instance).RestartPending);
    }

    private static object Offer(string key, string version, string zip)
    {
        using var s = File.OpenRead(zip);
        return new { key, version, sha256 = AddonManifest.Sha256(s), size = new FileInfo(zip).Length };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }

    private sealed class ListLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }
}
