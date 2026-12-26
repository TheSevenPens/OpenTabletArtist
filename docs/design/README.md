# Design notes

These documents record feature proposals, implementation decisions, and platform
investigations. Some describe historical or experimental behavior. For help using
the current app, start with the [user documentation](../README.md#using-the-app).

## Settings and driver integration

- [OTD settings workspace and explicit Save](otd-interop-settings-workspace.md)
- [OTD interop simplification assessment](otd-interop-simplification-assessment.md)
- [Settings synchronization](settings-sync.md)
- [Tablet configurations](tablet-configs.md)
- [Official OTD release integration](official-otd-release.md)
- [Bundled setup binaries](136-bundling-binaries.md)
- [Bundled plugins: plan of record](bundled-plugins.md)
- [Embedding the Windows Ink plugin](319-embed-windows-ink-plugin.md)
- [Windows Pen Pointer: pressure and tilt without VMulti](windows-pen-pointer.md)
- [Setup remediation model](317-remediation-model.md)
- [Settings persistence model](321-persistence-model.md)
- [Profile switching](320-profile-switching.md)
- [Per-app settings feasibility](167-per-app-settings.md)
- [Per-app settings implementation design](167-per-app-settings-design.md)

## Pen input and diagnostics

- [Pointer calibration](127-pointer-calibration.md)
- [Button-gated pen (hold a button to draw)](471-button-gated-pen.md)
- [Artist pen health check](artist-pen-health-check.md)
- [Health diagnostics library](health-library.md)
- [Health collection and analyzer](health-collection.md)
- [Supported-tablets catalog investigation](155-supported-tablets-list.md)
- [Coordinate-space specification](specs/coordinate-spaces.md)
- [Specifications backlog](specs-backlog.md)

## Interface

- [UX and navigation terminology](ux-terminology.md)
- [Zune-style redesign](zune-redesign.md)
- [Zune interface mockup](zune-mockup.html)
- [Title bar and client area](titlebar-extend-client-area.md)

## Platform investigations

- [macOS feasibility](140-macos-feasibility.md)
- [macOS status and handoff](macos/HANDOFF.md)
- [macOS implementation plan](macos/implementation-plan.md)
- [macOS development environment](macos/dev-environment.md)
- [macOS permissions](macos/permissions.md) — Input Monitoring and Accessibility: who is credited, why a rebuild loses them, how to tell
- [macOS porting journey](macos/porting-journey.md)
- [macOS reference changes](macos/reference-changes.md)
- [Windows-specific surface catalog](macos/windows-specific-surface.md)
- [Linux feasibility](192-linux-feasibility.md)
- [Linux development environment](linux/dev-environment.md)
