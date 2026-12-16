// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dayperch.Core;

namespace Dayperch.App;

internal static class CalendarEditWindow
{
    private static FrameworkElement Field(string label, Control value)
    {
        var panel = new StackPanel { Margin = new(0, 0, 0, 10) };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) });
        panel.Children.Add(value);
        AutomationProperties.SetName(value, label);
        return panel;
    }

    private static Window Shell(Window owner, string title, FrameworkElement content)
    {
        var caption = new WindowCaption();
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        grid.Children.Add(caption);
        Grid.SetRow(content, 1);
        grid.Children.Add(content);
        var window = new Window
        {
            Owner = owner, Title = title, Width = Math.Min(520, SystemParameters.WorkArea.Width),
            SizeToContent = SizeToContent.Height, MaxHeight = Math.Max(440, SystemParameters.WorkArea.Height - 20),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = grid,
            ShowInTaskbar = false, ResizeMode = ResizeMode.CanResize
        };
        window.SetResourceReference(Control.BackgroundProperty, "Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Text");
        window.SetResourceReference(Control.FontFamilyProperty, "UiFamily");
        caption.Attach(window, grid);
        if (Application.Current is App app)
        {
            // Remove the rendered form while presenting, not merely a cover over its UIA tree.
            // The detached controls keep the draft so it comes back intact on unmask.
            var hidden = new Border { Padding = new Thickness(24), Child = new TextBlock {
                Text = L.T("Planning.Privacy"), TextWrapping = TextWrapping.Wrap } };
            hidden.SetResourceReference(Border.BackgroundProperty, "Surface");
            Grid.SetRow(hidden, 1);
            void PrivacyChanged()
            {
                if (app.ScreenPrivacy && grid.Children.Contains(content))
                {
                    grid.Children.Remove(content);
                    grid.Children.Add(hidden);
                }
                else if (!app.ScreenPrivacy && grid.Children.Contains(hidden))
                {
                    grid.Children.Remove(hidden);
                    grid.Children.Add(content);
                }
            }
            app.ScreenPrivacyChanged += PrivacyChanged;
            window.Closed += (_, _) => app.ScreenPrivacyChanged -= PrivacyChanged;
            PrivacyChanged();
        }
        return window;
    }

    internal static void Edit(Window owner, PlanEntry? original, CalendarSlot slot, CategoryMap map,
        string[] known, Func<PlanEntry, string?> persist)
    {
        var window = CreateEditor(owner, original, slot, map, known, persist, dialog => dialog.DialogResult = true);
        window.ShowDialog();
    }

    // The close callback runs only after a successful write. The form and all field choices survive a failed write.
    internal static Window CreateEditor(Window owner, PlanEntry? original, CalendarSlot slot, CategoryMap map,
        string[] known, Func<PlanEntry, string?> persist, Action<Window> persisted)
    {
        Guid entryId = original?.Id ?? Guid.NewGuid();
        var title = new TextBox { Text = original?.Title ?? "", MaxLength = PlanStore.MaxTitle };
        TypographyPolicy.UseReadingFont(title);
        AutomationProperties.SetAutomationId(title, "CalendarEntryTitle");
        var allDay = new CheckBox { Content = L.T("Card.AllDay"), IsChecked = slot.AllDay, Margin = new(0, 0, 0, 8) };
        var startDate = Dates(slot.Start.Date);
        var endDate = Dates(slot.AllDay ? slot.End.AddTicks(-1).Date : slot.End.Date);
        var startClock = new ClockInput { Text = slot.Start.ToString("HH:mm", CultureInfo.InvariantCulture), MaxLength = 5 };
        var endClock = new ClockInput { Text = slot.End.ToString("HH:mm", CultureInfo.InvariantCulture), MaxLength = 5 };
        TypographyPolicy.UseAlignedNumbers(startClock);
        TypographyPolicy.UseAlignedNumbers(endClock);
        var category = new ComboBox { MinWidth = 180 };
        var choices = map.Keys(known).Where(key => !map.IsArchived(key)).ToList();
        if (original?.Category is { Length: > 0 } old && !choices.Contains(old, StringComparer.OrdinalIgnoreCase)) choices.Add(old);
        var options = new[] { new CalendarViewChoice<string>("", L.T("CalView.Unfiled")) }.Concat(choices
            .Select(key => new CalendarViewChoice<string>(key, map.DisplayName(key)))).ToArray();
        category.ItemsSource = options;
        category.SelectedItem = options.FirstOrDefault(option => StringComparer.OrdinalIgnoreCase.Equals(option.Value, original?.Category)) ?? options[0];
        var color = new ColorPicker { ColorHex = original?.EventColorHex, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(color, "CalendarEventColor");
        var sample = new Border { Width = 25, Height = 25, CornerRadius = new(4), Margin = new(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
        sample.SetResourceReference(Border.BorderBrushProperty, "Border");
        var colorLine = new DockPanel();
        DockPanel.SetDock(sample, Dock.Right);
        colorLine.Children.Add(sample);
        colorLine.Children.Add(color);
        void ColorPreview()
        {
            sample.Background = CategoryMap.Swatch(color.ColorHex ??
                map.Color((category.SelectedItem as CalendarViewChoice<string>)?.Value ?? "") ?? CalendarProjection.PersonalColor);
        }
        color.ColorChanged += (_, _) => ColorPreview();
        category.SelectionChanged += (_, _) => ColorPreview();
        ColorPreview();

        var repeat = new ComboBox();
        var repeats = Enum.GetValues<CalendarRepeat>().Select(rule =>
            new CalendarViewChoice<CalendarRepeat>(rule, L.T("CalView.Repeat" + rule))).ToArray();
        repeat.ItemsSource = repeats;
        repeat.SelectedItem = repeats.First(option => option.Value == (original?.Repeat ?? CalendarRepeat.None));
        var last = Dates(original?.RepeatUntil);
        last.IsEnabled = original?.Repeat is not (null or CalendarRepeat.None);
        repeat.SelectionChanged += (_, _) => last.IsEnabled = repeat.SelectedItem is CalendarViewChoice<CalendarRepeat> { Value: not CalendarRepeat.None };

        var panel = new StackPanel { Margin = new(20, 14, 20, 12) };
        if (original?.Repeat is not (null or CalendarRepeat.None))
            panel.Children.Add(new TextBlock { Text = L.T("CalView.SeriesWarning"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 9) });
        panel.Children.Add(Field(L.T("Google.EventTitle"), title));
        panel.Children.Add(allDay);
        var dates = new UniformGrid { Rows = 1, Columns = 2 };
        dates.Children.Add(Field(L.T("Plans.StartDate"), startDate));
        dates.Children.Add(Field(L.T("Plans.EndDate"), endDate));
        panel.Children.Add(dates);
        var clocks = new UniformGrid { Rows = 1, Columns = 2 };
        clocks.Children.Add(Field(L.T("Plans.Start"), startClock));
        clocks.Children.Add(Field(L.T("Plans.End"), endClock));
        clocks.Visibility = slot.AllDay ? Visibility.Collapsed : Visibility.Visible;
        allDay.Checked += (_, _) => clocks.Visibility = Visibility.Collapsed;
        allDay.Unchecked += (_, _) => clocks.Visibility = Visibility.Visible;
        panel.Children.Add(clocks);
        panel.Children.Add(Field(L.T("Plans.Category"), category));
        panel.Children.Add(new TextBlock { Text = L.T("CalendarSkin.EventColor"), FontWeight = FontWeights.SemiBold,
            Margin = new(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap });
        AutomationProperties.SetName(color, L.T("CalendarSkin.EventColor"));
        AutomationProperties.SetName(sample, L.T("Picker.Preview"));
        panel.Children.Add(colorLine);
        var colorHint = new TextBlock { Text = L.T("CalendarSkin.ColorScope"), TextWrapping = TextWrapping.Wrap };
        colorHint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(colorHint);
        var recurrence = new UniformGrid { Rows = 1, Columns = 2, Margin = new(0, 9, 0, 0) };
        recurrence.Children.Add(Field(L.T("CalView.Repeat"), repeat));
        recurrence.Children.Add(Field(L.T("CalView.Until"), last));
        panel.Children.Add(recurrence);
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 5) };
        notice.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        AutomationProperties.SetAutomationId(notice, "CalendarEntryNotice");
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        var note = new TextBox { Text = original?.LocalNote ?? "", AcceptsReturn = true, MinHeight = 72,
            MaxHeight = 150, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxLength = PlanStore.MaxLocalNote * 2 };
        TypographyPolicy.UseReadingFont(note);
        AutomationProperties.SetAutomationId(note, "CalendarEntryLocalNote");
        panel.Children.Add(Field(L.T("LocalNote.Field"), note));
        panel.Children.Add(notice);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = L.T("Shell.Cancel"), IsCancel = true, Padding = new(10, 4, 10, 4), Margin = new(0, 0, 6, 0) };
        var save = new Button { Content = L.T("Intro.Save"), IsDefault = true, Padding = new(12, 4, 12, 4) };
        save.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        AutomationProperties.SetAutomationId(save, "CalendarEntrySave");
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        panel.Children.Add(actions);

        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var dialog = Shell(owner, L.T(original == null ? "CalView.New" : "CalView.Edit"), scroll);
        save.Click += (_, _) =>
        {
            if (Application.Current is App { ScreenPrivacy: true }) return;
            string name = title.Text.Trim();
            if (name.Length is 0 or > PlanStore.MaxTitle || name.Any(char.IsControl))
            { notice.Text = L.T("Intro.InvalidTitle"); return; }
            string? explicitColor = color.ColorHex;
            if (startDate.SelectedDate is not DateTime start || endDate.SelectedDate is not DateTime end)
            { notice.Text = L.T("Plans.BadDate"); return; }
            bool all = allDay.IsChecked == true;
            // Calendar selections are local wall-clock values, not instants. WPF preserves input Kind.
            // Keep exactly the selected date/time; never change it by converting between time zones.
            var from = DateTime.SpecifyKind(start.Date, DateTimeKind.Unspecified);
            var through = DateTime.SpecifyKind(end.Date, DateTimeKind.Unspecified);
            TimeSpan? time = null;
            DateTime finish;
            if (all) finish = through.AddDays(1);
            else
            {
                if (!Clock(startClock.Text, out TimeSpan startsAt) || !Clock(endClock.Text, out TimeSpan endsAt))
                { notice.Text = L.T("Intro.InvalidTime"); return; }
                from += startsAt;
                time = startsAt;
                finish = through + endsAt;
            }
            var rule = (repeat.SelectedItem as CalendarViewChoice<CalendarRepeat>)?.Value ?? CalendarRepeat.None;
            DateTime? until = rule == CalendarRepeat.None || last.SelectedDate is not { } lastDay ? null :
                DateTime.SpecifyKind(lastDay.Date, DateTimeKind.Unspecified);
            if (finish <= from) { notice.Text = L.T("Plans.BadEnd"); return; }
            var clockIssue = LocalClockSafety.Check(new(from, finish, all));
            if (clockIssue != LocalClockIssue.None) { notice.Text = L.T("LocalClock." + clockIssue); return; }
            if (rule != CalendarRepeat.None && (finish - from > TimeSpan.FromDays(31) || until < from.Date))
            { notice.Text = L.T("CalView.BadRepeat"); return; }
            var chosen = (category.SelectedItem as CalendarViewChoice<string>)?.Value ?? "";
            if (!PlanStore.TryNormalizeLocalNote(note.Text, out var localNote))
            {
                notice.Text = L.T("LocalNote.Invalid", PlanStore.MaxLocalNote);
                notice.BringIntoView();
                note.Focus();
                return;
            }
            var draft = new PlanEntry(entryId, from.Date, name, time, false, false,
                finish, chosen, EventColorHex: explicitColor, Repeat: rule, RepeatUntil: until, LocalNote: localNote);
            if (persist(draft) is { } error)
            {
                notice.Text = L.T(error);
                notice.BringIntoView();
                return;
            }
            persisted(dialog);
        };
        dialog.Loaded += (_, _) =>
        {
            if (Application.Current is not App { ScreenPrivacy: true }) { title.Focus(); title.SelectAll(); }
        };
        return dialog;
    }

    private static DatePicker Dates(DateTime? date) => new()
    {
        SelectedDate = date,
        DisplayDateStart = new DateTime(1901, 1, 1),
        DisplayDateEnd = new DateTime(2100, 1, 1),
        Margin = new(0, 0, 7, 0)
    };

    private static bool Clock(string value, out TimeSpan time) => ClockInput.TryReadClock(value, out time);

    internal static string? Details(Window owner, CalendarDisplayEvent item, bool google, string? localNote = null)
    {
        var panel = new StackPanel { Margin = new(22, 14, 22, 12) };
        var titleText = new TextBlock { Text = item.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        TypographyPolicy.UseReadingFont(titleText);
        panel.Children.Add(titleText);
        string timing = item.AllDay
            ? $"{L.T("Card.AllDay")}: {item.Start.ToString("D", L.Culture)}{(item.End.AddTicks(-1).Date > item.Start.Date ? " – " + item.End.AddTicks(-1).ToString("D", L.Culture) : "")}"
            : $"{item.Start.ToString("g", L.Culture)} – {item.End.ToString("g", L.Culture)}";
        panel.Children.Add(new TextBlock { Text = timing, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 3) });
        panel.Children.Add(new TextBlock { Text = item.Calendar + (item.Category.Length > 0 ? " · " + item.Category : ""), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = L.T(item.Editable ? (item.Repeating ? "CalView.SeriesWarning" : "CalView.Local") : "CalView.ReadOnly"),
            TextWrapping = TextWrapping.Wrap, Margin = new(0, 7, 0, 11)
        });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = L.T("CalView.Close"), IsCancel = true };
        actions.Children.Add(close);
        panel.Children.Add(actions);
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (!string.IsNullOrEmpty(localNote))
        {
            var noteBody = new TextBox { Text = localNote, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 240, MinHeight = 56 };
            TypographyPolicy.UseReadingFont(noteBody);
            panel.Children.Add(Field(L.T("CalendarNote.Label"), noteBody));
        }
        var dialog = Shell(owner, L.T("CalView.Details"), scroll);
        string? result = null;
        void Option(string name, string value)
        {
            var button = new Button { Content = L.T(name), Margin = new(5, 0, 0, 0), Padding = new(8, 4, 8, 4) };
            button.Click += (_, _) =>
            {
                if (Application.Current is App { ScreenPrivacy: true }) return;
                result = value; dialog.DialogResult = true;
            };
            actions.Children.Add(button);
        }
        if (item.Editable)
        {
            Option(item.Repeating ? "CalView.EditSeries" : "CalView.Edit", "edit");
            Option(item.Repeating ? "CalView.DeleteSeries" : "Intro.DeleteLabel", "delete");
        }
        else if (google) Option("Google.Open", "google");
        _ = dialog.ShowDialog();
        return result;
    }
}

