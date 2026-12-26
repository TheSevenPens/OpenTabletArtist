# Architecture

## System Diagram

```
┌─────────────────────┐                    ┌─────────────────────┐
│  Avalonia App (.NET 10)│     Named Pipe     │   OTD Daemon        │
│  OpenTabletArtist   │◄───────────────────►│ (OpenTabletDriver   │
│                     │    StreamJsonRpc    │  .Daemon.exe)       │
└─────────────────────┘                    └─────────────────────┘
         ▲                                          │
         │                                          │
    Desktop UI                                   USB/HID
   (user sees)                              (tablet hardware)
```

**Previous architecture:** The project originally used a Svelte 5 web frontend + .NET bridge process. This was replaced with a WPF app, then converted to Avalonia UI for cross-platform potential. The app connects directly to the OTD daemon, eliminating the bridge. The bridge and frontend have been removed.

## Components

### Avalonia App (`OpenTabletArtist/`)

**Role:** Single-process desktop application. Renders all UI, manages state, and communicates directly with the OTD daemon via named pipe.

**Technology:** .NET 10 Avalonia UI with CommunityToolkit.Mvvm (MVVM pattern).

**UX & navigation terminology:** the canonical vocabulary for the app's navigation and page structure —
three flat levels, *page menu → tab menu → subtabs*, plus *switcher*, *section* and *entity* — is defined
in [docs/design/ux-terminology.md](../design/ux-terminology.md). Use those terms in code and comments;
the older *left pane / node / subpage / complex header* vocabulary is historical and survives only in
some identifiers.

