using System.Linq;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>The tablet page's filters tab (#1049): the filters of the tablet in the switcher, which are part of its
/// profile (#1052). A developer view, hidden until the app page's dev tab turns it on.</summary>
// One of these switches a developer setting, which is written to the app settings file; see TestAppDataRootTests.
[Collection("AppSettingsFile")]
public class FilterCardTests
{
    private static readonly PenDynamicsSettings SoftCurve =
        new(new PressureCurveSettings(0.4, 0, 1, 0, 1, PressureMinApproach.Clamp), 0, 0, true);

    private static TabletDetailViewModel Vm(bool dynamics, bool? hover = null)
    {
        const string tablet = "Wacom PTK-870";
        var settings = new Settings { Profiles = new ProfileCollection { new Profile { OutputMode = TestOtd.Output(), Tablet = tablet } } };
        if (dynamics) PressureCurveProfile.Write(settings, tablet, SoftCurve, enable: true);
        if (hover is { } enabled) HoverProfile.Write(settings, tablet, 127, enabled, false);
        return new TabletDetailViewModel(settings.Profiles.First(), settings);
    }

    [Fact]
    public void AFilterIsNamedForWhatItIs_AndSaidToBeOnOrOff()
    {
        var cards = Vm(dynamics: true, hover: false).Filters.ToDictionary(f => f.Title);

        Assert.Equal(2, cards.Count);
        Assert.Equal("Enabled", cards["Pen Dynamics"].StatusText);
        Assert.Equal("Disabled", cards["Hover Limit"].StatusText);
        Assert.EndsWith("DynamicsFilter", cards["Pen Dynamics"].FullPath);
        Assert.False(cards["Pen Dynamics"].IsLegacy);
    }

    [Fact]
    public void ATabletWithNoFilters_HasNone()
    {
        Assert.False(Vm(dynamics: false).HasFilters);
        Assert.True(Vm(dynamics: true).HasFilters);
    }

    [Fact]
    public void TheTab_IsHidden_UntilTheDeveloperSettingTurnsItOn_AndFollowsItLive()
    {
        var was = DeveloperSettings.Instance.ShowFiltersTab;
        try
        {
            DeveloperSettings.Instance.ShowFiltersTab = false;
            var vm = Vm(dynamics: true);
            Assert.False(vm.ShowFiltersTab);
            var raised = 0;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.ShowFiltersTab)) raised++; };

            DeveloperSettings.Instance.ShowFiltersTab = true;

            Assert.True(vm.ShowFiltersTab);
            Assert.Equal(1, raised);
        }
        finally { DeveloperSettings.Instance.ShowFiltersTab = was; }
    }
}
