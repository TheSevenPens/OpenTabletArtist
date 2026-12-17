using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace OpenTabletArtist.Views;

/// <summary>The tablet switcher dropdown in the shell's top bar (#580, #switcher-in-shell). Its list and
/// selection come from the hosting page VM, so both are exposed as properties for the host to wire. The
/// refresh icon that sat beside it is gone: the app follows the daemon's settings on its own, and when it
/// cannot it pauses, with a Reload on the pause screen.</summary>
public partial class TabletSwitcherBar : UserControl
{
    public static readonly StyledProperty<IEnumerable?> TabletsProperty =
        AvaloniaProperty.Register<TabletSwitcherBar, IEnumerable?>(nameof(Tablets));

    public static readonly StyledProperty<object?> SelectedTabletProperty =
        AvaloniaProperty.Register<TabletSwitcherBar, object?>(
            nameof(SelectedTablet), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> SelectorWidthProperty =
        AvaloniaProperty.Register<TabletSwitcherBar, double>(nameof(SelectorWidth), 300);

    /// <summary>How wide the closed selector is.</summary>
    public double SelectorWidth { get => GetValue(SelectorWidthProperty); set => SetValue(SelectorWidthProperty, value); }

    /// <summary>The connected + remembered tablets to switch between (from the page VM).</summary>
    public IEnumerable? Tablets { get => GetValue(TabletsProperty); set => SetValue(TabletsProperty, value); }
    /// <summary>The selected tablet (two-way, back to the page VM).</summary>
    public object? SelectedTablet { get => GetValue(SelectedTabletProperty); set => SetValue(SelectedTabletProperty, value); }

    public TabletSwitcherBar() => InitializeComponent();
}
