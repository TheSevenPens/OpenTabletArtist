using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>A new tablet goes to the primary display, and one somebody has set up is left alone.</summary>
[Collection(DisplayEnumeratorCollection.Name)]
public sealed class TabletAutoMapperTests : IDisposable
{
    private const string Tablet = "New Tablet";
    private static readonly (float Width, float Height) Digitizer = (224f, 148f);

    // Two large displays side by side and a small one below: the box round them has corners with no display.
    private static readonly DisplayInfo[] Three =
    [
        new(1, "Below", 1920, 1080, 2282, 2160, IsPrimary: false),
        new(2, "Left", 3840, 2160, 0, 0, IsPrimary: true),
        new(3, "Right", 3840, 2160, 3840, 0, IsPrimary: false),
    ];

    private sealed class Screens(DisplayInfo[] displays) : IDisplayEnumerator
    {
        public IReadOnlyList<DisplayInfo> Enumerate() => displays;
    }

    private readonly FakeSettingsCoordinator _settings = new();
    private readonly FakeDeviceData _device = new();
    private readonly FakeConnectionState _connection = new() { IsConnected = true, Ownership = DaemonOwnership.Owned };
    private string _seen = "";

    public TabletAutoMapperTests()
    {
        DisplayEnumerator.Use(new Screens(Three));
        _device.DetectedTablets = [new DetectedTablet(Tablet, "", "", "")];
        _device.Digitizers[Tablet] = Digitizer;
        Hold(DriverDefault());
    }

    public void Dispose() => DisplayEnumerator.Use(null);

    private TabletAutoMapper Mapper() => new(_settings, _device, _connection, () => _seen, v => _seen = v);

    private void Hold(params Profile[] profiles) =>
        _settings.CurrentSettings = new Settings { Profiles = new ProfileCollection(profiles) };

    private static Profile Mapped(AreaSettings display, AreaSettings? tablet = null, string name = Tablet) => new()
    {
        Tablet = name,
        OutputMode = TestOtd.Output(),
        AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = display,
            Tablet = tablet ?? new AreaSettings { Width = 224, Height = 148, X = 112, Y = 74 },
        },
    };

    /// <summary>What OTD gave a PTH-660 on this desktop, read from its log.</summary>
    private static Profile DriverDefault(string name = Tablet) =>
        Mapped(new AreaSettings { Width = 7680, Height = 3240, X = 3840, Y = 1620 }, name: name);

    private DisplayInfo? MappedTo() => DisplayMappingApplier.CurrentlyMapped(_settings.Applied!.Profiles[0], Three);

    [Fact]
    public async Task ANewTablet_IsMappedToThePrimaryDisplay_Undistorted()
    {
        await Mapper().MapNewTabletsAsync();

        Assert.Equal(2, MappedTo()?.Number);
        var area = _settings.Applied!.Profiles[0].AbsoluteModeSettings!;
        Assert.Equal(area.Display.Width / area.Display.Height, area.Tablet.Width / area.Tablet.Height, 2);
        Assert.Equal(Tablet, _seen);
    }

    public static TheoryData<float, float, float, float, float, float> Chosen => new()
    {
        { 7680, 2160, 3840, 1080, 224, 0 },     // the two large displays
        { 1920, 1080, 960, 540, 224, 0 },       // a quarter of one
        { 7680, 3240, 3840, 1620, 200, 0 },     // everything, from part of the tablet
        { 7680, 3240, 3840, 1620, 224, 180 },   // everything, turned
        { 7680, 3240, 3900, 1620, 224, 0 },     // everything, moved
    };

    /// <summary>The first time OTA meets a tablet somebody set up in OTD's own window.</summary>
    [Theory]
    [MemberData(nameof(Chosen))]
    public async Task AnAreaSomebodyChose_IsLeftAlone(float w, float h, float x, float y, float tabletWidth, float rotation)
    {
        Hold(Mapped(new AreaSettings { Width = w, Height = h, X = x, Y = y },
            new AreaSettings { Width = tabletWidth, Height = 148, X = 112, Y = 74, Rotation = rotation }));
        await Mapper().MapNewTabletsAsync();
        Assert.Equal(0, _settings.ApplyCalls);
        Assert.Equal(Tablet, _seen);
    }

    [Fact]
    public async Task ItActsOncePerTablet()
    {
        var mapper = Mapper();
        await mapper.MapNewTabletsAsync();
        Hold(DriverDefault());                  // spread over everything since, and on purpose
        await mapper.MapNewTabletsAsync();
        await Mapper().MapNewTabletsAsync();    // and after a restart
        Assert.Equal(1, _settings.ApplyCalls);
    }

    [Fact]
    public async Task AForgottenTablet_IsNewWhenItComesBack()
    {
        _seen = Tablet;
        var mapper = Mapper();
        Hold(DriverDefault("Another"));         // gone from the settings: forgotten unplugged, or reset in OTD
        await mapper.MapNewTabletsAsync();
        Assert.Equal("", _seen);

        Hold(DriverDefault("Another"), DriverDefault());
        await mapper.MapNewTabletsAsync();
        Assert.Equal(2, DisplayMappingApplier.CurrentlyMapped(_settings.Applied!.Profiles[1], Three)?.Number);
        Assert.Null(DisplayMappingApplier.CurrentlyMapped(_settings.Applied!.Profiles[0], Three)); // not plugged in
    }

    [Fact]
    public async Task AConnectedTabletBeingForgotten_IsNewAtOnce()
    {
        _seen = Tablet;
        var mapper = Mapper();
        mapper.Forget(Tablet);
        Assert.Equal("", _seen);
        await mapper.MapNewTabletsAsync();
        Assert.Equal(1, _settings.ApplyCalls);
    }

    [Fact]
    public async Task ARefusedApply_IsTriedAgain()
    {
        _settings.DaemonAccepts = false;
        var mapper = Mapper();
        await mapper.MapNewTabletsAsync();
        Assert.Equal("", _seen);

        _settings.DaemonAccepts = true;
        Hold(DriverDefault());
        await mapper.MapNewTabletsAsync();
        Assert.Equal(2, _settings.ApplyCalls);
        Assert.Equal(Tablet, _seen);
    }

    [Fact]
    public async Task ItLeavesADaemonThatIsNotOurs_AndASingleDisplay_Alone()
    {
        _connection.Ownership = DaemonOwnership.External;
        await Mapper().MapNewTabletsAsync();
        Assert.Equal((0, ""), (_settings.ApplyCalls, _seen));

        _connection.Ownership = DaemonOwnership.Owned;
        DisplayEnumerator.Use(new Screens([Three[1]]));
        Hold(Mapped(new AreaSettings { Width = 3840, Height = 2160, X = 1920, Y = 1080 }));
        await Mapper().MapNewTabletsAsync();
        Assert.Equal(0, _settings.ApplyCalls);
    }
}
