// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal static class ColorNotesUiChecks
{
    internal static void Run(App app, string run, Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        var center = app.Center;
        var saved = app.Saved;
        string originalLanguage = L.Code;
        double width = center.Width, height = center.Height;
        string folder = Path.Combine(run, "visual-note-fictional");
        const string firstLine = "Fictional planning note with enough words to clip cleanly in a tight column";
        const string secondLine = "Fictional privacy-marker second line";
        string sample = firstLine + "\n" + secondLine;
        var day = new DateTime(2030, 7, 1);
        var longEvent = new PlanEntry(Guid.NewGuid(), day, "Fictional design review", TimeSpan.FromHours(8), false, false,
            day.AddHours(10), EventColorHex: "#5283BC", LocalNote: sample);
        var shortEvent = new PlanEntry(Guid.NewGuid(), day, "Fictional short slot", TimeSpan.FromHours(8.75), false, false,
            day.AddHours(9), EventColorHex: "#AD6241", LocalNote: sample);
        var across = new PlanEntry(Guid.NewGuid(), day, "Fictional overnight", TimeSpan.FromHours(23.5), false, false,
            day.AddDays(1).AddHours(1), LocalNote: "One event across midnight");
        var weekNote = new PlanEntry(Guid.NewGuid(), day.AddDays(2), "Fictional research", TimeSpan.FromHours(9), false, false,
            day.AddDays(2).AddHours(10.5), EventColorHex: "#377C72", LocalNote: "Outline findings");
        var plain = new PlanEntry(Guid.NewGuid(), day, "Fictional no note", TimeSpan.FromHours(11), false, false,
            day.AddHours(12), EventColorHex: "#8A6DB4");
        var friday = new PlanEntry(Guid.NewGuid(), day.AddDays(4), "Sample task review", TimeSpan.FromHours(10), false, false,
            day.AddDays(4).AddHours(11.5), EventColorHex: "#B44265", LocalNote: "Check three mock proposals");
        var sunday = new PlanEntry(Guid.NewGuid(), day.AddDays(6), "Sunday planning", TimeSpan.FromHours(9.25), false, false,
            day.AddDays(6).AddHours(11), EventColorHex: "#CE8751", LocalNote: "One quiet hour for next week");
        var later = new PlanEntry(Guid.NewGuid(), day.AddDays(14), "Fictional midmonth review", TimeSpan.FromHours(9), false, false,
            day.AddDays(14).AddHours(11), EventColorHex: "#555AB7", LocalNote: "No account data");
        var form = (Window?)null;
        try
        {
            app.SetLanguage("en");
            app.Preview(saved with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust });
            require(ColorPicker.FromHsv(0,0,0) == Colors.Black && ColorPicker.FromHsv(0,0,100) == Colors.White &&
                ColorPicker.FromHsv(120,100,100) == Colors.Lime && ColorPicker.FromHsv(360,100,100) == Colors.Red,
                "shared visual picker turns HSV into exact underlying colors at the limits without typing any code");
            var picker = new ColorPicker { ColorHex = "#5283BC" };
            int changed = 0;
            picker.ColorChanged += (_, _) => changed++;
            picker.Hue.Value = 120; picker.Saturation.Value = 100; picker.Brightness.Value = 100;
            var popup = (FrameworkElement)picker.Mixer.Child;
            var pickerButtons = Logical(popup).OfType<Button>().ToArray();
            pickerButtons.Single(b => Equals(b.Content, L.T("Shell.Cancel"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(changed == 0 && picker.ColorHex == "#5283BC", "cancelling a visible-color draft keeps the original exact stored color");
            pickerButtons.Single(b => Equals(b.Content, L.T("Picker.Apply"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(changed == 1 && picker.ColorHex == "#00FF00" && !Logical(popup).OfType<TextBox>().Any() &&
                new[] { picker.Hue, picker.Saturation, picker.Brightness }.All(s => s.Focusable && s.IsTabStop &&
                    AutomationProperties.GetName(s).Length > 0 && s.SmallChange > 0),
                "the shared picker applies one chosen color; all three visual sliders are named/keyboard-operable and contain no text entry");
            picker.Hue.Value = 202; picker.Saturation.Value = 56; picker.Brightness.Value = 87;
            capture(popup, 280, 276, "visual-color-picker.png");

            center.Editor.Initialize(folder);
            foreach (var entry in new[] { longEvent, shortEvent, across, weekNote, plain, friday, sunday, later })
                require(center.Editor.SaveCalendarViewEntry(entry, null), "synthetic event saved to isolated visual fixture");
            center.Width = 1190;
            center.Height = 818;
            center.CalendarViewsTab.IsChecked = true;
            var pane = center.CalendarViews;
            pane.Switch(CalendarViewMode.Day, day, persist: false);
            Arrange(center.ChromeRoot, 1190, 818);
            var scroller = Visuals(pane.TimeGrid).OfType<ScrollViewer>().Single(v => v.Content is Canvas);
            scroller.ScrollToVerticalOffset(7.5 * pane.TimeGrid.HourHeight);
            center.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            scroller.ScrollToVerticalOffset(7.5 * pane.TimeGrid.HourHeight);
            center.ChromeRoot.UpdateLayout();
            CalendarGlassButton Chip(string title) => Visuals(pane.TimeGrid).OfType<CalendarGlassButton>()
                .Single(b => AutomationProperties.GetName(b).Contains(title, StringComparison.Ordinal));
            TextBlock? Excerpt(Button button) => Logical(button).OfType<TextBlock>()
                .FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == "CalendarLocalNoteExcerpt");
            var longChip = Chip(longEvent.Title);
            var shortChip = Chip(shortEvent.Title);
            require(Logical(shortChip).OfType<TextBlock>().First().FontSize <= 11.5 &&
                Logical(longChip).OfType<TextBlock>().First().FontSize == 14 &&
                Excerpt(longChip) is { Visibility: Visibility.Visible, TextTrimming: TextTrimming.CharacterEllipsis } &&
                Excerpt(shortChip) is { Visibility: Visibility.Collapsed } && Excerpt(Chip(plain.Title)) == null &&
                AutomationProperties.GetHelpText(shortChip).Contains(secondLine, StringComparison.Ordinal) &&
                (longChip.ToolTip as string)?.Contains(sample, StringComparison.Ordinal) == true,
                "the real timed layout gives a long block one clipped line, saves the short block for the title, and keeps full notes accessible");
            require(!CalendarTimeGrid.CanShowRemark(78, 60) && !CalendarTimeGrid.CanShowRemark(200, 36) &&
                CalendarTimeGrid.CanShowRemark(130, 70) && !CalendarTimeGrid.CanShowRemark(111, 45),
                "narrow overlap lanes and short slots do not let the remark get over the title");
            capture(center.ChromeRoot, 1190, 818, "visual-notes-dark-day.png");

            pane.Switch(CalendarViewMode.Week, day, persist: false);
            Arrange(center.ChromeRoot, 1190, 818);
            scroller.ScrollToVerticalOffset(7.5 * pane.TimeGrid.HourHeight);
            center.ChromeRoot.UpdateLayout();
            var canvas = (Canvas)scroller.Content;
            var edge = canvas.Children.OfType<Border>().Single(e => AutomationProperties.GetAutomationId(e) == "CalendarRightEdge");
            var simulated = CalendarTimeGrid.RightEdge(641.25, 1.5);
            require(edge.Width > 0 && Canvas.GetLeft(edge) < canvas.ActualWidth &&
                Math.Abs(Canvas.GetLeft(edge) + edge.Width - canvas.ActualWidth) < .02 && !edge.IsHitTestVisible &&
                Math.Abs(simulated.Width * 1.5 - 1) < .000001 &&
                Math.Abs(simulated.X + simulated.Width - 641.25) < .000001,
                "week's right rule is inside the clipped time viewport and is one device pixel in a 150% calculation");
            capture(center.ChromeRoot, 1190, 818, "visual-notes-dark-week.png");

            var narrow = new CalendarViewsPane();
            narrow.SetSources([], [longEvent, shortEvent, across, weekNote, plain], new CategoryMap(), DayOfWeek.Monday);
            narrow.Switch(CalendarViewMode.Week, day, persist: false);
            Arrange(narrow, 510, 580);
            var narrowChips = Visuals(narrow.TimeGrid).OfType<CalendarGlassButton>().ToArray();
            require(narrowChips.Length >= 4 && narrowChips.All(b => Excerpt(b) is not { Visibility: Visibility.Visible }),
                "real narrow weekly overlaps hide previews rather than taking room from their title");
            narrow.Switch(CalendarViewMode.Day, day.AddDays(1), persist: false);
            Arrange(narrow, 510, 580);
            var nextDay = narrow.VisibleEvents.SingleOrDefault(row => row.LocalId == across.Id);
            require(nextDay is { LocalNote: "One event across midnight" } && nextDay.Start == day.AddHours(23.5) &&
                nextDay.End == day.AddDays(1).AddHours(1),
                "the same event and local note survive the midnight split in the real day view");
            pane.Switch(CalendarViewMode.Month, day, persist: false);
            Arrange(center.ChromeRoot, 1190, 818);
            var frame = Visuals(pane.MonthGrid).OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b) == "CalendarMonthFrame");
            var monthChips = Visuals(pane.MonthGrid).OfType<CalendarGlassButton>().ToArray();
            require(frame.BorderThickness.Right == 1 && frame.Child == pane.MonthGrid.Table &&
                pane.MonthGrid.Table.Children.OfType<Border>().Where(b => Grid.GetColumn(b) == 6).All(b => b.BorderThickness.Right == 0) &&
                monthChips.All(b => b.Content is TextBlock { TextWrapping: TextWrapping.NoWrap }) &&
                monthChips.Any(b => AutomationProperties.GetHelpText(b).Contains(secondLine, StringComparison.Ordinal)),
                "the monthly frame supplies a single outer edge while short chips remain single-line and notes remain available");
            capture(center.ChromeRoot, 1190, 818, "visual-notes-dark-month.png");

            int wrote = 0;
            var originalSlot = new CalendarSlot(day.AddHours(8), day.AddHours(10));
            form = CalendarEditWindow.CreateEditor(center, longEvent, originalSlot, new CategoryMap(), [],
                _ => { wrote++; return null; }, _ => { });
            var scene = (Panel)form.Content;
            scene.SetResourceReference(Panel.BackgroundProperty, "Surface");
            var formPicker = Logical(scene).OfType<ColorPicker>().Single();
            var noteBox = Logical(scene).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "CalendarEntryLocalNote");
            var formSave = Logical(scene).OfType<Button>().Single(t => AutomationProperties.GetAutomationId(t) == "CalendarEntrySave");
            require(formPicker.ColorHex == "#5283BC" && noteBox.Text == sample && !Logical(scene).OfType<TextBox>()
                .Any(t => t.Text == "#5283BC"), "the actual edit form opens its old swatch and notes but no HEX input");
            capture(scene, 520, 700, "visual-color-notes-editor.png");
            app.SetScreenPrivacy(true);
            formSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(!Logical(scene).OfType<TextBox>().Any() && wrote == 0 && pane.VisibleEvents.Length == 0 &&
                !Visuals(pane.TimeGrid).OfType<CalendarGlassButton>().Any() &&
                !Visuals(pane.MonthGrid).OfType<CalendarGlassButton>().Any(),
                "presentation privacy disconnects the editor and both calendar view trees; no note, tooltip or UIA field stays attached");
            app.SetScreenPrivacy(false);
            require(Logical(scene).OfType<TextBox>().Contains(noteBox) && noteBox.Text == sample && pane.VisibleEvents.Any(e => e.LocalNote == sample),
                "unmasking restores the same unsaved form controls and the original note without rewriting any record");

            foreach (var language in L.Languages)
            {
                app.SetLanguage(language.Code);
                require(L.HasNativeKey(language.Code, "Picker.Hue") && L.HasNativeKey(language.Code, "Picker.Value") &&
                    L.HasNativeKey(language.Code, "CalendarSkin.ColorScope") && L.HasNativeKey(language.Code, "LocalNote.Field") &&
                    L.T("CalendarNote.Label").Length > 0, $"{language.Code}: native color picker, local color scope and event notes labels");
            }
        }
        finally
        {
            if (app.ScreenPrivacy) app.SetScreenPrivacy(false);
            form?.Close();
            center.Width = width;
            center.Height = height;
            app.SetLanguage(originalLanguage);
            app.Preview(saved);
            center.ShowCalendar();
        }
    }

    private static void Arrange(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }
    private static IEnumerable<DependencyObject> Visuals(DependencyObject element)
    {
        yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); ++i)
            foreach (var child in Visuals(VisualTreeHelper.GetChild(element, i))) yield return child;
    }
    private static IEnumerable<DependencyObject> Logical(DependencyObject element)
    {
        yield return element;
        foreach (var part in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach (var child in Logical(part)) yield return child;
    }
}
