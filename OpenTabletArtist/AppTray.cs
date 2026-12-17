using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;

namespace OpenTabletArtist;

/// <summary>
/// System-tray icon + background mode (#72). While the app runs, a tray icon reflects daemon status
/// and offers Show / daemon control / Quit. Closing the window hides it to the tray (see
/// <see cref="MainWindow"/>); the app keeps running until Quit is chosen here.
///
/// The tray also surfaces a few actions so they're reachable with the window closed: a "Load Preset"
/// submenu, an "Active Tablet" picker (#190) and a "Switch display" submenu for the active tablet (#187).
/// </summary>
public sealed class AppTray : IDisposable
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly MainWindow _window;
    private readonly IConnectionState _conn;
    private readonly IDeviceData _deviceData;
    private readonly ISettingsCoordinator _settingsCoord;
    private readonly Func<Task<bool>>? _onQuitAsync; // resolve unsaved settings before exit
    private readonly Func<TimeSpan, Task<bool>>? _onCloseAsync; // settle settings work before exit (#828)
    private readonly Func<Task<Func<Task>?>>? _onPrepareStopAsync; // capture the stop target (#828)
    private readonly ViewModels.PresetsViewModel? _presets;
    private readonly ProfileSwitchService? _profileSwitch;

    private readonly TrayIcon _tray;
    private readonly NativeMenuItem _activeTabletItem;

    private readonly NativeMenu _activeTabletMenu;
    private readonly NativeMenuItem _loadPresetItem;
    private readonly NativeMenu _presetMenu;
    private readonly NativeMenuItem _switchDisplayItem;
    private readonly NativeMenu _displayMenu;
    private readonly NativeMenuItemSeparator _tabletSeparator;
    private readonly NativeMenuItem _startItem;
    private readonly NativeMenuItem _stopItem;
    private readonly NativeMenuItem _restartItem;
    private readonly NativeMenuItem _quitStopItem; // Quit + stop the daemon (#596)

    // Signatures of the last-built submenus (so the 3s data poll doesn't churn an open menu): the
    // display submenu (active tablet + monitor geometry + mapped display) and the active-tablet
    // picker (connected tablets + which is active).
    private string _displaySignature = "";
    private string _activeTabletSignature = "";
    private string? _presetSignature;     // null: not built

    public AppTray(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window,
        IConnectionState conn, IDeviceData deviceData, ISettingsCoordinator settingsCoord,
        Func<Task<bool>>? onQuitAsync = null, Func<TimeSpan, Task<bool>>? onCloseAsync = null,
        Func<Task<Func<Task>?>>? onPrepareStopAsync = null,
        ViewModels.PresetsViewModel? presets = null, ProfileSwitchService? profileSwitch = null)
    {
        _desktop = desktop;
        _window = window;
        _conn = conn;
        _deviceData = deviceData;
        _settingsCoord = settingsCoord;
        _onQuitAsync = onQuitAsync;
        _onCloseAsync = onCloseAsync;
        _onPrepareStopAsync = onPrepareStopAsync;
        _presets = presets;
        _profileSwitch = profileSwitch;

        _tray = new TrayIcon { ToolTipText = "OpenTabletArtist", IsVisible = true };
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://OpenTabletArtist/Assets/appicon.png"));
            _tray.Icon = new WindowIcon(s);
        }
        catch { /* a missing icon shouldn't crash startup */ }

        var showItem = new NativeMenuItem("Show OpenTabletArtist");
        showItem.Click += (_, _) => ShowWindow();

        // Saved presets, so switching between them needs neither the window nor a hotkey per preset. The
        // switch goes through ProfileSwitchService like the page's Load button: the same unsaved-settings
        // question first, and the same toast after.
        _presetMenu = new NativeMenu();
        _loadPresetItem = new NativeMenuItem("Load Preset") { Menu = _presetMenu };

        // Active-tablet picker (#190 phase 3): only shown when more than one tablet is connected; the
        // tablet actions below all target the active tablet.
        _activeTabletMenu = new NativeMenu();
        _activeTabletItem = new NativeMenuItem("Active Tablet") { Menu = _activeTabletMenu };

        // Tablet group (#187): the "Switch Display" submenu for the active tablet.
        _displayMenu = new NativeMenu();
        _switchDisplayItem = new NativeMenuItem("Switch Display") { Menu = _displayMenu };
        _tabletSeparator = new NativeMenuItemSeparator();

        _startItem = new NativeMenuItem("Start Daemon") { Command = _conn.StartDaemonCommand };
        _restartItem = new NativeMenuItem("Restart Daemon") { Command = _conn.RestartDaemonCommand };
        _stopItem = new NativeMenuItem("Stop Daemon") { Command = _conn.StopDaemonCommand };

        // Quit leaves the daemon running (it's a separate process); "Quit and stop the daemon" also
        // stops it (#596), shown only when there's a running daemon to stop.
        var quitItem = new NativeMenuItem("Quit");
        quitItem.Click += (_, _) => Quit();
        _quitStopItem = new NativeMenuItem("Quit and stop the daemon");
        _quitStopItem.Click += (_, _) => Quit(stopDaemon: true);

        var menu = new NativeMenu();
        menu.Items.Add(showItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_loadPresetItem);
        menu.Items.Add(_activeTabletItem);
        menu.Items.Add(_switchDisplayItem);
        menu.Items.Add(_tabletSeparator);
        menu.Items.Add(_startItem);
        menu.Items.Add(_restartItem);
        menu.Items.Add(_stopItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(quitItem);
        menu.Items.Add(_quitStopItem);
        _tray.Menu = menu;

        _tray.Clicked += (_, _) => ShowWindow();

        _conn.PropertyChanged += OnConnectionChanged;
        _deviceData.DataLoaded += OnDataLoaded;
        // The preset list is rescanned asynchronously after a data load, and again after a save or rename,
        // so the tray follows the list itself rather than the load that started it.
        if (_presets != null) _presets.PropertyChanged += OnPresetsChanged;
        UpdateMenu();

        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _tray });
    }

    private void OnConnectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Status came from a daemon callback (possibly off the UI thread) — marshal before touching UI.
        Dispatcher.UIThread.Post(UpdateMenu);
    }

    // The data load already raises this on the UI thread, but Post keeps it uniform with the
    // connection callback above and harmless if a future caller isn't on the dispatcher.
    private void OnDataLoaded() => Dispatcher.UIThread.Post(UpdateMenu);

    private void OnPresetsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.PresetsViewModel.Presets)) Dispatcher.UIThread.Post(UpdateMenu);
    }

    private void UpdateMenu()
    {
        var connected = _conn.IsConnected;

        // Daemon controls: Start whenever nothing is connected (#955), Stop/Restart only when it is.
        _startItem.IsVisible = _conn.ShowStartButton;
        _restartItem.IsVisible = connected;
        _stopItem.IsVisible = connected;
        _quitStopItem.IsVisible = connected; // only offer "quit + stop" when there's a daemon to stop

        // And the same busy gate the Daemon page applies. Without it the tray offered an enabled Start
        // while a Restart was mid-flight: pressing it did nothing, because StartDaemon returns early
        // when IsDaemonBusy, so the menu was advertising an action it would silently decline (#956).
        //
        // "Quit and stop the daemon" takes the gate too, and that one is not cosmetic. It stops the PID
        // captured when the quit began, and a Restart in flight replaces that PID part-way through:
        //
        //     Restart: stop PID 1  ->  close session  ->  Restart: launch PID 2
        //     Quit and stop: stop captured PID 1  ->  quit returns, PID 2 still running
        //
        // So the action that exists to leave nothing behind leaves the replacement running (#957).
        //
        // This gate removes the OFFERED path and nothing more. UpdateMenu is posted, so between a busy
        // state changing and the dispatcher running this, the menu still shows what it showed before --
        // which is correct presentation updating and not an atomic safeguard. The fault underneath is
        // that RestartDaemon launches even after its stop wait is cancelled, and that is #958.
        //
        // Plain Quit is not gated, so this does not trap anyone in the application: there is still a
        // way out while an operation runs, it just does not also promise to stop a daemon it cannot
        // reliably identify yet.
        var busy = _conn.IsDaemonBusy;
        _startItem.IsEnabled = !busy;
        _restartItem.IsEnabled = !busy;
        _stopItem.IsEnabled = !busy;
        _quitStopItem.IsEnabled = !busy;
        _tray.ToolTipText = $"OpenTabletArtist — {_conn.DaemonStatusText}";

        UpdateTabletItems(connected);
    }

    /// <summary>Refresh the active-tablet picker, the dynamics-reveal line, and the tablet actions —
    /// all targeting the active tablet (#190 phase 3).</summary>
    private void UpdateTabletItems(bool connected)
    {
        var activeProfile = connected ? ActiveProfile() : null;

        // #187 — switch the active tablet's mapped display. Only when it's in an Absolute mode we can
        // map (otherwise there's no display area to set).
        var mappable = activeProfile != null && IsAbsoluteMappable(activeProfile);
        _switchDisplayItem.IsVisible = mappable;
        if (mappable)
            RebuildDisplayMenu(activeProfile!);
        else
            _displaySignature = ""; // force a rebuild next time it becomes mappable

        // #190 — active-tablet picker, only when there's a choice to make (>1 connected).
        var multipleTablets = connected && _deviceData.DetectedTablets.Count > 1;
        _activeTabletItem.IsVisible = multipleTablets;
        if (multipleTablets)
            RebuildActiveTabletMenu();
        else
            _activeTabletSignature = "";

        // Loading a preset applies it to the daemon, so it is offered only while one is connected.
        // With none saved there are still the default settings.
        var presets = connected && _profileSwitch != null;
        _loadPresetItem.IsVisible = presets;
        if (presets)
            RebuildPresetMenu(PresetMenuNames(_presets?.Presets ?? []));
        else
            _presetSignature = null;

        _tabletSeparator.IsVisible = mappable || multipleTablets || presets;
    }

    /// <summary>The presets in the order the tray lists them: by name, so an entry stays where it was when
    /// another preset is updated (the page lists newest first, which moves things on every save).</summary>
    internal static IReadOnlyList<string> PresetMenuNames(IEnumerable<ViewModels.PresetInfo> presets) =>
        presets.Select(p => p.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private void RebuildPresetMenu(IReadOnlyList<string> names)
    {
        var signature = string.Join("\n", names);
        if (signature == _presetSignature) return;
        _presetSignature = signature;

        FillPresetMenu(_presetMenu, names, name => _ = _profileSwitch!.SwitchToAsync(name),
            () => _ = _profileSwitch!.SwitchToDefaultsAsync());
    }

    /// <summary>The saved presets, then the built-in default settings under a line of their own.</summary>
    internal static void FillPresetMenu(NativeMenu menu, IReadOnlyList<string> names, Action<string> load, Action loadDefaults)
    {
        menu.Items.Clear();
        foreach (var name in names)
        {
            var item = new NativeMenuItem(name);
            item.Click += (_, _) => load(name);
            menu.Items.Add(item);
        }
        if (names.Count > 0) menu.Items.Add(new NativeMenuItemSeparator());
        var defaults = new NativeMenuItem("Default settings");
        defaults.Click += (_, _) => loadDefaults();
        menu.Items.Add(defaults);
    }

    /// <summary>The detected profile for the active tablet, falling back to any detected one.</summary>
    private OpenTabletDriver.Desktop.Profiles.Profile? ActiveProfile()
    {
        var name = _deviceData.ActiveTabletName;
        return _deviceData.Profiles.FirstOrDefault(p => p.IsDetected && p.Profile.Tablet == name)?.Profile
            ?? _deviceData.Profiles.FirstOrDefault(p => p.IsDetected)?.Profile;
    }

    private void RebuildActiveTabletMenu()
    {
        var names = _deviceData.DetectedTablets.Select(t => t.Name).ToList();
        var active = _deviceData.ActiveTabletName;

        var signature = (active ?? "-") + "|" + string.Join(";", names);
        if (signature == _activeTabletSignature) return;
        _activeTabletSignature = signature;

        _activeTabletMenu.Items.Clear();
        foreach (var name in names)
        {
            var item = new NativeMenuItem(name)
            {
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = name == active,
            };
            var target = name; // capture per-iteration
            item.Click += (_, _) => { _deviceData.SetActiveTablet(target); UpdateMenu(); };
            _activeTabletMenu.Items.Add(item);
        }
    }

    internal static bool IsAbsoluteMappable(OpenTabletDriver.Desktop.Profiles.Profile profile) =>
        profile.AbsoluteModeSettings != null &&
        OtdHealth.PenOutput.IsAbsoluteMode(profile.OutputMode?.Path);

    private void RebuildDisplayMenu(OpenTabletDriver.Desktop.Profiles.Profile profile)
    {
        var displays = DisplayEnumerator.Enumerate();
        var mapped = DisplayMappingApplier.CurrentlyMapped(profile, displays);

        var signature = profile.Tablet + "|" + (mapped?.Number.ToString() ?? "-") + "|" +
            string.Join(";", displays.Select(d => $"{d.Number},{d.X},{d.Y},{d.Width},{d.Height}"));
        if (signature == _displaySignature) return;
        _displaySignature = signature;

        _displayMenu.Items.Clear();
        foreach (var d in displays)
        {
            var label = $"Display {d.Number}";
            if (!string.IsNullOrWhiteSpace(d.Name)) label += $" — {d.Name}";
            label += $"  ({d.Width}×{d.Height})";
            if (d.IsPrimary) label += " · primary";

            var item = new NativeMenuItem(label)
            {
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = mapped != null && d.Number == mapped.Number,
            };
            var target = d; // capture per-iteration
            item.Click += (_, _) => _ = SwitchDisplayAsync(target);
            _displayMenu.Items.Add(item);
        }
    }

    private async Task SwitchDisplayAsync(DisplayInfo display)
    {
        var settings = _settingsCoord.CurrentSettings;
        var activeName = _deviceData.ActiveTabletName;
        if (settings == null || string.IsNullOrEmpty(activeName)) return;

        // Mutate the live profile inside CurrentSettings, then apply the settings —
        // same path the tablet dialog's "Apply mapping" uses.
        var profile = settings.Profiles.FirstOrDefault(p => p.Tablet == activeName);
        if (profile == null) return;

        var digitizer = _deviceData.GetTabletDigitizer(activeName);
        // Re-enumerate so the area is placed against the current monitor layout (the menu the click came
        // from may be a moment stale); the full set is needed for OTD's virtual-screen coordinates.
        var displays = DisplayEnumerator.Enumerate();
        if (!DisplayMappingApplier.ApplyToProfile(profile, digitizer, display, displays)) return;

        try { await _settingsCoord.ApplySettingsAsync(settings); }
        catch { /* best-effort; the next data load will resync the menu's checkmark */ }
    }

    private void ShowWindow() => _window.BringToFront();

    private async void Quit(bool stopDaemon = false)
    {
        if (_onQuitAsync is not null && !await _onQuitAsync()) return;
        _window.AllowCloseForQuit();

        // Decided here, while the daemon is still connected, and performed by the sequence after the
        // close. StopDaemonCommand resolves its own target when it runs, so deferring it wholesale would
        // have it ask a session that has gone -- and stop every daemon on the machine instead of ours.
        var stop = stopDaemon && _onPrepareStopAsync != null ? await _onPrepareStopAsync() : null;

        // The order matters and is documented where it lives, in QuitSequence.
        await QuitSequence.RunAsync(
            closeSession: _onCloseAsync,
            stopDaemon: stop,
            warn: message => Trace.TraceWarning(message));

        Dispose();
        // Closed here rather than left to Shutdown, which only closes windows that have been opened: after a
        // background start nothing may have opened this one, and MainViewModel.Dispose runs when it closes.
        _window.Close();
        _desktop.Shutdown();
    }

    public void Dispose()
    {
        _conn.PropertyChanged -= OnConnectionChanged;
        _deviceData.DataLoaded -= OnDataLoaded;
        if (_presets != null) _presets.PropertyChanged -= OnPresetsChanged;
        _tray.IsVisible = false;
        if (Application.Current is { } app)
            TrayIcon.SetIcons(app, new TrayIcons());
        _tray.Dispose();
    }
}
