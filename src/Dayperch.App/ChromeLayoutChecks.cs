// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Automation;
using Dayperch.Core;

namespace Dayperch.App;

internal static class ChromeLayoutChecks
{
    internal static void Run(ControlCenter center, Action<bool, string> require)
    {
        try
        {
            center.ApplyNavigationWidth(500);
            center.Scene.Measure(new Size(500, 490));
            center.Scene.Arrange(new Rect(0, 0, 500, 490));
            require(center.MinWidth <= 500 && center.SidebarColumn.ActualWidth == 64 &&
                center.ContentPanel.ActualWidth >= 366 && center.SceneryColumn.ActualWidth == 0 &&
                center.WidgetPreviewArea.Visibility == Visibility.Collapsed, "500 DIP keeps the content area and collapses the preview");
            require(center.OptionsTab.Focusable && center.CalendarTab.Focusable && center.DesignTab.Focusable &&
                center.DocsTab.Focusable && AutomationProperties.GetName(center.OptionsTab) == L.T("Shell.Settings") &&
                center.OptionsTab.HorizontalContentAlignment == HorizontalAlignment.Center &&
                center.LanguagePicker.Visibility == Visibility.Collapsed, "compact sidebar keeps named keyboard navigation and Settings");
            center.ApplyNavigationWidth(1094);
            center.Scene.Measure(new Size(1094, 700));
            center.Scene.Arrange(new Rect(0, 0, 1094, 700));
            require(center.SidebarColumn.ActualWidth == 196 && center.SceneryColumn.ActualWidth > 0 &&
                center.LanguagePicker.Visibility == Visibility.Visible, "wide layout restores labels, language switch and preview");
        }
        finally { center.ApplyNavigationWidth(1094); }
    }
}
