using System.Collections.Generic;

namespace OpenTabletArtist.Domain.Health;

// DisplayMappingValidity lives in the parent Domain namespace (the display-mapping classifier).

/// <summary>
/// How serious a health issue is. Higher value = worse; the "Needs attention" list sorts by this
/// (worst first) and colors the card accordingly. The tiers mirror #317, plus an FYI level (#549):
/// <list type="bullet">
/// <item><see cref="Information"/> — nothing is wrong; a heads-up about a deliberate choice that
/// materially changes behavior (e.g. Windows Ink turned off for mouse compatibility).</item>
/// <item><see cref="Recommendation"/> — works, but isn't the recommended configuration.</item>
/// <item><see cref="Misconfigured"/> — set up incorrectly; a feature won't behave as expected.</item>
/// <item><see cref="Broken"/> — a prerequisite is missing; core functionality won't work.</item>
/// </list>
/// </summary>
public enum HealthSeverity
{
    Information = 0,
    Recommendation = 1,
    Misconfigured = 2,
    Broken = 3,
}

/// <summary>Where a fix is performed. Drives the Fix button's action and where the issue surfaces
/// locally (the same issue appears on Home and at the top of the page that owns the fix).</summary>
public enum RemediationArea
{
    /// <summary>The daemon tab (driver › daemon), which shows the connection and
    /// its Start/Restart/Refresh controls. Navigates — it does not act on the daemon itself.</summary>
    Daemon,
    /// <summary>macOS: open System Settings at Privacy &amp; Security › Input Monitoring, where the grant
    /// the daemon needs is given. OTA cannot grant it — only take the user to it.</summary>
    InputMonitoring,
    /// <summary>The Windows Ink plugin (install / update), under driver › plugins. (#317)</summary>
    WindowsInk,
    /// <summary>The VMulti driver (install / uninstall), under driver › vmulti. (#317)</summary>
    VMulti,
    /// <summary>The Driver cleanup page (remove a conflicting manufacturer driver). (#317)</summary>
    DriverCleanup,
    /// <summary>A specific tablet's basics tab (its output mode).</summary>
    TabletPenBehavior,
    /// <summary>A specific tablet's Display Mapping tab (the mapped area isn't a clean single display).</summary>
    TabletDisplayMapping,
    /// <summary>The Pen Dynamics filter is off/missing on a profile; fixing re-enables it (always-on invariant).</summary>
    TabletPenDynamics,
    /// <summary>The configs tab, under driver (a tablet is on a custom config override, #467).</summary>
    Configs,
    /// <summary>A synthetic warning induced from the Developer tab; "fixing" it clears the induced flag.</summary>
    DeveloperInducedWarning,

    /// <summary>Answers the upgrade row about a daemon location OTA no longer starts from: it has been
    /// read, so remember that and stop saying it. An acknowledgement and nothing more — it selects no
    /// daemon and starts none, which is why it is not called "use the bundled one": that row can appear
    /// while OTA is connected to some other external copy, and a button promising a switch would then be
    /// promising something this does not do (#941). Acts rather than navigates; there is nowhere useful
    /// to go.</summary>
    AcknowledgeLegacyDaemonPath,
    /// <summary>One-click fix for the artist-pen-behavior bundle: re-enable Windows Ink + pen tip + pressure
    /// + tilt on the tablet in a single apply (#artist-pen-health).</summary>
    RestorePenBehavior,
    /// <summary>Put the Windows Ink plugin bundled in the release back, whatever is installed now, and have the
    /// daemon pick it up (docs/design/bundled-plugins.md). Acts; works offline.</summary>
    RestoreWindowsInk,
    /// <summary>The same for the Windows Pen Pointer plugin.</summary>
    RestorePenPointer,
    /// <summary>Deep-link to a tablet's Pen page › tip &amp; eraser tab (the tip card: Default action or Disabled).</summary>
    TabletPenInputs,
    /// <summary>Deep-link to a tablet's Pen page › pressure tab (the Enabled / Disabled choice).</summary>
    TabletPenPressure,
    /// <summary>Deep-link to a tablet's Pen page › orientation tab (the tilt Enabled / Disabled choice).</summary>
    TabletPenTilt,
    /// <summary>Deep-link to a tablet's Pen page › buttons tab, which holds "hold a button to draw" (#471).</summary>
    TabletPenButtons,
    /// <summary>Turn "hold a button to draw" off for a tablet, so its pen draws on its own again (#471).</summary>
    TurnOffButtonGate,
    /// <summary>One-click fix for an off-screen (or custom) tablet mapping (#629): re-map the active area
    /// cleanly to the primary display (whole-monitor, undistorted 1:1). Paired with a "Review" secondary
    /// that opens the Display Mapping tab instead of changing anything.</summary>
    TabletMapToPrimary,
    /// <summary>One-click fix for a non-cardinal active-area rotation (#629): snap it to the nearest standard
    /// angle (0/90/180/270) and re-fit. Paired with a "Review" secondary that opens the Display Mapping tab.</summary>
    TabletResetRotation,
    /// <summary>The Windows Pen Pointer plugin (install / update), under driver › plugins.</summary>
    PenPointer,
    /// <summary>One-click fix: move a tablet on Windows Pen Pointer, which this Windows can't run, to Windows
    /// Ink. Changes the output mode only; pressure, tilt and the pen tip are left as they are.</summary>
    SwitchTabletToWindowsInk,
    /// <summary>Deep-link to a tablet's basics tab, which holds its pen-output method.</summary>
    TabletOutput,
}

