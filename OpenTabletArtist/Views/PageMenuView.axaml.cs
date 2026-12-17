using Avalonia.Controls;

namespace OpenTabletArtist.Views;

/// <summary>The page menu across the top of the window, with the corner pages and the scope slot. DataContext is the
/// shell's <see cref="ViewModels.MainViewModel"/>. The only logic here is to mark itself narrow, which makes the words
/// smaller so that they and the tablet's name share one line down to the smallest window.</summary>
public partial class PageMenuView : UserControl
{
    internal const double NarrowBelow = 1000;

    public PageMenuView() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
    }
}
