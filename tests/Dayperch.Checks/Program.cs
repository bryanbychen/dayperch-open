// SPDX-License-Identifier: Apache-2.0
using Dayperch.Core;

int assertions = 0;
void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException(label);
    assertions++;
}

static double Luminance(string rgb)
{
    double Component(int offset)
    {
        double x = Convert.ToInt32(rgb.Substring(offset, 2), 16) / 255d;
        return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
    }
    return .2126 * Component(1) + .7152 * Component(3) + .0722 * Component(5);
}
static double Contrast(string a, string b)
{
    double x = Luminance(a), y = Luminance(b);
    return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
}

for (var i = 0; i < 10000; i++)
{
    bool os = (i & 1) == 0;
    var choice = (ThemeChoice)(i % 3);
    var palette = Themes.Resolve(choice, os);
    Check(palette.IsDark == (choice == ThemeChoice.Dark || choice == ThemeChoice.System && os), "Theme resolution");
}
foreach (var os in new[] { false, true })
foreach (var colors in Enum.GetValues<ColorSet>())
{
    var palette = Themes.Resolve(ThemeChoice.System, os, colors);
    foreach (var fg in new[] { palette.Text, palette.Muted, palette.Accent })
        foreach (var bg in new[] { palette.Background, palette.Surface, palette.Tint })
            Check(Contrast(fg, bg) >= 4.5, $"Contrast {fg} / {bg}");
    Check(Contrast(palette.OnAccent, palette.Accent) >= 4.5, "Accent contrast");
    Check(Themes.Resolve((ThemeChoice)99, os, colors) == palette, "Unknown theme follows system");
}
foreach (var day in new[] { new DateTime(2024, 2, 28), new DateTime(2026, 12, 31) })
{
    var items = SampleAgenda.ForDay(day, day);
    Check(items.Count == 3, "Today");
    Check(items.SequenceEqual(items.OrderBy(x => x.Start)), "Chronological order");
    Check(SampleAgenda.ForDay(day.AddDays(1), day).Count(x => x.AllDay) == 1, "All-day");
    Check(SampleAgenda.ForDay(day.AddDays(2), day).All(x => !x.AllDay), "End is exclusive");
    Check(SampleAgenda.ForDay(day.AddDays(2), day).Any(x => x.Start < day.AddDays(2)), "Overnight");
    Check(SampleAgenda.ForDay(day.AddDays(3), day).Count == 0, "Empty day");
    Check(!new AgendaItem("Empty", "", day, day, false).OverlapsDay(day), "Zero duration");
}
foreach (var (status, expected) in new Dictionary<int, HttpOutcome>
{
    [200] = HttpOutcome.InspectContent, [304] = HttpOutcome.ReuseValidatedCache,
    [401] = HttpOutcome.AccessDenied, [403] = HttpOutcome.AccessDenied, [404] = HttpOutcome.Missing,
    [408] = HttpOutcome.TimedOut, [429] = HttpOutcome.RateLimited, [500] = HttpOutcome.ServerError,
    [503] = HttpOutcome.ServerError, [204] = HttpOutcome.Unexpected
})
{
    using var response = new HttpResponseMessage((System.Net.HttpStatusCode)status);
    int captured = (int)response.StatusCode;
    response.Dispose();
    Check(HttpStatusPolicy.Classify(captured) == expected, $"Offline HTTP {status}");
}
Console.WriteLine($"PASS {assertions} assertions: theme values, contrast, day boundaries, HTTP status policy.");
Console.WriteLine($"PASS {Dayperch.Checks.IcsChecks.Run()} local calendar assertions.");
Console.WriteLine($"PASS {await Dayperch.Checks.FeedChecks.RunAsync()} subscription assertions.");
