using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>Where the tablet page's links lead: pages the shell owns.</summary>
public sealed record TabletPageLinks(Action OpenHotkeys);

// The tablet page's basics tab (#1127): how the pen moves, how it presses, and which method carries it to Windows.
// The three are one decision (they are all one output mode in OTD, and each limits the others), so they are side by
// side with every choice in view. They used to be dropdowns on two different pages.
public partial class TabletDetailViewModel
{
    public ChoiceCardViewModel NormalMovementCard => _normalMovementCard ??= new("absolute", "Normal (Absolute)",
        "The pen maps 1:1 to the screen — good for artists.", SelectMovementCommand);
    public ChoiceCardViewModel MouseLikeMovementCard => _mouseLikeMovementCard ??= new("relative", "Mouse-like (Relative)",
        "The pen moves the cursor like a mouse — often used with games.", SelectMovementCommand);
    public ChoiceCardViewModel PressNormallyCard => _pressNormallyCard ??= new("pen", "Normal (Pressure)",
        "Works like an artist would expect, with pressure sensitivity and tilt.", SelectPressModeCommand);
    public ChoiceCardViewModel PressLikeMouseCard => _pressLikeMouseCard ??= new("mouse", "Mouse-like (Click)",
        "A press is a plain mouse click, with no pressure or tilt.", SelectPressModeCommand);
    public ChoiceCardViewModel WindowsInkCard => _windowsInkCard ??= new("winink", PenOutputStatus.WindowsInkName,
        "The proven method.", SelectPenMethodCommand,
        ["Requires VMulti: Yes", "Movement: Normal and Mouse-like", "Rotation: No"]);
    public ChoiceCardViewModel PenPointerCard => _penPointerCard ??= new("penpointer", PenOutputStatus.PenPointerName,
        "The new method.", SelectPenMethodCommand, PenPointerNotes(PenOutputMethod.PenPointerLowResolution));

    /// <summary>The card's bullet points. On a Windows where the method has no high-resolution positions it says
    /// so, so the cost is in view before the method is picked.</summary>
    internal static IReadOnlyList<string> PenPointerNotes(bool lowResolution) =>
    [
        "Requires VMulti: No", "Movement: Normal only", "Rotation: Yes",
        .. lowResolution ? new[] { "High-resolution positions: No (needs Windows 11)" } : [],
    ];

    // Made on first use, because each needs its command, which a field initializer can't reach.
    private ChoiceCardViewModel? _normalMovementCard, _mouseLikeMovementCard, _pressNormallyCard, _pressLikeMouseCard,
        _windowsInkCard, _penPointerCard;

    /// <summary>The method this tablet is on, or null when it is on no pen mode (no pressure or tilt).</summary>
    public PenOutputBackend? PenMethod => PenOutput.BackendOf(OutputModePath);

    /// <summary>Whether this PC is set up for each method: driver › plugins' own facts. Set by the shell; null in a
    /// test or dialog that has none, and then the tab says nothing about readiness.</summary>
    [ObservableProperty] private PenOutputStatusViewModel? _pcPenOutput;

    partial void OnPcPenOutputChanged(PenOutputStatusViewModel? oldValue, PenOutputStatusViewModel? newValue)
    {
        if (oldValue != null) oldValue.PropertyChanged -= OnPcPenOutputStatusChanged;
        if (newValue != null) newValue.PropertyChanged += OnPcPenOutputStatusChanged;
        NotifyOutputStatus();
    }

    private void OnPcPenOutputStatusChanged(object? sender, PropertyChangedEventArgs e) => NotifyOutputStatus();

    private void NotifyOutputStatus()
    {
        OnPropertyChanged(nameof(OutputStatus));
        OnPropertyChanged(nameof(HasOutputStatus));
        OnPropertyChanged(nameof(AppsGetFacts));
        OnPropertyChanged(nameof(OutputSetupFacts));
        OnPropertyChanged(nameof(HasOutputSetupFacts));
    }

    /// <summary>Set by the shell; null where there is nowhere to go.</summary>
    public TabletPageLinks? Links { get; set; }

    [RelayCommand] private void OpenHotkeys() => Links?.OpenHotkeys();

    /// <summary>The "features" rows: what apps get from the configuration, and what stands in the way of each.</summary>
    public IReadOnlyList<TabletFact> AppsGetFacts =>
        AppsGet(PenMethod, DisablePressure, DisableTilt, DisableRotation, PenMethodReady, IsRelativeOutputMode);

    /// <summary>The highest pressure each method sends to Windows, read from the plugins themselves: Windows Ink sends
    /// 0 to 8191 through VMulti, and Windows Pen Pointer 0 to 1024, the range of Windows' pointer pen pressure
    /// (docs/design/windows-pen-pointer.md). Either way the tablet's own levels are scaled onto it.</summary>
    internal static int MaxPressureSent(PenOutputBackend method) => method == PenOutputBackend.PenPointer ? 1024 : 8191;

