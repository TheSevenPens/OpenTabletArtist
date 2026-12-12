// PEN TEST (temporary, #1085): a passive trace of the raw WM_POINTER messages reaching the main window,
// logged next to the position Avalonia's HIMETRIC conversion would produce and the routed pen events
// Avalonia actually raises. Never marks a message handled. Not for commit.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace OpenTabletArtist.Diagnostics;

internal static class PenTrace
{
    private const string LogPath = @"C:\Users\seven\AppData\Local\Temp\claude\s\285371719483\scratchpad\pen-trace.log";

    private static Win32Properties.CustomWndProcHookCallback? _hook;
    private static long _lastUpdateTick;
    private static int _lastX = int.MinValue, _lastY = int.MinValue;

    public static void Attach(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.WriteAllText(LogPath, ""); } catch { }
        Write("--- trace started; monitors:");
        foreach (var s in window.Screens.All)
            Write($"    screen bounds={s.Bounds} scaling={s.Scaling} primary={s.IsPrimary}");

        _hook = Hook;
        Win32Properties.AddWndProcHookCallback(window, _hook);

        // What Avalonia makes of it: routed pen events at the window, before anything can handle them.
        window.AddHandler(InputElement.PointerMovedEvent, (_, e) => Routed("MOVED", window, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) => Routed("PRESSED", window, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerReleasedEvent, (_, e) => Routed("RELEASED", window, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerExitedEvent, (_, e) => { if (e.Pointer.Type == PointerType.Pen) Write("  avalonia EXITED window"); }, RoutingStrategies.Direct, handledEventsToo: true);
    }

    private static long _lastRoutedTick;
    private static void Routed(string what, Window w, PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Pen) return;
        var now = Environment.TickCount64;
        if (what == "MOVED" && now - _lastRoutedTick < 60) return;
        _lastRoutedTick = now;
        var p = e.GetPosition(w);
        var screen = w.PointToScreen(p);
        Write($"  avalonia {what} client=({p.X:0},{p.Y:0}) screen=({screen.X},{screen.Y}) over={(e.Source as Control)?.GetType().Name}");
    }

    private static IntPtr Hook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        string? name = msg switch
        {
            0x0241 => "NCPOINTERUPDATE",
            0x0242 => "NCPOINTERDOWN",
            0x0243 => "NCPOINTERUP",
            0x0245 => "POINTERUPDATE",
            0x0246 => "POINTERDOWN",
            0x0247 => "POINTERUP",
            0x0249 => "POINTERENTER",
            0x024A => "POINTERLEAVE",
            0x024B => "POINTERACTIVATE",
            0x024C => "POINTERCAPTURECHANGED",
            _ => null,
        };
        if (name == null) return IntPtr.Zero;
        try { Trace(name, hWnd, msg, wParam); } catch (Exception ex) { Write($"trace error: {ex.Message}"); }
        return IntPtr.Zero; // passive: never handled
    }

    private static void Trace(string name, IntPtr hWnd, uint msg, IntPtr wParam)
    {
        uint id = (uint)(wParam.ToInt64() & 0xFFFF);
        GetPointerType(id, out int type);
        if (type != 3) return; // PT_PEN only

        if (!GetPointerInfo(id, out var pi)) { Write($"{name} id={id} GetPointerInfo failed {Marshal.GetLastWin32Error()}"); return; }

        // Throttle hover/move updates: log on 25+ px of travel or every 80 ms. Everything else always.
        if (msg is 0x0245 or 0x0241)
        {
            var now = Environment.TickCount64;
            int dx = pi.ptPixelLocation.X - _lastX, dy = pi.ptPixelLocation.Y - _lastY;
            if (dx * dx + dy * dy < 625 && now - _lastUpdateTick < 80) return;
            _lastUpdateTick = now;
        }
        _lastX = pi.ptPixelLocation.X; _lastY = pi.ptPixelLocation.Y;

        bool rectsOk = GetPointerDeviceRects(pi.sourceDevice, out var dev, out var disp);
        int devW = dev.R - dev.L, devH = dev.B - dev.T, dispW = disp.R - disp.L, dispH = disp.B - disp.T;
        string conv(POINT h) => devW == 0 || devH == 0 ? "n/a"
            : $"({(double)h.X * dispW / devW + disp.L:0},{(double)h.Y * dispH / devH + disp.T:0})";

        GetWindowRect(hWnd, out var wr);
        Write($"{name} id={id} flags=0x{pi.pointerFlags:X} pixel=({pi.ptPixelLocation.X},{pi.ptPixelLocation.Y}) pixelRaw=({pi.ptPixelLocationRaw.X},{pi.ptPixelLocationRaw.Y}) " +
              $"himetric=({pi.ptHimetricLocation.X},{pi.ptHimetricLocation.Y}) himetricRaw=({pi.ptHimetricLocationRaw.X},{pi.ptHimetricLocationRaw.Y}) " +
              $"conv(raw)={conv(pi.ptHimetricLocationRaw)} conv={conv(pi.ptHimetricLocation)} " +
              $"rectsOk={rectsOk} deviceRect=({dev.L},{dev.T},{dev.R},{dev.B}) displayRect=({disp.L},{disp.T},{disp.R},{disp.B}) " +
              $"target=0x{pi.hwndTarget.ToInt64():X} hwnd=0x{hWnd.ToInt64():X} device=0x{pi.sourceDevice.ToInt64():X} window=({wr.L},{wr.T},{wr.R},{wr.B})");
    }

    private static void Write(string s)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTER_INFO
    {
        public int pointerType; public uint pointerId; public uint frameId; public uint pointerFlags;
        public IntPtr sourceDevice; public IntPtr hwndTarget;
        public POINT ptPixelLocation; public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw; public POINT ptHimetricLocationRaw;
        public uint dwTime; public uint historyCount; public int InputData; public uint dwKeyStates;
        public ulong PerformanceCount; public int ButtonChangeType;
    }

    [DllImport("user32.dll")] private static extern bool GetPointerType(uint pointerId, out int pointerType);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetPointerInfo(uint pointerId, out POINTER_INFO info);
    [DllImport("user32.dll")] private static extern bool GetPointerDeviceRects(IntPtr device, out RECT pointerDeviceRect, out RECT displayRect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
}
