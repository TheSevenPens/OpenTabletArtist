using OtdHealth;

namespace OpenTabletArtist.Domain.Health;

/// <summary>Maps diagnostic facts to OTA's copy, grouped cards, and explicit user actions.</summary>
internal static class HealthIssuePresenter
{
    internal static IReadOnlyList<HealthIssue> Present(IReadOnlyList<HealthFinding> findings)
    {
        var issues = new List<HealthIssue>();
        // A daemon the app will not attach to is not a row among the user-supplied daemon's, it is the
        // reason nothing works, and it gets a card of its own at the top (#1042).
        var version = findings.FirstOrDefault(f => f.Code == HealthCheckCodes.DaemonVersionMismatch);
        var blocked = version is not null && OtdVersion.Blocks(GateOf(version));
        if (blocked) issues.Add(VersionBlockedCard(version!));

        var daemon = findings.Where(f => f.Code is HealthCheckCodes.ForeignDaemon
            or HealthCheckCodes.DaemonSourceUnknown
            || (f.Code == HealthCheckCodes.DaemonVersionMismatch && !blocked)).ToList();
        if (daemon.Count > 0) issues.Add(DaemonCard(daemon));

        foreach (var tablet in findings.Where(f => IsPenBehavior(f.Code)).GroupBy(f => f.TabletId ?? f.TabletName))
            issues.Add(PenBehaviorCard(tablet.First().TabletName!, tablet.ToList()));

        foreach (var f in findings)
        {
            if (daemon.Contains(f) || IsPenBehavior(f.Code) || (blocked && f == version)) continue;
            issues.Add(PresentSingle(f));
        }
        return issues;
    }

    private static HealthSeverity Severity(OtdHealth.HealthSeverity severity) => severity switch
    {
        OtdHealth.HealthSeverity.Information => HealthSeverity.Information,
        OtdHealth.HealthSeverity.Recommendation => HealthSeverity.Recommendation,
        OtdHealth.HealthSeverity.Misconfigured => HealthSeverity.Misconfigured,
        OtdHealth.HealthSeverity.Broken => HealthSeverity.Broken,
        _ => throw new ArgumentOutOfRangeException(nameof(severity)),
    };

