using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Services;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>Developer → WARNINGS groups its trigger toggles into tabs, each labelled with how many are on.</summary>
public class TriggerWarningTabsTests
{
    /// <summary>Every flag that forces a health warning is on exactly one tab, so none is left off the page. The
    /// settings pause is a Force flag too, but it lives under CONFIG ERRORS.</summary>
    [Fact]
    public void EveryTriggerFlag_IsOnExactlyOneTab()
    {
        var flags = typeof(DeveloperSettings).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.Name.StartsWith("Force")
                        && p.Name != nameof(DeveloperSettings.ForcePaused))
            .Select(p => p.Name).OrderBy(n => n).ToArray();
        var grouped = DeveloperViewModel.TriggerGroups.SelectMany(g => g.Flags).OrderBy(n => n).ToArray();

        Assert.Equal(flags, grouped);
    }

    [Fact]
    public void EachTab_CountsItsWarningsThatAreOn()
    {
        Assert.Equal(["windows ink (0)", "pen pointer (0)", "tablet setup (0)", "system (0)"],
            DeveloperViewModel.TriggerTabLabels(_ => false));

        var on = new HashSet<string>
        {
            nameof(DeveloperSettings.ForceWinInkNotInstalled), nameof(DeveloperSettings.ForceVMultiNotNeeded),
            nameof(DeveloperSettings.ForceRunningElevated),
        };
        Assert.Equal(["windows ink (2)", "pen pointer (0)", "tablet setup (0)", "system (1)"],
            DeveloperViewModel.TriggerTabLabels(on.Contains));
    }
}
