using LarpArt.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Bildspeicher der Galerien: Cloudflare R2 wie bisher, oder ein anderer S3-kompatibler Anbieter über ObjectStorage:*.</summary>
public class ObjectStorageOptionsTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    // Was appsettings.json und die Secret-Dateien einer bestehenden Installation liefern
    private static readonly (string, string?)[] Cloudflare =
    [
        ("Cloudflare:AccountId", "abc123"), ("Cloudflare:R2AccessKey", "cf-key"), ("Cloudflare:R2SecretKey", "cf-secret"),
        ("Cloudflare:R2PublicBaseUrl", "https://pub-xyz.r2.dev/"),
    ];

    [Fact]
    public void Existing_installations_keep_using_cloudflare_r2()
    {
        var o = ObjectStorageOptions.From(Config(Cloudflare));
        Assert.Equal("https://abc123.r2.cloudflarestorage.com", o.Endpoint);
        Assert.Equal("cf-key", o.AccessKey);
        Assert.Equal("cf-secret", o.SecretKey);
        Assert.Equal("https://pub-xyz.r2.dev", o.PublicBaseUrl);
        Assert.Null(o.Region);
        Assert.True(o.ForcePathStyle);
        Assert.False(o.Neutral);
    }

    [Fact]
    public void Empty_values_from_docker_compose_count_as_not_set()
    {
        // docker-compose reicht nicht gesetzte Variablen als leeren Text durch
        var o = ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", ""), ("ObjectStorage:Region", " "), ("ObjectStorage:PublicBaseUrl", ""), ("ObjectStorage:AccessKey", "")]));
        Assert.Equal("https://abc123.r2.cloudflarestorage.com", o.Endpoint);
        Assert.Equal("https://pub-xyz.r2.dev", o.PublicBaseUrl);
        Assert.Equal("cf-key", o.AccessKey);
        Assert.False(o.Neutral);
    }

    [Fact]
    public void Another_provider_needs_only_endpoint_region_and_public_address()
    {
        // Schlüssel bleiben in den vorhandenen Secret-Dateien (Cloudflare__R2AccessKey / Cloudflare__R2SecretKey)
        var o = ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", "https://s3.eu-example-1.example.com/"), ("ObjectStorage:Region", "eu-example-1"),
            ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org/")]));
        Assert.Equal("https://s3.eu-example-1.example.com", o.Endpoint);
        Assert.Equal("eu-example-1", o.Region);
        Assert.Equal("https://bilder.example.org", o.PublicBaseUrl);
        Assert.Equal("cf-key", o.AccessKey);
        Assert.Equal("cf-secret", o.SecretKey);
        Assert.True(o.Neutral);
    }

    [Fact]
    public void Own_keys_for_the_provider_win_over_the_cloudflare_ones()
    {
        var o = ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", "s3.eu-example-1.example.com"), ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org"),
            ("ObjectStorage:AccessKey", "eu-key"), ("ObjectStorage:SecretKey", "eu-secret"), ("ObjectStorage:ForcePathStyle", "false")]));
        Assert.Equal("https://s3.eu-example-1.example.com", o.Endpoint);   // ohne Schema: https
        Assert.Equal("eu-key", o.AccessKey);
        Assert.Equal("eu-secret", o.SecretKey);
        Assert.Null(o.Region);
        Assert.False(o.ForcePathStyle);
    }

    [Fact]
    public void Another_provider_never_falls_back_to_the_public_address_of_the_cloudflare_bucket()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", "https://s3.eu-example-1.example.com")])));
        Assert.Contains("ObjectStorage:PublicBaseUrl", ex.Message);
    }

    [Theory]
    [InlineData("ftp://s3.example.com")]
    [InlineData("https://")]
    public void A_broken_endpoint_is_rejected(string endpoint)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", endpoint), ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org")])));
        Assert.Contains("ObjectStorage:Endpoint", ex.Message);
    }

    [Fact]
    public void Missing_cloudflare_values_are_named()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ObjectStorageOptions.From(Config(("Cloudflare:AccountId", "abc123"))));
        Assert.Contains("Cloudflare:R2AccessKey", ex.Message);
        Assert.Contains("Cloudflare:AccountId", Assert.Throws<InvalidOperationException>(() => ObjectStorageOptions.From(Config())).Message);
    }

    // Installationen ohne Galerien: scripts/generate-secrets.sh legt die beiden Schlüsseldateien leer an. Damit muss der
    // Dienst entstehen — der GalleriesController braucht ihn schon für die (leere) Liste, sonst antwortet /api/galleries mit 500.
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\n")]
    public void Empty_cloudflare_keys_still_give_a_working_service(string empty)
    {
        var config = Config(("Cloudflare:AccountId", "abc123"), ("Cloudflare:R2AccessKey", empty), ("Cloudflare:R2SecretKey", empty),
            ("Cloudflare:R2PublicBaseUrl", "https://pub-xyz.r2.dev/"),
            // wie docker-compose sie durchreicht, wenn die .env nichts dazu sagt
            ("ObjectStorage:Endpoint", ""), ("ObjectStorage:Region", ""), ("ObjectStorage:PublicBaseUrl", ""));
        var o = ObjectStorageOptions.From(config);
        Assert.Equal("", o.AccessKey);
        Assert.Equal("", o.SecretKey);
        Assert.False(o.Neutral);

        var service = new S3ObjectStorageService(new ObjectStorageAccess(config));
        Assert.Equal("https://pub-xyz.r2.dev/con/bild.jpg", service.GetPublicUrl("con/bild.jpg"));
    }

    [Fact]
    public void Another_provider_without_keys_is_rejected_by_name()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ObjectStorageOptions.From(Config(
            ("Cloudflare:AccountId", "abc123"), ("Cloudflare:R2AccessKey", ""), ("Cloudflare:R2SecretKey", ""),
            ("Cloudflare:R2PublicBaseUrl", "https://pub-xyz.r2.dev/"),
            ("ObjectStorage:Endpoint", "https://s3.eu-example-1.example.com"), ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org"))));
        Assert.Contains("ObjectStorage:AccessKey", ex.Message);
    }

    [Fact]
    public void The_client_talks_to_the_configured_endpoint_and_signs_with_its_region()
    {
        var neutral = S3ObjectStorageService.ClientConfig(ObjectStorageOptions.From(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", "https://s3.eu-example-1.example.com"), ("ObjectStorage:Region", "eu-example-1"),
            ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org")])));
        Assert.StartsWith("https://s3.eu-example-1.example.com", neutral.ServiceURL);
        Assert.Equal("eu-example-1", neutral.AuthenticationRegion);
        Assert.True(neutral.ForcePathStyle);
        Assert.Equal(Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED, neutral.RequestChecksumCalculation);
        Assert.Equal(Amazon.Runtime.ResponseChecksumValidation.WHEN_REQUIRED, neutral.ResponseChecksumValidation);

        // Bisheriger Cloudflare-Weg: Adresse aus der Account-Id, sonst nichts verändert
        var legacy = S3ObjectStorageService.ClientConfig(ObjectStorageOptions.From(Config(Cloudflare)));
        Assert.StartsWith("https://abc123.r2.cloudflarestorage.com", legacy.ServiceURL);
        Assert.Null(legacy.AuthenticationRegion);
        Assert.True(legacy.ForcePathStyle);
        Assert.Equal(new Amazon.S3.AmazonS3Config().RequestChecksumCalculation, legacy.RequestChecksumCalculation);
    }

    [Fact]
    public void The_service_builds_public_addresses_from_the_configured_base()
    {
        var service = new S3ObjectStorageService(new ObjectStorageAccess(Config([.. Cloudflare,
            ("ObjectStorage:Endpoint", "https://s3.eu-example-1.example.com"), ("ObjectStorage:PublicBaseUrl", "https://bilder.example.org/")])));
        Assert.Equal("https://bilder.example.org/con/bild.jpg", service.GetPublicUrl("con/bild.jpg"));
    }

    [Fact]
    public void Signed_links_point_to_the_s3_address_of_the_bucket_and_expire()
    {
        var service = new S3ObjectStorageService(new ObjectStorageAccess(Config(Cloudflare)));
        var url = new Uri(service.GetSignedUrl("bilder-privat", "con/bild 1.jpg", TimeSpan.FromHours(6)));

        Assert.Equal("https", url.Scheme);
        Assert.Equal("abc123.r2.cloudflarestorage.com", url.Host);
        Assert.Equal("/bilder-privat/con/bild%201.jpg", url.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal("21600", query["X-Amz-Expires"]);
        Assert.False(string.IsNullOrEmpty(query["X-Amz-Signature"]));
        Assert.DoesNotContain("bilder.example", url.ToString());
    }
}
