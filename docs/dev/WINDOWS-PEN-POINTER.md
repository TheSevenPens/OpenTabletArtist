# Windows Pen Pointer support policy

**OpenTabletArtist offers Windows Pen Pointer on every Windows where the plugin can work, and says so
plainly where it works with a known cost.**

| Windows | Offered | Notes |
| --- | --- | --- |
| Windows 10 before version 1809 | No | Windows has neither call the plugin makes. |
| Windows 10, version 1809 to 22H2 (builds 17763 to 19045) | Yes, with a warning | No high-resolution pen positions. |
| Windows 11 without `CreateSyntheticPointerDevice2` (21H2, 22H2, 23H2, and 24H2 before the 2026 update) | No | The plugin makes the newer call and has no fallback. |
| Windows 11 with `CreateSyntheticPointerDevice2` (24H2 or later, with recent updates) | Yes | The recommended Windows for this method. |

Windows Ink with the VMulti driver stays the default method on every Windows, and the fallback wherever
Windows Pen Pointer isn't offered ([per-tablet-pen-output.md](../design/per-tablet-pen-output.md)).

## Why it is decided this way

OTA never calls Windows' pointer injection itself. The Windows Pen Pointer plugin does, and it picks one of
two Windows calls by build number (`PointerDevice.UseModernPointer` in VoiDPlugins, from plugin v0.5.6):

- **Build 22000 and later (Windows 11):** `CreateSyntheticPointerDevice2`. It gives the virtual pen a
  physical size, so the plugin can send high-resolution (HIMETRIC) positions. There is no fallback if
  Windows doesn't have the call.
- **Below build 22000 (Windows 10):** `CreateSyntheticPointerDevice`, in Windows since version 1809. The
  virtual pen has no size, so the plugin rounds every position to a whole screen pixel.

OTA's answer is only right if it follows the same rule, so the check is:

1. Read the Windows build.
2. Below 22000, ask whether `user32.dll` exports `CreateSyntheticPointerDevice`.
3. At 22000 or later, ask whether it exports `CreateSyntheticPointerDevice2`.

The build number picks the question; the export answers it. Within Windows 11 this is still a feature
test, which matters because the newer call arrived through an update, not with a version.

If the build can't be read, OTA says yes only when the newer call is there, no only when neither call is,
and otherwise "couldn't check". The older call alone could mean Windows 10, where it works, or an older
Windows 11, where it doesn't.

The code is `WindowsPointerCapability` in `OtdHealth.Collector`.

## The warning on Windows 10

On Windows 10 the method works, but strokes may look rougher in some apps, because pen positions are whole
pixels. Pressure, tilt, rotation, the eraser and pen buttons are sent the same way on both paths.

OTA says this in two places, in the same words:

- **Health:** `windows.penPointerLowResolution`. A suggestion while a connected tablet is on Windows Pen
  Pointer, and a note otherwise. It recommends Windows 11 version 24H2 or later with recent updates, or
  Windows Ink. It has no Fix button, because nothing is broken.
- **Tablet › basics:** a sentence under the configuration's dropdowns while the tablet is on Windows Pen
  Pointer, and a line on the Windows Pen Pointer choice so the cost is in view before it is picked.

Only the positions are mentioned. Other differences between the two calls don't change what an artist sees.

## What is and isn't verified

- Windows 11 26H2 (build 26300) with plugin v0.5.6: tested by us, end to end.
- Windows 10 22H2 (build 19045.7807): reported working by a user. Not tested by us.
- The rest of the table comes from the plugin's source and Microsoft's documentation of the two calls.

## When this needs revisiting

- The plugin changes which call it makes, or gains a fallback. Check `PointerDevice.cs` whenever the
  bundled plugin version changes.
- Microsoft brings `CreateSyntheticPointerDevice2` to Windows 10. The plugin would still make the older
  call there, so nothing changes until the plugin does.
