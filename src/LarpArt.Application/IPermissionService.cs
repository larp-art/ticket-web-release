using System.Security.Claims;

namespace LarpArt.Application;

public enum TicketAction { View, Confirm, ManageApplications, MarkPaid, Cancel, CheckIn }
public enum ModulePermission { Distribution, Locations, Applications, Payments, Events, PaymentRecipients, Pages, Orga, OrgaFinance, CheckInApp, CheckInConflicts, Infomails, AccessCode, Dashboard, CheckInDevice }

public interface IPermissionService
{
    bool IsAdmin(ClaimsPrincipal user);
    Task<bool> HasTicketPermissionAsync(ClaimsPrincipal user, Guid categoryId, TicketAction action, CancellationToken ct = default);
    Task<bool> HasModuleAsync(ClaimsPrincipal user, ModulePermission module, CancellationToken ct = default);
    Task<UserPermissionsDto> GetPermissionsAsync(ClaimsPrincipal user, CancellationToken ct = default);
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
    bool CanSeeDashboard = false
);

public record CategoryPermDto(
    Guid CategoryId,
    bool CanView,
    bool CanConfirm,
    bool CanManageApplications,
    bool CanMarkPaid,
    bool CanCancel,
    bool CanCheckIn = false
);
