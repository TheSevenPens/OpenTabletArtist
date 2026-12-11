using OpenTabletDriver.Desktop.Reflection;
using OtdHealth;

namespace OpenTabletArtist.Domain;

/// <summary>A saved button binding that does not suit the tablet's current output mode (#1015).</summary>
public enum BindingHazard
{
    None,
    /// <summary>A mouse click under Windows Ink. The Windows Ink pointer sends the pen out of range and
    /// injects an OS click, which can interrupt a stroke.</summary>
    MouseClickUnderWindowsInk,
    /// <summary>Scroll under Windows Ink. The Windows Ink pointer cannot scroll, so the button does nothing.</summary>
    ScrollUnderWindowsInk,
    /// <summary>The Windows Ink plugin's own binding on a tablet that is not using Windows Ink; the plugin
    /// has no digitizer to talk to, so the button does nothing.</summary>
    WindowsInkBindingWithoutWindowsInk,
    /// <summary>A mouse click under Windows Pen Pointer. That output has no mouse buttons, so OTD drops the
    /// click (and logs that the output mode is incompatible): the button does nothing.</summary>
    MouseClickUnderPenPointer,
    /// <summary>Scroll under Windows Pen Pointer, which cannot scroll either.</summary>
    ScrollUnderPenPointer,
}

/// <summary>
/// Judges a saved binding against the output mode. State-based on purpose: it looks only at what is saved
/// now, so it catches a binding set in OTD's own UI exactly as it catches one set here, and it never
/// changes anything (#1015: preserve and warn).
/// </summary>
public static class BindingSafety
{
    /// <summary>True when the output mode path is one of the Windows Ink plugin's modes. Windows Pen Pointer is
    /// deliberately not included: its button and mouse behaviour differs, and is assessed separately
    /// (pass the method to <see cref="Assess(PluginSettingStore?, PenOutputBackend?)"/>).</summary>
    public static bool IsWindowsInkOutput(string? outputModePath) => PenOutput.IsWindowsInk(outputModePath);

    public static BindingHazard Assess(PluginSettingStore? store, bool outputIsWindowsInk) =>
        Assess(store, outputIsWindowsInk ? PenOutputBackend.VMultiWindowsInk : null);

    /// <param name="output">The tablet's pen-output method, from its output mode, or null for a mouse-like
    /// (non-pen) mode.</param>
    public static BindingHazard Assess(PluginSettingStore? store, PenOutputBackend? output)
    {
        var path = store?.Path;
        if (path == null) return BindingHazard.None;

        switch (output)
        {
            case PenOutputBackend.VMultiWindowsInk:
                if (path == AuxKeyBinding.MouseBindingPath) return BindingHazard.MouseClickUnderWindowsInk;
                if (path == AuxKeyBinding.MouseScrollBindingPath) return BindingHazard.ScrollUnderWindowsInk;
                return BindingHazard.None;
            case PenOutputBackend.PenPointer:
                if (path == AuxKeyBinding.MouseBindingPath) return BindingHazard.MouseClickUnderPenPointer;
                if (path == AuxKeyBinding.MouseScrollBindingPath) return BindingHazard.ScrollUnderPenPointer;
                break;
        }

        // The Windows Ink plugin's own binding only works on its own output mode.
        return path == PenSwitchBinding.WindowsInkButtonHandlerPath
            ? BindingHazard.WindowsInkBindingWithoutWindowsInk
            : BindingHazard.None;
    }

    /// <summary>The hazard for a binding the shortcut editor models, from its kind: a mouse click or scroll
    /// under a pen mode.</summary>
    public static BindingHazard Assess(AuxKind kind, PenOutputBackend? output) => (output, kind) switch
    {
        (PenOutputBackend.VMultiWindowsInk, AuxKind.Mouse) => BindingHazard.MouseClickUnderWindowsInk,
        (PenOutputBackend.VMultiWindowsInk, AuxKind.Scroll) => BindingHazard.ScrollUnderWindowsInk,
        (PenOutputBackend.PenPointer, AuxKind.Mouse) => BindingHazard.MouseClickUnderPenPointer,
        (PenOutputBackend.PenPointer, AuxKind.Scroll) => BindingHazard.ScrollUnderPenPointer,
        _ => BindingHazard.None,
    };

    /// <summary>A mouse click under either pen mode: the hazard a right click's one-click Barrel Switch fix
    /// answers.</summary>
    public static bool IsMouseClickUnderPenMode(BindingHazard hazard) =>
        hazard is BindingHazard.MouseClickUnderWindowsInk or BindingHazard.MouseClickUnderPenPointer;

    /// <summary>Plain-language explanation for the warning on a button, or null when there is nothing to
    /// say. No plugin jargon (#495); says what happens and what to do.</summary>
    public static string? Message(BindingHazard hazard) => hazard switch
    {
        BindingHazard.MouseClickUnderWindowsInk =>
            "This button sends a mouse click, which can interrupt your stroke in Windows Ink mode.",
        BindingHazard.ScrollUnderWindowsInk =>
            "Scrolling doesn't work in Windows Ink mode, so this button does nothing.",
        BindingHazard.WindowsInkBindingWithoutWindowsInk =>
            "This button uses a Windows Ink action, but this tablet isn't in Windows Ink mode, so it won't work.",
        BindingHazard.MouseClickUnderPenPointer =>
            "This button sends a mouse click, which doesn't work in Windows Pen Pointer mode, so it does nothing.",
        BindingHazard.ScrollUnderPenPointer =>
            "Scrolling doesn't work in Windows Pen Pointer mode, so this button does nothing.",
        _ => null,
    };

    /// <summary>A mouse right click: the one mouse binding whose intent has a Windows Ink equivalent
    /// (the Barrel Switch), so the only one offered a one-click fix.</summary>
    public static bool IsRightClick(PluginSettingStore? store) =>
        store?.Path == AuxKeyBinding.MouseBindingPath
        && string.Equals(AuxKeyBinding.ReadMouseButton(store), "Right", StringComparison.OrdinalIgnoreCase);
}
