// SPDX-License-Identifier: Apache-2.0
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Dayperch.App;

internal sealed class CaptionButton : Button
{
    public static readonly DependencyProperty HoverAmountProperty =
        DependencyProperty.Register(nameof(HoverAmount), typeof(double), typeof(CaptionButton), new PropertyMetadata(0.0));
    public static readonly DependencyProperty PointerHotProperty =
        DependencyProperty.Register(nameof(PointerHot), typeof(bool), typeof(CaptionButton), new PropertyMetadata(false));
    public static readonly DependencyProperty IsCloseProperty =
        DependencyProperty.Register(nameof(IsClose), typeof(bool), typeof(CaptionButton), new PropertyMetadata(false));
    public static readonly DependencyProperty HighContrastProperty =
        DependencyProperty.Register(nameof(HighContrast), typeof(bool), typeof(CaptionButton),
            new PropertyMetadata(false, (d, _) => ((CaptionButton)d).RefreshHover()));

    public double HoverAmount { get => (double)GetValue(HoverAmountProperty); set => SetValue(HoverAmountProperty, value); }
    public bool PointerHot { get => (bool)GetValue(PointerHotProperty); set => SetValue(PointerHotProperty, value); }
    public bool IsClose { get => (bool)GetValue(IsCloseProperty); set => SetValue(IsCloseProperty, value); }
    public bool HighContrast { get => (bool)GetValue(HighContrastProperty); set => SetValue(HighContrastProperty, value); }
    private bool _nativeHover;

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); RefreshHover(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); RefreshHover(); }
    internal void SetNativeHover(bool active)
    {
        if (_nativeHover == active) return;
        _nativeHover = active;
        RefreshHover();
    }

    private void RefreshHover()
    {
        PointerHot = IsMouseOver || _nativeHover;
        double target = PointerHot ? HighContrast ? 1 : IsClose ? .23 : .16 : 0;
        if (HighContrast || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(HoverAmountProperty, null);
            HoverAmount = target;
        }
        else
        {
            var current = HoverAmount;
            HoverAmount = target;
            BeginAnimation(HoverAmountProperty, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(125))
                { FillBehavior = FillBehavior.Stop });
        }
    }
}

internal partial class WindowCaption : UserControl
{
    public static readonly DependencyProperty HighContrastProperty =
        DependencyProperty.Register(nameof(HighContrast), typeof(bool), typeof(WindowCaption), new PropertyMetadata(false));
    public bool HighContrast { get => (bool)GetValue(HighContrastProperty); private set => SetValue(HighContrastProperty, value); }
    private Window? _window;
    private FrameworkElement? _frame;
    private nint _hwnd;
    private SubclassCallback? _subclass;
    private bool _subclassInstalled, _trackingLeave, _insetPending;
    private const int CaptionDip = 38;
    private const uint HitTest = 0x0084, NcMouseMove = 0x00A0, NcMouseLeave = 0x02A2, NcDestroy = 0x0082,
        WindowPosChanged = 0x0047, DpiChangedMessage = 0x02E0, SettingChange = 0x001A, CancelMode = 0x001F;
    private const int NativeMaxButton = 9;

    public WindowCaption() => InitializeComponent();

    /// <summary>Wrap programmatically-built Dayperch windows without disturbing their body layout.</summary>
    internal static void Decorate(Window window, UIElement body)
    {
        var frame = new DockPanel { LastChildFill = true };
        frame.SetResourceReference(Panel.BackgroundProperty, "Surface");
        var caption = new WindowCaption();
        DockPanel.SetDock(caption, Dock.Top);
        frame.Children.Add(caption);
        frame.Children.Add(body);
        window.Content = frame;
        caption.Attach(window, frame);
    }

    internal void Attach(Window window, FrameworkElement frame)
    {
        _window = window;
        _frame = frame;
        TypographyPolicy.ApplyUi(window);
        var canResize = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        MinimizeButton.Visibility = window.ResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;
        MaximizeButton.Visibility = canResize ? Visibility.Visible : Visibility.Collapsed;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = CaptionDip,
            ResizeBorderThickness = canResize ? new Thickness(6) : default,
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        window.SourceInitialized += InitializeNativeCaption;
        window.StateChanged += UpdateCaptionState;
        window.Closed += DetachCaption;
        SystemParameters.StaticPropertyChanged += SystemCaptionSettingsChanged;
        HighContrast = SystemParameters.HighContrast;
        UpdateCaptionState(window, EventArgs.Empty);
    }

    private void InitializeNativeCaption(object? sender, EventArgs e)
    {
        if (_window == null) return;
        _hwnd = new WindowInteropHelper(_window).Handle;
        _subclass = CaptionWndProc; // Keep the delegate alive until subclass removal.
        _subclassInstalled = NativeSetWindowSubclass(_hwnd, _subclass, 1, 0);
        QueueInsets();
    }

    private void DetachCaption(object? sender, EventArgs e)
    {
        if (_window == null) return;
        _window.SourceInitialized -= InitializeNativeCaption;
        _window.StateChanged -= UpdateCaptionState;
        _window.Closed -= DetachCaption;
        SystemParameters.StaticPropertyChanged -= SystemCaptionSettingsChanged;
        RemoveSubclass();
        _window = null;
        _frame = null;
    }

