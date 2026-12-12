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
        Assert.Equal(["Windows Ink (0)", "Pen Pointer (0)", "Tablet Setup (0)", "System (0)"],
            DeveloperViewModel.TriggerTabLabels(_ => false));

        var on = new HashSet<string>
        {
            nameof(DeveloperSettings.ForceWinInkNotInstalled), nameof(DeveloperSettings.ForceTabletNoPenMode),
            nameof(DeveloperSettings.ForceRunningElevated),
        };
        Assert.Equal(["Windows Ink (2)", "Pen Pointer (0)", "Tablet Setup (0)", "System (1)"],
            DeveloperViewModel.TriggerTabLabels(on.Contains));
    }
}
