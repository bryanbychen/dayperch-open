// SPDX-License-Identifier: Apache-2.0
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dayperch.App;

internal enum Placement { Desktop, Normal, Topmost }

/// <summary>One transparent WPF window. All operations run on its dispatcher.</summary>
internal sealed class DesktopHost : IDisposable
{
    private const int ExStyle = -20, ToolWindow = 0x80, NoActivate = 0x08000000,
        Transparent = 0x20, Layered = 0x80000, TopmostStyle = 0x8;
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoZOrder = 0x0004,
        NoFocus = 0x0010, FrameChanged = 0x0020, NoOwnerZOrder = 0x0200;
    private static readonly nint Bottom = 1, Topmost = -1, NotTopmost = -2;
    private readonly Window _window;
    private readonly HwndSource _source;
    private readonly nint _hwnd;
    private DispatcherOperation? _pending;
    private bool _moving, _disposed;

    internal event Action<int, int>? PositionSaved;

    public string? LastError { get; private set; }
    public Placement Mode { get; private set; } = Placement.Normal;
    public bool IsClickThrough { get; private set; }

    public DesktopHost(Window window)
    {
        window.VerifyAccess();
        _window = window;
        _hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_hwnd)
            ?? throw new InvalidOperationException("DesktopHost requires an initialized window.");
        _source.AddHook(OnMessage);
        _window.SizeChanged += OnResize;
        _window.Closed += OnClosed;
    }

    private void OnResize(object sender, SizeChangedEventArgs e) => QueueFit();

    public void Apply(Placement placement, bool clickThrough)
    {
        _window.VerifyAccess();
        if (_disposed) return;
        LastError = null;
        int before = GetWindowLongW(_hwnd, ExStyle);
        if (before == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            Fail(nameof(GetWindowLongW));
            return;
        }
        if (clickThrough && (before & Layered) == 0)
        {
            LastError = "Click-through requires a layered window.";
            return;
        }

        int style = (before | NoActivate | ToolWindow) & ~Transparent;
        if (clickThrough) style |= Transparent;
        // SetLastError=true clears the previous error before the call on .NET.
        if (style != before && SetWindowLongW(_hwnd, ExStyle, style) == 0 &&
            Marshal.GetLastPInvokeError() != 0)
        {
            Fail(nameof(SetWindowLongW));
            return;
        }

        // WM_WINDOWPOSCHANGING runs synchronously inside SetWindowPos.
        var previous = Mode;
        Mode = placement;
        nint after = placement switch
        {
            Placement.Desktop => Bottom,
            Placement.Topmost => Topmost,
            _ => NotTopmost
        };
        if (!SetWindowPos(_hwnd, after, 0, 0, 0, 0,
                NoSize | NoMove | NoFocus | NoOwnerZOrder | FrameChanged))
        {
            Fail(nameof(SetWindowPos));
            Mode = previous;
            if (style != before) SetWindowLongW(_hwnd, ExStyle, before);
        }

        int actual = GetWindowLongW(_hwnd, ExStyle);
        if (actual == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            Fail(nameof(GetWindowLongW));
            return;
        }
        IsClickThrough = (actual & Transparent) != 0;
        if ((actual & (NoActivate | ToolWindow | Transparent)) !=
                (style & (NoActivate | ToolWindow | Transparent)) ||
            ((actual & TopmostStyle) != 0) != (placement == Placement.Topmost))
            LastError ??= "Window style verification failed.";
    }

    public void Recover()
    {
        _window.VerifyAccess();
        if (_disposed) return;
        LastError = null;
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        if (!_window.IsVisible) _window.Show();
        FitToWorkArea(reset: true, save: true);
    }

    public void Drag()
    {
        _window.VerifyAccess();
        if (_disposed || _moving || IsClickThrough || Mouse.LeftButton != MouseButtonState.Pressed)
            return;
        LastError = null;
        _moving = true;
        try { _window.DragMove(); }
        catch (InvalidOperationException) { LastError = "Drag unavailable."; }
        catch (Win32Exception ex) { LastError = $"DragMove ({ex.NativeErrorCode})"; }
        finally
        {
            _moving = false;
            if (LastError == null) FitToWorkArea(reset: false, snap: true, save: true);
            QueueFit();
        }
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case 0x0021: // WM_MOUSEACTIVATE. Keep the click, leave focus alone.
                handled = true;
                return 3; // MA_NOACTIVATE
            case 0x0046 when Mode == Placement.Desktop && lParam != 0:
                // WM_WINDOWPOSCHANGING. Keep a regular top-level HWND below applications.
                // The shell may still hide it during Show Desktop.
                var pos = Marshal.PtrToStructure<WindowPos>(lParam);
                if ((pos.Flags & NoZOrder) == 0)
                {
                    pos.After = Bottom;
                    pos.Flags |= NoFocus;
                    Marshal.StructureToPtr(pos, lParam, false);
                }
                break;
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x001A when wParam == 0x002F: // WM_SETTINGCHANGE / SPI_SETWORKAREA
            case 0x02E0: // WM_DPICHANGED. Let WPF finish scaling before constraining.
            case 0x0018 when wParam != 0: // WM_SHOWWINDOW
                QueueFit();
                break;
        }
        return 0;
    }

    private void QueueFit()
    {
        if (_disposed || _moving || _pending?.Status == DispatcherOperationStatus.Pending ||
            _window.Dispatcher.HasShutdownStarted) return;
        _pending = _window.Dispatcher.InvokeAsync(() =>
        {
            if (!_disposed && !_moving && _window.IsVisible && _window.WindowState == WindowState.Normal)
                FitToWorkArea(reset: false);
        }, DispatcherPriority.Background);
    }

    internal void RestorePosition(int x, int y) => FitToWorkArea(false, savedX: x, savedY: y);

    internal static System.Drawing.Point FittedPosition(System.Drawing.Rectangle work, int width, int height, int x, int y, int snap)
    {
        int right = Math.Max(work.Left, work.Right - width);
        int bottom = Math.Max(work.Top, work.Bottom - height);
        static int Fit(int value, int min, int max, int threshold)
        {
            value = Math.Clamp(value, min, max);
            if (value - min <= threshold) return min;
            if (max - value <= threshold) return max;
            return value;
        }
        return new(Fit(x, work.Left, right, snap), Fit(y, work.Top, bottom, snap));
    }

    private void FitToWorkArea(bool reset, bool snap = false, bool save = false, int? savedX = null, int? savedY = null)
    {
        // Monitor bounds, HWND bounds and SetWindowPos share physical coordinates under PMv2.
        nint monitor = MonitorFromWindow(_hwnd, 2); // MONITOR_DEFAULTTONEAREST
        if (monitor == 0 && savedX == null) { LastError = "No display available."; return; }
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (savedX == null && !GetMonitorInfoW(monitor, ref info)) { Fail(nameof(GetMonitorInfoW)); return; }
        if (!GetWindowRect(_hwnd, out var bounds)) { Fail(nameof(GetWindowRect)); return; }

        var work = savedX is int sx && savedY is int sy
            ? System.Windows.Forms.Screen.FromPoint(new(sx, sy)).WorkingArea
            : System.Drawing.Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        double scale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        int inset = (int)Math.Round(20 * scale);
        var position = FittedPosition(work, width, height, reset ? work.Right - width - inset : savedX ?? bounds.Left,
            reset ? work.Top + inset : savedY ?? bounds.Top, snap ? (int)Math.Round(16 * scale) : 0);
        if ((position.X != bounds.Left || position.Y != bounds.Top) &&
            !SetWindowPos(_hwnd, 0, position.X, position.Y, 0, 0, NoFocus | NoZOrder | NoSize))
        {
            Fail(nameof(SetWindowPos));
            return;
        }
        if (save) PositionSaved?.Invoke(position.X, position.Y);
    }

    private void Fail(string operation) => LastError = $"{operation} ({Marshal.GetLastPInvokeError()})";
    private void OnClosed(object? sender, EventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _window.VerifyAccess();
        _disposed = true;
        _pending?.Abort();
        _window.Closed -= OnClosed;
        _window.SizeChanged -= OnResize;
        if (!_source.IsDisposed) _source.RemoveHook(OnMessage);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
}
