using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using OpenTabletArtist.Domain;
using OpenTabletDriver.Configurations;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Output;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletDriver.Plugin.Tablet;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// The built-in preset: every tablet set up from scratch. OpenTabletDriver's own defaults, and on top of them what OTA
/// sets up by itself on a new tablet, the pen output that carries pressure and its own filter. One thing differs from a
/// new tablet: it is mapped to the main screen, as the health check's Fix does. OTD spreads it over all of them, gaps
/// included, and defaults that health calls misconfigured are no clean start.
/// </summary>
/// <remarks>
/// Built here and loaded like any preset, not asked of the daemon. Its ResetSettings applies at once, past the question
/// about unsaved changes, and its defaults hold the plugged-in tablets only, so the remembered ones would go. Its
/// Profile.GetDefaults can't run in this process either: it asks the daemon's plugin manager for the screen.
/// </remarks>
internal sealed class DefaultSettings(ISettingsCoordinator settings, IDeviceData device, Func<Task<string?>> penOutputMode,
    WinInkOptOutSet? optOuts = null)
{
    private readonly WinInkOptOutSet _optOuts = optOuts ?? WinInkAutoOptOut.Set;
    private readonly HashSet<string> _optOutsCleared = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The defaults for every tablet OTA lists, or null when the screens can't be read. A tablet nothing here
    /// has a configuration for (a remembered one that used a custom file) is left out, and so keeps its setup.</summary>
    public async Task<Settings?> BuildAsync()
    {
        var names = (settings.CurrentSettings?.Profiles.Select(p => p.Tablet) ?? [])
            .Concat(device.DetectedTablets.Select(t => t.Name))
            .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        return Build(names, SpecificationsOf, DisplayEnumerator.Enumerate(), await penOutputMode());
    }

    internal static Settings? Build(IEnumerable<string> tablets, Func<string, TabletSpecifications?> specifications,
        IReadOnlyList<DisplayInfo> displays, string? penOutputMode)
    {
        if (displays.Count == 0) return null;
        var screen = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];

        var defaults = new Settings
        {
            Profiles = new ProfileCollection(), LockUsableAreaDisplay = true, LockUsableAreaTablet = true,
        };
        foreach (var name in tablets)
        {
            if (specifications(name) is not { Digitizer: { Width: > 0, Height: > 0 } digitizer } specs) continue;
            BindingSettings bindings;
            try { bindings = BindingSettings.GetDefaults(specs); }
            // A specification OTD can't make bindings for, such as a wheel with no step count.
            catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException) { continue; }

            var output = new PluginSettingStore(typeof(AbsoluteMode));
            if (penOutputMode != null) output.Path = penOutputMode;
            var profile = new Profile
            {
                Tablet = name,
                OutputMode = output,
                AbsoluteModeSettings = new AbsoluteModeSettings
                {
                    Display = new AreaSettings(),
                    Tablet = AreaSettings.GetDefaults(digitizer),
                    EnableClipping = true,
                },
                RelativeModeSettings = RelativeModeSettings.GetDefaults(),
                BindingSettings = bindings,
            };
            DisplayMappingApplier.ApplyToProfile(profile, (digitizer.Width, digitizer.Height), screen, displays);
            defaults.Profiles.Add(profile);
        }
        PressureCurveProfile.EnsureEnabled(defaults);
        return defaults;
    }

    /// <summary>The plugged-in tablet's from the daemon, which knows a custom configuration; else OTD's own list.</summary>
    private TabletSpecifications? SpecificationsOf(string tablet)
    {
        try
        {
            var live = device.Tablets?.Select(t => t["Properties"] ?? t)
                .FirstOrDefault(p => p["Name"]?.ToString() == tablet)?["Specifications"];
            if (live?.ToObject<TabletSpecifications>() is { } specs) return specs;
        }
        catch (JsonException) { /* fall back to the list */ }
        return new DeviceConfigurationProvider().TabletConfigurations.FirstOrDefault(c => c?.Name == tablet)?.Specifications;
    }

    /// <summary>The defaults are live. A tablet that was mouse-like on purpose no longer is, so the note that keeps OTA
    /// from giving it pen output goes.</summary>
    public void OnLoaded()
    {
        var cleared = (settings.CurrentSettings?.Profiles ?? [])
            .Where(p => PenOutput.BackendOf(p.OutputMode?.Path) != null && _optOuts.IsOptedOut(p.Tablet))
            .Select(p => p.Tablet).ToList();
        foreach (var tablet in cleared) _optOuts.Clear(tablet);
        _optOutsCleared.UnionWith(cleared);
    }

    /// <summary>The saved settings are back. A tablet that is mouse-like again gets its note back, or OTA would give it
    /// pen output behind the user's back.</summary>
    public void OnReverted()
    {
        foreach (var profile in settings.CurrentSettings?.Profiles ?? [])
            if (_optOutsCleared.Contains(profile.Tablet) && PenOutput.BackendOf(profile.OutputMode?.Path) == null)
                _optOuts.OptOut(profile.Tablet);
        _optOutsCleared.Clear();
    }
}
