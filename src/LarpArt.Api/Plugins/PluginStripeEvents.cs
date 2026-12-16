using System.Text.Json;

namespace LarpArt.Api.Plugins;

/// <summary>
/// Stripe für Addons mit eigener Bezahlung (z. B. Shop). Addons kennen die Typen des Kerns nicht, deshalb läuft alles über
/// .NET-Typen und die IConfiguration:
/// <list type="bullet">
/// <item><c>Stripe:SecretKey</c> in der IConfiguration: geheimer Schlüssel des Betreibers, nur gesetzt, solange Stripe in den
/// Einstellungen eingeschaltet ist. Bei jeder Verwendung neu lesen, er ändert sich ohne Neustart.
/// <c>Stripe:WebhookConfigured</c> ist "true", wenn dazu ein Webhook-Geheimnis hinterlegt ist, also Ereignisse ankommen.</item>
/// <item>Ereignisse: Der Kern nimmt den Webhook an (<c>POST /api/stripe/webhook</c>), prüft die Signatur und ruft danach jeden
/// unter <see cref="ServiceKey"/> registrierten Dienst vom Typ
/// <c>Func&lt;string, JsonElement, CancellationToken, Task&gt;</c> auf: Ereignistyp (z. B. "checkout.session.completed"), das ganze
/// Ereignis, Abbruch-Token.</item>
/// </list>
/// Regeln: eigene Sessions mit einem eigenen <c>metadata.source</c> kennzeichnen und alle anderen Ereignisse überlesen (der Kern
/// verwendet "larp-art-web"). Stripe wiederholt Ereignisse, die Verarbeitung muss also mehrfach laufen dürfen. Wirft ein
/// Verarbeiter, antwortet der Webhook mit 500 und Stripe schickt das Ereignis später noch einmal, an alle.
/// </summary>
public static class PluginStripeEvents
{
    public const string ServiceKey = "LarpArt.Stripe.Events";

    /// <summary>Ruft alle Verarbeiter auf, auch wenn einer scheitert. false, wenn mindestens einer gescheitert ist.</summary>
    public static async Task<bool> DispatchAsync(IServiceProvider services, string type, JsonElement stripeEvent, ILogger logger, CancellationToken ct)
    {
        var succeeded = true;
        foreach (var handler in services.GetKeyedServices<Func<string, JsonElement, CancellationToken, Task>>(ServiceKey))
        {
            try
            {
                await handler(type, stripeEvent, ct);
            }
            catch (Exception ex)
            {
                succeeded = false;
                logger.LogError(ex, "Stripe: Ereignis {Type} konnte in einem Addon nicht verarbeitet werden, Stripe wiederholt es.", type);
            }
        }
        return succeeded;
    }
}
