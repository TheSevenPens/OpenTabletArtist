using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Helpers;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

/// <summary>The pen page's "smoothing" tab (#1127). Feeds the preview from the daemon's pen stream, as the pressure
/// tab's canvases are fed: that is the pen before the driver's filters, so the line isn't smoothed already.</summary>
public partial class SmoothingView : UserControl
{
    private TabletDetailViewModel? _vm;

    public SmoothingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Watch(DataContext as TabletDetailViewModel);
        SizeChanged += (_, e) => PreviewBlock.Width = DynamicsView.PreviewWidth(e.NewSize.Width);
    }

    private void Watch(TabletDetailViewModel? vm)
    {
        if (_vm != null) _vm.PreviewSample -= OnPreviewSample;
        _vm = vm;
        if (_vm != null) _vm.PreviewSample += OnPreviewSample;
    }

    private void OnPreviewSample(PenSample s, double processedPressure)
    {
        // The stream also runs for the pressure and orientation tabs.
        if (!IsEffectivelyVisible) return;

        // A stroke is what the filter takes for one: the pen is down, and the curve gives its pressure something.
        if (s.IsDown && processedPressure > 0
            && _vm?.MapRawToDesktop(s.RawX, s.RawY) is { } desktop
            && PenSampleMapping.TryDesktopToCanvasNormalized(Preview, desktop, out var nx, out var ny)
            && nx is >= 0 and <= 1 && ny is >= 0 and <= 1)
            Preview.AddPoint(new Point(nx * Preview.Bounds.Width, ny * Preview.Bounds.Height));
        else
            Preview.EndStroke();
    }

    private void OnClear(object? sender, RoutedEventArgs e) => Preview.Clear();

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        Watch(null);
    }
}
