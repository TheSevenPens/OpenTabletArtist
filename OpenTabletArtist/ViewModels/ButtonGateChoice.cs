using System.Windows.Input;

namespace OpenTabletArtist.ViewModels;

/// <summary>One segment of the pen page's "press only while holding" choice (#471): Off, or a pen button.</summary>
public sealed record ButtonGateChoice(int Button, bool IsSelected, ICommand Select)
{
    public string Label => Button == 0 ? "Off" : $"Button {Button}";
}
