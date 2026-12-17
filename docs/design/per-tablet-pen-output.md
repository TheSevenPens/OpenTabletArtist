# Per-tablet pen output

Status: implemented, 2026-12-11 (steps 1–6 below). Supersedes decisions 1, 3 and 4 of
[windows-pen-pointer.md](windows-pen-pointer.md). Windows only.

## The change in one paragraph

Today the pen output method (Windows Ink + VMulti, or Windows Pen Pointer) is one choice for the whole PC,
made on Advanced › Output, and tablets follow it. That model shows contradictions: the Output tab says
"Windows Pen Pointer" while Health says a tablet "can switch to Windows Pen Pointer", because the PC choice
never moves a tablet that is already on Windows Ink. The new model drops the PC-wide choice. Both methods
are always made ready, each tablet picks its own, and Advanced › Output only reports whether each method is
ready.

## Decisions

1. **Both stacks, always.** On Windows, OTA installs and updates both plugins (Windows Ink and Windows Pen
   Pointer) and always recommends the VMulti driver.
2. **The method is per tablet.** The tablet page's About tab gets an **Output** section: Windows Ink (VMulti)
   or Windows Pen Pointer.
3. **Windows Ink is the default.** A tablet with no pen mode yet is put on Windows Ink. It is the method we
   have the most experience with.
4. **Nothing moves a tablet between methods except the user.** Auto-setup only brings tablets with no pen
   mode onto the default.
5. **Advanced › Output is a status page.** No picker: it shows whether each method is ready, and keeps the
   install / update / remove controls for each plugin.

## What changes, area by area

### Settings

- `PenOutputPreference` (Automatic / Windows Pen Pointer / VMulti + Windows Ink) and `PenOutputSettings` are
  retired. The stored `PenOutputPreference` key is ignored and removed on first run.
- `PenOutputMethod.Current` goes. Its callers ask the tablet instead (below). `PenOutputMethod.Capability`
  and `PenPointerSupported` stay: they describe the PC, not a choice.
- **Per-tablet method: read from the output mode** (decided, question A). No new setting: the tablet's
  method is the one its output mode path belongs to (`PenOutput.BackendOf`). A tablet on a non-pen mode
  (Pressing set to mouse, or opted out) has no method, and the default, Windows Ink, applies when pen mode
  is turned back on. So a Pen Pointer tablet set to mouse and back returns on Windows Ink; the About ›
  Output section shows the choice again for the user to change.

### Tablet page › About › Output

- Two options: **Windows Ink (VMulti)** and **Windows Pen Pointer**, each with a one-line status (ready,
  or what is missing, linking to Advanced › Output or Drivers).
- Windows Pen Pointer is disabled, with the reason, when this Windows can't run it.
- Switching keeps the tablet's direction: absolute stays absolute. Relative under Pen Pointer is OTD's plain
  relative mode (mouse-like, no pressure), and the section says so.
- Switching to Pen Pointer warns when a pen button is set to a mouse click or scroll (`BindingSafety`
  already knows which).
- The Pen page's Movement and Pressing choices, and its "Fix" for a tablet on no pen mode, use the tablet's
  method instead of the PC's (`TabletDetailViewModel.TabletBackend`, `RelativeWithoutPen`,
  `OutputModeFixText`, `FixOutputMode`).

### Advanced › Output

- Replaces the picker with two status blocks:
  - **Windows Pen Pointer:** this Windows supports it; plugin installed and compatible; the pen device
    started (no `penpointer.failed`).
  - **Windows Ink (VMulti):** plugin installed and compatible; VMulti driver installed and working.
- Each block lists the connected tablets using that method.
- Both plugin cards stay below, open, with their existing install / update / remove buttons. The
  "not in use" collapsing goes.

### Auto-setup (`PenOutputAutoSetup`)

