using System.Collections.Generic;
using System.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletDriver.Desktop.Profiles;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The Display toggle tab's editor (#751), on its own: what it shows for the displays connected now, that each
/// edit is saved for this tablet at once, and which stop it marks. The tab drawn around it is covered by the UI
/// suite's DisplayToggleTabTests.
/// </summary>
[Collection("AppSettingsFile")]
public class DisplayToggleEditorTests
{
    private const string Tablet = "Display Toggle Editor Test Tablet";

    private static readonly DisplayInfo One = new(1, "Monitor 1", 1920, 1080, 0, 0, IsPrimary: true);
    private static readonly DisplayInfo Two = new(2, "Monitor 2", 2560, 1440, 1920, 0, IsPrimary: false);
    private static readonly DisplayInfo Three = new(3, "Monitor 3", 1920, 1080, 4480, 0, IsPrimary: false);

    private IReadOnlyList<DisplayInfo> _displays = [One, Two];
    private int? _picked;
    private Profile _profile = NewProfile();

    public DisplayToggleEditorTests() => DisplayToggleSettings.Reset(Tablet);

    private DisplayToggleEditor NewEditor() => new(Tablet, () => _displays, () => _picked, () => _profile);

    private static Profile NewProfile(DisplayInfo? mappedTo = null, IReadOnlyList<DisplayInfo>? displays = null)
    {
        var profile = new Profile
        {
            OutputMode = TestOtd.Output(),
            Tablet = Tablet,
            AbsoluteModeSettings = new AbsoluteModeSettings
            {
                Display = new AreaSettings(),
                Tablet = new AreaSettings { Width = 200, Height = 120, X = 100, Y = 60 },
            },
        };
        if (mappedTo != null) DisplayMappingApplier.ApplyToProfile(profile, (200f, 120f), mappedTo, displays ?? [One, Two]);
        return profile;
    }

    [Fact]
    public void ByDefault_EachConnectedDisplayIsAStop()
    {
        var editor = NewEditor();

        Assert.Equal(new[] { 1, 2 }, editor.StopNumbers);
        Assert.Equal("Display 1 → Display 2 → Display 1", editor.CycleText);
        Assert.True(editor.HasStops);
        Assert.False(editor.NeedsMoreStops);

        _displays = [One, Two, Three];
        Assert.Equal(new[] { 1, 2, 3 }, editor.StopNumbers);
    }

    [Fact]
    public void OneDisplay_HasNothingToArrange_AndSaysWhy()
    {
        _displays = [One];
        var editor = NewEditor();

        Assert.False(editor.HasStops);
        Assert.False(editor.NeedsMoreStops); // the page says why instead of asking for more
        Assert.StartsWith("Only one display is connected", editor.CycleText);
    }

    [Fact]
    public void EachEdit_IsSavedForThisTabletAtOnce()
    {
        var editor = NewEditor();

        editor.ToggleStopCommand.Execute(DisplayToggleStops.AllDisplaysNumber);
        Assert.Equal(new[] { 1, 2, 0 }, DisplayToggleSettings.StopOrder(Tablet));

        editor.PlaceStopCommand.Execute(new DisplayTogglePlacement(2, 0));
        Assert.Equal(new[] { 2, 1, 0 }, DisplayToggleSettings.StopOrder(Tablet));

        editor.RemoveStopCommand.Execute(1);
        Assert.Equal(new[] { 2, 0 }, DisplayToggleSettings.StopOrder(Tablet));

        editor.ToggleStopCommand.Execute(DisplayToggleStops.AllDisplaysNumber);
        Assert.Equal(new[] { 2 }, DisplayToggleSettings.StopOrder(Tablet));
        Assert.True(editor.NeedsMoreStops);
        Assert.Equal("Display 2 only.", editor.CycleText);

        editor.ClearCommand.Execute(null);
        Assert.Empty(DisplayToggleSettings.StopOrder(Tablet)!);
        Assert.Equal("The cycle is empty.", editor.CycleText);

        editor.ResetCommand.Execute(null);
        Assert.Null(DisplayToggleSettings.StopOrder(Tablet));
        Assert.Equal(new[] { 1, 2 }, editor.StopNumbers);
    }

    [Fact]
    public void AnEdit_TellsTheTabWhatChanged()
    {
        var editor = NewEditor();
        var raised = new List<string?>();
        editor.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        editor.ClearCommand.Execute(null);

        Assert.Contains(nameof(DisplayToggleEditor.StopNumbers), raised);
        Assert.Contains(nameof(DisplayToggleEditor.CycleText), raised);
        Assert.Contains(nameof(DisplayToggleEditor.NeedsMoreStops), raised);
        Assert.Contains(nameof(DisplayToggleEditor.CurrentStop), raised);
    }

    [Fact]
    public void Refresh_TellsTheTabEverythingMayHaveChanged()
    {
        var editor = NewEditor();
        var raised = new HashSet<string?>();
        editor.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        editor.Refresh();

        Assert.Equal(
            new HashSet<string?>
            {
                nameof(DisplayToggleEditor.HasStops), nameof(DisplayToggleEditor.StopNumbers),
                nameof(DisplayToggleEditor.CycleText), nameof(DisplayToggleEditor.NeedsMoreStops),
                nameof(DisplayToggleEditor.CurrentStop),
            },
            raised);
    }

    [Fact]
    public void CurrentStop_IsTheDisplayPickedOnTheMappingTab_ReadLive()
    {
        _profile = NewProfile(mappedTo: One);
        var editor = NewEditor();

        _picked = 2; // a pick moves the strip before the profile is written
        Assert.Equal(2, editor.CurrentStop);

        _picked = 1;
        Assert.Equal(1, editor.CurrentStop);

        _picked = 3; // not connected: not a stop
        Assert.Null(editor.CurrentStop);
    }

    [Fact]
    public void CurrentStop_IsAllDisplays_OnlyWhileTheCycleStopsThere()
    {
        _profile = NewProfile(mappedTo: DisplayToggleStops.AllDisplays([One, Two]));
        DisplayToggleSettings.SetStopOrder(Tablet, [0, 1, 2]);
        var editor = NewEditor();

        Assert.Equal(DisplayToggleStops.AllDisplaysNumber, editor.CurrentStop);

        editor.RemoveStopCommand.Execute(DisplayToggleStops.AllDisplaysNumber);
        Assert.Null(editor.CurrentStop);
    }

    [Fact]
    public void CurrentStop_IsNone_ForACustomArea()
    {
        var editor = NewEditor(); // the profile's display area is not any display, and nothing is picked

        Assert.Null(editor.CurrentStop);
    }
}