    /// <remarks>
    /// Each row says what one configuration choice changes, so someone can see what the choices cost:
    /// <list type="bullet">
    /// <item>pressure, its range, tilt, rotation and the eraser come only with a pen output method;</item>
    /// <item>pen buttons reach apps as the pen's own buttons under either method, but only Windows Ink can also send
    /// mouse clicks from them (BindingSafety); pressing like a mouse makes them plain clicks;</item>
    /// <item>Mouse-like movement isn't available on Windows Pen Pointer (CanSwitchPenMethod);</item>
    /// <item>the display mapping, and calibration with it, applies to Normal movement only.</item>
    /// </list>
    /// Tilt and rotation also depend on the pen, which the app can't see, but a plain yes reads better than one
    /// hedged on every row: it says what the method sends.
    /// </remarks>
    internal static IReadOnlyList<TabletFact> AppsGet(PenOutputBackend? method, bool pressureOff, bool tiltOff, bool rotationOff,
        bool? ready = null, bool relative = false)
    {
        const string off = "No, turned off on the pen page";
        // The sentence beside these rows says the PC isn't ready, so a yes here would contradict it.
        bool notReady = ready == false;
        string yes = notReady ? "Not yet, needs setting up" : "Yes";
        return
        [
            new("Pressure", method == null ? "No" : pressureOff ? off : yes),
            new("Pressure range", method is not { } sent || pressureOff ? "None" : $"0 to {MaxPressureSent(sent)}"),
            new("Tilt", method == null ? "No" : tiltOff ? off : yes),
            new("Rotation", method is not { } m ? "No"
                : !PenOutput.SendsRotation(m) ? "No (needs Windows Pen Pointer)"
                : rotationOff ? off : yes),
            new("Eraser", method == null ? "No" : yes),
            new("Pen buttons", method switch
            {
                null => "Mouse clicks only",
                _ when notReady => yes,
                PenOutputBackend.PenPointer => "Yes, but not as mouse clicks",
                _ => "Yes, and as mouse clicks",
            }),
            new("Mouse-like movement", method == PenOutputBackend.PenPointer ? "No (needs Windows Ink)" : "Yes"),
            new("Display mapping", relative ? "No (needs Normal movement)" : "Yes"),
        ];
    }

    /// <summary>What the picked method rests on, each with its state: its plugin, its driver if it needs one, and
    /// anything else that is wrong. On Windows Ink, also the Pen Pointer plugin, the method rotation needs. On no
    /// method, both plugins and the driver, none of them in use: the section stays put when Pressing changes, where
    /// it used to vanish and look like a fault.</summary>
    public IReadOnlyList<PenOutputStatusLine> OutputSetupFacts => PenMethod switch
    {
        PenOutputBackend.VMultiWindowsInk => OutputSetup(PcPenOutput?.WindowsInk, PcPenOutput?.PenPointer),
        PenOutputBackend.PenPointer => OutputSetup(PcPenOutput?.PenPointer),
        _ => OutputSetupUnused(PcPenOutput?.WindowsInk, PcPenOutput?.PenPointer),
    };

    public bool HasOutputSetupFacts => OutputSetupFacts.Count > 0;

    /// <remarks>OTD loads every installed plugin; there is no switch to enable one. "In use" means the tablet is on its output mode.
    /// <paramref name="other"/> is the method the tablet isn't on: its plugin is shown as installed or not, never as
    /// in use, and never marked as a problem, since this tablet doesn't need it.</remarks>
    internal static IReadOnlyList<PenOutputStatusLine> OutputSetup(PenOutputStatus? status, PenOutputStatus? other = null)
    {
        var facts = new List<PenOutputStatusLine>();
        if (status?.Plugin is { } plugin)
            facts.Add(plugin.Ok == true ? plugin with { Value = "Installed, in use" } : plugin);
        // The other plugin straight after this one, so the two plugins read together; the driver comes after them.
        if (other != null && UnusedPlugin(other) is { } otherPlugin) facts.Add(otherPlugin);
        if (status?.Driver is { } driver) facts.Add(driver);
        if (status != null) facts.AddRange(status.Lines.Where(l => l.IsProblem));
        return facts;
    }

