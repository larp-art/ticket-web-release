using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LarpArt.Application;

namespace LarpArt.Api.Services;

public enum StripeBooking
{
    /// <summary>Jetzt auf die Anmeldung gebucht.</summary>
    Booked,
    /// <summary>Diese Session war schon gebucht (Webhook, Rückkehr-Bestätigung oder Wiederholung von Stripe).</summary>
    AlreadyBooked,
    /// <summary>Noch nicht bezahlt (offen, abgelaufen oder Zahlung in Bearbeitung).</summary>
    NotPaid,
    /// <summary>Keine Ticketzahlung dieses Systems (z. B. Session eines Addons).</summary>
    Foreign,
    /// <summary>Bezahlt, aber nicht buchbar: falsche Währung, unlesbare Angaben, Anmeldung gibt es nicht mehr. Steht im Protokoll.</summary>
    Rejected,
}

/// <summary>
/// Bezahlte Stripe-Checkout-Sessions des Kerns auf die Anmeldung buchen. Webhook (StripeWebhookController) und
/// Rückkehr-Bestätigung ("Meine Buchung") rufen beide <see cref="BookAsync"/>; gebucht wird je Session genau einmal, weil die
/// Vorgangskennung fest aus der Session-Id abgeleitet ist (<see cref="RegistrationPayments"/>).
/// </summary>
public partial class StripePayments(RegistrationPayments payments, ILogger<StripePayments> logger)
{
    /// <summary>Kennzeichen eigener Sessions in <c>metadata.source</c>. Addons nehmen ein eigenes und überlesen fremde.</summary>
    public const string Source = "larp-art-web";
    public const string KindRegistration = "registration";
    public const string MetaSource = "source";
    public const string MetaKind = "kind";
    public const string MetaRegistrationId = "registration_id";
    public const string MetaEventSlug = "event_slug";

    public const string EventCompleted = "checkout.session.completed";
    public const string EventAsyncSucceeded = "checkout.session.async_payment_succeeded";
    public const string EventAsyncFailed = "checkout.session.async_payment_failed";
    public const string EventExpired = "checkout.session.expired";
    /// <summary>Ereignisse, die der Webhook-Endpunkt in Stripe abonnieren soll.</summary>
    public static readonly string[] WebhookEvents = [EventCompleted, EventAsyncSucceeded, EventAsyncFailed, EventExpired];

    /// <summary>Kleinster und größter Betrag, den Stripe in Euro annimmt.</summary>
    public const decimal MinAmount = 0.50m;
    public const decimal MaxAmount = 999_999.99m;

    [GeneratedRegex(@"\Acs_(test|live)_[A-Za-z0-9]{1,240}\z")]
    private static partial Regex SessionIdPattern();

    public static bool IsSessionId(string? value) => value != null && SessionIdPattern().IsMatch(value);

    /// <summary>Vorgangskennung zur Session: immer dieselbe, damit jede Session nur einmal bucht.</summary>
    public static Guid OperationId(string sessionId) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes("larp-art-web/stripe/checkout-session/" + sessionId)).AsSpan(0, 16));

    public static bool IsRegistrationPayment(StripeCheckoutSession session) =>
        session.Metadata.GetValueOrDefault(MetaSource) == Source && session.Metadata.GetValueOrDefault(MetaKind) == KindRegistration;

    /// <summary>Anmeldung, für die die Session angelegt wurde (null: keine Ticketzahlung dieses Systems oder unlesbar).</summary>
    public static Guid? RegistrationOf(StripeCheckoutSession session) =>
        IsRegistrationPayment(session) && Guid.TryParse(session.Metadata.GetValueOrDefault(MetaRegistrationId), out var id) ? id : null;

    public static Dictionary<string, string> Metadata(Guid registrationId, string eventSlug) => new()
    {
        [MetaSource] = Source, [MetaKind] = KindRegistration, [MetaRegistrationId] = registrationId.ToString(), [MetaEventSlug] = eventSlug,
    };

    /// <summary>
    /// Bucht die Session, wenn sie eine bezahlte Ticketzahlung dieses Systems ist. Der Betrag kommt aus der Session
    /// (<c>amount_total</c>, in Euro), nie vom Aufrufer; der Aufrufer stellt sicher, dass die Session echt ist (von Stripe
    /// gelesen oder aus einem Ereignis mit geprüfter Signatur).
    /// </summary>
    public async Task<StripeBooking> BookAsync(StripeCheckoutSession session, CancellationToken ct)
    {
        if (!IsRegistrationPayment(session)) return StripeBooking.Foreign;
        if (session.PaymentStatus != "paid") return StripeBooking.NotPaid;
        if (RegistrationOf(session) is not { } registrationId)
        {
            logger.LogError("Stripe: bezahlte Session {SessionId} ohne lesbare Anmeldung in den Metadaten, nicht gebucht.", session.Id);
            return StripeBooking.Rejected;
        }
        if (!string.Equals(session.Currency, "eur", StringComparison.OrdinalIgnoreCase) || session.AmountTotal is not > 0)
        {
            logger.LogError("Stripe: Session {SessionId} für Anmeldung {RegistrationId} mit Währung {Currency} und Betrag {Amount} nicht gebucht (erwartet: Euro, Betrag über 0).",
                session.Id, registrationId, session.Currency, session.AmountTotal);
            return StripeBooking.Rejected;
        }

        var amount = session.AmountTotal.Value / 100m;
        // Zahlungstag = Tag, an dem die Bezahlseite geöffnet wurde: Der Betrag wurde zum Preis dieses Tages berechnet, auch
        // wenn die Zahlung (z. B. Lastschrift) erst Tage später als eingegangen gemeldet wird
        DateOnly? paidOn = session.Created is { } created ? PriceStages.Today(created.UtcDateTime) : null;
        var record = await payments.RecordAsync(registrationId, amount, paidOn, OperationId(session.Id), ct,
            note: $"Stripe {session.PaymentIntentId ?? session.Id}");
        switch (record.Outcome)
        {
            case PaymentOutcome.Booked:
                logger.LogInformation("Stripe: {Amount} EUR aus Session {SessionId} ({PaymentIntent}) auf Anmeldung {RegistrationId} gebucht, Status {Status}.",
                    amount, session.Id, session.PaymentIntentId, registrationId, record.Status);
                return StripeBooking.Booked;
            case PaymentOutcome.Duplicate:
                return StripeBooking.AlreadyBooked;
            case PaymentOutcome.NotFound:
                logger.LogError("Stripe: {Amount} EUR aus Session {SessionId} ({PaymentIntent}) bezahlt, aber die Anmeldung {RegistrationId} gibt es nicht (mehr). Bitte im Stripe-Dashboard erstatten.",
                    amount, session.Id, session.PaymentIntentId, registrationId);
                return StripeBooking.Rejected;
            default:
                logger.LogError("Stripe: Session {SessionId} passt nicht zum schon gebuchten Vorgang (Anmeldung {RegistrationId}, {Amount} EUR), nicht gebucht.",
                    session.Id, registrationId, amount);
                return StripeBooking.Rejected;
        }
    }
}
