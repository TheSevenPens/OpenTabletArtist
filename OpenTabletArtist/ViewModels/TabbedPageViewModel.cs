using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenTabletArtist.ViewModels;

/// <summary>One tab of a <see cref="TabbedPageViewModel{TTab}"/>: its label, which tab it is, what it shows, and
/// whether it is the selected one.</summary>
public partial class PageTabItem<TTab> : ObservableObject where TTab : struct, Enum
{
    public PageTabItem(string label, TTab tab, object content)
    {
        Label = label;
        Tab = tab;
        Content = content;
    }

    public string Label { get; }
    public TTab Tab { get; }
    /// <summary>The tab's view model; the view resolves it to a view by DataTemplate on its type.</summary>
    public object Content { get; }
    [ObservableProperty] private bool _isSelected;
    /// <summary>Bound by the tab row. A tab that doesn't apply on this OS is left out of the list instead.</summary>
    [ObservableProperty] private bool _isVisible = true;
}

/// <summary>
/// A page whose content is a row of tabs: the DRIVER and APP pages. It holds the shared view models each tab shows
/// and doesn't own them. <see cref="SelectedTab"/> is also the deep-link target, e.g. for a health finding's button.
/// <c>Controls/TabbedPageView</c> draws it, so there is no per-tab code in a view.
/// </summary>
public abstract partial class TabbedPageViewModel<TTab> : ObservableObject where TTab : struct, Enum
{
    protected TabbedPageViewModel(IReadOnlyList<PageTabItem<TTab>> tabs)
    {
        Tabs = tabs;
        _selectedTab = tabs[0].Tab;
        UpdateSelection();
    }

    public IReadOnlyList<PageTabItem<TTab>> Tabs { get; }

    [ObservableProperty] private TTab _selectedTab;

    public object? SelectedContent => Find(SelectedTab)?.Content;

    private PageTabItem<TTab>? Find(TTab tab) =>
        Tabs.FirstOrDefault(t => EqualityComparer<TTab>.Default.Equals(t.Tab, tab));

    [RelayCommand]
    private void SelectTab(PageTabItem<TTab>? item)
    {
        if (item != null) SelectedTab = item.Tab;
    }

    partial void OnSelectedTabChanged(TTab value)
    {
        // A link to a tab this OS doesn't have lands on the first one, not on an empty page.
        if (Find(value) is null)
        {
            SelectedTab = Tabs[0].Tab;
            return;
        }

        UpdateSelection();
        OnPropertyChanged(nameof(SelectedContent));
        OnTabEntered(value);
    }

    /// <summary>Called when a tab is switched to, for tabs whose content can have gone stale. Not called for the
    /// tab that is already selected when the page opens.</summary>
    protected virtual void OnTabEntered(TTab tab) { }

    private void UpdateSelection()
    {
        foreach (var t in Tabs) t.IsSelected = EqualityComparer<TTab>.Default.Equals(t.Tab, SelectedTab);
    }
}
