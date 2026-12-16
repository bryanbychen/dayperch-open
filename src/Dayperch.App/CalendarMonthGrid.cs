// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

// Main-window month calendar. Uses the same timestamp projection as the week/day views.
internal sealed class CalendarMonthGrid : UserControl
{
    private readonly Grid _grid = new() { ClipToBounds = true };
    private readonly Dictionary<DateTime, Button> _dates = new();
    private DateTime _focused;
    private DayOfWeek _weekStart;
    private IReadOnlyList<CalendarDisplayEvent> _events = [];
    private Popup? _popup;
    private bool _hasMonth, _compact;

    internal Grid Table => _grid;
    internal event Action<DateTime>? DateInvoked;
    internal event Action<CalendarDisplayEvent>? EventInvoked;

    public CalendarMonthGrid()
    {
        UseLayoutRounding = true;
        // The scroll content owns the ending border; the last column does not draw a duplicate.
        var frame = new Border { BorderThickness = new Thickness(1, 1, 1, 0), Child = _grid, SnapsToDevicePixels = true };
        AutomationProperties.SetAutomationId(frame, "CalendarMonthFrame");
        frame.SetResourceReference(Border.BorderBrushProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Border");
        Content = new ScrollViewer
        {
            Content = frame, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Continue);
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 570;
            if (_compact == compact || !_hasMonth) return;
            _compact = compact;
            Build();
        };
        Unloaded += (_, _) => CloseOverflow();
    }

    internal void Render(DateTime focusedDay, DayOfWeek firstDayOfWeek, IReadOnlyList<CalendarDisplayEvent> events)
    {
        _focused = focusedDay.Date; _weekStart = firstDayOfWeek; _events = events; _hasMonth = true;
        _compact = ActualWidth is > 0 and < 570;
        Build();
    }

