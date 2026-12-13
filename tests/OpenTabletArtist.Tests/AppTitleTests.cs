using System.Linq;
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

    /// <summary>The app build these tests run against says whether it is a development build: a Debug build
    /// is, a Release build is not. The expected answer comes from the app assembly's own configuration,
    /// not from this test project's, so the test holds in either configuration (#1099).</summary>
    [Fact]
    public void ThisBuild_IsADevBuild_OnlyInDebug()
    {
        var configuration = typeof(AppTitle).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyConfigurationAttribute), false)
            .Cast<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration;
        Assert.Contains(configuration, new[] { "Debug", "Release" });
        Assert.Equal(configuration == "Debug", AppTitle.IsDevBuild);
    }
}
