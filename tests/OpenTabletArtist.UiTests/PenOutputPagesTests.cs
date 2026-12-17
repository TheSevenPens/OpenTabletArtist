using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OtdHealth;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The driver page's plugins and vmulti tabs (docs/design/per-tablet-pen-output.md, decision 3),
/// built on the real App with real view models, checked for binding errors and content.</summary>
public class PenOutputPagesTests
{
    private static HealthService Health() =>
        new(new FakeConnectionState { IsConnected = true }, new FakeDeviceData(), new DriverConflictMonitor(),
            _ => new TaskCompletionSource<OtdHealth.Collector.HealthAnalysisReport>().Task);

    private static string[] Visible(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? [])).ToArray();

    private static readonly HealthSnapshot VMultiMissing = new()
    {
        Platform = HealthPlatform.Windows,
        DaemonConnected = true,
        WinInkInstalled = true,
        VMultiInstalled = false,
        PenPointerSupported = true,
        PenPointerInstalled = true,
        WindowsVersion = "24H2 (build 26100.4061)",
        Tablets = [new("Huion HS611", true, false, OutputModeIsPenPointer: true)],
    };

    /// <summary>Health looks again by itself when data loads. The plugins' own refresh asking for it too ran the whole
    /// check three times every 30 seconds.</summary>
    [AvaloniaFact]
    public async Task ADataLoad_RunsTheHealthCheckOnce()
    {
        var daemon = new FakeDaemonTransport();
        var session = new AppSession(FakeSession.Over(daemon, new MemorySettingsFileStore()), new FakeLifecycle());
        int checks = 0;
        using var health = new HealthService(session, session, new DriverConflictMonitor(), _ =>
        {
            checks++;
            return new TaskCompletionSource<OtdHealth.Collector.HealthAnalysisReport>().Task;
        });
        using var ink = new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk);
        using var pointer = new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer);
        daemon.Reconnect();
        for (int i = 0; i < 100 && !session.IsConnected; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
        await session.RefreshAsync();

        int loads = 0;
        session.DataLoaded += () => loads++;
        checks = 0;
        await session.RefreshAsync();

        Assert.True(loads > 0, "the scenario must load data");
        Assert.Equal(loads, checks);
    }

    /// <summary>A plugin folder on disk, as the daemon lays it out.</summary>
    private sealed class PluginFolder : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("ota-plugins").FullName;

        public PluginFolder Add(string name, string dll, string? manifest = null)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
            File.WriteAllText(Path.Combine(dir, dll), "");
            if (manifest != null) File.WriteAllText(Path.Combine(dir, "metadata.json"), manifest);
            return this;
        }

        public PluginFolder AddBoth() =>
            Add("Windows Ink", "WindowsInk.dll", """{"PluginVersion":"0.5.2"}""")
                .Add("Windows Pen Pointer", "WindowsPenPointer.dll", """{"PluginVersion":"0.5.6"}""");

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private static readonly VMultiStatus Working = new(VMultiCheck.Read, true, true, true, "", "", "");

    private static (PluginsViewModel Page, PenOutputStatusViewModel Status) Page(FakeDeviceData data,
        Func<HealthSnapshot?> snapshot, Action? openVMulti = null)
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        var status = new PenOutputStatusViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            snapshot: snapshot, vmulti: () => Working);
        return (new PluginsViewModel(data, status, openVMulti), status);
    }

    [AvaloniaFact]
    public void EachPlugin_IsListedOnce_WithItsStatusVersionTabletsAndActions()
    {
        using var folder = new PluginFolder().AddBoth()
            .Add("OpenTabletArtistDynamics", "OpenTabletArtist.Dynamics.dll")
            .Add("Some Filter", "SomeFilter.dll", """{"PluginVersion":"2.0","Description":"Does a thing"}""");
        var (page, status) = Page(new FakeDeviceData { PluginDirectory = folder.Root }, () => VMultiMissing);
        using var _ = status;
        using var errors = BindingErrors.Capture();
        var view = new PluginsView { DataContext = page };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PluginsView));

        // The default method first, then the other one, then the rest by name.
        Assert.Equal(["Windows Ink", "Windows Pen Pointer", "OpenTabletArtistDynamics", "Some Filter"], page.Cards.Select(c => c.Name));
        Assert.Equal(["Not ready", "Ready", "Installed", "Installed"], page.Cards.Select(c => c.Status));

        var texts = Visible(view);
        Assert.All(page.Cards, c => Assert.Single(texts, t => t == c.Name));
        Assert.Contains("0.5.2", texts);
        Assert.Contains("2.0", texts);
        Assert.Contains("Does a thing", texts);
        Assert.Contains(texts, t => t.StartsWith("Not ready: install the VMulti driver"));
        Assert.Contains("Used by Huion HS611.", texts);
        Assert.Contains("This version of Windows: Can run it (24H2 (build 26100.4061))", texts);

        // Only the two OTA manages have actions, after the folder's own.
        var menus = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.IconButton>().Where(b => b.IsEffectivelyVisible)
            .Select(Avalonia.Automation.AutomationProperties.GetName).ToArray();
        Assert.Equal(new[] { "Plugin folder actions", "Windows Ink plugin actions", "Windows Pen Pointer plugin actions" }, menus);
        Assert.Empty(view.GetVisualDescendants().OfType<ComboBox>());       // a tablet picks its method on its own page
    }

    /// <summary>VMulti is on its own tab, so the plugin that needs it says how it is and leads there.</summary>
    [AvaloniaFact]
    public void OnlyWindowsInk_ShowsTheVMultiDriver_AndItLeadsToItsTab()
    {
        using var folder = new PluginFolder().AddBoth();
        int opened = 0;
        var current = VMultiMissing;
        var (page, status) = Page(new FakeDeviceData { PluginDirectory = folder.Root }, () => current, () => opened++);
        using var _ = status;
        var view = new PluginsView { DataContext = page };
        HarnessTests.Show(view);

        Button Link() => Assert.Single(view.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("driverLink") && b.IsEffectivelyVisible);
        OpenTabletArtist.Controls.Chip Chip() => Link().GetVisualDescendants().OfType<OpenTabletArtist.Controls.Chip>().Single();
        Assert.Equal("VMulti driver: not installed ›", Chip().Text);
        Assert.Equal(OpenTabletArtist.Controls.ChipKind.Warning, Chip().Kind);
        Link().Command!.Execute(null);
        Assert.Equal(1, opened);

        current = VMultiMissing with { VMultiInstalled = true };
        status.Refresh();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("VMulti driver: installed ›", Chip().Text);
        Assert.Equal(OpenTabletArtist.Controls.ChipKind.Accent, Chip().Kind);
        Assert.Equal("Ready", page.Cards[0].Status);
        Assert.Equal("", page.Cards[0].Note);       // ready says it all
    }

    /// <summary>A missing pen-output plugin keeps its card, because that is where it is installed from.</summary>
    [AvaloniaFact]
    public void AMissingPenOutputPlugin_StillHasACard()
    {
        using var folder = new PluginFolder();
        var (page, status) = Page(new FakeDeviceData { PluginDirectory = folder.Root },
            () => VMultiMissing with { WinInkInstalled = false, PenPointerInstalled = false, PenPointerSupported = false });
        using var _ = status;

        Assert.Equal(["Not installed", "Not available"], page.Cards.Select(c => c.Status));
        Assert.All(page.Cards, c => { Assert.True(c.Warn); Assert.NotNull(c.Actions); Assert.Equal("", c.Version); });
    }

    /// <summary>When the folder can't be read, nothing is known to be missing.</summary>
    [AvaloniaFact]
    public void WithoutAPluginFolder_NothingIsCalledMissing()
    {
        var (page, status) = Page(new FakeDeviceData(), () => null);
        using var _ = status;

        Assert.Equal(["", ""], page.Cards.Select(c => c.Status));
        Assert.All(page.Cards, c => Assert.Equal("Checking...", c.Note));
        Assert.StartsWith("Plugin directory not available", page.EmptyMessage);
    }

    /// <summary>Rebuilding the cards closes an open menu, so a check that found nothing new must not do it.</summary>
    [AvaloniaFact]
    public void ACheckThatFindsNothingNew_LeavesTheCardsAlone()
    {
        using var folder = new PluginFolder().AddBoth();
        var current = VMultiMissing;
        var data = new FakeDeviceData { PluginDirectory = folder.Root };
        var (page, status) = Page(data, () => current);
        using var _ = status;
        var before = page.Cards;

        status.Refresh();
        data.RaiseDataLoaded();
        Assert.Same(before, page.Cards);

        current = current with { VMultiInstalled = true };
        status.Refresh();
        Assert.NotSame(before, page.Cards);
    }

    [AvaloniaFact]
    public void APluginsTablets_AreTheConnectedOnesWithItOn()
    {
        using var folder = new PluginFolder().Add("OpenTabletArtistDynamics", "OpenTabletArtist.Dynamics.dll");
        ProfileItem Tablet(string name, bool connected, bool on)
        {
            var profile = new Profile
            {
                Tablet = name, OutputMode = new PluginSettingStore(typeof(OpenTabletDriver.Desktop.Output.AbsoluteMode), true),
                AbsoluteModeSettings = new AbsoluteModeSettings { Display = new AreaSettings(), Tablet = new AreaSettings() }, RelativeModeSettings = RelativeModeSettings.GetDefaults(),
                BindingSettings = new BindingSettings(), Filters = [],
            };
            profile.Filters.Add(new PluginSettingStore(typeof(OpenTabletDriver.Desktop.Output.AbsoluteMode), on) { Path = PressureCurveProfile.FilterTypeName });
            return new ProfileItem(profile, connected, null);
        }
        var page = new PluginsViewModel(new FakeDeviceData
        {
            PluginDirectory = folder.Root,
            Profiles = [Tablet("Here", true, true), Tablet("Off", true, false), Tablet("Gone", false, true)],
        });

        Assert.Equal("Used by Here.", Assert.Single(page.Cards).UsedBy);
    }

    /// <summary>Off Windows there are no pen-output plugins to speak of, only what is in the folder.</summary>
    [AvaloniaFact]
    public void OffWindows_OnlyTheInstalledPluginsAreListed()
    {
        using var folder = new PluginFolder().Add("Some Filter", "SomeFilter.dll");
        using var errors = BindingErrors.Capture();
        var view = new PluginsView { DataContext = new PluginsViewModel(new FakeDeviceData { PluginDirectory = folder.Root }) };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PluginsView));

        var texts = Visible(view);
        Assert.Contains("Some Filter", texts);
        Assert.DoesNotContain("Windows Ink", texts);
        Assert.DoesNotContain(texts, t => t.Contains("pen output"));
    }

    /// <summary>At the smallest window the lines have to wrap.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void InANarrowWindow_EveryLineWraps(bool vmultiTab)
    {
        using var folder = new PluginFolder().AddBoth();
        var (page, status) = Page(new FakeDeviceData { PluginDirectory = folder.Root }, () => VMultiMissing);
        using var _ = status;
        using var vmulti = new VMultiViewModel(new FakeDialogService(), Health()) { ShowInstallButton = true, ShowNotInstalledNote = true, Tablets = "Used by Wacom PTH-660." };
        Control view = vmultiTab ? new VMultiView { DataContext = vmulti, Width = 300 } : new PluginsView { DataContext = page, Width = 300 };
        HarnessTests.Show(view);

        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            string words = text.Text ?? text.Inlines?.Text ?? "";
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {words}");
            Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), view)!.Value.X <= 301, $"past the edge: {words}");
        }
    }

    [AvaloniaFact]
    public void TheVMultiTab_LeadsToThePlugin_AndOffersToInstallOnlyWhenMissing()
    {
        int opened = 0;
        using var vmulti = new VMultiViewModel(new FakeDialogService(), Health(), () => opened++);
        using var errors = BindingErrors.Capture();
        var view = new VMultiView { DataContext = vmulti };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(VMultiView));

        var link = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PluginsLink");
        link.Command!.Execute(null);
        Assert.Equal(1, opened);

        var install = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InstallButton");
        Assert.False(install.IsVisible);            // not known yet
        vmulti.ShowInstallButton = true;
        Assert.True(install.IsVisible);
    }
}
