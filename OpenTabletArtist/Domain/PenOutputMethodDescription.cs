using OtdHealth;

namespace OpenTabletArtist.Domain;

/// <summary>
/// What the Output tab (Advanced) says about the pen input method: which method is in use, why, and a warning when
/// the user forced a method this PC can't run. Pure, so every combination is testable without Windows.
/// See docs/design/windows-pen-pointer.md, section 6.
/// </summary>
/// <param name="Method">The method in use, as a name ("Windows Pen Pointer", "VMulti + Windows Ink").</param>
/// <param name="Reason">Why it was chosen, in one sentence.</param>
/// <param name="Warning">A problem with the choice, or null.</param>
public sealed record PenOutputMethodDescription(string Method, string Reason, string? Warning)
{
    /// <summary>The display name of a method.</summary>
    public static string NameOf(PenOutputBackend backend) => backend switch
    {
        PenOutputBackend.PenPointer => "Windows Pen Pointer",
        _ => "VMulti + Windows Ink",
    };

    /// <param name="preference">The user's choice.</param>
    /// <param name="penPointerSupported">Whether Windows supports Pen Pointer, or null when it couldn't be checked.</param>
    /// <param name="windowsVersion">The Windows version for display (e.g. "24H2 (build 26100.4061)"), or "".</param>
    public static PenOutputMethodDescription Describe(PenOutputPreference preference, bool? penPointerSupported,
        string windowsVersion)
    {
        var backend = PenOutputChoice.Resolve(preference, penPointerSupported);
        var method = NameOf(backend);
        var onThis = string.IsNullOrEmpty(windowsVersion) ? "" : $" ({windowsVersion})";

        if (preference != PenOutputPreference.Automatic)
        {
            string? warning = backend == PenOutputBackend.PenPointer && penPointerSupported == false
                ? $"This version of Windows{onThis} can't run Windows Pen Pointer, so pens will have no pressure or tilt. Choose Automatic to use VMulti."
                : null;
            return new PenOutputMethodDescription(method, "You chose this method below.", warning);
        }

        return penPointerSupported switch
        {
            true => new PenOutputMethodDescription(method,
                $"This version of Windows{onThis} supports Windows Pen Pointer, so no extra driver is needed.", null),
            false => new PenOutputMethodDescription(method,
                $"This version of Windows{onThis} needs the VMulti driver for pressure and tilt.", null),
            null => new PenOutputMethodDescription(method,
                "Couldn't check what this version of Windows supports, so the VMulti driver is used.", null),
        };
    }
}
