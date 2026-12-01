using System.Text.Json;
using LarpArt.Api.Controllers;
using LarpArt.Api.Services;
using LarpArt.Application;
using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Infrastructure.Data;
using LarpArt.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace LarpArt.Tests;

// Gruppenliste (ganze Instanz), Lagergruppen (je Veranstaltung) und Plätze auf dem Lageplan
public class PlayerGroupsTests
{
    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IFileStorageService files = Substitute.For<IFileStorageService>();

    private Event AddEvent(string slug = "con")
    {
        var ev = new Event { Id = Guid.NewGuid(), Title = slug, Slug = slug, IsPublished = true, StartDate = DateTime.UtcNow.AddDays(30), EndDate = DateTime.UtcNow.AddDays(32) };
        ev.ParticipantCategories.Add(new EventParticipantCategory { Id = Guid.NewGuid(), EventId = ev.Id, Name = "SC", Price = 80 });
        db.Events.Add(ev);
        db.SaveChanges();
        return ev;
    }

    private Registration AddRegistration(Event ev, string? group = null, string? assigned = null)
    {
        var r = new Registration
        {
            Id = Guid.NewGuid(), EventId = ev.Id, FirstName = "Mia", LastName = "Muster", Email = $"{Guid.NewGuid():N}@example.com", Address = "Weg 1",
            BirthDate = new DateTime(1990, 1, 1), ParticipantCategoryId = ev.ParticipantCategories.First().Id, Status = "Paid",
            CryptCode = Guid.NewGuid().ToString("N"), CharacterGroup = group, AssignedGroup = assigned ?? group, CreatedAt = DateTime.UtcNow,
        };
        db.Registrations.Add(r);
        db.SaveChanges();
        return r;
    }

    private PlayerGroup AddGroup(string name)
    {
        var g = new PlayerGroup { Id = Guid.NewGuid(), Name = name, NameKey = PlayerGroup.Key(name), CreatedAt = DateTime.UtcNow };
        db.PlayerGroups.Add(g);
        db.SaveChanges();
        return g;
    }

    private CampGroup AddCamp(Event ev, string name, params string[] groups)
    {
        var c = new CampGroup { Id = Guid.NewGuid(), EventId = ev.Id, Name = name, Color = "#123456" };
        foreach (var g in groups)
            c.Members.Add(new CampGroupMember { Id = Guid.NewGuid(), EventId = ev.Id, CampGroupId = c.Id, Name = g, NameKey = PlayerGroup.Key(g) });
        db.CampGroups.Add(c);
        db.SaveChanges();
        return c;
    }

    private RegistrationsController Registrations()
    {
        var config = Substitute.For<IConfiguration>();
        var outbox = Substitute.For<IEmailOutboxService>();
        var templates = Substitute.For<IEmailTemplateService>();
        var emailConfig = Substitute.For<IEmailConfigService>();
        emailConfig.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new EmailRule(false, false));
        return new RegistrationsController(db, config, outbox, templates, files, emailConfig,
            Substitute.For<IPermissionService>(), Substitute.For<IExportService>(), Substitute.For<IPaymentRecipientService>(),
            new RegistrationMailer(db, config, outbox, templates, emailConfig))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private async Task<Registration> RegisterAsync(Event ev, string? group)
    {
        var mail = $"{Guid.NewGuid():N}@example.com";
        var result = await Registrations().Register(ev.Slug, new RegistrationRequest
        {
            FirstName = "Mia", LastName = "Muster", Email = mail, Address = "Weg 1", BirthDate = new DateTime(1990, 1, 1),
            ParticipantCategoryId = ev.ParticipantCategories.First().Id, AgbAccepted = true, CharacterGroup = group,
        }, null!, default);
        Assert.Equal(201, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);
        return await db.Registrations.SingleAsync(r => r.Email == mail);
    }

    private static UpdateRegistrationRequest Edit(Registration r, string? group) => new(r.FirstName, r.LastName, r.Email, r.Address, r.BirthDate,
        r.ParticipantCategoryId, null, null, null, null, group, null, null);

    private Task<List<string>> NamesAsync() => db.PlayerGroups.OrderBy(g => g.Name).Select(g => g.Name).ToListAsync();

