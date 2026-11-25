using LarpArt.Application.Interfaces;
using LarpArt.Application;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Infrastructure.Services;

public class PermissionService(AppDbContext db, IFeatureFlagService featureFlags) : IPermissionService
{
    public bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("Admin");

    public async Task<bool> HasTicketPermissionAsync(ClaimsPrincipal user, Guid categoryId, TicketAction action, CancellationToken ct = default)
    {
        if (IsAdmin(user)) return true;

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        if (roles.Count == 0) return false;

        var roleConfigs = await db.RoleConfigs
            .Where(r => roles.Contains(r.RoleName))
            .ToListAsync(ct);

        foreach (var rc in roleConfigs)
        {
            if (action == TicketAction.View && (rc.CanViewAll || rc.CanManageAllRegistrations)) return true;
            if (action == TicketAction.Confirm && rc.CanManageAllRegistrations) return true;
            if (action == TicketAction.Cancel && rc.CanManageAllRegistrations) return true;
            if (action == TicketAction.ManageApplications && rc.CanManageAllApplications) return true;
            if (action == TicketAction.MarkPaid && rc.CanManageAllPayments) return true;
            if (action == TicketAction.CheckIn && rc.CanCheckInAll) return true;
        }

        var ticketPerms = await db.TicketTypePermissions
            .Where(p => p.CategoryId == categoryId && roles.Contains(p.RoleName))
            .ToListAsync(ct);

        foreach (var tp in ticketPerms)
        {
            if (tp.CanDoAll) return true;
            if (action == TicketAction.View && tp.CanView) return true;
            if (action == TicketAction.Confirm && tp.CanConfirm) return true;
            if (action == TicketAction.Cancel && tp.CanCancel) return true;
            if (action == TicketAction.ManageApplications && tp.CanManageApplications) return true;
            if (action == TicketAction.MarkPaid && tp.CanMarkPaid) return true;
            if (action == TicketAction.CheckIn && tp.CanCheckIn) return true;
        }

        return false;
    }

    public async Task<bool> HasModuleAsync(ClaimsPrincipal user, ModulePermission module, CancellationToken ct = default)
    {
        // Orga-Bereich nur, wenn das Addon aktiviert ist (Einstellungen → Addons) — gilt auch für Admin
        if (module is ModulePermission.Orga or ModulePermission.OrgaFinance
            && !await featureFlags.IsEnabledAsync(FeatureFlagService.OrgaAreaKey, ct)) return false;
        if (IsAdmin(user)) return true;

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        if (roles.Count == 0) return false;

        var roleConfigs = await db.RoleConfigs
            .Where(r => roles.Contains(r.RoleName))
            .ToListAsync(ct);

        return module switch
        {
            ModulePermission.Distribution      => roleConfigs.Any(r => r.CanManageDistribution),
            ModulePermission.Locations         => roleConfigs.Any(r => r.CanEditLocations),
            ModulePermission.Applications      => roleConfigs.Any(r => r.CanManageAllApplications),
            ModulePermission.Payments          => roleConfigs.Any(r => r.CanManageAllPayments),
            ModulePermission.Events            => roleConfigs.Any(r => r.CanEditEvents),
            ModulePermission.PaymentRecipients => roleConfigs.Any(r => r.CanEditPaymentRecipients),
            ModulePermission.Pages             => roleConfigs.Any(r => r.CanEditPages),
            ModulePermission.Orga              => roleConfigs.Any(r => r.CanAccessOrga),
            ModulePermission.OrgaFinance       => roleConfigs.Any(r => r.CanManageOrgaFinance),
            ModulePermission.CheckInApp        => roleConfigs.Any(r => r.CanUseCheckInApp),
            ModulePermission.CheckInConflicts  => roleConfigs.Any(r => r.CanResolveCheckInConflicts),
            ModulePermission.CheckInDevice     => roleConfigs.Any(r => r.CanManageCheckInDevice),
            ModulePermission.Infomails         => roleConfigs.Any(r => r.CanManageInfomails),
            ModulePermission.AccessCode        => roleConfigs.Any(r => r.CanSeeAccessCode),
            ModulePermission.Dashboard         => roleConfigs.Any(r => r.CanSeeDashboard),
            _                                  => false,
        };
    }

    public async Task<UserPermissionsDto> GetPermissionsAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        var isAdmin = IsAdmin(user);

