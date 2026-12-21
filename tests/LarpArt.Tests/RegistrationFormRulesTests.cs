using LarpArt.Api.Services;
using LarpArt.Domain.Entities;
using Xunit;

namespace LarpArt.Tests;

public class RegistrationFormRulesTests
{
    private static readonly EventParticipantCategory Category = new() { Id = Guid.NewGuid(), Name = "SC" };
    private static RegistrationFormRules.Answers Empty(string? address = null, string? custom = null, bool image = false, string? categoryInfo = null) =>
        new(address, null, categoryInfo, null, null, null, null, image, custom);

    [Fact]
    public void WithoutConfiguration_OnlyAddressIsRequired_AsBefore()
    {
        var ev = new Event();
        Assert.Equal("Adresse", RegistrationFormRules.FirstMissing(ev, Category, Empty()));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(address: "Weg 1")));
    }

    [Fact]
    public void AddressCanBeMadeOptional()
    {
        var ev = new Event { RequiredFormFieldsJson = "[]" };
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty()));
    }

    [Fact]
    public void HiddenSectionIsNotRequired()
    {
        var ev = new Event { RequiredFormFieldsJson = """["characterName","address"]""", FormSectionsJson = """[{"key":"character","visible":false},{"key":"address","visible":false}]""" };
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty()));
    }

    [Theory]
    [InlineData("importantInfo", "Wichtige Informationen")]
    [InlineData("characterName", "Charaktername")]
    [InlineData("characterGroup", "Gruppe")]
    [InlineData("characterDescription", "Charakterbeschreibung")]
    [InlineData("characterImage", "Charakterbild")]
    public void ChosenFieldIsRequired(string key, string label)
    {
        var ev = new Event { RequiredFormFieldsJson = $"""["{key}"]""" };
        Assert.Equal(label, RegistrationFormRules.FirstMissing(ev, Category, Empty()));
    }

    [Fact]
    public void WhitespaceDoesNotCount()
    {
        var ev = new Event();
        Assert.Equal("Adresse", RegistrationFormRules.FirstMissing(ev, Category, Empty(address: "   ")));
    }

    [Fact]
    public void CharacterImageCountsWhenUploaded()
    {
        var ev = new Event { RequiredFormFieldsJson = """["characterImage"]""" };
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(image: true)));
    }

    [Fact]
    public void CategoryQuestionOnlyCountsWhenTheCategoryAsksIt()
    {
        var ev = new Event { RequiredFormFieldsJson = """["categoryInfo"]""" };
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty()));
        var asking = new EventParticipantCategory { Id = Guid.NewGuid(), Name = "NSC", InfoPrompt = "Welche Rolle?" };
        Assert.Equal("Welche Rolle?", RegistrationFormRules.FirstMissing(ev, asking, Empty()));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, asking, Empty(categoryInfo: "Wache")));
    }

    [Fact]
    public void CharacterTypeOnlyCountsWhenTheEventOffersTypes()
    {
        var ev = new Event { RequiredFormFieldsJson = """["characterType"]""" };
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty()));
        ev.CharacterTypesJson = """["Held"]""";
        Assert.Equal("Charaktertyp", RegistrationFormRules.FirstMissing(ev, Category, Empty()));
    }

    [Fact]
    public void RequiredCustomFieldNeedsAnAnswer()
    {
        var field = new RegistrationField { Id = Guid.NewGuid(), Label = "Allergien", IsRequired = true };
        var ev = new Event { RequiredFormFieldsJson = "[]", RegistrationFields = [field] };
        Assert.Equal("Allergien", RegistrationFormRules.FirstMissing(ev, Category, Empty()));
        Assert.Equal("Allergien", RegistrationFormRules.FirstMissing(ev, Category, Empty(custom: $$"""{"{{field.Id}}":" "}""")));
        Assert.Equal("Allergien", RegistrationFormRules.FirstMissing(ev, Category, Empty(custom: $$"""{"{{field.Id}}":[]}""")));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(custom: $$"""{"{{field.Id}}":"Nüsse"}""")));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(custom: $$"""{"{{field.Id}}":["a"]}""")));
    }

    [Fact]
    public void BrokenJsonFallsBackToDefaults()
    {
        var ev = new Event { RequiredFormFieldsJson = "kaputt", FormSectionsJson = "kaputt" };
        Assert.Equal("Adresse", RegistrationFormRules.FirstMissing(ev, Category, Empty()));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(address: "Weg 1", custom: "kaputt")));
    }

    // Verlangt der Betreiber die Einwilligung für Gesundheitsdaten, ist das Feld dazu nie Pflicht (eine erzwungene
    // Einwilligung wäre nicht freiwillig); die übrigen Pflichtfelder bleiben.
    [Fact]
    public void WithRequiredHealthConsent_ImportantInfoIsNeverMandatory()
    {
        var ev = new Event { RequiredFormFieldsJson = """["address","importantInfo"]""" };
        Assert.Equal("Wichtige Informationen", RegistrationFormRules.FirstMissing(ev, Category, Empty(address: "Weg 1")));
        Assert.Null(RegistrationFormRules.FirstMissing(ev, Category, Empty(address: "Weg 1"), healthConsentOn: true));
        Assert.Equal("Adresse", RegistrationFormRules.FirstMissing(ev, Category, Empty(), healthConsentOn: true));
    }
}