    /// <summary>The same rows for a tablet on no method (Pressing set to Mouse-like): both plugins, then the driver.
    /// Nothing is in use and nothing is marked as a problem, since this tablet needs none of it.</summary>
    internal static IReadOnlyList<PenOutputStatusLine> OutputSetupUnused(PenOutputStatus? windowsInk, PenOutputStatus? penPointer)
    {
        var facts = new List<PenOutputStatusLine>();
        if (windowsInk != null && UnusedPlugin(windowsInk) is { } ink) facts.Add(ink);
        if (penPointer != null && UnusedPlugin(penPointer) is { } pointer) facts.Add(pointer);
        if (windowsInk?.Driver is { } driver)
            facts.Add(driver with { Value = driver.Ok == true ? driver.Value + ", not in use" : driver.Value, Ok = null });
        return facts;
    }

    /// <summary>A method's plugin as a tablet that isn't on that method sees it: installed or not, never a problem.</summary>
    private static PenOutputStatusLine? UnusedPlugin(PenOutputStatus status) => status.Plugin is not { } plugin ? null
        : plugin with
        {
            Value = status.Unavailable ? "This Windows can't run it"
                : plugin.Ok == true ? "Installed, not in use"
                : plugin.Value,
            Ok = null,
        };

    /// <summary>The sentence under the configuration's dropdowns: why one of them is off or dimmed, or that this PC isn't ready
    /// for the method picked. Empty when there is nothing to explain.</summary>
    public string OutputStatus => OutputStatusFor(PenMethod, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported,
        PenMethodReady, PenOutputMethod.PenPointerLowResolution);

    /// <summary>Whether this PC has what the picked method needs; null when off or not checked yet.</summary>
    private bool? PenMethodReady => PenMethod switch
    {
        PenOutputBackend.VMultiWindowsInk => PcPenOutput?.WindowsInk.Ready,
        PenOutputBackend.PenPointer => PcPenOutput?.PenPointer.Ready,
        _ => null,
    };

    public bool HasOutputStatus => OutputStatus.Length > 0;

    /// <summary>The rule behind <see cref="OutputStatus"/>, pure so it can be tested.</summary>
    /// <param name="ready">Whether the PC has what the method needs; null when it isn't known.</param>
    /// <param name="lowResolution">Windows Pen Pointer works on this Windows without high-resolution positions.</param>
    internal static string OutputStatusFor(PenOutputBackend? method, bool relative, bool? penPointerSupported, bool? ready,
        bool lowResolution = false)
    {
        if (method == null) return "Pen output is off because Pressing is set to Mouse-like (Click).";
        bool windowsInk = method == PenOutputBackend.VMultiWindowsInk;
        // What is broken comes before what is dimmed.
        if (ready == false)
            return windowsInk
                ? "Windows Ink isn't ready on this PC, so your apps may get no pressure or tilt. Set it up on the driver page."
                : "Windows Pen Pointer isn't ready on this PC, so your apps may get no pressure or tilt. Set it up on the driver page.";
        // The same words as the Health card, where the choice is made.
        if (!windowsInk && lowResolution) return PenOutputStatus.LowResolutionNote() + " Windows 11 doesn't have this limit.";
        if (windowsInk && penPointerSupported == false) return "This version of Windows can't run Windows Pen Pointer.";
        if (windowsInk && relative) return "Windows Pen Pointer is off because it works with Normal movement only.";
        return "";
    }

    /// <summary>Show the saved output mode on the cards and in the lines under them.</summary>
    private void RefreshOutputChoices()
    {
        bool penOutput = PenMethod != null;
        NormalMovementCard.Show(IsAbsoluteMode);
        MouseLikeMovementCard.Show(!IsAbsoluteMode);
        PressNormallyCard.Show(!DisableWindowsInk);
        PressLikeMouseCard.Show(DisableWindowsInk);
        WindowsInkCard.Show(PenMethod == PenOutputBackend.VMultiWindowsInk, penOutput);
        PenPointerCard.Show(PenMethod == PenOutputBackend.PenPointer, penOutput
            && CanSwitchPenMethod(PenOutputBackend.PenPointer, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported));
        NotifyOutputStatus();
    }

    /// <summary>Whether a pick of <paramref name="target"/> can apply: Windows Pen Pointer needs a Windows
    /// that may run it (unknown is allowed, as auto-setup allows it) and an absolute tablet.</summary>
    internal static bool CanSwitchPenMethod(PenOutputBackend target, bool relative, bool? penPointerSupported) =>
        target != PenOutputBackend.PenPointer || (!relative && penPointerSupported != false);

    /// <summary>User picked a method. Keeps the movement direction; turns pen mode on when the tablet was on none.
    /// Never re-applies the method it is already on.</summary>
    [RelayCommand]
    private async Task SelectPenMethod(string key)
    {
        var target = key == "penpointer" ? PenOutputBackend.PenPointer : PenOutputBackend.VMultiWindowsInk;
        if (PenMethod == target) return;
        if (!CanSwitchPenMethod(target, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported)) return;
        await SetOutputMode(ModePath(!IsRelativeOutputMode, disablePenOutput: false, target));
    }
}
