using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Configurations;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletDriver.Plugin.Tablet;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The built-in default settings: what they hold, that they load the way a preset does, and where they are
/// offered.</summary>
public class DefaultSettingsTests
{
    private const string Tablet = "Wacom PTH-660", Remembered = "Wacom CTL-472", Unknown = "Homemade tablet";
    private const string PenMode = OtdHealth.PenOutput.WinInkAbsoluteModePath;

    private static readonly DisplayInfo[] Screens =
        [new(1, "left", 1920, 1080, -1920, 0, false), new(2, "main", 2560, 1440, 0, -300, true)];

    private static TabletConfiguration Config(string name) =>
        new DeviceConfigurationProvider().TabletConfigurations.First(c => c.Name == name);

    private static Settings Build(string? penMode = PenMode, params string[] tablets) =>
        DefaultSettings.Build(tablets.Length > 0 ? tablets : [Tablet],
            n => n == Unknown ? null : Config(n).Specifications, Screens, penMode)!;

    [Fact]
    public void ATablet_IsMappedToTheMainScreen_WithAPenThatPresses()
    {
        var profile = Build().Profiles.Single();
        var digitizer = Config(Tablet).Specifications.Digitizer;

        Assert.Equal(Tablet, profile.Tablet);
        Assert.Equal(PenMode, profile.OutputMode.Path);
        var (display, tablet) = (profile.AbsoluteModeSettings!.Display, profile.AbsoluteModeSettings.Tablet);
        // The main one, counted from the corner of the left one's left and its own top.
        Assert.Equal((2560f, 1440f, 1920f + 1280f, 720f), (display.Width, display.Height, display.X, display.Y));
        Assert.Equal(Screens[1], DisplayMappingApplier.CurrentlyMapped(profile, Screens));
        // As wide as the tablet, at the screen's shape, in the middle.
        Assert.Equal(digitizer.Width, tablet.Width, 0.01f);
        Assert.Equal(digitizer.Width * 1440 / 2560, tablet.Height, 0.01f);
        Assert.Equal((digitizer.Width / 2, digitizer.Height / 2, 0f), (tablet.X, tablet.Y, tablet.Rotation));
        Assert.NotNull(profile.BindingSettings.TipButton);
        Assert.NotNull(profile.BindingSettings.EraserButton);
        Assert.All(profile.BindingSettings.PenButtons, Assert.NotNull);
        Assert.Equal(Config(Tablet).Specifications.Pen.ButtonCount, (uint)profile.BindingSettings.PenButtons.Count);
    }

    /// <summary>Nothing shapes the pen, but OTA's own filter is there: without it health reports a fault.</summary>
    [Fact]
    public void OtasFilterIsOn_AndDoesNothing()
    {
        var settings = Build();

        Assert.Single(settings.Profiles.Single().Filters);
        Assert.True(PressureCurveProfile.Read(settings, Tablet)!.Value.Dynamics.IsNoOp);
        Assert.False(PressureCurveProfile.EnsureEnabled(settings));
    }

    /// <summary>Where the pen output wouldn't work, the mode OTD starts a tablet in, as a new one gets.</summary>
    [Fact]
    public void WithoutPenOutput_TheModeIsOtds() =>
        Assert.Equal("OpenTabletDriver.Desktop.Output.AbsoluteMode", Build(penMode: null).Profiles.Single().OutputMode.Path);

    [Fact]
    public void ATabletWithNoKnownConfiguration_IsLeftOut() =>
        Assert.Equal([Tablet, Remembered], Build(PenMode, Tablet, Unknown, Remembered).Profiles.Select(p => p.Tablet));

    [Fact]
    public void WithNoScreens_ThereAreNone() =>
        Assert.Null(DefaultSettings.Build([Tablet], n => Config(n).Specifications, [], PenMode));

    /// <summary>The daemon fits a plugged-in tablet's profile to its specification, and an apply that reads back
    /// different counts as refused and pauses editing. So the defaults have to be what the daemon would keep.</summary>
    [Fact]
    public void TheDaemonHasNothingToCorrect()
    {
        foreach (var config in new DeviceConfigurationProvider().TabletConfigurations.Where(c => c != null))
        {
            var settings = DefaultSettings.Build([config.Name], _ => config.Specifications, Screens, PenMode)!;
            if (settings.Profiles.Count == 0) continue;
            string before = JObject.FromObject(settings).ToString();

            settings.Profiles[0].BindingSettings.MatchSpecifications(config.Specifications);

            Assert.Equal(before, JObject.FromObject(settings).ToString());
        }
    }

    // ── Loading them ───────────────────────────────────────────────

    private static Profile Saved(string tablet, string mode) => new() { Tablet = tablet, OutputMode = new PluginSettingStore(typeof(object)) { Path = mode } };

    private static (ProfileSwitchService Service, FakeSettingsCoordinator Settings) Service(Settings? defaults)
    {
        var settings = new FakeSettingsCoordinator();
        return (new ProfileSwitchService(settings, null!, () => null) { DefaultSettings = () => Task.FromResult(defaults) }, settings);
    }

