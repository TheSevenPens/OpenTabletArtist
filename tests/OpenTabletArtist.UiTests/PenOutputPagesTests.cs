using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OpenTabletArtist.Services;
using OpenTabletArtist.Tests;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OtdHealth;
using OtdInterop.Tests;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The read-only pen-output column of the driver page's plugins tab, with the VMulti driver in it (docs/design/per-tablet-pen-output.md),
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

    [AvaloniaFact]
    public void ThePenOutputColumn_HasOneSectionPerMethod_WithItsStatusAndPluginActions_AndNoPicker()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        using var section = new PenOutputStatusViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            snapshot: () => VMultiMissing);
        using var errors = BindingErrors.Capture();
        var view = new PenOutputStatusView { DataContext = section };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PenOutputStatusView));

        var texts = Visible(view);
        Assert.Contains("windows ink (vmulti)", texts);
        Assert.Contains("windows pen pointer", texts);
        Assert.Contains(texts, t => t.StartsWith("Not ready: install the VMulti driver"));
        Assert.Contains("VMulti driver: Not installed", texts);
        Assert.Contains(texts, t => t.StartsWith("Ready. Tablets set to Windows Pen Pointer"));
        Assert.Contains("Used by Huion HS611.", texts);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>()     // it is in the list on the left
            .SelectMany(t => t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? []),
            t => t?.Contains("Plugin version") == true);

        // One section per method: the status and the plugin share it, so there is no separate plugin card
        // (no "windows ink plugin" heading) and each section carries its plugin's actions.
        Assert.Equal(2, view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.Section>().Count());
        Assert.DoesNotContain("windows ink plugin", texts);
        Assert.DoesNotContain("windows pen pointer plugin", texts);
        var menus = view.GetVisualDescendants().OfType<OpenTabletArtist.Controls.IconButton>()
            .Select(Avalonia.Automation.AutomationProperties.GetName).ToArray();
        Assert.Equal(new[] { "Windows Ink plugin actions", "Windows Pen Pointer plugin actions" }, menus);
        Assert.Empty(view.GetVisualDescendants().OfType<ComboBox>());
        Assert.Empty(view.GetVisualDescendants().OfType<Expander>());
    }

    [AvaloniaFact]
    public void ThePluginsTab_ListsPlugins_AndShowsThePenOutputColumn_OnTheRight()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        using var section = new PenOutputStatusViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            snapshot: () => VMultiMissing);

        using var errors = BindingErrors.Capture();
        var view = new PluginsView { DataContext = new PluginsViewModel(session, session, section) };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PluginsView));

        var texts = Visible(view);
        Assert.Contains("installed plugins", texts);
        Assert.Contains("windows ink (vmulti)", texts);
        Assert.Contains("windows pen pointer", texts);

        // The status sits in the right column, beside the list.
        Assert.Single(view.GetVisualDescendants().OfType<PenOutputStatusView>());
        var host = view.GetVisualDescendants().OfType<ContentControl>().Single(c => ReferenceEquals(c.Content, section));
        Assert.Equal(2, Grid.GetColumn(host));
    }

    [AvaloniaFact]
    public void ThePluginsTab_HasNoPenOutputColumn_WithoutASection()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());

        using var errors = BindingErrors.Capture();
        var view = new PluginsView { DataContext = new PluginsViewModel(session, session) };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PluginsView));

        var texts = Visible(view);
        Assert.Contains("installed plugins", texts);
        Assert.DoesNotContain("windows ink (vmulti)", texts);
    }

    /// <summary>The column is half the window, so at the smallest window its lines have to wrap.</summary>
    [AvaloniaFact]
    public void InANarrowColumn_EveryLineWraps()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        using var section = new PenOutputStatusViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            snapshot: () => VMultiMissing with { WinInkInstalled = false, PenPointerInstalled = false });
        var view = new PenOutputStatusView { DataContext = section, Width = 260 };
        HarnessTests.Show(view);

        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            string words = text.Text ?? text.Inlines?.Text ?? "";
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"cut off: {words}");
            Assert.True(text.TranslatePoint(new Point(text.Bounds.Width, 0), view)!.Value.X <= 261, $"past the edge: {words}");
        }
    }

    /// <summary>VMulti is what the Windows Ink plugin needs, so it is in that method's section and not in the other's.</summary>
    [AvaloniaFact]
    public void TheVMultiDriver_SitsUnderTheWindowsInkPlugin()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        using var vmulti = new VMultiViewModel(new FakeDialogService(), health);
        using var section = new PenOutputStatusViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            snapshot: () => VMultiMissing, vmultiDriver: vmulti);
        using var errors = BindingErrors.Capture();
        var view = new PenOutputStatusView { DataContext = section };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PenOutputStatusView));

        var driver = Assert.Single(view.GetVisualDescendants().OfType<VMultiView>());
        double Y(Control c) => c.TranslatePoint(default, view)!.Value.Y;
        TextBlock Heading(string text) => view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == text);
        Assert.InRange(Y(driver), Y(Heading("windows ink (vmulti)")), Y(Heading("windows pen pointer")));
    }
}
