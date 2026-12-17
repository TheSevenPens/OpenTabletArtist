using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using OpenTabletArtist.Controls;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

/// <summary>
/// Hosts a single tablet's tabbed settings (DataContext is a <see cref="TabletDetailViewModel"/>).
/// Owns the view-side lifecycle: stream the live device reports only while a live tab (Buttons /
/// Wheels) is visible (#102), refresh the display list when monitors change (#95), and deep-link to
/// the tab that carries a health-issue fix. Scoped to the view's attach/detach.
/// </summary>
public partial class TabletDetailView : UserControl, ITabbedContent
{
    private Screens? _screens;

    public TabletDetailView()
    {
        InitializeComponent();
    }

    private TabletDetailViewModel? Vm => DataContext as TabletDetailViewModel;

    /// <summary>The tab rail's currently-visible tab buttons, in order (#437: the screenshot sweep checks
    /// each in turn to capture every sub-tab of a connected tablet).</summary>
    public IReadOnlyList<RadioButton> VisibleTabButtons() =>
        TabRail.Children.OfType<RadioButton>().Where(r => r.IsVisible).ToList();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Health-issue "Fix" deep-link: open on the tab that carries the fix (e.g. Display Mapping for an
        // off-screen mapping) instead of the default About tab. Also handle a request that arrives while
        // the page is already shown (re-navigation wouldn't re-attach the view).
        if (Vm != null) Vm.TabRequested += OnTabRequested;
        if (Vm?.ConsumePendingTab() is { } pending) SelectTab(pending);

        _screens = TopLevel.GetTopLevel(this)?.Screens;
        if (_screens != null) _screens.Changed += OnScreensChanged;
        // The view model outlives this view (the shell keeps one per tablet) but is only told about display
        // changes while the view is attached, so a change made while another page was showing would
        // otherwise still be listed here. Subscribe first, then read, so nothing falls between the two.
        Vm?.Mapping.RefreshDisplaysCommand.Execute(null);
        // Live device-report stream feeds the aux-button highlight (Buttons tab) and the wheel gauge
        // (Wheels tab), so watch those tabs.
        ButtonsTab.IsCheckedChanged += OnLiveTabChanged;
        WheelsTab.IsCheckedChanged += OnLiveTabChanged;
        UpdateLiveInput(); // start now if we opened on a live tab
        DiagnosticsTab.IsCheckedChanged += OnDiagnosticsTabChanged;
        foreach (var tab in TabRail.Children) tab.PropertyChanged += OnTabPropertyChanged;

        // Interactive active-area edits from the diagram → persist through the VM (#199).
        ActiveAreaDiagramControl.AreaCommitted += OnActiveAreaCommitted;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Vm != null) Vm.TabRequested -= OnTabRequested;
        if (_screens != null) { _screens.Changed -= OnScreensChanged; _screens = null; }
        DiagnosticsTab.IsCheckedChanged -= OnDiagnosticsTabChanged;
        foreach (var tab in TabRail.Children) tab.PropertyChanged -= OnTabPropertyChanged;
        ButtonsTab.IsCheckedChanged -= OnLiveTabChanged;
        WheelsTab.IsCheckedChanged -= OnLiveTabChanged;
        ActiveAreaDiagramControl.AreaCommitted -= OnActiveAreaCommitted;
        Vm?.StopLiveInput();
    }

    private void OnActiveAreaCommitted(object? sender, ActiveAreaEdit e) =>
        _ = Vm?.Mapping.CommitActiveArea(e.Width, e.Height, e.CenterX, e.CenterY);

    // Calibration report moved off the tab into a dialog (#500/#501): open it over this window, bound to
    // the same results the tab shows.
    private void OnViewCalibrationReport(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && TopLevel.GetTopLevel(this) is Window owner)
            _ = CalibrationReportDialog.ShowAsync(owner, vm.CalibrationResults);
    }

    /// <summary>Start the density picked in the calibrate button's flyout, and close it behind you.
    /// A Click handler rather than a Command binding: the flyout's contents live in a popup outside this
    /// view's visual tree, so <c>$parent[ItemsControl]</c> cannot reach the page's command from in
    /// there — the same reason the preset rows use handlers.</summary>
    private void OnStartCalibrationChoice(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CalibrationModeChoice choice }) return;
        CalibrateChevron.Flyout?.Hide(); // the flyout this button lives in belongs to the chevron
        Vm?.StartCalibrationCommand.Execute(choice);
    }

    private static readonly FilePickerFileType CalibrationFileType =
        new("Calibration") { Patterns = new[] { "*.json" } };

    // #545: export/import this tablet's calibration. The VM builds/consumes the JSON (pure); the file
    // picker lives here because it needs the window's StorageProvider.
    private async void OnExportCalibration(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;

        var json = vm.BuildCaptureJson();
        if (json is null) return; // vm set CaptureStatus explaining why

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export calibration",
            SuggestedFileName = vm.SuggestedCaptureFileName,
            DefaultExtension = "json",
            FileTypeChoices = new[] { CalibrationFileType },
        });

        var path = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return; // cancelled

        try
        {
            await File.WriteAllTextAsync(path, json);
            vm.NoteCaptureExported(path);
        }
        catch (Exception ex)
        {
            vm.CaptureStatus = $"Couldn't write the file: {ex.Message}";
        }
    }

    private async void OnImportCalibration(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import calibration",
            AllowMultiple = false,
            FileTypeFilter = new[] { CalibrationFileType },
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return; // cancelled

        try
        {
            var json = await File.ReadAllTextAsync(path);
            await vm.ImportCalibrationAsync(json, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            vm.CaptureStatus = $"Couldn't read the file: {ex.Message}";
        }
    }

    private void OnScreensChanged(object? sender, EventArgs e) =>
        Vm?.Mapping.RefreshDisplaysCommand.Execute(null);

    // A deep-link arriving while the page is already shown — clear the pending flag (we're handling it
    // live) and switch tabs.
    private void OnTabRequested(TabletDetailTab tab)
    {
        Vm?.ConsumePendingTab();
        SelectTab(tab);
    }

    // Check the RadioButton for a deep-linked tab. Its content ScrollViewer is gated on IsChecked, so
    // checking the tab shows it (and unchecks whatever was selected — they share the rail's group).
    private void SelectTab(TabletDetailTab tab)
    {
        switch (tab)
        {
            case TabletDetailTab.DisplayMapping: MappingTab.IsChecked = true; break;
            case TabletDetailTab.About: AboutTab.IsChecked = true; break;
            case TabletDetailTab.Output: OutputTab.IsChecked = true; break;
            // The other tabs are the pen page's, and handled there.
        }
    }

    // A tab can go while it is open: mapping when a preset's hotkey puts the tablet on Mouse-like movement, or a
    // developer tab when it is turned off. Its content would stay, or the page would be left empty.
    private void OnTabPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is RadioButton { IsVisible: false, IsChecked: true })
            AboutTab.IsChecked = true;
    }

    // The diagnostics stream is started by hand on its tab, and must not go on once the tab is left: the driver
    // copies every report while it runs. The shell stops it when the whole page is left.
    private void OnDiagnosticsTabChanged(object? sender, RoutedEventArgs e)
    {
        if (DiagnosticsTab.IsChecked != true) _ = Vm?.Diagnostics?.StopDebuggingAsync();
    }

    private void OnLiveTabChanged(object? sender, RoutedEventArgs e) => UpdateLiveInput();

    private void UpdateLiveInput()
    {
        if (Vm is not { } vm) return;
        if (ButtonsTab.IsChecked == true || WheelsTab.IsChecked == true)
            vm.StartLiveInput();
        else vm.StopLiveInput();
    }
}
