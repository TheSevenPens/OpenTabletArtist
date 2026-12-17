using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// View model for the Dashboard -- the application's home page. Your tablets on the left, About on the right.
/// </summary>
/// <remarks>
/// Health is not here: it has its own page, and the badge on that page's tab says when something needs a look.
/// Presets are not here either: they have a page in the menu above, and the tray switches between them.
/// Home used to carry a one-card health summary as well (#1050), and before that a whole column of findings.
/// The daemon card that ended the right column moved to the start of the status bar, where it is seen from
/// every page, not only from Home.
/// </remarks>
public sealed class DashboardViewModel : ObservableObject, IDisposable
{
    public DashboardViewModel(IDialogService dialogs, TabletsOverviewViewModel tablets)
    {
        TabletsOverview = tablets;
        // The RESOURCES "Supported tablets" link opens the same in-app catalog the old Home card did,
        // highlighting whichever tablet is currently detected (#155).
        About = new AboutViewModel(dialogs,
            () => TabletsOverview.Tablets.FirstOrDefault(t => t.IsDetected)?.Name);
    }

    /// <summary>The tablets overview (list + supported-tablets link), merged into Home.</summary>
    public TabletsOverviewViewModel TabletsOverview { get; }

    /// <summary>The About content (what-is / help / resources / version), Home's right column --
    /// the standalone About page was folded into Home. Home owns its own instance (constructed with the
    /// dialog service so its RESOURCES "Supported tablets" link can open the in-app catalog).</summary>
    public AboutViewModel About { get; }

    public void Dispose() { }
}