/// <summary>A fix action for an issue: a button label + where it leads. <see cref="TabletName"/> is set
/// for the per-tablet areas so the shell can deep-link to that tablet's tab.</summary>
public sealed record Remediation(string ActionLabel, RemediationArea Area, string? TabletName = null);

/// <summary>One row of a multi-part issue (#artist-pen-health): the specific setting that's off plus a
/// link to where it's reviewed. Used when a single Fix isn't possible because the offending settings live
/// in different places. <see cref="Setting"/> names the problem, <see cref="Destination"/> is the location
/// (e.g. "Pen › orientation"), and <see cref="Area"/>/<see cref="TabletName"/> drive the navigation.</summary>
public sealed record HealthLink(string Setting, string Destination, RemediationArea Area, string TabletName = "")
{
    /// <summary>Display text: location first, then the setting — e.g. "Tablet › basics › Windows Ink is off".
    /// A row with no destination is just the setting: when every row of a card leads to the same page,
    /// repeating that page's name down the list is noise, not orientation.</summary>
    public string Label => string.IsNullOrEmpty(Destination) ? Setting : $"{Destination} › {Setting}";
}

/// <summary>One detected configuration/health problem. <see cref="Id"/> is a stable key used to dedupe
/// and to keep the list steady across re-evaluations (and for tests).</summary>
public sealed record HealthIssue(
    string Id,
    HealthSeverity Severity,
    string Title,
    string Detail,
    Remediation? Remediation,
    // True when this issue is only present because a Developer-tab toggle forced it (not genuinely true).
    // Drives the hidden right-click "dismiss" on Home; always false for real issues. Set by HealthService.
    bool IsDeveloperInduced = false,
    // Per-setting review links for an issue whose offenders live in several places (no single fix). Null/
    // empty for ordinary issues, which render just a title + one Fix button (#artist-pen-health).
    IReadOnlyList<HealthLink>? Links = null,
    // An optional second action button rendered beside the primary Fix (#629). Used when Fix performs the
    // change directly but a "Review" that just navigates to where the setting lives is still useful. Null
    // for ordinary single-button issues.
    Remediation? Secondary = null)
{
    /// <summary>The tier said in words, for the small label above a card's title (#1050). Colour and icon
    /// carry the tier too; the word is what tells a suggestion from a misconfiguration to someone who
    /// cannot rely on either.</summary>
    public string TierLabel => Severity switch
    {
        HealthSeverity.Broken => "BROKEN",
        HealthSeverity.Misconfigured => "MISCONFIGURED",
        HealthSeverity.Recommendation => "SUGGESTION",
        _ => "INFORMATION",
    };
}

