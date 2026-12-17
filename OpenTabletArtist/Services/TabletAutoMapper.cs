using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Services;

/// <summary>
/// Maps a new tablet to the primary display, aspect-locked (#362). OpenTabletDriver spreads it over every display and
/// the gaps between them, which OTA has no way to ask for, Health reports as a fault, and which stretches strokes.
/// </summary>
/// <remarks>
/// <para>Only OTD's own untouched default is replaced, and only once per tablet: an area someone chose, in OTA or in
/// OTD's window, stays as it is. The tablets already dealt with are remembered. One whose profile is gone, forgotten
/// here or reset in OTD, is new again when it comes back.</para>
/// <para><see cref="AppSession.SetUpNewTablets"/> runs this before it shows anyone the new tablet, so no page or health
/// check sees the default. Only on a connected daemon this app owns: an unidentifiable one is not ours to rewrite
/// either (#742).</para>
/// </remarks>
public sealed class TabletAutoMapper
{
    private const string SeenKey = "SeenTablets";

    private readonly ISettingsCoordinator _settings;
    private readonly IDeviceData _device;
    private readonly IConnectionState _connection;
    private readonly Action<string> _store;
    private readonly HashSet<string> _seen;

    public TabletAutoMapper(ISettingsCoordinator settings, IDeviceData device, IConnectionState connection,
        Func<string?>? load = null, Action<string>? store = null)
    {
        _settings = settings;
        _device = device;
        _connection = connection;
        _store = store ?? (v => AppSettings.Set(SeenKey, v));
        var raw = load != null ? load() : AppSettings.Get(SeenKey);
        _seen = new HashSet<string>((raw ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The tablet is being forgotten, so it is new when it comes back. Said outright, because the profile of a
    /// connected one is replaced at once and is never seen to be gone.</summary>
    public void Forget(string tablet)
    {
        if (_seen.Remove(tablet)) Store();
    }

    public async Task MapNewTabletsAsync()
    {
        if (!_connection.IsConnected || !_connection.IsAppOwnedDaemon) return;
        if (_settings.CurrentSettings is not { Profiles.Count: > 0 } settings) return;

        bool pruned = _seen.RemoveWhere(name => settings.Profiles.All(p => !Same(p.Tablet, name))) > 0;
        var fresh = settings.Profiles
            .Where(p => !_seen.Contains(p.Tablet) && _device.DetectedTablets.Any(d => Same(d.Name, p.Tablet))).ToList();
        if (fresh.Count > 0 && DisplayEnumerator.Enumerate() is { Count: > 0 } displays)
        {
            var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];
            bool changed = false;
            // With one display the default is that display already.
            if (displays.Count > 1)
                foreach (var profile in fresh)
                {
                    var digitizer = _device.GetTabletDigitizer(profile.Tablet);
                    if (DisplayMappingApplier.IsDriverDefault(profile, digitizer, displays))
                        changed |= DisplayMappingApplier.ApplyToProfile(profile, digitizer, primary, displays);
                }
            // Remembered only once it is live: a refused apply is tried again on the next load.
            if (!changed || (await _settings.ApplySettingsAsync(settings)).IsLive)
            {
                _seen.UnionWith(fresh.Select(p => p.Tablet));
                pruned = true;
            }
        }
        if (pruned) Store();
    }

    private void Store() => _store(string.Join('\n', _seen));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
