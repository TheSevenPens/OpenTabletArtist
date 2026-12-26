using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

/// <summary>Hosts a single tablet's PEN settings (#pen-split) — the pen was split out of the tablet page
/// into its own top-level page. DataContext is a <see cref="TabletDetailViewModel"/> (shared with the
/// tablet page). Owns the live pen stream's lifecycle: it runs only while a tab that draws it is showing (#102).</summary>
public partial class PenDetailView : UserControl, ITabbedContent
{
    public PenDetailView()
    {
        InitializeComponent();
        // The buttons tab goes when the pen turns out to have none; its content would stay.
        ButtonsTab.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && ButtonsTab is { IsVisible: false, IsChecked: true }) EndsTab.IsChecked = true;
        };
    }

    private TabletDetailViewModel? Vm => DataContext as TabletDetailViewModel;

    /// <inheritdoc />
    public IReadOnlyList<RadioButton> VisibleTabButtons() =>
        TabRail.Children.OfType<RadioButton>().Where(r => r.IsVisible).ToList();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Vm != null) Vm.TabRequested += OnTabRequested;
        if (Vm?.ConsumePendingTab() is { } pending) SelectTab(pending);

        // Live pen-pressure stream feeds the pressure dot + live bar on the pressure tab, the smoothing
        // tab's canvas and the orientation tab's picture; run it only while one of those is selected (#102).
        PressureTab.IsCheckedChanged += OnLiveTabChanged;
        SmoothingTab.IsCheckedChanged += OnLiveTabChanged;
        OrientationTab.IsCheckedChanged += OnLiveTabChanged;
        UpdateLiveInput(); // start now if we opened on one of them
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Vm != null) Vm.TabRequested -= OnTabRequested;
        PressureTab.IsCheckedChanged -= OnLiveTabChanged;
        SmoothingTab.IsCheckedChanged -= OnLiveTabChanged;
        OrientationTab.IsCheckedChanged -= OnLiveTabChanged;
        Vm?.StopLiveInput();
    }

    private void OnLiveTabChanged(object? sender, RoutedEventArgs e) => UpdateLiveInput();

    private void UpdateLiveInput()
    {
        if (Vm is not { } vm) return;
        if (PressureTab.IsChecked == true || SmoothingTab.IsChecked == true || OrientationTab.IsChecked == true)
            vm.StartLiveInput();
        else vm.StopLiveInput();
    }

    // A deep-link arriving while the page is already shown — clear the pending flag and switch tabs.
    private void OnTabRequested(TabletDetailTab tab)
    {
        Vm?.ConsumePendingTab();
        SelectTab(tab);
    }

    // The health page's deep links (#artist-pen-health): each opens the tab that holds the setting it is about
    // (HealthPageViewModel.TabFor). The output mode's is on the tablet page.
    private void SelectTab(TabletDetailTab tab)
    {
        switch (tab)
        {
            case TabletDetailTab.PenEnds: EndsTab.IsChecked = true; break;
            // A pen with no buttons has no buttons tab; what is said about them is on the first one (#471).
            case TabletDetailTab.PenButtons: (Vm?.HasPenButtons == true ? ButtonsTab : EndsTab).IsChecked = true; break;
            case TabletDetailTab.PenPressure: PressureTab.IsChecked = true; break;
            case TabletDetailTab.PenSmoothing: SmoothingTab.IsChecked = true; break;
            case TabletDetailTab.PenTilt: OrientationTab.IsChecked = true; break;
        }
    }
}
