using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using OpenTabletArtist.Controls;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Views;

/// <summary>
/// The pen page's "tip &amp; eraser" and "buttons" tabs (#1015, #1127): the pen picture and one column per part. The
/// logic here is which parts are shown, and which of the three arrangements fits. The rule itself is <see cref="PenDiagramGeometry.Layout"/>, which is
/// tested.
/// </summary>
public partial class PenPartsView : UserControl
{
    public static readonly StyledProperty<PenPartsShown> ShownProperty =
        PenPartsPanel.ShownProperty.AddOwner<PenPartsView>();

    /// <summary>The parts this tab sets. The picture and the columns inherit it.</summary>
    public PenPartsShown Shown { get => GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    private TabletDetailViewModel? _vm;

    public PenPartsView()
    {
        InitializeComponent();
        ShowParts();
        SizeChanged += (_, _) => Relayout();
        DataContextChanged += (_, _) => Watch(DataContext as TabletDetailViewModel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShownProperty) ShowParts();
    }

    private void ShowParts()
    {
        Parts.Bind(ItemsControl.ItemsSourceProperty, new Binding(Shown == PenPartsShown.Ends
            ? nameof(TabletDetailViewModel.PenEnds) : nameof(TabletDetailViewModel.PenButtonRows)));
        Relayout();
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
        var arrangement = PenDiagramGeometry.Layout(Bounds.Width, Shown, _vm?.PenButtonRows.Count ?? 0).Arrangement;
        Diagram.ShowConnectors = arrangement != PartsArrangement.Stacked;
        Parts.Classes.Set("compact", arrangement == PartsArrangement.Compact);
    }
}
