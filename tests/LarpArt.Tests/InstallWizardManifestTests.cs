using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Der Installer liest aus install-wizard.json, welchen Plugin-Vertrag diese Instanz bietet, und lässt danach Addons zu (gleiche
/// Hauptversion, Nebenversion höchstens so hoch). Der Wert muss zum tatsächlich verwendeten Paket passen.
/// </summary>
public class InstallWizardManifestTests
{
    static string RepoFile(string path) => Path.Combine(CheckInContractTests.RepoRoot(), path);

    [Theory]
    [InlineData("install-wizard.json")]
    [InlineData("release/public/install-wizard.json")]
    public void PluginContract_matches_the_referenced_package(string manifestPath)
    {
        // Im öffentlichen Stand gibt es den Ordner release nicht, dort liegt die Fassung daraus im Hauptordner
        if (manifestPath.StartsWith("release/") && !Directory.Exists(RepoFile("release"))) return;
        using var manifest = JsonDocument.Parse(File.ReadAllText(RepoFile(manifestPath)));
        var contract = manifest.RootElement.GetProperty("pluginContract").GetString();

        var package = XDocument.Load(RepoFile("src/LarpArt.Api/LarpArt.Api.csproj"))
            .Descendants("PackageReference").Single(r => (string?)r.Attribute("Include") == "LarpArt.PluginContracts");
        var version = Version.Parse((string)package.Attribute("Version")!);

        Assert.Equal($"{version.Major}.{version.Minor}", contract);
    }

    /// <summary>
    /// Addons mit Echtzeit-Hub (PnP-Display, Planer; IPluginModule.ConfigureEndpoints, Vertrag 1.2) laufen hier nicht, weil web
    /// ConfigureEndpoints nicht aufruft. Seit der Vertragsnummer 1.5 lässt der Installer sie zu. Aufhalten kann sie nur noch
    /// ihr Installationsskript: Es bricht vor jeder Änderung ab, solange in der nginx-Vorlage "location /hubs/" fehlt. Der Block
    /// darf deshalb erst zusammen mit dem Aufruf in Program.cs dazukommen.
    /// </summary>
    [Fact]
    public void Nginx_offers_hubs_only_if_the_host_maps_them()
    {
        var mapsEndpoints = File.ReadAllText(RepoFile("src/LarpArt.Api/Program.cs")).Contains(".ConfigureEndpoints(");
        var offersHubs = File.ReadAllText(RepoFile("nginx/nginx.conf.template")).Contains("location /hubs/");
        Assert.Equal(mapsEndpoints, offersHubs);
    }
}