/// <summary>Per-tablet inputs the checks read. <see cref="Mapping"/> is the display-mapping
/// classification (only meaningful for a detected, Absolute-mode tablet; None otherwise).</summary>
public sealed record TabletHealthInput(
    string Name, bool Detected, bool OutputModeIsWinInk,
    DisplayMappingValidity Mapping = DisplayMappingValidity.None,
    // The active-area rotation is a non-cardinal angle (not 0/90/180/270). The app only offers the cardinal
    // angles, so this comes from external tooling and skews the pen axes off the screen. Defaults false.
    bool NonCardinalRotation = false,
    // The Pen Dynamics filter is present + enabled on this profile. Defaults true so a check only fires
    // when a detected tablet is definitively missing/disabled (the always-on invariant regressed).
    bool DynamicsFilterActive = true,
    // This tablet is driven by a user config file that overrides OTD's vetted built-in of the same name
    // (#467). Defaults false so the check only fires when an override is actually detected.
    bool ConfigIsOverride = false,
    // The user deliberately turned Windows Ink off for this tablet (the "Disable Windows Ink" sub-option,
    // #549). When set, a non-WinInk mode is an informational note, not a misconfiguration to fix.
    bool WinInkOptedOut = false,
    // Artist-pen-behavior offenders (#artist-pen-health) — settings that individually work but together
    // leave the pen useless for drawing. All default false so existing tests/inputs are unchanged.
    bool PenTipDisabled = false,     // the pen tip has no binding, so tapping does nothing (#493)
    bool PressureDisabled = false,   // BindingSettings.DisablePressure — flat, pressure-less strokes (#494)
    bool TiltDisabled = false, string? Id = null,      // BindingSettings.DisableTilt — apps receive no tilt
    bool OutputModeIsPenPointer = false);  // the mode is Windows Pen Pointer (OutputModeIsWinInk covers only Windows Ink's)

/// <summary>A connected tablet whose pen draws only while a button is held (#471).</summary>
/// <param name="PenLacksButton">The pen has no such button, so it can't draw at all.</param>
public sealed record ButtonGateInput(string TabletName, int Button, bool PenLacksButton = false);

/// <summary>
/// Snapshot of everything the health checks read. The Dashboard already holds all of this state, so it
/// gathers a snapshot and hands it to <see cref="HealthEvaluator.Evaluate"/>. Keeping it as pure data
/// makes evaluation deterministic and unit-testable with no UI or daemon.
/// </summary>
public sealed record HealthInputs
{
    /// <summary>The host is Windows, so the Windows-only pen-delivery stack (VMulti + Windows Ink) and
    /// Windows manufacturer-driver cleanup are applicable. On non-Windows (macOS/Linux) these checks are
    /// skipped entirely — the daemon delivers pen input through its own native output there, so nagging
    /// about VMulti / Windows Ink / driver conflicts would be noise for things the user can't (and needn't)
    /// fix (#140). Defaults true so Windows behaviour and existing tests are unchanged. (#317)</summary>
    public bool IsWindows { get; init; } = true;
    /// <summary>The host is macOS, so its Input Monitoring permission inference is applicable.</summary>
    public bool IsMacOS { get; init; }
    /// <summary>Connected to the daemon right now.</summary>
    public bool DaemonConnected { get; init; }
    /// <summary>A daemon answers, but this app declined to attach to it because of its version (#1042).
    /// Not <see cref="DaemonConnected"/>; the version finding is still reported for it.</summary>
    public bool DaemonRefused { get; init; }
    /// <summary>Connected, but to a daemon this app didn't launch.</summary>
    public bool ForeignDaemon { get; init; }

    /// <summary>
    /// A daemon location the artist chose before #930, which OTA no longer starts from ("" when there
    /// is none, which is everyone who never used the picker).
    /// </summary>
    /// <remarks>
    /// Kept as a health row rather than a startup notice because the consequence outlives the moment.
    /// OpenTabletDriver prefers a <c>userdata</c> folder beside its own executable when one exists, and
    /// a portable install has one; the copy OTA ships does not, so it reads the shared location. An
    /// artist whose chosen path was a portable install therefore sees a different set of settings and
    /// plugins, with their own files present but unused — and they may not connect that to an OTA
    /// upgrade days later. A row that stays while the situation does is findable then; a notice shown
    /// once is not.
    /// </remarks>
    public string IgnoredDaemonPath { get; init; } = "";

    /// <summary>The artist has read the row above and said so, which is all the button does — it
    /// chooses no daemon and starts nothing, because there is nothing for it to choose between. Durable,
    /// so the explanation does not come back every launch.</summary>
    public bool LegacyPathNoticeAcknowledged { get; init; }

    /// <summary>The daemon actually answering, if its path could be read ("" otherwise). The row is
    /// also finished when this <em>is</em> the old location: they started it, which is the other way the
    /// situation resolves, and no click should be needed to notice that.</summary>
    public string ConnectedDaemonPath { get; init; } = "";