**Key directories:**
- `Services/` — process / I/O / daemon seams: `AppSession.cs` (the shared session — see *Internal structure* below), `DaemonClient.cs` (named pipe + StreamJsonRpc), `DaemonLifecycleService.cs` (locate / launch / stop the daemon exe), `SettingsFileStore.cs` (settings (de)serialization), `DialogService.cs` (the `IDialogService` seam — all app dialogs), `ConfigurationsDirectoryProvider.cs` (locates the OTD configs folder), `DaemonPenInputSource.cs` (Test tab — daemon `DeviceReport` stream → pen samples), `VMultiDetector.cs` / `VMultiInstaller.cs` (HID + Setup API scanning and driver install), `PenOutputPluginService.cs` (reads an installed pen-output plugin and its compatibility: Windows Pen Pointer or Windows Ink), `BundledPluginSync.cs` (puts the plugins bundled in the release in place on connect: see `docs/design/bundled-plugins.md`)
- `ViewModels/` — `MainViewModel.cs` (the shell: navigation + composition only) plus one VM per page: `DashboardViewModel`, `HealthPageViewModel` (every health finding, worst first, with its fix buttons; the badge on the HEALTH tab, `HealthBadgeViewModel`, summarises the same findings on every page), `TabletSettingsViewModel`, `PresetsViewModel`, `CustomTabletConfigsViewModel`, `UtilitiesViewModel`, `DiagnosticsViewModel`, `PluginsViewModel`, `TestViewModel`, `SettingsViewModel`, `AboutViewModel`
- `Views/` — Avalonia AXAML pages (Home, Tablet, Pen, Scribble, Presets, Driver, App, Health; their tabs and scopes are listed in `docs/design/ux-terminology.md`) and the per-tablet `TabletDetailView` — shown **in-app** for the Tablets nav (#tablet-ux-overhaul), and also hosted by the tray's thin `TabletSettingsDialog` for the focused Pen Dynamics editor. Pen **dynamics** (pressure/position/tilt) is a shared `DynamicsView` control hosted by the PEN page's pressure & smoothing tab and by that focused editor (#pen-dynamics-move). The DRIVER and APP pages are lists of tabs (`TabbedPageViewModel`, drawn by `TabbedPageView`). What a page applies to is `PageScope`, shown in the top bar by `ScopeSlotView`, and `FooterActions` decides whether the footer offers Save; the tablet switcher is the shared `TabletSwitcherBar`
- `Domain/` — pure, UI-free logic, unit-tested directly: `AreaMappingCalculator`, `DisplayMappingApplier` (apply/lookup a profile's display mapping, shared by the in-app page and the tray), `AuxKeyBinding` (express-key bindings), `ConflictingDriverParser` (parse the daemon's conflicting-driver warnings), `TabletAreaInfo`, `DynamicsStatus` (describe what the dynamics filter is doing to the pen), `PresetNaming`, `TabletConfigNaming`, `ExecutablePath`, `BundledPluginPolicy` (what the connect step does with an installed plugin version), `DiagnosticsMath`, `ProfileItem`, `PenSample` + `DeviceReportSample` (Test tab — normalized pen reading + `DeviceReport` parser)
- `Concurrency/` — async coordination: `LatestOnlyGate` (coalesce overlapping data loads), `CoalescingSingleFlight` (single-flight reconnect with latest-wins rerun)
- `Controls/` — custom controls: `PenTestCanvas` (Scribble — SkiaSharp paint surface), `PressureCurveChart` (Dynamics curve editor), `PressureCurveThumbnail` (non-interactive mini curve preview for the Dynamics preset picker — reuses the shared `PressureCurve.Apply` math), `ScreenMappingDiagram` (unified to-scale monitor picker + tablet active-area + live pen dot + gradient side-beam connector), `TabletStatusBanner` (detected/connected banner), `SakuraPetals` (falling-petal overlay)
- `Themes/` — resource dictionaries for colors and styles (light + dark theme variants, glassmorphism) and the shared `ControlTheme`s
- `Converters/` — Avalonia value converters (bool/string helpers; the old `PageToView` / `StringEquals` nav converters were removed when navigation moved to typed DataTemplates)
- `Helpers/` — dialog helpers (MessageBox / InputBox replacements via `Dialogs.ShowConfirmAsync`, etc.)

**Dependencies (Avalonia 12.0.1):**
- `Avalonia` 12.0.1 — Cross-platform UI framework
- `Avalonia.Desktop` 12.0.1 — Desktop platform support
- `Avalonia.Themes.Fluent` 12.0.1 — Base Fluent theme
- `Avalonia.Fonts.Inter` 12.0.1 — Bundled Inter font for cross-machine consistency
- `StreamJsonRpc` 2.22.23 — JSON-RPC client matching OTD daemon version
- `Newtonsoft.Json` 13.0.3 — JSON handling (required by StreamJsonRpc)
- `CommunityToolkit.Mvvm` 8.4.0 — MVVM infrastructure (`[ObservableProperty]`, `[RelayCommand]`)
- `SkiaSharp` 3.119.3-preview.1.1 — raster paint surface for the Test tab (pinned to the version Avalonia 12 already pulls in via `Avalonia.Skia`; the project also sets `AllowUnsafeBlocks` for the bitmap copy)
- `HidSharp` — HID device enumeration for vmulti detection (transitively via OTD)
- `OpenTabletDriver.Desktop`, `OpenTabletDriver`, `OpenTabletDriver.Plugin` — project refs from submodule

**Note on `Avalonia.Diagnostics`:** Temporarily disabled because no 12.x version is published (latest is 11.3.14). Mixing major versions causes runtime issues since Diagnostics uses Avalonia internals. Re-enable when a 12.x release lands.

#### Internal structure

The shell `MainViewModel` owns navigation and composes one view model per page; it holds no feature state of its own. Shared daemon/session state lives in a single **`AppSession`** (`Services/AppSession.cs`) that owns the `DaemonClient`, the daemon lifecycle, the loaded `Settings`, and the device data.

A page VM takes only the slice of the session it actually needs, via a narrow **role interface** — not the whole object. Some pages (`About`, `Utilities`, `CustomTabletConfigs`) don't depend on the session at all. `HealthPageViewModel` is the deliberate exception: its fix buttons act on connection + device + settings together, so it takes the concrete `AppSession` rather than a single role interface. (`DashboardViewModel` no longer needs the session: health moved out of Home in #1050.) The role interfaces are:

| Interface | Responsibility |
|---|---|
| `IConnectionState` | Connection + daemon-ownership state; the Start / Stop / Restart / LaunchOtdUx commands and their busy/progress state |
| `ISettingsCoordinator` | Current `Settings` and the apply-and-persist path |
| `IDeviceData` | Tablet/device data produced by the data load, plus the `DataLoaded` event — including the full connected-tablet set (`DetectedTablets`, one Dashboard card each) and the user-selectable **active tablet** (`ActiveTabletName`/`SetActiveTablet`) that the single-target flows (tray actions, Test, Diagnostics) act on (#190). The **Tablet, Pen, and Scribble tablet switchers are all linked to this active tablet** — selecting on one updates the others (the shell mirrors `ActiveTabletName` changes into the Tablet/Pen page switchers; Scribble binds it directly) |
| `IDaemonDebugSession` | The live debug-report subscription used by Diagnostics |
| `IDaemonLogSource` | The daemon log stream, for the Console page and the conflicting-driver monitor |
| `IDaemonPluginService` | Install / uninstall / reload daemon plugins |
| `IDaemonTransport` | Everything `AppSession` needs from the connection (composes the three above). `AppSession` takes this rather than a concrete `DaemonClient`, so the data load and the apply path are testable against a fake — see `FakeDaemonTransport` (#740) |

The settings themselves — the current `Settings`, the load/persist revision baselines, the pending
unsaved change, the per-app override flag and the apply-loop breaker — live in
`Services/SettingsCoordinator.cs` (#740). `AppSession` keeps the `ISettingsCoordinator` contract and
delegates, so no consumer sees the split; it also keeps the apply→reload orchestration, so the
coordinator holds no reference back to the session and stays headless and thread-agnostic. That is what
makes the apply, persist, restore and override paths testable without a dispatcher.

`AppSession` mutates its observable state only on the UI thread — the daemon's Connected/Disconnected callbacks marshal via the dispatcher, and `Dispatcher.UIThread.VerifyAccess()` guards the data-load and settings-mutation entry points so an off-thread caller fails loudly instead of corrupting bindings.

**Settings sync is pull-only, last-writer-wins.** The daemon has no settings-changed event, so OTA re-pulls the whole `Settings` (from `GetSettings`, not `settings.json`) on window focus (~1 s) and a 30 s fallback poll; an apply sends the entire `Settings` object (`SetSettings`) and OTA separately persists `settings.json` — the same file OTD's own UX writes, with no locking or version check. A concurrent external edit is reconciled on the next pull but can be clobbered by an OTA apply that races it. Full write-up (and the #162 concurrent-editor case) in [docs/design/settings-sync.md](../design/settings-sync.md).

**Pages pull, the shell doesn't push.** Page VMs that show live data self-subscribe to the session — `IDeviceData.DataLoaded` (Paired Tablets and Saved Settings refresh themselves; the Dashboard refreshes its Windows Ink card) and `IConnectionState` (Diagnostics self-syncs its connected state). The shell pushes nothing into them; it only composes and disposes.

**Dialogs are abstracted** behind `IDialogService` (`Services/DialogService.cs`, #37). Every dialog flow — the per-tablet settings dialog, message/confirm/input, and the read-only config viewer — goes through it, so no page VM constructs a `Window` or calls a static dialog helper, and the flows are fakeable in tests. Likewise the Custom Tablet Configs folder comes from `IConfigurationsDirectoryProvider`, so that page is testable against a temp directory.

**Navigation is typed.** `MainViewModel.CurrentPage` is the page VM instance itself (an `ObservableObject`), and the content host resolves it to a view through App-level `DataTemplate`s keyed by VM type (`App.axaml`). There is no page-name string, no view-lookup converter, and no per-view `DataContext` re-point — each view inherits its VM as `DataContext` from the template. The sidebar highlight binds to converter-free `IsXxx` getters derived from `CurrentPage`.

This shape is the result of an incremental "strangler" refactor (issue #41): shared `AppSession` + role interfaces, then a page-by-page VM split, then typed navigation — each step keeping the build green.

**System tray + background mode (#72).** `AppTray` (`OpenTabletArtist/AppTray.cs`) owns an Avalonia `TrayIcon` that reflects daemon status and offers Show / Start-or-Stop / Restart / Quit, driven off the `IConnectionState` role interface (the same commands and `ShowStartButton`/`DaemonStatusText` the dashboard uses). Closing the main window hides it to the tray instead of exiting (`MainWindow.AllowCloseForQuit()` is the one path that really shuts down, taken only by the tray's Quit). This keeps the daemon controls reachable while the window is closed and is the prerequisite for the investigated per-application-settings feature.

**Quitting is a sequence, and the order is load-bearing (#828).** `QuitSequence` (`OpenTabletArtist/Services/QuitSequence.cs`) holds it, lifted out of `AppTray` so it can be tested — the tray needs a real `TrayIcon` and a desktop lifetime, so none of it was reachable before. Restore the per-app default (#167), then stop the daemon if asked (#596), then settle and close the settings session (#828). Each step needs the connection the next one takes away, and running them out of order fails silently rather than loudly: the step simply does nothing. Every step is bounded by `QuitSequence.StepBound` (5s) so a daemon that has stopped answering cannot hold an exit open — the application's own choice, not the library's ten-second default.

The window's `Closed` handler still runs `MainViewModel.Dispose()`, which **cannot** wait, and that is deliberate: it is the path taken when something other than Quit ends the process. `AppSession.CloseAsync` is the one that settles; `Dispose` remains the teardown and the fallback, and is idempotent because the two now run in sequence.

**Single instance (#191).** `Services/SingleInstance` (held by `Program`) gates startup on a named `Mutex`: the first instance becomes primary and listens on a named `EventWaitHandle`; a second launch detects the mutex, signals that event — waking the primary to `MainWindow.BringToFront()` (the same surface path the tray click uses) — and exits before any Avalonia/tray init, so there's never a duplicate window or tray icon. Windows-only (named-event signalling isn't portable); a no-op elsewhere.

The tray also surfaces a few tablet actions for the detected tablet, so it takes `IDeviceData` + `ISettingsCoordinator` + `IDialogService` alongside `IConnectionState` and refreshes on `IDeviceData.DataLoaded` (signature-gated so the 3s poll doesn't churn the menu): a read-only **dynamics-reveal line** (#186) computed by `Domain/DynamicsStatus` from the profile's `PressureCurveProfile` settings, **Open Tablet Settings** (opens the per-tablet dialog via `IDialogService`, showing the window first since the dialog is owned by it), and a **Switch Display** submenu (#187) that maps the detected tablet to a chosen monitor via `Domain/DisplayMappingApplier` and persists through `ISettingsCoordinator` — the same mapping as clicking a display on the Display Mapping tab (`DisplayMappingApplier` is shared by both, with `CurrentlyMapped` driving the dialog's mapped-display match and the tray's check-mark).

#### Test tab (live pen verification)

The Test page is a paint canvas for confirming pressure / tilt / twist actually work — modeled on the narrow scope of the [WebTabletTesterBasic](https://github.com/TheSevenPens/WebTabletTesterBasic) app (canvas + mode + readouts, not a drawing app).

- **Rendering** is raster accumulation, not retained geometry: each pen sample stamps onto a persistent `SKBitmap` (`Controls/PenTestCanvas`, SkiaSharp) which is blitted into an Avalonia `WriteableBitmap`. A retained scene of stroke objects would grow unbounded as the drawing fills; a bitmap stays O(1). We own the `SKBitmap` and hand Avalonia a pixel buffer (no render-lease interop).

> ### ⚠️ HiDPI pixel-perfect rendering — get this exactly right (a very common mistake)
>
> When you hand-render into a bitmap and blit it to the screen (SkiaSharp, `WriteableBitmap`, `RenderTargetBitmap`, a canvas control — any framework), the backing bitmap **must be sized in physical device pixels, not logical/DIP units**, or every stroke is drawn at a lower resolution and then upscaled by the compositor → soft, rough edges. This is the single most common thing AI-generated (and hand-written) drawing surfaces get wrong, because a control's `Bounds` are in **logical** units and "it looks fine at 100% scaling" — the bug only appears on a scaled display (125/150/200%). The correct recipe (see `Controls/PenTestCanvas`):
>
> 1. **Read the render scaling.** `var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;` (1.0 at 100%, 1.5 at 150%, 2.0 at 200%). Re-read it whenever you (re)create the surface — it changes when the window moves between monitors.
> 2. **Size the bitmap in physical pixels:** `w = round(Bounds.Width * scale)`, `h = round(Bounds.Height * scale)`. This is the resolution the display actually has.
> 3. **Keep the bitmap's DPI at 96** (`new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), …)`). This is the subtle part: DPI 96 means the bitmap's *logical* size equals its *physical* pixel count (`w×h`). In `Render`, `context.DrawImage(bmp, new Rect(Bounds.Size))` then **downscales** those `w×h` physical pixels into the smaller logical bounds — which, composited back out at `scale`, lands them 1:1 on the device. **Do not** set the DPI to `96×scale`: that makes the bitmap's logical size equal `Bounds`, so `DrawImage` does *no* downscale and the physical pixels get placed 1 bitmap-pixel per **logical** unit — the drawing renders at **2× (at 200%) and offset**, diverging further from the pen the farther it travels. (We hit exactly this; it's an easy trap because the documented "DPI = 96×scale" pattern is for the *opposite* direction — sizing a bitmap you'll draw at logical coordinates.)
> 4. **Draw and hit-test in the right space.** Stamp into the bitmap in **physical** pixels (multiply normalized/logical input coords by `scale`, and scale brush radii/line widths by `scale` so they keep their on-screen size). Anything drawn through the Avalonia `DrawingContext` instead (overlays, a cursor crosshair) stays in **logical** coordinates — don't mix the two.
> 5. **Force nearest-neighbour on the blit** (`RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None)`) so a fractional-bounds sub-pixel mismatch can't reintroduce a smoothing pass over already-antialiased content.
>
> Litmus test: at 150%/200% scaling the strokes are crisp *and* the ink lands exactly under the pen across the **whole** canvas (not just near the top-left origin). If it's sharp near the origin but drifts away from the pen toward the far corners, the bitmap/blit spaces are mismatched — revisit steps 3–4.
- **Input source is a toggle, but position always comes from the OS pointer** so the stroke renders under the pen in both modes. The toggle selects where the *dynamics* (pressure/tilt/twist) come from:
  - **App** — the pointer's own `PointerPointProperties` (Windows Ink).
  - **Driver** — the OTD daemon's `DeviceReport` stream (`Services/DaemonPenInputSource` → `Domain.DeviceReportSample` → normalized `Domain.PenSample`), pushed to the canvas via `SetDriverDynamics`. This is the driver's raw signal, before the Windows Ink output stage.
- **Readouts** reflect the selected source: Canvas X/Y (where the stroke lands, always the pointer) vs Raw X/Y (the source's pre-normalization coords — tablet units in Driver mode), plus pressure/tilt/azimuth/altitude/twist (azimuth & altitude reuse `DiagnosticsMath`).
- **Lifecycle**: the shell starts/stops the daemon debug stream on Test page enter/leave (same treatment as Diagnostics). Delete/Backspace clear the canvas.

#### Daemon communication

How the app actually talks to the daemon, end to end.

**Transport.** A Windows **named pipe** (`"OpenTabletDriver.Daemon"`) carrying **JSON-RPC** via StreamJsonRpc. The client connects with `NamedPipeClientStream` (`Asynchronous | WriteThrough | CurrentUserOnly`) and wraps it in `new JsonRpc(stream)` — the bare constructor on purpose, because the daemon uses StreamJsonRpc's default **newline-delimited framing** (specifying a header-delimited handler would break it). StreamJsonRpc serializes with **Newtonsoft.Json**, which is why request/response payloads come back as `JToken`/`JArray`, not `System.Text.Json` types.

**Client API (`Services/DaemonClient.cs`).** A thin typed wrapper over the RPC methods, using OTD's own model types (from the submodule) so writes round-trip exactly like OTD's UX:
- `GetSettings()` / `SetSettings(Settings)`, `GetApplicationInfo()`, `GetTablets()` (returns `JArray` — complex runtime data we parse selectively), `CheckForUpdates()`
- plugins: `DownloadPlugin` / `UninstallPlugin` / `LoadPlugins`
- `SetTabletDebug(bool)` — toggles the live pen stream. It's a single global daemon flag but has several consumers (Diagnostics, the Test tab's Driver mode, the Pen page's pressure tab live-pressure dot), so `DaemonClient` **reference-counts** it: the RPC fires only on a 0↔1 transition (a failed enable rolls the count back; a disconnect resets it), so one consumer turning it off can't starve another.
- **Server → client push:** the client registers a *local* RPC method via `AddLocalRpcMethod("DeviceReport", …)`; the daemon invokes it to push pen reports, which `DaemonClient` re-raises as its `DeviceReport` event (consumed by Diagnostics and the Test tab's Driver mode). `IsConnected` is derived from the live `JsonRpc` instance.

**Connect / reconnect lifecycle (`Services/AppSession.cs`).** `AppSession` owns the client and drives connection:
1. `StartAndConnectAsync()` launches the daemon exe (via `DaemonLifecycleService`) if none is running, then connects.
2. `ConnectAsync()` is **fire-and-forget**: it triggers a connect loop through `Concurrency/CoalescingSingleFlight` so only one connect runs at a time and a request arriving mid-connect is honored once (latest-wins) — closing the dropped-reconnect race.
3. On success the client raises **`Connected`** → `AppSession` runs the data load (settings + tablets + app-info, coalesced by `Concurrency/LatestOnlyGate` so overlapping loads don't clobber each other) and starts a periodic poll (~3s) so newly-plugged tablets are detected.
4. On an unexpected drop the `JsonRpc.Disconnected` handler nulls the dead RPC, raises **`Disconnected`**, and — **only if `AutoReconnect` is set** — kicks off another connect. A user-initiated **Stop** clears `AutoReconnect` first, so "stopped" stays stopped; Start/Restart/Connect set it back.

**Threading.** Reports and connect/disconnect callbacks arrive off the UI thread; `AppSession` marshals to the dispatcher before mutating observable state (and `Dispatcher.UIThread.VerifyAccess()` guards the load/settings entry points), so binders and page VMs never have to marshal.

**Identity.** Because the pipe name is global, the app may connect to a separately-installed OTD instead of its own build — see *Daemon identity verification* under Technical Challenges for how that's detected (`GetNamedPipeServerProcessId`).

### OTD Daemon (external)

**Role:** The actual tablet driver. Manages USB/HID communication with tablet hardware, applies input processing (smoothing, area mapping, bindings), and exposes a configuration API over a named pipe.

**Interface:** `IDriverDaemon` — a JSON-RPC service on named pipe `"OpenTabletDriver.Daemon"`.

**Key operations:**
| Method | Purpose |
|---|---|
| `GetTablets()` | List connected tablets with specs |
| `GetSettings()` | Retrieve full configuration (profiles, bindings, filters) |
| `SetSettings(settings)` | Apply updated configuration |
| `GetApplicationInfo()` | Version, paths, directories |
| `DetectTablets()` | Trigger re-detection of hardware |

**Key events:** `TabletsChanged`, `DeviceReport`, `Message`, `Resynchronize`

This component is not part of our codebase. It is the standard OTD daemon, running unmodified.

### Pen output on Windows: Windows Pen Pointer or VMulti + Windows Ink

**Why OTD needs a plugin on Windows:** OTD's core input on Windows uses `SendInput()` for basic cursor
positioning, which cannot transmit pressure or tilt. Artists need both, so OTA sets every tablet up with one
of two **pen output methods** (`OtdHealth/PenOutput.cs`, design: `docs/design/per-tablet-pen-output.md`,
which supersedes the PC-wide method in `docs/design/windows-pen-pointer.md`):

| Method | Works on | Needs | Modes |
| --- | --- | --- | --- |
| **Windows Ink (VMulti)** — the default | Every Windows version | The VMulti driver and the Windows Ink plugin | Absolute and relative |
| **Windows Pen Pointer** | Windows 10 version 1809 or later (without high-resolution positions), and Windows 11 that exports `CreateSyntheticPointerDevice2` (24H2 or later with recent updates). See the [support policy](WINDOWS-PEN-POINTER.md). | The Windows Pen Pointer plugin only. No driver, no admin, no reboot. | Absolute only |

- **The method is per tablet.** It is read from the tablet's output mode; there is no stored setting. The
  tablet page's basics tab picks it. A tablet with no pen mode yet gets Windows Ink
  (`PenOutput.DefaultBackend`), the proven method.
- **Detecting support:**
  - `WindowsPointerCapabilityProbe` checks whether user32 exports the function. That is a feature test:
    the Windows build is read only for display.
  - `Services/PenOutputMethod` caches the result once per session, and health, auto-setup and the UI all
    read it, so they agree.
- **Who acts on it:**
  - **`BundledPluginSync`** installs both plugins from the release when OTA connects to its own daemon,
    tablet or not (Windows Pen Pointer only where this Windows can run it). It only ever installs the
    bundled versions (`docs/design/bundled-plugins.md`).
  - **`PenOutputAutoSetup`** puts tablets with no pen mode on Windows Ink once VMulti works. It never moves
    a tablet that is already on a pen method.
  - **Health** judges each tablet by its own method, checks both stacks, and always asks for VMulti
    (see `docs/design/317-remediation-model.md`).
  - **Driver → plugins** has one card per plugin (`PluginCard`). The two pen-output plugins' cards also say
    whether the method is ready, why, and which tablets are on it. They are there even when not installed,
    since that is where they are installed from.
  - **Driver → vmulti** installs and removes the VMulti driver. It and the Windows Ink plugin's card link to
    each other.
  - **Pen buttons** warn about bindings the tablet's method can't perform. Neither method can scroll. A
    mouse click can interrupt a stroke under Windows Ink and does nothing under Windows Pen Pointer.
- **Release bundle:** both plugins are bundled (`BundledPlugins/WindowsPenPointer`, `BundledPlugins/WindowsInk`),
  from the Plugin-Repository revision pinned in `release.yml`. They are the only versions OTA installs: it never
  downloads a plugin (`docs/design/bundled-plugins.md`).

### vmulti (Windows Virtual HID Driver)

**What it is:** A virtual HID miniport driver (originally by Djpnewton) that creates virtual input devices at the Windows kernel level. It injects HID reports directly into the input stack as if they came from real hardware.

**When OTA needs it:** for the Windows Ink method, the default for every tablet (see above). It works alongside the Windows Ink plugin to create a virtual digitizer device that reports pressure and tilt through the Windows Ink API. Health asks for it on every Windows PC, even when every tablet uses Windows Pen Pointer, because it is the proven fallback (`vmulti.notInstalled`).

**The VMulti + Windows Ink setup requires:**
1. vmulti driver installed (enables the virtual HID device)
2. Windows Ink plugin installed within OTD
3. Output mode set to "Windows Ink Absolute Mode" (not the default "Absolute Mode")
4. Drawing application configured to use Windows Ink input

**Detecting vmulti:** The vmulti driver registers as a HID device with Vendor ID `0x00FF` (255) and Product ID `0xBACC` (47820). Detection is done by enumerating HID devices matching these IDs. The vmulti binary is distributed at [X9VoiD/vmulti-bin](https://github.com/X9VoiD/vmulti-bin/).

**Relevance to our prototype:** Since our target audience is creatives (not gamers), pressure and tilt are essential. Our UX should set up the pen output method automatically and surface clear status about whether these components are properly configured. See the [SevenPens OTD Windows install guide](https://docs.sevenpens.com/drawtab/guides/drivers/opentabletdriver/otd-windows-install) for the full artist workflow.

## Key Design Decisions

### 1. Avalonia UI instead of web frontend

**Decision:** Use Avalonia UI (.NET 10) rather than Svelte/React/web tech.

**Rationale:** The original Svelte 5 frontend had a persistent navigation bug where client-side routing broke when navigating back to previously-visited pages. This was traced to a Svelte 5 rendering issue. The app was first rebuilt as WPF (Windows-only), then converted to Avalonia UI for cross-platform potential. Avalonia provides native navigation via simple property binding (`CurrentPage` → `ContentControl`, resolved by typed `DataTemplate`s), direct named pipe access (no bridge needed), and eliminates an entire process from the architecture.

**Trade-off:** Avalonia is cross-platform capable, and the macOS port (Phases 0–5, merged) realized that potential — the OS-integration seams (e.g. `IDisplayEnumerator`) now have cross-platform implementations. A few features remain Windows-only *by nature* (vmulti detection, the Windows Pen Pointer and Windows Ink output modes) and are hidden off-Windows. The glassmorphism design language translates well to Avalonia's styling system.

### 2. Direct daemon connection instead of bridge

**Decision:** The Avalonia app connects directly to the OTD daemon via named pipe, replacing the bridge + HTTP architecture.

**Rationale:** Since Avalonia is .NET, it can use StreamJsonRpc directly — the same library the daemon uses. No HTTP translation layer needed. This eliminates a process, reduces latency, and simplifies deployment to a single .exe.

### 3. MVVM with CommunityToolkit.Mvvm

**Decision:** Use the MVVM pattern with source-generated properties and commands.

**Rationale:** `[ObservableProperty]` and `[RelayCommand]` attributes generate all the `INotifyPropertyChanged` boilerplate. Navigation is typed: `CurrentPage` is the active page's view model, and a `ContentControl` resolves it to a view via `DataTemplate`s keyed by VM type — no routing framework, no string keys, no view-lookup converter.

### 4. Typed OTD models where possible, JToken for everything else

**Decision:** Reference the OTD library projects (`OpenTabletDriver.Desktop`, etc.) from the submodule and use the typed models (`Settings`, `Profile`, `BindingSettings`, `PluginSettingStore`) directly. Use `Newtonsoft.Json.Linq.JToken` only for data we don't yet have a typed model for, or local view-model records (e.g. `PresetInfo`).

**Rationale:** Strong typing eliminates a class of binding bugs and refactoring risks. Typed models also let us call OTD's own serializer (`Settings.Serialize()`) for write-back, ensuring round-tripping is identical to OTD's own UX.

### 5. Avalonia 12 with reflection bindings (compiled bindings opt-out)

**Decision:** On the Avalonia 12 upgrade, opt out of the new compiled-bindings-by-default behaviour via `<AvaloniaUseCompiledBindingsByDefault>false</AvaloniaUseCompiledBindingsByDefault>` in the csproj.

**Rationale:** Compiled bindings require an explicit `x:DataType` directive on every view and inner DataTemplate. Adding those across the codebase is a separate refactor with no behavioural payoff for this prototype. Reflection bindings preserve the existing 11.x behaviour. A future cleanup could opt back in per-view to gain compile-time type checking and a small perf win.

> Because bindings are reflection-based, a wrong binding name renders blank rather than failing the build — so view changes get a manual render pass before merge.

### 6. Shared session behind role interfaces (issue #41)

**Decision:** Put all shared daemon/session state in one `AppSession`, and have each page VM depend on a narrow role interface (`IConnectionState`, `ISettingsCoordinator`, `IDeviceData`, `IDaemonDebugSession`) instead of on `MainViewModel` or the whole session.

**Rationale:** The shell had grown into a god-object holding connection state, settings, device data, and every page's logic. Splitting it lets each page state its real dependency surface, makes the page VMs unit-testable with small fakes, and keeps UI-thread affinity in one place. Pure logic was pulled out to `Domain/` (calculators, naming, version math) and async coordination to `Concurrency/`, both covered directly by tests.

**Trade-off:** More types and a little wiring at the composition root (the shell hands each page the role interfaces / services it needs). The clarity and testability are worth it — and with the page VMs now self-subscribing to `IDeviceData` / `IConnectionState` and going through `IDialogService`, the shell holds no feature state and pushes nothing into the pages.

## Technical Challenges

### Solved

**Named pipe message framing.** The OTD daemon uses the default `JsonRpc` constructor, which uses `NewLineDelimited` framing. Must use `new JsonRpc(stream)` directly.

**Newtonsoft.Json vs System.Text.Json.** StreamJsonRpc uses Newtonsoft.Json internally. Must use `JToken` not `JsonElement`.

**JValue to string in commands.** `CommandParameter` with JToken indexer (`{Binding [Name]}`) passes `JValue` objects, but `RelayCommand<string>` expects `string`. Fixed by binding to `[Name].Value` which unwraps to the primitive.

**Avalonia 12 + JObject indexer text bindings.** In Avalonia 12, `{Binding [Name]}` and `{Binding [Name].Value}` against a `JObject` no longer render to `TextBlock.Text` (the cell is blank). The fix is to switch the underlying collection to a typed record (`PresetInfo`) and bind to plain properties (`{Binding Name}`). This pattern was applied to the Saved Settings (Presets) list in PresetsView.

**Svelte 5 navigation bug (historical).** Svelte 5's `$state` reactivity failed to update `{#if}` template blocks when values returned to previously-rendered states. This affected both custom hash routing and SvelteKit's built-in router. Root cause was in Svelte 5's compiled template diffing. Resolved by switching to WPF, later converted to Avalonia.

**VMulti detection (one probe, three readers).** VMulti is detected once, by the health collector's VMulti probe (`VMultiDetector.Observe()`). The Windows Setup API (`SetupDi*` — sees every present device node, including disabled ones) decides *installed*, which separates "not installed" from "installed but disabled"; the HID view (HidSharp — sees only an enabled, running device) is recorded beside it as `VMultiDetails.Hid`. The verdict is `HealthSnapshot.VMultiInstalled`, which is what Home's finding reads. The VMulti page and Windows Ink auto-setup enumerate nothing themselves: they read the latest report `HealthService` holds, through `VMultiStatus.From(report)`. *Installed* (the node, so the same answer as Home) and *functional* (the HID control channel, which Windows Ink needs before a tablet is switched to it) are separate questions with separate sources, and a virtual pen that HID shows but no known node explains is *not installed* here, as on Home; the probe notes that as `signals-disagree`. After an install or uninstall the page calls `HealthService.RefreshAsync()` and waits for a collection that started after the change. Auto-setup calls `LatestAnalysisAsync()`, which waits for the collection its own data load started. While no report has arrived, or the probe could not read, the page says "Checking..." or "Couldn't check" and offers neither Install nor Uninstall; it never says "Not installed" for a state nobody has looked at.

**VMulti driver source & hardware id (#113).** The driver package is the **only** release of [X9VoiD/vmulti-bin](https://github.com/X9VoiD/vmulti-bin) — `v1.0`, the OTD-recommended package — pinned in `VMultiInstaller.DownloadUrl`. Its `vmulti.inf` lists a single model, **`pentablet\hid`**, and the install step (`devcon install vmulti.inf pentablet\hid`) creates a root-enumerated device with that hardware ID. That node's service is `vmulti`, and its HID children enumerate as `HID\hid&Col01`…`Col05` (vendor ID `00FF`). So **`pentablet\hid` is the hardware ID of a working install**, and it is what `VMultiDetector` matches. `djpnewton\vmulti` is the upstream (djpnewton) package's ID and does not appear anywhere in the v1.0 archive. The detector still matches it because #110 observed driverless leftover nodes (Device Manager Code 28, `ROOT\HIDCLASS\0000`/`0001`) under that ID after an uninstall — nodes this package's INF cannot have created, since it never mentions that ID, so they came from a different package. The health probe classifies such nodes as "not installed" and the uninstaller removes them. An earlier version of this paragraph (and #113) said `vmulti.inf` registers `djpnewton\vmulti` and that the detector matched that ID alone; that was wrong, and made a working install read as "not installed" on Home. *What this rests on:* the v1.0 archive itself, checked against the SHA-256 pinned in `VMultiInstaller.PinnedSha256` (`CC34F74A…D3A1`, 1,989,586 bytes). Its `vmulti.inf` (DriverVer 09/19/2023, 6.1.7600.16385; provider "Pentablet HID 1.1") has `pentablet\hid` as its only model, and `install_hiddriver.bat` / `remove_hiddriver.bat` use `pentablet\hid`. The driver installed on a Windows 11 machine matches it (driver store `oem59.inf`, same version and provider, service `vmulti`, problem code 0). *Not tested:* that this archive's uninstall leaves no `djpnewton\vmulti` nodes; where the #110 leftovers came from is not established. The zip also bundles the tools we drive: `devcon.exe`, `DIFxCmd.exe`, `DIFxAPI.dll`, plus `vmulti.sys/.cat`, `hidkmdf.sys`, `WdfCoInstaller01009.dll`, `WinTab32.dll`. We're pinned to v1.0 (the only release); bundling the payload with our own release instead of downloading at runtime is tracked by #136.

**VMulti install/uninstall (in-app, #110/#111/#112).** The app downloads the package and extracts it, then runs the driver operations **in-app** — a generated no-`@pause` script launched once, elevated, with a hidden window (single UAC prompt, no flashing console), instead of the package's self-elevating `install_hiddriver.bat` / `remove_hiddriver.bat`. Install runs `devcon install vmulti.inf pentablet\hid` (no `/r`, so we never auto-reboot); uninstall runs `DIFxCmd /u` + `devcon remove pentablet\hid` and also removes any leftover driverless `djpnewton\vmulti` nodes (Device Manager Code 28, #110). Those were observed after an uninstall, but this package's INF never uses that ID, so it did not create them; what left them behind is not established. The card re-detects the real state afterward and offers a restart.

**TabletDriverCleanup integration.** The app can download and run [TabletDriverCleanup](https://github.com/OpenTabletDriver/TabletDriverCleanup) (the official OTD-team driver cleanup tool) from the driver page's conflicts tab, which also surfaces the daemon's conflicting-driver detections as cards (and a Home alert). Uses the same pattern as VMulti install — downloads ZIP from GitHub, extracts to temp, launches the exe as admin. Unlike VMulti install, the terminal window is left visible (no `CreateNoWindow`) so the user can read the cleanup results directly, matching the usage described in the SevenPens documentation.

**Display enumeration.** System displays are enumerated behind the `IDisplayEnumerator` seam, chosen by `OperatingSystem.IsWindows()` through the static `DisplayEnumerator` facade: on Windows via Win32 `EnumDisplayMonitors()` + `EnumDisplaySettings()` (`WindowsDisplayEnumerator` — the same APIs OTD uses internally), and elsewhere via Avalonia `Screens` (`AvaloniaScreensDisplayEnumerator`). The Screen Mapping tab draws them to scale in the `ScreenMappingDiagram` (click a monitor to map the tablet to it — applied immediately).

**Aspect ratio lock.** When mapping a tablet to a display, the tablet area height is automatically adjusted to match the display's aspect ratio (`LockAspectRatio = true`), ensuring proportional 1:1 mapping with no distortion.

**Settings write-back.** The per-tablet settings page pushes changes back to the daemon via `SetSettings()` — output mode (Fix to WinInk), display mapping, calibration, pen dynamics, hover limit, and express-key bindings.

**External-change reconciliation.** Because the daemon pipe is global, another client (notably the OTD UX) can change the same app-owned daemon's settings underneath us — and the daemon pushes *no* event for it: `SetSettings` only fires `Resynchronize` on its failure/recovery path, never on a successful apply. So an open tablet page would otherwise keep showing the mapping it last remembered. The fix is pull-based: the shell re-pulls settings on **window activation** (`MainWindow.Activated` → `MainViewModel.OnWindowActivated`, throttled), plus the existing `TabletsChanged` push and the ~30s fallback poll. Each load runs `MainViewModel.ReconcileOpenTabletDetails`, which hands every cached `TabletDetailViewModel` the fresh settings + its profile. The VM compares a content **fingerprint** (`Domain/ProfileFingerprint`, a SHA-256 over the serialized profile) of the reload against its live `_profile`; equal ⇒ no-op (this also absorbs our own applies, which mutate `_profile` before pushing, so no false positive). On a genuine divergence it **adopts the reload silently** — unless the user has an unsaved edit (a picked-but-unapplied display mapping), where it stashes the reload and raises a non-destructive **"changed outside OTA — Reload"** header banner instead of discarding the in-progress change. `AdoptProfile` is the shared re-point path used by both the manual header Refresh and the external reload.

**Windows shell pen/touch feedback suppression.** Windows draws its own pen/touch feedback over the app — the ripple/contact rings on every tap, the press-and-hold ring — and runs the press-and-hold → right-click gesture. Two independent levers, both per-window (no OS-wide change), in `Services/ShellPenFeedback`: (1) `SetWindowFeedbackSetting` disables the *visual* feedback (tap rings etc.) — applied **app-wide** on every window (`MainWindow` + all dialogs, via the `Views/AppWindow` base for programmatic dialogs and `ShellPenFeedback.DisableOnOpen` for the XAML ones); it's visual-only, so pen **right-click still works** (e.g. right-click a tablet node → Forget). (2) The press-and-hold **gesture** is disabled only on the **calibration overlay** (where a deliberate still hold is our capture gesture, #457) by answering `WM_TABLET_QUERYSYSTEMGESTURESTATUS` with `TABLET_DISABLE_PRESSANDHOLD` (via Avalonia's `Win32Properties` WndProc hook); the cursor Windows still re-asserts at the ~1 s dwell is re-hidden each frame with `SetCursor(NULL)` while holding (residual sub-frame flicker tracked in #479). Full background write-up: the *devnotes* "disabling shell pen/touch feedback" note.

**Daemon identity verification.** Because the daemon pipe name (`OpenTabletDriver.Daemon`) is global, the app can connect to a separately-installed OTD instance the user already had running instead of the one it builds from the submodule. After connecting, `DaemonClient.GetServerProcessId()` calls the Win32 `GetNamedPipeServerProcessId` on the client pipe handle to identify the process on the other end; `AppSession.UpdateDaemonSource()` compares that process's exe path to the project's build output (`DaemonLifecycleService.ExpectedExePath()`). The result drives a three-state ownership indicator on the dashboard daemon card: `IsAppOwnedDaemon` (paths match → green "App-owned daemon"), `IsForeignDaemon` (paths differ or our build is missing → amber warning), or — when connected but the server process path can't be read (e.g. elevation) — neither flag is set and the card shows a grey "Daemon source unknown". The check is conservative: it never guesses ownership when it can't positively read the path, so it won't show a false positive in either direction.

### Feature areas

**Interactive area mapper (#59/#199).** The tablet page's ACTIVE AREA tab is an editable diagram (`Controls/ActiveAreaDiagram`): drag to move, corner-drag to resize (opposite corner anchored, aspect locked to the display), a Size slider, and a Maximize button. Rotation (None/90/180/270) is a selector on the same tab — OTD applies the *tablet* (input) area's `Rotation` about its centre (and `AbsolutePositionMapper` mirrors it), so 180° is a straight flip and 90°/270° resize the area to fit the tablet once rotated (`AreaMappingCalculator.FitForRotation`). The pure geometry — the aspect fit, rotation-aware `ClampArea`, and the mapping — lives in `Domain/` (unit-tested); the diagram does the screen↔tablet coordinate transforms (rotation-aware) and raises committed edits to `TabletDetailViewModel`, which persists via the normal apply path. Pen-display portrait (rotate the panel + the Windows display) is tracked in #490.

### Remaining

**Pointer calibration (#127, #195, #196).** An interactive calibration for pen displays with a selectable capture mode. The pure math is in `Domain/` (all unit-tested, source-shared into the plugin via `CalibrationMath.cs`):
- **Corners** (default) → a **least-squares affine** (`CalibrationSolver.Solve`, 6 DOF over 4 corners), correcting offset/scale/rotation/shear. Because it's over-determined it averages tap noise instead of fitting it, so the correction stays smooth. (A #195 experiment made corners an exact **perspective homography** — `CalibrationMath.SolveHomography` — but from exactly 4 taps it overfit their noise and warped the corner neighbourhoods, so corners reverted to affine in #483; the homography solver is kept for reading legacy stores.)
- **Fine grid** (3×3 / 5×5) → a **per-node bilinear offset field** (`CalibrationSolver.SolveGrid` / the `CalibrationGrid` struct), correcting localized distortion a single global transform can't (#196).

`CalibrationSolver` turns measured taps + `AbsolutePositionMapper.MapFromDesktop` into the chosen model. The correction is applied by a second plugin filter (`OpenTabletArtist.Dynamics.CalibrationFilter`, `PreTransform`, before the dynamics filter), which branches on a stored `Model` field (affine / grid / legacy homography). It's persisted via `Services/CalibrationProfile` (mirrors `PressureCurveProfile`; tags the model + payload, keeps a mapping fingerprint for staleness). The UI is a full-display overlay (`Views/CalibrationOverlayWindow` + `ViewModels/CalibrationViewModel`) launched from the Screen-Mapping tab in Absolute mode, with the mode picked from a selector next to **Calibrate…**; capture uses the daemon debug stream and bypasses any existing calibration so taps are recorded uncorrected. See `docs/design/127-pointer-calibration.md`.

**Theming.** Light, Dark, and a custom **Sakura** (`Anime`) variant are implemented via `ResourceDictionary.ThemeDictionaries` in `Themes/Colors.axaml` (theme-overridable keys — accent/glass/backdrop — live **only** in the per-variant dictionaries, since a top-level key would shadow them). `Services/ThemeService` persists the user's choice (`AppSettings`) and applies it through `Application.RequestedThemeVariant` — "System" follows the OS; Sakura defaults on. The selector lives on the **Theme** page (`ThemeViewModel` / `ThemeView`), which also hosts the Sakura falling-petals toggle (`AnimationSettings` + `SakuraPetals`) and the frosted-glass card-opacity slider (`AcrylicSettings`, which drives the global `GlassBgBrush`). Custom-drawn controls still use fixed colors and could be re-tuned per variant. Both blossom backdrops (#556) are code-generated by default — Dark Sakura joined Sakura when its own artwork was retired, since that picture had a glow painted into its bottom edge that no setting could reach. `Services/GradientBackground` builds a flat base color plus a glow brush per window edge — each glow is either a soft **radial** blob centred somewhere along its edge or a **linear** wash spanning it, anchored to one of four fixed-thickness bands in `MainWindow` (bottom, top, left, right; radial is offered on the two horizontal edges only). `GradientBackground.ApplyGlowBrushes` writes all four into `Application.Resources` for both callers, `ThemeViewModel.RefreshSkin` and the live editor. Each skin keeps its own glows and base color under `<skin>:CodeGenGlows` / `<skin>:CodeGenBaseColor`: both are edited on **app → theme → backdrop**, where `ThemeViewModel` owns the `GradientEditorViewModel` and the two sit beside a live preview of the pair. The editor re-reads the current skin's set on `ThemeService.SkinChanged`. It was a Developer subtab until #appearance-merge, which put a skin's glows a tab away from the base color they paint over; Theme took the rail Dev already had (theme · backdrop · colors) since the three no longer fit one screen. A flat **solid color** mode remains; the old cherry-blossom **image** mode was retired and migrates to codegen.

**App icon / branding (#600).** The vector SVGs are the source of truth (`Assets/appicon.svg` full-color, `Assets/appicon-bw.svg` single-color silhouette); the shipped rasters (`appicon.png` → `MainWindow.Icon`, `appicon.ico` → the exe `ApplicationIcon`) are rendered from the color SVG offline (no runtime SVG dependency). The Home page's About column draws the B&W mark from the same geometry as an inline theme-tinted vector (`AboutView.axaml`, `Fill = TextPrimaryBrush`), so the mono mark reads on both light and dark skins. See `Assets/ICON.md` for the file roles + regen steps.

**Settings card convention (#389).** New settings pages should use `Controls/SettingCard` (+ `ToggleSetting`, `LabeledField`, etc.) instead of hand-rolled `GlassPanel` cards. Existing pages migrate opportunistically when otherwise touched; Theme and Startup are the reference implementations.

**Glassmorphism polish.** Current glass panels use semi-transparent backgrounds with box shadows. True acrylic blur effects could be added for deeper visual fidelity.

**OTD as submodule.** OpenTabletDriver is included as a git submodule at `external/OpenTabletDriver`, pinned to v0.6.8.1. The Avalonia app references `OpenTabletDriver.Desktop`, `OpenTabletDriver`, and `OpenTabletDriver.Plugin` as project references, giving type-safe access to Settings, Profile, BindingSettings, etc. The daemon is also built from the submodule and auto-started by the app.

**Pen-dynamics plugin.** Pressure remapping + smoothing is implemented as our own OTD filter plugin (`plugins/OpenTabletArtist.Dynamics`, net10 to match the daemon) rather than taking a dependency on a third-party plugin (e.g. Slimy Scylla). Because it runs inside the daemon's pipeline, it applies to every app, not just one. Key seams:

- **Shared math** — `Domain/PressureCurve.cs` (the `Extended` curve: input/output min-max remap, softness exponent, Clamp-vs-Cut dead zone), `Domain/PenSmoothing.cs` (EMA + the `amount → factor` perceptual mapping borrowed from Slimy Scylla, `amount^(0.02/amount)`), and `Domain/PenDynamicsProcessor.cs` (the stateful per-stroke pipeline: curve + pressure/position smoothing, with the curve/smooth ordering and reset logic) are the single source of truth, **source-linked** (`<Compile Include … Link>`) into the plugin so the daemon-side filter and the app-side editor compute identically, and unit-tested once in the app's test project.
- **The filter** — `PressureCurveFilter` (type name kept stable for back-compat; display name *OpenTabletArtist - Pen Dynamics*) implements `IPositionedPipelineElement<IDeviceReport>` at `PreTransform`, reads `MaxPressure` via `[TabletReference]` injection, and delegates to a `PenDynamicsProcessor`. Smoothing applies **only while the pen is down** (pressure > 0) and state resets on lift / pen-out — the OTD analogue of Slimy Scylla's "apply while drawing" default, which steadies stroke starts/ends without depending on proximity reports. Hover (`Pressure == 0`) is left untouched.
- **Auto-install** — the app bundles the built DLL and copies it into the daemon's plugin directory on connect (`Services/BundledPluginSync.cs` + `Domain/PressurePluginPaths.cs`); any copy that isn't byte for byte the bundled one is replaced. A fresh copy triggers `LoadPlugins` and a resend of the settings, a replacement restarts the daemon (it can't hot-replace an already-loaded assembly). Only for the app-owned daemon (`docs/design/bundled-plugins.md`).
- **Per-profile config** — `Services/PressureCurveProfile.cs` reads/writes the filter's `PluginSettingStore` (by type name, since the app doesn't reference the plugin assembly) in a profile's `Filters`, as a `PenDynamicsSettings` (curve + smoothing). The Pressure tab's editor (`Controls/PressureCurveChart.cs`, adapted from PenDynamicsLab) drives it, debouncing edits into a single `ApplyAndSaveSettings`.

The same plugin assembly also carries the **calibration filter** (above) and a **hover-limit filter** (`HoverFilter`, #188, modeled on Kuuube's Hover Distance Limiter): at `PreTransform` it drops a report when `IProximityReport.HoverDistance` exceeds a configured max, so a pen lifted past that height stops moving the cursor (drawing is untouched — hover is ~0 in contact). Persisted per-profile by `Services/HoverProfile.cs` and edited from the dialog's **Hover** tab. Each filter's type name is guarded by a unit test that resolves it against the built plugin assembly.

**Button gate (experimental, #471; design & background in [docs/design/471-button-gated-pen.md](../design/471-button-gated-pen.md)).** The plugin assembly's fourth filter, `ButtonGateFilter`, makes the pen press only while a chosen pen button is held. While the button is up it sets the report's pressure to 0, which the tip binding, Windows Ink and Windows Pen Pointer all treat as hovering; the cursor keeps moving. While the button is held it reports that button as released, so the button's own binding doesn't fire during a stroke.

- **Order** — it must run before the dynamics filter, which smooths position only while the pen is drawing. `Services/ButtonGateProfile.cs` reads and writes it per profile, and its `Repair` (called from `OtaSettingsPolicy.Prepare`) restores the order and drops an enabled gate that has no usable button.
- **Availability** — a daemon running an older plugin skips a filter it can't find, so the pen would draw normally whatever the settings say. `Services/ButtonGatePlugin.cs` reads the installed DLL's metadata and `IDeviceData.HasButtonGate` carries the answer (null while unknown).
- **Making it obvious** — a gated pen looks broken to someone who has forgotten it, so the health page shows `experimental.buttonGate:<tablet>` while it is on, and the pen page and Scribble say so too.
- **Removing it** — take it out of `ProfileFilterMaintenance.CurrentPaths` but keep `"ButtonGateFilter"` in `OurClassNames`. `CleanLegacyFilters` then strips it from saved settings, and pens draw normally again.

## Dependency Graph

```
Avalonia App (.NET 10)
  ├── Avalonia 12.0.1
  ├── Avalonia.Desktop 12.0.1
  ├── Avalonia.Themes.Fluent 12.0.1
  ├── Avalonia.Fonts.Inter 12.0.1
  ├── OpenTabletDriver.Desktop (project ref from submodule)
  ├── OpenTabletDriver (project ref from submodule)
  ├── OpenTabletDriver.Plugin (project ref from submodule)
  ├── StreamJsonRpc 2.22.23
  ├── Newtonsoft.Json 13.0.3
  ├── CommunityToolkit.Mvvm 8.4.0
  ├── SkiaSharp 3.119.3-preview.1.1 (Test-tab paint surface)
  └── HidSharp (transitively via OTD)

OTD Daemon (built from submodule, .NET 10)
  ├── OpenTabletDriver.Desktop
  └── (many more — not our concern)
```

## Solution Layout

```
OpenTabletArtist.slnx
  ├── OtdInterop/OtdInterop.csproj                               (the OTD boundary; no UI, no app)
  ├── OtdHealth/OtdHealth.csproj                                 (pure diagnostic rules; no dependencies)
  ├── OpenTabletArtist/OpenTabletArtist.csproj                   (this app)
  ├── plugins/OpenTabletArtist.Dynamics/...                      (our OTD filter plugin, net10)
  ├── tests/OtdInterop.Tests/OtdInterop.Tests.csproj             (interop tests)
  ├── tests/OtdHealth.Tests/OtdHealth.Tests.csproj               (independent diagnostic tests)
  ├── tests/OpenTabletArtist.Tests/OpenTabletArtist.Tests.csproj (the app's logic tests)
  ├── tests/OpenTabletArtist.UiTests/OpenTabletArtist.UiTests.csproj (headless Avalonia)
  ├── tools/OtdDaemonSwitchCheck/...                             (hand-run daemon-switch check)
  ├── tools/OtdMacPermissionCheck/otd-permcheck.py               (macOS: is the daemon's Input Monitoring grant working?)
  └── external/OpenTabletDriver/OpenTabletDriver.Daemon/...      (built daemon)
```

The daemon our app auto-launches when there isn't an OTD daemon already running is `OpenTabletDriver.Daemon.exe` from `<app>/Daemon/` in a release (OpenTabletDriver's own downloaded binary) or the submodule's own build in a dev checkout. No daemon binary is checked in; see [Where the OpenTabletDriver daemon comes from](BUILDING.md#where-the-opentabletdriver-daemon-comes-from).

> **The daemon is not in the solution (#786).** A common failure mode ("Disconnected" / "No tablet detected") is having no daemon exe at all: neither `dotnet build OpenTabletArtist.slnx` nor a test run produces one. Use `./scripts/build.ps1`, build `external/OpenTabletDriver/OpenTabletDriver.Daemon/OpenTabletDriver.Daemon.csproj` directly, or let the app adopt an installed OpenTabletDriver. See [BUILDING.md](BUILDING.md).

### The OtdHealth boundary (#963)

`OtdHealth.HealthEvaluator` evaluates supplied snapshots into individual findings with stable codes,
severity, subjects, and structured evidence. It references only the .NET framework. OTA collects the
facts, translates findings into its existing cards through `HealthIssuePresenter`, and retains app-only
notices, event wiring, and remediation. `OtdInterop` has no dependency on health policy.

See [health-library.md](../design/health-library.md) for the public contract, consumer example, tests,
and the remaining work on live headless collection. An empty finding list is not a completeness report.

### The OtdInterop contracts (#807 Phase 7)

The whole boundary in one place, because the reasoning behind each rule lives in the source and a reader
needs to know which rules exist before knowing where to look.

**Lifetime.** `OtdSession.Create` opens it. `Settings` exposes the settings session for the **current
connection** — null until the daemon has been identified and its settings loaded, and replaced outright on
every reconnect rather than migrated; `CanEditSettings` says whether there is a usable one and
`SettingsProblem` says why not. `Capabilities` lends a read/watch/plugin facade.

Closing has two forms and they are not interchangeable. `CloseAsync(window)` refuses new work, lets what
was admitted settle, then tears the transport down, and answers whether everything finished — that is the
one a host that can await should use, and OTA's tray Quit does (`QuitSequence`). `Dispose` cannot wait and
says so; it is the path taken when something other than Quit ends the process. Both are idempotent and may overlap. After teardown a borrowed `Capabilities` reports
**not connected** — null, empty, false — rather than throwing, for calls begun after that point (#828).

**Threading.** The library no longer asks the host for an execution context, and no longer calls host
code from inside a settings operation. It used to do both: an injected `IOtdExecutionContext` for work the
library started itself, plus a requirement that the host call the async operations from a context that
returned continuations to that same context — which the library then discarded with `ConfigureAwait(false)`
and reported through a host callback from the thread pool. That is what stranded the "Saved" chip's timer
on a dispatcher that never pumped.

Now: operations are serialized on one gate, take detached inputs, and return detached results. Nothing
calls out mid-operation. The host awaits without `ConfigureAwait(false)`, so its own state updates resume
on its UI thread, which is where `SettingsWorkspace` keeps the editable document. The two transport events
(`Connected`, `Disconnected`) still fire on the transport thread and say so.

**Confirmation, not publication.** There is no revision counter and no stamp. An apply reads the daemon
first and refuses if it has moved (`ChangedElsewhere`), writes, then **reads back and compares**: OTD's
`SetSettings` can recover internally from a failure and still complete the RPC normally, so a completed
call is not evidence the values took. A mismatch pauses the session rather than reporting success. A write
whose outcome could not be established at all closes the session, because a late arrival must not race a
later reload or save.

**Saved means what the daemon loads.** `HasUnsavedChanges` compares the live settings with the saved
file, but the daemon does not hold the file as written: on load it restamps `Revision` with its own
version and matches each detected tablet's profile to its specification (button slots, wheel step size, a
zero wheel threshold forced to one), and writes none of that back. Compared raw, such a file was "unsaved"
from the first connect, and every daemon restart asked about changes nobody had made. `DaemonLoadNormalizer`
applies the same load to the file before the comparison, with OTD's own `MatchSpecifications`, so the
baseline is the file as the daemon holds it; Revert applies that too, because `SetSettings` matches
profiles as well and a raw file read back different from the request. A detected tablet with no saved
profile is not emulated (its defaults need the daemon's plugin manager) and reads as unsaved, which is
also the truth.

**Assemblies.** Nine projects: the app, `OtdInterop`, `OtdHealth`, the pen-dynamics plugin, the
`OtdDaemonSwitchCheck` diagnostic tool, and four test projects. `OtdInterop` grants `InternalsVisibleTo`
to its own suite and the two application test projects — shared fakes and `ForTesting` — which is a deliberate seam, not a migration bridge; none
remain. The diagnostic tool no longer needs it.

**Test commands.**

```bash
dotnet build OpenTabletArtist.slnx -c Debug
```
```bash
dotnet test tests/OtdInterop.Tests/OtdInterop.Tests.csproj -c Debug
```
```bash
dotnet test tests/OtdHealth.Tests/OtdHealth.Tests.csproj -c Debug
```
```bash
dotnet test tests/OpenTabletArtist.Tests/OpenTabletArtist.Tests.csproj -c Debug
```
```bash
dotnet test tests/OpenTabletArtist.UiTests/OpenTabletArtist.UiTests.csproj -c Debug
```

The library suite is headless and must stay that way: `BoundaryDependencyTests` and `BoundaryRestoreTests`
fail if Avalonia reaches `OtdInterop`, by assembly reference and by restore graph respectively.

### Who may write settings (#807 Phase 6)

`OtdInterop` owns the **daemon's** `settings.json`. Its writer, `ISettingsFileStore` and
`SettingsFileStore`, is `internal`, so the application cannot reach the raw writer or bypass the mediated
settings API — not by policy but by accessibility. `IOtdSettingsSession` of course does write; that is
what it is for, with one serialization gate, the channel binding, the area repair and the read-back
confirmation applied. Artist-specific policy is no longer among them: it moved to `OtaSettingsPolicy`,
which the application applies in `SettingsWorkspace` before submitting.

`OtdInteropBoundaryTests` used to hold this boundary. It went with the simplification, and
`WriteBoundaryTests` now holds the three claims from it that are architectural rather than incidental:
that no exported type offers an unmediated settings write, that the transport, binding and file writer
are not visible outside the library, and that the borrowed capabilities object cannot be cast back to
the connection it wraps. The compiler already enforces all three; the test exists so that widening one
of them fails loudly instead of passing quietly. `BoundaryDependencyTests` and `BoundaryRestoreTests`
guard a different thing: that Avalonia never reaches the library.

What accessibility does **not** do is stop application code opening a filesystem path itself. Nothing
prevents that, and nothing could without a general enforcement mechanism that would not be worth its
weight; the protection is the audited call sites below plus the accessibility above.

Where the destination comes from moved too (#828). The library asks the connected daemon for its
`AppInfo` itself, per channel, rather than being handed a path by the host — so an edit made after a
daemon switch but before anything identified the new daemon can no longer be written into the old one's
file.

The application still writes files of its own, and these are deliberate rather than leftovers:

| What | Where | Whose file |
|---|---|---|
| OTA preferences | `AppSettings` → `%LOCALAPPDATA%/OpenTabletArtist/settings.json` | OTA's. Same filename as the daemon's, different folder and different owner — worth knowing when reading a log. |
| Gradient, hotkeys, binding backups | `AppSettings` keys | OTA's preferences. |
| Presets | `IPresetStore` | OTA's named snapshots, not the active settings. |
| Tablet configuration overrides | `ApprovedConfigsService` → OTD's configuration directory | **OTD's**, deliberately (#480/#467). A separate capability from settings, and the one place OTA writes into OTD's territory. |
| Calibration capture export | user-chosen path, from the view | The user's, on request. |
| Diagnostic report | user-chosen path | The user's, on request. |

Checked by reading each call site rather than by grepping for a filename, because the two `settings.json`
files would make a text search answer confidently and wrongly.

## Testing & CI

Logic that doesn't need a UI is unit-tested with **xUnit** in `tests/OpenTabletArtist.Tests`. Two things make that practical:

- **Pure logic in `Domain/`** (area-mapping math, preset/config naming, version comparison, diagnostics math) is tested with no scaffolding.
- **Seams behind interfaces** — `ISettingsFileStore`, `IDaemonLifecycleService`, the `AppSession` role interfaces, `IDaemonDebugSession`, plus `Concurrency/` primitives — are exercised with small hand-written fakes, so page VMs and session behavior (e.g. the daemon Stop/Start auto-reconnect gate) are covered without a real daemon.

GitHub Actions (`.github/workflows/build.yml`) checks out the submodule recursively, sets up the .NET 10 SDK, and runs `dotnet build OpenTabletArtist.slnx` + `dotnet test` on a `windows-latest` / `ubuntu-latest` / `macos-latest` matrix for every push and PR — Windows is the shipping platform, the Linux lane guards against Windows-only assumptions creeping back in, and the macOS lane is the port's target platform (#140).

**Releases.** `.github/workflows/release.yml` publishes a downloadable Windows build when a `v*` tag is pushed (or via manual dispatch). It runs the tests, `dotnet publish`es the app **framework-dependent for `win-x64`** (the user installs the .NET 10 runtime, which OpenTabletDriver's daemon needs anyway), downloads OpenTabletDriver's own released daemon (checked against a pinned SHA-256) into a `Daemon/` subfolder next to the app, **strips every `.pdb`** from the bundle, zips the result, and attaches it to a GitHub Release. The **release notes are built from the commit messages since the previous tag** (each commit's subject → a heading, its body verbatim, minus the `Co-Authored-By` trailer and the version-bump commit), so descriptive commit messages carry straight into the changelog — write them accordingly (it falls back to GitHub's auto-generated notes only if there's no prior tag). The checkout uses `fetch-depth: 0` so that diff is available. The bundled `Daemon/` path is what `Domain/DaemonExePaths` checks first, so the daemon auto-starts from the release layout exactly as in dev. To cut a release: bump `<Version>` in the csproj, then `git tag v0.1.0 && git push origin v0.1.0`.

**Release size.** The zip is ~20 MB (it was ~51 MB while the app embedded its own .NET runtime). The app is a single-file, framework-dependent publish (`PublishSingleFile` + `IncludeNativeLibrariesForSelfExtract`; compression is only available to self-contained apps), so the root holds one `OpenTabletArtist.exe` and the user supplies the .NET 10 runtime that OpenTabletDriver's daemon needs anyway. Debug symbols are **not** shipped: the strip step removes ~100 MB uncompressed, almost all of it the native `libSkiaSharp.pdb` (~80 MB) + `libHarfBuzzSharp.pdb` (~20 MB) that the SkiaSharp/HarfBuzz NuGet packages drop into the output — `-p:DebugType=none` only covers *managed* symbols, so the native ones have to be deleted as files. A machine with no .NET 10 cannot start OTA; the .NET host says so and links to the installer.

**The OTD submodule.** OpenTabletDriver is a git submodule pinned to a **vetted release tag** (not a branch). `.github/workflows/otd-release-watch.yml` runs weekly (and on demand): it compares OTD's latest release tag to our pin and, when OTD ships a newer release, opens a PR bumping the submodule to it — never touching `master` or auto-merging, so CI + a human gate every bump. Dependabot's `gitsubmodule` support was **not** used: it tracks a branch's latest commit rather than release tags, which would pull us onto unreleased commits (#182/#587).

`Directory.Build.targets` at the repo root neutralizes Avalonia's build-time telemetry target (`AvaloniaStats`), which writes under `%LocalAppData%` and fails in sandboxed/CI/restricted profiles — this had repeatedly blocked reviewers and agents from running the suite.
