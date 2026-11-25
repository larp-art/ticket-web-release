using LarpArt.Application;
using Microsoft.AspNetCore.Authorization;

namespace LarpArt.Api.Authorization;

public class ModulePermissionHandler(IPermissionService permissionService) : AuthorizationHandler<ModulePermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ModulePermissionRequirement requirement)
    {
        var user = context.User;

        if (user.IsInRole("Admin") || requirement.FallbackRoles.Any(user.IsInRole))
        {
            context.Succeed(requirement);
            return;
        }

        if (await permissionService.HasModuleAsync(user, requirement.Module))
            context.Succeed(requirement);
    }
}