    private static HealthIssue PresentSingle(HealthFinding f) => f.Code switch
    {
        HealthCheckCodes.WinInkNotInstalled => new HealthIssue("winink.notInstalled", Severity(f.Severity),
                "Windows Ink plugin not installed",
                "Tablets on Windows Ink need it for pressure and tilt",
                new Remediation("Fix", RemediationArea.RestoreWindowsInk)),
        HealthCheckCodes.WinInkVersionMismatch => new HealthIssue("winink.versionMismatch", Severity(f.Severity),
                "Windows Ink plugin may be incompatible",
                "Not the plugin version OTA expected",
                new Remediation("Fix", RemediationArea.RestoreWindowsInk)),
        // Never optional (docs/design/per-tablet-pen-output.md, question B): Broken when a tablet is on Windows
        // Ink, Misconfigured otherwise, and the copy says why it matters either way.
        HealthCheckCodes.VMultiNotInstalled => new HealthIssue("vmulti.notInstalled", Severity(f.Severity),
                "VMulti driver not installed",
                f.Severity == OtdHealth.HealthSeverity.Broken
                    ? "Tablets on Windows Ink get no pressure or tilt without it. VMulti is the proven way " +
                      "OpenTabletDriver delivers pressure and tilt."
                    : "Install the VMulti driver. It's the proven way OpenTabletDriver delivers pressure and " +
                      "tilt, and the safe fallback if Windows Pen Pointer doesn't work on this PC.",
                new Remediation("Install", RemediationArea.VMulti)),
        HealthCheckCodes.PenPointerNotInstalled => new HealthIssue("penpointer.notInstalled", Severity(f.Severity),
                "Windows Pen Pointer plugin not installed",
                "Tablets on Windows Pen Pointer need it for pressure and tilt",
                new Remediation("Fix", RemediationArea.RestorePenPointer)),
        HealthCheckCodes.PenPointerVersionMismatch => new HealthIssue("penpointer.versionMismatch", Severity(f.Severity),
                "Windows Pen Pointer plugin may be incompatible",
                "Not the plugin version OTA expected",
                new Remediation("Fix", RemediationArea.RestorePenPointer)),
        HealthCheckCodes.PenPointerFailed => new HealthIssue("penpointer.failed", Severity(f.Severity),
                "Windows Pen Pointer couldn't start",
                "Windows didn't create the pen device that Windows Pen Pointer needs, so the pen won't work" +
                WindowsVersionSuffix(f) + ". This usually means Windows is missing updates. Install all Windows " +
                "updates and restart, or switch the tablet to Windows Ink under tablet, basics.",
                new Remediation("Review", RemediationArea.PenPointer)),
        HealthCheckCodes.WindowsPenPointerUnsupported => new HealthIssue("windows.penPointerUnsupported", Severity(f.Severity),
                "Windows Pen Pointer isn't available on this PC",
                "This version of Windows" + WindowsVersionSuffix(f) + " can't run Windows Pen Pointer, so tablets " +
                "use Windows Ink with the VMulti driver. Windows 10 version 1809 or later can run it, and so can " +
                "Windows 11 version 24H2 or later with recent updates.",
                Remediation: null),
        // It works, so there is nothing to fix: the card says what it costs and what would avoid it.
        HealthCheckCodes.WindowsPenPointerLowResolution => new HealthIssue("windows.penPointerLowResolution", Severity(f.Severity),
                "Windows Pen Pointer may draw rougher strokes on this Windows",
                PenOutputStatus.LowResolutionNote(WindowsVersionSuffix(f)) + " For the best strokes, use Windows 11 " +
                "version 24H2 or later with recent updates, or set the tablet to Windows Ink under tablet, basics.",
                Remediation: null),
        HealthCheckCodes.DriverConflict => new HealthIssue("driver.conflict",
            Severity(f.Severity),
            "Conflicting tablet driver detected",
            "Another tablet driver is installed and may interfere with OpenTabletDriver",
            // "Review", not "Fix": which driver to remove, and whether it's a real conflict at all, is
            // the user's call, so the action opens the cleanup page rather than promising a repair.
            new Remediation("Review", RemediationArea.DriverCleanup)),
        HealthCheckCodes.ProcessElevated => new HealthIssue("app.elevated", Severity(f.Severity),
            "Running as administrator",
            "OpenTabletDriver does not work correctly if it is running with Administrator permissions",
            Remediation: null),
        HealthCheckCodes.DaemonPermissionsMissing => new HealthIssue("otd.permissionsMissing", Severity(f.Severity),
            "OpenTabletDriver can't read your tablet",
            "Grant Input Monitoring permission to allow OpenTabletDriver to connect to your tablet",
            new Remediation("Open Settings", RemediationArea.InputMonitoring)),
        // The tablet's method is its own (docs/design/per-tablet-pen-output.md): Fix restores the pen settings
        // on the default method, Windows Ink; Review opens tablet › basics, where the method is chosen.
        HealthCheckCodes.TabletNoPenMode => new HealthIssue($"tablet.noPenMode:{f.TabletName}", Severity(f.Severity),
                    $"{f.TabletName}: no pen mode",
                    "This tablet isn't on Windows Ink or Windows Pen Pointer, so pressure and tilt won't work.",
                    new Remediation("Fix", RemediationArea.RestorePenBehavior, f.TabletName),
                    Secondary: new Remediation("Review", RemediationArea.TabletOutput, f.TabletName)),
        HealthCheckCodes.TabletPenPointerUnavailable => new HealthIssue($"tablet.penPointerUnavailable:{f.TabletName}",
                    Severity(f.Severity),
                    $"{f.TabletName}: Windows Pen Pointer can't run here",
                    "This tablet is set to Windows Pen Pointer, which this version of Windows can't run, so the pen " +
                    "has no pressure or tilt. Windows Ink with the VMulti driver works on every version.",
                    new Remediation("Use Windows Ink", RemediationArea.SwitchTabletToWindowsInk, f.TabletName),
                    Secondary: new Remediation("Review", RemediationArea.TabletOutput, f.TabletName)),
        HealthCheckCodes.TabletDynamicsOff => new HealthIssue($"tablet.dynamicsOff:{f.TabletName}", Severity(f.Severity),
                $"{f.TabletName}: Pen Dynamics filter is off",
                "The Pen Dynamics filter is required for pressure curve and smoothing.",
                new Remediation("Fix", RemediationArea.TabletPenDynamics, f.TabletName)),
        HealthCheckCodes.TabletConfigOverride => new HealthIssue($"tablet.configOverride:{f.TabletName}", Severity(f.Severity),
                $"{f.TabletName}: using a custom tablet config",
                "This tablet is driven by a custom configuration file that replaces OpenTabletDriver's " +
                "built-in, vetted config of the same name. That's fine if you did it on purpose, but if " +
                "the pen behaves oddly, removing the override to restore the built-in is worth trying.",
                new Remediation("Review", RemediationArea.Configs, f.TabletName)),
        HealthCheckCodes.TabletMappingOffScreen => new HealthIssue($"tablet.mappingOffScreen:{f.TabletName}", Severity(f.Severity),
                    $"{f.TabletName}: mapped area is partly off-screen",
                    "This tablet's mapped area extends beyond your displays.",
                    new Remediation("Fix", RemediationArea.TabletMapToPrimary, f.TabletName),
                    Secondary: new Remediation("Review", RemediationArea.TabletDisplayMapping, f.TabletName)),
        HealthCheckCodes.TabletMappingCustom => new HealthIssue($"tablet.mappingCustom:{f.TabletName}", Severity(f.Severity),
                    $"{f.TabletName}: custom display mapping",
                    "This tablet isn't mapped to a single whole display (a custom or multi-display " +
                    "area).",
                    new Remediation("Fix", RemediationArea.TabletMapToPrimary, f.TabletName),
                    Secondary: new Remediation("Review", RemediationArea.TabletDisplayMapping, f.TabletName)),
        HealthCheckCodes.TabletMappingRotation => new HealthIssue($"tablet.mappingRotation:{f.TabletName}", Severity(f.Severity),
                $"{f.TabletName}: unusual active-area rotation",
                "This tablet's active area is rotated by an angle that isn't 0°, 90°, 180°, or 270°",
                new Remediation("Fix", RemediationArea.TabletResetRotation, f.TabletName),
                Secondary: new Remediation("Review", RemediationArea.TabletDisplayMapping, f.TabletName)),
        HealthCheckCodes.LinuxUdevRulesMissing => new HealthIssue("linux.udevRules", Severity(f.Severity),
                "Tablet access rules aren't installed",
                "Linux only lets a program read a tablet if a udev rule grants access to it, and " +
                "OpenTabletDriver's rules aren't installed — so no tablet will be detected no matter " +
                "what else is set up. Installing OpenTabletDriver from your distribution's package " +
                "manager puts them in place; otherwise run its generate-rules.sh and install the output " +
                "to /etc/udev/rules.d/, then replug the tablet.",
                Remediation: null),
        HealthCheckCodes.LinuxHidAccessBlocked => new HealthIssue("linux.hidAccess", Severity(f.Severity),
                "No permission to read tablet devices",
                "The HID devices tablets appear as can't be opened by your user account. Adding " +
                "yourself to the \"input\" group grants that: sudo usermod -aG input $USER, then " +
                "reboot.",
                Remediation: null),
        HealthCheckCodes.LinuxHidAccessPending => new HealthIssue("linux.hidAccess", Severity(f.Severity),
                "Tablet permissions need a restart to take effect",
                "You're in the \"input\" group, but this session started before that was granted, so it " +
                "isn't active yet. " + ((f.Evidence!.UserManagerRunning == true)
                    ? "Reboot to pick it up — logging out likely won't be enough, because your systemd " +
                      "user manager keeps running and hands its old group list to everything it starts."
                    : "Log out and back in, or reboot, to pick it up."),
                Remediation: null),
        HealthCheckCodes.LinuxConflictingModules => new HealthIssue("linux.conflictingModules", Severity(f.Severity),
                "A kernel driver may have claimed your tablet",
                $"The {string.Join(" and ", f.Evidence!.Modules!)} kernel module is loaded. These bind tablets before OpenTabletDriver can, " +
                "which is a common reason a tablet is plugged in and still not detected. " +
                $"sudo rmmod {string.Join(" ", f.Evidence!.Modules!)} unloads them for now; " +
                ((f.Evidence!.ModulesNotBlacklisted == true)
                    ? "blacklisting them in /etc/modprobe.d/ keeps them from returning on the next boot."
                    : "they're already blacklisted, so they won't be back after a reboot."),
                Remediation: null),
        _ => throw new ArgumentOutOfRangeException(nameof(f), f.Code, "No OTA presentation for this health finding."),
    };

