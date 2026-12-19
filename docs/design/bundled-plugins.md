# Bundled plugins: plan of record

**Status:** Plan of record, agreed 2026-12-18. Implemented on branch `plugins/bundled-only` and checked against
the running app the same day (see [Checked against the app](#checked-against-the-app)).

This is how OpenTabletArtist (OTA) installs, updates and checks the OpenTabletDriver (OTD) plugins it
depends on. The rule behind all of it: the plugin versions that run are the versions OTA was released
and tested with.

## Plugins OTA handles in a special way

OTA handles these three plugins in a special way. Every other plugin is left to the user.

1. **OpenTabletArtist Dynamics**: OTA's own filters (pressure curve, smoothing, anti-jitter, hover,
   calibration).
2. **Windows Ink**: pen output through VMulti.
3. **Windows Pen Pointer**: pen output with no extra driver.

## Plugins included as binaries in the OTA release

All three plugins are bundled in the OTA release zip on GitHub
(`OpenTabletArtist-v<version>-win-x64.zip`), each in its own folder under `BundledPlugins/`.

| Plugin | Folder in the zip | Where it comes from, when the release is built |
| --- | --- | --- |
| OpenTabletArtist Dynamics | `BundledPlugins/OpenTabletArtistDynamics/` | Built from OTA's own source (`plugins/OpenTabletArtist.Dynamics`) |
| Windows Ink | `BundledPlugins/WindowsInk/` | Downloaded by the release workflow from the OpenTabletDriver plugin repository, its SHA-256 checked |
| Windows Pen Pointer | `BundledPlugins/WindowsPenPointer/` | Downloaded by the release workflow from the OpenTabletDriver plugin repository, its SHA-256 checked |

Each plugin is put into the zip when the release is built, so a downloaded copy of OTA already holds
all three and needs no internet to have them. The release workflow (`.github/workflows/release.yml`)
refuses to publish a zip that is missing any of the three, and refuses a Windows Ink or Pen Pointer copy
that doesn't support the OpenTabletDriver version shipped beside it.

A development build has Dynamics (from the plugin's own build output) but no Windows Ink or Pen Pointer
bundle, so it installs neither. To try those paths locally, copy a plugin folder (its DLLs and
`metadata.json`) into `OpenTabletArtist/bin/<config>/net10.0/BundledPlugins/WindowsInk/` or
`.../WindowsPenPointer/`.

## When OTA connects to OTD's daemon

Every time OTA connects to its daemon, it installs any of the three plugins that is missing, all in one
step and all the same way. This happens when OTA starts up, and again every time it reconnects: after
OTA or the user restarted the daemon, or after it crashed or was stopped and was started again. OTA
doesn't start a daemon that stopped by itself: the daemon page says it isn't running and offers to start
it, and the check runs once it is.

The plugins go in `%LOCALAPPDATA%\OpenTabletDriver\Plugins\`, the standard OpenTabletDriver plugins
folder.

1. **OTA reads the daemon's settings, tablets and folder paths.** That is where it learns the plugins
   folder's location.
2. **OTA checks the plugins folder and installs any plugin that's missing, or replaces one the
   version policy below says to replace.** It copies each one from the release's `BundledPlugins/`
   folder:
   - OpenTabletArtist Dynamics
   - Windows Ink (Windows only)
   - Windows Pen Pointer (Windows only, and skipped on a Windows version known not to run it)
3. **If anything was installed, OTA asks the daemon to load the new plugins, then sends the settings
   again,** so the daemon rebuilds anything that needed them. If anything was replaced, OTA restarts
   the daemon instead: a plugin the daemon has already loaded only changes on a restart.
4. **OTA runs the Health check after installing,** so it never reports a plugin as missing that OTA
   was about to put in place.
5. **Only when a tablet is connected does OTA switch its pen output to the default method.** This is
   a separate step from installing.

Conditions:

- On the first connection on a PC, all three plugins get installed. On later connections the check
  normally finds them present and does nothing.
- OTA installs nothing into a daemon that it didn't start itself.
- Installing needs no tablet and no internet.

Code: `Services/BundledPluginSync.cs` (the step), `AppSession.EnsureBundledPluginsAsync` (when it
runs), `Domain/BundledPluginPolicy.cs` (the decisions).

## Plugin version policy

OTA only ever installs the plugin versions bundled in its release. Those are the versions OTA was
tested with, so they are the versions that run. OTA never downloads a newer plugin on its own.

| What's in the plugins folder | What OTA does |
| --- | --- |
| Nothing: the plugin is missing | Installs the bundled version on connect |
| The bundled version | Nothing |
| An older version that OTA itself installed from an earlier release | Replaces it with the bundled version on connect, then restarts the daemon |
| An older version that someone else put there | Health warning |
| A newer version than OTA bundled | Health warning: OTA was never tested with it |

To tell its own older copy from one someone else put there, OTA records which version of each plugin
it installed (in its own settings, `BundledPlugin:<folder>`). A plugin that matches that record is
OTA's own, so updating OTA updates its plugins with no warning.

A plugin with no record at all is treated as OTA's own. Before this plan, OTA installed Windows Ink and
Pen Pointer by itself, so on a PC upgrading from an earlier OTA the plugin in the folder is almost
always one OTA put there.

Dynamics is the exception to the warnings. It is OTA's own code and must match the app exactly, so any
copy that isn't byte-for-byte the bundled one is replaced with the bundled copy on connect, then the
daemon restarts. There is no warning, whoever put the other version there.

The plugins tab has no online update. Its Check for updates and Install update buttons for Windows Ink
and Windows Pen Pointer are removed, because they would install a version OTA was never tested with.
Its Install button installs the bundled version.

The Fix button on a plugin warning restores the bundled version, then restarts the daemon so it takes
effect. It works offline, because the copy is in the release.

### Fix and Review on the plugin warnings

Every Windows Ink and Windows Pen Pointer warning offers Review, and offers Fix as well wherever OTA can
restore the bundled version. This covers all three warnings: "not installed", "may be incompatible" and
"isn't the version OpenTabletArtist was tested with".

| Situation | Fix shown? | Review shown? |
| --- | --- | --- |
| OTA's own daemon, in a release build | Yes | Yes |
| A daemon OTA didn't start | No: OTA installs nothing into it | Yes |
| A build with no bundled copy, such as a development build | No: there is nothing to restore | Yes |

**Why Review sits beside Fix.** Fix acts straight away: it replaces the plugin and restarts the daemon.
Some people want to know exactly what a fix will do before letting OTA do it. Review opens the plugins
page, which shows the installed version, the version OTA was tested with, and the same Install or Restore
action that Fix would run. From there they can understand the change and make it themselves, or come back
and press Fix.

The Dynamics plugin has no such warning: OTA restores it silently on every connection.

A user who wants a newer plugin gets it in a new OTA release. If users report a problem fixed by a
newer plugin, the answer is a new release that bundles it.

A replace happens at most once per plugin each time OTA runs. If the folder still doesn't hold the
bundled version after a replace and restart, OTA leaves it and Health reports it, rather than
restarting the daemon over and over.

## When plugin files are deleted while OTA is running

Nothing breaks. If someone deletes any of the three plugins from the plugins folder while OTA and its
daemon are running, the pen, pressure and OTA's filters keep working.

- **The daemon has already loaded them.** OpenTabletDriver reads each plugin DLL into memory when it
  loads plugins (`LoadFromStream` in `DesktopPluginContext`), and keeps using that copy.
- **The files aren't locked.** Because the daemon reads the DLL into memory instead of running it from
  the file, Windows lets the files be deleted.
- **A missing file matters only when the daemon loads plugins again.** That normally means a daemon
  restart, and a restart is a new connection. OTA's check on every connection puts any missing plugin
  back.

A plugin reload without a restart doesn't drop a deleted plugin either. The reload only adds plugins
whose folders are new: it skips any plugin already loaded and never removes one, even if its folder is
gone (`DesktopPluginManager.Load` in OpenTabletDriver).

What the user may see: the Health page can show Windows Ink or Windows Pen Pointer as not installed
until the next connection puts it back.

## When the daemon restarts and a plugin file is missing

OTA puts the plugin back and rebuilds everything it provides, within seconds of the reconnect. The same
steps apply to all three plugins.

1. **The daemon starts without the plugin.** It applies its saved settings, and anything that needs the
   missing plugin is skipped:
   - **Dynamics missing:** OTA's filters are off. The pen works, but without them.
   - **Windows Ink or Pen Pointer missing:** a tablet set to that output has no pen output.
2. **OTA connects to the daemon** and reads its settings, tablets and folder paths.
3. **OTA puts the plugin back.** It copies it from the release's `BundledPlugins/` folder. This needs no
   tablet and no internet.
4. **OTA asks the daemon to load the plugin.**
5. **OTA sends the settings to the daemon again.** The daemon rebuilds everything from them, with the
   plugin present.

## When OTA refreshes its status of the daemon

Each refresh re-reads the daemon's settings, its connected tablets and its folders, then re-runs the
Health check. In the code this is `AppSession.LoadDataAsync`.

| Type | Event or timer | Notes |
| --- | --- | --- |
| Event | OTA connects to the daemon | At startup, and on every reconnect, for example after the daemon crashed or was restarted |
| Event | A tablet is plugged in or unplugged | The daemon tells OTA straight away. A PC waking from sleep counts too, because tablets reappear. |
| Event | A new tablet shows up | OTA refreshes once more to pick up the profile the daemon has just created for it, for example the first time you plug in a tablet OTA hasn't seen |
| Event | You switch back to OTA's window | At most about once a second. The main way OTA notices settings changed in the OpenTabletDriver app. |
| Event | You refresh | For example, Reconnect while OTA is already connected, or OTA re-reading settings after the daemon's settings changed underneath it |
| Timer | Every 30 seconds | Runs only while connected. Catches a missed plug or unplug notice, settings changed outside OTA while its window isn't in front, a failed settings save to retry, and Health changes that send no notice, such as VMulti installed outside OTA. |

Installing plugins happens only when OTA connects to the daemon. The other refreshes only report what's
in the plugins folder.

## Checked against the app

On 2026-12-18 a development build with the release's Windows Ink (v0.5.5) and Pen Pointer (v0.5.6) bundles
staged next to it was run against the real plugins folder, with a Wacom PTH-660 connected. Each case did
what this document says:

| Case | What happened |
| --- | --- |
| Empty plugins folder, OTA starts | All three installed, versions recorded, no daemon restart. The daemon had started without the Windows Ink output mode; after the load and resend the tablet was back on Windows Ink Absolute Mode. |
| All three plugin folders deleted while OTA runs | Nothing happened until the next connection. |
| Daemon then restarted, with a filter from the Dynamics plugin on the tablet | All three put back and loaded. The resend brought back both the tablet's output mode and the filter. |
| Older version that OTA recorded | Replaced, and the daemon restarted. |
| Older version, record says another | Left in place. Health showed the Recommendation card with Fix; Fix put the bundled version back and restarted the daemon, and the card went away. |
| Newer version, record says another | Left in place and reported. |
| No record, and a modified Dynamics | Both replaced, with one daemon restart and no warning. |
| A plugin missing at startup | No "not installed" card appeared while the connect step ran. That window is about a second, so a unit test holds it as well. |
