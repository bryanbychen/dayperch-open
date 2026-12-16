// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal static class CalendarGlassChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        static Color Hex(string hex) => CalendarGlass.Parse(hex) ?? throw new InvalidDataException("bad glass fixture");
        Color[] swatches = new[] {"#AD392D", "#E49761", "#159B89", "#266ADC", "#B452A5", "#677785", "#FFFFFF",
            "#000000", "#00FF00", "#FFFF00", "#FF00FF", "#011239", "#FFF0E8" }.Select(Hex).ToArray();
        foreach (var choice in new[] { ThemeChoice.Light, ThemeChoice.Dark })
            foreach (var set in Enum.GetValues<ColorSet>())
            {
                var theme = Themes.Resolve(choice, false, set);
                var accent = Hex(theme.Accent);
                var ink = Hex(theme.Text);
                var test = (from surface in new[] { Hex(theme.Surface), Hex(theme.Background), Hex(theme.Tint) }
                    from tone in swatches
                    from density in Enum.GetValues<CalendarGlassDensity>()
                    select (tone, density, paint: CalendarGlass.Mix(surface, tone, ink, accent, density))).ToArray();
                require(test.All(x => x.paint.Rail == x.tone && x.paint.Top.A == 255 && x.paint.Bottom.A == 255 &&
                    x.paint.Text.A == 255 && x.paint.Focus.A == 255 &&
                    CalendarGlass.Contrast(x.paint.Text, x.paint.Top) >= 4.5 && CalendarGlass.Contrast(x.paint.Text, x.paint.Bottom) >= 4.5 &&
                    CalendarGlass.Contrast(x.paint.Focus, x.paint.Top) >= 3 && CalendarGlass.Contrast(x.paint.Focus, x.paint.Bottom) >= 3),
                    $"glass {choice}/{set}: opaque pre-mixed fill, untouched category rail, at least 4.5:1 ink and 3:1 focus in every tested color/state");
                require(test.Where(x => x.density == CalendarGlassDensity.Month).All(x => x.paint.Top == x.paint.Bottom &&
                    x.paint.Radius == 3 && x.paint.Edge.A == 0) &&
                    test.Where(x => x.density == CalendarGlassDensity.Timed).All(x => x.paint.Radius == 6),
                    $"glass {choice}/{set}: month remains a quiet single-line chip; timed cards remain softly rounded");
            }

        var options = app.Saved;
        var center = app.Center;
        double oldWidth = center.Width, oldHeight = center.Height;
        string locale = L.Code;
        var day = new DateTime(2030, 7, 1);
        var folder = Path.Combine(directory, "glass-fictional-profile");
        Window? testHost = null;
        try
        {
            app.SetLanguage("en");
            app.Preview(options with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust });
            var sample = new CalendarGlassButton("#FF7627", CalendarGlassDensity.Timed, "Surface")
                { Content = new TextBlock { Text = "Color and contrast" }, Opacity = 1 };
            // A real WPF resource update is propagated through a PresentationSource, not to detached controls.
            testHost = new Window { Content = sample, Width = 168, Height = 64, ShowActivated = false,
                ShowInTaskbar = false, Opacity = 0, WindowStyle = WindowStyle.None };
            testHost.Show();
            testHost.UpdateLayout();
            Arrange(sample, 164, 54);
            var darkBody = ((LinearGradientBrush)sample.GlassBody).GradientStops[1].Color;
            var label = (TextBlock)sample.Content;
            require(sample.Template.FindName("Body", sample) is Border { Background: LinearGradientBrush g } &&
                g.GradientStops.All(x => x.Color.A == 255) && sample.Effect == null && sample.Opacity == 1 &&
                label.Foreground is SolidColorBrush glyph && glyph.Color == ((SolidColorBrush)sample.GlassText).Color &&
                sample.Template.FindName("FocusRing", sample) is Rectangle { StrokeDashArray.Count: 2, IsHitTestVisible: false },
                "real event template has no blur or opacity fading, the opaque text inherits its contrast color and focus uses a separate dashed cue");

            app.Preview(options with { Choice = ThemeChoice.Light, Colors = ColorSet.Azure });
            testHost.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            testHost.UpdateLayout();
            Arrange(sample, 164, 54);
            require(sample.GlassBody is LinearGradientBrush lightBody && lightBody.GradientStops[1].Color != darkBody &&
                ((SolidColorBrush)sample.GlassRail).Color == Hex("#FF7627"),
                "switching the live theme updates a retained item brush through resources without repainting its category color");
            sample.HighContrast = true;
            Arrange(sample, 164, 54);
            require(sample.Template.FindName("Body", sample) is Border { Background: SolidColorBrush high } &&
                high.Color == SystemColors.WindowColor &&
                sample.Template.FindName("Rail", sample) is Border { Background: SolidColorBrush rail } &&
                rail.Color == SystemColors.WindowTextColor && sample.Foreground is SolidColorBrush hc && hc.Color == SystemColors.WindowTextColor,
                "forcing high contrast uses solid system background and text/rail rather than a custom gradient");
            testHost.Close();
            testHost = null;

            var entries = new[]
            {
                Entry(day, "Project planning", 8.25, 9.75, "#A84A39"),
                Entry(day, "Design review", 8.75, 10.25, "#2D86BA"),
                Entry(day, "Read & annotate", 10.5, 11.75, "#3D997F"),
                Entry(day, "Lunch break", 12, 13, "#CE8751"),
                Entry(day, "Focus session", 13.5, 15, "#8D64BB"),
                Entry(day.AddDays(1), "Writing sprint", 8.5, 10, "#8D64BB"),
                Entry(day.AddDays(1), "Project check-in", 11, 12.75, "#BD6170"),
                Entry(day.AddDays(2), "Sketch concepts", 9.5, 11.25, "#2D86BA"),
                Entry(day.AddDays(2), "Walk and stretch", 12.25, 13.5, "#3D997F"),
                Entry(day.AddDays(3), "Research notes", 8.25, 10, "#3D997F"),
                Entry(day.AddDays(3), "Weekly review", 10.5, 12, "#A84A39"),
                Entry(day.AddDays(4), "Documentation", 9.25, 10.75, "#8D64BB"),
                Entry(day.AddDays(4), "Team planning", 11, 13, "#2D86BA"),
                Entry(day.AddDays(5), "Morning ride", 9, 10.5, "#3D997F"),
                Entry(day.AddDays(6), "Plan next week", 9.5, 11, "#CE8751"),
                Entry(day.AddDays(9), "Product review", 9.25, 10.5, "#2D86BA"),
                Entry(day.AddDays(14), "Team retrospective", 10.5, 12, "#BD6170"),
                Entry(day.AddDays(18), "Illustration workshop", 8.75, 9.5, "#8D64BB"),
                Entry(day.AddDays(21), "Read documentation", 9.5, 10.5, "#3D997F"),
                Entry(day.AddDays(24), "Summer planning", 11, 12, "#CE8751"),
                new PlanEntry(Guid.NewGuid(), day.Date, "Visual notes · fictional", null, false, false, day.AddDays(1),
                    EventColorHex: "#8D64BB")
            };
            center.Editor.Initialize(folder);
            center.Width = 1190;
            center.Height = 806;
            center.CalendarViewsTab.IsChecked = true;
            center.UpdateLayout();
            var pane = center.CalendarViews;
            var categories = new CategoryMap();
            pane.SetSources([], entries, categories, DayOfWeek.Monday);
            pane.Switch(CalendarViewMode.Day, day, persist: false);
            ArrangeDay(center, pane);
            var dayChips = Walk(pane.TimeGrid).OfType<CalendarGlassButton>().ToArray();
            require(dayChips.Any(x => x.GlassBody is LinearGradientBrush && AutomationProperties.GetName(x).Contains("Design review", StringComparison.Ordinal)) &&
                pane.VisibleEvents.Count(x => !x.AllDay) == 5 &&
                pane.VisibleEvents.Single(x => x.Title == "Design review").ColorHex == "#2D86BA",
                "the actual day view keeps accessible event metadata, same overlaps and unchanged underlying category colors");
            CaptureRoot("liquid-calendar-light-day.png");

            app.Preview(options with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust });
            pane.SetSources([], entries, categories, DayOfWeek.Monday);
            pane.Switch(CalendarViewMode.Week, day, persist: false);
            ArrangeDay(center, pane);
            CaptureRoot("liquid-calendar-dark-week.png");

            pane.Switch(CalendarViewMode.Month, day, persist: false);
            Arrange(center.ChromeRoot, 1190, 806);
            var month = Walk(pane.MonthGrid).OfType<CalendarGlassButton>().ToArray();
            require(month.Length > 4 && month.All(x => x.GlassBody is SolidColorBrush &&
                    x.Content is TextBlock { TextWrapping: TextWrapping.NoWrap, TextTrimming: TextTrimming.CharacterEllipsis }) &&
                Walk(pane.MonthGrid).OfType<Button>().Any(x => x.Content is string t && t.StartsWith("+", StringComparison.Ordinal)),
                "the real month uses single-line quiet colored chips and preserves its overflow action");
            CaptureRoot("liquid-calendar-dark-month.png");

            var form = CalendarEditWindow.CreateEditor(center, entries[0], new(day.AddHours(8.25), day.AddHours(9.75)),
                categories, [], _ => throw new InvalidOperationException("screenshot cannot make changes"), _ => { });
            try
            {
                if (form.Content is Panel scene)
                {
                    // Match the containing window's surface when rendering its visual root off screen.
                    scene.SetResourceReference(Panel.BackgroundProperty, "Surface");
                    capture(scene, 520, 570, "liquid-calendar-dark-input.png");
                }
            }
            finally { form.Close(); }
        }
        finally
        {
            testHost?.Close();
            center.Width = oldWidth;
            center.Height = oldHeight;
            app.SetLanguage(locale);
            app.Preview(options);
            center.ShowCalendar();
        }

        void CaptureRoot(string file)
        {
            center.UpdateLayout();
            capture(center.ChromeRoot, (int)Math.Round(center.ChromeRoot.ActualWidth),
                (int)Math.Round(center.ChromeRoot.ActualHeight), file);
        }
    }

    private static PlanEntry Entry(DateTime day, string title, double start, double end, string color) =>
        new(Guid.NewGuid(), day.Date, title, TimeSpan.FromHours(start), false, false, day.AddHours(end), EventColorHex: color);

    private static void Arrange(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width,height));
        element.Arrange(new Rect(0,0,width,height));
        element.UpdateLayout();
    }

    private static void ArrangeDay(ControlCenter center, CalendarViewsPane pane)
    {
        Arrange(center.ChromeRoot, 1190, 806);
        var scroller = Walk(pane.TimeGrid).OfType<ScrollViewer>().Single(viewer => viewer.Content is Canvas);
        scroller.ScrollToVerticalOffset(7.7 * pane.TimeGrid.HourHeight);
        center.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        scroller.ScrollToVerticalOffset(7.7 * pane.TimeGrid.HourHeight);
        center.Scene.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> Walk(DependencyObject node)
    {
        yield return node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
            foreach (var child in Walk(VisualTreeHelper.GetChild(node, i))) yield return child;
    }
}
