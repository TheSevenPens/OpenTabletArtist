# Windows Pen Pointer: pressure and tilt without VMulti

**Status:** Decided; all five phases implemented. Hardware verification outstanding (section 7).
**Superseded in part (2026-12-11):** [per-tablet-pen-output.md](per-tablet-pen-output.md) replaces the
PC-wide method. Both plugins are always installed, each tablet picks its own method on its basics tab
(default Windows Ink), driver › plugins is read-only status, VMulti is on driver › vmulti, and it is always recommended. The
preference, `PenOutputChoice`, the picker and the health codes `vmulti.notNeeded`, `tablet.notPenPointer`
and `tablet.legacyInk` described below no longer exist. The rest (the plugin, the capability probe,
bundling, the evidence) still holds.
**Superseded in part (2026-12-19):** which Windows versions are supported is now in the
[support policy](../dev/WINDOWS-PEN-POINTER.md). Windows 10 from version 1809 is supported too, through the
older call, with a warning about stroke quality.
**Related:** [319-embed-windows-ink-plugin.md](319-embed-windows-ink-plugin.md), [317-remediation-model.md](317-remediation-model.md), [health-library.md](health-library.md), [136-bundling-binaries.md](136-bundling-binaries.md)

## Goal

On Windows today, OpenTabletArtist (OTA) gets pressure and tilt into drawing apps through the
**Windows Ink** output-mode plugin. That plugin injects input through the **VMulti** virtual HID driver.
VMulti is the sharpest edge of setup:

- It needs administrator rights to install.
- Installing it often restarts the computer.
- It is a kernel driver that the user must remember to remove when they uninstall.

The **Windows Pen Pointer** plugin, from the same VoiDPlugins family, injects pen input through a
pointer API built into Windows instead. On a recent Windows 11 it needs no driver at all.

We want:

- **Default:** Windows Pen Pointer on every Windows PC that supports it.
- **Fallback:** VMulti + Windows Ink on older Windows.
- **Transparency:** the user can always see which method is in use, and why.

## Validation so far

End-to-end test with OpenTabletDriver (OTD) itself, without OTA:

| Item | Version |
| --- | --- |
| Windows | Windows 11 Pro 26H2 (build 26300.10075), VMulti not installed |
| OTD | v0.6.8.1 |
| Windows Pen Pointer | v0.5.6 |

Result: position, pressure, tilt and pen buttons all worked in drawing apps.

## Facts about the plugin

Taken from the VoiDPlugins source and the OTD Plugin-Repository.

- **Plugin:** name `"Windows Pen Pointer"`, owner Kuuuube, v0.5.6.
  - Published for OTD `0.6.8.0`, under `Repository/0.6.8.0/Kuuuube/VoiDPlugins/WindowsPenPointer.json`.
  - OTA bundles OTD v0.6.8.1 (`OtdRelease.Version`), the same 0.6 line, so it passes `IsSupportedBy`.
  - Licence: GPL-3.0-only, like Windows Ink.
- **Output mode:** exactly one, `VoiDPlugins.OutputMode.WindowsPenPointerOutputMode`, which derives from
  `AbsoluteOutputMode`.
  - **There is no relative mode.**
  - OTA's area and display mapping still apply, because `AbsoluteOutputMode` does the mapping.
- **Pointer handler:** implements `IPenActionHandler`, `IAbsolutePointer`, `IPressureHandler`,
  `ITiltHandler`, `IEraserHandler`, `IRotationHandler` and `ISynchronousPointer`.
  - Pressure is sent to Windows as 0–1024. That is the range of Windows' pointer pen pressure,
    not a count of physical steps.
  - It sends barrel rotation.
  - Pen buttons work through OTD's **Adaptive Binding** (`IPenActionHandler`).
  - There is **no `IMouseButtonHandler`**, so mouse-click and scroll bindings do not work. OTD shows
    them as incompatible.
  - The Windows Ink plugin's own `WindowsInkButtonHandler` binding belongs to Windows Ink, so it does
    not work under Pen Pointer either.
