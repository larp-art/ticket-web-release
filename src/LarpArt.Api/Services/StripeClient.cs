using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LarpArt.Api.Services;

public enum StripeFailure
{
    /// <summary>Stripe hat geantwortet und die Anfrage abgelehnt; <see cref="Exception.Message"/> ist die Meldung von Stripe.</summary>
    Api,
    /// <summary>Stripe nicht erreichbar oder Zeitlimit überschritten.</summary>
    Network,
    /// <summary>Antwort war kein lesbares JSON bzw. enthielt nicht, was erwartet wurde.</summary>
    InvalidResponse,
}

/// <summary>Fehler eines Stripe-Aufrufs. Enthält nie den geheimen Schlüssel.</summary>
public sealed class StripeException(StripeFailure failure, string message, int? statusCode = null, string? code = null, Exception? inner = null)
    : Exception(message, inner)
{
    public StripeFailure Failure { get; } = failure;
    public int? StatusCode { get; } = statusCode;
    /// <summary>Fehlercode von Stripe (<c>error.code</c>, sonst <c>error.type</c>), z. B. <c>resource_missing</c>.</summary>
    public string? Code { get; } = code;
}

/// <summary>Was der Kern von einer Checkout-Session braucht (aus der Antwort der API oder aus einem Webhook-Ereignis).</summary>
public sealed record StripeCheckoutSession(
    string Id, string? Url, string? Status, string? PaymentStatus, long? AmountTotal, string? Currency,
    string? PaymentIntentId, string? PaymentIntentStatus, string? ClientReferenceId, DateTimeOffset? Created,
    IReadOnlyDictionary<string, string> Metadata)
{
    public const string ObjectType = "checkout.session";

    public static StripeCheckoutSession? From(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || Text(element, "object") != ObjectType || Text(element, "id") is not { Length: > 0 } id)
            return null;

        string? intentId = null, intentStatus = null;
        if (element.TryGetProperty("payment_intent", out var intent))
        {
            // Je nach Abruf nur die Kennung oder (mit expand) das ganze Objekt
            if (intent.ValueKind == JsonValueKind.String) intentId = intent.GetString();
            else if (intent.ValueKind == JsonValueKind.Object) (intentId, intentStatus) = (Text(intent, "id"), Text(intent, "status"));
        }
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        if (element.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
            foreach (var entry in meta.EnumerateObject())
                if (entry.Value.ValueKind == JsonValueKind.String) metadata[entry.Name] = entry.Value.GetString() ?? "";

        return new StripeCheckoutSession(id, Text(element, "url"), Text(element, "status"), Text(element, "payment_status"),
            Number(element, "amount_total"), Text(element, "currency"), intentId, intentStatus, Text(element, "client_reference_id"),
            Number(element, "created") is { } created and > 0 and < 253_402_300_799 ? DateTimeOffset.FromUnixTimeSeconds(created) : null,
            metadata);
    }

    static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
}

/// <summary>Angaben für eine neue Bezahlseite: Einmalzahlung eines Betrags in Euro, eine Position.</summary>
public sealed record StripeCheckoutRequest(
    long AmountCents, string ProductName, string? CustomerEmail, string ClientReferenceId, IReadOnlyDictionary<string, string> Metadata,
    string SuccessUrl, string CancelUrl, DateTimeOffset ExpiresAt, string? Locale);

public sealed record StripeAccount(string Id, string? Name, bool ChargesEnabled);

/// <summary>
/// Die wenigen Aufrufe der Stripe-API, die der Kern braucht, direkt per HTTPS (kein SDK): Formular-kodierte Anfragen,
/// <c>Authorization: Bearer</c> mit dem geheimen Schlüssel, feste API-Version, <c>Idempotency-Key</c> bei POST.
/// Der Schlüssel kommt mit jedem Aufruf (wirksamer Stand: <see cref="StripeConfig"/>) und wird nie protokolliert.
/// </summary>
public sealed class StripeClient(IHttpClientFactory httpClientFactory, IConfiguration config)
{
    public const string HttpClientName = "stripe";
    public const string ApiVersion = "2024-06-20";
    public const string DefaultApiBase = "https://api.stripe.com";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    const int MaxResponseChars = 1_000_000;