    /// <summary>
    /// The daemon answering is in a location this app manages, but is not the one selected (#882).
    /// </summary>
    public bool DaemonIsManagedButNotSelected { get; init; }
    /// <summary>Connected, but OTA couldn't read which binary answered — so it is neither known to be
    /// ours nor known to be the user's. The daemon is single-instance, so this is not "which of several":
    /// it is a process whose path OTA can't see, e.g. one running as another user or elevated.</summary>
    public bool DaemonSourceUnknown { get; init; }
    /// <summary>Version of the daemon we're connected to, read off its binary ("" if unknown). Adoption
    /// makes this genuinely variable: the user's own OpenTabletDriver install is whatever version they
    /// have, not the one OTA was built from. (docs/design/official-otd-release.md)</summary>
    public string DaemonVersion { get; init; } = "";
    /// <summary>The OpenTabletDriver version OTA was compiled against — the pinned submodule release
    /// ("" if unknown).</summary>
    public string ExpectedOtdVersion { get; init; } = "";
    /// <summary>macOS: the daemon can see a supported tablet on the bus but hasn't detected it. Enumerating
    /// a HID device needs no permission; opening it does — so this is what a missing Input Monitoring grant
    /// looks like from outside the daemon.</summary>
    public bool DaemonCannotOpenTablet { get; init; }
    /// <summary>Connected to the daemon, which has reported and then kept reporting no tablet for long enough
    /// to be believed. The caller owns "long enough": a daemon that was only just started has not finished
    /// detecting, so it says "none" for a moment before it says otherwise, and a card shown on that moment
    /// would flash on every launch. False until it has settled, and whenever the daemon is not connected
    /// (the connection card owns that case).</summary>
    public bool NoTabletDetected { get; init; }
    /// <summary>The Windows Ink plugin is installed in the daemon's plugin directory.</summary>
    public bool? WinInkInstalled { get; init; } = false;
    /// <summary>The installed Windows Ink plugin doesn't declare support for the running driver version.</summary>
    public bool WinInkVersionMismatch { get; init; }
    /// <summary>The VMulti virtual-pen driver is installed. Null = not yet detected (no issue raised until
    /// detection reports), so startup doesn't flash a false "not installed".</summary>
    public bool? VMultiInstalled { get; init; }
    /// <summary>This Windows can run Windows Pen Pointer. Null = unknown. There is no PC-wide pen-output
    /// method: each tablet's mode says which it uses (docs/design/per-tablet-pen-output.md).</summary>
    public bool? PenPointerSupported { get; init; }
    /// <summary>Windows Pen Pointer works here only without high-resolution pen positions (Windows 10).</summary>
    public bool PenPointerLowResolution { get; init; }
    /// <summary>The Windows version, for explanations ("" when unknown).</summary>
    public string WindowsVersion { get; init; } = "";
    /// <summary>The Windows Pen Pointer plugin is installed. Null = not yet known.</summary>
    public bool? PenPointerInstalled { get; init; }
    /// <summary>The installed Windows Pen Pointer plugin doesn't declare support for the running driver version.</summary>
    public bool PenPointerVersionMismatch { get; init; }
    /// <summary>The version of the Windows Ink plugin bundled in this release ("" when this build has none, as in a
    /// development build). With none, there is nothing for a Fix to restore.</summary>
    public string WinInkBundledVersion { get; init; } = "";
    /// <summary>The installed Windows Ink plugin's version when it isn't the bundled one, so not the version OTA was
    /// tested with ("" when it is, or either is unknown) (docs/design/bundled-plugins.md).</summary>
    public string WinInkUntestedVersion { get; init; } = "";
    /// <summary>The version of the Windows Pen Pointer plugin bundled in this release ("" when none).</summary>
    public string PenPointerBundledVersion { get; init; } = "";
    /// <summary>The installed Windows Pen Pointer plugin's version when it isn't the bundled one ("" otherwise).</summary>
    public string PenPointerUntestedVersion { get; init; } = "";
    /// <summary>The daemon log says the Windows Pen Pointer device could not be created.</summary>
    public bool PenPointerFailed { get; init; }
    /// <summary>The daemon flagged a conflicting manufacturer tablet driver.</summary>
    public bool HasDriverConflict { get; init; }
    /// <summary>At least one conflicting driver blocks tablet detection (→ Broken instead of Misconfigured).</summary>
    public bool BlockingDriverConflict { get; init; }
    /// <summary>The app itself is running elevated (as Administrator), which breaks Windows Ink.</summary>
    public bool RunningElevated { get; init; }
    /// <summary>The desktop has no host to render the app's tray icon: a GNOME session with no
    /// StatusNotifierItem watcher on the bus. Avalonia still publishes the icon, but nothing shows it, so
    /// closing the window hides the app with no visible icon to reopen from. Linux/GNOME-only — false
    /// everywhere the tray works (Windows, macOS, non-GNOME Linux, GNOME with the AppIndicator extension).</summary>
    public bool TrayHostUnavailable { get; init; }
    /// <summary>How the app's own settings file loaded on startup (#21). <see cref="SettingsLoadStatus.Ok"/>
    /// raises nothing; Preserved/NotPreserved raise the settings-unreadable check with copy that matches what
    /// actually happened. Platform-independent.</summary>
    public SettingsLoadStatus SettingsLoad { get; init; } = SettingsLoadStatus.Ok;
    /// <summary>The backup filename the unreadable settings file was moved to, when
    /// <see cref="SettingsLoad"/> is <see cref="SettingsLoadStatus.Preserved"/>; null otherwise. Named in the
    /// health copy so the user can find it.</summary>
    public string? SettingsBackupName { get; init; }

