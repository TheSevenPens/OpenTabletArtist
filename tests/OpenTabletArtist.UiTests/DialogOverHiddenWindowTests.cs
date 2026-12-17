using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using OpenTabletArtist.Helpers;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The tray can raise a question while the window is hidden: Stop and Restart ask first when the running
/// daemon isn't one OTA started. Avalonia refuses to open a dialog over a window that isn't visible, so the
/// question has to bring its owner up rather than fail (#1013).
/// </summary>
public class DialogOverHiddenWindowTests
{
    [AvaloniaTheory]
    [InlineData("confirm", false)]
    [InlineData("confirm", true)]
    [InlineData("message", false)]
    [InlineData("input", false)]
    public void ADialog_ShowsItsHiddenOwnerFirst(string kind, bool shownBefore)
    {
        var owner = new Window();
        if (shownBefore) { owner.Show(); owner.Hide(); } // closed to the tray, rather than never opened

        Task answer = kind switch
        {
            "confirm" => Dialogs.ShowConfirmAsync("Stop", "Stop it?", owner),
            "message" => Dialogs.ShowMessageAsync("Stop", "Stopped.", owner),
            _ => Dialogs.ShowInputAsync("Rename", "New name:", "Preset", owner),
        };

        Assert.Null(answer.Exception);
        Assert.True(owner.IsVisible);
        var dialog = Assert.Single(owner.OwnedWindows);
        dialog.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(answer.IsCompletedSuccessfully);
        owner.Close();
    }
}
