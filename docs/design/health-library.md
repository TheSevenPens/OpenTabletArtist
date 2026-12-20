# Health diagnostics library

Tracked by [#963](https://github.com/TheSevenPens/OpenTabletArtist/issues/963).
The evaluator extraction (#964) and validation (#965) are complemented by collection (#966) and the console consumer (#967).

## Dependency direction

`OtdHealth` targets `net10.0`, matching OTA. It has no project or package references, needs no OTD
submodule, and performs no I/O. `OpenTabletArtist` references it alongside `OtdInterop`.
`OtdInterop` remains independent of health policy. There is no extra runtime in the OTA distribution.

The application collects reports through `OtdHealth.Collector`, with `HealthService` supplying its
session observations and policy. Its `Domain.Health.HealthEvaluator` presents shared findings through
`HealthIssuePresenter`, and adds app-only notices: legacy daemon paths, app-settings recovery,
tray availability, and developer-induced warnings. OTA owns text, card grouping, navigation,
buttons, event subscriptions, observable collections, and every fix.

The health library owns diagnostic decisions and severity for the Windows pen output methods (Windows Pen
Pointer, or VMulti + Windows Ink), manufacturer-driver
conflicts, elevation, daemon provenance/version/permission observations, tablet pen/mapping/dynamics/config
facts, and Linux prerequisites. Its version comparison is also used by OTA's existing binary-version reader.

## Evaluating supplied evidence

Reference `OtdHealth/OtdHealth.csproj` from a .NET 10 consumer:

```csharp
using OtdHealth;
using System.Text.Json;

var snapshot = new HealthSnapshot
{
    Platform = HealthPlatform.Windows,
    DaemonConnected = true,
    WinInkInstalled = true,
    VMultiInstalled = false,
    Tablets = [new("Tablet A", Detected: true, OutputModeIsWinInk: true,
        PressureDisabled: true)],
};
var findings = HealthEvaluator.Evaluate(snapshot);
var options = new JsonSerializerOptions
{
    WriteIndented = true,
};
Console.WriteLine(JsonSerializer.Serialize(findings, options));
```

This yields `vmulti.notInstalled` (Broken) and `tablet.pressureDisabled` (Recommendation, subject
`Tablet A`). The snapshot names no pen output preference or capability, so it resolves to
VMulti + Windows Ink, as every snapshot did before Windows Pen Pointer. A caller can inspect `Code`, `Severity`, `TabletId`, `TabletName`, and typed `Evidence`
without parsing prose. `TabletHealthSnapshot.Id` is an optional consumer-assigned identity; the display
name is used when it is omitted. Effective identities must be nonblank and ordinally unique, including
undetected tablets. Evaluation rejects an ambiguous snapshot rather than silently merging subjects.

For two tablets named `Tablet A`, supply distinct IDs, such as `Id: "device:one"` and `Id: "device:two"`.
Findings preserve the display name and expose that identity as `TabletId`; their `Id` combines code and
identity. Keep IDs stable across snapshots when correlating findings. The OTA adapter preserves the
collector's profile IDs; only developer samples and older callers use evaluation-local positions.
Existing UI card IDs and name-based remediation destinations are unchanged. See the
[collector identity contract](health-collection.md) for the limits of OTD's config-slot identities.

The four public enums carry System.Text.Json string converters. Default serialization writes names
(for example `"Broken"` and `"MacOS"`); callers do not need to install a converter. This is the default
wire representation used by the console JSON consumer. A caller that deliberately supplies overriding serializer
options owns that alternative representation.
Results sort by descending severity and ordinal ID. Keep input collections stable during evaluation;
the evaluator never mutates them and copies the module names included in output evidence.

Findings are individual facts. OTA combines `daemon.foreign`, `daemon.sourceUnknown`, and
`daemon.versionMismatch` into its existing `otd.driver` card. It combines deliberate Windows Ink
opt-out and disabled tip/pressure/tilt into `tablet.penBehavior:<name>`, preserving row order and actions.
The library's `process.elevated` becomes OTA's existing `app.elevated`; the two distinct HID permission
codes share OTA's existing `linux.hidAccess` card ID. These presentation IDs are not the library codes.

## Pen output (Windows)

There is no PC-wide method: each tablet's output mode says which it uses
(design: [per-tablet-pen-output.md](per-tablet-pen-output.md)). Both stacks are checked on every Windows PC,
more severely when a detected tablet relies on one:

| Code | Severity | When |
| --- | --- | --- |
| `winink.notInstalled` | Broken if a detected tablet is on Windows Ink, else Recommendation | `WinInkInstalled` is false |
| `winink.versionMismatch` | Misconfigured if a tablet is on Windows Ink, else Recommendation | plugin installed, `WinInkVersionMismatch` |
| `vmulti.notInstalled` | Broken if a tablet is on Windows Ink, else **Misconfigured** | `VMultiInstalled` is false. Never optional: VMulti is the proven fallback. |
| `windows.penPointerUnsupported` | Information | `PenPointerSupported` is false; evidence carries `WindowsVersion`. The Pen Pointer plugin checks are skipped. |
| `windows.penPointerLowResolution` | Recommendation if a tablet is on Windows Pen Pointer, else Information | `PenPointerSupported` is true and `PenPointerLowResolution`: Windows 10, where the plugin has no high-resolution positions. Evidence carries `WindowsVersion`. |
| `penpointer.notInstalled` | Broken if a tablet is on Windows Pen Pointer, else Recommendation | `PenPointerInstalled` is false |
| `penpointer.versionMismatch` | Misconfigured if a tablet is on Pen Pointer, else Recommendation | plugin installed, `PenPointerVersionMismatch` |
| `penpointer.failed` | Broken | `PenPointerFailed` and a tablet is on Pen Pointer; evidence carries `WindowsVersion` |
| `tablet.noPenMode` | Misconfigured | a detected tablet on neither method, not opted out |
| `tablet.penPointerUnavailable` | Broken | a detected tablet on Pen Pointer while `PenPointerSupported` is false |
| `tablet.winInkOff` | Recommendation | a detected tablet deliberately opted out of pen output |

An unknown `PenPointerSupported` (null) raises nothing about support.

Retired codes: `vmulti.notNeeded`, `tablet.notWinInk`, `tablet.notPenPointer` and `tablet.legacyInk` judged a
tablet against a PC-wide method. `HealthSnapshot.PenOutputPreference` and `HealthPolicy.PenOutputPreference`
are gone with it.

## Evidence and policy limits

- Evaluation analyzes supplied observations. **No findings does not certify that a machine is healthy
  or that collection completed.** Defaults mean no problem was reported. `WinInkInstalled`,
  `PenPointerInstalled` and `VMultiInstalled` are nullable so an unknown installation is not reported
  as absent. Other flags
  retain the current catalog's observation semantics; complete probe-status modeling is #966.
- `Platform` refers to the machine being analyzed, independent of the evaluator's host. Windows stack
  checks require Windows; Linux prerequisite proxies require Linux and no detected tablet. macOS
  permission inference requires both an explicit MacOS platform and a connection. OTA now supplies
  `IsMacOS` rather than leaving that host unspecified. A true inference flag on Windows, Linux, or an
  unspecified platform cannot produce macOS advice. This tightens the library contract while preserving
  real OTA inputs (the probe already runs only on macOS). It is not a direct permission query; live verification remains [#721](https://github.com/TheSevenPens/OpenTabletArtist/issues/721).
- Expected daemon release, ownership, deliberate Windows Ink opt-out, and dynamics expectations are
  consumer policy. The library does not discover OTA installations or read OTA preferences. OTA still
  suppresses dynamics warnings on foreign daemons before supplying the snapshot. The library's
  `DynamicsWarningRequired` explicitly carries that decision: false does not claim a dynamics filter
  exists or is enabled, and another consumer must choose its own dynamics policy.
- Tablet checks apply to detected tablets. The app already excludes stale mapping facts on undetected
  profiles; the library enforces that boundary for independent consumers too.
- Release matching intentionally preserves numeric major/minor/patch comparison, ignoring revision
  and suffixes. It is a compatibility warning policy, not a full semantic-version support resolver.
- The existing catalog emits no daemon-disconnected finding: OTA has a separate connection card.
  A headless collector/tool must report inability to collect daemon facts as incomplete analysis (#966).
- The evaluator does not manage daemon reachability UI or execute remediation. It does not start or
  stop OTD, grant permissions, install drivers, or write configuration.

## Collection report contract for #966

Keep `HealthEvaluator.Evaluate(HealthSnapshot)` as a pure function returning findings. Do not change its
return type to introduce completeness. The collector's separate asynchronous analysis entry point returns a `HealthAnalysisReport` containing the collected `Snapshot`, evaluated `Findings`, per-probe
`Probes`, and aggregate `IsComplete`. These types are now implemented by `OtdHealth.Collector`; see [collection and CLI](health-collection.md).

Each probe result must carry its identity, requested/applicable coverage, an outcome (`Completed`,
`NotApplicable`, `Unavailable`, `Unsupported`, `Failed`, or `Cancelled`), and structured failure context
where relevant. `IsComplete` requires a completed observation for every required applicable probe;
unavailable, unsupported, failed, or cancelled required probes make the report incomplete. Explicitly
not-applicable probes do not. Completeness is relative to the requested diagnostic coverage, which must
be included in the report; it is not inferred from finding count or default snapshot values.

A disconnected daemon makes daemon-dependent collection incomplete. Partial findings are still useful
and remain in the report. #967 derives success/incomplete exit status from the report as well as
findings; zero findings with incomplete collection cannot mean healthy. This separate report lets the
collector add completeness without breaking existing snapshot evaluation or inventing a passed result
for an unobserved fact.

## Validation

Run from the repository root so `global.json` selects Microsoft Testing Platform:

```powershell
dotnet build OtdHealth/OtdHealth.csproj
dotnet test --project tests/OtdHealth.Tests/OtdHealth.Tests.csproj
dotnet test --project tests/OpenTabletArtist.Tests/OpenTabletArtist.Tests.csproj --filter-class '*Health*'
```

The first two commands need only this repository and the .NET 10 SDK (plus restored xUnit for tests),
with no initialized OTD submodule. The library suite guards its dependency graph, platform applicability,
unknown installation states, version semantics, separate findings, ordering, evidence copying, and JSON
consumption. OTA tests retain text/action/service coverage and verify complete presenter coverage.
Build and release workflows explicitly run the new suite.

## Collection and console consumer

[#966](https://github.com/TheSevenPens/OpenTabletArtist/issues/966) adds `OtdHealth.Collector`, a separate
headless library with read-only probes, explicit completeness, partial reports, and cancellation.
[#967](https://github.com/TheSevenPens/OpenTabletArtist/issues/967) adds `tools/OtdHealthCheck`, a console
consumer supporting live, snapshot, and saved-report input plus text/JSON output and documented exits.
See [health collection and analyzer](health-collection.md) for examples, coverage, and platform limits.

There is no public NuGet package. The libraries and console require .NET 10; the console can be invoked
from PowerShell without loading its DLL into the PowerShell runtime. Direct module hosting and broader
framework support remain separate validation work.
