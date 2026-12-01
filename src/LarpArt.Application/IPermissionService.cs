using System.Security.Claims;
using LarpArt.Domain.Entities;

namespace LarpArt.Application;

public enum TicketAction { View, ViewApplications, Confirm, ManageApplications, MarkPaid, Cancel, CheckIn }
public enum ModulePermission { Distribution, Locations, Applications, Payments, Events, PaymentRecipients, Pages, Orga, OrgaFinance, CheckInApp, CheckInConflicts, Infomails, AccessCode, Dashboard, CheckInDevice, CreateEvents }

public interface IPermissionService
{
    bool IsAdmin(ClaimsPrincipal user);
    Task<bool> HasTicketPermissionAsync(ClaimsPrincipal user, Guid categoryId, TicketAction action, CancellationToken ct = default);
    Task<bool> HasModuleAsync(ClaimsPrincipal user, ModulePermission module, CancellationToken ct = default);
    Task<UserPermissionsDto> GetPermissionsAsync(ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>Rechte aus den Freigabelisten je Veranstaltung. Rollen, die für alle Veranstaltungen zuständig sind, stehen hier
    /// nicht drin (die prüft <c>EventAccessAttribute</c> vorher).</summary>
    Task<IReadOnlyDictionary<Guid, EventRights>> AllEventRightsAsync(ClaimsPrincipal user, CancellationToken ct = default);

    /// <summary>Wie <see cref="AllEventRightsAsync"/> für eine Veranstaltung; ein Admin hat überall alle Rechte.</summary>
    Task<EventRights> EventRightsAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct = default);

    /// <summary>Darf in dieser Veranstaltung Zugangscodes sehen: mit einer Rolle für alle Veranstaltungen oder mit einer
    /// eingeschränkten Rolle, wenn die Veranstaltung freigegeben ist.</summary>
    Task<bool> CanSeeAccessCodeAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct = default);

    /// <summary>Rollen, für die jemand Veranstaltungen anlegen kann (Zuständigkeit "Veranstaltungen der Rolle").</summary>
    Task<List<string>> EventOwnerRolesAsync(ClaimsPrincipal user, CancellationToken ct = default);
}

public record UserPermissionsDto(
    bool IsAdmin,
    bool CanViewAll,
    bool CanManageAllRegistrations,
    bool CanManageAllApplications,
    bool CanManageAllPayments,
    bool CanManageDistribution,
    bool CanEditLocations,
    bool CanEditEvents,
    bool CanEditPaymentRecipients,
    bool CanEditPages,
    List<CategoryPermDto> TicketPermissions,
    bool CanAccessOrga = false,
    bool CanManageOrgaFinance = false,
    bool CanUseCheckInApp = false,
    bool CanResolveCheckInConflicts = false,
    bool CanManageCheckInDevice = false,
    bool CanManageInfomails = false,
    bool CanSeeAccessCode = false,
    bool CanSeeDashboard = false,
    bool CanCreateEvents = false,
    // Wirksame Rollen für Prüfungen in der Oberfläche, ohne die mit eingeschränkter Zuständigkeit
    List<string>? GlobalRoles = null,
    // Veranstaltungen aus den Freigabelisten (Admin: leer, darf ohnehin alles)
    List<EventAccessDto>? EventAccess = null,
    List<string>? EventOwnerRoles = null
);

public record EventAccessDto(Guid EventId, string Slug, EventRights Rights);

public record CategoryPermDto(
    Guid CategoryId,
    bool CanView,
    bool CanConfirm,
    bool CanManageApplications,
    bool CanMarkPaid,
    bool CanCancel,
    bool CanCheckIn = false
);
