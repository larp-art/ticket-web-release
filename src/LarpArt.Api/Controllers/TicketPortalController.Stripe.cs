using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Api.Controllers;

// „Meine Buchung“: offenen Betrag online über Stripe bezahlen. Die Bezahlseite liegt bei Stripe (Weiterleitung, kein Skript von
// Stripe auf dieser Seite). Gebucht wird über den Webhook und zusätzlich bei der Rückkehr (ConfirmStripeCheckout), je Session
// genau einmal (StripePayments). Der Betrag wird immer hier berechnet, nie aus der Anfrage übernommen.
public partial class TicketPortalController
{
    /// <summary>
    /// Offener Betrag für den Knopf "Jetzt online bezahlen", null = kein Knopf. Nur für bestätigte Anmeldungen (Bestätigt oder
    /// Teilzahlung) mit laufender Zahlungsfrist: Eine Zahlungsaufforderung von Hand startet die Frist auch bei einer Anmeldung,
    /// die noch auf "Eingegangen" steht, online bezahlt werden kann aber erst nach der Bestätigung. Dazu Stripe eingeschaltet,
    /// die Veranstaltung bietet es an und der Betrag liegt in den Grenzen von Stripe. Gilt auch beim Anlegen der Bezahlseite.
    /// </summary>
    internal static decimal? StripeAmountDue(Registration reg, IEnumerable<PriceItem> priceItems, StripeAccess? access)
    {
        if (access is not { CanCharge: true } || !reg.Event.AllowStripe || reg.PaymentPeriodStartedAt == null
            || reg.Status is not ("Confirmed" or "PartialPayment"))
            return null;
        var amountDue = Math.Round(priceItems.Sum(p => p.Price) - (reg.PaidTowardsPrice ?? 0), 2);
        return amountDue is >= StripePayments.MinAmount and <= StripePayments.MaxAmount ? amountDue : null;
    }

