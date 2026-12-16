// SPDX-License-Identifier: Apache-2.0
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal static class WindowChromeChecks
{
    internal static void Run(ControlCenter center, Action<bool, string> require)
    {
        require(WindowChrome.GetWindowChrome(center) is { CaptionHeight: 38, UseAeroCaptionButtons: false } chrome &&
            chrome.ResizeBorderThickness.Left == 6 && !center.AllowsTransparency,
            "control center keeps an opaque native resizable window with an extended caption");
        var testWindow = new Window
        {
            Title = "Test window", Width = 530, Height = 390, WindowStyle = WindowStyle.SingleBorderWindow,
            ResizeMode = ResizeMode.CanResize, ShowActivated = false, ShowInTaskbar = false, Opacity = 0
        };
        var frame = new Grid();
        var caption = new WindowCaption { VerticalAlignment = VerticalAlignment.Top };
        frame.Children.Add(caption);
        testWindow.Content = frame;
        caption.Attach(testWindow, frame);
        bool closed = false;
        testWindow.Closed += (_, _) => closed = true;
        testWindow.Show();
        try
        {
            Drain();
            frame.UpdateLayout();
            var hwnd = new WindowInteropHelper(testWindow).Handle;
            int style = GetWindowLong(hwnd, -16);
            require((style & 0x000D0000) == 0x000D0000, "HWND keeps thick frame, maximize box and system menu flags for Windows snapping");
            nint hit(Visual node, Point p) => SendMessage(hwnd, 0x0084, 0, Pack(node.PointToScreen(p)));
            var captionPoint = new Point(155, 20);
            require(hit(caption, captionPoint) == 2, "real HWND recognizes blank chrome as HTCAPTION for drag and double-click");
            require(hit(frame, new Point(1, 110)) == 10, "real HWND leaves its left border available for native resize");
            require(hit(caption.MaximizeButton, new Point(20, 17)) == 9,
                "real HWND returns HTMAXBUTTON on the drawn maximize button for Windows 11 Snap Layouts");
            require(hit(caption.MinimizeButton, new Point(20, 17)) == 1 && hit(caption.CloseButton, new Point(20, 17)) == 1,
                "minimize and close remain WPF client buttons");
            require(caption.MaximizeButton.Focusable && caption.MinimizeButton.Focusable && caption.CloseButton.Focusable &&
                AutomationProperties.GetName(caption.CloseButton) == L.T("Chrome.Close"),
                "caption buttons are keyboard focusable and use localized automation names");
            caption.SetValue(WindowCaption.HighContrastProperty, true);
            caption.MaximizeButton.SetNativeHover(true);
            require(caption.MaximizeButton.HighContrast && caption.MaximizeButton.HoverAmount == 1 &&
                caption.MaximizeButton.Foreground is SolidColorBrush high && high.Color == SystemColors.HighlightTextColor,
                "high contrast caption hover uses solid system highlight and system text");
            caption.MaximizeButton.SetNativeHover(false);
            caption.SetValue(WindowCaption.HighContrastProperty, false);

            _ = SendMessage(hwnd, 0x00A3, 2, Pack(caption.PointToScreen(captionPoint)));
            Drain();
            require(testWindow.WindowState == WindowState.Maximized &&
                AutomationProperties.GetName(caption.MaximizeButton) == L.T("Chrome.Restore"),
                "native nonclient double-click maximizes and labels the restore button");
            caption.UpdateWorkAreaInset();
            require(frame.Margin.Left >= 0 && frame.Margin.Top >= 0, "maximized chrome computes monitor work-area padding");
            caption.MaximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            caption.UpdateWorkAreaInset();
            require(testWindow.WindowState == WindowState.Normal && frame.Margin == default &&
                AutomationProperties.GetName(caption.MaximizeButton) == L.T("Chrome.Maximize"),
                "accessible maximize toggle restores a maximized window once and clears the inset");
            caption.MinimizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            require(testWindow.WindowState == WindowState.Minimized, "the custom minimize button invokes the Windows minimize command");
            SystemCommands.RestoreWindow(testWindow);
            Drain();
            require(testWindow.WindowState == WindowState.Normal, "the native restore command still works after minimizing");
            caption.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
            require(closed, "the custom close button uses the Windows close command");
        }
        finally { if (!closed) testWindow.Close(); }

        var dpiInset = WindowCaption.WorkInset(-1932, -12, 12, 1052, -1920, 0, 0, 1040, new DpiScale(1.5, 1.5));
        require(dpiInset.Left == 8 && dpiInset.Top == 8 && dpiInset.Right == 8 && dpiInset.Bottom == 8,
            "work-area padding converts signed monitor coordinates at 150 percent DPI");
    }

    private static void Drain()
    {
        var frame = new DispatcherFrame();
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static nint Pack(Point physical) => unchecked((nint)((uint)(ushort)(int)Math.Round(physical.X) |
        ((uint)(ushort)(int)Math.Round(physical.Y) << 16)));
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
}