    /// <summary>The same question about unsaved changes as any preset, and "no" changes nothing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoadingThem_AsksFirst(bool goAhead)
    {
        var (service, settings) = Service(Build());
        int asked = 0, announced = 0;
        service.BeforeReplaceAsync = restoring => { Assert.False(restoring); asked++; return Task.FromResult(goAhead); };
        service.SwitchedToDefaults += () => announced++;
        service.Switched += _ => Assert.Fail("the defaults are not a preset with a name");

        Assert.Equal(goAhead, await service.SwitchToDefaultsAsync());

        Assert.Equal(1, asked);
        Assert.Equal(goAhead ? 1 : 0, settings.ApplyCalls);
        Assert.Equal(goAhead ? 1 : 0, announced);
    }

    /// <summary>One the defaults have nothing for keeps its setup, and stays in the list.</summary>
    [Fact]
    public async Task ATabletTheyLeaveOut_KeepsItsSetup()
    {
        var (service, settings) = Service(Build());
        settings.CurrentSettings = new Settings { Profiles = new ProfileCollection { Saved(Unknown, "Its.Own.Mode") } };

        Assert.True(await service.SwitchToDefaultsAsync());

        Assert.Equal([Tablet, Unknown], settings.Applied!.Profiles.Select(p => p.Tablet));
        Assert.Equal("Its.Own.Mode", settings.Applied.Profiles[1].OutputMode.Path);
    }

    [Fact]
    public async Task WhenTheyCantBeMade_ItSaysSo()
    {
        var (service, settings) = Service(null);
        string? failed = null;
        service.SwitchFailed += name => failed = name;

        Assert.False(await service.SwitchToDefaultsAsync());

        Assert.Equal("Default settings", failed);
        Assert.Equal(0, settings.ApplyCalls);
    }

    /// <summary>Every tablet listed, plugged in or not; and a plugged-in one's own description of itself comes before
    /// OTD's list, since it may use a custom configuration.</summary>
    [Fact]
    public async Task TheyCoverPluggedInAndRememberedTablets()
    {
        Assert.SkipUnless(DisplayEnumerator.Enumerate().Count > 0, "no screens here");
        var settings = new FakeSettingsCoordinator
        {
            CurrentSettings = new Settings { Profiles = new ProfileCollection { Saved(Remembered, PenMode) } },
        };
        // Through text, as it comes over the wire: OTD writes its sizes raw, which a token made directly can't be read back from.
        var specs = JObject.Parse(JsonConvert.SerializeObject(Config(Tablet).Specifications));
        specs["Digitizer"]!["Width"] = 111f;
        var device = new FakeDeviceData
        {
            DetectedTablets = [new(Tablet, "", "", "")],
            Tablets = new JArray(new JObject { ["Properties"] = new JObject { ["Name"] = Tablet, ["Specifications"] = specs } }),
        };

        var built = await new DefaultSettings(settings, device, () => Task.FromResult<string?>(PenMode)).BuildAsync();

        Assert.Equal([Remembered, Tablet], built!.Profiles.Select(p => p.Tablet));
        Assert.Equal(111f, built.Profiles[1].AbsoluteModeSettings!.Tablet.X * 2);
    }

    /// <summary>A tablet that was mouse-like on purpose has a note that stops OTA giving it pen output. Under the
    /// defaults the note would be a false health finding; after a revert its absence would undo the choice.</summary>
    [Theory]
    [InlineData("OpenTabletDriver.Desktop.Output.AbsoluteMode", true)]   // the saved settings are mouse-like
    [InlineData(PenMode, false)]                                         // the defaults were saved in between
    public void AMouseLikeTabletsNote_GoesWithTheDefaults_AndComesBackWithTheOldSettings(string revertedTo, bool noted)
    {
        const string name = "Opted Out Tablet";
        var settings = new FakeSettingsCoordinator { CurrentSettings = new Settings { Profiles = new ProfileCollection { Saved(name, PenMode) } } };
        // A store of its own: the app's is shared with every test that runs beside this one.
        string? stored = null;
        var optOuts = new WinInkOptOutSet(() => stored, v => stored = v);
        var defaults = new DefaultSettings(settings, new FakeDeviceData(), () => Task.FromResult<string?>(null), optOuts);
        optOuts.OptOut(name);

        defaults.OnLoaded();
        Assert.False(optOuts.IsOptedOut(name));

        settings.CurrentSettings = new Settings { Profiles = new ProfileCollection { Saved(name, revertedTo) } };
        defaults.OnReverted();
        Assert.Equal(noted, optOuts.IsOptedOut(name));
    }

    // ── The tray ───────────────────────────────────────────────────

    [Fact]
    public void TheTray_OffersThemUnderThePresets_AndAloneWhenThereAreNone()
    {
        var menu = new NativeMenu();
        string Texts() => string.Join(",", menu.Items.Select(i => i is NativeMenuItemSeparator ? "-" : ((NativeMenuItem)i).Header));

        AppTray.FillPresetMenu(menu, ["Inking", "Sketching"], _ => { }, () => { });
        Assert.Equal("Inking,Sketching,-,Default settings", Texts());

        AppTray.FillPresetMenu(menu, [], _ => { }, () => { });
        Assert.Equal("Default settings", Texts());
    }
}
