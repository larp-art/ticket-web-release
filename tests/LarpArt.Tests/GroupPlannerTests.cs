using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Plugins;
using LarpArt.Api.Services;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Zeltplaner-Einbindung: Gruppenplaner je Fläche (höchstens zwei), ihre Freigabe für das Addon, Detailpläne aus dem Addon über
// Dienste mit Schlüssel und der Abschnitt „Dein Platz“ in „Meine Buchung“.
public class GroupPlannerTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Event ev = new() { Id = Guid.NewGuid(), Title = "Con", Slug = "con", StartDate = DateTime.UtcNow, EndDate = DateTime.UtcNow };
    private readonly DistributionPosition area;
    private readonly SitePlanShape plot7 = Plot("Platz 7", 0);
    private readonly SitePlanShape plot8 = Plot("Platz 8", 100);

    private static SitePlanShape Plot(string name, double x) => new()
    {
        Id = Guid.NewGuid(), Kind = "pitch", Name = name, Assignable = true,
        Points = [[x, 0], [x + 50, 0], [x + 50, 40], [x, 40]],
    };

    public GroupPlannerTests()
    {
        area = new DistributionPosition { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zeltwiese" };
        var doc = new SitePlanDocument { Width = 1000, Height = 600, UnitsPerMeter = 10, Shapes = [plot7, plot8] };
        db.AddRange(ev, area, new SitePlan { PositionId = area.Id, Json = doc.ToJson(), UpdatedAt = DateTime.UtcNow });
        db.SaveChanges();
    }

    private Registration Person(string first, string status = "Paid")
    {
        var r = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = first, LastName = "Muster", Email = $"{first.ToLowerInvariant()}@example.com",
            Address = "Weg 1", Status = status, CryptCode = $"CODE{first.ToUpperInvariant()}", CreatedAt = DateTime.UtcNow,
        };
        db.Add(r);
        return r;
    }

    private DistributionMarker Pitch(Registration reg, SitePlanShape? plot, bool planner = false)
    {
        var m = new DistributionMarker { Id = Guid.NewGuid(), PositionId = area.Id, RegistrationId = reg.Id, ShapeId = plot?.Id, X = 1, Y = 1, GroupPlanner = planner };
        db.Add(m);
        return m;
    }

    private PlayerDistributionController Distribution() => new(db, Substitute.For<IFileStorageService>());

    private Task<IActionResult> Mark(Registration reg, bool on) =>
        Distribution().SetGroupPlanner(ev.Slug, reg.Id, new GroupPlannerRequest(on), default);

    // ── Gruppenplaner in der Spielerverteilung ──

    [Fact]
    public async Task At_most_two_group_planners_per_pitch()
    {
        var (mia, tom, ida, ole) = (Person("Mia"), Person("Tom"), Person("Ida"), Person("Ole"));
        Pitch(mia, plot7); Pitch(tom, plot7); Pitch(ida, plot7); Pitch(ole, plot8);
        await db.SaveChangesAsync();

        Assert.IsType<NoContentResult>(await Mark(mia, true));
        Assert.IsType<NoContentResult>(await Mark(tom, true));
        var full = Assert.IsType<ConflictObjectResult>(await Mark(ida, true));
        Assert.Equal("limit", JsonSerializer.SerializeToElement(full.Value).GetProperty("code").GetString());
        // Eine andere Fläche zählt für sich, und wer schon Planer ist, bleibt es beim erneuten Setzen
        Assert.IsType<NoContentResult>(await Mark(ole, true));
        Assert.IsType<NoContentResult>(await Mark(mia, true));

        Assert.IsType<NoContentResult>(await Mark(tom, false));
        Assert.IsType<NoContentResult>(await Mark(ida, true));
        Assert.Equal(["Ida", "Mia", "Ole"], await db.DistributionMarkers.Where(m => m.GroupPlanner)
            .Select(m => m.Registration.FirstName).OrderBy(n => n).ToListAsync());
    }

    [Fact]
    public async Task Cancelled_planners_do_not_count()
    {
        var (gone, mia, tom) = (Person("Gone", "Cancelled"), Person("Mia"), Person("Tom"));
        Pitch(gone, plot7, planner: true); Pitch(mia, plot7, planner: true); Pitch(tom, plot7);
        await db.SaveChangesAsync();

        Assert.IsType<NoContentResult>(await Mark(tom, true));
    }

    [Fact]
    public async Task Only_on_a_drawn_pitch()
    {
        var mia = Person("Mia");
        Pitch(mia, null);
        await db.SaveChangesAsync();

        Assert.IsType<NotFoundResult>(await Mark(mia, true));
        Assert.IsType<NotFoundResult>(await Mark(Person("Ohne"), true));
    }

    [Fact]
    public async Task Moving_to_another_pitch_ends_the_planner_role()
    {
        var (mia, tom) = (Person("Mia"), Person("Tom"));
        Pitch(mia, plot7, planner: true); Pitch(tom, plot7, planner: true);
        await db.SaveChangesAsync();

        // Neu gesetzt auf derselben Fläche: bleibt Planer
        await Distribution().SetMarker(ev.Slug, mia.Id, new MarkerRequest(area.Id, 5, 5, plot7.Id), default);
        // Auf eine andere Fläche: nicht mehr
        await Distribution().SetMarker(ev.Slug, tom.Id, new MarkerRequest(area.Id, 5, 5, plot8.Id), default);

        var markers = await db.DistributionMarkers.ToDictionaryAsync(m => m.RegistrationId, m => m.GroupPlanner);
        Assert.True(markers[mia.Id]);
        Assert.False(markers[tom.Id]);
    }

    // ── Freigabe für das Addon ──

    private ServiceProvider Services(Action<IServiceCollection>? addon = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddPluginDetailPlans();
        addon?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static Task<string?> Check(IServiceProvider sp, string token) =>
        sp.GetRequiredKeyedService<Func<string, CancellationToken, Task<string?>>>(PluginDetailPlans.GroupPlannerKey)(token, default);

    [Fact]
    public async Task Token_names_the_pitch_while_the_person_is_planner()
    {
        var mia = Person("Mia");
        var marker = Pitch(mia, plot7, planner: true);
        await db.SaveChangesAsync();
        using var sp = Services();
        var token = sp.GetRequiredService<GroupPlannerTokens>().Create(mia.Id);

        var json = await Check(sp, token);
        using (var doc = JsonDocument.Parse(json!))
        {
            var r = doc.RootElement;
            Assert.Equal(("con", area.Id, plot7.Id, mia.Id, "Mia Muster"), (r.GetProperty("slug").GetString(), r.GetProperty("positionId").GetGuid(),
                r.GetProperty("shapeId").GetGuid(), r.GetProperty("registrationId").GetGuid(), r.GetProperty("name").GetString()));
        }

        // Der aktuelle Stand zählt: nicht mehr Planer oder storniert → keine Freigabe mehr
        marker.GroupPlanner = false;
        await db.SaveChangesAsync();
        Assert.Null(await Check(sp, token));
        marker.GroupPlanner = true;
        mia.Status = "Cancelled";
        await db.SaveChangesAsync();
        Assert.Null(await Check(sp, token));
    }

    [Fact]
    public async Task Foreign_or_broken_tokens_are_refused()
    {
        var mia = Person("Mia");
        Pitch(mia, plot7, planner: true);
        await db.SaveChangesAsync();
        using var sp = Services();
        using var other = Services();
        var foreign = other.GetRequiredService<GroupPlannerTokens>().Create(mia.Id);

        Assert.Null(await Check(sp, foreign));
        Assert.Null(await Check(sp, ""));
        Assert.Null(await Check(sp, "kaputt"));
        Assert.Null(await Check(sp, new string('a', 3000)));
    }

    [Fact]
    public async Task Site_plan_for_the_addon_only_within_the_event()
    {
        await db.SaveChangesAsync();
        using var sp = Services();
        var sitePlan = sp.GetRequiredKeyedService<Func<string, Guid, CancellationToken, Task<string?>>>(PluginDetailPlans.SitePlanKey);

        using var doc = JsonDocument.Parse((await sitePlan("con", area.Id, default))!);
        Assert.Equal("Zeltwiese", doc.RootElement.GetProperty("position").GetProperty("name").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("plan").GetProperty("shapes").GetArrayLength());
        Assert.Null(await sitePlan("andere", area.Id, default));
        Assert.Null(await sitePlan("con", Guid.NewGuid(), default));
    }

    // ── Detailpläne aus dem Addon ──

    private const string Scene = """{"width":100,"height":60,"items":[{"kind":"circle","cx":5,"cy":5,"r":1,"fill":"#ff0000"}]}""";

    private readonly List<(Guid Position, double WidthM, double HeightM, double Pixels)> overlayCalls = [];

    private void FakeAddon(IServiceCollection services, string list)
    {
        services.AddKeyedSingleton<Func<string, Guid, double, double, double, CancellationToken, Task<string?>>>(PluginDetailPlans.OverlayKey,
            (_, _) => (slug, position, w, h, px, _) =>
            {
                overlayCalls.Add((position, w, h, px));
                return Task.FromResult<string?>(slug == "con" ? Scene : null);
            });
        services.AddKeyedSingleton<Func<string, CancellationToken, Task<string>>>(PluginDetailPlans.ListKey, (_, _) => (_, _) => Task.FromResult(list));
        services.AddKeyedSingleton<string>(PluginDetailPlans.GroupPlannerPathKey, "/api/zeltplaner/app/group");
    }

    [Fact]
    public async Task Without_addon_there_is_no_detail_view()
    {
        using var sp = Services();
        var details = new DetailPlanOverlays(sp, db);

        Assert.False(details.Available);
        Assert.Empty(await details.RevisionsAsync("con", default));
        Assert.Null(await details.SceneAsync(ev.Id, "con", area.Id, 1600, default));
    }

    [Fact]
    public async Task Scene_in_metres_of_the_plan()
    {
        using var sp = Services(s => FakeAddon(s, $$"""[{"positionId":"{{area.Id}}","revision":4},{"positionId":"kaputt","revision":1}]"""));
        var details = new DetailPlanOverlays(sp, db);

        Assert.True(details.Available);
        Assert.Equal(new Dictionary<Guid, int> { [area.Id] = 4 }, await details.RevisionsAsync("con", default));
        Assert.Equal(Scene, await details.SceneAsync(ev.Id, "con", area.Id, 99_999, default));
        // Plan 1000 × 600 Einheiten bei 10 Einheiten je Meter; die Pixelbreite ist begrenzt
        Assert.Equal((area.Id, 100.0, 60.0, 8000.0), Assert.Single(overlayCalls));
        // Areal einer anderen Veranstaltung: kein Aufruf
        Assert.Null(await details.SceneAsync(Guid.NewGuid(), "con", area.Id, 1600, default));
        Assert.Single(overlayCalls);
    }

    [Fact]
    public async Task Broken_list_from_the_addon_only_hides_the_details()
    {
        using var sp = Services(s => FakeAddon(s, "kein json"));
        Assert.Empty(await new DetailPlanOverlays(sp, db).RevisionsAsync("con", default));
    }

    [Fact]
    public async Task Wayfinding_carries_the_scene_of_areas_with_a_detail_plan()
    {
        var mia = Person("Mia");
        Pitch(mia, plot7);
        await db.SaveChangesAsync();
        using var sp = Services(s => FakeAddon(s, $$"""[{"positionId":"{{area.Id}}","revision":1}]"""));

        var plain = await CheckInWayfinding.LoadAsync(db, ev.Id, default);
        var withDetails = await CheckInWayfinding.LoadAsync(db, ev.Id, default, new DetailPlanOverlays(sp, db), "con");

        Assert.Null(Assert.Single(plain.Areas).Detail);
        Assert.Equal(100, Assert.Single(withDetails.Areas).Detail!.Value.GetProperty("width").GetDouble());
    }

    // ── „Meine Buchung“ ──

    private TicketPortalController Portal(IServiceProvider sp)
    {
        var mail = Substitute.For<IEmailService>();
        return new TicketPortalController(db, Substitute.For<IConfiguration>(), mail, new EmailOutboxService(db, mail),
            Substitute.For<IEmailTemplateService>(), Substitute.For<IEmailConfigService>(), Substitute.For<IPaymentRecipientService>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = sp } } };
    }

    [Fact]
    public async Task My_place_with_detail_plan_and_planner_flag()
    {
        var (mia, tom) = (Person("Mia"), Person("Tom"));
        Pitch(mia, plot7, planner: true); Pitch(tom, plot8);
        await db.SaveChangesAsync();
        using var sp = Services(s => FakeAddon(s, $$"""[{"positionId":"{{area.Id}}","revision":1}]"""));

        var forMia = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(
            await Portal(sp).GetSitePlan(mia.Email, mia.CryptCode!, default)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(forMia.GetProperty("groupPlanner").GetBoolean());
        Assert.Equal(plot7.Id, forMia.GetProperty("place").GetProperty("shapeId").GetGuid());
        Assert.Equal(100, forMia.GetProperty("area").GetProperty("detail").GetProperty("width").GetDouble());

        var forTom = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(
            await Portal(sp).GetSitePlan(tom.Email, tom.CryptCode!, default)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(forTom.GetProperty("groupPlanner").GetBoolean());
    }

    [Fact]
    public async Task My_place_only_with_addon_and_valid_booking()
    {
        var (mia, gone) = (Person("Mia"), Person("Gone", "Cancelled"));
        Pitch(mia, plot7); Pitch(gone, plot7);
        await db.SaveChangesAsync();
        using var plain = Services();
        using var addon = Services(s => FakeAddon(s, "[]"));

        Assert.IsType<NotFoundResult>(await Portal(plain).GetSitePlan(mia.Email, mia.CryptCode!, default));
        Assert.IsType<NotFoundObjectResult>(await Portal(addon).GetSitePlan(mia.Email, "FALSCH", default));
        Assert.IsType<NotFoundObjectResult>(await Portal(addon).GetSitePlan(gone.Email, gone.CryptCode!, default));
        // Ohne Detailplan des Areals: Platz ja, Szene nein
        var ok = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(
            await Portal(addon).GetSitePlan(mia.Email, mia.CryptCode!, default)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(JsonValueKind.Null, ok.GetProperty("area").GetProperty("detail").ValueKind);
    }

    [Fact]
    public async Task Tent_planner_link_only_for_group_planners()
    {
        var (mia, tom) = (Person("Mia"), Person("Tom"));
        Pitch(mia, plot7, planner: true); Pitch(tom, plot7);
        await db.SaveChangesAsync();
        using var sp = Services(s => FakeAddon(s, "[]"));

        var ok = Assert.IsType<OkObjectResult>(await Portal(sp).OpenTentPlanner(new DataExportRequestBody(mia.Email, mia.CryptCode!), default));
        var url = JsonSerializer.SerializeToElement(ok.Value).GetProperty("url").GetString()!;
        Assert.StartsWith("/api/zeltplaner/app/group#t=", url);
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        Assert.NotNull(await Check(sp, token));

        var refused = Assert.IsType<ObjectResult>(await Portal(sp).OpenTentPlanner(new DataExportRequestBody(tom.Email, tom.CryptCode!), default));
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);
        using var plain = Services();
        Assert.IsType<NotFoundResult>(await Portal(plain).OpenTentPlanner(new DataExportRequestBody(mia.Email, mia.CryptCode!), default));
    }

    [Fact]
    public async Task Tent_planner_path_from_the_addon_must_stay_on_the_site()
    {
        var mia = Person("Mia");
        Pitch(mia, plot7, planner: true);
        await db.SaveChangesAsync();
        using var sp = Services(s => s.AddKeyedSingleton<string>(PluginDetailPlans.GroupPlannerPathKey, "//fremd.example/planer"));

        Assert.IsType<NotFoundResult>(await Portal(sp).OpenTentPlanner(new DataExportRequestBody(mia.Email, mia.CryptCode!), default));
    }
}
