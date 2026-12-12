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

/// <summary>Phase 4 of docs/design/windows-pen-pointer.md: the ADVANCED → OUTPUT tab (the pen-output section) and the
/// VMulti page, built on the real App with real view models, checked for binding errors and content.</summary>
[Collection("AppSettingsFile")]
public class PenOutputPagesTests : IDisposable
{
    public PenOutputPagesTests() => PenOutputSettings.Preference = PenOutputPreference.Automatic;
    public void Dispose() => PenOutputSettings.Preference = PenOutputPreference.Automatic;

    private static HealthService Health() =>
        new(new FakeConnectionState { IsConnected = true }, new FakeDeviceData(), new DriverConflictMonitor(),
            _ => new TaskCompletionSource<OtdHealth.Collector.HealthAnalysisReport>().Task);

    private static string[] Texts(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();

    [AvaloniaFact]
    public void TheOutputTab_ShowsTheMethod_AndThePenPointerCard_OnASupportedPc()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());
        var health = Health();
        using var section = new PenOutputMethodViewModel(
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.PenPointer),
            new PenPluginViewModel(session, new FakeDialogService(), health, PenOutputBackend.VMultiWindowsInk),
            penPointerSupported: () => true, windowsVersion: () => "24H2 (build 26100.4061)");
        using var errors = BindingErrors.Capture();
        var view = new OutputView { DataContext = section };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(OutputView));

        var texts = Texts(view);
        Assert.Contains("pen input method", texts);
        Assert.Contains("Windows Pen Pointer", texts);
        Assert.Contains(texts, t => t.Contains("24H2 (build 26100.4061)") && t.Contains("no extra driver"));
        Assert.Contains("windows pen pointer plugin", texts);               // the open card is the method's
        Assert.Contains("Needs a recent version of Windows 11. No extra driver.", texts);
        Assert.DoesNotContain("Needs the VMulti driver, on Advanced → Drivers.", texts);   // collapsed card
        Assert.Contains(view.GetVisualDescendants().OfType<Expander>(),
            e => e.Header as string == "Windows Ink plugin (not in use)");
    }

    [AvaloniaFact]
    public void ThePluginsTab_ListsPlugins_WithoutThePenOutputSection()
    {
        var session = new AppSession(FakeSession.Over(new FakeDaemonTransport(), new MemorySettingsFileStore()), new FakeLifecycle());

        using var errors = BindingErrors.Capture();
        var view = new PluginsView { DataContext = new PluginsViewModel(session, session) };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(PluginsView));

        var texts = Texts(view);
        Assert.Contains("installed plugins", texts);
        Assert.DoesNotContain("pen input method", texts);
    }

    [AvaloniaFact]
    public void TheVMultiPage_SaysItIsNotNeeded_UnderPenPointer_AndDropsTheWindowsInkPointer()
    {
        using var vm = new VMultiViewModel(new FakeDialogService(), Health(), () => PenOutputBackend.PenPointer);

        using var errors = BindingErrors.Capture();
        var view = new VMultiView { DataContext = vm };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(VMultiView));

        var visible = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "").ToArray();
        Assert.Contains(visible, t => t.StartsWith("Not needed on this PC"));
        Assert.DoesNotContain("Pairs with the Windows Ink plugin, on Advanced → Output.", visible);
    }

    [AvaloniaFact]
    public void TheVMultiPage_KeepsTheWindowsInkPointer_UnderVMulti()
    {
        using var vm = new VMultiViewModel(new FakeDialogService(), Health(), () => PenOutputBackend.VMultiWindowsInk);

        var view = new VMultiView { DataContext = vm };
        HarnessTests.Show(view);

        var visible = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "").ToArray();
        Assert.DoesNotContain(visible, t => t.StartsWith("Not needed on this PC"));
        Assert.Contains("Pairs with the Windows Ink plugin, on Advanced → Output.", visible);
    }
}
