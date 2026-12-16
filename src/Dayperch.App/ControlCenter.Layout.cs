// SPDX-License-Identifier: Apache-2.0
using System.Windows;
using System.Windows.Controls;

namespace Dayperch.App;

public partial class ControlCenter
{
    private void OnSceneSizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyNavigationWidth(e.NewSize.Width);

    internal void ApplyNavigationWidth(double width)
    {
        if (ContentPanel == null) return;
        bool compact = width < 640;
        bool preview = width >= 900;
        SidebarColumn.Width = new GridLength(compact ? 64 : 196);
        SidebarPanel.Margin = compact ? new(8, 20, 8, 12) : new(12, 26, 12, 16);
        SidebarBrand.Margin = compact ? new(0, 0, 0, 22) : new(9, 0, 0, 33);
        SidebarBrand.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        SidebarName.Visibility = LanguagePicker.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactLanguageEntry.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        Control[] sidebar = [CalendarTab, CalendarViewsTab, DesignTab, OptionsTab, PersonalizationTab,
            CompactLanguageEntry, WorkingHoursEntry, ScreenPrivacyEnable, DocsTab];
        foreach (var entry in sidebar)
        {
            entry.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            entry.MinHeight = compact ? 37 : 44;
            entry.Margin = compact ? new(0, 0, 0, 4) : new(0, 0, 0, 6);
        }
        ContentPanel.Margin = compact ? new(12, 16, 12, 12) : new(24, 24, 24, 18);
        SceneryColumn.Width = preview ? new(1.02, GridUnitType.Star) : new(0);
        bool showWidgetPreview = preview && DocsTab.IsChecked != true && CalendarViewsTab.IsChecked != true;
        WidgetPreviewArea.Visibility = showWidgetPreview ? Visibility.Visible : Visibility.Collapsed;
        // Keep the area behind the desktop widget sample uncovered, even at 100% panel opacity.
        Grid.SetColumnSpan(ApplicationPaint, showWidgetPreview ? 1 : 2);
        InlineAgendaControls.Visibility = Visibility.Visible;
        InlineToday.Visibility = InlineView.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        InlinePlanner.Visibility = preview && Preview.FootBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }
}
