// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class InterfacePolishChecks
{
    private static bool SameColor(Brush? brush, string value) =>
        brush is SolidColorBrush color && color.Color == (Color)ColorConverter.ConvertFromString(value);

    internal static void Run(App app, string root, Action<bool, string> require,
        Action<FrameworkElement, int, int, string> capture)
    {
        var saved = app.Saved;
        var engine = new GoogleSyncEngine(Path.Combine(root, "interface-polish-fictional"));
        engine.Load();
        var api = new GoogleDemoApi();
        engine.Bind(api.CreateTargetAsync(engine.PrepareTargetCreation(), CancellationToken.None).GetAwaiter().GetResult());
        // A real chooser is deliberately absent until provider labels and the binding have been verified.
        engine.SyncAsync(api, CancellationToken.None, readOnly: true).GetAwaiter().GetResult();
        int originalRows = engine.Rows.Count;
        var editor = new GoogleSyncWindow(engine, null, api, () => { }, developerModeEnabled: () => true);
        var day = new DateTime(2026, 12, 14);
        editor.EventTitle.Text = "Fictional design review";
        editor.StartDate.SelectedDate = editor.EndDate.SelectedDate = day;
        editor.StartClock.Text = "09:15";
        editor.EndClock.Text = "09:45";

        try
        {
            foreach (var (choice, tone, width, filename) in new[]
            {
                (ThemeChoice.Dark, ColorSet.Rust, 790, "interface-fields-dark-rust.png"),
                (ThemeChoice.Light, ColorSet.Lagoon, 550, "interface-fields-light-narrow.png"),
                (ThemeChoice.Dark, ColorSet.Azure, 550, "interface-fields-dark-azure-narrow.png")
            })
            {
                app.Preview(saved with { Choice = choice, Colors = tone });
                var palette = Themes.Resolve(choice, false, tone);
                capture(editor.ChromeRoot, width, 740, filename);
                var field = editor.EventTitle.Template.FindName("FieldFrame", editor.EventTitle) as Border;
                var clock = editor.StartClock.Template.FindName("FieldFrame", editor.StartClock) as Border;
                var date = editor.StartDate.Template.FindName("DateFrame", editor.StartDate) as Border;
                require(field is { CornerRadius.TopLeft: 9 } && clock is { CornerRadius.TopLeft: 9 } && date is { CornerRadius.TopLeft: 9 } &&
                    SameColor(field.Background, palette.Background) && SameColor(clock.Background, palette.Background) &&
                    SameColor(date.Background, palette.Background) && SameColor(editor.EventTitle.Foreground, palette.Text) &&
                    SameColor(editor.EventTitle.CaretBrush, palette.Accent),
                    $"interface input surfaces and readable foreground follow {choice} / {tone}, not the Windows white textbox");
                var dateText = (editor.StartDate.Template.FindName("PART_TextBox", editor.StartDate) as DatePickerTextBox)!;
                var dateButton = editor.StartDate.Template.FindName("PART_Button", editor.StartDate) as Button;
                var pop = editor.StartDate.Template.FindName("PART_Popup", editor.StartDate) as Popup;
                require(dateText is { IsReadOnly: false } && dateText.Text.Length > 0 &&
                    dateText.Template.FindName("PART_ContentHost", dateText) is ScrollViewer &&
                    dateText.Template.FindName("PART_Watermark", dateText) is ContentControl { Visibility: Visibility.Collapsed } &&
                    dateButton is { IsEnabled: true } && dateButton.ActualWidth >= 34 &&
                    pop?.Child is Calendar calendar && SameColor(calendar.Background, palette.Surface) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetName(dateText)),
                    $"date controls keep real selectable WPF text, the keyboard calendar button and a themed popup at {width} DIP");
                var pickerCalendar = (Calendar)pop!.Child;
                pickerCalendar.Measure(new Size(240, 280));
                pickerCalendar.Arrange(new Rect(new Size(240, 280)));
                pickerCalendar.ApplyTemplate();
                var item = pickerCalendar.Template.FindName("PART_CalendarItem", pickerCalendar) as CalendarItem;
                item?.ApplyTemplate();
                var monthName = item?.Template.FindName("PART_HeaderButton", item) as Button;
                var advance = item?.Template.FindName("PART_NextButton", item) as Button;
                var grid = item?.Template.FindName("PART_MonthView", item) as Grid;
                require(monthName is { Content: string } && SameColor(monthName.Foreground, palette.Text) &&
                    grid?.Children.Count == 49 && advance is { IsEnabled: true },
                    $"{choice} / {tone} calendar popup retains readable labels, native date cells and navigation");
                var previousDisplay = pickerCalendar.DisplayDate;
                advance!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                require(pickerCalendar.DisplayDate.Month == previousDisplay.AddMonths(1).Month &&
                    editor.StartDate.SelectedDate == day, "restyled calendar arrows browse natively without changing the selected date");
                require(editor.StartDate.ActualWidth >= 102 && editor.EndDate.ActualWidth >= 102 &&
                    editor.StartClock.ActualWidth >= 72 && editor.EndClock.ActualWidth >= 72 &&
                    editor.EventLabelChoice.ActualHeight >= 36 && editor.ChromeRoot.ActualWidth <= width + 1 &&
                    editor.EventLabelChoice.Template.FindName("ComboFocus", editor.EventLabelChoice) is Border,
                    $"paired fields stay comfortably usable at {width} DIP and the dropdown retains a visible focus outline");
            }

            // Changing appearance neither saves the input nor contacts any provider.
            require(editor.EventTitle.Text == "Fictional design review" &&
                editor.StartDate.SelectedDate == day && editor.StartClock.Text == "09:15" &&
                editor.EndClock.Text == "09:45" && engine.Rows.Count == originalRows,
                "restyling controls preserves text, dates, clock fields and leaves the fictional outbox unchanged");
            editor.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(engine.Rows.Count == originalRows + 1 && System.Linq.Enumerable.Any(engine.Rows,
                    row => row.Local?.Title == "Fictional design review" && row.Status == GoogleRowStatus.PendingCreate),
                "the restyled Google form still saves only to the local test queue on its real Save button");
        }
        finally
        {
            editor.Close();
            app.Preview(saved);
        }
    }
}
