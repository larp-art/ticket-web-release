using System.Text.Json;
using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

/// <summary>
/// Webhook für Stripe (Adresse in Stripe eintragen: <c>&lt;Website&gt;/api/stripe/webhook</c>, siehe docs/stripe.md). Ohne Anmeldung
/// erreichbar, dafür gilt nur, was mit dem Signaturgeheimnis des Endpunkts signiert ist. Bucht bezahlte Ticketzahlungen
/// (<see cref="StripePayments"/>) und reicht jedes geprüfte Ereignis an Addons weiter (<see cref="PluginStripeEvents"/>).
/// Antwort 2xx = erledigt; bei 5xx wiederholt Stripe das Ereignis, alle Verarbeiter dürfen deshalb mehrfach laufen.
/// </summary>
[ApiController]
[Route("api/stripe/webhook")]
public class StripeWebhookController(StripeConfig stripe, StripePayments payments, ILogger<StripeWebhookController> logger, TimeProvider? clock = null)
    : ControllerBase
{
    public const int MaxBodyBytes = 1_000_000;

    readonly TimeProvider _clock = clock ?? TimeProvider.System;

    [HttpPost]
    [AllowAnonymous]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        var secret = stripe.Current.WebhookSecret;
        if (secret == null)
        {
            logger.LogWarning("Stripe: Webhook aufgerufen, aber es ist kein Webhook-Geheimnis hinterlegt (Einstellungen → Online-Zahlung). Ereignis nicht verarbeitet.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Roh lesen: Signiert sind genau die Bytes, die Stripe geschickt hat
        var body = await ReadBodyAsync(Request.Body, ct);
        if (body == null) return StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!StripeSignature.IsValid(body, Request.Headers[StripeSignature.Header].ToString(), secret, _clock.GetUtcNow()))
        {
            logger.LogWarning("Stripe: Webhook mit ungültiger Signatur abgelehnt (falsches Webhook-Geheimnis, veraltete Nachricht oder fremder Absender).");
            return BadRequest();
        }

        JsonDocument document;
        try { document = JsonDocument.Parse(body); }
        catch (JsonException) { return BadRequest(); }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeElement)
                || typeElement.ValueKind != JsonValueKind.String || typeElement.GetString() is not { Length: > 0 } type)
                return BadRequest();

            var succeeded = true;
            try
            {
                await HandleAsync(type, root, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                succeeded = false;
                logger.LogError(ex, "Stripe: Ereignis {Type} konnte nicht verarbeitet werden, Stripe wiederholt es.", type);
            }

            // Kopie: Ein Addon darf das Ereignis länger behalten als diese Anfrage
            succeeded &= await PluginStripeEvents.DispatchAsync(HttpContext.RequestServices, type, root.Clone(), logger, ct);
            return succeeded ? Ok() : StatusCode(StatusCodes.Status500InternalServerError);
        }
    }

    // Ticketzahlungen des Kerns; alles andere (fremde Quelle, unbekannter Typ) bleibt liegen
    async Task HandleAsync(string type, JsonElement root, CancellationToken ct)
    {
        if (type is not (StripePayments.EventCompleted or StripePayments.EventAsyncSucceeded or StripePayments.EventAsyncFailed or StripePayments.EventExpired)
            || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("object", out var payload) || StripeCheckoutSession.From(payload) is not { } session
            || !StripePayments.IsRegistrationPayment(session))
            return;

        // Testzahlung, während ein Live-Schlüssel gilt (Webhook-Geheimnis des Testmodus hinterlegt): kein echtes Geld, nicht buchen
        if (stripe.Current.LiveMode && root.TryGetProperty("livemode", out var liveMode) && liveMode.ValueKind == JsonValueKind.False)
        {
            logger.LogWarning("Stripe: Ereignis {Type} aus dem Testmodus für Session {SessionId} nicht gebucht, weil ein Live-Schlüssel hinterlegt ist. Webhook-Geheimnis prüfen.",
                type, session.Id);
            return;
        }

        if (type is StripePayments.EventCompleted or StripePayments.EventAsyncSucceeded)
            await payments.BookAsync(session, ct);
        else if (type == StripePayments.EventAsyncFailed)
            logger.LogWarning("Stripe: Zahlung der Session {SessionId} für Anmeldung {RegistrationId} ist fehlgeschlagen (z. B. Lastschrift nicht eingelöst), nichts gebucht.",
                session.Id, StripePayments.RegistrationOf(session));
    }

    static async Task<byte[]?> ReadBodyAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
