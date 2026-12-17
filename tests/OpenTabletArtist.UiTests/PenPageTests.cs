using System;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The pen page's two states: a tablet's pen settings, or the note that there is no tablet.</summary>
public class PenPageTests
{
    /// <summary>The settings used to stay up behind the note, because their visibility was bound on the missing
    /// tablet instead of on the page.</summary>
    [AvaloniaFact]
    public void WithNoTablet_OnlyTheNoteShows()
    {
        var page = new PenPageViewModel(_ => null);
        var window = HarnessTests.Show(new PenPageView { DataContext = page });

        Assert.True(window.GetVisualDescendants().OfType<NoTabletHero>().Single().IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<PenDetailView>(), v => v.IsEffectivelyVisible);
        window.Close();
    }
}
