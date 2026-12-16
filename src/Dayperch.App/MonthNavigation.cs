// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

public partial class AgendaCard
{
    internal void SetMonth(bool enabled)
    {
        if (enabled == IsMonth) return;
        IsMonth = enabled;
        (enabled ? ChooseMonth : ChooseWeek).IsChecked = true;
        WeekStrip.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        MonthView.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SetPageLabels();
        if (!enabled) MonthCells.Children.Clear();
        Refresh();
        ViewChanged?.Invoke(enabled);
    }

    private void SetPageLabels()
    {
        string previous = L.T(IsMonth ? "Card.PreviousMonth" : "Card.PreviousWeek");
        string next = L.T(IsMonth ? "Card.NextMonth" : "Card.NextWeek");
        PrevPage.ToolTip = previous;
        NextPage.ToolTip = next;
        AutomationProperties.SetName(PrevPage, previous);
        AutomationProperties.SetName(NextPage, next);
    }

    internal void Page(int direction)
    {
        if (!IsMonth) { Move(direction * 7); return; }
        if (Selected.Year is 1 or 9999) return;
        SelectDay(Selected.AddMonths(direction));
    }

    private void DrawMonth()
    {
        var first = new DateTime(Selected.Year, Selected.Month, 1);
        var origin = WeekStart(first);
        bool keepFocus = MonthCells.IsKeyboardFocusWithin;
        MonthCells.Children.Clear();
        Button? active = null;
        int weeks = ((first - origin).Days + DateTime.DaysInMonth(first.Year, first.Month) + 6) / 7;
        MonthCells.Rows = weeks;
        SizeMonth();
        for (int i = 0; i < 7 * weeks; i++)
        {
            var date = origin.AddDays(i);
            bool chosen = date == Selected, today = date == _now.Date, adjacent = date.Month != Selected.Month;
            var colors = Markers(date);
            bool scheduled = colors.Length > 0;
            string description = DescribeDay(date, today, chosen, scheduled);
            var cell = new Grid();
            var number = Label(date.Day.ToString(L.Culture), chosen ? "OnAccent" : today ? "Accent" :
                adjacent ? "Muted" : "Text", 13, chosen || today);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            number.Margin = new Thickness(0, 0, 0, 3);
            if (adjacent && !scheduled) number.Opacity = .65;
            cell.Children.Add(number);
            if (scheduled)
            {
                var dot = Dots(colors, chosen);
                dot.Margin = new(0,0,0,2);
                cell.Children.Add(dot);
            }
            var button = new Button { Padding = new(0), Margin = new(3,0,3,0), MinHeight = 0, Content = cell,
                ToolTip = description, Tag = date, IsTabStop = chosen, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            if (chosen)
            {
                button.SetResourceReference(BackgroundProperty, "Accent");
                active = button;
            }
            else if (today) button.SetResourceReference(BorderBrushProperty, "Accent");
            AutomationProperties.SetName(button, description);
            button.Click += (_, _) => SelectDay(date);
            button.PreviewKeyDown += MonthKey;
            MonthCells.Children.Add(button);
        }
        if (keepFocus) active?.Focus();
    }

    private void SizeMonth() => MonthCells.Height = _style.Compact ? 30 * MonthCells.Rows :
        Math.Clamp(ActualHeight - 292, 22 * MonthCells.Rows, 30 * MonthCells.Rows);

    private void MonthKey(object sender, KeyEventArgs e)
    {
        int offset = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -7, Key.Down => 7, _ => 0 };
        if (offset != 0)
        {
            e.Handled = true;
            Move(offset);
        }
        else if (e.Key == Key.Home)
        {
            e.Handled = true;
            SelectDay(_now.Date);
        }
    }
}
