// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class WorkflowAuditChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require)
    {
        var center = app.Center;
        string root = Path.Combine(directory, "workflow-audit-fictional");
        string calendarProfile = Path.Combine(root, "calendar");
        var start = new DateTime(2030, 12, 31, 23, 30, 0, DateTimeKind.Local);
        var finish = start.Date.AddDays(1).AddMinutes(40);
        var priorLanguage = L.Code;
        try
        {
            center.ShowCalendar();
            var editor = center.Editor;
            editor.Initialize(calendarProfile);
            editor.SelectDay(start);
            editor.AsEvent.IsChecked = true;
            editor.PlanTitle.Text = "Fictional overnight workflow";
            editor.PlanTime.Text = "23:30";
            editor.EndDate.SelectedDate = finish.Date;
            editor.PlanEnd.Text = "00:40";
            editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var reloaded = new PlanStore(calendarProfile);
            reloaded.Load();
            var item = reloaded.Snapshot.SingleOrDefault();
            require(item is { IsTask: false, Day.Kind: DateTimeKind.Unspecified } && item.Time == start.TimeOfDay &&
                item.End == finish && item.Title == "Fictional overnight workflow",
                "main Calendar & tasks Add writes a single timed event crossing midnight and year end to the isolated profile");
            if (item == null) return;
            center.CalendarViewsTab.IsChecked = true;
            center.CalendarViews.Switch(CalendarViewMode.Day, finish.Date, persist: false);
            require(center.CalendarViews.IsVisible == center.IsVisible &&
                center.CalendarViews.VisibleEvents.Any(e => e.LocalId == item.Id && e.Start == start && e.End == finish && e.Editable),
                "the normal Calendar views tab shows the homepage event from the prior day without shortening its time");

            // Reopen the same synthetic profile, and use two distinct read-only calendars in its view.
            editor.Initialize(calendarProfile);
            var fixtureSources = new[] { 1, 2 }.Select(i =>
            {
                string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Regression//EN\r\n" +
                    $"BEGIN:VEVENT\r\nUID:audit-{i}@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
                    $"DTSTART:20310101T0{i}0000\r\nDTEND:20310101T0{i}3000\r\nSUMMARY:Fictional read-only {i}\r\n" +
                    "END:VEVENT\r\nEND:VCALENDAR\r\n";
                return new LoadedSource(new CalendarSource(Guid.NewGuid(), $"Fictional source {i}", null, ics),
                    LocalCalendar.Parse(ics, finish.Date));
            }).ToArray();
            var view = new CalendarViewsPane();
            view.SetSources(fixtureSources, reloaded.Snapshot, new CategoryMap(""), DayOfWeek.Monday);
            view.Switch(CalendarViewMode.Day, finish.Date, persist: false);
            var imports = view.VisibleEvents.Where(e => !e.LocalId.HasValue).ToArray();
            require(imports.Length == 2 && imports.All(e => !e.Editable && !CalendarTimeGrid.CanAdjust(e)) &&
                view.VisibleEvents.Single(e => e.LocalId == item.Id).Start == start,
                "after reopen, the same day displays the restored local item beside two imports that cannot be edited");
            reloaded.Load();
            require(reloaded.Snapshot.Single().Id == item.Id && !File.Exists(Path.Combine(calendarProfile, "sources.dpapi")),
                "opening the day and filtering imported projections neither duplicates a local event nor writes an import into the local store");
            CheckImportedClockLayout();

            string languageProfile = Path.Combine(root, "language");
            var locale = new LanguageStore(languageProfile);
            foreach (var language in L.Languages)
            {
                center.LanguagePicker.SelectedValue = language.Code;
                locale.Save(L.Code);
                string label = CalendarDateLabels.Week(start.Date, start.Date.AddDays(6), L.Culture);
                view.RefreshLabels();
                view.Switch(CalendarViewMode.Week, start.Date, persist: false);
                view.Measure(new Size(530, 500));
                view.Arrange(new Rect(0, 0, 530, 500));
                view.UpdateLayout();
                require(L.Code == language.Code && new LanguageStore(languageProfile).Load() == language.Code &&
                    label.Contains("2030", StringComparison.Ordinal) && label.Contains("2031", StringComparison.Ordinal) &&
                    !label.Contains('/') && view.CalendarSelector.ActualHeight >= 36 && view.CategorySelector.Focusable,
                    $"{language.Code}: actual language chooser, reopened setting, narrow calendar and both sides of the year boundary");
            }
        }
        finally
        {
            center.LanguagePicker.SelectedValue = priorLanguage;
            center.ShowCalendar();
            center.RefreshImportedEvents();
        }

        void CheckImportedClockLayout()
        {
            // Reproduce a real narrow home panel, using all-day + overnight import rows
            // without adding any source to the user's calendar library.
            string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//UI audit//EN\r\n" +
                "BEGIN:VEVENT\r\nUID:layout-all-day@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
                "DTSTART;VALUE=DATE:20310101\r\nDTEND;VALUE=DATE:20310102\r\nSUMMARY:Fictional all-day calendar item\r\nEND:VEVENT\r\n" +
                "BEGIN:VEVENT\r\nUID:layout-overnight@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
                "DTSTART:20301231T233000\r\nDTEND:20310101T024500\r\nSUMMARY:Fictional overnight calendar item\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
            var source = new LoadedSource(new CalendarSource(Guid.NewGuid(), "Fictional locale audit", null, ics),
                LocalCalendar.Parse(ics, finish.Date));
            center.ShowCalendar();
            var baseline = app.Saved;
            try
            {
                app.Preview(baseline with { InterfaceTextSize = 18 });
                foreach (string code in new[] { "fr-FR", "es-ES", "pt-BR" })
                {
                    center.LanguagePicker.SelectedValue = code;
                    center.RenderImportedEvents(finish.Date, [source]);
                    var rows = center.ImportedRows;
                    rows.Measure(new Size(300, 500));
                    rows.Arrange(new Rect(0, 0, 300, 500));
                    var dockRows = rows.Children.OfType<Border>().Select(border => (DockPanel)border.Child).ToArray();
                    var clocks = dockRows.Select(row => row.Children.OfType<TextBlock>().First()).ToArray();
                    var captions = dockRows.Select(row => row.Children.OfType<TextBlock>().Last()).ToArray();
                    var font = new Typeface(center.FontFamily, center.FontStyle, FontWeights.SemiBold, center.FontStretch);
                    double longestAt150 = new[] { L.T("Import.AllDay"), L.T("Import.Overnight") }.Max(label =>
                        new FormattedText(label, L.Culture, FlowDirection.LeftToRight, font, center.FontSize, Brushes.Black, 1.5).Width);
                    require(longestAt150 > 62 && clocks.Length == 2 &&
                        clocks.All(clock => clock.Width > 62 && clock.TextWrapping == TextWrapping.Wrap) &&
                        clocks.Any(clock => clock.Text == L.T("Import.AllDay")) &&
                        clocks.Any(clock => clock.Text == L.T("Import.Overnight")) &&
                        captions.All(caption => caption.ActualWidth > 90 && Equals(caption.TextTrimming, TextTrimming.CharacterEllipsis)),
                        $"{code}: old 62 DIP column would clip ({longestAt150:F1} DIP); actual 300 DIP imported rows now keep both labels and readable event titles");
                }
            }
            finally { app.Preview(baseline); }
        }
    }
}
