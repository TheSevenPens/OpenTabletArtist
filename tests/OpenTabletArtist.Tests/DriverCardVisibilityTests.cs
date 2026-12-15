using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.ViewModels;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// What the Daemon page says about the daemon, and what its OpenTabletDriver button does (#1043).
/// </summary>
///
/// <remarks>
/// <para>
/// This file began as a test that the driver card was on screen exactly when it had something in it
/// (#725, #900), after a composition bug in which both halves were unit-tested and correct and nothing
/// tested the two together. Most of that went with the daemon picker, and the rest with the page's
/// redesign: the card is now only the macOS install offer, and OpenTabletDriver's own window has a button
/// that is always on the page instead of one that came and went with the connected daemon.
/// </para>
/// <para>
/// So what is asserted here is the plain status the page shows and the one place the button can fail.
/// </para>
/// </remarks>
public class DriverCardVisibilityTests
{
    /// <summary>A card with nothing to say is not on screen. On Windows the install offer is never made
    /// (it is macOS-only), and an empty bordered card reads as something that failed to load.</summary>
    [Fact]
    public void WithNothingToInstall_TheCardIsHidden()
    {
        using var page = PageOn(new FakeConnectionState { IsConnected = true });

        if (System.OperatingSystem.IsMacOS()) return;   // the install offer exists there
        Assert.False(page.ShowDriverCard);
    }

    [Theory]
    [InlineData(true, false, "Connected")]
    [InlineData(false, true, "Wrong version")]
    public void TheHeadingFollowsWhatTheDaemonIsDoing(bool connected, bool refused, string expected)
    {
        var connection = new FakeConnectionState { IsConnected = connected, IsDaemonRefused = refused };
        using var page = PageOn(connection);

        Assert.Equal(expected, page.Headline);
    }

    /// <summary>Not connected and not refused, the heading falls back to whether a process exists at all. That
    /// is read off the machine, so the test asks the page what it saw rather than assuming no daemon is
    /// running on whatever box this runs on.</summary>
    [Fact]
    public void WithNothingConnected_TheHeadingSaysWhetherAProcessIsThere()
    {
        using var page = PageOn(new FakeConnectionState());

        Assert.Equal(page.Process.IsRunning ? "Not connected" : "Not running", page.Headline);
        Assert.Contains(page.Process.IsRunning ? "isn't connected to it" : "until it is running", page.Explanation);
    }

    /// <summary>The session's text for an operation counts seconds. The heading is only what is happening, and the
    /// count goes under it, so the largest text on the page doesn't change every second.</summary>
    [Theory]
    [InlineData("Connecting…", "Connecting…", "")]
    [InlineData("Stopping…  ·  4s", "Stopping…", "4s")]
    [InlineData("Connecting…  ·  5s · after 10s we keep trying in the background", "Connecting…", "5s · after 10s we keep trying in the background")]
    public void WhileSomethingIsHappening_TheHeadingNamesIt_AndTheCountGoesUnder(string activity, string heading, string detail)
    {
        using var page = PageOn(new FakeConnectionState { ShowDaemonActivity = true, DaemonActivityText = activity });

        Assert.Equal(heading, page.Headline);
        Assert.Equal(detail, page.ActivityDetail);
        Assert.Equal(detail.Length > 0, page.HasActivityDetail);
        Assert.False(page.ShowStart);
    }

    /// <summary>The page follows the connection as it changes, rather than being decided once.</summary>
    [Fact]
    public void TheHeadingAndItsSentenceAreRaisedWhenTheConnectionChanges()
    {
        var connection = new FakeConnectionState();
        using var page = PageOn(connection);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        connection.IsDaemonRefused = true;
        connection.IsConnected = true;

        Assert.True(raised.Count(n => n == nameof(DaemonViewModel.Headline)) >= 2, "both changes move the heading");
        Assert.True(raised.Count(n => n == nameof(DaemonViewModel.Explanation)) >= 2, "and the sentence under it");
    }

    /// <summary>The reason can arrive after the refusal, or change while it stands.</summary>
    [Fact]
    public void ARefusalIsExplainedByItsReason()
    {
        var connection = new FakeConnectionState { IsDaemonRefused = true };
        using var page = PageOn(connection);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        connection.DaemonRefusalReason = "OpenTabletDriver 0.6.7 is running, but this version needs 0.6.8.";

        Assert.Equal(connection.DaemonRefusalReason, page.Explanation);
        Assert.Contains(nameof(DaemonViewModel.Explanation), raised);
        Assert.True(page.ShowDaemonFacts, "a refused daemon is described: it is the one the reader is told about");
    }

    /// <summary>Whose daemon is answering.</summary>
    [Theory]
    [InlineData(DaemonOwnershipKind.Owned, "connected to the one it came with")]
    [InlineData(DaemonOwnershipKind.External, "not the one it starts itself")]
    [InlineData(DaemonOwnershipKind.Unknown, "couldn't tell where it came from")]
    public void TheSentenceSaysWhoseDaemonItIs(DaemonOwnershipKind kind, string expected)
    {
        using var page = PageOn(new FakeConnectionState
        {
            IsConnected = true,
            Ownership = kind switch
            {
                DaemonOwnershipKind.Owned => OpenTabletArtist.Domain.DaemonOwnership.Owned,
                DaemonOwnershipKind.External => OpenTabletArtist.Domain.DaemonOwnership.External,
                _ => OpenTabletArtist.Domain.DaemonOwnership.Unknown,
            },
        });

        Assert.Contains(expected, page.Explanation);
        Assert.Equal(kind == DaemonOwnershipKind.Owned, page.Explanation.Contains("everything is as it should be"));
    }