- Installs both plugins, with the existing bounded retries, online first then bundled.
- Tablets with no pen mode and not opted out go onto Windows Ink once VMulti is functional (today's gate).
- Never moves a tablet from one method to the other. `SetupPlan.ReplaceOtherPenOutput` goes.

### Health (`OtdHealth`)

The PC-level checks stop depending on a chosen method; the tablet-level checks judge each tablet against
its own method.

| Code | Today | New |
|---|---|---|
| `winink.notInstalled`, `winink.versionMismatch` | only when the PC method is Windows Ink | always. Broken if a tablet uses Windows Ink, otherwise Recommendation |
| `vmulti.notInstalled` | only when the PC method is Windows Ink | always. Broken if a tablet uses Windows Ink, otherwise **Misconfigured** (question B) |
| `penpointer.notInstalled`, `penpointer.versionMismatch` | only when the PC method is Pen Pointer | always, where Windows supports it. Broken if a tablet uses it, otherwise Recommendation |
| `penpointer.failed` | when the PC method is Pen Pointer | when a tablet uses Pen Pointer |
| `windows.penPointerUnsupported` | Information, under Automatic | Information, once, so the Output page can explain the disabled option |
| `vmulti.notNeeded` | offers to remove VMulti | **retired** (VMulti is always recommended) |
| `tablet.legacyInk` | "can switch to Windows Pen Pointer" | **retired** (Windows Ink is a valid choice) |
| `tablet.notWinInk`, `tablet.notPenPointer` | tablet on no pen mode, judged by the PC method | **retired**, replaced by `tablet.noPenMode` (question C) |
| new: `tablet.noPenMode` | | tablet on no pen mode, so no pressure or tilt, and not deliberately opted out (that stays `tablet.winInkOff`). Misconfigured; Fix puts it on Windows Ink, Review opens About › Output |
| new: `tablet.penPointerUnavailable` | | tablet set to Pen Pointer on a Windows that can't run it. Broken; Fix moves it to Windows Ink |

- `HealthSnapshot.PenOutputPreference` and `PenOutput` are removed; `TabletHealthSnapshot` carries the
  tablet's method. This is a public change to the `OtdHealth` library, so `OtdHealth.Collector`
  (`HealthAnalysisReport`, `HealthCollector`) and `tools/OtdHealthCheck` change with it.
- Remediations: `UseVMultiInstead` and `SwitchTabletToPenPointer` are retired. Review links for tablet
  findings open About › Output.
- Developer toggles for retired findings go (`ForceTabletLegacyInk`, `ForceVMultiNotNeeded`); a toggle for
  `tablet.penPointerUnavailable` is added.

### Other pages

- VMulti card: drop "Not needed on this PC". It reads the same on every PC.
- Drivers and plugin cards: their cross-links stay ("Pairs with the Windows Ink plugin, on Advanced → Plugins"). The read-only status later
  moved from its own Output tab into the right column of Advanced → Plugins. It is now on each plugin's card under
  Driver → plugins, with the VMulti driver on a tab of its own, Driver → vmulti.

### What existing users see

- Each tablet keeps the method it is on now. Nothing is switched on upgrade.
- The PC-wide choice disappears from Advanced › Output.
- A PC without VMulti that only uses Pen Pointer gets a VMulti Recommendation. That is new, and intended.

## Questions settled during review

- **A. Where the tablet's method is stored.** Decided 2026-12-11: read from the output mode, no new
  setting (see Settings above).
- **B. Severity of a missing stack nobody uses.** Decided 2026-12-11:
  - **VMulti missing: Misconfigured on every Windows PC**, even when no tablet uses Windows Ink. A grey
    "SUGGESTION" card reads as optional, and VMulti must not look optional: Windows Ink + VMulti is the
    proven method, Windows Pen Pointer is new and not broadly deployed, and VMulti is the safe fallback.
    The orange card and the badge make it visible from every page. The copy says so plainly, along the
    lines of: "Install the VMulti driver. It's the proven way OpenTabletDriver delivers pressure and tilt,
    and the safe fallback if Windows Pen Pointer doesn't work on this PC." The card keeps its Install
    button. Still Broken when a tablet uses Windows Ink.
  - **A plugin missing that no tablet uses: Recommendation.** Auto-setup installs both plugins, so this is
    a transient or failed install, not something the user must act on.
  - **Not now: forcing the install** (a startup dialog, or holding back pressure until VMulti is
    installed). Revisit only if the orange card proves not to be enough.
- **C. Codes for "tablet on no pen mode".** Decided 2026-12-11: a new code, `tablet.noPenMode`. Both
  `tablet.notWinInk` and `tablet.notPenPointer` are retired rather than widened, because codes keep their
  meaning and reports from older versions must not be misread.

All three questions are settled.

## Order of work

Each step builds and passes tests on its own.

1. Drop the uncommitted confirm-and-move prompt on Advanced › Output (superseded by this design).
2. About › Output section, and the Pen page using the tablet's method. Works alongside the current picker.
3. Auto-setup: install both plugins; default new tablets to Windows Ink; never move between methods.
4. Health: the table above, the library change, collector, CLI, dev toggles, presenter, tests.
5. Advanced › Output status page; retire `PenOutputPreference`, `PenOutputMethod.Current` and the picker.
6. Docs: mark the superseded decisions in windows-pen-pointer.md; update health-library.md's code table
   and ARCHITECTURE.md.
