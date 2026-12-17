using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>One pen-output method's section on driver › plugins: its status from the health check, its
/// plugin (a <see cref="PenPluginViewModel"/>; typed as object so the page can be tested without a daemon
/// session) and the driver it needs, shown together so each fact appears once.</summary>
/// <param name="Driver">The VMulti driver, for Windows Ink; null for a method that needs none.</param>
public sealed record PenMethodSection(PenOutputStatus Status, object Plugin, object? Driver = null);

/// <summary>
/// The pen-output column of driver › plugins (Windows only): one section per pen-output method, with whether
/// it is ready, the facts behind that, its plugin's version and actions, and the connected tablets on it. Each tablet picks its own method
/// on its output tab; nothing here changes a tablet (docs/design/per-tablet-pen-output.md, decision 3).
/// </summary>
public sealed partial class PenOutputStatusViewModel : ObservableObject, IDisposable
{
    private readonly INotifyPropertyChanged? _source;
    private readonly Func<HealthSnapshot?> _snapshot;
    private readonly Func<VMultiStatus?> _vmulti;

    /// <summary>The two plugin cards. Typed as object so the page can be tested without a daemon session:
    /// it shows each through the <see cref="PenPluginViewModel"/> DataTemplate.</summary>
    public object PenPointerPlugin { get; }
    public object WindowsInkPlugin { get; }

    /// <summary>The VMulti driver's card, shown with Windows Ink: the plugin does nothing without it, and they used to
    /// be on two pages that each had to say where the other was (#695).</summary>
    public object? VMultiDriver { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindowsInkSection))] private PenOutputStatus _windowsInk;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PenPointerSection))] private PenOutputStatus _penPointer;

    public PenMethodSection WindowsInkSection => new(WindowsInk, WindowsInkPlugin, VMultiDriver);
    public PenMethodSection PenPointerSection => new(PenPointer, PenPointerPlugin);

    /// <param name="health">Where the status comes from: the health check's snapshot with live observations
    /// merged in (<see cref="HealthService.EffectiveSnapshot"/>), the same facts the Health cards are made from,
    /// and its VMulti probe. Null in tests, with <paramref name="snapshot"/> and <paramref name="vmulti"/> instead.</param>
    public PenOutputStatusViewModel(object penPointerPlugin, object windowsInkPlugin,
        HealthService? health = null, Func<HealthSnapshot?>? snapshot = null, Func<VMultiStatus?>? vmulti = null,
        object? vmultiDriver = null)
    {
        PenPointerPlugin = penPointerPlugin;
        WindowsInkPlugin = windowsInkPlugin;
        VMultiDriver = vmultiDriver;
        _source = health;
        _snapshot = snapshot ?? (() => health?.EffectiveSnapshot);
        _vmulti = vmulti ?? (() => health == null ? null : VMultiStatus.From(health.Analysis));
        (_windowsInk, _penPointer) = PenOutputStatus.Describe(_snapshot(), _vmulti());
        if (_source != null) _source.PropertyChanged += OnHealthChanged;
    }

    private void OnHealthChanged(object? sender, PropertyChangedEventArgs e)
    {
        // As on the VMulti card: a null report (the daemon went away) keeps the last answer on screen.
        if (e.PropertyName == nameof(HealthService.EffectiveSnapshot) && _snapshot() is { } s) Refresh(s);
    }

    /// <summary>Re-reads the status. Public for tests that change the snapshot.</summary>
    public void Refresh(HealthSnapshot? snapshot = null) =>
        (WindowsInk, PenPointer) = PenOutputStatus.Describe(snapshot ?? _snapshot(), _vmulti());

    public void Dispose()
    {
        if (_source != null) _source.PropertyChanged -= OnHealthChanged;
        (PenPointerPlugin as IDisposable)?.Dispose();
        (WindowsInkPlugin as IDisposable)?.Dispose();
    }
}
