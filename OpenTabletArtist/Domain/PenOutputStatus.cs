using System.Collections.Generic;
using System.Linq;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.Domain;

/// <summary>One fact in a method's status block: a label, its value, and whether it is good (null: not
/// known yet, or not a pass/fail fact).</summary>
public sealed record PenOutputStatusLine(string Label, string Value, bool? Ok)
{
    /// <summary>Known bad: the page marks it.</summary>
    public bool IsProblem => Ok == false;
}

/// <summary>
/// What driver › plugins says about one pen-output method, on its plugin's card: whether it is ready to use, the
/// facts behind that, and which connected tablets use it. Read-only: each tablet picks its method on its own
/// basics tab, so this page only reports (docs/design/per-tablet-pen-output.md, decision 3).
/// </summary>
/// <param name="Name">The method's display name.</param>
/// <param name="Ready">True when everything it needs is in place; false when something is known missing;
/// null while the health check hasn't reported.</param>
/// <param name="Summary">One sentence: ready, or what is missing.</param>
/// <param name="Lines">Facts beyond the summary. Not whether the plugin is installed: its card says that itself.</param>
public sealed record PenOutputStatus(string Name, bool? Ready, string Summary,
    IReadOnlyList<PenOutputStatusLine> Lines, string Tablets)
{
    /// <summary>Something it needs is known missing: the page marks the summary.</summary>
    public bool NotReady => Ready == false;

    /// <summary>This version of Windows can't run the method, so nothing installed would help.</summary>
    public bool Unavailable { get; init; }

    /// <summary>The VMulti driver, for the method that needs it; null for one that needs no driver. Kept apart from
    /// <see cref="Lines"/> because it leads to the vmulti tab.</summary>
    public PenOutputStatusLine? Driver { get; init; }

    /// <summary>The method's own plugin. Not one of <see cref="Lines"/>, because on driver › plugins its card says it.</summary>
    public PenOutputStatusLine? Plugin { get; init; }

    public bool HasTablets => Tablets.Length > 0;

    public const string WindowsInkName = "Windows Ink (VMulti)";
    public const string PenPointerName = "Windows Pen Pointer";

    private const string Checking = "Checking...";

    /// <summary>What Windows Pen Pointer costs on a Windows where it works only through the older pointer call
    /// (Windows 10), in the one sentence the Health card and the tablet's basics tab share
    /// (docs/dev/WINDOWS-PEN-POINTER.md).</summary>
    /// <param name="version">" (22H2 (build 19045.7807))" style text, or "" to leave the version out.</param>
    public static string LowResolutionNote(string version = "") =>
        $"On this version of Windows{version}, Windows Pen Pointer can't send high-resolution pen positions, " +
        "so strokes may look rougher in some apps.";

    /// <summary>Both blocks from the health check, so the page and the Health cards read the same facts. A null
    /// snapshot (no report yet) reads as checking throughout.</summary>
    /// <param name="s">The snapshot with live observations merged in (<see cref="HealthService.EffectiveSnapshot"/>),
    /// so a virtual pen that failed after the last collection is already a blocker here.</param>
    /// <param name="vmulti">What the VMulti probe found beyond "installed": whether the driver is enabled and its
    /// control channel works. Null when there is no probe evidence, which leaves Windows Ink unknown rather than
    /// ready.</param>
    public static (PenOutputStatus WindowsInk, PenOutputStatus PenPointer) Describe(HealthSnapshot? s,
        VMultiStatus? vmulti = null) =>
        (WindowsInk(s, vmulti), PenPointer(s));

    public static PenOutputStatus WindowsInk(HealthSnapshot? s, VMultiStatus? vmulti = null)
    {
        var plugin = s?.WinInkInstalled;
        var installed = s?.VMultiInstalled;
        bool mismatch = plugin == true && s!.WinInkVersionMismatch;
        // Installed is the device node; Windows Ink needs the driver enabled with a working control channel too
        // (#1097). Known only when the VMulti probe completed; otherwise it is not assumed to work.
        bool? working = installed != true ? installed
            : vmulti is { Known: true } v ? v.Enabled && v.Functional
            : null;

        var driver = new PenOutputStatusLine("VMulti driver", installed != true ? Installed(installed)
            : working == true ? "Installed"
            : working == false ? (vmulti!.Enabled ? "Installed, not active" : "Installed but disabled")
            : "Installed, couldn't check it works", installed != true ? installed : working);

        bool? ready = plugin == false || mismatch || working == false ? false
            : plugin == true && working == true ? true
            : null;
        string summary;
        if (ready == true) summary = "Ready. Tablets set to Windows Ink get pressure and tilt.";
        else if (plugin == false && installed == false)
            summary = "Not ready: install the Windows Ink plugin and the VMulti driver.";
        else if (plugin == false) summary = "Not ready: install the Windows Ink plugin.";
        else if (mismatch) summary = "Not ready: the Windows Ink plugin isn't the version OTA expected. Reinstall it.";
        else if (installed == false) summary = "Not ready: install the VMulti driver.";
        else if (working == false)
            summary = vmulti!.Enabled
                ? "Not working: the VMulti driver is installed but not active."
                : "Not working: the VMulti driver is installed but disabled.";
        else if (s == null || plugin == null || installed == null || vmulti is null or { Check: VMultiCheck.Pending })
            summary = Checking;
        else summary = "Couldn't check whether the VMulti driver is working.";

        return new PenOutputStatus(WindowsInkName, ready, summary, [], TabletsOnWindowsInk(s))
            { Driver = driver, Plugin = PluginLine("Windows Ink plugin", plugin, mismatch) };
    }

    public static PenOutputStatus PenPointer(HealthSnapshot? s)
    {
        var supported = s?.PenPointerSupported;
        var plugin = s?.PenPointerInstalled;
        var failed = s?.PenPointerFailed == true;
        bool mismatch = plugin == true && s!.PenPointerVersionMismatch;
        var version = string.IsNullOrEmpty(s?.WindowsVersion) ? "" : $" ({s!.WindowsVersion})";

        var lines = new List<PenOutputStatusLine>
        {
            new("This version of Windows", s == null ? Checking : supported switch
            {
                true => "Can run it" + version,
                false => "Can't run it" + version,
                null => "Couldn't check",
            }, supported),
        };
        if (failed) lines.Add(new("Virtual pen", "Couldn't start", false));

        bool? ready = supported == false || plugin == false || failed || mismatch ? false
            : supported == true && plugin == true ? true : null;
        string summary;
        if (ready == true) summary = "Ready. Tablets set to Windows Pen Pointer get pressure and tilt, with no driver.";
        else if (supported == false) summary = "Not available: this version of Windows can't run it. Use Windows Ink.";
        else if (failed) summary = "Not working: Windows couldn't start its virtual pen. Installing Windows updates usually fixes this.";
        else if (plugin == false) summary = "Not ready: install the Windows Pen Pointer plugin.";
        else if (mismatch) summary = "Not ready: the Windows Pen Pointer plugin isn't the version OTA expected. Reinstall it.";
        else summary = s == null || plugin == null ? Checking : "Couldn't check whether this version of Windows can run it.";

        return new PenOutputStatus(PenPointerName, ready, summary, lines,
            TabletsOn(s, t => t.OutputModeIsPenPointer))
            { Unavailable = supported == false, Plugin = PluginLine("Pen Pointer plugin", plugin, mismatch) };
    }

    private static PenOutputStatusLine PluginLine(string label, bool? installed, bool mismatch) =>
        new(label, mismatch ? "Wrong version, reinstall it" : Installed(installed), mismatch ? false : installed);

    private static string Installed(bool? installed) => installed switch
    {
        true => "Installed",
        false => "Not installed",
        null => Checking,
    };

    /// <summary>The connected tablets on Windows Ink, which are also the ones that rely on the VMulti driver.</summary>
    public static string TabletsOnWindowsInk(HealthSnapshot? s) => TabletsOn(s, t => t.OutputModeIsWinInk);

    /// <summary>The connected tablets on a method, by name. Disconnected tablets are left out: the page is
    /// about what is in use now.</summary>
    private static string TabletsOn(HealthSnapshot? s, System.Func<TabletHealthSnapshot, bool> uses)
    {
        if (s == null) return "";
        return UsedBy(Names(s, uses)) is { Length: > 0 } used ? used : "No connected tablet uses it.";
    }

    /// <summary>The same tablets by name alone, for a sentence of its own; empty for none.</summary>
    public static string WindowsInkTabletNames(HealthSnapshot? s) =>
        s == null ? "" : string.Join(", ", Names(s, t => t.OutputModeIsWinInk));

    private static List<string> Names(HealthSnapshot s, System.Func<TabletHealthSnapshot, bool> uses) =>
        s.Tablets.Where(t => t.Detected && uses(t)).Select(t => t.Name).Distinct().ToList();

    /// <summary>"Used by …", or empty for no names.</summary>
    internal static string UsedBy(IReadOnlyCollection<string> names) =>
        names.Count == 0 ? "" : "Used by " + string.Join(", ", names) + ".";
}
