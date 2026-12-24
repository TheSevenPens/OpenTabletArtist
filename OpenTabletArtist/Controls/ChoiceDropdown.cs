using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenTabletArtist.ViewModels;

namespace OpenTabletArtist.Controls;

/// <summary>
/// A dropdown whose list is a set of choice cards. Closed, it looks like any dropdown and shows the name of the choice
/// that is lit; open, it shows the cards, each with the line that explains it. Picking one closes it.
/// </summary>
/// <remarks>
/// The content is a panel of radio buttons, each with a <see cref="ChoiceCardViewModel"/> as its DataContext, written in
/// the view that uses it so they keep their names there. They stay one-way: the saved setting decides which is lit, so
/// the name shown follows the radio buttons rather than being chosen here. The basics tab had the cards in view all the
/// time, which took three columns of the page for three choices (#1127).
/// </remarks>
public class ChoiceDropdown : ContentControl
{
    public static readonly StyledProperty<bool> IsDropDownOpenProperty =
        AvaloniaProperty.Register<ChoiceDropdown, bool>(nameof(IsDropDownOpen));

    /// <summary>How wide the open list is. It is never narrower than the closed box; unset, it is exactly as wide.
    /// A wider list keeps each card's lines from wrapping into a narrow column.</summary>
    public static readonly StyledProperty<double> ListWidthProperty =
        AvaloniaProperty.Register<ChoiceDropdown, double>(nameof(ListWidth), double.NaN);

    public static readonly DirectProperty<ChoiceDropdown, string> SelectedTitleProperty =
        AvaloniaProperty.RegisterDirect<ChoiceDropdown, string>(nameof(SelectedTitle), d => d.SelectedTitle);

    /// <summary>What the closed box says while no choice is lit, so it never looks like it failed to draw.</summary>
    public static readonly StyledProperty<string> EmptyTextProperty =
        AvaloniaProperty.Register<ChoiceDropdown, string>(nameof(EmptyText), "");

    private string _selectedTitle = "";
    private readonly List<RadioButton> _choices = [];
    private Panel? _panel;

    public bool IsDropDownOpen { get => GetValue(IsDropDownOpenProperty); set => SetValue(IsDropDownOpenProperty, value); }

    public double ListWidth { get => GetValue(ListWidthProperty); set => SetValue(ListWidthProperty, value); }

    public string EmptyText { get => GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    /// <summary>The title of the lit choice, or <see cref="EmptyText"/> while none is.</summary>
    public string SelectedTitle { get => _selectedTitle; private set => SetAndRaise(SelectedTitleProperty, ref _selectedTitle, value); }

    /// <summary>The choices it holds, in order.</summary>
    public IReadOnlyList<RadioButton> Choices => _choices;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EmptyTextProperty) ShowSelected();
        if (change.Property != ContentProperty) return;
        if (_panel != null) _panel.Children.CollectionChanged -= OnChildrenChanged;
        _panel = change.NewValue as Panel;
        if (_panel != null) _panel.Children.CollectionChanged += OnChildrenChanged;
        Watch();
    }

    // XAML hands over the panel before it fills it, so the choices are read again as they arrive.
    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e) => Watch();

    private void Watch()
    {
        foreach (var choice in _choices)
        {
            choice.PropertyChanged -= OnChoiceChanged;
            choice.Click -= OnChoiceClicked;
        }
        _choices.Clear();
        if (_panel != null) _choices.AddRange(_panel.Children.OfType<RadioButton>());
        foreach (var choice in _choices)
        {
            choice.PropertyChanged += OnChoiceChanged;
            choice.Click += OnChoiceClicked;
        }
        ShowSelected();
    }

    private void OnChoiceChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RadioButton.IsCheckedProperty || e.Property == DataContextProperty) ShowSelected();
    }

    private void OnChoiceClicked(object? sender, RoutedEventArgs e) => IsDropDownOpen = false;

    private void ShowSelected() => SelectedTitle =
        (_choices.FirstOrDefault(c => c.IsChecked == true)?.DataContext as ChoiceCardViewModel)?.Title ?? EmptyText;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsDropDownOpen)
        {
            IsDropDownOpen = false;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