    private void RemoveSubclass()
    {
        if (_subclassInstalled && _subclass != null)
            _ = NativeRemoveWindowSubclass(_hwnd, _subclass, 1);
        _subclassInstalled = false;
    }

    private void SystemCaptionSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast) && !Dispatcher.HasShutdownStarted)
            _ = Dispatcher.InvokeAsync(() => HighContrast = SystemParameters.HighContrast);
    }

    private void UpdateCaptionState(object? sender, EventArgs e)
    {
        if (_window == null) return;
        bool maximized = _window.WindowState == WindowState.Maximized;
        MaximizeGlyph.Data = Geometry.Parse(maximized ? "M5,2 H12 V9 M2,5 H9 V12 H2 Z" : "M2,2 H12 V12 H2 Z");
        string key = maximized ? "Chrome.Restore" : "Chrome.Maximize";
        MaximizeButton.SetResourceReference(ToolTipProperty, key);
        MaximizeButton.SetResourceReference(AutomationProperties.NameProperty, key);
        QueueInsets();
    }

    private void QueueInsets()
    {
        if (_insetPending || Dispatcher.HasShutdownStarted) return;
        _insetPending = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            _insetPending = false;
            UpdateWorkAreaInset();
        }, DispatcherPriority.Loaded);
    }

    internal void UpdateWorkAreaInset()
    {
        if (_window == null || _frame == null) return;
        Thickness inset = default;
        if (_hwnd != 0 && _window.WindowState == WindowState.Maximized && GetWindowRect(_hwnd, out var outer))
        {
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(MonitorFromWindow(_hwnd, 2), ref monitor))
            {
                var dpi = VisualTreeHelper.GetDpi(_frame);
                inset = WorkInset(outer.Left, outer.Top, outer.Right, outer.Bottom,
                    monitor.WorkArea.Left, monitor.WorkArea.Top, monitor.WorkArea.Right, monitor.WorkArea.Bottom, dpi);
            }
        }
        if (_frame.Margin != inset) _frame.Margin = inset;
    }

    internal static Thickness WorkInset(int left, int top, int right, int bottom,
        int workLeft, int workTop, int workRight, int workBottom, DpiScale dpi) =>
        new(Math.Max(0, workLeft - left) / dpi.DpiScaleX, Math.Max(0, workTop - top) / dpi.DpiScaleY,
            Math.Max(0, right - workRight) / dpi.DpiScaleX, Math.Max(0, bottom - workBottom) / dpi.DpiScaleY);

    private bool MaximizeHit(nint parameter)
    {
        if (_window == null || _window.ResizeMode is not (ResizeMode.CanResize or ResizeMode.CanResizeWithGrip) ||
            !MaximizeButton.IsVisible || !MaximizeButton.IsEnabled || MaximizeButton.ActualWidth <= 0 ||
            PresentationSource.FromVisual(MaximizeButton) == null) return false;
        var packed = parameter.ToInt64();
        // Signed coordinates are necessary on monitors left of or above the primary display.
        var screen = new Point(unchecked((short)(packed & 0xFFFF)), unchecked((short)((packed >> 16) & 0xFFFF)));
        var point = MaximizeButton.PointFromScreen(screen);
        return point.X >= 0 && point.Y >= 0 && point.X < MaximizeButton.ActualWidth && point.Y < MaximizeButton.ActualHeight;
    }

    private nint CaptionWndProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case HitTest:
                // Intercept only maximize/restore. WPF handles caption movement, resizing and client hit tests.
                if (MaximizeHit(lParam)) return NativeMaxButton;
                break;
            case NcMouseMove:
                bool hot = wParam == NativeMaxButton;
                MaximizeButton.SetNativeHover(hot);
                if (hot && !_trackingLeave)
                {
                    var leave = new CursorEvent { Size = (uint)Marshal.SizeOf<CursorEvent>(), Flags = 0x12, Window = hwnd };
                    _trackingLeave = TrackMouseEvent(ref leave);
                }
                break;
            case NcMouseLeave:
            case CancelMode:
                _trackingLeave = false;
                MaximizeButton.SetNativeHover(false);
                break;
            case WindowPosChanged:
            case DpiChangedMessage:
            case SettingChange:
                QueueInsets();
                break;
            case NcDestroy:
                RemoveSubclass();
                _hwnd = 0;
                break;
        }
        // Do not also invoke the WPF command for a native maximize click. Windows owns the NC press/release and Snap.
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void RequestMinimize(object sender, RoutedEventArgs e)
    {
        if (_window != null) SystemCommands.MinimizeWindow(_window);
    }

    private void RequestMaximizeOrRestore(object sender, RoutedEventArgs e)
    {
        if (_window == null) return;
        if (_window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(_window);
        else SystemCommands.MaximizeWindow(_window);
    }

    private void RequestClose(object sender, RoutedEventArgs e)
    {
        if (_window != null) SystemCommands.CloseWindow(_window);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassCallback(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll", EntryPoint = "SetWindowSubclass")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeSetWindowSubclass(nint hwnd, SubclassCallback callback, nuint id, nuint data);
    [DllImport("comctl32.dll", EntryPoint = "RemoveWindowSubclass")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeRemoveWindowSubclass(nint hwnd, SubclassCallback callback, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref CursorEvent info);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRectangle rectangle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { internal int Size; internal NativeRectangle Monitor, WorkArea; internal uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorEvent { internal uint Size, Flags; internal nint Window; internal uint HoverTime; }
}
