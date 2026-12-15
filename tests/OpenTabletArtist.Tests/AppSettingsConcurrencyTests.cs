using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>
/// Preference writes from several threads at once all reach the file.
/// </summary>
/// <remarks>
/// The settings cache is one shared object and every write replaces the whole file, so two writes at once
/// used to be able to break each other: one serializing the cache while the other changed it, or both
/// swapping a new file into place together. The losing write failed, and because preference writes never
/// throw, nobody heard. On the Windows test run that showed up as a settings file that was never written
/// (18 Nov 2026).
/// </remarks>
[Collection("AppSettingsFile")]
public class AppSettingsConcurrencyTests
{
    [Fact]
    public void WritesFromManyThreadsAtOnceAllSucceed()
    {
        var keys = Enumerable.Range(0, 64).Select(i => $"test.concurrentWrite.{i}").ToList();
        try
        {
            var results = new bool[keys.Count];
            Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
                results[i] = AppSettings.SetMany(new Dictionary<string, string> { [keys[i]] = "written" }));

            Assert.All(results, Assert.True);

            var file = File.ReadAllText(Path.Combine(AppPaths.LocalAppData, "settings.json"));
            Assert.All(keys, k => Assert.Contains(k, file));
        }
        finally
        {
            foreach (var k in keys) AppSettings.Remove(k);
        }
    }
}
