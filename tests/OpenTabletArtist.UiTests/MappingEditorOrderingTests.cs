using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The Mapping tab's writes, and what it tells the rest of the page (#751). Written against the tablet editor
/// before the mapping editor came out of it, and kept as the guard on it. <c>TabletDetailViewModelTests</c> and
/// <c>RotationSelectionTests</c> already hold the display pick and the rotation; these add:
/// - the size slider: what a burst of edits writes, that a refresh does not move it back while the edit waits
///   (#size-snapback), and Save, Reset and closing;
/// - that loading, adopting another tool's change, and plugging displays in or out never write;
/// - that the Calibration tab hears about a changed mapping;
/// - that the tab's controls reach the mapping.
/// </summary>
[Collection("AppSettingsFile")] // one test changes the units preference, which is app-wide
public class MappingEditorOrderingTests
{
    private static readonly TimeSpan PastDebounce = TimeSpan.FromMilliseconds(700);
    private static readonly (float Width, float Height) Digitizer = (200f, 120f);

    // Both 16:9, so the area that fits either one is 200 × 112.5 mm, centred at (100, 60).
    private static readonly DisplayInfo One = new(1, "Monitor 1", 1920, 1080, 0, 0, IsPrimary: true);
    private static readonly DisplayInfo Two = new(2, "Monitor 2", 2560, 1440, 1920, 0, IsPrimary: false);

