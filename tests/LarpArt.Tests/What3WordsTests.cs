using System.Text.Json.Nodes;
using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

// what3words an Locations: Eingabeformen, Prüfung, Lieferung an den Hub und Abgleich beim Ziehen.
public class What3WordsTests
{
    [Theory]
    [InlineData("///gelb.haus.baum", "gelb.haus.baum")]
    [InlineData("gelb.haus.baum", "gelb.haus.baum")]
    [InlineData("  ///Gelb.Haus.Baum  ", "gelb.haus.baum")]
    [InlineData("https://what3words.com/gelb.haus.baum", "gelb.haus.baum")]
    [InlineData("w3w.co/gelb.haus.baum", "gelb.haus.baum")]
    [InlineData("https://what3words.com/m%C3%BChle.gr%C3%BCn.stra%C3%9Fe", "mühle.grün.straße")]
    [InlineData("///mühle.grün.straße", "mühle.grün.straße")]
    public void Valid_inputs_are_normalized(string input, string expected)
    {
        Assert.Equal(expected, What3Words.Normalize(input, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("gelb.haus")]
    [InlineData("gelb.haus.baum.wald")]
    [InlineData("gelb haus baum")]
    [InlineData("gelb.haus.b4um")]
    [InlineData("https://example.org/gelb.haus.baum")]
    [InlineData("<script>.a.b")]
    public void Invalid_inputs_are_rejected(string input)
    {
        Assert.Null(What3Words.Normalize(input, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_means_none(string? input)
    {
        Assert.Null(What3Words.Normalize(input, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Link_points_to_what3words() =>
        Assert.Equal("https://what3words.com/m%C3%BChle.gr%C3%BCn.stra%C3%9Fe", What3Words.Link("mühle.grün.straße"));

    [Fact]
    public void Pull_compares_and_reads_what3words()
    {
        Assert.Contains("what3words", LocationHubPull.Fields);
        var hub = new JsonObject { ["name"] = "Burg", ["what3words"] = "///Gelb.Haus.Baum" };
        Assert.Equal("gelb.haus.baum", LocationHubPull.HubValue("what3words", hub));
        Assert.Equal("gelb.haus.baum", LocationHubPull.LocalValue("what3words", new Location { Name = "Burg", What3Words = "gelb.haus.baum" }));
        Assert.Null(LocationHubPull.HubValue("what3words", new JsonObject { ["what3words"] = "kein gültiger wert" }));
    }
}
