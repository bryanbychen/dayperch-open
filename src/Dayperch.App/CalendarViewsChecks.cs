// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class CalendarViewsChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require,
        Action<FrameworkElement, int, int, string> capture)
    {
        var day = new DateTime(2026, 12, 14);
        var next = day.AddDays(1);
        var zh = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        var en = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        require(CalendarDateLabels.ShortDay(day, zh) == "12月14日" &&
            CalendarDateLabels.Week(day, day.AddDays(6), zh) == "2026年12月14日至12月20日" &&
            CalendarDateLabels.Week(new DateTime(2026, 12, 28), new DateTime(2027, 1, 3), zh) ==
                "2026年12月28日至2027年1月3日",
            "Chinese compact dates preserve month, exact week label and a year on both sides of a year boundary");
        require(CalendarDateLabels.Week(new DateTime(2026, 12, 28), new DateTime(2027, 1, 3), en) ==
            "Dec 28, 2026 – Jan 3, 2027" && CalendarDateLabels.ShortDay(day, en) == "Dec 14",
            "English compact labels use short month names across a year boundary");
        var testLanguage = L.Code;
        try
        {
            foreach (var language in L.Languages)
            {
                L.Select(language.Code);
                var layout = new CalendarTimeGrid { LayoutTransform = new ScaleTransform(1.5, 1.5) };
                layout.Render(day, 7, []);
                layout.Measure(new Size(675, 540));
                layout.Arrange(new Rect(0, 0, 675, 540));
                layout.UpdateLayout();
                var headers = Descendants<Button>(layout).Where(x => x.Content is StackPanel panel &&
                    panel.Children.Count == 3 && panel.Children[2] is TextBlock { Text: "+" }).ToArray();
                require(headers.Length == 7 && headers.All(x => x.ActualWidth > 0) &&
                    headers.Select((x, i) => AutomationProperties.GetName(x) ==
                        L.T("Locales.AddAllDay", day.AddDays(i).ToString("D", L.Culture))).All(x => x),
                    "narrow simulated 150% week has seven two-line headings, separate add icons and long accessible dates: " + language.Code);
            }
        }
        finally { L.Select(testLanguage); }
        require(CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Month, false, false, false, false) == MonthNotice.Empty &&
            CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Month, false, false, false, true) == MonthNotice.Filtered &&
            CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Month, false, true, true, true) == MonthNotice.SourceWarning &&
            CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Month, false, false, true, true) == MonthNotice.None &&
            CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Week, false, true, false, false) == MonthNotice.None &&
            CalendarViewsPane.SelectMonthNotice(CalendarViewMode.Month, true, true, false, false) == MonthNotice.None,
            "month notices distinguish empty and filtered states, prefer real source warning, and stay off in week and practice");

        var lanes = CalendarTimeGridLayout.AssignLanes(
            new CalendarTimeGridLayout.Span<string>[] { new("A", 480, 540), new("B", 510, 570), new("C", 570, 600) });
        require(lanes.Count == 3 && lanes[0].Count == 2 && lanes[1].Count == 2 && lanes[0].Index != lanes[1].Index &&
            lanes[2].Count == 1, "time grid separates overlap but does not split an adjacent event");
        require(CalendarTimeGridLayout.Clip(day.AddHours(23), next.AddHours(1), day) == (1380d, 1440d) &&
            CalendarTimeGridLayout.Clip(day.AddHours(23), next.AddHours(1), next) == (0d, 60d) &&
            CalendarTimeGridLayout.Clip(day.AddHours(23), next, next) == null &&
            CalendarTimeGridLayout.Snap(8) == 10 && CalendarTimeGridLayout.Snap(-8) == -10 &&
            CalendarTimeGridLayout.Snap(2.49) == 0 && CalendarTimeGridLayout.Snap(2.5) == 5 &&
            CalendarTimeGridLayout.Snap(-2.5) == -5,
            "time grid slices overnight events, respects exclusive midnight and snaps both drag directions");

        var dates = CalendarMonthGrid.MonthDates(new DateTime(2020, 8, 1), DayOfWeek.Monday);
        var allDay = new CalendarDisplayEvent("a", "Fixture all day", day, next.AddDays(1), true, "#3868CE", "", "", true);
        require(dates.Length == 42 && dates[0] == new DateTime(2020, 7, 27) && dates[41] == new DateTime(2020, 9, 6) &&
            CalendarMonthGrid.OccursOn(allDay, day) && CalendarMonthGrid.OccursOn(allDay, next) &&
            !CalendarMonthGrid.OccursOn(allDay, next.AddDays(1)),
            "month grid includes six-week edge dates and excludes the end date of a multi-day event");

        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Layout fixtures//EN\r\n" +
            "BEGIN:VEVENT\r\nUID:layout-readonly-fixture@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
            "DTSTART:20261214T110000\r\nDTEND:20261214T120000\r\nSUMMARY:Shared team review\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var source = new LoadedSource(new CalendarSource(Guid.NewGuid(), "Shared calendar", null, ics, ColorHex: "#715BD5"),
            LocalCalendar.Parse(ics, day));
        PlanEntry[] plans =
        [
            new(Guid.NewGuid(), day, "Study block", TimeSpan.FromHours(8), false, false, day.AddHours(10), "Study", EventColorHex: "#3868CE"),
            new(Guid.NewGuid(), day, "Breakfast and notes", TimeSpan.FromHours(8.5), false, false, day.AddHours(9.5), "Personal", EventColorHex: "#CC7740"),
            new(Guid.NewGuid(), day, "Desk time", TimeSpan.FromHours(10), false, false, day.AddHours(11), "", EventColorHex: "#489E87"),
            new(Guid.NewGuid(), day, "All-day workshop", null, false, false, next.AddDays(1), "", EventColorHex: "#557EA8"),
            new(Guid.NewGuid(), day, "Night shift", TimeSpan.FromHours(23), false, false, next.AddHours(1), "", EventColorHex: "#BE6A6A"),
            new(Guid.NewGuid(), next, "Weekly check-in", TimeSpan.FromHours(10), false, false, next.AddHours(11), "", EventColorHex: "#489E87",
                Repeat: CalendarRepeat.Weekly, RepeatUntil: next.AddDays(7)),
            new(Guid.NewGuid(), day, "Excluded task", null, true, false)
        ];
        var categories = new CategoryMap();
        var projection = CalendarProjection.Build([source], plans, categories, day, day.AddDays(15));
        require(projection.Single(e => e.Title == "Shared team review") is { Editable: false, ColorHex: "#715BD5" } &&
            projection.Single(e => e.Title == "Study block") is { Editable: true, ColorHex: "#3868CE" } &&
            !projection.Any(e => e.Title == "Excluded task"),
            "calendar projection preserves source color and read-only state and excludes tasks");
        require(projection.Count(e => e.Title == "Weekly check-in" && e.Repeating) == 2 &&
            CalendarProjection.Range(CalendarViewMode.Week, next, DayOfWeek.Monday) == (day, day.AddDays(7)),
            "calendar recurrence stays within its series limit and range honors the configured week start");

        require(CalendarProjection.Build([source], plans, categories, day, next, source.Source.Id).All(e => !e.Editable) &&
            CalendarProjection.Build([source], plans, categories, day, next, categoryFilter: "Study").Single().Title == "Study block" &&
            CalendarProjection.Build([source], plans, categories, day, next, unfiled: true).All(e => e.Category == ""),
            "calendar and category filters select the intended calendar or category independently");
        var monthly = plans[0] with { Day = new DateTime(2027, 1, 31), End = new DateTime(2027, 1, 31, 10, 0, 0),
            Repeat = CalendarRepeat.Monthly };
        require(!CalendarRecurrence.OnDay(monthly, new(2027, 2, 28)).Any() &&
            CalendarRecurrence.OnDay(monthly, new(2027, 3, 31)).Single().Start.Hour == 8 &&
            CalendarMonthGrid.MonthDates(new(2027, 2, 15), DayOfWeek.Monday).Length == 28,
            "monthly recurrence skips short months and a four-week February does not add blank rows");
        var overlapping = projection.Single(e => e.Title == "Study block");
        require(CalendarTimeGrid.Shift(overlapping, 0, 15) == new CalendarSlot(day.AddHours(8.25), day.AddHours(10.25)) &&
            CalendarTimeGrid.Shift(overlapping, 1, 15) == new CalendarSlot(day.AddHours(8), day.AddHours(10.25)) &&
            CalendarTimeGrid.Shift(overlapping, -1, 120) == null,
            "dragging preserves duration, edge resize keeps the opposite edge, and impossible durations are rejected");

        var saved = app.Saved;
        app.Preview(saved with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust });
        try
        {
            string profile = Path.Combine(directory, "calendar-view-checks");
            var pane = new CalendarViewsPane();
            pane.Restore(profile);
            pane.SetSources([source], plans, categories, DayOfWeek.Monday);
            pane.Switch(CalendarViewMode.Week, day);
            Choose(pane, CalendarViewMode.Day);
            Arrange(pane);
            var viewer = Descendants<ScrollViewer>(pane.TimeGrid).FirstOrDefault(s => s.Content is Canvas);
            viewer?.ScrollToVerticalOffset(7 * CalendarTimeGrid.DefaultHourHeight);
            pane.UpdateLayout();
            require(pane.Mode == CalendarViewMode.Day && HourlyTicks(pane.TimeGrid, 68) && pane.FocusedDay == day &&
                pane.VisibleEvents.Any(e => e.Title == "Night shift") && !pane.VisibleEvents.Any(e => e.Title == "Weekly check-in"),
                "a fresh day view uses an actual 68-DIP hourly grid and shows only events overlapping the chosen day");
            var readOnly = Descendants<Button>(pane.TimeGrid).FirstOrDefault(button =>
                AutomationProperties.GetName(button).Contains("Shared team review", StringComparison.Ordinal));
            CalendarDisplayEvent? invoked = null;
            pane.EventInvoked += item => invoked = item;
            readOnly?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, readOnly));
            require(invoked is { Editable: false, Title: "Shared team review" }, "a time-grid event opens details with read-only metadata");
            capture(pane, 1040, 690, "calendar-050-day.png");

            Choose(pane, CalendarViewMode.Week);
            Arrange(pane);
            require(pane.TimeGrid.Visibility == Visibility.Visible && HourlyTicks(pane.TimeGrid, 68) && pane.MonthGrid.Visibility == Visibility.Collapsed &&
                pane.VisibleEvents.Any(e => e.Title == "Weekly check-in"), "a fresh week view uses the same 68-DIP hour spacing as day across multiple dates");
            capture(pane, 1040, 690, "calendar-050-week.png");

            pane.Switch(CalendarViewMode.Month, day);
            Arrange(pane);
            require(pane.MonthGrid.Visibility == Visibility.Visible && pane.TimeGrid.Visibility == Visibility.Collapsed,
                "month view swaps timing blocks for the separate month grid");
            capture(pane, 1040, 690, "calendar-050-month.png");

            var statePane = new CalendarViewsPane();
            statePane.SetSources([source], plans, categories, DayOfWeek.Monday);
            statePane.Switch(CalendarViewMode.Month, day, persist: false);
            Arrange(statePane);
            var noMatch = statePane.CategorySelector.Items.OfType<CalendarViewChoice<string?>>().Single(c => c.Value == "builtin:food");
            statePane.CategorySelector.SelectedItem = noMatch;
            require(statePane.CurrentMonthNotice == MonthNotice.Filtered, "month filters identify existing hidden matches rather than saying the month is empty");
            var reset = Descendants<Button>(statePane).Single(b => b.Content is string t && t == L.T("MonthState.Reset"));
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, reset));
            require(statePane.CurrentMonthNotice == MonthNotice.None && statePane.CategorySelector.SelectedIndex == 0,
                "month reset action clears filters and leaves the same selected date");
            statePane.SetMonthSourceFailure(true);
            var sources = Descendants<Button>(statePane).Single(b => b.Content is string t && t == L.T("MonthState.Sources"));
            bool sourceAction = false;
            statePane.MonthSourcesRequested += () => sourceAction = true;
            sources.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, sources));
            require(statePane.CurrentMonthNotice == MonthNotice.SourceWarning && sourceAction && statePane.FocusedDay == day,
                "failed month source displays a warning and only requests opening source settings");
            statePane.SetMonthSourceFailure(false);
            statePane.Switch(CalendarViewMode.Month, day.AddMonths(3), persist: false);
            require(statePane.CurrentMonthNotice == MonthNotice.Empty, "genuinely empty month gets the new-event action");

            pane.Measure(new Size(480, 450));
            pane.Arrange(new Rect(0, 0, 480, 450));
            pane.UpdateLayout();
            var table = pane.MonthGrid.Table;
            require(table.ColumnDefinitions.Count == 7 && table.RowDefinitions.Skip(1).All(row => row.MinHeight >= 100) &&
                table.Children.Cast<Border>().All(cell => cell.Margin == default && cell.CornerRadius == default &&
                    cell.BorderThickness == new Thickness(0, 0, Grid.GetColumn(cell) == 6 ? 0 : 1, 1)),
                "month is a continuous seven-column table with taller rows and no separate card padding");
            require(Descendants<Button>(table).Any(button => button.Content is string label && label.StartsWith("+", StringComparison.Ordinal)) &&
                pane.CalendarSelector.ActualHeight >= 36 && pane.CategorySelector.ActualHeight >= 36 &&
                pane.CalendarSelector.Focusable && pane.CategorySelector.Focusable,
                "narrow calendar keeps the overflow control and comfortable keyboard-accessible filters");

            var reopened = new CalendarViewsPane();
            reopened.Restore(profile);
            require(reopened.Mode == CalendarViewMode.Month && reopened.FocusedDay == day,
                "calendar view and date survive a pane reload");

            // Old releases wrote only mode/date, not a separate zoom preference.
            string zoomPath = Path.Combine(profile, CalendarViewsPane.ZoomFileName);
            require(!File.Exists(zoomPath) && File.ReadAllLines(Path.Combine(profile, "calendar-view.txt")).Length == 2,
                "switching views preserves the legacy two-line view/date format and never saves an implicit default");
            Choose(reopened, CalendarViewMode.Day);
            Arrange(reopened);
            require(HourlyTicks(reopened.TimeGrid, 68), "legacy mode/date settings without an explicit zoom get the new default");
            reopened.TimeGrid.ChangeZoom(120, 170);
            Arrange(reopened);
            require(HourlyTicks(reopened.TimeGrid, 76) && File.ReadAllText(zoomPath) == "76",
                "the same adjustment used by Ctrl+wheel changes hourly spacing and persists only an explicit zoom");
            Choose(reopened, CalendarViewMode.Week);
            Arrange(reopened);
            require(HourlyTicks(reopened.TimeGrid, 76), "switching to week preserves the explicit manual zoom");
            Choose(reopened, CalendarViewMode.Month);
            Arrange(reopened);
            require(File.ReadAllText(zoomPath) == "76" && reopened.MonthGrid.Table.ColumnDefinitions.Count == 7,
                "month navigation leaves the saved time zoom and month layout unchanged");

            var later = new CalendarViewsPane();
            later.Restore(profile);
            Choose(later, CalendarViewMode.Week);
            Arrange(later);
            require(HourlyTicks(later.TimeGrid, 76), "a reopened profile restores an explicit user zoom before drawing");
            Choose(later, CalendarViewMode.Day);
            Arrange(later);
            require(HourlyTicks(later.TimeGrid, 76), "restored custom spacing is shared by day and week");

            string invalidProfile = Path.Combine(directory, "calendar-invalid-zoom");
            Directory.CreateDirectory(invalidProfile);
            string invalidZoom = Path.Combine(invalidProfile, CalendarViewsPane.ZoomFileName);
            File.WriteAllText(invalidZoom, "113");
            var invalid = new CalendarViewsPane();
            invalid.Restore(invalidProfile);
            Arrange(invalid);
            require(HourlyTicks(invalid.TimeGrid, 68) && File.ReadAllText(invalidZoom) == "113" &&
                CalendarTimeGrid.IsValidZoom(32) && CalendarTimeGrid.IsValidZoom(112) && !CalendarTimeGrid.IsValidZoom(31),
                "invalid saved zoom falls back to a valid default without deleting or rewriting the old file");
        }
        finally { app.Preview(saved); }

        static void Choose(CalendarViewsPane pane, CalendarViewMode mode) =>
            pane.ViewSelector.SelectedItem = pane.ViewSelector.Items.OfType<CalendarViewChoice<CalendarViewMode>>()
                .Single(choice => choice.Value == mode);

        static bool HourlyTicks(CalendarTimeGrid grid, int height)
        {
            var viewer = Descendants<ScrollViewer>(grid).FirstOrDefault(element => element.Content is Canvas);
            if (viewer?.Content is not Canvas canvas || canvas.Height != 24 * height || grid.HourHeight != height) return false;
            var first = canvas.Children.OfType<TextBlock>().SingleOrDefault(label => label.Text == "08:00");
            var second = canvas.Children.OfType<TextBlock>().SingleOrDefault(label => label.Text == "09:00");
            return first != null && second != null && Canvas.GetTop(second) - Canvas.GetTop(first) == height;
        }

        static void Arrange(FrameworkElement element)
        {
            element.Measure(new Size(1040, 690));
            element.Arrange(new Rect(0, 0, 1040, 690));
            element.UpdateLayout();
        }

        static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var descendant in Descendants<T>(child)) yield return descendant;
            }
        }
    }
}
