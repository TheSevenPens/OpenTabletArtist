using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Domain.Health;
using OpenTabletArtist.Services;
using OtdHealth;
using Xunit;
using HealthEvaluator = OpenTabletArtist.Domain.Health.HealthEvaluator;
using HealthSeverity = OpenTabletArtist.Domain.Health.HealthSeverity;

namespace OpenTabletArtist.Tests;

/// <summary>
/// The plan of record in docs/design/bundled-plugins.md, row by row: what the connect step does with each plugin,
/// and what Health says about the ones it leaves.
/// </summary>
public class BundledPluginTests : IDisposable
{
    private static readonly Version V1 = new(1, 0, 0), V2 = new(2, 0, 0), V3 = new(3, 0, 0);

    // --- The version policy table ---

    [Fact]
    public void Missing_IsInstalled() =>
        Assert.Equal(BundledPluginAction.Install, BundledPluginPolicy.Decide(installed: null, bundled: V2, recorded: null));

    [Fact]
    public void TheBundledVersion_IsLeftAlone() =>
        Assert.Equal(BundledPluginAction.None, BundledPluginPolicy.Decide(V2, V2, V2));

    [Fact]
    public void AnOlderVersionOtaInstalled_IsReplaced() =>
        Assert.Equal(BundledPluginAction.Replace, BundledPluginPolicy.Decide(installed: V1, bundled: V2, recorded: V1));

    [Fact]
    public void AnOlderVersionSomeoneElsePutThere_IsWarnedAbout() =>
        Assert.Equal(BundledPluginAction.Warn, BundledPluginPolicy.Decide(installed: V1, bundled: V2, recorded: V2));

    [Fact]
    public void ANewerVersion_IsWarnedAbout() =>
        Assert.Equal(BundledPluginAction.Warn, BundledPluginPolicy.Decide(installed: V3, bundled: V2, recorded: V2));

    [Fact]
    public void NoRecord_CountsAsOtasOwn() =>
        Assert.Equal(BundledPluginAction.Replace, BundledPluginPolicy.Decide(installed: V3, bundled: V2, recorded: null));

    [Fact]
    public void ABuildWithNoBundle_InstallsNothing() =>
        Assert.Equal(BundledPluginAction.None, BundledPluginPolicy.Decide(installed: null, bundled: null, recorded: null));

    [Theory]
    [InlineData(true, false, false, BundledPluginAction.Install)]
    [InlineData(true, true, true, BundledPluginAction.None)]
    [InlineData(true, true, false, BundledPluginAction.Replace)]  // any other copy, never a warning
    [InlineData(false, false, false, BundledPluginAction.None)]
    public void Dynamics_AlwaysMatchesTheBundledCopy(bool bundle, bool installed, bool identical, BundledPluginAction expected) =>
        Assert.Equal(expected, BundledPluginPolicy.DecideDynamics(bundle, installed, identical));

    // --- The connect step on a real folder ---

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ota-bundled-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(_root, "app");
    private string Plugins => Path.Combine(_root, "plugins");
    private readonly Dictionary<string, string> _records = new();
    private readonly HashSet<string> _replaced = new();

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static string Manifest(string name, Version version) =>
        // Every field a real manifest carries: OpenTabletDriver's reader requires several of them.
        $$"""
        { "Name": "{{name}}", "Owner": "Kuuuube", "Creator": "X9VoiD", "Description": "test",
          "PluginVersion": "{{version}}", "SupportedDriverVersion": "{{PenOutputPluginService.OtdVersion}}",
          "MaxSupportedDriverVersion": null, "RepositoryUrl": "https://example.invalid/repo",
          "DownloadUrl": "https://example.invalid/p.zip", "CompressionFormat": "zip", "SHA256": "00",
          "WikiUrl": "https://example.invalid/wiki", "LicenseIdentifier": "GPL-3.0-only" }
        """;

