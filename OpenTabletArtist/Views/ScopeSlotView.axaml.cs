using Avalonia;
using Avalonia.Controls;

namespace OpenTabletArtist.Views;

/// <summary>The right end of the top bar: what the page on screen applies to (#1127). DataContext is the shell's
/// <see cref="ViewModels.MainViewModel"/>. The only logic here is its width: narrower in a narrow window, so the
/// wordmarks beside it wrap to two rows and not three.</summary>
public partial class ScopeSlotView : UserControl
{
    /// <summary>Below this window width the switcher gives up some of its own.</summary>
    internal const double NarrowBelow = 1100;

    private const double WideSwitcher = 300, NarrowSwitcher = 240;

    /// <summary>The "applies to" caption, the gap after it, and the switcher's margin.</summary>
    private const double CaptionWidth = 76;

    private TopLevel? _top;

    public ScopeSlotView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top != null) _top.SizeChanged += OnWindowSizeChanged;
        Relayout();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_top != null) _top.SizeChanged -= OnWindowSizeChanged;
        _top = null;
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e) => Relayout();

    private void Relayout()
    {
        double switcher = _top is { } top && top.ClientSize.Width < NarrowBelow ? NarrowSwitcher : WideSwitcher;
        Switcher.SelectorWidth = switcher;
        Slot.Width = switcher + CaptionWidth;
    }
}
