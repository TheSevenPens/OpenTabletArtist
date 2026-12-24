namespace OtdHealth;

/// <summary>Evaluates supplied facts without I/O, platform probing, UI, or side effects.</summary>
public static class HealthEvaluator
{
    /// <summary>
    /// Returns independent findings, sorted by descending severity then ordinal instance ID.
    /// An empty list means no findings in the supplied evidence, not that collection was complete.
    /// </summary>
    /// <exception cref="ArgumentException">Tablet identities are blank or duplicate. Supply distinct
    /// Id values when display names repeat; the evaluator never silently combines distinct subjects.</exception>
    public static IReadOnlyList<HealthFinding> Evaluate(HealthSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tablet in snapshot.Tablets)
        {
            string identity = tablet.Id ?? tablet.Name;
            if (string.IsNullOrWhiteSpace(identity) || !identities.Add(identity))
                throw new ArgumentException("Tablet identities must be nonblank and unique. " +
                    "Supply distinct Id values for tablets with the same display name.", nameof(snapshot));
        }

        var findings = new List<HealthFinding>();
        void Add(string code, HealthSeverity severity, TabletHealthSnapshot? tablet = null, HealthEvidence? evidence = null) =>
            findings.Add(new HealthFinding(code, severity, tablet?.Name, evidence, tablet?.Id ?? tablet?.Name));

        bool windows = snapshot.Platform == HealthPlatform.Windows;
        // There is no PC-wide pen-output method: each tablet's own mode says which it uses
        // (docs/design/per-tablet-pen-output.md). Both stacks are checked everywhere, more severely when a
        // connected tablet relies on them.
        bool usesWinInk = snapshot.Tablets.Any(t => t.Detected && t.OutputModeIsWinInk);
        bool usesPenPointer = snapshot.Tablets.Any(t => t.Detected && t.OutputModeIsPenPointer);
        HealthEvidence? WindowsEvidence() => snapshot.WindowsVersion.Length > 0
            ? new HealthEvidence { WindowsVersion = snapshot.WindowsVersion } : null;
        if (windows)
        {
            // Auto-setup installs both plugins, so a plugin nobody uses being missing is a suggestion.
            if (snapshot.WinInkInstalled == false)
                Add(HealthCheckCodes.WinInkNotInstalled, usesWinInk ? HealthSeverity.Broken : HealthSeverity.Recommendation);
            else if (snapshot.WinInkInstalled == true && snapshot.WinInkVersionMismatch)
                Add(HealthCheckCodes.WinInkVersionMismatch, usesWinInk ? HealthSeverity.Misconfigured : HealthSeverity.Recommendation);
            // VMulti is never optional: Windows Ink + VMulti is the proven method and the fallback for every
            // tablet, so even with no tablet on it, a missing VMulti is Misconfigured (design question B).
            if (snapshot.VMultiInstalled == false)
                Add(HealthCheckCodes.VMultiNotInstalled, usesWinInk ? HealthSeverity.Broken : HealthSeverity.Misconfigured);

            if (snapshot.PenPointerSupported == false)
                Add(HealthCheckCodes.WindowsPenPointerUnsupported, HealthSeverity.Information, evidence: WindowsEvidence());
            else
            {
                // It works, with a cost in stroke quality. A warning to a tablet that is on it; otherwise only
                // worth knowing before picking it.
                if (snapshot.PenPointerSupported == true && snapshot.PenPointerLowResolution)
                    Add(HealthCheckCodes.WindowsPenPointerLowResolution,
                        usesPenPointer ? HealthSeverity.Recommendation : HealthSeverity.Information, evidence: WindowsEvidence());
                if (snapshot.PenPointerInstalled == false)
                    Add(HealthCheckCodes.PenPointerNotInstalled, usesPenPointer ? HealthSeverity.Broken : HealthSeverity.Recommendation);
                else if (snapshot.PenPointerInstalled == true && snapshot.PenPointerVersionMismatch)
                    Add(HealthCheckCodes.PenPointerVersionMismatch, usesPenPointer ? HealthSeverity.Misconfigured : HealthSeverity.Recommendation);
                // A device that failed to start matters only to a tablet that needs it.
                if (snapshot.PenPointerFailed && usesPenPointer)
                    Add(HealthCheckCodes.PenPointerFailed, HealthSeverity.Broken, evidence: WindowsEvidence());
            }
            if (snapshot.HasDriverConflict)
                Add(HealthCheckCodes.DriverConflict,
                    snapshot.BlockingDriverConflict ? HealthSeverity.Broken : HealthSeverity.Misconfigured);
        }

        if (snapshot.RunningElevated)
            Add(HealthCheckCodes.ProcessElevated, HealthSeverity.Misconfigured);

        if (snapshot.DaemonConnected)
        {
            if (snapshot.Platform == HealthPlatform.MacOS && snapshot.DaemonCannotOpenTablet)
                Add(HealthCheckCodes.DaemonPermissionsMissing, HealthSeverity.Broken);
            if (snapshot.ForeignDaemon)
                Add(HealthCheckCodes.ForeignDaemon, HealthSeverity.Information,
                    evidence: new HealthEvidence { ManagedButNotSelected = snapshot.DaemonIsManagedButNotSelected });
            if (snapshot.DaemonSourceUnknown)
                Add(HealthCheckCodes.DaemonSourceUnknown, HealthSeverity.Recommendation);
        }