    // Nullable edge cells protect the first and last representable DateTime months.
    internal static DateTime?[] MonthDates(DateTime month, DayOfWeek firstDay)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        int lead = ((int)first.DayOfWeek - (int)firstDay + 7) % 7;
        int weeks = (lead + DateTime.DaysInMonth(month.Year, month.Month) + 6) / 7;
        var result = new DateTime?[weeks * 7];
        for (int i = 0; i < result.Length; i++)
        {
            long ticks = first.Ticks + (i - lead) * TimeSpan.TicksPerDay;
            if (ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks) result[i] = new DateTime(ticks);
        }
        return result;
    }

    internal static bool OccursOn(CalendarDisplayEvent item, DateTime day) =>
        item.Start.Date <= day.Date &&
        (item.End > item.Start ? item.End > day.Date : item.Start.Date == day.Date);

    private void Build()
    {
        bool restoreFocus = _grid.IsKeyboardFocusWithin;
        var formerDate = (Keyboard.FocusedElement as FrameworkElement)?.Tag is DateTime date ? date : _focused;
        CloseOverflow(false);
        _dates.Clear();
        _grid.Children.Clear(); _grid.ColumnDefinitions.Clear(); _grid.RowDefinitions.Clear();
        var days = MonthDates(_focused, _weekStart);
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < days.Length / 7; i++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 100 });

        for (int i = 0; i < 7; i++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
            var weekday = (DayOfWeek)(((int)_weekStart + i) % 7);
            var heading = new TextBlock
            {
                Text = L.Culture.DateTimeFormat.GetAbbreviatedDayName(weekday),
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(2, 4, 2, 7)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            AutomationProperties.SetName(heading, L.Culture.DateTimeFormat.GetDayName(weekday));
            var headerCell = TableCell(heading, last: i == 6);
            headerCell.SetResourceReference(Border.BackgroundProperty, "Surface");
            Grid.SetColumn(headerCell, i);
            _grid.Children.Add(headerCell);
        }
        for (int i = 0; i < days.Length; i++)
        {
            if (days[i] is not DateTime day)
            {
                var empty = TableCell(last: i % 7 == 6);
                Grid.SetColumn(empty, i % 7); Grid.SetRow(empty, 1 + i / 7);
                _grid.Children.Add(empty);
                continue;
            }
            var list = _events.Where(item => OccursOn(item, day)).OrderByDescending(item => item.AllDay)
                .ThenBy(item => item.Start).ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Key, StringComparer.Ordinal).ToArray();
            var cell = BuildDay(day, list, last: i % 7 == 6);
            Grid.SetColumn(cell, i % 7); Grid.SetRow(cell, 1 + i / 7);
            _grid.Children.Add(cell);
        }
        if (restoreFocus && _dates.TryGetValue(formerDate, out var previous)) previous.Focus();
    }

    private static Border TableCell(UIElement? content = null, bool last = false)
    {
        var cell = new Border { Child = content, BorderThickness = new Thickness(0, 0, last ? 0 : 1, 1),
            ClipToBounds = true, SnapsToDevicePixels = true };
        cell.SetResourceReference(Border.BorderBrushProperty, "Border");
        return cell;
    }

    private Border BuildDay(DateTime day, CalendarDisplayEvent[] items, bool last)
    {
        bool selected = day == _focused, today = day == DateTime.Today, adjacent = day.Month != _focused.Month;
        var content = new StackPanel();
        var cell = TableCell(content, last);
        cell.Padding = new Thickness(_compact ? 3 : 5);
        cell.SetResourceReference(Border.BackgroundProperty, selected ? "Tint" : adjacent ? "Surface" : "Background");

        var heading = new Button
        {
            Content = DateBadge(day, today, selected, adjacent), Tag = day, MinHeight = 26, Padding = new Thickness(2, 0, 2, 0),
            FontWeight = selected || today ? FontWeights.Bold : FontWeights.Normal,
            HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2)
        };
        heading.FocusVisualStyle = MonthFocusStyle();
        if (selected)
        {
            // The square in the date badge identifies the selected date independently of its tint.
            heading.SetResourceReference(Control.BorderBrushProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Accent");
        }
        string label = day.ToString("D", L.Culture) + (today ? L.T("Card.DateToday") : "") +
            (selected ? L.T("Card.DateSelected") : "") + (items.Length > 0 ? L.T("Card.DateScheduled") : "");
        heading.ToolTip = label;
        AutomationProperties.SetName(heading, label);
        heading.Click += (_, _) => { CloseOverflow(); DateInvoked?.Invoke(day); };
        heading.PreviewKeyDown += MoveFocus;
        content.Children.Add(heading);
        _dates[day] = heading;

        int capacity = _compact ? 1 : 2;
        foreach (var item in items.Take(capacity)) content.Children.Add(EventButton(item, day, false));
        if (items.Length > capacity)
        {
            int remaining = items.Length - capacity;
            var more = new Button
            {
                Content = "+" + remaining.ToString(L.Culture), Tag = day, MinHeight = 22, Padding = new Thickness(1, 0, 1, 0),
                FontSize = 11, HorizontalContentAlignment = HorizontalAlignment.Center
            };
            more.FocusVisualStyle = MonthFocusStyle();
            string name = L.T("Locales.ShowMore", remaining);
            AutomationProperties.SetName(more, name); more.ToolTip = name;
            more.Click += (_, _) => OpenOverflow(more, day, items.Skip(capacity).ToArray());
            content.Children.Add(more);
        }
        return cell;
    }

    private static FrameworkElement DateBadge(DateTime day, bool today, bool selected, bool adjacent)
    {
        var numeral = new TextBlock { Text = day.Day.ToString(L.Culture),
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        numeral.SetResourceReference(TextBlock.ForegroundProperty, SystemParameters.HighContrast
            ? (today ? SystemColors.HighlightTextBrushKey : SystemColors.WindowTextBrushKey)
            : today ? "OnAccent" : adjacent ? "Muted" : "Text");
        var badge = new Border { Child = numeral, Width = 22, Height = 22, CornerRadius = new(11) };
        if (today) badge.SetResourceReference(Border.BackgroundProperty,
            SystemParameters.HighContrast ? SystemColors.HighlightBrushKey : "Accent");
        var layout = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // Reserve the square position on every day to keep the numeral centered.
        layout.Children.Add(new Border { Width = 4, Margin = new Thickness(0, 0, 2, 0) });
        layout.Children.Add(badge);
        var square = new Border { Width = 4, Height = 4, Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Visibility = selected ? Visibility.Visible : Visibility.Hidden };
        square.SetResourceReference(Border.BackgroundProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Text");
        layout.Children.Add(square);
        return layout;
    }

    private static Style MonthFocusStyle()
    {
        var frame = new FrameworkElementFactory(typeof(Rectangle));
        frame.SetValue(Shape.StrokeThicknessProperty, 2d);
        frame.SetValue(Shape.StrokeDashArrayProperty, new DoubleCollection([2, 1]));
        frame.SetValue(FrameworkElement.MarginProperty, new Thickness(1));
        frame.SetResourceReference(Shape.StrokeProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Text");
        return new Style(typeof(Control)) { Setters = { new Setter(Control.TemplateProperty,
            new ControlTemplate(typeof(Control)) { VisualTree = frame }) } };
    }

    private static string DisplayTime(CalendarDisplayEvent item, DateTime day)
    {
        if (item.AllDay) return L.T("Card.AllDay");
        string start = item.Start.Date < day ? "00:00" : item.Start.ToString("HH:mm", L.Culture);
        if (item.End <= item.Start) return start;
        string end = item.End.Date > day ? "24:00" : item.End.ToString("HH:mm", L.Culture);
        return start + " – " + end;
    }

    private Button EventButton(CalendarDisplayEvent item, DateTime day, bool overflow)
    {
        string title = item.IsTask ? (item.TaskDone ? "✓ " : "□ ") + item.Title : item.Title;
        string description = DisplayTime(item, day) + " · " + title;
        if (!string.IsNullOrWhiteSpace(item.Calendar)) description += " · " + item.Calendar;
        if (!string.IsNullOrWhiteSpace(item.Category)) description += " · " + item.Category;
        if (item.Repeating) description += " · " + L.T("Locales.Repeating");
        var eventText = new TextBlock { Text = overflow ? description : title,
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = overflow ? 13 : 11,
            VerticalAlignment = VerticalAlignment.Center };
        TypographyPolicy.UseReadingFont(eventText);
        string background = overflow ? "Surface" : day == _focused ? "Tint" : day.Month != _focused.Month ? "Surface" : "Background";
        var button = new CalendarGlassButton(item.ColorHex, CalendarGlassDensity.Month, background)
        {
            Content = eventText, Tag = day, ToolTip = description, MinHeight = overflow ? 30 : 21,
            Padding = new Thickness(4, 0, 2, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, description);
        if (item.LocalNote is { Length: > 0 } note)
        {
            string noteText = L.T("CalendarNote.Label") + ": " + note;
            button.ToolTip = description + "\n\n" + noteText;
            AutomationProperties.SetHelpText(button, noteText);
        }
        button.Click += (_, _) => { CloseOverflow(false); EventInvoked?.Invoke(item); };
        return button;
    }

    private void MoveFocus(object sender, KeyEventArgs e)
    {
        if (sender is not Button { Tag: DateTime day } || Keyboard.Modifiers != ModifierKeys.None) return;
        int offset = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -7, Key.Down => 7, _ => 0 };
        long ticks = day.Ticks + offset * TimeSpan.TicksPerDay;
        if (e.Key != Key.Home && (offset == 0 || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)) return;
        DateTime target = e.Key == Key.Home ? _focused : new DateTime(ticks);
        if (_dates.TryGetValue(target, out var control)) { e.Handled = true; control.Focus(); }
    }

    private void OpenOverflow(Button anchor, DateTime day, CalendarDisplayEvent[] items)
    {
        CloseOverflow(false);
        var panel = new StackPanel();
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        Button? first = null;
        foreach (var item in items)
        {
            var row = EventButton(item, day, true);
            row.Margin = new Thickness(0, 1, 0, 1);
            first ??= row;
            panel.Children.Add(row);
        }
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 265, Focusable = false };
        var shell = new Border { Width = 286, Padding = new Thickness(7),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scroll };
        shell.SetResourceReference(Border.BackgroundProperty, "Surface");
        shell.SetResourceReference(Border.BorderBrushProperty, "Accent");
        var popup = new Popup { Child = shell, PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        shell.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseOverflow();
        };
        popup.Closed += (_, _) => { if (_popup == popup) _popup = null; };
        _popup = popup;
        popup.IsOpen = true;
        if (first != null)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (popup.IsOpen) first.Focus(); }));
    }

    private void CloseOverflow(bool restoreFocus = true)
    {
        if (_popup is not { } popup) return;
        _popup = null;
        popup.IsOpen = false;
        if (restoreFocus && popup.PlacementTarget is Button anchor) anchor.Focus();
    }
}