        if (isAdmin)
        {
            var allCategoryPerms = await db.TicketTypePermissions.ToListAsync(ct);
            var allCategoryIds = await db.EventParticipantCategories.Select(c => c.Id).ToListAsync(ct);

            var ticketPerms = allCategoryIds.Select(catId =>
            {
                var tp = allCategoryPerms.Where(p => p.CategoryId == catId).ToList();
                return new CategoryPermDto(catId, true, true, true, true, true, true);
            }).ToList();

            var orgaOn = await featureFlags.IsEnabledAsync(FeatureFlagService.OrgaAreaKey, ct);
            return new UserPermissionsDto(true, true, true, true, true, true, true, true, true, true, ticketPerms, CanAccessOrga: orgaOn, CanManageOrgaFinance: orgaOn,
                CanUseCheckInApp: true, CanResolveCheckInConflicts: true, CanManageCheckInDevice: true, CanManageInfomails: true, CanSeeAccessCode: true, CanSeeDashboard: true);
        }

        var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        if (roles.Count == 0)
            return new UserPermissionsDto(false, false, false, false, false, false, false, false, false, false, []);

        var roleConfigs = await db.RoleConfigs
            .Where(r => roles.Contains(r.RoleName))
            .ToListAsync(ct);

        var canViewAll = roleConfigs.Any(r => r.CanViewAll || r.CanManageAllRegistrations);
        var canManageAllRegistrations = roleConfigs.Any(r => r.CanManageAllRegistrations);
        var canManageAllApplications = roleConfigs.Any(r => r.CanManageAllApplications);
        var canManageAllPayments = roleConfigs.Any(r => r.CanManageAllPayments);
        var canManageDistribution = roleConfigs.Any(r => r.CanManageDistribution);
        var canEditLocations = roleConfigs.Any(r => r.CanEditLocations);
        var canEditEvents = roleConfigs.Any(r => r.CanEditEvents);
        var canEditPaymentRecipients = roleConfigs.Any(r => r.CanEditPaymentRecipients);
        var canEditPages = roleConfigs.Any(r => r.CanEditPages);
        var canCheckInAll = roleConfigs.Any(r => r.CanCheckInAll);

        var rawPerms = await db.TicketTypePermissions
            .Where(p => roles.Contains(p.RoleName))
            .ToListAsync(ct);

        var groupedByCat = rawPerms.GroupBy(p => p.CategoryId);
        var ticketPermsList = new List<CategoryPermDto>();

        foreach (var group in groupedByCat)
        {
            var canView = canViewAll || group.Any(p => p.CanDoAll || p.CanView);
            var canConfirm = canManageAllRegistrations || group.Any(p => p.CanDoAll || p.CanConfirm);
            var canManageApps = canManageAllApplications || group.Any(p => p.CanDoAll || p.CanManageApplications);
            var canMarkPaid = canManageAllPayments || group.Any(p => p.CanDoAll || p.CanMarkPaid);
            var canCancel = canManageAllRegistrations || group.Any(p => p.CanDoAll || p.CanCancel);
            var canCheckIn = canCheckInAll || group.Any(p => p.CanDoAll || p.CanCheckIn);

            if (canView || canConfirm || canManageApps || canMarkPaid || canCancel || canCheckIn)
                ticketPermsList.Add(new CategoryPermDto(group.Key, canView, canConfirm, canManageApps, canMarkPaid, canCancel, canCheckIn));
        }

        if (canViewAll || canCheckInAll)
        {
            var coveredIds = ticketPermsList.Select(p => p.CategoryId).ToHashSet();
            var remainingCatIds = await db.EventParticipantCategories
                .Where(c => !coveredIds.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(ct);

            foreach (var catId in remainingCatIds)
            {
                ticketPermsList.Add(new CategoryPermDto(
                    catId,
                    CanView: canViewAll,
                    CanConfirm: canManageAllRegistrations,
                    CanManageApplications: canManageAllApplications,
                    CanMarkPaid: canManageAllPayments,
                    CanCancel: canManageAllRegistrations,
                    CanCheckIn: canCheckInAll));
            }
        }

        var orgaEnabled = await featureFlags.IsEnabledAsync(FeatureFlagService.OrgaAreaKey, ct);
        return new UserPermissionsDto(
            false, canViewAll, canManageAllRegistrations, canManageAllApplications,
            canManageAllPayments, canManageDistribution, canEditLocations,
            canEditEvents, canEditPaymentRecipients, canEditPages, ticketPermsList,
            CanAccessOrga: orgaEnabled && roleConfigs.Any(r => r.CanAccessOrga),
            CanManageOrgaFinance: orgaEnabled && roleConfigs.Any(r => r.CanManageOrgaFinance),
            CanUseCheckInApp: roleConfigs.Any(r => r.CanUseCheckInApp),
            CanResolveCheckInConflicts: roleConfigs.Any(r => r.CanResolveCheckInConflicts),
            CanManageCheckInDevice: roleConfigs.Any(r => r.CanManageCheckInDevice),
            CanManageInfomails: roleConfigs.Any(r => r.CanManageInfomails),
            CanSeeAccessCode: roleConfigs.Any(r => r.CanSeeAccessCode),
            CanSeeDashboard: roleConfigs.Any(r => r.CanSeeDashboard));
    }
}
