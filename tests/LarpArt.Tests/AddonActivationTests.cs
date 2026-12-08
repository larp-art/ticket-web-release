using LarpArt.Api.Plugins;
using LarpArt.PluginContracts.Packages;
using Xunit;

namespace LarpArt.Tests;

/// <summary>Eine Regel für „Neustart nötig“: Freischaltung eines installierten Addons seit dem Start geändert.</summary>
public class AddonActivationTests
{
    private static readonly InstalledAddon Webmail = new("Webmail", null, FromPackage: false);
    private static readonly InstalledAddon Slot = new("SlotMachine", "1.1.0", FromPackage: true);

    private static HashSet<string> Set(params string[] keys) => [.. keys];

    private static AddonBootState Boot(IReadOnlySet<string>? entitlements, params string[] loaded) =>
        AddonBootState.Create(entitlements, loaded);

    [Fact]
    public void Newly_licensed_addon_is_activated_on_restart()
    {
        var c = AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine"), "SlotMachine"), Set("SlotMachine", "Webmail"), false);
        Assert.Equal(["Webmail"], c.Activate);
        Assert.Empty(c.Deactivate);
    }

    [Fact]
    public void Addon_taken_out_of_the_license_is_switched_off_on_restart()
    {
        var c = AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine", "Webmail"), "SlotMachine", "Webmail"), Set("SlotMachine"), false);
        Assert.Empty(c.Activate);
        Assert.Equal(["Webmail"], c.Deactivate);
    }

    [Fact]
    public void Licensed_addon_that_failed_to_load_does_not_ask_for_a_restart()
    {
        // Webmail war beim Start freigeschaltet, ist aber nicht geladen (Fehler im Addon): ein Neustart änderte nichts
        var c = AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine", "Webmail"), "SlotMachine"), Set("SlotMachine", "Webmail"), false);
        Assert.False(c.Any);
    }

    [Fact]
    public void Trial_phase_counts_as_all_addons()
    {
        var on = AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine"), "SlotMachine"), Set("*"), false);
        Assert.Equal(["Webmail"], on.Activate);
        var off = AddonActivation.Compare([Webmail, Slot], Boot(Set("*"), "SlotMachine", "Webmail"), Set("SlotMachine"), false);
        Assert.Equal(["Webmail"], off.Deactivate);
    }

    [Fact]
    public void Without_key_or_server_at_start_everything_was_loaded()
    {
        // Beim Start alles geladen (null), jetzt bestätigt nur SlotMachine
        var c = AddonActivation.Compare([Webmail, Slot], Boot(null, "SlotMachine", "Webmail"), Set("SlotMachine"), false);
        Assert.Equal(["Webmail"], c.Deactivate);
        // Jetzt ohne Schlüssel (null): lädt alles, also nichts abzuschalten
        Assert.False(AddonActivation.Compare([Webmail, Slot], Boot(null, "SlotMachine", "Webmail"), null, false).Any);
        Assert.Equal(["Webmail"], AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine"), "SlotMachine"), null, false).Activate);
    }

    [Fact]
    public void Hand_installed_addons_are_ignored_when_only_signed_packages_load()
    {
        var c = AddonActivation.Compare([Webmail, Slot], Boot(Set(), []), Set("SlotMachine", "Webmail"), requireSignature: true);
        Assert.Equal(["SlotMachine"], c.Activate);
    }

    [Fact]
    public void Unchanged_license_needs_no_restart()
    {
        var c = AddonActivation.Compare([Webmail, Slot], Boot(Set("SlotMachine", "Webmail"), "SlotMachine", "Webmail"), Set("SlotMachine", "Webmail"), false);
        Assert.Same(AddonActivationChanges.None, c);
    }
}