- **Windows requirement:** from v0.5.6, on Windows build 22000 or later the plugin calls
  `CreateSyntheticPointerDevice2` to send sub-pixel (HIMETRIC) positions, and it has **no fallback**
  if that call fails.
  - Microsoft added `CreateSyntheticPointerDevice2` for Windows 11 24H2 (build 26100) and later.
  - It first appears in Windows SDK 10.0.26100.8876 (July 2026). It reached users through a 2026
    monthly update; the exact KB is not confirmed.
  - In practice: Windows 11 24H2 or later, **with recent updates**.
  - Below build 22000 (Windows 10) the plugin calls the older `CreateSyntheticPointerDevice` instead,
    with whole-pixel positions. That works from Windows 10 version 1809.
- **Side effect:** while the pen is in use, Windows shows its pen hover cursor (a small, fuzzy diamond)
  instead of the mouse arrow. This is normal Windows behaviour.

## Decisions

1. **Automatic by default.** OTA picks Windows Pen Pointer when the PC supports it, otherwise
   VMulti + Windows Ink.
2. **Detect the feature, not the version.** "Supports Pen Pointer" means `user32.dll` exports the call
   the plugin makes on this build: `CreateSyntheticPointerDevice2` from build 22000, and
   `CreateSyntheticPointerDevice` below it. The build picks which export counts, and is otherwise
   for display and diagnostics.
3. **Existing VMulti setups are not switched silently.** A PC that supports Pen Pointer but has tablets
   on Windows Ink gets a **Recommendation** with a one-click **Fix** that switches them. After that, a
   second Recommendation offers to remove VMulti.
   - Why not switch silently: switching changes what pen buttons do. Mouse-click and scroll bindings
     would stop working.
4. **Advanced override.** A setting lets the user force VMulti + Windows Ink even on a PC that
   supports Pen Pointer. The values are **Automatic** (default), **Windows Pen Pointer**, and
   **VMulti + Windows Ink**.
5. **Relative mode under Pen Pointer** uses OTD's native `RelativeMode`. It behaves like a mouse, with
   no pressure or tilt, and the tablet page says so. Users who need pressure in relative mode can use
   the override from decision 4 and go back to Windows Ink Relative.
6. **Bundle both stacks.** The Pen Pointer plugin is bundled for offline install, like Windows Ink.
   The Windows Ink plugin and the VMulti driver stay bundled for the fallback.
7. **New health codes, not reused ones.** Health codes are documented as stable machine-readable
   identifiers, so existing codes keep their meaning and Pen Pointer gets its own.
