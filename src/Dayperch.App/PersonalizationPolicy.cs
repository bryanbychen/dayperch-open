// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal enum PanelBackdrop { Plain, WarmGlow, CoolMist, LocalPhoto }

internal sealed record UiFontChoice(string Name, string Languages);

internal static class PersonalizationPolicy
{
    private enum Script { Chinese, Japanese, Korean, LatinCyrillic }

    internal const int DefaultTextSize = 14, MinTextSize = 13, MaxTextSize = 18;
    internal const int DefaultPanelOpacity = 100, MinPanelOpacity = 25;
    internal const int PreviewDefaultOpacity = 75;
    internal const PanelBackdrop PreviewDefaultBackdrop = PanelBackdrop.WarmGlow;

    private static readonly (string Name, Script Script)[] Catalog =
    [
        ("Microsoft YaHei UI", Script.Chinese), ("Microsoft YaHei", Script.Chinese),
        ("DengXian", Script.Chinese), ("Noto Sans CJK SC", Script.Chinese),
        ("Yu Gothic UI", Script.Japanese), ("Meiryo", Script.Japanese),
        ("Malgun Gothic", Script.Korean), ("Noto Sans CJK KR", Script.Korean),
        ("Segoe UI", Script.LatinCyrillic), ("Segoe UI Variable", Script.LatinCyrillic),
        ("Arial", Script.LatinCyrillic), ("Verdana", Script.LatinCyrillic)
    ];

    private static readonly Lazy<IReadOnlyList<UiFontChoice>> Choices = new(BuildChoices);
    internal static IReadOnlyList<UiFontChoice> FontChoices => Choices.Value;
    internal static bool KnownFont(string? name) => name != null && (name.Length == 0 || Catalog.Any(x => x.Name == name));

    private static Script PrimaryScript(string locale) => locale switch
    {
        "zh-CN" => Script.Chinese, "ja-JP" => Script.Japanese, "ko-KR" => Script.Korean, _ => Script.LatinCyrillic
    };

    internal static string? EffectiveFont(string locale, string preference)
    {
        // The preference survives missing font packs and language changes. Only apply it
        // to a UI whose principal writing system the chosen, installed family supports.
        if (preference.Length == 0 || !Catalog.Any(x => x.Name == preference && x.Script == PrimaryScript(locale))) return null;
        return FontChoices.Any(x => x.Name == preference) ? preference : null;
    }