    /// <summary>Legt die Bezahlseite über den offenen Betrag an und gibt ihre Adresse zurück; die Seite leitet dorthin weiter.</summary>
    [HttpPost("my-booking/stripe-checkout")]
    [EnableRateLimiting("booking-payment")]
    public async Task<IActionResult> StartStripeCheckout([FromBody] PaymentDataRequestBody request,
        [FromServices] StripeConfig stripe, [FromServices] StripeClient client,
        [FromServices] ILogger<TicketPortalController> logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest();
        var reg = await Booking(request.Email, request.Code)
            .Include(r => r.Event).ThenInclude(e => e.ParticipantCategories)
            .Include(r => r.Event).ThenInclude(e => e.AdditionalBookings)
            .FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        if (Inactive(reg) is { } inactive) return inactive;

        var access = stripe.Current;
        var items = await PriceItemsAsync(reg, reg.Event, markSelfService: false, ct);
        if (StripeAmountDue(reg, items, access) is not { } amountDue)
            return Conflict(new { error = L.T("portal.stripe.notAvailable"), code = "stripe_unavailable" });

        var settings = await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        // Rückkehr ohne E-Mail und Zugangscode in der Adresse: Stripe soll den Code nicht erfahren. Die Seite merkt sich beides
        // vor der Weiterleitung selbst (sessionStorage) und findet die Buchung damit wieder.
        var returnUrl = SiteSettings.ResolveSiteUrl(settings, config["Email:SiteUrl"]) + "/meine-buchung";
        var name = $"{reg.FirstName} {reg.LastName}".Trim();
        var title = EventText.Title(reg.Event);
        var product = reg.TicketNumber is { } number
            ? L.T("portal.stripe.itemNameTicket", ("event", title), ("number", number), ("name", name))
            : L.T("portal.stripe.itemName", ("event", title), ("name", name));
        // Ende der Bezahlseite auf volle halbe Stunden gerundet (60 bis 90 Minuten): So bleiben die Angaben eine Weile dieselben
        // und ein zweiter Klick öffnet dieselbe Session statt einer zweiten (Idempotency-Key in StripeClient).
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(now - now % 1800 + 5400);

        StripeCheckoutSession session;
        try
        {
            session = await client.CreateCheckoutSessionAsync(access.SecretKey!, new StripeCheckoutRequest(
                AmountCents: (long)Math.Round(amountDue * 100m),
                ProductName: product.Length > 200 ? product[..200] : product,
                CustomerEmail: System.Net.Mail.MailAddress.TryCreate(reg.Email, out _) ? reg.Email : null,
                ClientReferenceId: reg.Id.ToString(),
                Metadata: StripePayments.Metadata(reg.Id, reg.Event.Slug),
                SuccessUrl: returnUrl + "?stripe=success&session_id={CHECKOUT_SESSION_ID}",
                CancelUrl: returnUrl + "?stripe=cancel",
                ExpiresAt: expiresAt,
                Locale: StripeLocale(L.Language)), ct);
        }
        catch (StripeException ex)
        {
            logger.LogError(ex, "Stripe: Bezahlseite für Anmeldung {RegistrationId} nicht angelegt ({Failure}, HTTP {Status}, {Code}): {Message}",
                reg.Id, ex.Failure, ex.StatusCode, ex.Code, ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = L.T("portal.stripe.unavailableNow"), code = "stripe_failed" });
        }
        if (!Uri.TryCreate(session.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            logger.LogError("Stripe: Session {SessionId} für Anmeldung {RegistrationId} ohne Adresse der Bezahlseite.", session.Id, reg.Id);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = L.T("portal.stripe.unavailableNow"), code = "stripe_failed" });
        }
        return Ok(new { url = url.AbsoluteUri });
    }

    /// <summary>
    /// Rückkehr von der Bezahlseite: liest die Session bei Stripe, prüft, dass sie zu genau dieser Buchung gehört, und bucht,
    /// wenn sie bezahlt ist. Damit ist die Zahlung auch ohne (oder vor dem) Webhook verbucht. state: "paid" (verbucht),
    /// "pending" (Zahlung läuft noch, z. B. Lastschrift), "open" (nicht abgeschlossen) oder "failed".
    /// </summary>
    [HttpPost("my-booking/stripe-confirm")]
    [EnableRateLimiting("booking-payment")]
    public async Task<IActionResult> ConfirmStripeCheckout([FromBody] StripeConfirmRequest request,
        [FromServices] StripeConfig stripe, [FromServices] StripeClient client, [FromServices] StripePayments payments,
        [FromServices] ILogger<TicketPortalController> logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code) || !StripePayments.IsSessionId(request.SessionId))
            return BadRequest();
        var reg = await Booking(request.Email, request.Code).AsNoTracking().FirstOrDefaultAsync(ct);
        if (reg == null) return NotFound(L.T("portal.booking.notFound"));
        // Auch wenn Stripe inzwischen ausgeschaltet wurde: Eine schon bezahlte Session wird noch verbucht
        if (stripe.Current.SecretKey is not { } secretKey)
            return Conflict(new { error = L.T("portal.stripe.notAvailable"), code = "stripe_unavailable" });

        StripeCheckoutSession session;
        try
        {
            session = await client.GetCheckoutSessionAsync(secretKey, request.SessionId!, ct);
        }
        catch (StripeException ex) when (ex.Failure == StripeFailure.Api && ex.StatusCode == StatusCodes.Status404NotFound)
        {
            return NotFound(new { error = L.T("portal.stripe.sessionUnknown"), code = "stripe_session_unknown" });
        }
        catch (StripeException ex)
        {
            logger.LogError(ex, "Stripe: Session für Anmeldung {RegistrationId} nicht lesbar ({Failure}, HTTP {Status}, {Code}): {Message}",
                reg.Id, ex.Failure, ex.StatusCode, ex.Code, ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = L.T("portal.stripe.unavailableNow"), code = "stripe_failed" });
        }
        // Eine fremde Session (andere Buchung, Addon) sieht von außen aus wie eine unbekannte
        if (session.Id != request.SessionId || StripePayments.RegistrationOf(session) != reg.Id)
            return NotFound(new { error = L.T("portal.stripe.sessionUnknown"), code = "stripe_session_unknown" });

        var state = await payments.BookAsync(session, ct) switch
        {
            StripeBooking.Booked or StripeBooking.AlreadyBooked => "paid",
            StripeBooking.NotPaid when session.Status == "open" => "open",
            StripeBooking.NotPaid when session.Status == "complete" && session.PaymentIntentStatus is null or "processing" or "requires_action" => "pending",
            _ => "failed",
        };
        return Ok(new { state });
    }

    // Sprache der Bezahlseite: die der Oberfläche, wenn Stripe sie kennt, sonst entscheidet Stripe nach dem Browser
    static string StripeLocale(string language) => language is "de" or "en" or "fr" or "es" or "it" or "nl" or "pl" or "cs" or "da" or "sv" or "fi"
        or "nb" or "pt" or "hu" or "ro" or "sk" or "sl" or "bg" or "hr" or "et" or "el" or "lt" or "lv" or "tr" ? language : "auto";
}

public record StripeConfirmRequest(string? Email, string? Code, string? SessionId);
