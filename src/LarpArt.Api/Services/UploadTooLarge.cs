using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Services;

/// <summary>
/// Ist eine hochgeladene Datei größer als das Limit des Endpunkts ([RequestSizeLimit] oder das allgemeine), scheitert schon das
/// Einlesen des Formulars. Ohne diese Klasse käme dann eine allgemeine 400 ohne Grund, den eine Seite anzeigen könnte.
/// </summary>
public static class UploadTooLarge
{
    /// <summary>413 mit Größe und Grenze, wenn die Anfrage zu groß war, sonst null.</summary>
    public static IActionResult? Response(HttpContext context)
    {
        if (context.Request.ContentLength is not { } size
            || context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize is not { } max || size <= max) return null;
        return new ObjectResult(new
        {
            code = "uploadTooLarge",
            error = $"Die Datei ist zu groß ({Megabytes(size, up: true)} MB). Erlaubt sind höchstens {Megabytes(max, up: false)} MB.",
        }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
    }

    // MB wie im Explorer (1024 × 1024). Größe auf-, Grenze abgerundet, damit nie „19 MB, erlaubt 19 MB“ dasteht.
    private static string Megabytes(long bytes, bool up)
    {
        var tenths = bytes / 1024m / 1024m * 10;
        return ((up ? Math.Ceiling(tenths) : Math.Floor(tenths)) / 10).ToString("0.#", CultureInfo.GetCultureInfo("de-DE"));
    }
}