8. **Ship in phases.** Each phase is a separately testable PR (see [Rollout](#rollout)).

## Design

### 1. The pen output method (foundation)

Today "is this tablet on the pen stack?" is answered by `path.Contains("WinInk")`, copied in about
eight places:

- `ProfileInspector`
- `SetupActions`
- `BindingSafety`
- `PenBehaviorRestore`
- `TabletDetailViewModel` (×2)
- `AppSession` (×2)

The Windows Ink Absolute path is also defined three times. Replace all of this with one domain type.
`OpenTabletArtist/Domain` is the natural home; the collector needs the same answer, so the
path-classification part must live somewhere `OtdHealth.Collector` can reach, for example `OtdHealth`.

```csharp
public enum PenOutputBackend { PenPointer, VMultiWindowsInk }

public static class PenOutput
{
    public const string PenPointerModePath   = "VoiDPlugins.OutputMode.WindowsPenPointerOutputMode";
    public const string WinInkAbsoluteModePath = "VoiDPlugins.OutputMode.WinInkAbsoluteMode";
    public const string WinInkRelativeModePath = "VoiDPlugins.OutputMode.WinInkRelativeMode";

    public static PenOutputBackend? BackendOf(string? outputModePath);  // null = not a pen-output mode
    public static bool IsPenOutput(string? outputModePath) => BackendOf(outputModePath) != null;
    public static string AbsoluteModePath(PenOutputBackend backend);
    public static string? RelativeModePath(PenOutputBackend backend);   // null for PenPointer
    public static string PluginName(PenOutputBackend backend);          // "Windows Pen Pointer" / "Windows Ink"
    public static string PluginFolder(PenOutputBackend backend);        // folder under the daemon's plugin dir
    public static string BundleFolder(PenOutputBackend backend);        // BundledPlugins/<folder>
}
```

**Choosing the method.** This is a pure function, `PenOutputChoice.Resolve(override, penPointerSupported)`:

| Override | Pen Pointer supported? | Result |
| --- | --- | --- |
| Pen Pointer or VMulti + Windows Ink | (any) | The override |
| Automatic | Yes | `PenPointer` |
| Automatic | No | `VMultiWindowsInk` |
| Automatic | Unknown (probe failed) | `VMultiWindowsInk`. This is conservative: it never switches a tablet to a mode that may not work. |

The override is stored in OTA's own settings (`AppSettings`), not in OTD's settings.

**Behaviour change while refactoring.** `IsPenOutput` is true for both methods. Callers that really
mean "Windows Ink specifically" (the `WindowsInkButtonHandler` binding checks) use `BackendOf`.

**As implemented in phase 1:**

- `PenOutput`, `PenOutputBackend`, `PenOutputPreference` and `PenOutputChoice` live in
  `OtdHealth/PenOutput.cs`, so the collector and the app share them.
- The capability probe is `OtdHealth.Collector/WindowsPointerCapability.cs` (`HostProbes.PointerCapability()`).
- The override is stored by `Services/PenOutputSettings.cs` under the `PenOutputPreference` key. It has
  no UI yet.

How each call site was moved:

| Call site | Now uses | Why |
| --- | --- | --- |
| `ProfileInspector` (health) | `IsWindowsInk` | Keeps the health result exactly as before; phase 2 redoes it |
| `AppSession.HasWindowsInk` | `IsWindowsInk` | It reports the Windows Ink plugin specifically |
| `BindingSafety.IsWindowsInkOutput` | `IsWindowsInk` | Pen Pointer button behaviour is assessed separately in phase 4 |
| `SetupActions` | `IsPenOutput` | The list of tablets to switch skips tablets already on either pen mode |
| `PenBehaviorRestore` | `IsPenOutput` | Leaves a tablet already on either pen mode alone |
| `TabletDetailViewModel` (pen-mode test, opt-out) | `IsPenOutput` | Same reason |
| `TabletDetailViewModel` (direction) | `IsAbsoluteMode` / `IsRelativeMode` | They know Pen Pointer is absolute |

The only visible effect: a tablet that someone set to Windows Pen Pointer in OTD's own UI is now
treated as a pen mode. It is no longer offered "Fix to Windows Ink", no longer switched back by
auto-setup or the pen-behaviour restore, and it is shown as absolute.

### 2. Detecting Pen Pointer support (new host probe)

Add the probe to `OtdHealth.Collector/HostProbes` (Windows only):

```csharp
public sealed record WindowsPointerCapability(
    bool? SyntheticPointerDevice2,   // user32 exports CreateSyntheticPointerDevice2
    string? DisplayVersion,          // e.g. "26H2", from HKLM\...\Windows NT\CurrentVersion
    int? Build, int? Ubr);           // CurrentBuild, UBR
```

- Use `GetModuleHandle("user32.dll")` + `GetProcAddress`. Nothing is created, and no elevation is needed.
- If anything fails, the result is `null` (unknown), never `false`.
- The `HealthCollector` probe is `ProbeId.PenPointerCapability`, Windows only, and does not depend on
  the daemon.

**Risk: export present, call fails.** On a partly updated PC the export could exist while the call
still fails. The plugin has no fallback: the pen just does not move, and the daemon log shows a
`WinPenPointer` error. To cover this:

- Add a daemon-log check: when the active method is Pen Pointer and the log has a `WinPenPointer` or
  `CreateSyntheticPointerDevice2` error, raise `penpointer.failed`.
- Its **Fix** sets the override to VMulti + Windows Ink, then opens the VMulti page.
- Model it on `DriverConflictMonitor`. It already watches the daemon log through `IDaemonLogSource`: it
  seeds from the buffered log on connect, then follows new entries. A `PenPointerFailureMonitor` works
  the same way and feeds a flag into the health inputs.

### 3. Health model

**Snapshot additions** (`OtdHealth/HealthSnapshot.cs`, mirrored in `Domain/Health/Health.cs`):

| Field | Type | Meaning |
| --- | --- | --- |
| `PenPointerSupported` | `bool?` | From the probe in section 2 |
| `PenOutputBackend` | `PenOutputBackend?` | The resolved method from section 1. Null off Windows. |
| `PenPointerInstalled` | `bool?` | The Pen Pointer plugin folder exists with valid metadata |
| `PenPointerVersionMismatch` | `bool` | The installed plugin's version does not match OTD |
| `WindowsDisplayVersion`, `WindowsBuild` | `string?`, `string?` | Used in card text only |

Per tablet, `OutputModeIsWinInk` becomes `OutputBackend` (`PenOutputBackend?`; null means not a pen
mode). `TabletHealthSnapshot` keeps `OutputModeIsWinInk` as a computed property for one release, so
consumers do not break.

**Evaluator** (`OtdHealth/HealthEvaluator.cs`), on Windows only:

| Code | Fires when | Severity | Fix / Review |
| --- | --- | --- | --- |
| `penpointer.notInstalled` (new) | Method is PenPointer and the plugin is missing | Broken | Fix: install the plugin (Advanced → Plugins) |
| `penpointer.versionMismatch` (new) | Method is PenPointer and the plugin version does not match OTD | Misconfigured | Fix: update the plugin |
| `penpointer.failed` (new) | Method is PenPointer and the daemon log shows the pointer device failing | Broken | Fix: switch to VMulti + Windows Ink |
| `winink.notInstalled`, `winink.versionMismatch` (existing) | **Only** when the method is VMultiWindowsInk | unchanged | unchanged |
| `vmulti.notInstalled` (existing) | **Only** when the method is VMultiWindowsInk | Broken | unchanged |
| `tablet.notWinInk` (existing) | Method is VMultiWindowsInk and the tablet is not on Windows Ink | Misconfigured | unchanged |
| `tablet.notPenPointer` (new) | Method is PenPointer, the tablet is on no pen mode, and has not opted out | Misconfigured | Fix: set the tablet to Pen Pointer. Review: Pen Behavior. |
| `tablet.legacyInk` (new) | Method is PenPointer and the tablet is on Windows Ink | Recommendation | Fix: switch the tablet to Pen Pointer |
| `vmulti.notNeeded` (new) | Method is PenPointer, no tablet is on Windows Ink, and VMulti is installed | Recommendation | Review: Advanced → Drivers → VMulti (uninstall) |
| `windows.penPointerUnsupported` (new) | Automatic choice and the PC does not support Pen Pointer | Info | Text: "Windows 11 version 24H2 or later, with recent updates, does not need VMulti." No Fix. |

Rules:

- Existing ordering still applies: a missing plugin suppresses that plugin's per-tablet checks.
- `tablet.winInkOff` (the opt-out note) applies to both methods. Its wording becomes method-neutral.
- On a forced VMulti override, neither `windows.penPointerUnsupported` nor `vmulti.notNeeded` fires.
  The user chose it.

**Collector:**

- `FileProbes` gets a parallel `ReadPenPointer`. Generalise it to `ReadPlugin(folder)`.
- `HealthSources` gets an `InkObservation`-style record for Pen Pointer, plus the capability seam.
- `HealthAnalysisReport`: the VMulti and Windows Ink probes can be "not applicable" on PCs that use
  Pen Pointer. The VMulti probe still runs there, because it feeds `vmulti.notNeeded`.
- `ProfileInspector` uses `PenOutput.BackendOf`.

**App side:**

- `HealthIssuePresenter` gets cards for the new codes, without plugin jargon (#495).
- `RemediationArea` gains `PenPointer`.
- `HealthPageViewModel.Dispatch` routes the new Fix actions.
- `DeveloperSettings` and `DeveloperView` get Force flags for the new codes, and a "Force Pen Pointer
  unsupported" flag, so every branch can be shown without special hardware.

**As implemented in phase 2:**

- The snapshot carries the inputs, not the result: `PenOutputPreference` and `PenPointerSupported`. The
  evaluator resolves `HealthSnapshot.PenOutput` itself, with the same `PenOutputChoice`. An older saved
  report, which has neither field, resolves to VMulti + Windows Ink and evaluates exactly as before.
- Per tablet, `OutputModeIsWinInk` is kept as it was, and `OutputModeIsPenPointer` is added after `Id`.
  Positional callers are unaffected.
- **Collector:**
  - New probes `PenPointerCapability` (Windows only) and `PenPointer` (Windows only, needs the daemon).
  - `FileProbes.ReadPlugin` and `FileProbes.Plugin` are generalised by folder.
  - `HealthPolicy.PenOutputPreference` carries the user's choice.
- **App:**
  - `Services/PenOutputMethod` reads the capability once per session and resolves the method for actions.
    The health adapter feeds the collector from the same cached reading, so a Fix and the check cannot
    disagree.
- **`penpointer.failed`:** `Services/PenPointerFailureMonitor` uses `OtdHealth.Collector/PenPointerFailureParser`.
  - It counts only device-creation failures: a missing `CreateSyntheticPointerDevice*` export, or
    "Failed to create handle." thrown from `VoiDPlugins.Library.PenPointer`.
  - It does not count "Input injection failed". Windows refuses injection into some windows (elevated
    ones, for example) while the device is fine, so counting it would raise false alarms.
- **Fix actions:**
  - `RestorePenBehavior` passes `PenOutputMethod.Current` to `PenBehaviorRestore.ToRecommended`.
    - A tablet on no pen mode goes to the method's absolute mode.
    - A tablet on Windows Ink is left alone, so there is no silent switch.
    - A tablet on Pen Pointer under VMulti is switched to Windows Ink.
  - `SwitchTabletToPenPointer` changes only the output mode (`AppSession.SwitchTabletToPenOutputAsync`).
  - `UseVMultiInstead` stores the VMulti + Windows Ink preference and opens the VMulti page.
  - The `PenPointer` area opens the Plugins page. Its Pen Pointer card arrives in phase 3.
- **Developer flags:**
  - "Pretend this PC supports / can't run Windows Pen Pointer".
  - Plugin not installed, plugin may be incompatible, couldn't start.
  - VMulti no longer needed.
  - Tablet: can switch to Windows Pen Pointer.

  All are display-only: they never change which method a Fix uses.

### 4. Plugin install and bundling

- `WindowsInkPluginService` becomes `PenOutputPluginService(PenOutputBackend)`. The name and folder come
  from `PenOutput`. `WinInkUpdateState` is already generic apart from the name.
- `WindowsInkBundledInstaller` becomes `BundledPluginInstaller(PenOutputBackend)`, with bundle folders
  `BundledPlugins/WindowsInk` and `BundledPlugins/WindowsPenPointer`.
- `PluginInventory`: recognise the `Windows Pen Pointer` folder and DLL.
- `BundleVerification` (`--verify-bundle`): require both plugin bundles, and check each `metadata.json`
  against the bundled OTD.
  - The VMulti failure text changes from "Windows Ink would have no virtual device…" to "older Windows
    versions would have…".
- `release.yml`: generalise the "Bundle the Windows Ink plugin" step into a loop over
  `WindowsInk.json` and `WindowsPenPointer.json`, at the same pinned `PLUGIN_REPO_REF`.
  - Bump the pin to a Plugin-Repository commit that has `0.6.8.0/Kuuuube/VoiDPlugins/WindowsPenPointer.json`.
  - Add both to the required-files list.
- `NOTICE`: record the exact upstream release of the bundled Pen Pointer binary (GPL §6 provenance,
  as for Windows Ink in #319).

### 5. Automatic setup

`WindowsInkAutoSetup` becomes `PenOutputAutoSetup`. The trigger, the ownership gates and the bounded
retries are unchanged.

```
backend = resolved method (section 1)
EnsurePluginInstalled(backend)            // online first, then bundled (unchanged logic)
if backend == VMultiWindowsInk and VMulti not functional: stop    // today's gate
SetDetectedTabletsToPenOutput(backend, filter: not opted out
                                       and not (backend == PenPointer and tablet is on Windows Ink))
```

- The second filter clause is decision 3. Auto-setup brings tablets with **no** pen mode onto
  Pen Pointer, but leaves tablets already on Windows Ink alone. Those get the `tablet.legacyInk`
  Recommendation.
- `SetupActions.SetDetectedTabletsToWindowsInkAsync` becomes `SetDetectedTabletsToPenOutputAsync(backend, filter)`.
- `WinInkAutoOptOut` keeps its storage. Its meaning widens to "opted out of the pen output mode". The
  type is renamed in code, but the settings key stays, so existing opt-outs survive.
- `PenBehaviorRestore.ToRecommended` takes the backend, so it restores to the right mode.

**As implemented in phase 3:**

- **Plugin service and installer:** `PenOutputPluginService(backend)` and `BundledPluginInstaller(backend)`.
  The parameterless constructors and the static helpers' defaults mean Windows Ink, so the Windows Ink
  page is unchanged.
- **Release bundle:**
  - `PLUGIN_REPO_REF` is now `a8eaf6f1` (2026-11-27), the commit that added Windows Pen Pointer 0.5.6 for
    OTD 0.6.8.
  - The same bump moves the bundled Windows Ink plugin from 0.5.2 (built for OTD 0.6.6) to 0.5.5 (built
    for OTD 0.6.8).
  - Both are picked and checked by one loop in `release.yml`. It was run locally against that revision:
    both archives matched their manifest digests.
  - A test checks that the folder names in `release.yml` match `PenOutput.BundleFolder`.
- **`NOTICE`** records the upstream release tag, commit and archive digest of both bundled plugins.
- **`BundleVerification`** checks both plugins with one helper.
- **`SetupActions`:**
  - `DetectedTabletsToSwitch(target, replaceOtherPenOutput)` and
    `SetDetectedTabletsToPenOutputAsync(target, include, replaceOtherPenOutput)`.
  - A tablet on no pen mode is always a candidate.
  - A tablet on the other pen method is a candidate only with `replaceOtherPenOutput`.
- **`PenOutputAutoSetup`:**
  - It is Windows only. The old auto-setup also ran elsewhere and could install the Windows Ink plugin
    on Linux and macOS, where it can do nothing.
  - The decision is the pure `PenOutputAutoSetup.Plan`:
    - Pen Pointer switches unless the plugin failed to start this session. It never replaces Windows Ink
      (decision 3).
    - VMulti waits for a functional VMulti. It replaces Pen Pointer only when the user chose VMulti
      explicitly, or Windows reports that it can't run Pen Pointer. An unknown capability doesn't count.
  - Install retries are counted per method, so "Use VMulti" after a failure gets its own attempts.
- **Tablet page:** the Fix button uses the method's absolute mode.
- **Not renamed:** `WinInkAutoOptOut` keeps its name and settings key. Its meaning is now "opted out of
  pen output".
- **Left for phase 4:**
  - The tablet page's Absolute/Relative and "Don't use Windows Ink" controls still pick Windows Ink modes.
  - The Plugins page has no Pen Pointer card yet.
  - Pen-button bindings that use the Windows Ink plugin's own handler (`WindowsInkButtonHandler`) are
    not converted when a tablet moves to Pen Pointer. The binding-hazard pass should flag them.

### 6. UI

- **Advanced → Plugins:**
  - The card for the active method's plugin: install, update and version (today's Windows Ink card,
    with a backend parameter).
  - A small "Pen input method" row: the resolved method, why it was chosen ("This PC supports Windows
    Pen Pointer" or "Your Windows version needs VMulti"), and the override picker from decision 4.
  - The other method's card is still reachable, collapsed. Users can uninstall a plugin they no longer
    use.
- **Advanced → Drivers → VMulti:**
  - On Pen Pointer PCs, the subtitle "Required for pressure & tilt" becomes "Not needed on this PC".
    The Uninstall action stays.
  - The "Pairs with the Windows Ink plugin" text is shown only for the VMulti method.
- **Tablet page:**
  - `ModePath(absolute, disablePenOutput)` takes the backend:
    - Absolute → that method's absolute mode.
    - Relative → Windows Ink Relative for VMulti, native `RelativeMode` for Pen Pointer.
  - In relative mode under Pen Pointer, show "Pressure and tilt are not available in relative mode on
    this PC."
  - The Fix button ("Output mode needs to use Windows Ink…") uses method-neutral wording and targets
    the resolved method's absolute mode.
- **Pen buttons** (`BindingSafety`, `PenButtonBinding`, `PenSwitchBinding`, the button cards):

  | Binding | Under Pen Pointer |
  | --- | --- |
  | Mouse click, scroll | New hazard: "doesn't work in this pen mode". |
  | `WindowsInkButtonHandler` | Existing hazard: "uses a Windows Ink action, but this tablet isn't in Windows Ink mode". It now also fires under Pen Pointer. |
  | Default / Adaptive (barrel buttons) | Works. The "Barrel Switch" one-click fix for a right-click binding maps to Adaptive Binding under Pen Pointer. |

  - The "These buttons do the same thing in Windows Ink mode" hint must be re-verified under
    Pen Pointer on hardware before it is kept for that method.
- **Copy:**
  - Change "Windows Ink" to "pen mode" or name the method, wherever the text is not specifically about
    the Windows Ink plugin. Places: `DialogService`, `WindowsInkView`, `PenDetailView`,
    `PenButtonCard`, `BindingEditorDialog`, developer labels.
  - Optional: a one-time info note about the fuzzy-diamond hover cursor, linking to the user docs.

**As implemented in phase 4:**

- **Plugins page:**
  - `WindowsInkViewModel` / `WindowsInkView` became `PenPluginViewModel(backend)` / `PenPluginView`, one
    card per plugin.
  - The new `PenOutputMethodViewModel` holds:
    - the "pen input method" row: the method, the reason from `Domain/PenOutputMethodDescription`, and a
      warning when Pen Pointer is forced on a PC that can't run it;
    - the override picker;
    - the in-use plugin's card, and the other one in an `Expander`.
  - "In use" now means any profile is on one of the plugin's modes, not only the first profile.
  - Changing the method runs auto-setup straight away (`PenOutputAutoSetup` listens to
    `PenOutputSettings.Changed`), so the new method's plugin is installed without waiting for a reload.
- **VMulti page:** on Pen Pointer PCs it says "Not needed on this PC…", and the "Pairs with the Windows
  Ink plugin" line is hidden.
- **Tablet page:**
  - `ModePath(absolute, disable, backend)`. The backend is the tablet's own current pen method if it has
    one, otherwise the PC's. So a tablet on Windows Ink stays on Windows Ink when its direction changes.
  - Pen Pointer has no relative mode, so in Mouse-like movement the Windows Pen Pointer choice is dimmed and
    the page says "Windows Pen Pointer is off because it works with Normal movement only". The Features list
    says the same from the other side: "Mouse-like movement: No (needs Windows Ink)" while on Pen Pointer.
    Going back to absolute restores Pen Pointer, even though the relative mode read as "presses like a
    mouse".
  - The Fix line names the mode it uses: "Pressure and tilt need the … output mode".
- **Pen buttons:**
  - New hazards `MouseClickUnderPenPointer` and `ScrollUnderPenPointer`. OTD drops these bindings under
    an output without `IMouseButtonHandler` / `IMouseScrollHandler`, so the button does nothing.
  - The Windows Ink plugin's own binding is flagged under Pen Pointer too.
  - Under both pen modes, the Default action reads as "Barrel Switch" and the editor hides Mouse and
    Scroll.
  - Both methods get the right-click → Barrel Switch fix.
  - The "same thing" hint names the mode. The source shows Pen Pointer maps all three barrel actions to
    one barrel flag, as Windows Ink does. It is still to be confirmed on hardware.
- **Copy:** method-neutral wording where the text is not about the Windows Ink plugin:
  - the calibration dialog;
  - the health pen-behaviour link, now "Pen mode is off";
  - the shared-barrel tooltip;
  - the binding editor;
  - the developer page's "break the pen" action.

  Text about the Windows Ink plugin itself is unchanged: its health cards, the "Windows Ink (legacy)"
  binding labels, and the VMulti cards.
- **Known limitation:** a tablet in relative mode on a Pen Pointer PC is opted out of pen output, as a
  "presses like a mouse" tablet is. Health therefore shows its "pen isn't set up for drawing"
  recommendation, and that card's Fix switches it back to absolute.
- **Not done:** the optional hover-cursor note.

### 7. Docs and tests

**Docs:**

- `docs/dev/ARCHITECTURE.md`, VMulti section: VMulti is the fallback, not "required".
- `317-remediation-model.md`: the code table and the prerequisites section.
- `health-library.md`, `health-collection.md`: the new probe and codes.
- The user docs: pressure-setup pages.
- This design doc: update its Status as phases land.

**As implemented in phase 5:**

- **This repository:**
  - `docs/dev/ARCHITECTURE.md` has a new section, "Pen output on Windows". The VMulti section now calls
    VMulti the fallback.
  - `317-remediation-model.md` lists the new codes, and its prerequisites now depend on the method.
  - `health-library.md` has a new "Pen output method" section.
  - `health-collection.md` covers the two new probes and the preference policy.
  - `THIRD_PARTY_NOTICES.md` covers both bundled plugins.
  - `BUILDING.md` is updated, and `DEVICE-MATRIX.md` covers both methods and the move from VMulti.
- **User docs** (TheSevenPens/OpenTabletArtistDocs, branch `claude/peaceful-bohr-z8d0ns`, not merged):
  - the install steps, and the About page's prerequisites;
  - the Plugins tab (the method, the picker, the plugin cards, moving from VMulti);
  - the Drivers tab, "Not needed on this PC";
  - pen basics (relative mode), and pen buttons (mouse-click and scroll warnings);
  - uninstall.

  Merge it when the release that carries this work ships: GitBook publishes from the default branch.
- **Release notes:** none written yet. `docs/release-notes/` takes one file per tag, written at release
  time.

**Unit tests:**

- `PenOutput.BackendOf` and `IsPenOutput` over every known path, including the
  `WindowsInkAbsoluteMode` path the UI tests use by mistake today (it is not a real path).
- `PenOutputChoice.Resolve`: every row of the table in section 1.
- Capability probe parsing: export present, export missing, registry missing → unknown.
- Evaluator: every row of the table in section 3, plus suppression rules and the forced-override cases.
- Auto-setup: the method choice and the filters. There are no tests for `WindowsInkAutoSetup` today,
  so add a seam.
- `BindingSafety` under both methods.
- `BundleVerification` with and without the Pen Pointer bundle.

**Hardware:**

- VANNES (Windows 11 26H2, build 26300.10075, no VMulti): clean install, auto-setup, pressure, tilt,
  buttons, relative-mode messaging.
- An older Windows (Windows 11 23H2 or Windows 10, real or VM): fallback to VMulti, and
  `windows.penPointerUnsupported`.
- Migration: a PC with VMulti + Windows Ink already set up. Expect the `tablet.legacyInk` Fix, then
  `vmulti.notNeeded`.

## Rollout

| Phase | PR | Contents | Behaviour change for users |
| --- | --- | --- | --- |
| 1 | Foundation | `PenOutput`, `PenOutputChoice`, the capability probe, the override setting (stored, no UI). All `Contains("WinInk")` call sites moved to `PenOutput`. Tests. | None. Automatic still resolves, but nothing acts on Pen Pointer yet. |
| 2 | Health | Snapshot fields, evaluator branches, new codes and cards, collector probes, developer flags, the `penpointer.failed` log check. | Health cards are correct on Pen Pointer PCs (no false "VMulti missing"). |
| 3 | Install and auto-setup | Generalised plugin service and bundled installer, `release.yml` bundling, `BundleVerification`, `NOTICE`, `PenOutputAutoSetup`. | **New installs on supported PCs use Pen Pointer.** |
| 4 | UI and copy | Plugins page method row and override picker, VMulti page wording, tablet page mode, Fix and relative note, binding hazards, copy pass. | Users can see and change the method. |
| 5 | Docs | Architecture, remediation model, health docs, user docs. | None. |

Phase 3 is the switch-over. Phase 1 is safe to ship on its own.

Phase 2 could not be released without phase 3. On a PC that supports Pen Pointer, phase 2 expects the
Pen Pointer plugin, and only phase 3 installs it. With phase 3 in place, phases 1 to 3 can ship together.
Phase 4 is still wanted before release, so that users can see and change the method.

## Risks

- **Export present but the call fails** on a partly updated PC. Mitigation: `penpointer.failed` from
  the daemon log, and a one-click Fix to the override (section 2).
- **Plugin and OTD version coupling.** Pen Pointer 0.5.6 targets OTD 0.6.8.0. A future OTD bump needs a
  matching plugin manifest. Same mitigation as Windows Ink (#319): coordinate with the plugin author,
  and `BundleVerification` fails the release if the bundle does not match.
- **Pen button expectations.** Users with mouse-click bindings lose them if they switch. Mitigation:
  no silent switch (decision 3), and binding hazards shown on the button cards.
- **0–1024 pressure range.** Not a practical limit for drawing. The tablet page's Features list shows
  the range each method sends ("Pressure range: 0 to 1024", or "0 to 8191" on Windows Ink, both read from
  the plugins), because people don't always know what range to expect. It is stated as a fact, without
  calling it a limitation.

## Open questions

1. **Exact log text:** confirm the exact `WinPenPointer` log text from a real failure. It could come
   from an older Windows build, or be forced by a developer flag that skips the export check.
2. **Windows on ARM:** the plugin's `SupportedPlatform` is Windows, and OTA's Windows on ARM status is
   separate. Confirm before claiming support.
3. **Should `vmulti.notNeeded` link straight to the VMulti uninstall action, or to the page?** The
   page is the default here, because uninstall needs elevation and may restart the PC.
