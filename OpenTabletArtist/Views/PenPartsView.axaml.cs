using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using OpenTabletArtist.Controls;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

/// <summary>
/// The pen page's "tip &amp; buttons" tab (#1015, #1127): the pen picture and one column per part. The only logic here
/// is which of the three arrangements fits. The rule itself is <see cref="PenDiagramGeometry.Layout"/>, which is
/// tested.
/// </summary>
public partial class PenPartsView : UserControl
{
    private TabletDetailViewModel? _vm;

    public PenPartsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Relayout();
        DataContextChanged += (_, _) => Watch(DataContext as TabletDetailViewModel);
    }

    private void Watch(TabletDetailViewModel? vm)
    {
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = vm;
        if (_vm != null) _vm.PropertyChanged += OnVmChanged;
        Relayout();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabletDetailViewModel.PenButtonRows)) Relayout();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_vm != null) _vm.PropertyChanged -= OnVmChanged;
        _vm = null;
    }

    private void Relayout()
    {
        var arrangement = PenDiagramGeometry.Layout(Bounds.Width, _vm?.PenButtonRows.Count ?? 0).Arrangement;
        Diagram.ShowConnectors = arrangement != PartsArrangement.Stacked;
        Parts.Classes.Set("compact", arrangement == PartsArrangement.Compact);
    }
}
