using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The pen-output section of the Plugins page (Windows only): the "pen input method" row, with the
/// method in use, why, and the Automatic / Windows Pen Pointer / VMulti + Windows Ink override; then the
/// in-use method's plugin card; then the other method's card, collapsed, so a plugin that is no longer used
/// can still be removed. See docs/design/windows-pen-pointer.md, section 6.
/// </summary>
public sealed partial class PenOutputMethodViewModel : ObservableObject, IDisposable
{
    private readonly Func<bool?> _penPointerSupported;
    private readonly Func<string> _windowsVersion;

    /// <summary>One choice in the override picker.</summary>
    public sealed record Option(PenOutputPreference Preference, string Label)
    {
        public override string ToString() => Label;
    }

    public IReadOnlyList<Option> Options { get; } =
    [
        new(PenOutputPreference.Automatic, "Automatic (recommended)"),
        new(PenOutputPreference.PenPointer, "Windows Pen Pointer"),
        new(PenOutputPreference.VMultiWindowsInk, "VMulti + Windows Ink"),
    ];

    /// <summary>The two plugin cards. Typed as object so the section can be tested without a daemon session:
    /// the page shows each through the <see cref="PenPluginViewModel"/> DataTemplate.</summary>
    public object PenPointerPlugin { get; }
    public object WindowsInkPlugin { get; }

    public PenOutputMethodViewModel(object penPointerPlugin, object windowsInkPlugin,
        Func<bool?>? penPointerSupported = null, Func<string>? windowsVersion = null)
    {
        PenPointerPlugin = penPointerPlugin;
        WindowsInkPlugin = windowsInkPlugin;
        _penPointerSupported = penPointerSupported ?? (() => PenOutputMethod.PenPointerSupported);
        _windowsVersion = windowsVersion ?? (() => PenOutputMethod.Capability?.VersionText ?? "");
        _selectedOption = OptionFor(PenOutputSettings.Preference);
        PenOutputSettings.Changed += OnPreferenceChanged;
        Recompute();
    }

    [ObservableProperty] private Option _selectedOption;
    [ObservableProperty] private string _methodName = "";
    [ObservableProperty] private string _reason = "";
    [ObservableProperty] private string? _warning;
    [ObservableProperty] private object? _activePlugin;
    [ObservableProperty] private object? _otherPlugin;

    /// <summary>The method in use, which decides which plugin card is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OtherPluginHeader))]
    private PenOutputBackend _activeBackend;

    public bool HasWarning => !string.IsNullOrEmpty(Warning);
    partial void OnWarningChanged(string? value) => OnPropertyChanged(nameof(HasWarning));

    /// <summary>The heading of the collapsed card for the method not in use.</summary>
    public string OtherPluginHeader =>
        $"{PenOutput.PluginName(ActiveBackend == PenOutputBackend.PenPointer ? PenOutputBackend.VMultiWindowsInk : PenOutputBackend.PenPointer)} plugin (not in use)";

    /// <summary>What a change of method does and doesn't do, shown under the picker.</summary>
    public string ChangeNote =>
        "Changing this installs the plugin it needs. Tablets that are already set up keep their mode until you "
        + "switch them from Health or the tablet's page.";

    partial void OnSelectedOptionChanged(Option value)
    {
        if (value != null) PenOutputSettings.Preference = value.Preference; // raises Changed → Recompute
    }

    private void OnPreferenceChanged()
    {
        var option = OptionFor(PenOutputSettings.Preference);
        if (!Equals(SelectedOption, option)) SelectedOption = option;
        Recompute();
    }

    private Option OptionFor(PenOutputPreference preference) =>
        Options.FirstOrDefault(o => o.Preference == preference) ?? Options[0];

    private void Recompute()
    {
        var preference = PenOutputSettings.Preference;
        var supported = _penPointerSupported();
        var description = PenOutputMethodDescription.Describe(preference, supported, _windowsVersion());
        MethodName = description.Method;
        Reason = description.Reason;
        Warning = description.Warning;

        ActiveBackend = PenOutputChoice.Resolve(preference, supported);
        var penPointer = ActiveBackend == PenOutputBackend.PenPointer;
        ActivePlugin = penPointer ? PenPointerPlugin : WindowsInkPlugin;
        OtherPlugin = penPointer ? WindowsInkPlugin : PenPointerPlugin;
    }

    public void Dispose()
    {
        PenOutputSettings.Changed -= OnPreferenceChanged;
        (PenPointerPlugin as IDisposable)?.Dispose();
        (WindowsInkPlugin as IDisposable)?.Dispose();
    }
}
