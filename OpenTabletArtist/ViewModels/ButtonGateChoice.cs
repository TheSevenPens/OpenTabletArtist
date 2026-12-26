using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenTabletArtist.ViewModels;

/// <summary>One segment of the pen page's "hold a button to draw" choice (#471): Off, or a pen button. It outlives a
/// refresh, so the segment that was just chosen keeps the keyboard focus.</summary>
public sealed partial class ButtonGateChoice : ObservableObject
{
    public ButtonGateChoice(int button, Func<Task> select, Func<bool> canSelect)
    {
        Button = button;
        // Concurrent, or the segment would be disabled while its own click is applied, and lose the focus.
        Select = new AsyncRelayCommand(select, canSelect, AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    public int Button { get; }
    public IAsyncRelayCommand Select { get; }
    public string Label => Button == 0 ? "Off" : $"Button {Button}";

    /// <summary>What a screen reader says: the label alone doesn't say what the choice is about.</summary>
    public string AccessibleName => Button == 0 ? "Off, no button needed to draw" : $"Hold button {Button} to draw";

    [ObservableProperty] private bool _isSelected;

    /// <summary>Light the segment, or not, even if it already was: a click lights the segment by itself, and a
    /// change that didn't take has to undo that.</summary>
    internal void Show(bool selected)
    {
        IsSelected = !selected;
        IsSelected = selected;
    }
}
