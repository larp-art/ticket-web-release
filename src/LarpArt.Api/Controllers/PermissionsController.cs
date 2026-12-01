using LarpArt.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LarpArt.Api.Controllers;

[ApiController]
[Authorize]
public class PermissionsController(IPermissionService permissionService) : ControllerBase
{
    [HttpGet("api/permissions")]
    public async Task<IActionResult> GetMyPermissions(CancellationToken ct)
    {
        var perms = await permissionService.GetPermissionsAsync(User, ct);
        return Ok(perms);
    }
}
