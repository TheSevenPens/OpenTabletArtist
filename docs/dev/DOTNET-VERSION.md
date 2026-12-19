# .NET version policy

**OpenTabletArtist targets the same .NET version as the OpenTabletDriver release it is built against.
Never an older one, and never a newer one.**

Today that is **.NET 10**: OpenTabletDriver moved to it in 0.6.8, and OTA followed.

## Why

Each OTA build is bound to, and tested against, one specific OpenTabletDriver build. The app compiles
against OpenTabletDriver's libraries from the `external/OpenTabletDriver` submodule, ships that release's
daemon, and loads our pen-dynamics plugin into it. The .NET version is part of that pairing. A release on
a different .NET version than OpenTabletDriver's would be a combination nobody has tested, and on Windows
it would also ask the user to install two runtimes instead of one.

## The rules

1. **Not behind.** When the OpenTabletDriver release we bundle moves to a new .NET version, OTA moves
   with it in the same change that bumps the submodule.
2. **Not ahead.** OTA makes no public release on a .NET version until an OpenTabletDriver release has
   completed its own move to that version and OTA is built against that release.
3. **Prototyping ahead is fine.** We may try a newer .NET version on a branch at any time, to find
   problems early or to see what it offers us. That work stays unreleased until rule 2 is met.

These rules apply to every future .NET version. For .NET 11, for example: we may prototype the move
soon, but no public OTA release targets .NET 11 until OpenTabletDriver has shipped a release on it.

## What moves together

A .NET version change touches all of these, and they change as one:

- `TargetFramework` in every project OTA ships or tests (`OpenTabletArtist`, `OtdInterop`, `OtdHealth`,
  `OtdHealth.Collector`, `plugins/OpenTabletArtist.Dynamics`, `tests/`, `tools/`). The exception is
  `tools/OtdLinuxSetup`, which is reference code outside the solution and is not built or shipped.
- the SDK version in `global.json`
- `dotnet-version` in `.github/workflows/build.yml` and `release.yml`
- the docs that name the version: [Building from source](BUILDING.md), [Architecture](ARCHITECTURE.md),
  and the install page of the user documentation, since the Windows build is framework-dependent and
  the user installs that runtime

OpenTabletDriver's own target is `FrameworkBase` in `external/OpenTabletDriver/Directory.Build.props`.
That is the value OTA matches.
