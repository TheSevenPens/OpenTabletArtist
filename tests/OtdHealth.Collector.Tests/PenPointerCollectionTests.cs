using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Logging;
using OtdHealth.Collector;

namespace OtdHealth.Collector.Tests;

public class PenPointerCollectionTests
{
    private static HealthCollectionOptions Coverage(params ProbeId[] ids) => new() { Coverage = ids };

    private static void WritePlugin(string root, string folder, string name, string supported)
    {
        var dir = System.IO.Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(System.IO.Path.Combine(dir, "metadata.json"),
            $$"""{"Name":"{{name}}","Owner":"Kuuuube","Description":"d","PluginVersion":"0.5.6","SupportedDriverVersion":"{{supported}}"}""");
    }

    [Fact]
    public void FileProbe_FindsThePenPointerFolder_AndChecksItsVersion()
    {
        using var files = new TemporaryDirectory();
        Assert.False(FileProbes.PenPointer(files.Path, "0.6.8.1").Installed);
        WritePlugin(files.Path, "Windows Pen Pointer", "Windows Pen Pointer", "0.6.8.0");
        Assert.Equal(new InkObservation(true, false), FileProbes.PenPointer(files.Path, "0.6.8.1"));
        Assert.Equal(new InkObservation(true, true), FileProbes.PenPointer(files.Path, "0.7.0.0"));
        Assert.False(FileProbes.WindowsInk(files.Path, "0.6.8.1").Installed); // separate folders
    }

    [Fact]
    public async Task OnWindows_CollectsSupportVersionAndPlugin_AndCarriesThePreference()
    {
        using var files = new TemporaryDirectory();
        WritePlugin(files.Path, "Windows Pen Pointer", "Windows Pen Pointer", "0.6.8.0");
        var report = await HealthCollector.CollectAsync(new()
        {
            Platform = HealthPlatform.Windows,
            Connect = _ => Task.FromResult(true),
            PluginDirectory = _ => Task.FromResult(files.Path),
            PenPointerCapability = _ => Task.FromResult(new WindowsPointerCapability(true, "26H2", 26300, 10075)),
        }, new HealthPolicy { ExpectedOtdVersion = "0.6.8.1", PenOutputPreference = PenOutputPreference.PenPointer },
            Coverage(ProbeId.Daemon, ProbeId.PenPointerCapability, ProbeId.PenPointer),
            TestContext.Current.CancellationToken);

        Assert.True(report.IsComplete);
        Assert.True(report.Snapshot.PenPointerSupported);
        Assert.True(report.Snapshot.PenPointerInstalled);
        Assert.False(report.Snapshot.PenPointerVersionMismatch);
        Assert.Equal("26H2 (build 26300.10075)", report.Snapshot.WindowsVersion);
        Assert.Equal(PenOutputPreference.PenPointer, report.Snapshot.PenOutputPreference);
        Assert.Equal(PenOutputBackend.PenPointer, report.Snapshot.PenOutput);
    }

    [Fact]
    public async Task OffWindows_BothProbesAreNotApplicable_AndTheReportCanStillComplete()
    {
        var report = await HealthCollector.CollectAsync(new()
        {
            Platform = HealthPlatform.Linux,
            Connect = _ => Task.FromResult(true),
            PenPointerCapability = _ => throw new InvalidOperationException("must not run"),
        }, options: Coverage(ProbeId.Daemon, ProbeId.PenPointerCapability, ProbeId.PenPointer),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.IsComplete);
        Assert.All(report.Probes.Where(p => p.Id != ProbeId.Daemon), p => Assert.Equal(ProbeOutcome.NotApplicable, p.Outcome));
        Assert.Null(report.Snapshot.PenPointerSupported);
    }

    [Fact]
    public async Task AFailedCapabilityProbe_LeavesSupportUnknown_SoTheMethodStaysVMulti()
    {
        var report = await HealthCollector.CollectAsync(new()
        {
            Platform = HealthPlatform.Windows,
            PenPointerCapability = _ => throw new InvalidOperationException("no registry"),
        }, options: Coverage(ProbeId.PenPointerCapability), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(report.IsComplete);
        Assert.Null(report.Snapshot.PenPointerSupported);
        Assert.Equal("", report.Snapshot.WindowsVersion);
        Assert.Equal(PenOutputBackend.VMultiWindowsInk, report.Snapshot.PenOutput);
    }

    [Fact]
    public async Task ThePluginProbe_NeedsTheDaemon()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => HealthCollector.CollectAsync(new(),
            options: Coverage(ProbeId.PenPointer), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("26H2", 26300, 10075, "26H2 (build 26300.10075)")]
    [InlineData("26H2", null, null, "26H2")]
    [InlineData(null, 22631, 4890, "build 22631.4890")]
    [InlineData(null, null, null, "")]
    public void WindowsVersionText_UsesWhatIsKnown(string? display, int? build, int? ubr, string expected) =>
        Assert.Equal(expected, new WindowsPointerCapability(true, display, build, ubr).VersionText);

    private static LogMessage Message(string group, string text, LogLevel level = LogLevel.Error, string? stack = null) =>
        new() { Group = group, Message = text, Level = level, StackTrace = stack };

    [Fact]
    public void Parser_RecognisesAMissingExport()
    {
        Assert.True(PenPointerFailureParser.IsDeviceCreationFailure(Message("EntryPointNotFoundException",
            "Unable to find an entry point named 'CreateSyntheticPointerDevice2' in DLL 'user32.dll'.")));
    }

    [Fact]
    public void Parser_RecognisesAFailedCreate_OnlyFromThePenPointerLibrary()
    {
        const string stack = "   at VoiDPlugins.Library.PenPointer.PointerDevice..ctor(POINTER_INPUT_TYPE pointerType, UInt32 width, UInt32 height)";
        Assert.True(PenPointerFailureParser.IsDeviceCreationFailure(Message("Exception", "Failed to create handle.", stack: stack)));
        Assert.False(PenPointerFailureParser.IsDeviceCreationFailure(Message("Exception", "Failed to create handle.",
            stack: "   at SomeOtherPlugin.Thing..ctor()")));
        Assert.False(PenPointerFailureParser.IsDeviceCreationFailure(Message("Exception", "Failed to create handle.")));
    }

    [Theory]
    [InlineData("Exception", "Input injection failed. Reason: 5", LogLevel.Error)]    // e.g. an elevated window
    [InlineData("WinPenPointer", "Initialized SyntheticPointerDevice2", LogLevel.Info)] // informational
    [InlineData("WinPenPointer", "Pointer reference not available, returning dummy", LogLevel.Info)]
    public void Parser_IgnoresEverythingElse(string group, string text, LogLevel level) =>
        Assert.False(PenPointerFailureParser.IsDeviceCreationFailure(Message(group, text, level,
            "   at VoiDPlugins.Library.PenPointer.PointerDevice.Inject()")));

    [Fact]
    public void Parser_IgnoresNull() => Assert.False(PenPointerFailureParser.IsDeviceCreationFailure(null));
}
