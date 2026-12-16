using LarpArt.Application;
using Microsoft.AspNetCore.Authorization;

namespace LarpArt.Api.Authorization;

public class ModulePermissionHandler(IPermissionService permissionService) : AuthorizationHandler<ModulePermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ModulePermissionRequirement requirement)
    {
        var user = context.User;

        // Was keine Veranstaltungen betrifft (z. B. Seiten), dürfen die eingebauten Rollen auch mit eingeschränkter Zuständigkeit
        var fallback = RoleClaims.IsIndependentOfEvents(requirement.Module)
            ? RoleClaims.HasAny(user, requirement.FallbackRoles)
            : requirement.FallbackRoles.Any(user.IsInRole);
        if (user.IsInRole("Admin") || fallback)
        {
            context.Succeed(requirement);
            return;
        }

        if (await permissionService.HasModuleAsync(user, requirement.Module))
            context.Succeed(requirement);
    }
}
