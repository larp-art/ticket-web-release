using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using LarpArt.Api.Authorization;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Eventmanager: Rollen mit eingeschränkter Zuständigkeit und Freigabelisten je Veranstaltung. Geprüft wird vor allem,
/// dass niemand an fremde Veranstaltungen kommt.</summary>
public class EventAccessTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options);

    // Neuer Dienst je Aufruf, wie je Anfrage (er merkt sich die Freigaben)
    private PermissionService Permissions => new(db, Substitute.For<IFeatureFlagService>());

    private static ClaimsPrincipal User(Guid? id = null, params string[] roles) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, (id ?? Guid.NewGuid()).ToString()), .. roles.Select(r => new Claim(ClaimTypes.Role, r))], "test"));

    private (Event Event, EventParticipantCategory Category, Registration Registration) AddEvent(string slug)
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = slug, Slug = slug, StartDate = DateTime.UtcNow.AddDays(10), EndDate = DateTime.UtcNow.AddDays(12) };
        var category = new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Spieler" };
        var reg = new Registration { Id = Guid.NewGuid(), EventId = ev.Id, ParticipantCategoryId = category.Id, FirstName = slug, LastName = "X", Email = $"{slug}@example.com" };
        db.AddRange(ev, category, reg);
        db.SaveChanges();
        return (ev, category, reg);
    }

    private EventAccess Share(Event ev, EventRights rights, Guid? userId = null, string? role = null)
    {
        var entry = new EventAccess { EventId = ev.Id, UserId = userId, RoleName = role, Rights = rights };
        db.Add(entry);
        db.SaveChanges();
        return entry;
    }

    private RoleConfig AddRole(string name, string scope, Action<RoleConfig>? configure = null)
    {
        var role = new RoleConfig { RoleName = name, EventScope = scope };
        configure?.Invoke(role);
        db.Add(role);
        db.SaveChanges();
        return role;
    }

    private static T WithUser<T>(T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private static JsonElement Body(IActionResult result) => JsonSerializer.SerializeToElement(((ObjectResult)result).Value,
        new JsonSerializerOptions(JsonSerializerDefaults.Web));

    // ── Eingeschränkte eingebaute Rollen ────────────────────────────────────

    [Theory]
    [InlineData(EventScopes.All, true)]
    [InlineData(EventScopes.Role, false)]
    [InlineData(EventScopes.Own, false)]
    public async Task Restricted_built_in_roles_fail_every_fixed_role_check(string scope, bool remains)
    {
        AddRole("Registrar", scope);
        var transformation = new RestrictedRolesTransformation(db);
        var user = await transformation.TransformAsync(await transformation.TransformAsync(User(null, "Registrar", "Kassenwart")));

        Assert.Equal(remains, user.IsInRole("Registrar"));
        Assert.True(user.IsInRole("Kassenwart"));
        Assert.Equal(["Kassenwart", "Registrar"], RoleClaims.All(user).Order());
        Assert.Equal(1, user.Claims.Count(c => c.Value == "Registrar"));
    }

    [Fact]
    public async Task Admin_cannot_be_restricted()
    {
        AddRole("Admin", EventScopes.Own);
        Assert.True((await new RestrictedRolesTransformation(db).TransformAsync(User(null, "Admin"))).IsInRole("Admin"));
        var roles = new RolesController(db, null!, null!);
        db.RoleConfigs.Single().EventScope = EventScopes.All;
        Assert.IsType<BadRequestObjectResult>(await roles.Update("Admin", new UpdateRoleRequest(null, null, null, null, null, null, null, null, null, null,
            EventScope: EventScopes.Own), default));
        Assert.Equal(EventScopes.All, db.RoleConfigs.Single().EventScope);
    }

    [Fact]
    public void Every_seeded_role_except_Admin_is_known_as_built_in()
    {
        // Alle Rollen, die irgendwo fest im Code geprüft werden, müssen sich auch einschränken lassen
        var used = Actions().SelectMany(a => a.Authorize)
            .SelectMany(a => $"{a.Roles},{(a as EventAccessAttribute)?.GlobalRoles}".Split(','))
            .Select(r => r.Trim()).Where(r => r.Length > 0 && r != "Admin").Distinct();
        Assert.All(used, r => Assert.Contains(r, RoleClaims.BuiltIn));
    }

    // ── Rechte ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Restricted_role_only_counts_through_the_access_list()
    {
        var (own, ownCategory, _) = AddEvent("eigenes");
        var (_, otherCategory, _) = AddEvent("fremdes");
        AddRole("Team", EventScopes.Role, r =>
        {
            r.CanViewAll = r.CanManageAllRegistrations = r.CanManageAllPayments = r.CanManageAllApplications = r.CanCheckInAll = true;
            r.CanEditEvents = r.CanManageDistribution = r.CanUseCheckInApp = r.CanResolveCheckInConflicts = r.CanAccessOrga = r.CanSeeAccessCode = true;
            r.CanEditPages = true;
        });
        db.Add(new TicketTypePermission { CategoryId = otherCategory.Id, RoleName = "Team", CanDoAll = true });
        Share(own, EventRights.Payments, role: "Team");
        var user = User(null, "Team");

        foreach (var action in Enum.GetValues<TicketAction>())
            Assert.False(await Permissions.HasTicketPermissionAsync(user, otherCategory.Id, action), action.ToString());
        Assert.True(await Permissions.HasTicketPermissionAsync(user, ownCategory.Id, TicketAction.MarkPaid));
        Assert.True(await Permissions.HasTicketPermissionAsync(user, ownCategory.Id, TicketAction.View));
        Assert.False(await Permissions.HasTicketPermissionAsync(user, ownCategory.Id, TicketAction.Confirm));
        Assert.False(await Permissions.HasTicketPermissionAsync(user, ownCategory.Id, TicketAction.ViewApplications));

        foreach (var module in new[] { ModulePermission.Events, ModulePermission.Distribution, ModulePermission.Applications, ModulePermission.Payments,
                     ModulePermission.CheckInApp, ModulePermission.CheckInConflicts, ModulePermission.AccessCode, ModulePermission.Orga })
            Assert.False(await Permissions.HasModuleAsync(user, module), module.ToString());
        Assert.True(await Permissions.HasModuleAsync(user, ModulePermission.Pages));

        var dto = await Permissions.GetPermissionsAsync(user);
        Assert.False(dto.CanViewAll || dto.CanManageAllRegistrations || dto.CanEditEvents || dto.CanSeeAccessCode || dto.CanUseCheckInApp);
        Assert.Equal([], dto.GlobalRoles!);
        Assert.Equal(ownCategory.Id, Assert.Single(dto.TicketPermissions).CategoryId);
        Assert.Equal(new EventAccessDto(own.Id, "eigenes", EventRights.Payments | EventRights.View), Assert.Single(dto.EventAccess!));
    }

    [Fact]
    public async Task Each_role_keeps_its_own_scope()
    {
        var (own, ownCategory, _) = AddEvent("eigenes");
        var (other, otherCategory, _) = AddEvent("fremdes");
        AddRole("Beobachter", EventScopes.All, r => r.CanViewAll = true);
        AddRole("Orga", EventScopes.Own, r => r.CanManageAllRegistrations = r.CanSeeAccessCode = true);
        var id = Guid.NewGuid();
        Share(own, EventRights.Tickets, id);
        var user = User(id, "Beobachter", "Orga");

        Assert.True(await Permissions.HasTicketPermissionAsync(user, otherCategory.Id, TicketAction.View));
        Assert.False(await Permissions.HasTicketPermissionAsync(user, otherCategory.Id, TicketAction.Cancel));
        Assert.True(await Permissions.HasTicketPermissionAsync(user, ownCategory.Id, TicketAction.Cancel));
        Assert.True(await Permissions.CanSeeAccessCodeAsync(user, own.Id));
        Assert.False(await Permissions.CanSeeAccessCodeAsync(user, other.Id));
    }

    [Fact]
    public async Task Existing_roles_without_changes_keep_working_everywhere()
    {
        var (_, category, _) = AddEvent("con");
        AddRole("Registrar", EventScopes.All, r => r.CanManageAllRegistrations = true);
        db.Add(new TicketTypePermission { CategoryId = category.Id, RoleName = "Ohne Einstellungen", CanMarkPaid = true });
        db.SaveChanges();

        Assert.True(await Permissions.HasTicketPermissionAsync(User(null, "Registrar"), category.Id, TicketAction.Confirm));
        Assert.True(await Permissions.HasTicketPermissionAsync(User(null, "Ohne Einstellungen"), category.Id, TicketAction.MarkPaid));
        Assert.False(await Permissions.HasTicketPermissionAsync(User(null, "Ohne Einstellungen"), category.Id, TicketAction.Cancel));
    }

    [Fact]
    public async Task Person_without_any_role_gets_exactly_the_shared_rights()
    {
        var (ev, category, _) = AddEvent("con");
        var id = Guid.NewGuid();
        var entry = Share(ev, EventRights.CheckIn, id);

        Assert.Equal(EventRights.CheckIn | EventRights.View, await Permissions.EventRightsAsync(User(id), ev.Id));
        Assert.True(await Permissions.HasTicketPermissionAsync(User(id), category.Id, TicketAction.CheckIn));
        Assert.False(await Permissions.HasTicketPermissionAsync(User(id), category.Id, TicketAction.View));
        Assert.False(await Permissions.HasModuleAsync(User(id), ModulePermission.CreateEvents));
        Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(User(), ev.Id));
        Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(new ClaimsPrincipal(new ClaimsIdentity()), ev.Id));

        // Entziehen wirkt sofort
        db.Remove(entry);
        db.SaveChanges();
        Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(User(id), ev.Id));
    }

    [Fact]
    public void Event_admin_has_every_right_and_unknown_bits_are_ignored()
    {
        Assert.Equal(EventRights.All, EventAccess.Effective(EventRights.Admin));
        Assert.Equal(EventRights.View, EventAccess.Effective((EventRights)4096));
        Assert.Equal(EventRights.All, Enum.GetValues<EventRights>().Where(r => r != EventRights.All).Aggregate((a, b) => a | b));
    }

    // ── Prüfung der Endpunkte ───────────────────────────────────────────────

    private async Task<bool> AllowedAsync(ClaimsPrincipal user, EventAccessAttribute requirement, string? slug = null, Guid? id = null, bool policy = false)
    {
        var http = new DefaultHttpContext { User = user };
        if (slug != null) http.Request.RouteValues["slug"] = slug;
        if (id != null) http.Request.RouteValues["id"] = id.ToString();
        var auth = Substitute.For<IAuthorizationService>();
        auth.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(policy ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        var services = new ServiceCollection().AddSingleton(auth).BuildServiceProvider();
        var context = new AuthorizationHandlerContext([requirement], await new RestrictedRolesTransformation(db).TransformAsync(user), http);
        await new EventAccessHandler(Permissions, db, services).HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task Infomail_access_is_enough_to_send_but_not_to_edit()
    {
        var (own, _, _) = AddEvent("eigenes");
        AddEvent("fremdes");
        var (id, viewer) = (Guid.NewGuid(), Guid.NewGuid());
        Share(own, EventRights.View | EventRights.Infomails, id);
        Share(own, EventRights.View, viewer);
        EventAccessAttribute? Requirement(string action) => typeof(InfomailController).GetMethod(action)!.GetCustomAttribute<EventAccessAttribute>();

        foreach (var action in new[] { nameof(InfomailController.BroadcastInfomail), nameof(InfomailController.GetInfomailPreview) })
        {
            Assert.True(await AllowedAsync(User(id), Requirement(action)!, "eigenes"));
            Assert.False(await AllowedAsync(User(id), Requirement(action)!, "fremdes"));
            Assert.False(await AllowedAsync(User(viewer), Requirement(action)!, "eigenes"));
        }
        // Speichern und Testmail bleiben beim Recht aus der Rollen-Matrix
        Assert.Null(Requirement(nameof(InfomailController.SaveEditor)));
        Assert.Null(Requirement(nameof(InfomailController.SendTestMail)));
    }

    [Fact]
    public async Task Infomail_preview_for_selected_people_shows_what_they_would_get()
    {
        var (own, _, reg) = AddEvent("eigenes");
        var (_, _, foreign) = AddEvent("fremdes");
        var id = Guid.NewGuid();
        Share(own, EventRights.View | EventRights.Infomails, id);
        var item = new InfomailItem { Category = new InfomailCategory { Name = "Eigene" }, DefaultContent = "<p>Hallo {{vorname}}</p>" };
        var template = new InfomailTemplate { Name = "Anreise für {{vorname}}", AssignedTicketTypes = "NSC" };
        template.Parts.Add(new InfomailTemplatePart { SelectedItemIds = item.Id.ToString() });
        db.AddRange(item, template);
        await db.SaveChangesAsync();
        InfomailController Controller() => WithUser(new InfomailController(db, Substitute.For<IEmailOutboxService>(),
            Substitute.For<IConfiguration>(), Permissions, new LarpArt.Api.Telemetry.TelemetryRecorder(TimeProvider.System)), User(id));

        var usual = Body(await Controller().GetInfomailPreview("eigenes", reg.Id, template.Id, default));
        Assert.DoesNotContain("Hallo", usual.GetProperty("html").GetString());
        var selected = Body(await Controller().GetInfomailPreview("eigenes", reg.Id, template.Id, default, ignoreAudience: true));
        Assert.Contains("Hallo eigenes", selected.GetProperty("html").GetString());
        Assert.Equal("Anreise für eigenes", selected.GetProperty("subject").GetString());

        // Personen anderer Veranstaltungen bleiben zu, auch über die eigene Adresse
        Assert.IsType<NotFoundResult>(await Controller().GetInfomailPreview("eigenes", foreign.Id, template.Id, default, ignoreAudience: true));
        Assert.IsType<ForbidResult>(await Controller().GetInfomailPreview("fremdes", foreign.Id, template.Id, default, ignoreAudience: true));
    }

    [Fact]
    public async Task Only_the_shared_event_with_the_right_is_open()
    {
        var (own, _, _) = AddEvent("eigenes");
        var (other, _, _) = AddEvent("fremdes");
        var id = Guid.NewGuid();
        Share(own, EventRights.Tickets, id);
        var bySlug = new EventAccessAttribute(EventRights.Tickets | EventRights.Payments);
        var byId = new EventAccessAttribute(EventRights.Tickets) { Route = EventRoute.Id };

        Assert.True(await AllowedAsync(User(id), bySlug, "eigenes"));
        Assert.False(await AllowedAsync(User(id), bySlug, "fremdes"));
        Assert.False(await AllowedAsync(User(id), bySlug, "gibtesnicht"));
        Assert.False(await AllowedAsync(User(id), bySlug));
        Assert.False(await AllowedAsync(User(id), new EventAccessAttribute(EventRights.Payments), "eigenes"));
        Assert.False(await AllowedAsync(User(), bySlug, "eigenes"));
        Assert.True(await AllowedAsync(User(id), byId, id: own.Id));
        Assert.False(await AllowedAsync(User(id), byId, id: other.Id));
        // Bei Route = Id zählt nur die Id, ein zusätzlicher slug öffnet nichts
        Assert.False(await AllowedAsync(User(id), byId, "eigenes", other.Id));
        Assert.True(await AllowedAsync(User(id), new EventAccessAttribute(EventRights.Tickets) { Route = EventRoute.Any }));
        Assert.False(await AllowedAsync(User(id), new EventAccessAttribute(EventRights.Edit) { Route = EventRoute.Any }));
        Assert.False(await AllowedAsync(new ClaimsPrincipal(new ClaimsIdentity()), bySlug, "eigenes", policy: true));
    }

    [Fact]
    public async Task Global_roles_and_policies_open_every_event_unless_restricted()
    {
        AddEvent("con");
        var requirement = new EventAccessAttribute(EventRights.Tickets) { GlobalRoles = "Admin, Registrar" };
        Assert.True(await AllowedAsync(User(null, "Registrar"), requirement, "con"));
        Assert.True(await AllowedAsync(User(null, "Admin"), new EventAccessAttribute(EventRights.Admin), "con"));
        Assert.False(await AllowedAsync(User(null, "Observer"), requirement, "con"));
        Assert.True(await AllowedAsync(User(), new EventAccessAttribute(EventRights.Tickets) { GlobalPolicy = "X" }, "con", policy: true));
        Assert.False(await AllowedAsync(User(), new EventAccessAttribute(EventRights.Tickets) { GlobalPolicy = "X" }, "con"));
        Assert.False(await AllowedAsync(User(), new EventAccessAttribute(EventRights.Tickets), "con", policy: true));

        AddRole("Registrar", EventScopes.Own);
        Assert.False(await AllowedAsync(User(null, "Registrar"), requirement, "con"));
    }

    private static IEnumerable<(string Name, List<string> Routes, List<AuthorizeAttribute> Authorize)> Actions() =>
        from type in typeof(EventsController).Assembly.GetTypes()
        where typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        let http = method.GetCustomAttributes<HttpMethodAttribute>().ToList()
        where http.Count > 0 && method.GetCustomAttribute<AllowAnonymousAttribute>() == null
        let prefix = type.GetCustomAttribute<RouteAttribute>()?.Template
        select ($"{type.Name}.{method.Name}",
            http.Select(h => h.Template?.StartsWith('~') == true ? h.Template : $"{prefix}/{h.Template}").ToList(),
            type.GetCustomAttributes<AuthorizeAttribute>().Concat(method.GetCustomAttributes<AuthorizeAttribute>()).ToList());

    /// <summary>Diese Aktionen verlangen nur eine Anmeldung. Alle prüfen selbst weiter oder betreffen nur das eigene Konto. Neue
    /// Aktionen brauchen [EventAccess], Rollen oder eine Policy, oder nach genauer Prüfung einen Eintrag hier.</summary>
    private static readonly string[] OnlyAuthenticated =
    [
        // je Ticketart über HasTicketPermissionAsync (berücksichtigt Zuständigkeit und Freigabeliste)
        "RegistrationsController.UpdateStatus", "RegistrationsController.UpdatePaidAmount", "RegistrationsController.RecordPayment",
        "RegistrationsController.ApplyLateFee", "RegistrationsController.RemoveLateFee", "RegistrationsController.ApplyOverdueLateFees",
        "RegistrationsController.Invalidate", "CharacterApplicationsController.Review", "CharacterApplicationsController.SetAdmission", "PaymentsController.Open", "PaymentsController.Operation",
        "InvoicesController.Invoice", "InvoicesController.Receipt",
        // nur Einstellungen oder eigene Daten
        "InvoicesController.Flags", "PermissionsController.GetMyPermissions", "AddonDockController.GetDock", "SettingsController.GetAutoLogoff",
        // verrät nur, ob die Online-Zahlung eingeschaltet ist (das sehen Teilnehmer an ihrer Buchung ohnehin)
        "StripeSettingsController.Available",
        "AuthController.Me", "AuthController.UpdateMe", "AuthController.ChangePassword", "AuthController.SetLanguage",
    ];

    [Fact]
    public void No_action_is_open_to_every_account_by_accident()
    {
        var open = Actions()
            .Where(a => a.Authorize.Count > 0 && a.Authorize.All(x => x is not EventAccessAttribute && x.Roles == null && x.Policy == null))
            .Select(a => a.Name).Where(n => !n.StartsWith("TwoFactorController.")).Distinct().Order().ToList();
        Assert.Equal(OnlyAuthenticated.Order(), open);
    }

    /// <summary>Diese Aktionen sind ohne Anmeldung erreichbar, obwohl ihr Controller sonst Freigaben prüft.</summary>
    private static readonly string[] Public =
    [
        "EventsController.GetPublished", "EventsController.GetCalendar", "EventsController.GetRssFeed", "EventsController.GetBySlug", "EventsController.SlugById",
        "EventsController.CheckInvitation", "EventsController.CheckDiscountCode", "RegistrationsController.Register",
        "CharacterApplicationsController.Submit", "CharacterApplicationsController.Withdraw", "CharacterTypeOptionsController.GetVisible",
        // Einstellungen, die die öffentliche Website braucht
        "SettingsController.GetSiteUrl", "SettingsController.GetMaintenanceMode", "SettingsController.GetSocialLinks",
        "SettingsController.GetAnalytics", "SettingsController.GetBranding", "SettingsController.GetMapSettings",
        "SettingsController.GetFeatureFlags",
        // Für den internen nginx: erlaubte Einbetter, stehen ohnehin im Antwort-Header jeder Seite
        "SettingsController.GetFrameAncestors",
    ];

    [Fact]
    public void No_action_next_to_protected_ones_is_public_by_accident()
    {
        var actions = Actions().ToList();
        var guarded = actions.Where(a => a.Authorize.OfType<EventAccessAttribute>().Any()).Select(a => a.Name.Split('.')[0]).ToHashSet();
        Assert.Equal(Public.Order(), actions.Where(a => a.Authorize.Count == 0 && guarded.Contains(a.Name.Split('.')[0])).Select(a => a.Name).Distinct().Order());
    }

    [Fact]
    public void EventAccess_matches_the_route_of_the_action()
    {
        foreach (var (name, routes, authorize) in Actions())
            foreach (var access in authorize.OfType<EventAccessAttribute>())
                foreach (var route in routes)
                {
                    if (access.Route == EventRoute.Slug) Assert.True(route.Contains("{slug}"), name);
                    // Nur bei Veranstaltungen ist {id} die Veranstaltung, sonst z. B. eine Anmeldung
                    if (access.Route == EventRoute.Id) Assert.True(route.Contains("admin/events/{id:guid}") || name == "EventsController.Update", name);
                }
    }

    [Fact]
    public async Task Registration_of_another_event_is_not_found()
    {
        var (_, _, own) = AddEvent("eigenes");
        var (_, _, other) = AddEvent("fremdes");

        async Task<bool> PassesAsync(string slug, object id)
        {
            var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(db).BuildServiceProvider() };
            var route = new RouteData();
            route.Values["slug"] = slug;
            route.Values["id"] = id;
            var executing = new ActionExecutingContext(new ActionContext(http, route, new ActionDescriptor()), [], new Dictionary<string, object?>(), new object());
            var passed = false;
            await new RegistrationInEventAttribute().OnActionExecutionAsync(executing, () =>
            {
                passed = true;
                return Task.FromResult(new ActionExecutedContext(executing, [], new object()));
            });
            Assert.Equal(passed, executing.Result == null);
            return passed;
        }

        Assert.True(await PassesAsync("eigenes", own.Id.ToString()));
        Assert.False(await PassesAsync("eigenes", other.Id.ToString()));
        Assert.False(await PassesAsync("eigenes", Guid.NewGuid().ToString()));
        Assert.False(await PassesAsync("eigenes", "kein-guid"));
        Assert.NotNull(typeof(RegistrationsController).GetCustomAttribute<RegistrationInEventAttribute>());
        Assert.NotNull(typeof(CheckInController).GetCustomAttribute<RegistrationInEventAttribute>());
    }

    // ── Anlegen ─────────────────────────────────────────────────────────────

    private EventsController Events(ClaimsPrincipal user) => WithUser(new EventsController(db, Substitute.For<IEmailOutboxService>(),
        Substitute.For<IEmailTemplateService>(), Substitute.For<IConfiguration>(), Permissions), user);

    private static CreateEventRequest New(string title, string? ownerRole = null) =>
        new(title, null, DateTime.UtcNow.AddDays(5), DateTime.UtcNow.AddDays(6), false, null, ownerRole);

    [Fact]
    public async Task Creator_becomes_event_admin_and_the_only_role_gets_access()
    {
        AddRole("Orga Nord", EventScopes.Role, r => r.CanCreateEvents = true);
        var id = Guid.NewGuid();
        Assert.IsType<CreatedAtActionResult>(await Events(User(id, "Orga Nord")).Create(New("Con"), default));

        var ev = await db.Events.SingleAsync();
        Assert.Equal(id, ev.CreatedByUserId);
        Assert.Equal(EventRights.All, await Permissions.EventRightsAsync(User(id), ev.Id));
        // Die Rolle verwaltet mit, darf aber nicht weitergeben
        Assert.Equal(EventRights.All & ~EventRights.Admin, await Permissions.EventRightsAsync(User(null, "Orga Nord"), ev.Id));
        Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(User(null, "Orga Süd"), ev.Id));
    }

    [Fact]
    public async Task With_several_roles_nothing_is_shared_unless_chosen()
    {
        AddRole("Nord", EventScopes.Role, r => r.CanCreateEvents = true);
        AddRole("Süd", EventScopes.Role, r => r.CanCreateEvents = true);
        AddRole("Privat", EventScopes.Own, r => r.CanCreateEvents = true);
        var user = User(null, "Nord", "Süd", "Privat");

        await Events(user).Create(New("Eins"), default);
        Assert.DoesNotContain(db.EventAccesses, a => a.RoleName != null);
        await Events(user).Create(New("Zwei", "Süd"), default);
        Assert.Equal("Süd", Assert.Single(db.EventAccesses, a => a.RoleName != null).RoleName);
        foreach (var foreign in new[] { "Privat", "Admin", "West" })
            Assert.IsType<BadRequestObjectResult>(await Events(user).Create(New("Drei " + foreign, foreign), default));
        Assert.Equal(2, db.Events.Count());

        // Mit nur einer Rolle lässt sich "nur ich" wählen
        await Events(User(null, "Nord")).Create(New("Vier", ""), default);
        Assert.Single(db.EventAccesses, a => a.RoleName != null);
    }

    [Fact]
    public async Task Duplicate_starts_with_a_fresh_access_list()
    {
        AddRole("Nord", EventScopes.Role, r => r.CanCreateEvents = true);
        AddRole("Süd", EventScopes.Role, r => r.CanCreateEvents = true);
        var (source, _, _) = AddEvent("con");
        source.PaymentRecipientId = Guid.NewGuid();
        Share(source, EventRights.All, Guid.NewGuid());
        Share(source, EventRights.Tickets, role: "Süd");
        Share(source, EventRights.Tickets, role: "Fremde");
        var id = Guid.NewGuid();

        Assert.IsType<OkObjectResult>(await Events(User(id, "Nord", "Süd")).Duplicate(source.Id, default));
        var copy = await db.Events.SingleAsync(e => e.Id != source.Id);
        Assert.Equal(id, copy.CreatedByUserId);
        Assert.Equal(source.PaymentRecipientId, copy.PaymentRecipientId);
        var entries = await db.EventAccesses.Where(a => a.EventId == copy.Id).ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, a => a.UserId == id && a.Rights == EventRights.All);
        Assert.Contains(entries, a => a.RoleName == "Süd");
    }

    [Fact]
    public async Task Event_lists_only_contain_shared_events()
    {
        var (own, _, _) = AddEvent("eigenes");
        AddEvent("fremdes");
        var id = Guid.NewGuid();
        Share(own, EventRights.View, id);

        Assert.Equal("eigenes", Assert.Single(Body(await Events(User(id)).GetAllAdmin(default)).EnumerateArray()).GetProperty("slug").GetString());
        Assert.Equal(2, Body(await Events(User(null, "Observer")).GetAllAdmin(default)).GetArrayLength());

        var dashboard = Body(await WithUser(new DashboardController(db, Permissions), User(id)).Get(default));
        Assert.Equal("eigenes", Assert.Single(dashboard.GetProperty("utilization").EnumerateArray()).GetProperty("slug").GetString());
        Assert.Equal(1, dashboard.GetProperty("activity").EnumerateArray().Sum(d => d.GetProperty("registrations").GetInt32()));
        var tickets = Body(await WithUser(new TicketAdminController(db, Permissions), User(id)).GetEventsWithCounts(default));
        Assert.Equal("eigenes", Assert.Single(tickets.EnumerateArray()).GetProperty("slug").GetString());
    }

    [Fact]
    public async Task View_only_hides_invitations_and_discount_codes()
    {
        var (ev, _, _) = AddEvent("con");
        db.AddRange(new EventInvitation { Id = Guid.NewGuid(), EventId = ev.Id, Email = "gast@example.com" },
            new EventDiscountOption { Id = Guid.NewGuid(), EventId = ev.Id, Label = "Früh", Code = "GEHEIM" });
        var (viewer, editor) = (Guid.NewGuid(), Guid.NewGuid());
        Share(ev, EventRights.View, viewer);
        Share(ev, EventRights.Edit, editor);

        async Task<string> LoadAsync(ClaimsPrincipal user, bool editEvents = false)
        {
            db.ChangeTracker.Clear();
            var auth = Substitute.For<IAuthorizationService>();
            auth.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
                .Returns(editEvents ? AuthorizationResult.Success() : AuthorizationResult.Failed());
            return JsonSerializer.Serialize(((OkObjectResult)await Events(user).GetDetailAdmin(ev.Id, auth, default)).Value,
                new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles });
        }

        var limited = await LoadAsync(User(viewer));
        Assert.DoesNotContain("gast@example.com", limited);
        Assert.DoesNotContain("GEHEIM", limited);
        foreach (var full in new[] { await LoadAsync(User(editor)), await LoadAsync(User(null, "Observer")), await LoadAsync(User(viewer), editEvents: true) })
        {
            Assert.Contains("gast@example.com", full);
            Assert.Contains("GEHEIM", full);
        }
        Assert.Equal("GEHEIM", db.EventDiscountOptions.AsNoTracking().Single().Code);
    }

    // ── Zielkonten ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Payment_accounts_need_their_own_right(bool allowed)
    {
        AddRole("Kasse", EventScopes.Own, r => r.CanEditPaymentRecipients = true);
        var (ev, category, _) = AddEvent("con");
        var (account, payPal, evil) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        (ev.PaymentRecipientId, ev.PayPalRecipientId, ev.AllowPayPal) = (account, payPal, true);
        (category.PaymentRecipientId, category.PayPalRecipientId) = (account, payPal);
        ev.ModuleConfigJson = "{\"perCategoryPaymentRecipients\":true,\"notices\":true}";
        db.SaveChanges();

        // Alles auf ein anderes Konto umgebogen, dazu die Schalter, mit denen das gesetzte Konto nicht mehr gälte
        var request = JsonSerializer.Deserialize<UpdateEventDetailRequest>(JsonSerializer.Serialize(new
        {
            title = "Con", slug = "con", startDate = ev.StartDate, endDate = ev.EndDate,
            moduleConfigJson = "{\"paymentRecipients\":false,\"perCategoryPaymentRecipients\":false,\"notices\":false}",
            paymentRecipientId = evil, payPalRecipientId = evil, allowBankTransfer = true, allowPayPal = true,
            participantCategories = new object[]
            {
                new { id = category.Id, name = "Spieler", paymentRecipientId = evil, payPalRecipientId = evil },
                new { name = "Neu", paymentRecipientId = evil, payPalRecipientId = evil },
            },
            additionalBookings = Array.Empty<object>(),
        }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var user = allowed ? User(null, "Kasse") : User();
        Assert.IsType<OkObjectResult>(await Events(user).UpdateDetail(ev.Id, request, default));

        db.ChangeTracker.Clear();
        ev = await db.Events.Include(e => e.ParticipantCategories).SingleAsync();
        var (old, added) = (ev.ParticipantCategories.Single(c => c.Id == category.Id), ev.ParticipantCategories.Single(c => c.Id != category.Id));
        Assert.Equal(allowed ? (evil, evil) : (account, payPal), (ev.PaymentRecipientId, ev.PayPalRecipientId));
        Assert.Equal(allowed ? (evil, evil) : (account, payPal), (old.PaymentRecipientId, old.PayPalRecipientId));
        Assert.Equal(allowed ? (evil, evil) : ((Guid?)null, (Guid?)null), (added.PaymentRecipientId, added.PayPalRecipientId));
        Assert.Equal(!allowed, EventModules.PerCategoryRecipientsOn(ev));
        Assert.Equal(!allowed, EventModules.On(ev, EventModules.PaymentRecipients));
        Assert.False(EventModules.On(ev, EventModules.Notices));
    }

    [Fact]
    public async Task Online_payment_switch_is_saved_kept_when_missing_and_copied()
    {
        var (ev, category, _) = AddEvent("con");
        UpdateEventDetailRequest Request(bool? allowStripe) => JsonSerializer.Deserialize<UpdateEventDetailRequest>(JsonSerializer.Serialize(new
        {
            title = "Con", slug = "con", startDate = ev.StartDate, endDate = ev.EndDate, allowBankTransfer = true, allowPayPal = false, allowStripe,
            participantCategories = new object[] { new { id = category.Id, name = "Spieler" } },
            additionalBookings = Array.Empty<object>(),
        }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var admin = User(null, "Admin");

        Assert.IsType<OkObjectResult>(await Events(admin).UpdateDetail(ev.Id, Request(true), default));
        Assert.True(db.Events.AsNoTracking().Single().AllowStripe);
        // Ein Client, der das Feld nicht kennt, schaltet nichts ab
        Assert.IsType<OkObjectResult>(await Events(admin).UpdateDetail(ev.Id, Request(null), default));
        Assert.True(db.Events.AsNoTracking().Single().AllowStripe);

        Assert.IsType<OkObjectResult>(await Events(admin).Duplicate(ev.Id, default));
        Assert.True(db.Events.AsNoTracking().Single(e => e.Id != ev.Id).AllowStripe);

        Assert.IsType<OkObjectResult>(await Events(admin).UpdateDetail(ev.Id, Request(false), default));
        Assert.False(db.Events.AsNoTracking().Single(e => e.Id == ev.Id).AllowStripe);
    }

    // ── Freigabeliste ───────────────────────────────────────────────────────

    private EventAccessController AccessList(ClaimsPrincipal user) =>
        WithUser(new EventAccessController(db, Permissions, null!, null!, Substitute.For<ILogger<EventAccessController>>()), user);

    private ApplicationUser AddUser(string email)
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = email, NormalizedEmail = email.ToUpperInvariant(), FirstName = email, LastName = "Test" };
        db.Add(user);
        db.SaveChanges();
        return user;
    }

    [Fact]
    public async Task Event_admins_cannot_touch_roles_or_the_creator()
    {
        var (ev, _, _) = AddEvent("con");
        var (other, _, _) = AddEvent("fremdes");
        var (creator, second, helper) = (AddUser("ersteller"), AddUser("zweite"), AddUser("hilfe"));
        ev.CreatedByUserId = creator.Id;
        var creatorEntry = Share(ev, EventRights.All, creator.Id);
        var secondEntry = Share(ev, EventRights.Admin, second.Id);
        var helperEntry = Share(ev, EventRights.View, helper.Id);
        var roleEntry = Share(ev, EventRights.View, role: "Team");
        var foreignEntry = Share(other, EventRights.View, helper.Id);
        db.Add(new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Orga") { Id = Guid.NewGuid() });
        db.SaveChanges();
        var eventAdmin = User(second.Id);
        static int? Status(IActionResult r) => (r as ObjectResult)?.StatusCode ?? (r as StatusCodeResult)?.StatusCode;

        // Auch nicht den eigenen Eintrag des Erstellers, sonst könnte er sich selbst aussperren
        foreach (var user in new[] { eventAdmin, User(creator.Id) })
            foreach (var entry in new[] { creatorEntry, roleEntry })
            {
                Assert.Equal(403, Status(await AccessList(user).Update(ev.Id, entry.Id, new UpdateEventAccessRequest(EventRights.View), default)));
                Assert.Equal(403, Status(await AccessList(user).Remove(ev.Id, entry.Id, default)));
            }
        Assert.IsType<ForbidResult>(await AccessList(eventAdmin).AddRole(ev.Id, new AddEventRoleRequest("Orga", EventRights.All), default));
        // Eintrag einer anderen Veranstaltung über die eigene ansprechen
        Assert.IsType<NotFoundResult>(await AccessList(eventAdmin).Remove(ev.Id, foreignEntry.Id, default));
        Assert.Equal(5, db.EventAccesses.Count());

        // Weitergeben darf er, auch Eventadmin
        Assert.IsType<NoContentResult>(await AccessList(eventAdmin).Update(ev.Id, helperEntry.Id, new UpdateEventAccessRequest(EventRights.Admin), default));
        Assert.Equal(EventRights.All, await Permissions.EventRightsAsync(User(helper.Id), ev.Id));
        Assert.IsType<NoContentResult>(await AccessList(User(helper.Id)).Remove(ev.Id, secondEntry.Id, default));
        Assert.IsType<BadRequestObjectResult>(await AccessList(eventAdmin).Update(ev.Id, helperEntry.Id, new UpdateEventAccessRequest(EventRights.None), default));
        Assert.IsType<BadRequestObjectResult>(await AccessList(eventAdmin).Update(ev.Id, helperEntry.Id, new UpdateEventAccessRequest((EventRights)4096), default));

        // Admin darf alles, außer die Rolle Admin eintragen
        var admin = User(null, "Admin");
        Assert.IsType<NoContentResult>(await AccessList(admin).Remove(ev.Id, creatorEntry.Id, default));
        Assert.Equal(201, Status(await AccessList(admin).AddRole(ev.Id, new AddEventRoleRequest("Orga", EventRights.Tickets), default)));
        Assert.IsType<ConflictObjectResult>(await AccessList(admin).AddRole(ev.Id, new AddEventRoleRequest("Orga", EventRights.Tickets), default));
        foreach (var name in new[] { "Admin", "gibtesnicht", null })
            Assert.IsType<BadRequestObjectResult>(await AccessList(admin).AddRole(ev.Id, new AddEventRoleRequest(name, EventRights.View), default));
    }

    [Fact]
    public async Task Access_list_offers_all_accounts_except_admins_and_listed_people_but_roles_only_to_admins()
    {
        var (ev, _, _) = AddEvent("con");
        var (creator, outsider) = (AddUser("ersteller@example.com"), AddUser("fremd@example.com"));
        ev.CreatedByUserId = creator.Id;
        Share(ev, EventRights.All, creator.Id);
        var adminRole = new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Admin") { Id = Guid.NewGuid() };
        db.AddRange(new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Orga") { Id = Guid.NewGuid() }, adminRole,
            new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = AddUser("chef@example.com").Id, RoleId = adminRole.Id });
        // In einer anderen Veranstaltung eingetragen zu sein, ändert hier nichts
        Share(AddEvent("andere").Event, EventRights.All, outsider.Id);
        db.SaveChanges();

        var list = Body(await AccessList(User(creator.Id)).Get(ev.Id, default));
        var offered = Assert.Single(list.GetProperty("availableUsers").EnumerateArray());
        // Nur Kennung, Name und Adresse, sonst nichts aus dem Konto
        Assert.Equal(["email", "id", "name"], offered.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal((outsider.Id, outsider.Email), (offered.GetProperty("id").GetGuid(), offered.GetProperty("email").GetString()));
        Assert.Equal(0, list.GetProperty("availableRoles").GetArrayLength());
        var entry = Assert.Single(list.GetProperty("entries").EnumerateArray());
        Assert.True(entry.GetProperty("isCreator").GetBoolean());
        Assert.False(entry.GetProperty("canChange").GetBoolean());

        var forAdmin = Body(await AccessList(User(null, "Admin")).Get(ev.Id, default));
        Assert.Equal("Orga", Assert.Single(forAdmin.GetProperty("availableRoles").EnumerateArray()).GetString());
        Assert.True(Assert.Single(forAdmin.GetProperty("entries").EnumerateArray()).GetProperty("canChange").GetBoolean());
    }

    [Fact]
    public async Task People_are_added_with_a_role_for_this_event_only()
    {
        var (ev, _, _) = AddEvent("con");
        var (other, _, _) = AddEvent("andere");
        var (eventAdmin, person, chef) = (AddUser("leitung"), AddUser("person"), AddUser("chef"));
        Share(ev, EventRights.All, eventAdmin.Id);
        var adminRole = new Microsoft.AspNetCore.Identity.IdentityRole<Guid>("Admin") { Id = Guid.NewGuid() };
        db.AddRange(adminRole, new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = chef.Id, RoleId = adminRole.Id });
        db.SaveChanges();
        var twoFactor = new TwoFactorService(null!, db, null!, null!, null!, null!);
        Task<IActionResult> Add(Guid eventId, Guid userId, EventRights rights) => WithUser(new EventAccessController(db, Permissions, null!,
            twoFactor, Substitute.For<ILogger<EventAccessController>>()), User(eventAdmin.Id)).AddUser(eventId, new AddEventUserRequest(userId, rights), default);

        // Admins, unbekannte Konten und ungültige Rechte
        Assert.IsType<NotFoundObjectResult>(await Add(ev.Id, chef.Id, EventRights.View));
        Assert.IsType<NotFoundObjectResult>(await Add(ev.Id, Guid.NewGuid(), EventRights.View));
        Assert.IsType<NotFoundObjectResult>(await Add(ev.Id, Guid.Empty, EventRights.View));
        Assert.IsType<BadRequestObjectResult>(await Add(ev.Id, person.Id, EventRights.None));
        Assert.Single(db.EventAccesses);

        // Eventmanager: alles außer den Freigaben, und nur hier
        var manager = EventRights.All & ~EventRights.Admin;
        Assert.Equal(201, Assert.IsType<ObjectResult>(await Add(ev.Id, person.Id, manager)).StatusCode);
        Assert.IsType<ConflictObjectResult>(await Add(ev.Id, person.Id, EventRights.All));
        Assert.Equal(manager, await Permissions.EventRightsAsync(User(person.Id), ev.Id));
        Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(User(person.Id), other.Id));
        Assert.Equal(eventAdmin.Id, db.EventAccesses.Single(a => a.UserId == person.Id).GrantedByUserId);
        Assert.Equal(0, Body(await AccessList(User(eventAdmin.Id)).Get(ev.Id, default)).GetProperty("availableUsers").GetArrayLength());
    }

    [Fact]
    public async Task All_event_admins_of_an_event_have_the_same_rights()
    {
        var (ev, category, _) = AddEvent("con");
        var (other, otherCategory, _) = AddEvent("andere");
        var people = new[] { "angelegt", "vomadmin", "vomeventadmin", "spaeter" }.Select(AddUser).ToList();
        var (creator, byAdmin, byEventAdmin, later) = (people[0], people[1], people[2], people[3]);
        var candidate = AddUser("kandidatin");
        ev.CreatedByUserId = creator.Id;
        Share(ev, EventRights.All, creator.Id).GrantedByUserId = creator.Id;
        Share(ev, EventRights.Admin, byAdmin.Id).GrantedByUserId = Guid.NewGuid();
        Share(ev, EventRights.All, byEventAdmin.Id).GrantedByUserId = byAdmin.Id;
        // Erst nur zum Ansehen eingetragen, dann von einem Eventadmin ernannt
        var entry = Share(ev, EventRights.View, later.Id);
        Assert.IsType<NoContentResult>(await AccessList(User(byEventAdmin.Id)).Update(ev.Id, entry.Id, new UpdateEventAccessRequest(EventRights.Admin), default));
        Share(ev, EventRights.All, role: "Team");
        db.SaveChanges();

        foreach (var user in people.Select(p => User(p.Id)).Append(User(null, "Team")))
        {
            Assert.Equal(EventRights.All, await Permissions.EventRightsAsync(user, ev.Id));
            Assert.Equal(EventRights.None, await Permissions.EventRightsAsync(user, other.Id));
            foreach (var action in Enum.GetValues<TicketAction>())
            {
                Assert.True(await Permissions.HasTicketPermissionAsync(user, category.Id, action));
                Assert.False(await Permissions.HasTicketPermissionAsync(user, otherCategory.Id, action));
            }
            var offered = Body(await AccessList(user).Get(ev.Id, default)).GetProperty("availableUsers");
            Assert.Equal(candidate.Id, Assert.Single(offered.EnumerateArray()).GetProperty("id").GetGuid());
        }
    }

    // ── Postausgang ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Outbox_only_shows_sends_and_deletes_mails_of_shared_events()
    {
        var (own, _, ownReg) = AddEvent("eigenes");
        var (_, _, otherReg) = AddEvent("fremdes");
        EmailOutbox Mail(string to, Guid? registrationId, string type)
        {
            var mail = new EmailOutbox { Id = Guid.NewGuid(), To = to, RegistrationId = registrationId, EmailType = type };
            db.Add(mail);
            return mail;
        }
        Mail("zahlung", ownReg.Id, "PaymentRequest");
        Mail("bewerbung", ownReg.Id, "ApplicationDecision");
        Mail("infomail", ownReg.Id, "Infomail:1");
        var foreign = Mail("fremd", otherReg.Id, "PaymentRequest");
        Mail("ohne", null, "PaymentRequest");
        var (tickets, applications, infomails) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Share(own, EventRights.Tickets, tickets);
        Share(own, EventRights.Applications, applications);
        Share(own, EventRights.Infomails, infomails);

        var mailer = Substitute.For<IEmailService>();
        EmailOutboxController Outbox(ClaimsPrincipal user) => WithUser(new EmailOutboxController(db, mailer, Permissions), user);
        async Task<string> VisibleAsync(ClaimsPrincipal user) => string.Join(",",
            Body(await Outbox(user).GetAll(default)).EnumerateArray().Select(m => m.GetProperty("to").GetString()).Order());

        Assert.Equal("bewerbung,infomail,zahlung", await VisibleAsync(User(tickets)));
        Assert.Equal("bewerbung", await VisibleAsync(User(applications)));
        Assert.Equal("infomail", await VisibleAsync(User(infomails)));
        Assert.Equal("bewerbung,fremd,infomail,ohne,zahlung", await VisibleAsync(User(null, "Registrar")));
        Assert.Equal(3, Body(await Outbox(User(tickets)).GetCount(default)).GetProperty("count").GetInt32());

        Assert.IsType<NotFoundResult>(await Outbox(User(tickets)).Remove(foreign.Id, default));
        Assert.Equal(1, Body(await Outbox(User(infomails)).SendAll(default)).GetProperty("sent").GetInt32());
        Assert.Equal("fremd,ohne,zahlung,bewerbung".Split(',').Order(), db.EmailOutbox.Where(m => m.Status == "Pending").Select(m => m.To).ToList().Order());
    }

    // ── Spielerverteilung ───────────────────────────────────────────────────

    [Fact]
    public async Task Distribution_does_not_reach_into_another_event()
    {
        var (own, _, _) = AddEvent("eigenes");
        var (other, _, otherReg) = AddEvent("fremdes");
        otherReg.AssignedRoom = "Zimmer 7";
        var room = new DistributionRoom { Id = Guid.NewGuid(), EventId = own.Id, Name = "Hütte", BedCount = 2 };
        var foreignPosition = new DistributionPosition { Id = Guid.NewGuid(), EventId = other.Id, Name = "Wiese" };
        db.AddRange(room, foreignPosition);
        db.SaveChanges();
        var controller = new PlayerDistributionController(db, Substitute.For<IFileStorageService>());

        Assert.IsType<NotFoundResult>(await controller.SetAssignment("eigenes", otherReg.Id, new AssignmentBodyRequest(room.Id, 0), default));
        Assert.IsType<NotFoundResult>(await controller.SetAssignment("eigenes", otherReg.Id, new AssignmentBodyRequest(null, 0), default));
        Assert.IsType<NotFoundResult>(await controller.CreateRoom("eigenes", new RoomRequest("Neu", 1, foreignPosition.Id, null, null), default));
        Assert.IsType<NotFoundResult>(await controller.UpdateRoom("eigenes", room.Id, new RoomRequest("Neu", 1, foreignPosition.Id, null, null), default));

        Assert.Equal("Zimmer 7", db.Registrations.Single(r => r.Id == otherReg.Id).AssignedRoom);
        Assert.Empty(db.DistributionAssignments);
        Assert.Null(db.DistributionRooms.Single().PositionId);
    }

    // ── Prüfung für Addons (PluginEventAccess) ──────────────────────────────

    private Task<bool> PluginAllowedAsync(ClaimsPrincipal user, string slug, string right)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy("ManageDistribution", p => p.RequireRole("Verteiler")));
        services.AddSingleton(db);
        services.AddScoped<IPermissionService>(_ => Permissions);
        services.AddScoped<IAuthorizationHandler, EventAccessHandler>();
        LarpArt.Api.Plugins.PluginEventAccess.AddPluginEventAccess(services);
        var provider = services.BuildServiceProvider();
        // Wie ein Addon: nur über den Schlüssel und Typen von .NET
        var check = provider.GetRequiredKeyedService<Func<HttpContext, string, string, Task<bool>>>("LarpArt.EventAccess");
        return check(new DefaultHttpContext { User = user, RequestServices = provider }, slug, right);
    }

    [Fact]
    public async Task Plugin_check_follows_the_share_list_of_exactly_that_event()
    {
        var (own, _, _) = AddEvent("eigenes");
        AddEvent("fremdes");
        var (planner, viewer) = (Guid.NewGuid(), Guid.NewGuid());
        Share(own, EventRights.View | EventRights.Distribution, planner);
        Share(own, EventRights.View, viewer);

        Assert.True(await PluginAllowedAsync(User(planner), "eigenes", "Distribution"));
        Assert.False(await PluginAllowedAsync(User(planner), "fremdes", "Distribution"));
        Assert.False(await PluginAllowedAsync(User(planner), "gibt-es-nicht", "Distribution"));
        Assert.False(await PluginAllowedAsync(User(planner), "eigenes", "Tickets"));
        Assert.False(await PluginAllowedAsync(User(viewer), "eigenes", "Distribution"));
        Assert.False(await PluginAllowedAsync(User(), "eigenes", "Distribution"));
    }

    [Fact]
    public async Task Plugin_check_knows_admin_and_the_global_policy()
    {
        AddEvent("fest");
        Assert.True(await PluginAllowedAsync(User(null, "Admin"), "fest", "Distribution"));
        Assert.True(await PluginAllowedAsync(User(null, "Verteiler"), "fest", "Distribution"));
        // Die Policy der Spielerverteilung gilt nur für dieses Recht
        Assert.False(await PluginAllowedAsync(User(null, "Verteiler"), "fest", "Tickets"));
        Assert.False(await PluginAllowedAsync(new ClaimsPrincipal(new ClaimsIdentity()), "fest", "Distribution"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("None")]
    [InlineData("All")]
    [InlineData("32")]
    [InlineData("distribution")]
    [InlineData("View, Distribution")]
    [InlineData("Unbekannt")]
    public async Task Plugin_check_rejects_anything_but_a_single_named_right(string right)
    {
        var (own, _, _) = AddEvent("eigenes");
        var id = Guid.NewGuid();
        Share(own, EventRights.All, id);
        Assert.False(await PluginAllowedAsync(User(id), "eigenes", right));
    }
}
