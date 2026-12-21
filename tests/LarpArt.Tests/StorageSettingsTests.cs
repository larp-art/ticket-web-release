using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Einstellungen → R2-Buckets: Zugang zum Bildspeicher im laufenden Betrieb ändern. Gespeicherte Werte liegen über der
/// Server-Konfiguration, Schlüssel nur verschlüsselt und nie in Antworten, der Speicherdienst nimmt den neuen Zugang ohne
/// Neustart. Der Anbieter wird nie aufgerufen (signierte Links entstehen lokal).
/// </summary>
public class StorageSettingsTests
{
    // Zusammengesetzt, damit die Beispielwerte im Quelltext nicht wie echte Schlüssel aussehen (Geheimnis-Scanner)
    const string AccessKey = "AKIA" + "BEISPIEL0000ABCD";
    const string SecretKey = "geheim" + "/Beispiel+0000000000000000wxyz";
    const string AccountId = "0123456789abcdef0123456789abcdef";
    const string OtherAccountId = "fedcba9876543210fedcba9876543210";

    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // Was eine bestehende Installation aus .env und Secret-Dateien mitbringt
    static readonly Dictionary<string, string?> Server = new()
    {
        ["Cloudflare:AccountId"] = AccountId,
        ["Cloudflare:R2AccessKey"] = "server" + "-access-key-0001",
        ["Cloudflare:R2SecretKey"] = "server" + "-secret-key-0001",
        ["Cloudflare:R2PublicBaseUrl"] = "https://bilder.example",
        ["ObjectStorage:Endpoint"] = "",
    };

    static IConfiguration Config(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? Server).Build();

    static AppDbContext Memory() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    sealed class Setup
    {
        public AppDbContext Db { get; }
        public ObjectStorageAccess Access { get; }
        public ObjectStorageConfig Storage { get; }
        public S3ObjectStorageService Service { get; }

        public Setup(AppDbContext db, Dictionary<string, string?>? server = null)
        {
            Db = db;
            var config = Config(server);
            Access = new ObjectStorageAccess(config);
            Storage = new ObjectStorageConfig(config, new EphemeralDataProtectionProvider(), Access, NullLogger<ObjectStorageConfig>.Instance);
            Service = new S3ObjectStorageService(Access);
        }

        public StorageSettingsController Settings =>
            new(Db, Storage, Substitute.For<IHttpClientFactory>(), NullLogger<StorageSettingsController>.Instance);
    }

