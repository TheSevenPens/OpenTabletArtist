using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The main window's title: the bare name for a released build, and "(dev)" after it for a development one,
/// so the two are never mistaken for each other.
/// </summary>
public class AppTitleTests
{
    [Fact]
    public void AReleasedBuild_IsTheBareName() =>
        Assert.Equal("OpenTabletArtist", AppTitle.For(devBuild: false));

    [Fact]
    public void ADevBuild_SaysDev() =>
        Assert.Equal("OpenTabletArtist (dev)", AppTitle.For(devBuild: true));

    /// <summary>The tests run against a Debug build of the app, which is a development build.</summary>
    [Fact]
    public void ThisDebugBuild_IsADevBuild() =>
        Assert.True(AppTitle.IsDevBuild);
}
