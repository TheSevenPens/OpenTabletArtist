using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The Mapping tab's Rotation in Mouse-like (Relative) mode. OTD keeps a separate rotation for relative
/// modes, which OTA never wrote, so a turned tablet moved the pointer as if it were not turned (#1117).
/// </summary>
public class RelativeRotationTests
{
    private const string Absolute = "OpenTabletDriver.Desktop.Output.AbsoluteMode";
    private const string Relative = "OpenTabletDriver.Desktop.Output.RelativeMode";
    private const string WinInkRelative = "VoiDPlugins.OutputMode.WinInkRelativeMode";

    private static Profile Make(string mode, float tabletRotation, float? relativeRotation)
    {
        var output = TestOtd.Output();
        output.Path = mode;
        return new Profile
        {
            Tablet = "T",
            OutputMode = output,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 152, Height = 95, X = 76, Y = 47.5f, Rotation = tabletRotation },
            },
            RelativeModeSettings = relativeRotation is { } r
                ? new RelativeModeSettings { XSensitivity = 7, YSensitivity = 8, RelativeRotation = r }
                : null,
        };
    }

    private static Profile Prepared(Profile profile)
    {
        OtaSettingsPolicy.Prepare(new Settings { Profiles = new ProfileCollection { profile } }, ownedDaemon: false);
        return profile;
    }

    [Theory]
    [InlineData(Absolute)]
    [InlineData(Relative)]
    public void ChoosingARotation_SetsItForBothModes(string mode)
    {
        var p = Make(mode, 0, 0);
        DisplayMappingApplier.ApplyRotation(p, (152f, 95f), 180, []);
        Assert.Equal(180f, p.AbsoluteModeSettings!.Tablet.Rotation);
        Assert.Equal(180f, p.RelativeModeSettings!.RelativeRotation);
        Assert.Equal(7f, p.RelativeModeSettings.XSensitivity); // the rest of the relative settings are kept
    }

    [Fact]
    public void ChoosingNone_ClearsTheRelativeRotationToo()
    {
        var p = Make(Relative, 180, 180);
        DisplayMappingApplier.ApplyRotation(p, (152f, 95f), 0, []);
        Assert.Equal(0f, p.RelativeModeSettings!.RelativeRotation);
    }

    /// <summary>A tablet turned before this was fixed, or turned and then switched to Mouse-like.</summary>
    [Theory]
    [InlineData(Relative, 180f, 180f)]
    [InlineData(WinInkRelative, 90f, 90f)]
    [InlineData(Relative, -90f, 270f)]
    public void ARelativeProfile_WithNoRotationOfItsOwn_TakesTheTablets(string mode, float tablet, float expected) =>
        Assert.Equal(expected, Prepared(Make(mode, tablet, 0)).RelativeModeSettings!.RelativeRotation);

    [Fact]
    public void ARelativeProfile_MissingItsSettings_GetsDefaultsWithTheRotation()
    {
        var relative = Prepared(Make(Relative, 180, null)).RelativeModeSettings!;
        Assert.Equal(180f, relative.RelativeRotation);
        Assert.Equal(RelativeModeSettings.GetDefaults().XSensitivity, relative.XSensitivity);
    }

    /// <summary>An angle set on purpose in OTD's own UI survives an unrelated OTA edit.</summary>
    [Fact]
    public void ARelativeRotationSetElsewhere_IsKept() =>
        Assert.Equal(15f, Prepared(Make(Relative, 180, 15)).RelativeModeSettings!.RelativeRotation);

    [Fact]
    public void AnAbsoluteProfile_IsLeftAlone()
    {
        Assert.Equal(0f, Prepared(Make(Absolute, 180, 0)).RelativeModeSettings!.RelativeRotation);
        Assert.Null(Prepared(Make(Absolute, 180, null)).RelativeModeSettings);
    }
}
