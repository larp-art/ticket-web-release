using LarpArt.Application.Interfaces;
using LarpArt.Application;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Infrastructure.Services;

public class PermissionService(AppDbContext db, IFeatureFlagService featureFlags) : IPermissionService
{
    public bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("Admin");

    // Rollen des Kontos: All = alle mit ihren Einstellungen, Global/GlobalNames = nur die für alle Veranstaltungen zuständigen
    private sealed record Roles(List<RoleConfig> All, List<RoleConfig> Global, List<string> GlobalNames);

    private async Task<Roles> LoadRolesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var names = RoleClaims.All(user);
        if (names.Count == 0) return new Roles([], [], []);
        var all = await db.RoleConfigs.AsNoTracking().Where(r => names.Contains(r.RoleName)).ToListAsync(ct);
        var global = all.Where(r => r.EventScope == EventScopes.All).ToList();
        // Rollen ohne Einstellungen gelten wie bisher überall
        return new Roles(all, global, names.Except(all.Except(global).Select(r => r.RoleName)).ToList());
    }

    // Je Anfrage nur einmal laden (der Dienst lebt so lange wie die Anfrage). Die Check-In-App prüft in einer Anfrage mehrere Personen.
    private readonly Dictionary<ClaimsPrincipal, IReadOnlyDictionary<Guid, EventRights>> eventRights = [];

    public async Task<IReadOnlyDictionary<Guid, EventRights>> AllEventRightsAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (eventRights.TryGetValue(user, out var known)) return known;
        var result = new Dictionary<Guid, EventRights>();
        if (Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            var roles = RoleClaims.All(user);
            var entries = await db.EventAccesses.AsNoTracking()
                .Where(a => a.UserId == userId || (a.RoleName != null && roles.Contains(a.RoleName)))
                .Select(a => new { a.EventId, a.Rights })
                .ToListAsync(ct);
            foreach (var entry in entries)
                result[entry.EventId] = result.GetValueOrDefault(entry.EventId) | EventAccess.Effective(entry.Rights);
        }
        return eventRights[user] = result;
    }

    public async Task<EventRights> EventRightsAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct = default) =>
        IsAdmin(user) ? EventRights.All : (await AllEventRightsAsync(user, ct)).GetValueOrDefault(eventId);

    // Welche Rechte der Freigabeliste für eine Aktion an einem Ticket reichen (eins davon genügt)
    private static EventRights RightsFor(TicketAction action) => action switch
    {
        TicketAction.View => EventRights.Tickets | EventRights.Payments | EventRights.Applications,
        TicketAction.ViewApplications => EventRights.Tickets | EventRights.Applications,
        TicketAction.Confirm or TicketAction.Cancel => EventRights.Tickets,
        TicketAction.ManageApplications => EventRights.Applications,
        TicketAction.MarkPaid => EventRights.Payments,
        TicketAction.CheckIn => EventRights.CheckIn,
        _ => EventRights.Admin,
    };

    public async Task<bool> CanSeeAccessCodeAsync(ClaimsPrincipal user, Guid eventId, CancellationToken ct = default)
    {
        if (IsAdmin(user)) return true;
        var roles = await LoadRolesAsync(user, ct);
        if (roles.Global.Any(r => r.CanSeeAccessCode)) return true;
        return roles.All.Any(r => r.CanSeeAccessCode) && await EventRightsAsync(user, eventId, ct) != EventRights.None;
    }

    public async Task<List<string>> EventOwnerRolesAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
        (await LoadRolesAsync(user, ct)).All
            .Where(r => r.EventScope == EventScopes.Role && r.CanCreateEvents)
            .Select(r => r.RoleName).Order().ToList();

    public async Task<bool> HasTicketPermissionAsync(ClaimsPrincipal user, Guid categoryId, TicketAction action, CancellationToken ct = default)
    {
        if (IsAdmin(user)) return true;

        // Eingeschränkte Rollen zählen hier nicht, für sie gilt nur die Freigabeliste der Veranstaltung (unten)
        var loaded = await LoadRolesAsync(user, ct);
        var roles = loaded.GlobalNames;

        foreach (var rc in loaded.Global)
        {
            if (action is TicketAction.View or TicketAction.ViewApplications && (rc.CanViewAll || rc.CanManageAllRegistrations)) return true;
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
            if (action is TicketAction.View or TicketAction.ViewApplications && tp.CanView) return true;
            if (action == TicketAction.Confirm && tp.CanConfirm) return true;
            if (action == TicketAction.Cancel && tp.CanCancel) return true;
            if (action == TicketAction.ManageApplications && tp.CanManageApplications) return true;
            if (action == TicketAction.MarkPaid && tp.CanMarkPaid) return true;
            if (action == TicketAction.CheckIn && tp.CanCheckIn) return true;
        }

        var shared = await AllEventRightsAsync(user, ct);
        if (shared.Count == 0) return false;
        var eventId = await db.EventParticipantCategories.Where(c => c.Id == categoryId).Select(c => c.EventId).FirstOrDefaultAsync(ct);
        return (shared.GetValueOrDefault(eventId) & RightsFor(action)) != 0;
    }

    public async Task<bool> HasModuleAsync(ClaimsPrincipal user, ModulePermission module, CancellationToken ct = default)
    {
        // Orga-Bereich nur, wenn das Addon aktiviert ist (Einstellungen → Addons) — gilt auch für Admin
        if (module is ModulePermission.Orga or ModulePermission.OrgaFinance
            && !await featureFlags.IsEnabledAsync(FeatureFlagService.OrgaAreaKey, ct)) return false;
        if (IsAdmin(user)) return true;

        // Rechte, die Veranstaltungen betreffen, gelten nur mit Rollen für alle Veranstaltungen. Dazu zählt auch der Orga-Bereich,
        // er fasst Daten aus allen Veranstaltungen zusammen. Die übrigen Rechte gelten unabhängig von der Zuständigkeit.
        var roles = await LoadRolesAsync(user, ct);
        if (module == ModulePermission.CreateEvents)
            return roles.Global.Any(r => r.CanEditEvents) || roles.All.Any(r => r.CanCreateEvents);
        var roleConfigs = RoleClaims.IsIndependentOfEvents(module) ? roles.All : roles.Global;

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
                CanUseCheckInApp: true, CanResolveCheckInConflicts: true, CanManageCheckInDevice: true, CanManageInfomails: true, CanSeeAccessCode: true, CanSeeDashboard: true,
                CanCreateEvents: true, GlobalRoles: RoleClaims.All(user), EventAccess: [], EventOwnerRoles: await EventOwnerRolesAsync(user, ct));
        }

        var loaded = await LoadRolesAsync(user, ct);
        var roles = loaded.GlobalNames;
        var roleConfigs = loaded.Global;
        var shared = await AllEventRightsAsync(user, ct);

        var canViewAll = roleConfigs.Any(r => r.CanViewAll || r.CanManageAllRegistrations);
        var canManageAllRegistrations = roleConfigs.Any(r => r.CanManageAllRegistrations);
        var canManageAllApplications = roleConfigs.Any(r => r.CanManageAllApplications);
        var canManageAllPayments = roleConfigs.Any(r => r.CanManageAllPayments);
        var canManageDistribution = roleConfigs.Any(r => r.CanManageDistribution);
        var canEditLocations = loaded.All.Any(r => r.CanEditLocations);
        var canEditEvents = roleConfigs.Any(r => r.CanEditEvents);
        var canEditPaymentRecipients = loaded.All.Any(r => r.CanEditPaymentRecipients);
        var canEditPages = loaded.All.Any(r => r.CanEditPages);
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

        // Freigegebene Veranstaltungen: ihre Ticketarten ergänzen
        var sharedIds = shared.Keys.ToList();
        if (sharedIds.Count > 0)
        {
            var categories = await db.EventParticipantCategories.Where(c => sharedIds.Contains(c.EventId))
                .Select(c => new { c.Id, c.EventId }).ToListAsync(ct);
            foreach (var category in categories)
            {
                bool Has(TicketAction action) => (shared[category.EventId] & RightsFor(action)) != 0;
                var index = ticketPermsList.FindIndex(p => p.CategoryId == category.Id);
                var current = index >= 0 ? ticketPermsList[index] : new CategoryPermDto(category.Id, false, false, false, false, false);
                var merged = new CategoryPermDto(category.Id,
                    current.CanView || Has(TicketAction.View),
                    current.CanConfirm || Has(TicketAction.Confirm),
                    current.CanManageApplications || Has(TicketAction.ManageApplications),
                    current.CanMarkPaid || Has(TicketAction.MarkPaid),
                    current.CanCancel || Has(TicketAction.Cancel),
                    current.CanCheckIn || Has(TicketAction.CheckIn));
                if (index >= 0) ticketPermsList[index] = merged;
                else ticketPermsList.Add(merged);
            }
        }
        var eventAccess = (await db.Events.Where(e => sharedIds.Contains(e.Id)).Select(e => new { e.Id, e.Slug }).ToListAsync(ct))
            .Select(e => new EventAccessDto(e.Id, e.Slug, shared[e.Id])).ToList();
        var canCreateEvents = canEditEvents || roles.Contains("Editor") || loaded.All.Any(r => r.CanCreateEvents);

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
            CanManageInfomails: loaded.All.Any(r => r.CanManageInfomails),
            CanSeeAccessCode: roleConfigs.Any(r => r.CanSeeAccessCode),
            CanSeeDashboard: loaded.All.Any(r => r.CanSeeDashboard),
            CanCreateEvents: canCreateEvents, GlobalRoles: roles, EventAccess: eventAccess,
            EventOwnerRoles: await EventOwnerRolesAsync(user, ct));
    }
}