    private static async Task Settle(TimeSpan window)
    {
        var until = DateTime.UtcNow + window;
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A tablet mapped to <paramref name="display"/> with an area <paramref name="size"/> of what fits;
    /// with no display, one whose mapping was never set.</summary>
    private static Settings SettingsFor(DisplayInfo? display, float size = 1)
    {
        var profile = new Profile { OutputMode = Tests.TestOtd.Output(), Tablet = "T" };
        profile.AbsoluteModeSettings = new AbsoluteModeSettings
        {
            Display = new AreaSettings(),
            Tablet = new AreaSettings { Width = 200, Height = 112.5f, X = 100, Y = 60 },
        };
        if (display != null)
        {
            DisplayMappingApplier.ApplyToProfile(profile, Digitizer, display, [One, Two]);
            profile.AbsoluteModeSettings.Tablet!.Width *= size;
            profile.AbsoluteModeSettings.Tablet!.Height *= size;
        }
        return new Settings { Profiles = new ProfileCollection { profile } };
    }

    private sealed class Page
    {
        public required TabletDetailViewModel Vm { get; init; }
        public List<Settings> Applies { get; } = [];
        public IReadOnlyList<DisplayInfo> Connected { get; set; } = [One, Two];
        public Func<Task<SettingsApplyOutcome>> Outcome { get; set; } = () => Task.FromResult(SettingsApplyOutcome.Live);
    }

    private static Page Open(Settings settings, params DisplayInfo[] connected)
    {
        Page page = null!;
        IReadOnlyList<DisplayInfo> first = connected.Length > 0 ? connected : [One, Two];
        page = new Page
        {
            Vm = new TabletDetailViewModel(settings.Profiles[0], settings,
                applyAction: s => { page.Applies.Add(s); return page.Outcome(); },
                tabletDigitizer: Digitizer,
                displays: () => page?.Connected ?? first),
        };
        page.Connected = first;
        return page;
    }

    private static AreaSettings Area(Settings s) => s.Profiles[0].AbsoluteModeSettings!.Tablet!;

    // ── The size slider ──

    [AvaloniaFact]
    public async Task SizeEdits_ArePending_HoldTheirPlaceThroughARefresh_ThenAreWrittenOnce()
    {
        var page = Open(SettingsFor(One));
        var vm = page.Vm;
        Assert.Equal(100, vm.Mapping.ActiveAreaSizePercent);

        vm.Mapping.ActiveAreaSizePercent = 80;
        vm.Mapping.ActiveAreaSizePercent = 50;
        Assert.True(vm.HasPendingEdits);
        vm.RefreshDetectionStatus();                    // what the poll does, with the old area still stored
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Equal(50, vm.Mapping.ActiveAreaSizePercent);
        Assert.Empty(page.Applies);

        await Settle(PastDebounce);

        var area = Area(Assert.Single(page.Applies));
        Assert.Equal(100, area.Width, 2);
        Assert.Equal(56.25, area.Height, 2);
        Assert.Equal((100f, 60f), (area.X, area.Y));    // about the same centre
        Assert.Equal(50, vm.Mapping.ActiveAreaSizePercent);
        Assert.False(vm.HasPendingEdits);

        // The edit is over, so the stored area moves the slider again.
        area.Width = 60; area.Height = 33.75f;
        vm.RefreshDetectionStatus();
        Assert.Equal(30, vm.Mapping.ActiveAreaSizePercent);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Save_WritesAHeldSizeEdit_Reset_PutsTheStoredSizeBack_Closing_DropsIt()
    {
        var saved = Open(SettingsFor(One));
        saved.Vm.Mapping.ActiveAreaSizePercent = 50;
        await saved.Vm.FlushPendingEditsAsync();
        Assert.Equal(100, Area(Assert.Single(saved.Applies)).Width, 2);
        saved.Vm.Dispose();

        var reset = Open(SettingsFor(One));
        reset.Vm.Mapping.ActiveAreaSizePercent = 50;
        reset.Vm.ResetPendingEdits();
        Assert.Equal(100, reset.Vm.Mapping.ActiveAreaSizePercent);
        Assert.False(reset.Vm.HasPendingEdits);

        var closed = Open(SettingsFor(One));
        closed.Vm.Mapping.ActiveAreaSizePercent = 50;
        closed.Vm.Dispose();

        await Settle(PastDebounce);
        Assert.Empty(reset.Applies);
        Assert.Empty(closed.Applies);
        reset.Vm.Dispose();
    }

    /// <summary>With no display to fit to, a size means nothing: the edit ends without writing, and the slider
    /// follows the stored area again once there is one.</summary>
    [AvaloniaFact]
    public async Task ASizeEdit_WithNoMappedDisplay_WritesNothing_AndDoesNotStickPending()
    {
        var settings = SettingsFor(Two, size: 0.5f);
        var page = Open(settings, One);                 // Two, the mapped one, is unplugged
        page.Vm.Mapping.ActiveAreaSizePercent = 80;
        await Settle(PastDebounce);
        Assert.Empty(page.Applies);
        Assert.False(page.Vm.HasPendingEdits);

        page.Connected = [One, Two];
        page.Vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Equal(50, page.Vm.Mapping.ActiveAreaSizePercent);
        page.Vm.Dispose();
    }

    /// <summary>A drag on the diagram changes the profile before the apply is awaited, so a refresh while it is
    /// in flight reads the new area (#607).</summary>
    [AvaloniaFact]
    public async Task ADragOnTheDiagram_IsInTheProfile_WhileItsApplyRuns()
    {
        var settings = SettingsFor(One);
        var page = Open(settings);
        var hold = new TaskCompletionSource<SettingsApplyOutcome>();
        page.Outcome = () => hold.Task;

        var commit = page.Vm.Mapping.CommitActiveArea(100, 56.25, 60, 40);
        Assert.Equal((100f, 56.25f, 60f, 40f), (Area(settings).Width, Area(settings).Height, Area(settings).X, Area(settings).Y));
        page.Vm.RefreshDetectionStatus();
        Assert.Equal(50, page.Vm.Mapping.ActiveAreaSizePercent);

        hold.SetResult(SettingsApplyOutcome.Live);
        await commit;
        Assert.Equal((60f, 40f), (page.Vm.Mapping.TabletArea!.EffCenterX, page.Vm.Mapping.TabletArea.EffCenterY));
        Assert.Single(page.Applies);
        page.Vm.Dispose();
    }

    // ── Loads never write ──

    [AvaloniaFact]
    public async Task OpeningAndAdopting_ShowWhatIsStored_AndWriteNothing()
    {
        // Never mapped: the primary is picked as a starting point. Nobody asked for it, so it is not applied.
        var unmapped = Open(SettingsFor(null));
        Assert.Equal(1, unmapped.Vm.Mapping.SelectedDisplayNumber);

        var page = Open(SettingsFor(One, size: 0.5f));
        Assert.Equal(1, page.Vm.Mapping.SelectedDisplayNumber);
        Assert.Equal(50, page.Vm.Mapping.ActiveAreaSizePercent);

        var elsewhere = SettingsFor(Two, size: 0.3f);
        page.Vm.ReconcileExternalChange(elsewhere, elsewhere.Profiles[0]);
        Assert.Equal(2, page.Vm.Mapping.SelectedDisplayNumber);
        Assert.Equal(30, page.Vm.Mapping.ActiveAreaSizePercent);

        var cleared = SettingsFor(null);
        page.Vm.ReconcileExternalChange(cleared, cleared.Profiles[0]);
        Assert.Equal(1, page.Vm.Mapping.SelectedDisplayNumber);

        await Settle(PastDebounce);
        Assert.Empty(unmapped.Applies);
        Assert.Empty(page.Applies);
        Assert.False(page.Vm.HasPendingEdits);
        unmapped.Vm.Dispose();
        page.Vm.Dispose();
    }

    [AvaloniaFact]
    public async Task PluggingDisplaysInAndOut_NeverRemapsTheTablet()
    {
        var page = Open(SettingsFor(Two));
        var vm = page.Vm;
        Assert.Equal(2, vm.Mapping.SelectedDisplayNumber);
        Assert.False(vm.Mapping.ShowMappingOffScreen);

        page.Connected = [One];
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Null(vm.Mapping.SelectedDisplayNumber);          // not a pick of the display that is left
        Assert.True(vm.Mapping.ShowMappingOffScreen);
        Assert.NotEqual("", vm.Mapping.MappingValidityText);

        page.Connected = [One, Two];
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Equal(2, vm.Mapping.SelectedDisplayNumber);
        Assert.False(vm.Mapping.ShowMappingOffScreen);
        Assert.Equal("", vm.Mapping.MappingValidityText);

        // Never mapped, and the display it offered goes away: it offers the next one, and still writes nothing.
        var unmapped = Open(SettingsFor(null));
        unmapped.Connected = [Two];
        unmapped.Vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Equal(2, unmapped.Vm.Mapping.SelectedDisplayNumber);

        await Settle(PastDebounce);
        Assert.Empty(page.Applies);
        Assert.Empty(unmapped.Applies);
        vm.Dispose();
        unmapped.Vm.Dispose();
    }

    // ── What the Calibration tab hears ──

    /// <summary>Calibration runs on the mapped display and draws the tablet's own shape, so a pick, a rotation and
    /// a hot-plug all have to reach it.</summary>
    [AvaloniaFact]
    public void TheCalibrationTab_HearsAboutThePick_TheRotationAndAHotPlug()
    {
        var page = Open(SettingsFor(One));
        var vm = page.Vm;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Mapping.SelectedDisplayNumber = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, vm.CalibrationDisplay?.Number);
        Assert.Contains("Display 2 (Monitor 2)", vm.CalibrationDisplayText);
        Assert.Contains(nameof(vm.CalibrationDisplayText), raised);

        raised.Clear();
        Assert.Equal(new Avalonia.Size(200, 120), vm.CalibrationTabletShape);
        vm.Mapping.SelectedRotation = vm.Mapping.RotationOptions.Single(o => o.Degrees == 90);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Avalonia.Size(120, 200), vm.CalibrationTabletShape);
        Assert.Contains(nameof(vm.CalibrationTabletShape), raised);

        raised.Clear();
        page.Connected = [One];
        vm.Mapping.RefreshDisplaysCommand.Execute(null);
        Assert.Null(vm.CalibrationDisplay);
        Assert.Contains(nameof(vm.CalibrationDisplay), raised);
        Assert.Contains(nameof(vm.CanRunCalibration), raised);
        vm.Dispose();
    }

