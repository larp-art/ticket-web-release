using System.Net;
using LarpArt.Api.Services;
using Xunit;

namespace LarpArt.Tests;

// Location-Austausch: keine Aufrufe an interne Ziele, keine Dateitypen, die im Browser Skript ausführen.
public class LocationSecurityTests
{
    [Theory]
    [InlineData("127.0.0.1")] [InlineData("10.1.2.3")] [InlineData("172.16.0.1")] [InlineData("172.31.255.255")]
    [InlineData("192.168.10.20")] [InlineData("169.254.169.254")] [InlineData("100.64.0.1")] [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")] [InlineData("255.255.255.255")] [InlineData("198.18.0.1")] [InlineData("192.0.0.1")]
    [InlineData("::1")] [InlineData("::")] [InlineData("fe80::1")] [InlineData("fc00::1")] [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")] [InlineData("::ffff:127.0.0.1")] [InlineData("::ffff:192.168.1.1")]
    public void Internal_addresses_are_blocked(string ip) => Assert.False(OutboundUrl.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("8.8.8.8")] [InlineData("172.15.0.1")] [InlineData("172.32.0.1")] [InlineData("100.63.0.1")]
    [InlineData("100.128.0.1")] [InlineData("2001:4860:4860::8888")] [InlineData("::ffff:8.8.8.8")]
    public void Public_addresses_are_allowed(string ip) => Assert.True(OutboundUrl.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("https://andere-instanz.example.com", true)]
    [InlineData("https://andere-instanz.example.com/pfad/plan.pdf", true)]
    [InlineData("http://andere-instanz.example.com", false)]
    [InlineData("ftp://andere-instanz.example.com", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("https://nutzer:geheim@example.com", false)]
    [InlineData("/lokal/pfad", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_https_urls_without_credentials(string? url, bool allowed) => Assert.Equal(allowed, OutboundUrl.Parse(url) != null);

    [Theory]
    [InlineData("plan.pdf", true)] [InlineData("PLAN.PDF", true)] [InlineData("foto.jpeg", true)] [InlineData("grundriss.dxf", true)]
    [InlineData("seite.html", false)] [InlineData("seite.htm", false)] [InlineData("bild.svg", false)] [InlineData("skript.js", false)]
    [InlineData("seite.xhtml", false)] [InlineData("a.pdf.html", false)] [InlineData("ohne-endung", false)] [InlineData("", false)] [InlineData(null, false)]
    public void Only_listed_document_types(string? name, bool allowed) => Assert.Equal(allowed, LocationDocumentRules.IsAllowed(name));

    [Theory]
    [InlineData("plan.pdf", "application/pdf")]
    [InlineData("alt.html", "application/octet-stream")]   // vor der Regel hochgeladen: nur noch als Download
    [InlineData("alt.svg", "application/octet-stream")]
    public void Content_type_comes_from_the_extension(string name, string type) => Assert.Equal(type, LocationDocumentRules.ContentType(name));
}
