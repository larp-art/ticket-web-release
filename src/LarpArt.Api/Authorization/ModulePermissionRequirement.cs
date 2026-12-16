using LarpArt.Application;
using Microsoft.AspNetCore.Authorization;

namespace LarpArt.Api.Authorization;

/// <summary>
/// Verknüpft eine Policy mit einem ModulePermission-Flag aus der Rollen-Matrix
/// (Einstellungen -> Rollen) — Admin und die in FallbackRoles genannten eingebauten Rollen
/// dürfen wie bisher unbedingt, zusätzlich jede Rolle mit gesetztem Haken für dieses Modul.
/// </summary>
public class ModulePermissionRequirement(ModulePermission module, string[] fallbackRoles) : IAuthorizationRequirement
{
    public ModulePermission Module { get; } = module;
    public string[] FallbackRoles { get; } = fallbackRoles;
}
