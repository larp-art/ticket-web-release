using LarpArt.Api.Controllers;
using LarpArt.Infrastructure.Services;
using LarpArt.Localization;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Jede automatische E-Mail in jeder mitgelieferten Sprache: wird gerendert, enthält keinen unersetzten Schlüssel und – auf
/// Englisch – keinen deutschen Rest. Fängt Texte, die an der Übersetzung vorbei im Code oder nur auf Deutsch stehen.
/// </summary>
public class MailPreviewTests
{
    readonly MailPreviewController controller = new(new EmailTemplateService());

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var language in Languages.BuiltIn)
            foreach (var id in MailPreviewController.Ids)
                data.Add(id, language.Code);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Vorschau_ist_vollstaendig(string id, string language)
    {
        using var _ = L.Use(language);
        var mail = controller.Render(id);

        Assert.False(string.IsNullOrWhiteSpace(mail.Subject));
        Assert.Contains("<body", mail.HtmlBody);
        // Ein fehlender Text erscheint als sein Schlüssel ("mail.status.paid.subject")
        Assert.DoesNotMatch(@"\b(mail|mailsystem|status|format|texts)\.[a-z][A-Za-z]*\.[A-Za-z.]+", mail.Subject + mail.HtmlBody);
        Assert.True(L.Has("texts.mails." + id), $"Name der Vorschau fehlt: texts.mails.{id}");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Englische_Mail_enthaelt_kein_Deutsch(string id, string language)
    {
        if (language != Languages.English) return;
        using var _ = L.Use(language);
        var mail = controller.Render(id);
        // Umlaute und typische deutsche Wörter; {{platzhalter}} der Vorlage und Adressen bleiben außen vor
        var text = System.Text.RegularExpressions.Regex.Replace(mail.Subject + " " + mail.HtmlBody, @"\{\{[^}]+\}\}|https?://\S+", "");
        Assert.DoesNotMatch(@"[äöüÄÖÜß]|\b(Hallo|deine|Deine|Anmeldung|Veranstaltung|Zahlung|Bewerbung|Buchung|und|oder|nicht|wurde|bitte|Bitte|Uhr)\b", text);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Textbausteine_der_Mail(string id, string language)
    {
        using var _ = L.Use(language);
        var plain = controller.Render(id);

        var (mail, keys) = controller.RenderTraced(id, showKeys: false);
        Assert.Equal(plain.Subject, mail.Subject);
        Assert.Equal(plain.HtmlBody, mail.HtmlBody);
        Assert.NotEmpty(keys);
        Assert.Equal(keys.Distinct(), keys);
        Assert.All(keys, key => Assert.True(L.Has(key), $"Unbekannter Textbaustein: {key}"));
        Assert.DoesNotContain(keys, key => key.StartsWith("texts.sample.") || key.StartsWith("format."));

        // Mit Schlüsseln: jeder Baustein steht als Schlüssel in der Mail, Beispieldaten und Formate bleiben
        var (shown, shownKeys) = controller.RenderTraced(id, showKeys: true);
        var text = shown.Subject + " " + shown.HtmlBody;
        Assert.All(shownKeys, key => Assert.Contains(key, text));
        Assert.DoesNotContain("texts.sample.", text);
        Assert.DoesNotContain("format.date", text);

        // Die Mitschrift endet mit dem Aufruf
        Assert.Equal(plain.HtmlBody, controller.Render(id).HtmlBody);
    }
}
