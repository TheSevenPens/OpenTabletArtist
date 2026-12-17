using Avalonia.Controls;

namespace OpenTabletArtist.Views;

/// <summary>The tablet page's output tab (#1127): how the pen moves, how it presses, and which method carries it to
/// Windows, with every choice in view. DataContext is a <see cref="ViewModels.TabletDetailViewModel"/>.</summary>
public partial class OutputView : UserControl
{
    public OutputView() => InitializeComponent();
}