    private void Bundle(Version ink)
    {
        var dir = Path.Combine(App, "BundledPlugins", "WindowsInk");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "metadata.json"), Manifest("Windows Ink", ink));
        File.WriteAllText(Path.Combine(dir, "WindowsInk.dll"), $"ink {ink}");
        var dyn = Path.Combine(App, "BundledPlugins", "OpenTabletArtistDynamics");
        Directory.CreateDirectory(dyn);
        File.WriteAllText(Path.Combine(dyn, "OpenTabletArtist.Dynamics.dll"), "dynamics v-bundled");
    }

    private void Installed(Version ink, params string[] extraFiles)
    {
        var dir = Path.Combine(Plugins, "Windows Ink");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "metadata.json"), Manifest("Windows Ink", ink));
        foreach (var f in extraFiles) File.WriteAllText(Path.Combine(dir, f), "old");
    }

    private void InstalledDynamics(string content)
    {
        var dir = Path.Combine(Plugins, "OpenTabletArtistDynamics");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "OpenTabletArtist.Dynamics.dll"), content);
    }

    private BundledPluginSyncResult Sync() => BundledPluginSync.SyncFiles(App, Plugins,
        [PenOutputBackend.VMultiWindowsInk], k => _records.GetValueOrDefault(k), (k, v) => _records[k] = v, _replaced);

    private Version? InkInFolder() =>
        OtdHealth.Collector.FileProbes.ReadPlugin(Plugins, "Windows Ink")?.PluginVersion;

    private string DynamicsInFolder() =>
        File.ReadAllText(Path.Combine(Plugins, "OpenTabletArtistDynamics", "OpenTabletArtist.Dynamics.dll"));

    [Fact]
    public void FirstConnection_InstallsAllFromTheRelease_AndRecordsWhatItPutThere()
    {
        Bundle(V2);
        Directory.CreateDirectory(Plugins);

        var result = Sync();

        Assert.True(result.Installed);
        Assert.False(result.Replaced);   // nothing was loaded before, so a load is enough: no restart
        Assert.Equal(V2, InkInFolder());
        Assert.Equal("dynamics v-bundled", DynamicsInFolder());
        Assert.Equal("2.0.0", _records[BundledPluginSync.RecordKey("Windows Ink")]);
    }

    [Fact]
    public void LaterConnections_ChangeNothing()
    {
        Bundle(V2);
        Directory.CreateDirectory(Plugins);
        Sync();

        var again = Sync();

        Assert.False(again.Installed);
        Assert.False(again.Replaced);
    }

    [Fact]
    public void AfterAnOtaUpdate_ItsOwnOlderCopyIsReplaced_AndOldFilesGo()
    {
        Bundle(V2);
        Installed(V1, "Removed.dll");
        InstalledDynamics("dynamics v-bundled");
        _records[BundledPluginSync.RecordKey("Windows Ink")] = "1.0.0";

        var result = Sync();

        Assert.True(result.Replaced);    // the daemon has the old one loaded: it takes a restart
        Assert.Equal(V2, InkInFolder());
        Assert.False(File.Exists(Path.Combine(Plugins, "Windows Ink", "Removed.dll")));
        Assert.Equal("2.0.0", _records[BundledPluginSync.RecordKey("Windows Ink")]);
    }

    [Theory]
    [InlineData(1)]   // older than the bundle
    [InlineData(3)]   // newer than the bundle
    public void AVersionSomeoneElsePutThere_IsLeftForHealth(int major)
    {
        Bundle(V2);
        Installed(new Version(major, 0, 0));
        InstalledDynamics("dynamics v-bundled");
        _records[BundledPluginSync.RecordKey("Windows Ink")] = "2.0.0";

        var result = Sync();

        Assert.False(result.Replaced);
        Assert.Equal(new Version(major, 0, 0), InkInFolder());
        Assert.Equal(["Windows Ink"], result.LeftForHealth);
    }

    [Fact]
    public void Dynamics_AnyOtherCopyIsReplaced_WithNoWarning()
    {
        Bundle(V2);
        Installed(V2);
        _records[BundledPluginSync.RecordKey("Windows Ink")] = "2.0.0";
        InstalledDynamics("someone else's build");

        var result = Sync();

        Assert.True(result.Replaced);
        Assert.Equal("dynamics v-bundled", DynamicsInFolder());
        Assert.Empty(result.LeftForHealth);
    }

    [Fact]
    public void AReplaceThatDidntTake_IsNotTriedAgainThisRun()
    {
        Bundle(V2);
        Installed(V1);
        InstalledDynamics("dynamics v-bundled");
        _records[BundledPluginSync.RecordKey("Windows Ink")] = "1.0.0";
        Sync();
        // Something puts the old one back before the restart's reconnect.
        Installed(V1);
        _records[BundledPluginSync.RecordKey("Windows Ink")] = "1.0.0";

        var second = Sync();

        Assert.False(second.Replaced);   // no second restart
        Assert.Equal(["Windows Ink"], second.LeftForHealth);
    }

    [Fact]
    public void ABuildWithNoPenPluginBundle_InstallsOnlyDynamics()
    {
        var dyn = Path.Combine(App, "BundledPlugins", "OpenTabletArtistDynamics");
        Directory.CreateDirectory(dyn);
        File.WriteAllText(Path.Combine(dyn, "OpenTabletArtist.Dynamics.dll"), "dynamics v-bundled");
        Directory.CreateDirectory(Plugins);

        var result = Sync();

        Assert.True(result.Installed);
        Assert.Null(InkInFolder());
    }

    // --- What Health says ---

    private static HealthInputs Inputs(string untested = "2.1.0", string bundled = "2.0.0", bool foreign = false,
        bool mismatch = false, bool? installed = true) => new()
        {
            DaemonConnected = true,
            ForeignDaemon = foreign,
            WinInkInstalled = installed,
            PenPointerInstalled = true,
            VMultiInstalled = true,
            PenPointerSupported = true,
            WinInkVersionMismatch = mismatch,
            WinInkUntestedVersion = untested,
            WinInkBundledVersion = bundled,
        };

    private static HealthIssue? Find(HealthInputs i, string id) =>
        HealthEvaluator.Evaluate(i).FirstOrDefault(x => x.Id == id);

    [Fact]
    public void Health_WarnsAboutAVersionOtaWasntTestedWith_AndFixRestoresIt()
    {
        var issue = Find(Inputs(), "winink.untestedVersion");

        Assert.NotNull(issue);
        Assert.Equal(HealthSeverity.Recommendation, issue!.Severity);
        Assert.Contains("v2.1.0", issue.Detail);
        Assert.Contains("v2.0.0", issue.Detail);
        Assert.Equal(new Remediation("Fix", RemediationArea.RestoreWindowsInk), issue.Remediation);
    }

    [Fact]
    public void Health_SaysNothingAboutTheBundledVersion() =>
        Assert.Null(Find(Inputs(untested: ""), "winink.untestedVersion"));

    [Fact]
    public void Health_AnIncompatiblePlugin_HasOneCard_NotTwo()
    {
        var issues = HealthEvaluator.Evaluate(Inputs(mismatch: true));
        Assert.DoesNotContain(issues, x => x.Id == "winink.untestedVersion");
        Assert.Contains(issues, x => x.Id == "winink.versionMismatch"
            && x.Remediation == new Remediation("Fix", RemediationArea.RestoreWindowsInk));
    }

    [Fact]
    public void Health_AMissingPlugin_FixInstallsTheBundledOne() =>
        Assert.Equal(new Remediation("Fix", RemediationArea.RestoreWindowsInk),
            Find(Inputs(untested: "", installed: false), "winink.notInstalled")?.Remediation);

    [Fact]
    public void Health_OnADaemonOtaDidntStart_OffersReview()
    {
        Assert.Equal(new Remediation("Review", RemediationArea.WindowsInk),
            Find(Inputs(foreign: true), "winink.untestedVersion")?.Remediation);
        Assert.Equal(new Remediation("Review", RemediationArea.WindowsInk),
            Find(Inputs(untested: "", installed: false, foreign: true), "winink.notInstalled")?.Remediation);
    }

    /// <summary>On OTA's own daemon the connect step is about to install a missing plugin, so a "not installed" card
    /// shown before it has run would flash on every start.</summary>
    [Theory]
    [InlineData(DaemonOwnership.Owned, false)]     // the connect step will install it: say nothing yet
    [InlineData(DaemonOwnership.External, true)]   // OTA installs nothing into it: say so at once
    public async Task Health_SaysNothingAboutAMissingPlugin_UntilTheConnectStepHasRun(DaemonOwnership owner, bool shownAtOnce)
    {
        var connection = new FakeConnectionState { IsConnected = true, Ownership = owner, BundledPluginsChecked = false };
        var snapshot = new HealthSnapshot
        {
            Platform = HealthPlatform.Windows,
            DaemonConnected = true,
            WinInkInstalled = false,
            VMultiInstalled = true,
            PenPointerSupported = true,
            PenPointerInstalled = true,
        };
        using var health = new HealthService(connection, new FakeDeviceData(), new DriverConflictMonitor(),
            _ => Task.FromResult(new OtdHealth.Collector.HealthAnalysisReport(snapshot, [], [])));
        await health.CurrentCollection.WaitAsync(TimeSpan.FromSeconds(10));
        health.Refresh();

        Assert.Equal(shownAtOnce, health.Issues.Any(x => x.Id == "winink.notInstalled"));

        connection.BundledPluginsChecked = true;   // the step has run, and the plugin is still missing
        Assert.Contains(health.Issues, x => x.Id == "winink.notInstalled");
    }

    /// <summary>
    /// The button table in docs/design/bundled-plugins.md: for both pen plugins and all three of their cards, Fix
    /// appears only where OTA can restore the bundled version, and Review appears on every card, beside Fix or
    /// alone. Review is there so someone can see what Fix would change before letting it act.
    /// </summary>
    [Theory]
    [InlineData("owned", true)]
    [InlineData("foreign", false)]
    [InlineData("no bundle", false)]
    public void Health_PluginCards_AlwaysOfferReview_AndFixOnlyWhereOtaCanRestore(string situation, bool fixShown)
    {
        bool foreign = situation == "foreign";
        string bundled = situation == "no bundle" ? "" : "2.0.0";
        HealthInputs Card(bool? installed, bool mismatch, string untested) => new()
        {
            IsWindows = true,
            DaemonConnected = true,
            ForeignDaemon = foreign,
            VMultiInstalled = true,
            PenPointerSupported = true,
            WinInkInstalled = installed,
            WinInkVersionMismatch = mismatch,
            WinInkUntestedVersion = untested,
            WinInkBundledVersion = bundled,
            PenPointerInstalled = installed,
            PenPointerVersionMismatch = mismatch,
            PenPointerUntestedVersion = untested,
            PenPointerBundledVersion = bundled,
        };
        var cases = new (HealthInputs Inputs, string Id, RemediationArea Restore, RemediationArea Page)[]
        {
            (Card(false, false, ""), "winink.notInstalled", RemediationArea.RestoreWindowsInk, RemediationArea.WindowsInk),
            (Card(true, true, ""), "winink.versionMismatch", RemediationArea.RestoreWindowsInk, RemediationArea.WindowsInk),
            (Card(true, false, "2.1.0"), "winink.untestedVersion", RemediationArea.RestoreWindowsInk, RemediationArea.WindowsInk),
            (Card(false, false, ""), "penpointer.notInstalled", RemediationArea.RestorePenPointer, RemediationArea.PenPointer),
            (Card(true, true, ""), "penpointer.versionMismatch", RemediationArea.RestorePenPointer, RemediationArea.PenPointer),
            (Card(true, false, "2.1.0"), "penpointer.untestedVersion", RemediationArea.RestorePenPointer, RemediationArea.PenPointer),
        };
        foreach (var (inputs, id, restore, page) in cases)
        {
            var issue = Find(inputs, id);
            Assert.True(issue != null, $"{id} ({situation}) is missing");
            var review = new Remediation("Review", page);
            if (fixShown)
            {
                Assert.Equal(new Remediation("Fix", restore), issue!.Remediation);
                Assert.Equal(review, issue.Secondary);
            }
            else
            {
                Assert.Equal(review, issue!.Remediation);
                Assert.Null(issue.Secondary);   // never two Reviews
            }
        }
    }

    [Fact]
    public void Health_WithNoBundleToRestore_OffersReview() =>
        Assert.Equal(new Remediation("Review", RemediationArea.WindowsInk),
            Find(Inputs(untested: "", bundled: "", installed: false), "winink.notInstalled")?.Remediation);
}