    private async Task<JsonElement> DistributionAsync(Event ev) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await new PlayerDistributionController(db, files).GetDistribution(ev.Slug, default)).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Theory]
    [InlineData("Die Wölfe", "die wölfe")]
    [InlineData("  Die   Wölfe ", "die wölfe")]
    [InlineData("DIE WÖLFE", "die wölfe")]   // zerlegtes ö (z. B. vom Mac)
    [InlineData(null, "")]
    public void Key_ignores_case_and_spaces(string? name, string key) => Assert.Equal(key, PlayerGroup.Key(name));

    [Fact]
    public async Task Registration_adds_new_group_and_uses_the_spelling_of_the_list()
    {
        var ev = AddEvent();
        var first = await RegisterAsync(ev, " Die Wölfe ");
        // Andere Veranstaltung, andere Schreibweise: kein zweiter Eintrag, zugeteilt wird die Schreibweise der Liste
        var second = await RegisterAsync(AddEvent("con2"), "die  wölfe");
        await RegisterAsync(ev, null);

        Assert.Equal(["Die Wölfe"], await NamesAsync());
        Assert.Equal("Die Wölfe", first.AssignedGroup);
        Assert.Equal("die  wölfe", second.CharacterGroup);
        Assert.Equal("Die Wölfe", second.AssignedGroup);
    }

    [Fact]
    public async Task Too_long_names_stay_on_the_ticket_but_not_in_the_list()
    {
        var name = new string('x', PlayerGroup.MaxNameLength + 1);
        var reg = await RegisterAsync(AddEvent(), name);
        Assert.Equal(name, reg.CharacterGroup);
        Assert.Empty(await NamesAsync());
    }

    [Fact]
    public async Task Deleting_a_group_keeps_tickets_and_camp_groups()
    {
        var ev = AddEvent();
        var reg = AddRegistration(ev, "Wölfe");
        var camp = AddCamp(ev, "Nordlager", "Wölfe");
        var group = AddGroup("Wölfe");

        Assert.IsType<NoContentResult>(await new GroupsController(db).Delete(group.Id, default));

        Assert.Empty(await NamesAsync());
        Assert.Equal("Wölfe", reg.CharacterGroup);
        Assert.Equal("Wölfe", reg.AssignedGroup);
        Assert.Equal(camp.Id, (await CampGroupLookup.LoadAsync(db, ev.Id)).Resolve(null, reg.AssignedGroup));
    }

    [Fact]
    public async Task Saving_a_ticket_without_changing_the_group_does_not_bring_a_deleted_group_back()
    {
        var reg = AddRegistration(AddEvent(), "Wölfe");

        await Registrations().UpdateRegistration("con", reg.Id, Edit(reg, "Wölfe"), default);
        await Registrations().UpdateAssignedGroup("con", reg.Id, new AssignedGroupRequest("Wölfe"), default);
        Assert.Empty(await NamesAsync());

        await Registrations().UpdateAssignedGroup("con", reg.Id, new AssignedGroupRequest("Bären"), default);
        Assert.Equal(["Bären"], await NamesAsync());
    }

    [Fact]
    public async Task Editing_the_group_moves_the_assigned_group_unless_it_was_assigned_differently()
    {
        var ev = AddEvent();
        var same = AddRegistration(ev, "Wölffe");
        var different = AddRegistration(ev, "Wölffe", assigned: "Bären");

        await Registrations().UpdateRegistration("con", same.Id, Edit(same, "Wölfe"), default);
        await Registrations().UpdateRegistration("con", different.Id, Edit(different, "Wölfe"), default);

        Assert.Equal("Wölfe", same.AssignedGroup);
        Assert.Equal("Wölfe", different.CharacterGroup);
        Assert.Equal("Bären", different.AssignedGroup);
        Assert.Equal(["Wölfe"], await NamesAsync());
    }

    [Fact]
    public async Task Rename_changes_tickets_and_camp_groups_and_asks_before_merging()
    {
        var ev = AddEvent();
        var other = AddEvent("con2");
        var reg = AddRegistration(ev, "wölffe");
        var north = AddCamp(ev, "Nord", "Wölffe");
        AddCamp(ev, "Süd", "Wölfe");
        var east = AddCamp(other, "Ost", "Wölffe");
        var wrong = AddGroup("Wölffe");
        AddGroup("Wölfe");
        var controller = new GroupsController(db);

        Assert.IsType<ConflictObjectResult>(await controller.Rename(wrong.Id, new RenameGroupRequest("wölfe"), default));
        Assert.Equal("wölffe", reg.CharacterGroup);

        Assert.IsType<OkObjectResult>(await controller.Rename(wrong.Id, new RenameGroupRequest("wölfe", Merge: true), default));

        Assert.Equal(["Wölfe"], await NamesAsync());
        Assert.Equal("Wölfe", reg.CharacterGroup);
        Assert.Equal("Wölfe", reg.AssignedGroup);
        // In "con" war der Zielname schon zugeordnet (Süd), in "con2" zieht die Zuordnung mit um
        Assert.False(await db.CampGroupMembers.AnyAsync(m => m.CampGroupId == north.Id));
        Assert.Equal("Wölfe", (await db.CampGroupMembers.SingleAsync(m => m.CampGroupId == east.Id)).Name);
    }

    [Fact]
    public async Task Rename_can_change_only_the_spelling()
    {
        var ev = AddEvent();
        var reg = AddRegistration(ev, "die wölfe");
        var camp = AddCamp(ev, "Nord", "die wölfe");
        var group = AddGroup("die wölfe");

        Assert.IsType<OkObjectResult>(await new GroupsController(db).Rename(group.Id, new RenameGroupRequest("Die Wölfe"), default));

        Assert.Equal(["Die Wölfe"], await NamesAsync());
        Assert.Equal("Die Wölfe", reg.AssignedGroup);
        Assert.Equal("Die Wölfe", (await db.CampGroupMembers.SingleAsync(m => m.CampGroupId == camp.Id)).Name);
    }

    [Fact]
    public async Task Import_from_migration_merges_spellings_and_keeps_the_first()
    {
        AddGroup("Bären");
        var t = DateTime.UtcNow;
        db.PlayerGroups.AddRange(
            new PlayerGroup { Id = Guid.NewGuid(), Name = "wölfe", CreatedAt = t },
            new PlayerGroup { Id = Guid.NewGuid(), Name = "Wölfe", CreatedAt = t.AddDays(-1) },
            new PlayerGroup { Id = Guid.NewGuid(), Name = "BÄREN", CreatedAt = t.AddDays(-5) });
        await db.SaveChangesAsync();

        Assert.Equal(1, await PlayerGroupList.CompleteImportAsync(db));
        Assert.Equal(["Bären", "Wölfe"], await NamesAsync());
        Assert.Equal(0, await PlayerGroupList.CompleteImportAsync(db));
    }

    [Fact]
    public async Task Camp_group_comes_from_the_group_and_manual_choice_wins()
    {
        var ev = AddEvent();
        var north = AddCamp(ev, "Nord", "Wölfe");
        var south = AddCamp(ev, "Süd");
        var foreign = AddCamp(AddEvent("con2"), "Fremd", "Einzelgänger");
        var wolf = AddRegistration(ev, "WÖLFE");
        var single = AddRegistration(ev);
        var controller = new CampGroupsController(db, files);

        Assert.IsType<NoContentResult>(await controller.SetRegistration("con", single.Id, new RegistrationCampGroupRequest(south.Id), default));
        // Lagergruppen anderer Veranstaltungen sind tabu
        Assert.IsType<NotFoundResult>(await controller.SetRegistration("con", single.Id, new RegistrationCampGroupRequest(foreign.Id), default));
        Assert.IsType<NotFoundResult>(await controller.SetMember("con", new CampGroupMemberRequest("Bären", foreign.Id), default));
        Assert.IsType<NotFoundResult>(await controller.Delete("con", foreign.Id, default));

        var people = (await DistributionAsync(ev)).GetProperty("participants").EnumerateArray().ToDictionary(p => p.GetProperty("id").GetGuid());
        Assert.Equal(north.Id, people[wolf.Id].GetProperty("campGroupId").GetGuid());
        Assert.False(people[wolf.Id].GetProperty("campGroupManual").GetBoolean());
        Assert.Equal(south.Id, people[single.Id].GetProperty("campGroupId").GetGuid());
        Assert.True(people[single.Id].GetProperty("campGroupManual").GetBoolean());
    }

    [Fact]
    public async Task A_group_belongs_to_one_camp_group_per_event()
    {
        var ev = AddEvent();
        var north = AddCamp(ev, "Nord", "Wölfe");
        var south = AddCamp(ev, "Süd");
        var controller = new CampGroupsController(db, files);

        await controller.SetMember("con", new CampGroupMemberRequest(" wölfe", south.Id), default);
        Assert.Equal(south.Id, (await db.CampGroupMembers.SingleAsync()).CampGroupId);
        Assert.NotEqual(north.Id, (await db.CampGroupMembers.SingleAsync()).CampGroupId);

        await controller.SetMember("con", new CampGroupMemberRequest("Wölfe", null), default);
        Assert.Empty(await db.CampGroupMembers.ToListAsync());
    }

    [Theory]
    [InlineData("", "#123456", null)]
    [InlineData("Nord", "rot", null)]
    [InlineData("Nord", "#12345", null)]
    [InlineData("Nord", "#123456\n", null)]
    [InlineData("Nord", "#123456;background:url(x)", null)]
    [InlineData("Nord", "#123456", "../x")]
    public async Task Camp_group_rejects_invalid_values(string name, string color, string? symbol)
    {
        AddEvent();
        Assert.IsType<BadRequestObjectResult>(await new CampGroupsController(db, files).Create("con", new CampGroupRequest(name, color, symbol), default));
        Assert.Empty(await db.CampGroups.ToListAsync());
    }

    [Fact]
    public async Task Import_of_character_groups_uses_the_list_spelling()
    {
        var ev = AddEvent();
        AddGroup("Wölfe");
        var empty = AddRegistration(ev, "WÖLFE");
        empty.AssignedGroup = null;
        var set = AddRegistration(ev, "Wölfe", assigned: "Bären");
        await db.SaveChangesAsync();
        var controller = new CampGroupsController(db, files);

        await controller.ImportGroups("con", new ImportGroupsRequest(false), default);
        Assert.Equal("Wölfe", empty.AssignedGroup);
        Assert.Equal("Bären", set.AssignedGroup);

        await controller.ImportGroups("con", new ImportGroupsRequest(true), default);
        Assert.Equal("Wölfe", set.AssignedGroup);
    }

    [Fact]
    public async Task A_person_has_either_a_bed_or_a_place_on_the_map()
    {
        var ev = AddEvent();
        var meadow = new DistributionPosition { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zeltwiese" };
        var hut = new DistributionRoom { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Hütte", BedCount = 1 };
        var foreign = new DistributionPosition { Id = Guid.NewGuid(), EventId = AddEvent("con2").Id, Name = "Fremd" };
        db.AddRange(meadow, hut, foreign);
        var reg = AddRegistration(ev);
        var controller = new PlayerDistributionController(db, files);

        await controller.SetAssignment("con", reg.Id, new AssignmentBodyRequest(hut.Id, 0), default);
        Assert.IsType<NoContentResult>(await controller.SetMarker("con", reg.Id, new MarkerRequest(meadow.Id, 120, 33.5), default));
        Assert.Empty(await db.DistributionAssignments.ToListAsync());
        Assert.Equal("Zeltwiese", reg.AssignedRoom);
        var marker = Assert.Single((await DistributionAsync(ev)).GetProperty("markers").EnumerateArray());
        Assert.Equal(100, marker.GetProperty("x").GetDouble());
        Assert.Equal(33.5, marker.GetProperty("y").GetDouble());

        Assert.IsType<NotFoundResult>(await controller.SetMarker("con", reg.Id, new MarkerRequest(foreign.Id, 1, 1), default));

        // Verschieben legt keinen zweiten Platz an, ein belegtes Bett ändert nichts
        await controller.SetMarker("con", reg.Id, new MarkerRequest(meadow.Id, 10, 10), default);
        var other = AddRegistration(ev);
        await controller.SetAssignment("con", other.Id, new AssignmentBodyRequest(hut.Id, 0), default);
        Assert.IsType<ConflictObjectResult>(await controller.SetAssignment("con", reg.Id, new AssignmentBodyRequest(hut.Id, 0), default));
        db.ChangeTracker.Clear();
        Assert.Single(await db.DistributionMarkers.ToListAsync());

        // Herausnehmen
        Assert.IsType<NoContentResult>(await controller.SetAssignment("con", reg.Id, new AssignmentBodyRequest(null, 0), default));
        Assert.Empty(await db.DistributionMarkers.ToListAsync());
        Assert.Null((await db.Registrations.SingleAsync(r => r.Id == reg.Id)).AssignedRoom);
    }

    [Fact]
    public async Task Deleting_an_area_clears_the_people_on_its_map()
    {
        var ev = AddEvent();
        var meadow = new DistributionPosition { Id = Guid.NewGuid(), EventId = ev.Id, Name = "Zeltwiese" };
        db.Add(meadow);
        var reg = AddRegistration(ev);
        var controller = new PlayerDistributionController(db, files);
        await controller.SetMarker("con", reg.Id, new MarkerRequest(meadow.Id, 10, 10), default);

        Assert.IsType<NoContentResult>(await controller.DeletePosition("con", meadow.Id, default));

        Assert.Empty(await db.DistributionMarkers.ToListAsync());
        Assert.Null(reg.AssignedRoom);
    }
}
