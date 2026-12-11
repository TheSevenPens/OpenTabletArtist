using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;
using OpenTabletArtist.Domain;
using OtdHealth;

namespace OpenTabletArtist.Services;

/// <summary>
/// Session-level setup helpers that apply a fix across the connected tablets, independent of any open
/// tablet page — so a one-click "fix" can be offered from the pages that surface the problem (e.g. the
/// Windows Ink plugin install flow, #361). Mutates the coordinator's current settings and applies through it; persistence is an explicit Save.
/// </summary>
public sealed class SetupActions
{
    private readonly ISettingsCoordinator _settings;
    private readonly IDeviceData _device;

    public SetupActions(ISettingsCoordinator settings, IDeviceData device)
    {
        _settings = settings;
        _device = device;
    }

    /// <summary>Names of connected tablets that should move to <paramref name="target"/>'s output mode.
    ///
    /// A tablet on no pen-output mode (no pressure or tilt) is always listed. A tablet already on the other
    /// pen-output method is listed only when <paramref name="replaceOtherPenOutput"/> is set. Without it, a
    /// tablet on Windows Ink is never moved to Windows Pen Pointer behind the user's back (design decision 3),
    /// and a Windows Pen Pointer choice is never switched back to Windows Ink.</summary>
    public IReadOnlyList<string> DetectedTabletsToSwitch(PenOutputBackend target, bool replaceOtherPenOutput = false) =>
        _device.Profiles.Where(p => p.IsDetected && NeedsSwitch(p.Profile.OutputMode?.Path, target, replaceOtherPenOutput))
            .Select(p => p.Tablet).ToList();

    /// <summary>The rule behind <see cref="DetectedTabletsToSwitch"/>, for one output mode path.</summary>
    internal static bool NeedsSwitch(string? outputModePath, PenOutputBackend target, bool replaceOtherPenOutput)
    {
        var current = PenOutput.BackendOf(outputModePath);
        return current == null || (current != target && replaceOtherPenOutput);
    }

    /// <summary>Sets the connected tablets that <see cref="DetectedTabletsToSwitch"/> lists to
    /// <paramref name="target"/>'s absolute mode, then applies. Returns how many tablets were changed (0 if
    /// none needed it or there are no settings). Optionally restricted to tablets matching
    /// <paramref name="include"/>: auto-setup passes a filter to honor per-tablet opt-outs (#380/#406).
    /// The single source of truth for the mode-set (the manual "enable" button and the auto-setup both
    /// call this). Each switched tablet is cleared from the opt-out set, since it's now on a pen mode.</summary>
    public async Task<int> SetDetectedTabletsToPenOutputAsync(PenOutputBackend target,
        Func<string, bool>? include = null, bool replaceOtherPenOutput = false)
    {
        if (_settings.CurrentSettings is not { } settings) return 0;
        var path = PenOutput.AbsoluteModePath(target);
        int changed = 0;
        foreach (var name in DetectedTabletsToSwitch(target, replaceOtherPenOutput))
        {
            if (include != null && !include(name)) continue;
            var prof = settings.Profiles.FirstOrDefault(p =>
                string.Equals(p.Tablet, name, StringComparison.OrdinalIgnoreCase));
            if (prof == null) continue;
            prof.OutputMode ??= new PluginSettingStore(path, true);
            prof.OutputMode.Path = path;
            WinInkAutoOptOut.Clear(name); // now on a pen mode → no longer opted out (keeps the set fresh)
            changed++;
        }
        if (changed > 0) await _settings.ApplySettingsAsync(settings);
        return changed;
    }

    /// <summary>Connected tablets (with Absolute settings) that aren't mapped to a single monitor, when
    /// more than one display is present — so their pointer would otherwise span every monitor. Empty on
    /// a single-display setup (nothing to disambiguate).</summary>
    public IReadOnlyList<string> DetectedUnmappedTablets()
    {
        var displays = DisplayEnumerator.Enumerate();
        if (displays.Count < 2) return Array.Empty<string>();
        return _device.Profiles
            .Where(p => p.IsDetected
                && p.Profile.AbsoluteModeSettings != null
                && DisplayMappingApplier.CurrentlyMapped(p.Profile, displays) == null)
            .Select(p => p.Tablet)
            .ToList();
    }

    /// <summary>Maps the named tablet to the primary display (aspect-locked) and applies live.</summary>
    public async Task<bool> MapTabletToPrimaryAsync(string tablet)
    {
        if (_settings.CurrentSettings is not { } settings) return false;
        var prof = settings.Profiles.FirstOrDefault(p =>
            string.Equals(p.Tablet, tablet, StringComparison.OrdinalIgnoreCase));
        if (prof == null) return false;

        var displays = DisplayEnumerator.Enumerate();
        var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
        if (primary == null) return false;

        if (!DisplayMappingApplier.ApplyToProfile(prof, _device.GetTabletDigitizer(tablet), primary, displays))
            return false;
        await _settings.ApplySettingsAsync(settings);
        return true;
    }
}
