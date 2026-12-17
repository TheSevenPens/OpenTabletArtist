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

        // Live pen-pressure stream feeds the pressure dot + live bar on the Dynamics pivot, and the
        // orientation tab's picture; run it only while one of those pivots is selected (#102).
        DynamicsTab.IsCheckedChanged += OnDynamicsTabChanged;
        OrientationTab.IsCheckedChanged += OnDynamicsTabChanged;
        UpdateLiveInput(); // start now if we opened on the dynamics pivot
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Vm != null) Vm.TabRequested -= OnTabRequested;
        DynamicsTab.IsCheckedChanged -= OnDynamicsTabChanged;
        OrientationTab.IsCheckedChanged -= OnDynamicsTabChanged;
        Vm?.StopLiveInput();
    }

    private void OnDynamicsTabChanged(object? sender, RoutedEventArgs e) => UpdateLiveInput();

    private void UpdateLiveInput()
    {
        if (Vm is not { } vm) return;
        if (DynamicsTab.IsChecked == true || OrientationTab.IsChecked == true) vm.StartLiveInput();
        else vm.StopLiveInput();
    }

    // A deep-link arriving while the page is already shown — clear the pending flag and switch pivots.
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
            case TabletDetailTab.PenInputs: PartsTab.IsChecked = true; break;
            case TabletDetailTab.PenDynamics: DynamicsTab.IsChecked = true; break;
            case TabletDetailTab.PenTilt: OrientationTab.IsChecked = true; break;
        }
    }
}