    /// <summary>It doesn't say everything is fine above a note that says otherwise.</summary>
    [Fact]
    public void WithAVersionNote_TheSentenceDoesNotSayEverythingIsFine()
    {
        var connection = new FakeConnectionState { IsConnected = true };
        using var page = PageOn(connection);
        Assert.Contains("everything is as it should be", page.Explanation);

        connection.DaemonVersionNote = "This daemon is 0.6.8.0, older than the 0.6.8.1 this version ships with.";

        Assert.DoesNotContain("everything is as it should be", page.Explanation);
    }

    /// <summary>"Comes with" is a claim about a file in the app's folder, so it is made only when it is there.</summary>
    [Fact]
    public void TheAppsOwnLineSaysComesWithOnlyWhenItBundlesADaemon()
    {
        var connection = new FakeConnectionState { HasBundledDaemon = true };
        using var page = PageOn(connection);
        Assert.Equal($"Comes with OpenTabletDriver {page.CurrentOtdVersion}", page.BuildLine);

        connection.HasBundledDaemon = false;

        Assert.Equal($"Built against OpenTabletDriver {page.CurrentOtdVersion}", page.BuildLine);
    }

    public enum DaemonOwnershipKind { Owned, External, Unknown }

    /// <summary>A development build is named as one, and the release copy as bundled. Both are OTA's own and
    /// report the same version, so the path is the only thing that tells them apart and the page has to say it.</summary>
    [Fact]
    public void ADevelopmentBuildIsNamedAsOne_AndTheBundledCopyIsNot()
    {
        var baseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repo", "OpenTabletArtist", "bin", "Debug", "net10.0");
        var connection = new FakeConnectionState
        {
            IsConnected = true,
            Ownership = OpenTabletArtist.Domain.DaemonOwnership.Owned,
            DaemonSourcePath = DaemonExePaths.DevTreeCandidates(baseDir).First(),
        };
        using var page = new DaemonViewModel(new DaemonStatusViewModel(connection), baseDirectory: baseDir);

        Assert.True(page.IsDevBuild);
        Assert.Equal("Connected to a development build", page.Headline);
        Assert.Contains("not the one a release bundles", page.Explanation);

        connection.DaemonSourcePath = DaemonExePaths.BundledPath(baseDir);

        Assert.False(page.IsDevBuild);
        Assert.Equal("Connected", page.Headline);
        Assert.Contains("the one it came with", page.Explanation);
    }

    /// <summary>The page is told when the path changes, not only when the daemon connects: a restart can swap one
    /// kind of daemon for the other with the connection never dropping out from under the page.</summary>
    [Fact]
    public void TheDevBuildFlagFollowsThePath()
    {
        var baseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repo", "OpenTabletArtist", "bin", "Debug", "net10.0");
        var connection = new FakeConnectionState { IsConnected = true, Ownership = OpenTabletArtist.Domain.DaemonOwnership.Owned };
        using var page = new DaemonViewModel(new DaemonStatusViewModel(connection), baseDirectory: baseDir);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        connection.DaemonSourcePath = DaemonExePaths.DevTreeCandidates(baseDir).First();

        Assert.Contains(nameof(DaemonViewModel.IsDevBuild), raised);
        Assert.Contains(nameof(DaemonViewModel.Headline), raised);
        Assert.Contains(nameof(DaemonViewModel.Explanation), raised);
    }

    [Fact]
    public void NoDaemonIsNoDevBuild()
    {
        var baseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "repo", "OpenTabletArtist", "bin", "Debug", "net10.0");
        using var page = new DaemonViewModel(
            new DaemonStatusViewModel(new FakeConnectionState { DaemonSourcePath = DaemonExePaths.DevTreeCandidates(baseDir).First() }),
            baseDirectory: baseDir);

        Assert.False(page.IsDevBuild);
    }

    /// <summary>The one way the button can fail: nothing to open. It says so in a dialog, naming where it
    /// looked, and opens nothing.</summary>
    [Fact]
    public async Task WhenNoOpenTabletDriverWindowIsFound_AnErrorSaysSo()
    {
        var shown = new System.Collections.Generic.List<(string Title, string Message)>();
        var nowhere = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ota-nowhere-{System.Guid.NewGuid():N}");
        using var page = new DaemonViewModel(new DaemonStatusViewModel(new FakeConnectionState()),
            showError: (title, message) => { shown.Add((title, message)); return Task.CompletedTask; },
            baseDirectory: nowhere);

        await page.OpenOtdUxCommand.ExecuteAsync(null);

        var error = Assert.Single(shown);
        Assert.Equal("Can't open OpenTabletDriver", error.Title);
        Assert.Contains(OpenTabletArtist.Domain.DaemonExePaths.UxExeName, error.Message);
    }

    private static DaemonViewModel PageOn(FakeConnectionState connection) =>
        new(new DaemonStatusViewModel(connection));
}
