using LarpArt.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Sperrt einen Controller (oder eine Aktion), solange das Addon (FeatureFlagService.Registry) in den Einstellungen
/// ausgeschaltet ist: Antwort 404 mit code "feature_disabled". Läuft nach der Anmeldung/Policy — auch Admins kommen dann
/// nicht hinein. Hier gehört später auch eine Lizenzprüfung hin, wenn das Addon ein Lizenzprodukt wird.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireFeatureAttribute(string key) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var flags = context.HttpContext.RequestServices.GetRequiredService<IFeatureFlagService>();
        if (!await flags.IsEnabledAsync(key, context.HttpContext.RequestAborted))
        {
            context.Result = new NotFoundObjectResult(new { error = "Dieser Bereich ist nicht aktiviert (Einstellungen → Addons).", code = "feature_disabled" });
            return;
        }
        await next();
    }
}
