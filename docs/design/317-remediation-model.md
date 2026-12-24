# 317 — Config / setup remediation model

**Status:** Phase 1 landed; phases 2–3 planned
**Issue:** #317

## Goal

Give the user an experience that surfaces the right information and, when something needs action,
points them to where the fix is made. Concretely:

- **Health is quiet when everything's healthy.** (Since #1050 the findings live on the Health page, with a badge on the HEALTH tab in the top bar; Home no longer lists them.)
- **Warning/remediation cards** describe a problem and offer a **Fix**. When a clean one-click fix
  exists the card performs it *in place*; otherwise it *directs* the user to where the fix lives. A card
  can offer both — a **Fix** that acts plus a **Review** that opens the relevant tab (#629).
- **The same issue can appear in more than one place** — on Home and locally at the top of the page
  that owns the fix.
- **Four severity tiers:** *Broken* (a prerequisite is missing; core function won't work),
  *Misconfigured* (set up wrong; a feature won't behave), *Recommendation* (works, but not ideal),
  and *Information* (nothing is wrong — a heads-up about a deliberate choice that materially changes
  behavior, e.g. Windows Ink turned off for mouse compatibility, #549).
- **Re-validate periodically**, because OTD's own UX can change settings underneath us.

The motivating example: the Windows Ink plugin must be **installed** *and* **enabled** — two criteria,
each with its own evolving warning.

## Architecture

Pure, testable core in `Domain/Health/Health.cs`:

- `HealthSeverity` = Broken | Misconfigured | Recommendation | Information (sorts worst-first, drives the dot color; Information is the calm grey `NeutralBrush`).
- `HealthIssue(Id, Severity, Title, Detail, Remediation?)` — `Id` is a stable key (dedupe + tests).
- `Remediation(ActionLabel, Area, TabletName?)` — `Area` says where the fix lives; `TabletName` targets
  a specific tablet for per-tablet areas.
- `HealthInputs` (pure snapshot) → `HealthEvaluator.Evaluate` → ordered `IReadOnlyList<HealthIssue>`.

Live wiring in `Services/HealthService.cs` (an `ObservableObject`):

- Gathers a `HealthInputs` snapshot from `IConnectionState` + `IDeviceData` + `PenOutputPluginService`.
- Re-evaluates on every daemon **DataLoaded** and connection-state change — plus a public `Refresh()`
  the app calls after an action that changes health state without a reload (e.g. installing the WinInk
  plugin), so the catalog updates immediately instead of on the next 30 s poll.
- Exposes `ObservableCollection<HealthIssue> Issues` + `HasIssues`, and `IssuesFor(area, tablet)` so a
  page can render just the issues whose fix lives on it (same shared source as Home).

Surfaces:

- **Health page** (`HealthView`, was Home's "Needs attention" stack until #1050): all issues, worst-first; a badge on the HEALTH tab (`NavTab`, `HealthBadgeViewModel`) shows the worst tier and the count.
  Each card = severity dot + title + detail + a **Fix** button (plus an optional **Review** button, #629).
  `DashboardViewModel.Remediate` / `RemediateSecondary` dispatch per `RemediationArea`: some *act in
  place* (daemon Refresh/Restart, re-enable dynamics, restore pen behavior, map to primary display, reset
  rotation), others *navigate* to where the setting lives (Windows Ink / VMulti / Driver pages, a tablet's tab).
- The shared instance lives in `MainViewModel` and is handed to the pages that need it.

## Catalog

Every check `HealthEvaluator.Evaluate` can emit. The **primary button** is the card's main action — it
acts *in place* unless noted; **Secondary** is the optional **Review** button (#629) or, for the
pen-behavior bundle, its per-setting review links. Ids ending `:<name>` are per-tablet.

| Id | Severity | When it fires | Primary button → action | Secondary |
| --- | --- | --- | --- | --- |
| `winink.notInstalled` | Broken if a detected tablet is on Windows Ink, else Recommendation | Windows Ink plugin missing from the daemon plugin dir *(Windows)* | **Fix** → install the bundled plugin, offline. On a daemon OTA didn't start, or a build with no bundle, **Review** is the only button ([bundled-plugins.md](bundled-plugins.md)) | **Review** → Driver › Plugins |
| `winink.versionMismatch` | Misconfigured if a tablet is on Windows Ink, else Recommendation | Installed plugin doesn't declare support for the running driver *(Windows)* | **Fix** → restore the bundled plugin and restart the daemon. On a daemon OTA didn't start, or a build with no bundle, **Review** is the only button ([bundled-plugins.md](bundled-plugins.md)) | **Review** → Driver › Plugins |
| `vmulti.notInstalled` | Broken if a tablet is on Windows Ink, else Misconfigured | VMulti virtual-pen driver not installed *(Windows)*. Never optional: it is the proven fallback ([per-tablet-pen-output.md](per-tablet-pen-output.md)) | **Install** → Advanced › Drivers | — |
| `windows.penPointerUnsupported` | Information | This Windows can't run Windows Pen Pointer *(Windows)*; names the Windows version | *(no button)* | — |
| `windows.penPointerLowResolution` | Recommendation if a tablet is on Pen Pointer, else Information | This Windows runs Windows Pen Pointer without high-resolution pen positions *(Windows 10)*; names the Windows version ([support policy](../dev/WINDOWS-PEN-POINTER.md)) | *(no button)* | — |
| `penpointer.notInstalled` | Broken if a tablet is on Pen Pointer, else Recommendation | Windows Pen Pointer plugin missing *(Windows, Pen Pointer supported)* | **Fix** → install the bundled plugin, offline. On a daemon OTA didn't start, or a build with no bundle, **Review** is the only button ([bundled-plugins.md](bundled-plugins.md)) | **Review** → Driver › Plugins |
| `penpointer.versionMismatch` | Misconfigured if a tablet is on Pen Pointer, else Recommendation | Installed Pen Pointer plugin doesn't declare support for the running driver | **Fix** → restore the bundled plugin and restart the daemon. On a daemon OTA didn't start, or a build with no bundle, **Review** is the only button ([bundled-plugins.md](bundled-plugins.md)) | **Review** → Driver › Plugins |
| `winink.untestedVersion`, `penpointer.untestedVersion` | Recommendation | The installed plugin works but isn't the version bundled in this release, so OTA was never tested with it | **Fix** → restore the bundled plugin and restart the daemon. On a daemon OTA didn't start, or a build with no bundle, **Review** is the only button ([bundled-plugins.md](bundled-plugins.md)) | **Review** → Driver › Plugins |
| `penpointer.failed` | Broken | The daemon log shows the plugin couldn't create its pen device, and a tablet is on Pen Pointer; injection failures are ignored | **Review** → Advanced › Output | — |
| `tablet.noPenMode:<name>` | Misconfigured | Detected tablet on neither pen-output method (and not deliberately opted out) *(Windows)* | **Fix** → restore pen settings on Windows Ink | **Review** → tablet About › output |
| `tablet.penPointerUnavailable:<name>` | Broken | Detected tablet on Windows Pen Pointer, which this Windows can't run | **Use Windows Ink** → move the tablet to Windows Ink | **Review** → tablet About › output |
| `tablet.winInkOff:<name>` | Information | Detected tablet with "Don't use Windows Ink" on (deliberate, #549); suppressed when the pen-behavior bundle fires | **Review** → Pen Behavior | — |
| `tablet.mappingOffScreen:<name>` | Misconfigured | Mapped area extends past every monitor (dead zones) | **Fix** → map active area to the primary display | **Review** → Display Mapping |
| `tablet.mappingCustom:<name>` | Recommendation | Mapped on-screen but not to one whole monitor (sub-region / spanning) | **Fix** → map to the primary display | **Review** → Display Mapping |
| `tablet.mappingRotation:<name>` | Misconfigured | Active-area rotation is a non-cardinal angle | **Fix** → snap to the nearest standard angle + re-fit | **Review** → Display Mapping |
| `tablet.dynamicsOff:<name>` | Recommendation | Detected tablet's Pen Dynamics filter is off/missing | **Fix** → re-enable the always-on filter | — |
| `tablet.configOverride:<name>` | Recommendation | Detected tablet driven by a custom config overriding OTD's built-in (#467) | **Review** → Configs page | — |
| `tablet.penBehavior:<name>` | Recommendation | Any artist-pen offender: Windows Ink off, or pen tip / pressure / tilt disabled (#artist-pen-health) | **Fix** → restore recommended (Ink + tip + pressure + tilt) | per-offender review links → the Pen pivot that owns each |
| `driver.conflict` | Broken if blocking, else Misconfigured | A manufacturer tablet driver is detected *(Windows)* | **Fix** → Settings › System (Driver cleanup) | — |
| `app.elevated` | Misconfigured | The app is running as Administrator | *(no button — relaunch unelevated yourself)* | — |
| `tray.gnomeNoSni` | Information | GNOME session with no StatusNotifierItem tray host *(Linux)* | *(no button — install the AppIndicator extension)* | — |
| `tablet.none` | Information | Connected to the daemon, which has reported no detected tablet for ~6 s running *(app notice, not in the shared library)* | *(no button — a plugged-in tablet is picked up on its own)* | — |
| `daemon.foreign` | Recommendation | Connected to a daemon this app didn't launch | **Fix** → restart the daemon to the bundled build | — |
| `dev.induced.<severity>` | the induced tier | A Developer-tab toggle forced a synthetic card (for reviewing / screenshotting the UI) | **Clear** → clears the Developer flag | — |

> Daemon reachability (not-connected / exe-missing) is deliberately **not** in this list — it's surfaced by
> Home's daemon problem card so it can morph through the "connecting…" state and offer an in-place retry.
> Only the `daemon.foreign` recommendation stays a health item.

The pen-pressure setup chain depends on the **pen output method** (`docs/design/windows-pen-pointer.md`).
Health resolves the method first and checks only that method's prerequisites, all independent so they
surface at once when missing:

- **Windows Pen Pointer** (recent Windows 11, the default where supported): the **Windows Pen Pointer
  plugin**, and the tablet's **Pen Behavior** set to its mode. No driver.
- **VMulti + Windows Ink** (older Windows, or chosen by the user): the **VMulti driver** (the virtual pen
  device), the **Windows Ink plugin**, and the tablet's **Pen Behavior** set to a Windows Ink mode. The
  Windows Ink plugin injects pressure/tilt *through* VMulti's virtual HID device — see OTD's own README
  ("Windows Ink … and VMulti system driver").

A snapshot saved before the method existed has neither the preference nor the capability, so it resolves
to VMulti + Windows Ink and evaluates as it always did.

## Decisions / notes

- **Windows Ink and VMulti management moved to their own pages** (now Advanced → *Plugins*, which holds
  both pen-output plugins and the method picker, and Settings → *Drivers* for VMulti), off Home. Home now just flags the issue and the Fix button navigates there — the
  direct-to-location model in action.
- **VMulti *is* a checked prerequisite of the VMulti method** (corrected — an earlier draft wrongly excluded it). The Windows
  Ink plugin injects pen input through VMulti's virtual HID device, so a missing VMulti driver breaks
  pressure/tilt just like a missing plugin does. Its detection is the health collector's VMulti
  probe (it was first owned by the VMulti page, which pushed its result into `HealthService`; the page
  now reads the collector's report instead, so Home and the page cannot disagree); the input is nullable
  so no false "not installed" flashes before the first detection reports.
- **`daemon.disconnected` is suppressed while a connect is in flight**, so startup doesn't flash a
  scary "not connected" card.

## Done in phase 2

- **Folded `DriverConflictMonitor` into the catalog** (`driver.conflict`) so Home has a *single*
  attention area instead of a separate conflict alert card. Blocking conflicts → Broken, else
  Misconfigured; Fix → the Driver cleanup page. `HealthService` subscribes to the monitor.

## Done in phase 3

- **In-place fixes + a `Review` companion (#629).** Cards whose **Fix** used to only navigate now
  *perform* the change (map to primary display, snap rotation to a cardinal angle, switch to Windows Ink),
  and carry an optional **Review** button — a second `Remediation` on `HealthIssue.Secondary`, dispatched
  by `DashboardViewModel.RemediateSecondary` and rendered beside Fix in `DashboardView`. New
  `RemediationArea`s `TabletMapToPrimary` / `TabletResetRotation` (both persist via
  `ApplyAndSaveSettingsAsync`). Per-check specifics live in the [Catalog](#catalog) above.

## Decided against / skipped

- **Local-in-tab unified cards — dropped.** Windows Ink and VMulti now live on dedicated pages that
  already have full status + management, so re-showing a health card there would be redundant. The only
  place local surfacing would add value is the tablet Pen Behavior "not using Windows Ink" warning,
  which already has its own Fix affordance. Not worth a framework for one case.
- **Calibration-stale check — skipped.** Already surfaced locally in the Calibration tab, needs
  fingerprint plumbing to hoist, and it's a Recommendation not a blocker.

## Someday

- **Catalog growth** — more conditions worth detecting: tablet detected but has no profile, daemon
  version mismatch vs. our bundled OTD, "working but not recommended" settings (the issue's gray areas).
