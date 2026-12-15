using System;
using System.Linq;
using System.Threading.Tasks;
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

/// <summary>The read-only pen-output column of ADVANCED → PLUGINS and the VMulti page (docs/design/per-tablet-pen-output.md),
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

    /// <summary>VMulti is never "not needed" (question B): the page always points at its Windows Ink pair.</summary>
    [AvaloniaFact]
    public void TheVMultiPage_AlwaysPairsWithWindowsInk_AndNeverSaysNotNeeded()
    {
        using var vm = new VMultiViewModel(new FakeDialogService(), Health());

        using var errors = BindingErrors.Capture();
        var view = new VMultiView { DataContext = vm };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(VMultiView));

        var visible = Visible(view);
        Assert.DoesNotContain(visible, t => t.StartsWith("Not needed on this PC"));
        Assert.Contains("Pairs with the Windows Ink plugin, on Advanced → Plugins.", visible);
    }
}
