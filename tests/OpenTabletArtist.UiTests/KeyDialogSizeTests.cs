using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The two keyboard pickers, the display toggle's hotkey and a tablet button's binding, show every key at
/// once: nothing cut off at the side, and no scroll bar.</summary>
public class KeyDialogSizeTests
{
    private static void AssertAllKeysInView(Window dialog)
    {
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var scroller = dialog.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible);
        Assert.True(scroller.Extent.Height <= scroller.Viewport.Height + 0.5,
            $"scrolls: {scroller.Extent.Height:0} of content in {scroller.Viewport.Height:0}");
        Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 0.5,
            $"too wide: {scroller.Extent.Width:0} of content in {scroller.Viewport.Width:0}");
        foreach (var key in dialog.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
        {
            var right = key.TranslatePoint(new Point(key.Bounds.Width, key.Bounds.Height), scroller)!.Value;
            Assert.True(right.X <= scroller.Viewport.Width + 0.5, $"cut off: {key.Content}");
            // The label fits on its key: PrtSc, Home and PgUp were clipped to "PrtS", "Hom" and "PgU".
            foreach (var label in key.GetVisualDescendants().OfType<TextBlock>())
                Assert.True(label.TextLayout.Width <= label.Bounds.Width + 0.5,
                    $"label cut off: {label.Text} needs {label.TextLayout.Width:0.0} in {label.Bounds.Width:0.0}");
        }
        dialog.Close();
    }

    [AvaloniaFact]
    public void TheHotkeyPicker_ShowsEveryKey() =>
        AssertAllKeysInView(new HotkeyCaptureDialog(new HotkeyCaptureViewModel()));

    [AvaloniaFact]
    public void TheButtonBindingEditor_ShowsEveryKey() =>
        AssertAllKeysInView(new BindingEditorDialog(new BindingEditorViewModel(AuxBinding.Unbound, "Button 1")));

    /// <summary>The keys come first, all together, and recording a shortcut comes after them.</summary>
    [AvaloniaFact]
    public void InTheButtonBindingEditor_RecordComesAfterAllTheKeys()
    {
        var dialog = new BindingEditorDialog(new BindingEditorViewModel(AuxBinding.Unbound, "Button 1"));
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        double Top(string name) => dialog.FindControl<Control>(name)!.TranslatePoint(default, dialog)!.Value.Y;
        double Bottom(string name) =>
            dialog.FindControl<Control>(name)!.TranslatePoint(new Point(0, dialog.FindControl<Control>(name)!.Bounds.Height), dialog)!.Value.Y;

        Assert.True(Bottom("Keyboard") <= Top("MoreKeys"));
        Assert.True(Bottom("MoreKeys") <= Top("RecordRow"));
        dialog.Close();
    }
}