    /// <summary>The host is Linux, so the tablet prerequisites that only exist there — OpenTabletDriver's
    /// udev rules, the kernel modules that grab tablets first, and permission to open HID devices — are
    /// applicable (#779). Defaults false so Windows/macOS behaviour and existing tests are unchanged.</summary>
    public bool IsLinux { get; init; }
    /// <summary>Linux: OpenTabletDriver's udev rules are not installed in either the local or the
    /// distro-packaged location. Without them the tablet's HID nodes are not accessible to the daemon.</summary>
    public bool LinuxUdevRulesMissing { get; init; }
    /// <summary>Linux: this process cannot open any <c>/dev/hidraw*</c> node. See
    /// <see cref="LinuxHidAccess"/> — the pending case is a granted group that isn't live yet, which is a
    /// much less alarming thing than a refusal.</summary>
    public LinuxHidAccess LinuxHidAccess { get; init; } = LinuxHidAccess.Ok;
    /// <summary>Linux: a reboot rather than a re-login is needed to activate a freshly granted group,
    /// because a per-user systemd manager is running and hands its stale group set to everything it
    /// launches. Only consulted when <see cref="LinuxHidAccess"/> is
    /// <see cref="LinuxHidAccess.PendingReboot"/>.</summary>
    public bool LinuxUserManagerRunning { get; init; }
    /// <summary>Linux: kernel modules currently bound that claim tablet devices before OpenTabletDriver
    /// can. Empty when there are none.</summary>
    public IReadOnlyList<string> LinuxConflictingModulesLoaded { get; init; } = new List<string>();
    /// <summary>Linux: those modules are not blacklisted, so they will be back after a reboot.</summary>
    public bool LinuxConflictingModulesNotBlacklisted { get; init; }

    /// <summary>The connected tablets with "hold a button to draw" on (#471).</summary>
    public IReadOnlyList<ButtonGateInput> ButtonGates { get; init; } = [];
    public IReadOnlyList<TabletHealthInput> Tablets { get; init; } = new List<TabletHealthInput>();
    /// <summary>Synthetic warnings to emit, one per severity, induced from the Developer tab so the
    /// "Needs attention" UI can be reviewed/screenshotted. Empty in normal use.</summary>
    public IReadOnlyList<HealthSeverity> InducedSeverities { get; init; } = new List<HealthSeverity>();
}

