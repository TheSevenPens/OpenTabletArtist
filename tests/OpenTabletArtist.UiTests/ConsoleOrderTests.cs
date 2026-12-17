using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.ViewModels;
using OpenTabletArtist.Views;
using OpenTabletDriver.Plugin;
using OpenTabletDriver.Plugin.Logging;
using OtdInterop;
using Xunit;

namespace OpenTabletArtist.UiTests;

/// <summary>The console shows the newest message first unless the user picks the other order. Oldest first opened on a
/// screen of start-up messages, with a night's errors out of sight below them.</summary>
public class ConsoleOrderTests : IDisposable
{
    private sealed class Log : IDaemonLogSource
    {
        public List<LogMessage> Buffered { get; } = [];
        public event Action<LogMessage>? LogReceived;
        public Task<List<LogMessage>> GetCurrentLogAsync() => Task.FromResult(Buffered.ToList());
        public void Push(string text, LogLevel level = LogLevel.Info) => LogReceived?.Invoke(Message(text, level));
    }

    private static LogMessage Message(string text, LogLevel level) => new() { Group = "G", Message = text, Level = level, Time = DateTime.Now };

    // The order is remembered, so each test starts and ends at the default.
    public ConsoleOrderTests() => Reset();
    public void Dispose() => Reset();
    private static void Reset() => OpenTabletArtist.Services.AppSettings.Set("console.order", "");

    private static string[] Shown(LogViewModel vm) => vm.Entries.Select(e => e.Message).ToArray();

    private static async Task<(LogViewModel Vm, Log Log)> Open(int buffered)
    {
        var log = new Log();
        for (int i = 1; i <= buffered; i++) log.Buffered.Add(Message($"{i}", LogLevel.Info));
        var vm = new LogViewModel(log, new OpenTabletArtist.Tests.FakeConnectionState { IsConnected = true });
        for (int i = 0; i < 100 && vm.Entries.Count < buffered; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); }
        return (vm, log);
    }

    [AvaloniaFact]
    public async Task NewestIsFirst_ForBufferedAndArrivingMessages()
    {
        var (vm, log) = await Open(3);
        Assert.Equal(["3", "2", "1"], Shown(vm));

        log.Push("4"); log.Push("5");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["5", "4", "3", "2", "1"], Shown(vm));
        Assert.Equal(0, vm.NewestIndex);
        Assert.StartsWith("[", vm.BuildLogText());
        Assert.True(vm.BuildLogText().IndexOf("G: 5", StringComparison.Ordinal) < vm.BuildLogText().IndexOf("G: 1", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task TheOtherOrder_TurnsTheListRound_KeepsTakingMessages_AndIsRemembered()
    {
        var (vm, log) = await Open(3);
        vm.Order = LogViewModel.OldestFirst;
        Assert.Equal(["1", "2", "3"], Shown(vm));

        log.Push("4");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["1", "2", "3", "4"], Shown(vm));
        Assert.Equal(3, vm.NewestIndex);

        Assert.Equal(LogViewModel.OldestFirst, (await Open(1)).Vm.Order);
        vm.Order = LogViewModel.NewestFirst;
        Assert.Equal(["4", "3", "2", "1"], Shown(vm));
    }

    [AvaloniaFact]
    public async Task WhenFull_TheOldestDropsOff()
    {
        var (vm, log) = await Open(5000);
        log.Push("new");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(5000, vm.Entries.Count);
        Assert.Equal("new", vm.Entries[0].Message);
        Assert.Equal("2", vm.Entries[^1].Message);
    }

    [AvaloniaFact]
    public async Task ThePage_KeepsTheNewestInView_AtEitherEnd()
    {
        var (vm, log) = await Open(300);
        using var errors = BindingErrors.Capture();
        var view = new LogView { DataContext = vm, Width = 900, Height = 400 };
        HarnessTests.Show(view);
        errors.AssertNone(nameof(LogView));
        var scroll = view.GetVisualDescendants().OfType<ListBox>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
        bool InView(string message) => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == message
            && t.TranslatePoint(default, scroll) is { Y: >= 0 } p && p.Y < scroll.Bounds.Height);

        Assert.True(InView("300"));
        log.Push("arrived");
        Dispatcher.UIThread.RunJobs(); view.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        Assert.True(InView("arrived"));

        vm.Order = LogViewModel.OldestFirst;
        Dispatcher.UIThread.RunJobs(); view.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        Assert.True(InView("arrived"));
        Assert.False(InView("1"));
    }
}