    // ── The tab itself ──

    /// <summary>The tab's controls reach the mapping. Bindings are reflection-based, so one left on an old name
    /// shows nothing rather than failing the build: check each.</summary>
    [AvaloniaFact]
    public async Task TheMappingTab_BindsItsControls()
    {
        UnitsSettings.Set(MeasurementUnits.Metric);
        var page = Open(SettingsFor(One, size: 0.5f));
        var vm = page.Vm;
        vm.RequestTab(TabletDetailTab.DisplayMapping);
        using var errors = BindingErrors.Capture();
        var view = new TabletDetailView { DataContext = vm };
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            errors.AssertNone("the Mapping tab");

            var screens = view.GetVisualDescendants().OfType<ScreenMappingDiagram>().Single();
            Assert.Equal([One, Two], screens.Displays);
            Assert.Equal(1, screens.SelectedNumber);
            Assert.Same(vm.Mapping.TabletArea, screens.Area);
            Assert.Equal(new MappedOutputArea(0, 0, 1920, 1080), screens.MappedOutput);
            Assert.Equal(DisplayMappingValidity.Clean, screens.MappingValidity);
            var area = view.FindControl<ActiveAreaDiagram>("ActiveAreaDiagramControl")!;
            Assert.Same(vm.Mapping.TabletArea, area.Area);
            Assert.True(area.IsEffectivelyVisible);
            Assert.NotNull(view.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, "Display Settings")).Command);
            var slider = view.GetVisualDescendants().OfType<Slider>().Single(s => s.IsEffectivelyVisible);
            Assert.Equal(50, slider.Value);

            List<string> Texts() => view.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
            var texts = Texts();
            // Size, then the active area's share, both sizes, both diagonals and both ratios.
            string Length(double mm) => TabletAboutInfo.FormatLength(mm, MeasurementUnits.Metric);
            string Size(double w, double h) => TabletAboutInfo.FormatSize(w, h, MeasurementUnits.Metric);
            string[] metric = ["50.0%", "23.4%", Size(200, 120), Size(100, 56.25),
                Length(Math.Sqrt(200 * 200 + 120 * 120)), Length(Math.Sqrt(100 * 100 + 56.25 * 56.25)), "1.667", "1.778"];
            Assert.All(metric, m => Assert.Contains(m, texts));
            Assert.Contains(One.DisplayTitleWithPrimary, texts);
            Assert.DoesNotContain(texts, t => t.StartsWith("This tablet isn't mapped to a single"));

            // The units preference reprints the lengths.
            UnitsSettings.Set(MeasurementUnits.Imperial);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(Texts(), t => t.EndsWith(" mm"));
            UnitsSettings.Set(MeasurementUnits.Metric);

            // Picks and drags made on the controls come back.
            slider.Value = 80;
            Assert.Equal(80, vm.Mapping.ActiveAreaSizePercent);
            await Settle(PastDebounce);
            Assert.Equal(160, Area(Assert.Single(page.Applies)).Width, 2);
            screens.SelectedNumber = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, page.Applies.Count);
            Assert.Equal(2, vm.Mapping.SelectedDisplayNumber);

            // A mapping that is on no one display is said, and drawn.
            var custom = SettingsFor(One);
            custom.Profiles[0].AbsoluteModeSettings!.Display!.Width = 900;
            vm.ReconcileExternalChange(custom, custom.Profiles[0]);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(Texts(), t => t.StartsWith("This tablet isn't mapped to a single"));
            Assert.Equal(DisplayMappingValidity.Custom, screens.MappingValidity);

            page.Connected = [Two with { X = 0, IsPrimary = true, Width = 800, Height = 600 }];
            vm.Mapping.RefreshDisplaysCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(Texts(), t => t.StartsWith("This tablet's mapped area extends beyond"));
            errors.AssertNone("the Mapping tab, after edits");
        }
        finally
        {
            UnitsSettings.Set(MeasurementUnits.Metric);
            window.Close();
            vm.Dispose();
        }
    }
}