/// <summary>OTA's presentation boundary: shared findings plus app-only notices, ordered as cards.</summary>
public static class HealthEvaluator
{
    public static IReadOnlyList<HealthIssue> Evaluate(HealthInputs i)
    {
        var issues = HealthIssuePresenter.Present(OtdHealth.HealthEvaluator.Evaluate(ToSnapshot(i))).ToList();

        // --- A daemon location chosen before #930, which OTA no longer launches from. Not conditional
        //     on being connected: the artist most likely to be confused is the one whose chosen daemon
        //     is not running, because that is when OTA starts its own instead. ---
        if (!string.IsNullOrWhiteSpace(i.IgnoredDaemonPath)
            && !i.LegacyPathNoticeAcknowledged
            && !OtdInterop.PathEquality.Same(i.ConnectedDaemonPath, i.IgnoredDaemonPath))
        {
            issues.Add(new HealthIssue("daemon.ignoredPath",
                // Information, not Recommendation: nothing about the current setup is undesirable, and
                // Recommendation says it is. This explains a changed rule; it does not ask for a fix.
                HealthSeverity.Information,
                "OpenTabletArtist no longer starts the driver you chose",
                // "When no daemon is running" rather than a bare "it starts": this row can be on screen
                // while some other OpenTabletDriver is answering, and the policy being described is about
                // what OTA launches, not about what is running now (#946).
                "When no OpenTabletDriver daemon is running, OpenTabletArtist starts the copy it ships. "
                + "It has not moved or deleted your previous OpenTabletDriver files — "
                + $"{i.IgnoredDaemonPath} and its settings are untouched. If that installation is still "
                + "there and you would rather use it, quit OpenTabletArtist from its tray menu: choose "
                + "\"Quit and stop the daemon\" if it is offered, otherwise choose \"Quit\" and stop any "
                + "running OpenTabletDriver yourself. Then start the one you want and launch "
                + "OpenTabletArtist again — only one daemon can run at a time, so yours cannot start "
                + "while another is up. A portable OpenTabletDriver keeps its settings and plugins beside "
                + "itself, so those may look different until you do.",
                new Remediation("Got it", RemediationArea.AcknowledgeLegacyDaemonPath)));
        }

        // --- No tablet is connected. Nothing is wrong, and the app works as it should; this only makes sure
        //     the artist knows we cannot find one, since several pages (Scribble, the pen settings) have
        //     nothing live to act on. Information, and no button: there is nothing to fix here, and a plugged-in
        //     tablet is picked up on its own. Left out when the platform check already says why none is found
        //     (macOS permission, Linux udev rules / HID access), so one cause is not announced twice. ---
        if (i.DaemonConnected && i.NoTabletDetected
            && !i.DaemonCannotOpenTablet
            && !i.LinuxUdevRulesMissing
            && i.LinuxHidAccess != LinuxHidAccess.Blocked)
        {
            issues.Add(new HealthIssue("tablet.none", HealthSeverity.Information,
                "No tablet detected",
                "OpenTabletArtist can't detect a tablet right now. Plug in a drawing tablet, and then you can " +
                "configure how it works with OpenTabletArtist.",
                Remediation: null));
        }

        // --- "Hold a button to draw" is on (#471): a pen that ignores its tip looks broken to someone who has
        //     forgotten turning that on. A deliberate choice, so Information, except when the pen has no such
        //     button: then it can't draw at all. ---
        if (i.DaemonConnected)
            foreach (var gate in i.ButtonGates)
                issues.Add(new HealthIssue($"experimental.buttonGate:{gate.TabletName}",
                    gate.PenLacksButton ? HealthSeverity.Misconfigured : HealthSeverity.Information,
                    "Experimental feature is on: hold a button to draw",
                    (gate.PenLacksButton
                        ? $"On {gate.TabletName}, the pen can't click or draw. It is set to do that only while button " +
                          $"{gate.Button} is held, and this pen has no button {gate.Button}."
                        : $"On {gate.TabletName}, the pen clicks and draws only while you hold button {gate.Button}. " +
                          "Until then it only moves the pointer, even when it touches the tablet.") +
                    " This is an experiment, and may change or be removed in a later version.",
                    new Remediation("Turn off", RemediationArea.TurnOffButtonGate, gate.TabletName),
                    Secondary: new Remediation("Review", RemediationArea.TabletPenButtons, gate.TabletName)));

        // --- Tray host missing (Linux/GNOME with no StatusNotifierItem host): the tray icon is published
        //     to the bus but nothing renders it, so closing the window hides the app with no visible icon to
        //     bring it back. Informational — tablet input is unaffected; it's a heads-up plus how to restore
        //     the tray. No in-app fix (the GNOME extension is a manual install), so no Fix button. ---
        if (i.TrayHostUnavailable)
        {
            issues.Add(new HealthIssue("tray.gnomeNoSni", HealthSeverity.Information,
                "Tray icon can't be shown",
                "Your GNOME desktop has no system-tray host, so OpenTabletArtist's tray icon won't appear — " +
                "and closing the window hides it with no icon to reopen from (relaunching the app brings the " +
                "window back). Install the \"AppIndicator and KStatusNotifierItem Support\" GNOME extension to " +
                "restore the tray icon.",
                Remediation: null));
        }

        // --- Settings file couldn't be read (#21): the app started with defaults. Two cases, with copy that
        //     matches what actually happened — never claim a backup exists when the move failed. No in-app fix
        //     (recovery is restoring/copying the file, and it self-clears on the next clean start). ---
        if (i.SettingsLoad == SettingsLoadStatus.Preserved)
        {
            issues.Add(new HealthIssue("settings.unreadable", HealthSeverity.Misconfigured,
                "Could not read saved settings",
                "OpenTabletArtist couldn't read its saved settings, so it started with defaults. The " +
                $"unreadable file was set aside as \"{i.SettingsBackupName}\" next to settings.json, " +
                "Restore that backup to recover your settings.",
                Remediation: null));
        }
        else if (i.SettingsLoad == SettingsLoadStatus.Recovered)
        {
            // Nothing was lost, so this is a notice rather than a fault — but a save did fail at some
            // point, and knowing that is what lets someone look at a failing disk before it matters.
            issues.Add(new HealthIssue("settings.recovered", HealthSeverity.Information,
                "Your settings were recovered from a backup",
                "OpenTabletArtist couldn't read its saved settings, so it loaded the last copy it saved " +
                $"successfully (\"{i.SettingsBackupName}\"). Your preferences are intact; anything changed " +
                "since that copy was written is not.",
                Remediation: null));
        }
        else if (i.SettingsLoad == SettingsLoadStatus.NotPreserved)
        {
            // Worse: the file couldn't be read AND couldn't be moved aside, so a later save may overwrite it.
            issues.Add(new HealthIssue("settings.unreadable", HealthSeverity.Broken,
                "Your settings couldn't be read or backed up",
                "OpenTabletArtist couldn't read its saved settings and couldn't move the file aside to a " +
                "backup, so it started with defaults — and the unreadable settings.json may be overwritten. " +
                "Copy settings.json out of the OpenTabletArtist folder now if you want to try to recover it.",
                Remediation: null));
        }

        // --- Developer-induced synthetic warnings (app › dev): one per requested severity, so
        //     the "Needs attention" cards can be reviewed at each tier. The Fix just clears the flag. ---
        foreach (var sev in i.InducedSeverities)
        {
            issues.Add(new HealthIssue($"dev.induced.{sev}", sev,
                $"[Developer] Induced {sev.ToString().ToLowerInvariant()} warning",
                "A synthetic health warning induced from the Developer tab, for reviewing how issues " +
                "render. Fixing it simply clears the Developer-tab flag that caused it to show.",
                new Remediation("Clear", RemediationArea.DeveloperInducedWarning)));
        }

        // --- A pen-output plugin that works but isn't the version bundled in this release, so OTA was never tested
        //     with it (docs/design/bundled-plugins.md). Only when it is installed and supports the driver: a missing
        //     or incompatible plugin already has a finding of its own. ---
        if (i.IsWindows && i.DaemonConnected)
        {
            if (i.WinInkInstalled == true && !i.WinInkVersionMismatch && i.WinInkUntestedVersion.Length > 0)
                issues.Add(UntestedPlugin("winink.untestedVersion", "Windows Ink",
                    i.WinInkUntestedVersion, i.WinInkBundledVersion, RemediationArea.RestoreWindowsInk));
            if (i.PenPointerInstalled == true && !i.PenPointerVersionMismatch && i.PenPointerUntestedVersion.Length > 0)
                issues.Add(UntestedPlugin("penpointer.untestedVersion", "Windows Pen Pointer",
                    i.PenPointerUntestedVersion, i.PenPointerBundledVersion, RemediationArea.RestorePenPointer));
        }

        // A plugin Fix puts the bundled version back, which only OTA's own daemon allows and only a build with a
        // bundle can do. Where it can, the card offers Review beside Fix: Review opens the plugins page, where the
        // installed version, the tested one and the same Install or Restore are shown, for someone who wants to
        // see what Fix would change before letting it act. Where it can't, Review is the only button
        // (docs/design/bundled-plugins.md).
        for (int n = 0; n < issues.Count; n++)
        {
            if (issues[n].Remediation is not { Area: RemediationArea.RestoreWindowsInk or RemediationArea.RestorePenPointer } fix)
                continue;
            bool ink = fix.Area == RemediationArea.RestoreWindowsInk;
            var review = new Remediation("Review", ink ? RemediationArea.WindowsInk : RemediationArea.PenPointer);
            bool canRestore = !i.ForeignDaemon && (ink ? i.WinInkBundledVersion : i.PenPointerBundledVersion).Length > 0;
            issues[n] = canRestore
                ? issues[n] with { Secondary = review }
                : issues[n] with { Remediation = review, Secondary = null };
        }

        issues.Sort((a, b) =>
        {
            int bySeverity = b.Severity.CompareTo(a.Severity);
            return bySeverity != 0 ? bySeverity : string.CompareOrdinal(a.Id, b.Id);
        });
        return issues;
    }

