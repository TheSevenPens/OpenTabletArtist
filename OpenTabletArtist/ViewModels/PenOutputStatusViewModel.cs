using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// Whether this PC is set up for each pen-output method (Windows only), from the health check, with each method's
/// plugin. Driver › plugins shows it on the two plugins' cards, and the tablet page reads it for the method a tablet is
/// on. Each tablet picks its own method on its basics tab; nothing here changes a tablet
/// (docs/design/per-tablet-pen-output.md, decision 3).
/// </summary>
public sealed partial class PenOutputStatusViewModel : ObservableObject, IDisposable
{
    private readonly INotifyPropertyChanged? _source;
    private readonly Func<HealthSnapshot?> _snapshot;
    private readonly Func<VMultiStatus?> _vmulti;

    /// <summary>What installs, updates and removes each plugin: a <see cref="PenPluginViewModel"/>, typed as object so
    /// this can be tested without a daemon session.</summary>
    public object PenPointerPlugin { get; }
    public object WindowsInkPlugin { get; }

    [ObservableProperty] private PenOutputStatus _windowsInk;
    [ObservableProperty] private PenOutputStatus _penPointer;

    /// <param name="health">Where the status comes from: the health check's snapshot with live observations
    /// merged in (<see cref="HealthService.EffectiveSnapshot"/>), the same facts the Health cards are made from,
    /// and its VMulti probe. Null in tests, with <paramref name="snapshot"/> and <paramref name="vmulti"/> instead.</param>
    public PenOutputStatusViewModel(object penPointerPlugin, object windowsInkPlugin,
        HealthService? health = null, Func<HealthSnapshot?>? snapshot = null, Func<VMultiStatus?>? vmulti = null)
    {
        PenPointerPlugin = penPointerPlugin;
        WindowsInkPlugin = windowsInkPlugin;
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
