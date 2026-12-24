# OpenTabletArtist documentation

The documentation has two audiences. **User documentation** — what OTA is, how to install
and use it, and troubleshooting — is at **[docs.sevenpens.com/opentabletartist](https://docs.sevenpens.com/opentabletartist)**,
edited in GitBook and synced with [DrawingTabletDocs](https://github.com/TheSevenPens/DrawingTabletDocs/tree/main/opentabletartist).
Developer guides, design notes, and release-note source files stay in this repository.

New to OTA? Follow the **[install guide](https://docs.sevenpens.com/opentabletartist/get-started/install)**. For a problem
with your setup, start with **[Troubleshooting](https://docs.sevenpens.com/opentabletartist/get-help/troubleshooting)**.

## Building and contributing

- **[Building from source](dev/BUILDING.md)**
- **[Architecture](dev/ARCHITECTURE.md)** — codebase layout, daemon communication, releases.
- **[.NET version policy](dev/DOTNET-VERSION.md)** — OTA targets the same .NET version as the OpenTabletDriver release it bundles.
- **[Windows Pen Pointer support policy](dev/WINDOWS-PEN-POINTER.md)** — which Windows versions OTA offers it on, and the warning on Windows 10.
- [Developer tools](dev/DEVELOPER.md) · [Maintaining the documentation site](dev/DOCUMENTATION.md)
- [Health library boundary](design/health-library.md) — shared diagnostic rules, OTA presentation, and headless consumers.
- [Diagnostics reference](dev/DIAGNOSTICS.md) · [Futures / roadmap](dev/FUTURES.md) · [OTD suggestions](dev/OTD-SUGGESTIONS.md)

## Design docs

[Browse the design notes](design/README.md), including feature proposals,
implementation decisions, platform investigations, and coordinate-space specifications.
These are working and historical documents; use the user guides above for current usage.

## Other

- [Third-party notices](THIRD_PARTY_NOTICES.md)
- [Release notes](release-notes/README.md)
