using System;
using System.IO;
using System.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class PressurePluginInstallerTests
{
    [Fact]
    public void SourceCandidates_BundledLocationFirst()
    {
        var baseDir = Path.Combine("C:", "app");
        var first = PressurePluginPaths.SourceCandidates(baseDir).First();
        Assert.Equal(
            Path.GetFullPath(Path.Combine(baseDir, "BundledPlugins", "OpenTabletArtistDynamics", "OpenTabletArtist.Dynamics.dll")),
            first);
    }

    [Fact]
    public void SourceCandidates_IncludesDevBuildOutput()
    {
        var candidates = PressurePluginPaths.SourceCandidates(Path.Combine("C:", "repo", "OpenTabletArtist", "bin", "Debug", "net10.0")).ToList();
        Assert.Equal(3, candidates.Count);
        Assert.Contains(candidates, c => c.Contains(Path.Combine("plugins", "OpenTabletArtist.Dynamics")) && c.Contains(Path.Combine("bin", "Debug", "net10.0")));
    }
}