    /// <summary>Bezahlseite anlegen. Dieselben Angaben ergeben denselben <c>Idempotency-Key</c>: Ein zweiter Aufruf (Doppelklick,
    /// zweiter Tab) liefert dieselbe Session, statt eine zweite zu öffnen.</summary>
    public async Task<StripeCheckoutSession> CreateCheckoutSessionAsync(string secretKey, StripeCheckoutRequest request, CancellationToken ct)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("line_items[0][price_data][currency]", "eur"),
            new("line_items[0][price_data][product_data][name]", request.ProductName),
            new("line_items[0][price_data][unit_amount]", request.AmountCents.ToString(CultureInfo.InvariantCulture)),
            new("line_items[0][quantity]", "1"),
            new("client_reference_id", request.ClientReferenceId),
            new("success_url", request.SuccessUrl),
            new("cancel_url", request.CancelUrl),
            new("expires_at", request.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
        };
        if (!string.IsNullOrWhiteSpace(request.CustomerEmail)) form.Add(new("customer_email", request.CustomerEmail));
        if (!string.IsNullOrWhiteSpace(request.Locale)) form.Add(new("locale", request.Locale));
        // An der Session und an der Zahlung selbst (Payment Intent): So ist die Herkunft auch im Stripe-Dashboard zu sehen
        foreach (var (key, value) in request.Metadata.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            form.Add(new($"metadata[{key}]", value));
            form.Add(new($"payment_intent_data[metadata][{key}]", value));
        }

        var canonical = string.Join('\n', form.Select(f => f.Key + "=" + f.Value));
        var idempotencyKey = "larpart-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        using var response = await SendAsync(HttpMethod.Post, "/v1/checkout/sessions", secretKey, form, idempotencyKey, ct);
        return StripeCheckoutSession.From(response.RootElement) ?? throw Unexpected();
    }

    /// <summary>Session lesen, samt Stand der Zahlung (Payment Intent).</summary>
    public async Task<StripeCheckoutSession> GetCheckoutSessionAsync(string secretKey, string sessionId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get,
            $"/v1/checkout/sessions/{Uri.EscapeDataString(sessionId)}?expand%5B%5D=payment_intent", secretKey, null, null, ct);
        return StripeCheckoutSession.From(response.RootElement) ?? throw Unexpected();
    }

    /// <summary>Konto zum Schlüssel, für den Verbindungstest.</summary>
    public async Task<StripeAccount> GetAccountAsync(string secretKey, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "/v1/account", secretKey, null, null, ct);
        var root = response.RootElement;
        if (Text(root, "id") is not { Length: > 0 } id) throw Unexpected();
        var name = root.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object
            && settings.TryGetProperty("dashboard", out var dashboard) && dashboard.ValueKind == JsonValueKind.Object
                ? Text(dashboard, "display_name") : null;
        if (string.IsNullOrWhiteSpace(name) && root.TryGetProperty("business_profile", out var profile) && profile.ValueKind == JsonValueKind.Object)
            name = Text(profile, "name");
        if (string.IsNullOrWhiteSpace(name)) name = Text(root, "email");
        var charges = root.TryGetProperty("charges_enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True;
        return new StripeAccount(id, string.IsNullOrWhiteSpace(name) ? null : name, charges);
    }

    async Task<JsonDocument> SendAsync(HttpMethod method, string path, string secretKey, IEnumerable<KeyValuePair<string, string>>? form,
        string? idempotencyKey, CancellationToken ct)
    {
        var apiBase = (config["Stripe:ApiBase"] is { Length: > 0 } configured ? configured : DefaultApiBase).TrimEnd('/');
        using var request = new HttpRequestMessage(method, apiBase + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secretKey);
        request.Headers.Add("Stripe-Version", ApiVersion);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (idempotencyKey != null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (form != null) request.Content = new FormUrlEncodedContent(form);

        // Eigenes Zeitlimit zusätzlich zu dem des HttpClient: gilt auch, wenn der Client anders eingerichtet wurde
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        string body;
        int status;
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            // Nur die Art des Fehlers: Die Meldung der Ausnahme gehört ins Protokoll des Aufrufers, nicht in eine Antwort
            throw new StripeException(StripeFailure.Network, ex is OperationCanceledException ? "timeout" : "unreachable", inner: ex);
        }
        if (body.Length > MaxResponseChars) throw Unexpected(status);

        JsonDocument json;
        try { json = JsonDocument.Parse(body); }
        catch (JsonException) { throw Unexpected(status); }

        if (status is >= 200 and < 300 && json.RootElement.ValueKind == JsonValueKind.Object) return json;
        using (json)
        {
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object && Text(error, "message") is { Length: > 0 } message)
                // Stripe kürzt Schlüssel in seinen Meldungen selbst; zur Sicherheit trotzdem entfernen
                throw new StripeException(StripeFailure.Api, message.Replace(secretKey, "***", StringComparison.Ordinal), status,
                    Text(error, "code") ?? Text(error, "type"));
            throw Unexpected(status);
        }
    }

    static StripeException Unexpected(int? status = null) => new(StripeFailure.InvalidResponse, "unexpected response", status);

    static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