    static JsonElement Body(IActionResult result) => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(result).Value, Web);

    // ── Zusammenführung ──────────────────────────────────────────────────────

    [Fact]
    public void Without_settings_the_server_configuration_applies_as_before()
    {
        var (options, error) = ObjectStorageOptions.Resolve(Config(), null);
        Assert.Null(error);
        Assert.Equal(ObjectStorageOptions.From(Config()), options);
        Assert.Equal(ObjectStorageOptions.From(Config()), ObjectStorageOptions.Resolve(Config(), new StoredStorageSettings()).Options);
    }

    [Fact]
    public void Stored_values_replace_the_server_values_one_by_one()
    {
        var options = ObjectStorageOptions.Resolve(Config(), new StoredStorageSettings(AccountId: OtherAccountId, PublicBaseUrl: "https://neu.example/"))
            .Options!;
        Assert.Equal($"https://{OtherAccountId}.r2.cloudflarestorage.com", options.Endpoint);
        Assert.Equal("https://neu.example", options.PublicBaseUrl);
        // Schlüssel nicht gespeichert: die aus den Secret-Dateien
        Assert.Equal("server-access-key-0001", options.AccessKey);

        var keys = ObjectStorageOptions.Resolve(Config(), new StoredStorageSettings(AccessKey: AccessKey, SecretKey: SecretKey)).Options!;
        Assert.Equal((AccessKey, SecretKey), (keys.AccessKey, keys.SecretKey));
    }

    [Fact]
    public void Choosing_a_provider_overrides_the_server_choice()
    {
        var s3Server = new Dictionary<string, string?>(Server)
        {
            ["ObjectStorage:Endpoint"] = "https://s3.example",
            ["ObjectStorage:PublicBaseUrl"] = "https://pub.s3.example",
        };
        // Cloudflare gewählt: die S3-Adresse des Servers zählt nicht mehr
        var cloudflare = ObjectStorageOptions.Resolve(Config(s3Server), new StoredStorageSettings(StoredStorageSettings.Cloudflare)).Options!;
        Assert.False(cloudflare.Neutral);
        Assert.Equal($"https://{AccountId}.r2.cloudflarestorage.com", cloudflare.Endpoint);

        var s3 = ObjectStorageOptions.Resolve(Config(), new StoredStorageSettings(StoredStorageSettings.S3, Endpoint: "s3.fr-par.example",
            Region: "fr-par", PublicBaseUrl: "https://pub.fr-par.example", AccessKey: AccessKey, SecretKey: SecretKey)).Options!;
        Assert.True(s3.Neutral);
        Assert.Equal(("https://s3.fr-par.example", "fr-par"), (s3.Endpoint, s3.Region));

        // Anderer Anbieter ohne S3-Adresse: kein stiller Rückfall auf Cloudflare
        var (none, error) = ObjectStorageOptions.Resolve(Config(), new StoredStorageSettings(StoredStorageSettings.S3));
        Assert.Null(none);
        Assert.Contains("Endpoint", error);
    }

    // ── Speicherdienst ───────────────────────────────────────────────────────

    [Fact]
    public async Task The_service_takes_a_changed_access_without_restart()
    {
        await using var db = Memory();
        var s = new Setup(db);
        Assert.Contains($"{AccountId}.r2.cloudflarestorage.com", s.Service.GetSignedUrl("bilder", "a.jpg", TimeSpan.FromMinutes(5)));
        Assert.Equal("https://bilder.example/a.jpg", s.Service.GetPublicUrl("a.jpg"));

        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StorageSettingsRequest(StoredStorageSettings.S3, Endpoint: "https://s3.example",
            Region: "eu-1", PublicBaseUrl: "https://pub.example", AccessKey: AccessKey, SecretKey: SecretKey), default));

        var signed = s.Service.GetSignedUrl("bilder", "a.jpg", TimeSpan.FromMinutes(5));
        Assert.Contains("s3.example", signed);
        Assert.Contains(AccessKey, signed);
        Assert.Equal("https://pub.example/a.jpg", s.Service.GetPublicUrl("a.jpg"));
    }

    [Fact]
    public async Task Without_a_complete_access_the_service_exists_and_only_storage_access_fails()
    {
        var access = new ObjectStorageAccess(Config(new Dictionary<string, string?>()));
        Assert.Null(access.Options);
        var service = new S3ObjectStorageService(access);
        Assert.Equal("", service.GetPublicUrl("a.jpg"));
        Assert.Equal("", service.GetSignedUrl("bilder", "a.jpg", TimeSpan.FromMinutes(5)));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListObjectKeysAsync("bilder", "x"));
        Assert.Contains("AccountId", ex.Message);
    }

    // ── Einstellungen ────────────────────────────────────────────────────────

    [Fact]
    public async Task Settings_never_return_keys_store_them_encrypted_and_show_the_server_values()
    {
        await using var db = Memory();
        var s = new Setup(db);

        var initial = Body(await s.Settings.Get(default));
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("provider").ValueKind);
        Assert.Equal("cloudflare", initial.GetProperty("server").GetProperty("provider").GetString());
        Assert.Equal(AccountId, initial.GetProperty("server").GetProperty("accountId").GetString());
        Assert.Equal("https://bilder.example", initial.GetProperty("server").GetProperty("publicBaseUrl").GetString());
        Assert.Equal("serv…0001", initial.GetProperty("server").GetProperty("accessKeyHint").GetString());
        Assert.True(initial.GetProperty("effective").GetProperty("configured").GetBoolean());

        var saved = await s.Settings.Update(new StorageSettingsRequest(StoredStorageSettings.Cloudflare, OtherAccountId,
            PublicBaseUrl: "https://neu.example/", AccessKey: $"  {AccessKey} ", SecretKey: SecretKey), default);
        foreach (var result in new[] { saved, await s.Settings.Get(default) })
        {
            var text = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value, Web);
            Assert.DoesNotContain(AccessKey, text);
            Assert.DoesNotContain(SecretKey, text);
            Assert.DoesNotContain(SecretKey[6..^4], text);
            Assert.DoesNotContain("server-secret-key", text);
            var state = JsonDocument.Parse(text).RootElement;
            Assert.Equal(OtherAccountId, state.GetProperty("accountId").GetString());
            Assert.Equal("https://neu.example", state.GetProperty("publicBaseUrl").GetString());
            Assert.True(state.GetProperty("hasSecretKey").GetBoolean());
            Assert.Equal("AKIA…ABCD", state.GetProperty("accessKeyHint").GetString());
        }
        var stored = await db.SiteSettings.AsNoTracking().SingleAsync();
        Assert.DoesNotContain(AccessKey, stored.StorageAccessKeyEncrypted);
        Assert.DoesNotContain(SecretKey, stored.StorageSecretKeyEncrypted);
        Assert.Equal((AccessKey, SecretKey), (s.Access.Options!.AccessKey, s.Access.Options.SecretKey));
        Assert.Equal($"https://{OtherAccountId}.r2.cloudflarestorage.com", s.Access.Options.Endpoint);
    }

    [Fact]
    public async Task Empty_key_fields_keep_the_keys_and_clearing_is_explicit()
    {
        await using var db = Memory();
        var s = new Setup(db);
        await s.Settings.Update(new StorageSettingsRequest(AccessKey: AccessKey, SecretKey: SecretKey), default);
        var encrypted = (await db.SiteSettings.AsNoTracking().SingleAsync()).StorageSecretKeyEncrypted;

        await s.Settings.Update(new StorageSettingsRequest(PublicBaseUrl: "https://neu.example", AccessKey: "", SecretKey: "  "), default);
        Assert.Equal((AccessKey, SecretKey), (s.Access.Options!.AccessKey, s.Access.Options.SecretKey));
        Assert.Equal(encrypted, (await db.SiteSettings.AsNoTracking().SingleAsync()).StorageSecretKeyEncrypted);

        // Entfernt: wieder die Schlüssel aus den Secret-Dateien
        await s.Settings.Update(new StorageSettingsRequest(ClearAccessKey: true, ClearSecretKey: true), default);
        Assert.Equal(("server-access-key-0001", "server-secret-key-0001"), (s.Access.Options!.AccessKey, s.Access.Options.SecretKey));
        var settings = await db.SiteSettings.AsNoTracking().SingleAsync();
        Assert.Null(settings.StorageAccessKeyEncrypted);
        Assert.Null(settings.StoragePublicBaseUrl);
        Assert.Equal("https://bilder.example", s.Access.Options.PublicBaseUrl);
    }

    [Theory]
    [InlineData("amazon", null, null, null, null)]
    [InlineData(null, "abc123", null, null, null)]
    [InlineData("s3", null, "ftp://s3.example", null, null)]
    [InlineData("s3", null, "https://user:pw@s3.example", null, null)]
    [InlineData(null, null, null, "https://pub.example/?x=1", null)]
    [InlineData(null, null, null, "javascript:alert(1)", null)]
    [InlineData(null, null, null, null, "key with space")]
    [InlineData(null, null, null, null, "AKIA\r\nX-Injected: 1")]
    public async Task Invalid_input_is_rejected_and_changes_nothing(string? provider, string? accountId, string? endpoint, string? publicBaseUrl, string? accessKey)
    {
        await using var db = Memory();
        var s = new Setup(db);
        var before = s.Access.Options;

        Assert.IsType<BadRequestObjectResult>(await s.Settings.Update(
            new StorageSettingsRequest(provider, accountId, endpoint, PublicBaseUrl: publicBaseUrl, AccessKey: accessKey), default));

        Assert.Same(before, s.Access.Options);
        Assert.Empty(await db.SiteSettings.ToListAsync());
    }

    [Fact]
    public async Task An_incomplete_access_is_not_saved_but_going_back_to_the_server_values_always_is()
    {
        await using var db = Memory();
        var s = new Setup(db, new Dictionary<string, string?>());
        Assert.False(Body(await s.Settings.Get(default)).GetProperty("effective").GetProperty("configured").GetBoolean());

        // Account-ID ohne öffentliche Adresse: nichts gespeichert, Grund in Worten der Seite
        var incomplete = Assert.IsType<BadRequestObjectResult>(
            await s.Settings.Update(new StorageSettingsRequest(AccountId: AccountId, AccessKey: AccessKey, SecretKey: SecretKey), default));
        Assert.DoesNotContain("PublicBaseUrl", Body(incomplete).GetProperty("error").GetString());
        Assert.Empty(await db.SiteSettings.ToListAsync());

        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StorageSettingsRequest(AccountId: AccountId, PublicBaseUrl: "https://bilder.example",
            AccessKey: AccessKey, SecretKey: SecretKey), default));
        Assert.NotNull(s.Access.Options);

        // Alles leer: zurück zur Server-Konfiguration, auch wenn die nichts hergibt
        Assert.IsType<OkObjectResult>(await s.Settings.Update(new StorageSettingsRequest(ClearAccessKey: true, ClearSecretKey: true), default));
        Assert.Null(s.Access.Options);
    }

    [Fact]
    public async Task The_page_lists_the_buckets_of_the_galleries()
    {
        await using var db = Memory();
        db.Galleries.AddRange(
            new Gallery { Id = Guid.NewGuid(), Slug = "a", Title = "A", R2Bucket = "larp-art-bilder" },
            new Gallery { Id = Guid.NewGuid(), Slug = "b", Title = "B", R2Bucket = "larp-art-bilder" },
            new Gallery { Id = Guid.NewGuid(), Slug = "c", Title = "C", R2Bucket = "larp-art-privat", PrivateImages = true });
        await db.SaveChangesAsync();
        var s = new Setup(db);

        var buckets = Body(await s.Settings.Get(default)).GetProperty("buckets").EnumerateArray()
            .Select(b => (b.GetProperty("name").GetString(), b.GetProperty("galleries").GetInt32(), b.GetProperty("privateGalleries").GetInt32()))
            .ToList();
        Assert.Equal([("larp-art-bilder", 2, 0), ("larp-art-privat", 1, 1)], buckets);
    }

    [Fact]
    public async Task The_test_reports_reasons_instead_of_failing()
    {
        await using var db = Memory();
        var s = new Setup(db);

        var invalid = Body(await s.Settings.Test(new StorageTestRequest(Bucket: "Kein Bucket!"), default));
        Assert.False(invalid.GetProperty("ok").GetBoolean());

        var nothing = Body(await s.Settings.Test(new StorageTestRequest(), default));
        Assert.False(nothing.GetProperty("ok").GetBoolean());
        Assert.False(string.IsNullOrEmpty(nothing.GetProperty("error").GetString()));

        // Nicht erreichbarer Anbieter (geschlossener Port auf diesem Rechner): Ergebnis je Bucket, gespeichert wird nichts
        var unreachable = Body(await s.Settings.Test(new StorageTestRequest(new StorageSettingsRequest(StoredStorageSettings.S3,
            Endpoint: "http://127.0.0.1:1", PublicBaseUrl: "https://pub.example", AccessKey: AccessKey, SecretKey: SecretKey), "larp-art-bilder"), default));
        Assert.False(unreachable.GetProperty("ok").GetBoolean());
        var bucket = Assert.Single(unreachable.GetProperty("buckets").EnumerateArray());
        Assert.Equal("larp-art-bilder", bucket.GetProperty("name").GetString());
        Assert.False(bucket.GetProperty("ok").GetBoolean());
        Assert.Empty(await db.SiteSettings.ToListAsync());
        Assert.False(s.Access.Options!.Neutral);
    }
}
