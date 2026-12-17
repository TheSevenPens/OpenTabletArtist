using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// One choice drawn as a radio card: a title and the line that explains it, both always in view. The tablet's output
/// tab is made of these. Display-only: a click runs <see cref="Command"/> with <see cref="Key"/>, and the saved
/// setting decides which card is lit. Two-way radio buttons fought each other into an apply and reload loop.
/// </summary>
public sealed class ChoiceCardViewModel(string key, string title, string description, ICommand command) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public ICommand Command { get; } = command;

    public bool IsSelected { get; private set; }

    /// <summary>Whether picking it can do anything now. The tab says why when it can't.</summary>
    public bool IsAvailable { get; private set; } = true;

    /// <summary>Always raises the change, even to the same value: a click lights a radio button by itself, so one
    /// whose change didn't apply has to be told to go dark again.</summary>
    public void Show(bool selected, bool available = true)
    {
        IsSelected = selected;
        IsAvailable = available;
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(IsAvailable));
    }
}