    /// <summary>" (26H2, build 26300.10075)" style text, or "" when the version is unknown.</summary>
    private static string WindowsVersionSuffix(HealthFinding f) =>
        f.Evidence?.WindowsVersion is { Length: > 0 } v ? $" ({v})" : "";

    private static HealthIssue DaemonCard(IReadOnlyList<HealthFinding> findings)
    {
        var rows = new List<HealthLink>();
        var foreign = findings.FirstOrDefault(f => f.Code == HealthCheckCodes.ForeignDaemon);
        if (foreign is not null)
            rows.Add(new HealthLink(foreign.Evidence!.ManagedButNotSelected == true
                ? "Another copy of the OTD daemon this app ships"
                : "An OpenTabletDriver you installed, not the bundled copy", "", RemediationArea.Daemon));
        if (findings.Any(f => f.Code == HealthCheckCodes.DaemonSourceUnknown))
            rows.Add(new HealthLink("Location couldn't be read", "", RemediationArea.Daemon));
        // Only a tolerated revision difference reaches here; a refused version has its own card.
        var version = findings.FirstOrDefault(f => f.Code == HealthCheckCodes.DaemonVersionMismatch);
        if (version is not null)
            rows.Add(new HealthLink(
                DaemonVersionCopy.Note(GateOf(version), version.Evidence!.ActualVersion!, version.Evidence.ExpectedVersion!)
                    ?? $"Version {version.Evidence.ActualVersion}, not the {version.Evidence.ExpectedVersion} this app ships with",
                "", RemediationArea.Daemon));

        return new HealthIssue("otd.driver", Severity(findings.Max(f => f.Severity)),
            "User-supplied OTD Daemon", "OTA using a user-supplied OTD daemon",
            new Remediation("Review", RemediationArea.Daemon), Links: rows);
    }

