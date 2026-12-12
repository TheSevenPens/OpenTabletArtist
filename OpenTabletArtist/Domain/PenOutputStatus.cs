using System.Collections.Generic;
using System.Linq;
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
/// What ADVANCED → PLUGINS (its pen-output column) says about one pen-output method: whether it is ready to use, the facts
/// behind that, and which connected tablets use it. Read-only: each tablet picks its method on its own About
/// tab, so this page only reports (docs/design/per-tablet-pen-output.md, decision 3).
/// </summary>
/// <param name="Name">The method's display name.</param>
/// <param name="Ready">True when everything it needs is in place; false when something is known missing;
/// null while the health check hasn't reported.</param>
/// <param name="Summary">One sentence: ready, or what is missing.</param>
public sealed record PenOutputStatus(string Name, bool? Ready, string Summary,
    IReadOnlyList<PenOutputStatusLine> Lines, string Tablets)
{
    /// <summary>Something it needs is known missing: the page marks the summary.</summary>
    public bool NotReady => Ready == false;

    public bool HasTablets => Tablets.Length > 0;

    public const string WindowsInkName = "Windows Ink (VMulti)";
    public const string PenPointerName = "Windows Pen Pointer";

    private const string Checking = "Checking...";

    /// <summary>Both blocks from the latest health snapshot, so the page and the Health cards read the same
    /// facts. A null snapshot (no report yet) reads as checking throughout.</summary>
    public static (PenOutputStatus WindowsInk, PenOutputStatus PenPointer) Describe(HealthSnapshot? s) =>
        (WindowsInk(s), PenPointer(s));

    public static PenOutputStatus WindowsInk(HealthSnapshot? s)
    {
        var plugin = s?.WinInkInstalled;
        var vmulti = s?.VMultiInstalled;
        var lines = new List<PenOutputStatusLine>();
        if (plugin != true) lines.Add(new("Windows Ink plugin", Installed(plugin), plugin));
        lines.Add(new("VMulti driver", Installed(vmulti), vmulti));

        bool? ready = plugin == false || vmulti == false ? false : plugin == true && vmulti == true ? true : null;
        var summary = ready switch
        {
            true => "Ready. Tablets set to Windows Ink get pressure and tilt.",
            null => Checking,
            _ => (plugin, vmulti) switch
            {
                (false, false) => "Not ready: install the Windows Ink plugin below and the VMulti driver on ADVANCED → DRIVERS.",
                (false, _) => "Not ready: install the Windows Ink plugin below.",
                _ => "Not ready: install the VMulti driver on ADVANCED → DRIVERS.",
            },
        };
        return new PenOutputStatus(WindowsInkName, ready, summary, lines,
            TabletsOn(s, t => t.OutputModeIsWinInk));
    }

    public static PenOutputStatus PenPointer(HealthSnapshot? s)
    {
        var supported = s?.PenPointerSupported;
        var plugin = s?.PenPointerInstalled;
        var failed = s?.PenPointerFailed == true;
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
        // The plugin doesn't matter on a Windows that can't run it, so it isn't listed there.
        if (supported != false && plugin != true) lines.Add(new("Windows Pen Pointer plugin", Installed(plugin), plugin));
        if (failed) lines.Add(new("Virtual pen", "Couldn't start", false));

        bool? ready = supported == false || plugin == false || failed ? false
            : supported == true && plugin == true ? true : null;
        string summary;
        if (ready == true) summary = "Ready. Tablets set to Windows Pen Pointer get pressure and tilt, with no driver.";
        else if (supported == false) summary = "Not available: this version of Windows can't run it. Use Windows Ink.";
        else if (failed) summary = "Not working: Windows couldn't start its virtual pen. Installing Windows updates usually fixes this.";
        else if (plugin == false) summary = "Not ready: install the Windows Pen Pointer plugin below.";
        else summary = s == null || plugin == null ? Checking : "Couldn't check whether this version of Windows can run it.";

        return new PenOutputStatus(PenPointerName, ready, summary, lines,
            TabletsOn(s, t => t.OutputModeIsPenPointer));
    }

    // A plugin's line only says it is missing, or not known yet. Installed, it is already in the installed-plugins
    // list beside this column, so saying it again here only repeated that list.
    private static string Installed(bool? installed) => installed switch
    {
        true => "Installed",
        false => "Not installed",
        null => Checking,
    };

    /// <summary>The connected tablets on a method, by name. Disconnected tablets are left out: the page is
    /// about what is in use now.</summary>
    private static string TabletsOn(HealthSnapshot? s, System.Func<TabletHealthSnapshot, bool> uses)
    {
        if (s == null) return "";
        var names = s.Tablets.Where(t => t.Detected && uses(t)).Select(t => t.Name).Distinct().ToList();
        return names.Count == 0 ? "No connected tablet uses it." : "Used by " + string.Join(", ", names) + ".";
    }
}