    private static IReadOnlyList<UiFontChoice> BuildChoices()
    {
        var systemFamilies = Fonts.SystemFontFamilies;
        var result = new List<UiFontChoice> { new("", "Personalization.FontAutomatic") };
        foreach (var (name, script) in Catalog)
        {
            var family = systemFamilies.FirstOrDefault(f => string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase) ||
                f.FamilyNames.Values.Any(display => string.Equals(display, name, StringComparison.OrdinalIgnoreCase)));
            string sample = script switch
            {
                Script.Chinese => "中文日历日程",
                Script.Japanese => "日本語カレンダーひらがな",
                Script.Korean => "한국어달력일정",
                _ => "AaéüŒßàЖя"
            };
            var typeface = family == null ? null : new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (typeface?.TryGetGlyphTypeface(out var glyphs) != true ||
                !("09" + sample).All(letter => glyphs.CharacterToGlyphMap.ContainsKey(letter))) continue;
            string scriptKey = script switch
            {
                Script.Chinese => "FontChinese",
                Script.Japanese => "FontJapanese",
                Script.Korean => "FontKorean",
                _ => "FontLatinCyrillic"
            };
            result.Add(new(name, "Personalization." + scriptKey));
        }
        return result.AsReadOnly();
    }

    internal sealed record Layers(Brush Backdrop, SolidColorBrush Panel, SolidColorBrush Sidebar, SolidColorBrush Scrim);

    internal static (Brush Backdrop, SolidColorBrush Panel) Backgrounds(Palette palette, PanelBackdrop design, int opacity, bool highContrast)
    {
        var layers = Paint(palette, design, opacity, highContrast);
        return (layers.Backdrop, layers.Panel);
    }

    internal static Layers Paint(Palette palette, PanelBackdrop design, int opacity, bool highContrast, ImageSource? photo = null)
    {
        var surface = ColorOf(palette.Surface);
        var sidebar = ColorOf(palette.Background);
        if (highContrast)
            return new(Freeze(new SolidColorBrush(surface)), Freeze(new SolidColorBrush(surface)),
                Freeze(new SolidColorBrush(sidebar)), Freeze(new SolidColorBrush(Colors.Transparent)));

        Brush backdrop = design switch
        {
            PanelBackdrop.LocalPhoto when photo != null => Freeze(new ImageBrush(photo)
            { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center }),
            PanelBackdrop.WarmGlow or PanelBackdrop.LocalPhoto => Artwork(new RadialGradientBrush
            {
                Center = new Point(.21, .26), GradientOrigin = new Point(.20, .23), RadiusX = .92, RadiusY = .83
            }, palette.IsDark ? "#9E5141" : "#FFD1A7", palette.IsDark ? "#683C47" : "#F2BD9F",
                palette.IsDark ? "#36283B" : "#EFCED1", sidebar),
            PanelBackdrop.CoolMist => Artwork(new LinearGradientBrush
            {
                StartPoint = new Point(.04, .02), EndPoint = new Point(.93, 1)
            }, palette.IsDark ? "#263A59" : "#C6E9EF", palette.IsDark ? "#405B7B" : "#E2F3F3",
                palette.IsDark ? "#304865" : "#C0D8EB", palette.IsDark ? "#523F6A" : "#D9D4ED"),
            _ => Freeze(new SolidColorBrush(opacity == DefaultPanelOpacity ? surface : sidebar))
        };
        // An independent theme scrim protects foreground contrast. The panel brush
        // still uses the exact slider value; neither text nor the real desktop widget fades.
        double alpha = Math.Clamp(opacity, MinPanelOpacity, DefaultPanelOpacity) / 100d;
        double sideAlpha = .64 + .26 * alpha;
        var art = Samples(backdrop);
        Color text = ColorOf(palette.Text), muted = ColorOf(palette.Muted), accent = ColorOf(palette.Accent);
        bool Readable(Color background) => Contrast(text, background) >= 4.5 &&
            Contrast(muted, background) >= 4.5 && Contrast(accent, background) >= 4.5;
        double scrim = 0;
        while (scrim < 1 && art.Any(color =>
        {
            var shaded = Blend(color, surface, scrim);
            return !Readable(Blend(shaded, surface, alpha)) || !Readable(Blend(shaded, sidebar, sideAlpha));
        })) scrim = Math.Min(1, scrim + .025);
        return new(backdrop, Freeze(new SolidColorBrush(surface) { Opacity = alpha }),
            Freeze(new SolidColorBrush(sidebar) { Opacity = sideAlpha }),
            Freeze(new SolidColorBrush(surface) { Opacity = scrim }));
    }

    private static Color[] Samples(Brush backdrop) => backdrop switch
    {
        GradientBrush gradient => gradient.GradientStops.Select(stop => stop.Color).ToArray(),
        SolidColorBrush solid => [solid.Color],
        // Every channel in a picture is bounded by black and white, including saturated photos.
        _ => [Colors.Black, Colors.White]
    };

    private static Brush Artwork(GradientBrush brush, string a, string b, string c, string d) =>
        Artwork(brush, a, b, c, ColorOf(d));

    private static Brush Artwork(GradientBrush brush, string a, string b, string c, Color d)
    {
        brush.GradientStops.Add(new GradientStop(ColorOf(a), 0));
        brush.GradientStops.Add(new GradientStop(ColorOf(b), .32));
        brush.GradientStops.Add(new GradientStop(ColorOf(c), .68));
        brush.GradientStops.Add(new GradientStop(d, 1));
        return Freeze(brush);
    }

    // Representative stops under the opaque/translucent content panel, not the
    // uncovered artwork (which is displayed behind the separate calendar widget).
    internal static IEnumerable<Color> PanelSampleColors(Palette palette, PanelBackdrop design, int opacity, bool highContrast,
        ImageSource? photo = null, bool sidebar = false)
    {
        var paint = Paint(palette, design, opacity, highContrast, photo);
        var layer = sidebar ? paint.Sidebar : paint.Panel;
        return Samples(paint.Backdrop).Select(color =>
            Blend(Blend(color, paint.Scrim.Color, paint.Scrim.Opacity), layer.Color, layer.Opacity));
    }

    internal static Color Blend(Color lower, Color upper, double opacity)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * opacity);
        return Color.FromRgb(Mix(lower.R, upper.R), Mix(lower.G, upper.G), Mix(lower.B, upper.B));
    }

    internal static double Contrast(Color a, Color b)
    {
        static double Linear(double component) => component <= .04045 ? component / 12.92 : Math.Pow((component + .055) / 1.055, 2.4);
        static double Light(Color value) => .2126 * Linear(value.R / 255d) + .7152 * Linear(value.G / 255d) + .0722 * Linear(value.B / 255d);
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static Color ColorOf(string value) => (Color)ColorConverter.ConvertFromString(value);
    private static T Freeze<T>(T brush) where T : Freezable { brush.Freeze(); return brush; }
}