        // The version rule (#1042). A refused daemon is not connected, but it is the one being talked
        // about, so it is judged here as well. A consumer that supplies no expected version asks for no
        // comparison.
        if ((snapshot.DaemonConnected || snapshot.DaemonRefused) && !string.IsNullOrEmpty(snapshot.ExpectedOtdVersion))
        {
            var gate = OtdVersion.Gate(snapshot.DaemonVersion, snapshot.ExpectedOtdVersion);
            // A version nobody could read is reported only for a daemon the consumer refused over it. A
            // consumer that carries on with such a daemon (a diagnostics run against a live pipe) has not
            // declared it a problem, and this library does not decide that for it.
            var report = gate != DaemonVersionGate.Match
                && (gate != DaemonVersionGate.Unreadable || snapshot.DaemonRefused);
            if (report)
                Add(HealthCheckCodes.DaemonVersionMismatch, gate switch
                {
                    DaemonVersionGate.Mismatch or DaemonVersionGate.Unreadable => HealthSeverity.Broken,
                    DaemonVersionGate.OlderRevision => HealthSeverity.Recommendation,
                    _ => HealthSeverity.Information,
                }, evidence: new HealthEvidence
                {
                    ActualVersion = snapshot.DaemonVersion,
                    ExpectedVersion = snapshot.ExpectedOtdVersion,
                });
        }

        foreach (var tablet in snapshot.Tablets)
        {
            if (!tablet.Detected) continue;
            if (windows)
            {
                // On no pen mode by accident (a deliberate opt-out is tablet.winInkOff, below).
                if (!tablet.OutputModeIsPenOutput && !tablet.WinInkOptedOut)
                    Add(HealthCheckCodes.TabletNoPenMode, HealthSeverity.Misconfigured, tablet);
                if (tablet.OutputModeIsPenPointer && snapshot.PenPointerSupported == false)
                    Add(HealthCheckCodes.TabletPenPointerUnavailable, HealthSeverity.Broken, tablet);
            }
            if (windows && tablet.WinInkOptedOut)
                Add(HealthCheckCodes.TabletWinInkOff, HealthSeverity.Recommendation, tablet);
            if (tablet.PenTipDisabled)
                Add(HealthCheckCodes.TabletPenTipDisabled, HealthSeverity.Recommendation, tablet);
            if (tablet.PressureDisabled)
                Add(HealthCheckCodes.TabletPressureDisabled, HealthSeverity.Recommendation, tablet);
            if (tablet.TiltDisabled)
                Add(HealthCheckCodes.TabletTiltDisabled, HealthSeverity.Recommendation, tablet);
            if (tablet.DynamicsWarningRequired)
                Add(HealthCheckCodes.TabletDynamicsOff, HealthSeverity.Recommendation, tablet);
            if (tablet.ConfigIsOverride)
                Add(HealthCheckCodes.TabletConfigOverride, HealthSeverity.Recommendation, tablet);
            if (tablet.Mapping == DisplayMappingStatus.OffScreen)
                Add(HealthCheckCodes.TabletMappingOffScreen, HealthSeverity.Misconfigured, tablet);
            else if (tablet.Mapping == DisplayMappingStatus.Custom)
                Add(HealthCheckCodes.TabletMappingCustom, HealthSeverity.Recommendation, tablet);
            if (tablet.NonCardinalRotation)
                Add(HealthCheckCodes.TabletMappingRotation, HealthSeverity.Misconfigured, tablet);
        }

        // These probes are proxies. A detected tablet is stronger evidence that prerequisites are met.
        if (snapshot.Platform == HealthPlatform.Linux && !snapshot.Tablets.Any(t => t.Detected))
        {
            if (snapshot.LinuxUdevRulesMissing)
                Add(HealthCheckCodes.LinuxUdevRulesMissing, HealthSeverity.Broken);
            if (snapshot.LinuxHidAccess == HidAccessStatus.Blocked)
                Add(HealthCheckCodes.LinuxHidAccessBlocked, HealthSeverity.Broken);
            else if (snapshot.LinuxHidAccess == HidAccessStatus.PendingRestart)
                Add(HealthCheckCodes.LinuxHidAccessPending, HealthSeverity.Information,
                    evidence: new HealthEvidence { UserManagerRunning = snapshot.LinuxUserManagerRunning });
            if (snapshot.LinuxConflictingModulesLoaded.Count > 0)
                Add(HealthCheckCodes.LinuxConflictingModules, HealthSeverity.Misconfigured,
                    evidence: new HealthEvidence
                    {
                        Modules = Array.AsReadOnly(snapshot.LinuxConflictingModulesLoaded.ToArray()),
                        ModulesNotBlacklisted = snapshot.LinuxConflictingModulesNotBlacklisted,
                    });
        }

        return findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Id, StringComparer.Ordinal).ToArray();
    }
}
