// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;

namespace Dayperch.App;

internal static class AgendaOverviewChecks
{
    internal static void Run(Action<bool, string> require)
    {
        int selectedDays = 0;
        var window = new AgendaWindow((_, range) => { selectedDays = range; return []; });
        var controls = window.RangeChoices.Children.OfType<RadioButton>().ToArray();
        require(controls.Length == 3 && controls[0].IsChecked == true && selectedDays == 7 &&
            controls.All(c => c.MinHeight >= 36 && c.Focusable && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(c))),
            "upcoming agenda presents three labeled, focusable and comfortably sized horizon choices");
        controls[1].IsChecked = true;
        require(selectedDays == 14 && controls[0].IsChecked == false, "agenda horizon updates to 14 days and clears previous choice");
        controls[2].IsChecked = true;
        require(selectedDays == 31 && controls[1].IsChecked == false, "agenda horizon updates to 31 days and remains single-select");
        var panel = window.RangeChoices;
        panel.Measure(new Size(180, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 180, panel.DesiredSize.Height));
        require(panel.DesiredSize.Height >= 2 * controls[0].MinHeight,
            "agenda horizon choices wrap instead of clipping in a narrow layout");
        window.Close();
        var day = new DateTime(2026, 12, 14);
        PlanEntry Make(int days, string title, int? start = null, bool task = false, bool done = false,
            DateTime? end = null, string category = "") => new(Guid.NewGuid(), day.AddDays(days), title,
                start.HasValue ? TimeSpan.FromHours(start.Value) : null, task, done, end, category);
        PlanEntry[] plans = [Make(-1, "ongoing", 23, end: day.AddHours(2)), Make(0, "all-day"),
            Make(0, "task", 10, task: true), Make(0, "done", 11, task: true, done: true),
            Make(0, "hidden", 12, category: "Private"), Make(0, "next", 13),
            Make(6, "last week day"), Make(7, "second week"), Make(14, "month only"),
            Make(30, "last month day"), Make(31, "out of range")];
        var categories = new CategoryMap();
        categories.Set("Private", false, null);
        var week = AgendaOverview.List([], plans, categories, day, 7);
        var fortnight = AgendaOverview.List([], plans, categories, day, 14);
        var month = AgendaOverview.List([], plans, categories, day, 31);
        require(week.Any(x => x.Title == "last week day") && !week.Any(x => x.Title == "second week") &&
            fortnight.Any(x => x.Title == "second week") && !fortnight.Any(x => x.Title == "month only") &&
            month.Any(x => x.Title == "last month day") && !month.Any(x => x.Title == "out of range"),
            "agenda follows inclusive 7, 14 and 31 day limits");
        require(week.Any(x => x.Title == "ongoing" && x.Day == day) && week.Any(x => x.Title == "task") &&
            !week.Any(x => x.Title is "done" or "hidden"), "agenda includes overnight events but omits completed or hidden tasks");
        var withNote = AgendaOverview.List([], [Make(0, "A checked passage", 12) with
            { LocalNote = "Fictional second line" }], categories, day, 7).Single();
        require(withNote.Note == "Fictional second line", "upcoming agenda retains the local event note as a separate field");
        var styled = new AgendaWindow((nowDay, _) =>
            [new(nowDay, "测试予定・日程", nowDay.AddHours(12), nowDay.AddHours(13), false, false, "", withNote.Note)],
            new Options(TextSize: 20, LineGap: 7));
        try
        {
            var frame = (DockPanel)styled.Content;
            var body = frame.Children.OfType<DockPanel>().Single();
            var items = body.Children.OfType<ListBox>().Single();
            styled.ShowActivated = false;
            styled.Opacity = 0;
            styled.Show();
            styled.UpdateLayout();
            // Inspect the realized event row, not an unsealed DataTemplate with no backing item.
            var container = (ListBoxItem)items.ItemContainerGenerator.ContainerFromIndex(1);
            var actualText = Visuals(container).OfType<TextBlock>().ToArray();
            var labels = new[] {
                actualText.Single(x => x.Text == "测试予定・日程"),
                actualText.Single(x => x.Text.Contains("12:00", StringComparison.Ordinal)),
                actualText.Single(x => x.Text == withNote.Note)
            };
            require(ScrollViewer.GetVerticalScrollBarVisibility(items) == ScrollBarVisibility.Auto &&
                labels.Select(x => x.FontSize).SequenceEqual(new double[] { 20, 18, 18 }) &&
                Math.Abs(labels[0].LineHeight - 33) < .001 && labels[1].LineHeight > labels[1].FontSize &&
                labels.All(x => x.TextWrapping == TextWrapping.Wrap),
                "upcoming agenda uses the configured title size and line spacing, smaller time and note, and an explicit vertical scroll viewer");
            foreach (var (locale, sample) in new[] { ("zh-CN", "需要自动换行的稍长的日程标题"), ("ja-JP", "自動改行される長めの予定の件名") })
            {
                var sampleText = new FormattedText(sample, CultureInfo.GetCultureInfo(locale),
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI, Yu Gothic UI, Global User Interface"),
                    labels[0].FontSize, Brushes.Black, 1.5) { MaxTextWidth = 100 };
                require(sampleText.Height > labels[0].LineHeight && sampleText.BuildGeometry(new Point()).Bounds.Width > 1,
                    $"{locale}: localized narrow agenda titles have wrapping glyph outlines at 150 percent simulated scale");
            }
        }
        finally { styled.Close(); }
        var now = day.AddHours(9);
        require(AgendaOverview.Next(week, now)?.Title == "next" &&
            AgendaOverview.MinutesRemaining(day.AddHours(13), now) == 240 &&
            AgendaOverview.MinutesRemaining(now.AddSeconds(1), now) == 1,
            "countdown omits tasks, all-day and ongoing events and rounds positive seconds up");
    }
    private static System.Collections.Generic.IEnumerable<DependencyObject> Visuals(DependencyObject element)
    {
        yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var child in Visuals(VisualTreeHelper.GetChild(element, i))) yield return child;
    }
}