    private static HealthIssue UntestedPlugin(string id, string name, string installed, string bundled,
        RemediationArea restore) => new(id, HealthSeverity.Recommendation,
        $"{name} plugin isn't the version OpenTabletArtist was tested with",
        $"OpenTabletDriver has the {name} plugin v{installed}. This version of OpenTabletArtist was tested with " +
        $"v{bundled}.",
        new Remediation("Fix", restore));

    private static OtdHealth.HealthSnapshot ToSnapshot(HealthInputs i) => new()
    {
        Platform = i.IsWindows ? OtdHealth.HealthPlatform.Windows
            : i.IsLinux ? OtdHealth.HealthPlatform.Linux
            : i.IsMacOS ? OtdHealth.HealthPlatform.MacOS : OtdHealth.HealthPlatform.Unspecified,
        DaemonConnected = i.DaemonConnected,
        DaemonRefused = i.DaemonRefused,
        ForeignDaemon = i.ForeignDaemon,
        DaemonIsManagedButNotSelected = i.DaemonIsManagedButNotSelected,
        DaemonSourceUnknown = i.DaemonSourceUnknown,
        DaemonVersion = i.DaemonVersion,
        ExpectedOtdVersion = i.ExpectedOtdVersion,
        DaemonCannotOpenTablet = i.DaemonCannotOpenTablet,
        WinInkInstalled = i.WinInkInstalled,
        WinInkVersionMismatch = i.WinInkVersionMismatch,
        VMultiInstalled = i.VMultiInstalled,
        PenPointerSupported = i.PenPointerSupported,
        PenPointerLowResolution = i.PenPointerLowResolution,
        WindowsVersion = i.WindowsVersion,
        PenPointerInstalled = i.PenPointerInstalled,
        PenPointerVersionMismatch = i.PenPointerVersionMismatch,
        PenPointerFailed = i.PenPointerFailed,
        HasDriverConflict = i.HasDriverConflict,
        BlockingDriverConflict = i.BlockingDriverConflict,
        RunningElevated = i.RunningElevated,
        LinuxUdevRulesMissing = i.LinuxUdevRulesMissing,
        LinuxHidAccess = i.LinuxHidAccess switch
        {
            LinuxHidAccess.Blocked => OtdHealth.HidAccessStatus.Blocked,
            LinuxHidAccess.PendingReboot => OtdHealth.HidAccessStatus.PendingRestart,
            _ => OtdHealth.HidAccessStatus.NoProblemReported,
        },
        LinuxUserManagerRunning = i.LinuxUserManagerRunning,
        LinuxConflictingModulesLoaded = i.LinuxConflictingModulesLoaded,
        LinuxConflictingModulesNotBlacklisted = i.LinuxConflictingModulesNotBlacklisted,
        // Preserve collector subject IDs. Only developer samples and legacy callers use evaluation-local indices.
        Tablets = i.Tablets.Select((t, index) => new OtdHealth.TabletHealthSnapshot(
            t.Name, t.Detected, t.OutputModeIsWinInk,
            t.Mapping switch
            {
                DisplayMappingValidity.Clean => OtdHealth.DisplayMappingStatus.Clean,
                DisplayMappingValidity.Custom => OtdHealth.DisplayMappingStatus.Custom,
                DisplayMappingValidity.OffScreen => OtdHealth.DisplayMappingStatus.OffScreen,
                _ => OtdHealth.DisplayMappingStatus.None,
            },
            t.NonCardinalRotation, !t.DynamicsFilterActive, t.ConfigIsOverride, t.WinInkOptedOut,
            t.PenTipDisabled, t.PressureDisabled, t.TiltDisabled,
            Id: t.Id ?? index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            OutputModeIsPenPointer: t.OutputModeIsPenPointer)).ToArray(),
    };
}
