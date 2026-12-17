using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>Where the tablet page's links lead: pages the shell owns.</summary>
public sealed record TabletPageLinks(Action OpenHotkeys, Action OpenPlugins);

// The tablet page's output tab (#1127): how the pen moves, how it presses, and which method carries it to Windows.
// The three are one decision (they are all one output mode in OTD, and each limits the others), so they are side by
// side with every choice in view. They used to be dropdowns on two different pages.
public partial class TabletDetailViewModel
{
    public ChoiceCardViewModel NormalMovementCard => _normalMovementCard ??= new("absolute", "Normal (Absolute)",
        "The pen maps 1:1 to the screen — good for artists.", SelectMovementCommand);
    public ChoiceCardViewModel MouseLikeMovementCard => _mouseLikeMovementCard ??= new("relative", "Mouse-like (Relative)",
        "The pen moves the cursor like a mouse — often used with games.", SelectMovementCommand);
    public ChoiceCardViewModel PressNormallyCard => _pressNormallyCard ??= new("pen", "Presses normally",
        "Works like an artist would expect, with pressure sensitivity and tilt.", SelectPressModeCommand);
    public ChoiceCardViewModel PressLikeMouseCard => _pressLikeMouseCard ??= new("mouse", "Presses like a mouse",
        "No pressure sensitivity or tilt.", SelectPressModeCommand);
    public ChoiceCardViewModel WindowsInkCard => _windowsInkCard ??= new("winink", PenOutputStatus.WindowsInkName,
        "The proven method. Needs the VMulti driver.", SelectPenMethodCommand);
    public ChoiceCardViewModel PenPointerCard => _penPointerCard ??= new("penpointer", PenOutputStatus.PenPointerName,
        "Needs no driver, but is newer. Absolute only, and pen buttons set to a mouse click or scroll don't work.",
        SelectPenMethodCommand);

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
    }

    /// <summary>Set by the shell; null where there is nowhere to go.</summary>
    public TabletPageLinks? Links { get; set; }

    [RelayCommand] private void OpenHotkeys() => Links?.OpenHotkeys();
    [RelayCommand] private void OpenPlugins() => Links?.OpenPlugins();
    [RelayCommand] private void OpenOutputTab() => RequestTab(TabletDetailTab.Output);

    /// <summary>The about tab's "set up as" rows: what the output tab is set to, read-only there.</summary>
    public IReadOnlyList<TabletFact> SetUpAsFacts =>
        SetUpAs(IsAbsoluteMode, DisableWindowsInk, PenMethod, CanDisableWindowsInk);

    internal static IReadOnlyList<TabletFact> SetUpAs(bool absolute, bool likeMouse, PenOutputBackend? method, bool onWindows)
    {
        var rows = new List<TabletFact> { new("Movement", absolute ? "Normal (Absolute)" : "Mouse-like (Relative)") };
        if (onWindows)
        {
            rows.Add(new("Pressing", likeMouse ? "Presses like a mouse" : "Presses normally"));
            rows.Add(new("Pen output", method switch
            {
                PenOutputBackend.VMultiWindowsInk => PenOutputStatus.WindowsInkName,
                PenOutputBackend.PenPointer => PenOutputStatus.PenPointerName,
                _ => "Off",
            }));
        }
        return rows;
    }

    /// <summary>The "what your apps get" rows: pressure, tilt and rotation, and what stands in the way of each.</summary>
    public IReadOnlyList<TabletFact> AppsGetFacts => AppsGet(PenMethod, DisablePressure, DisableTilt, DisableRotation, PenMethodReady);

    /// <remarks>Tilt and rotation depend on the pen too, and the tablet's specifications don't say whether it has
    /// them, so a yes is never a bare one.</remarks>
    internal static IReadOnlyList<TabletFact> AppsGet(PenOutputBackend? method, bool pressureOff, bool tiltOff, bool rotationOff,
        bool? ready = null)
    {
        const string off = "No, turned off on the pen page";
        // The sentence beside these rows says the PC isn't ready, so a yes here would contradict it.
        string yes = ready == false ? "Not yet, needs setting up" : "Yes";
        string ifReported = ready == false ? yes : "Yes, if your pen has it";
        return
        [
            new("Pressure", method == null ? "No" : pressureOff ? off : yes),
            new("Tilt", method == null ? "No" : tiltOff ? off : ifReported),
            new("Rotation", method is not { } m ? "No"
                : !PenOutput.SendsRotation(m) ? "No, needs Windows Pen Pointer"
                : rotationOff ? off : ifReported),
        ];
    }

    /// <summary>The sentence beside "what your apps get": why a choice above is dimmed, or whether this PC is ready
    /// for the method picked. Empty while that is still being checked.</summary>
    public string OutputStatus => OutputStatusFor(PenMethod, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported,
        PenMethodReady);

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
    internal static string OutputStatusFor(PenOutputBackend? method, bool relative, bool? penPointerSupported, bool? ready)
    {
        if (method == null) return "Pen output is off because pressing like a mouse sends clicks only.";
        bool windowsInk = method == PenOutputBackend.VMultiWindowsInk;
        // What is broken comes before what is dimmed.
        if (ready == false)
            return windowsInk
                ? "Windows Ink isn't ready on this PC, so your apps may get no pressure or tilt."
                : "Windows Pen Pointer isn't ready on this PC, so your apps may get no pressure or tilt.";
        if (windowsInk && penPointerSupported == false) return "This version of Windows can't run Windows Pen Pointer.";
        if (windowsInk && relative) return "Windows Pen Pointer is off because it works with Normal movement only.";
        if (ready == true)
            return windowsInk
                ? "Windows Ink is ready: the plugin and the VMulti driver are installed."
                : "Windows Pen Pointer is ready: its plugin is installed.";
        return "";
    }

    /// <summary>Show the saved output mode on the cards and in the lines under them.</summary>
    private void RefreshOutputTab()
    {
        bool penOutput = PenMethod != null;
        NormalMovementCard.Show(IsAbsoluteMode);
        MouseLikeMovementCard.Show(!IsAbsoluteMode);
        PressNormallyCard.Show(!DisableWindowsInk);
        PressLikeMouseCard.Show(DisableWindowsInk);
        WindowsInkCard.Show(PenMethod == PenOutputBackend.VMultiWindowsInk, penOutput);
        PenPointerCard.Show(PenMethod == PenOutputBackend.PenPointer, penOutput
            && CanSwitchPenMethod(PenOutputBackend.PenPointer, IsRelativeOutputMode, PenOutputMethod.PenPointerSupported));
        OnPropertyChanged(nameof(SetUpAsFacts));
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
