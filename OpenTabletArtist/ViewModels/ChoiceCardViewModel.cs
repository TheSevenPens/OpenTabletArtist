using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// One choice drawn as a radio card: a title, the line that explains it, and optionally a short list of what does
/// and doesn't work with it. The tablet's basics page is made of these. Display-only: a click runs <see cref="Command"/> with <see cref="Key"/>, and the saved
/// setting decides which card is lit. Two-way radio buttons fought each other into an apply and reload loop.
/// </summary>
public sealed class ChoiceCardViewModel(string key, string title, string description, ICommand command,
    IReadOnlyList<string>? notes = null) : ObservableObject
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public string Description { get; } = description;

    /// <summary>Bullet points under the description; empty for most cards.</summary>
    public IReadOnlyList<string> Notes { get; } = notes ?? [];
    public bool HasNotes => Notes.Count > 0;

    /// <summary>What a screen reader hears after the title: the description, then each note.</summary>
    public string HelpText => string.Join(" ", [Description, .. Notes.Select(n => n.EndsWith('.') ? n : n + ".")]);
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
