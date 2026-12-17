using Avalonia.Controls;

namespace OpenTabletArtist.Views;

/// <summary>What the page on screen applies to (#1127), at the right of the page menu. DataContext is the shell's
/// <see cref="ViewModels.MainViewModel"/>.</summary>
public partial class ScopeSlotView : UserControl
{
    public ScopeSlotView() => InitializeComponent();
}