    private static DaemonVersionGate GateOf(HealthFinding version) =>
        OtdVersion.Gate(version.Evidence!.ActualVersion ?? "", version.Evidence.ExpectedVersion ?? "");

    private static HealthIssue VersionBlockedCard(HealthFinding version)
    {
        var evidence = version.Evidence!;
        var why = DaemonVersionCopy.Refusal(GateOf(version), evidence.ActualVersion ?? "", evidence.ExpectedVersion ?? "")!;
        return new HealthIssue("otd.versionBlocked", Severity(version.Severity),
            "OpenTabletArtist isn't connected: the running daemon is the wrong version",
            $"{why} {DaemonVersionCopy.HowToFix}",
            new Remediation("Review", RemediationArea.Daemon));
    }

    private static bool IsPenBehavior(string code) => code is HealthCheckCodes.TabletWinInkOff
        or HealthCheckCodes.TabletPenTipDisabled or HealthCheckCodes.TabletPressureDisabled
        or HealthCheckCodes.TabletTiltDisabled;

    private static HealthIssue PenBehaviorCard(string tablet, IReadOnlyList<HealthFinding> findings)
    {
        var links = new List<HealthLink>();
        if (findings.Any(f => f.Code == HealthCheckCodes.TabletWinInkOff))
            links.Add(new HealthLink("Pen mode is off", "Tablet › basics", RemediationArea.TabletPenBehavior, tablet));
        if (findings.Any(f => f.Code == HealthCheckCodes.TabletPenTipDisabled))
            links.Add(new HealthLink("Pen tip is disabled", "Pen › tip & eraser", RemediationArea.TabletPenInputs, tablet));
        if (findings.Any(f => f.Code == HealthCheckCodes.TabletPressureDisabled))
            links.Add(new HealthLink("Pressure sensitivity is off", "Pen › pressure", RemediationArea.TabletPenPressure, tablet));
        if (findings.Any(f => f.Code == HealthCheckCodes.TabletTiltDisabled))
            links.Add(new HealthLink("Tilt is disabled", "Pen › orientation", RemediationArea.TabletPenTilt, tablet));

        return new HealthIssue($"tablet.penBehavior:{tablet}", Severity(findings.Max(f => f.Severity)),
            $"{tablet}: pen isn't set up for drawing",
            "Settings artists rely on are turned off. Restore them all in one click, or review each " + "below.",
            new Remediation("Fix", RemediationArea.RestorePenBehavior, tablet), Links: links);
    }
}
