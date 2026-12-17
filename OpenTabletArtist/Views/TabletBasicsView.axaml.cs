using Avalonia.Controls;

namespace OpenTabletArtist.Views;

/// <summary>The tablet page's basics tab (#1127), its first: how the pen moves, how it presses and which method
/// carries it to Windows, with every choice in view, and under them what the tablet is. DataContext is a <see cref="ViewModels.TabletDetailViewModel"/>.</summary>
public partial class TabletBasicsView : UserControl
{
    public TabletBasicsView() => InitializeComponent();
}
