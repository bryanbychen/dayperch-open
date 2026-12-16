// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dayperch.App;

internal enum CalendarGlassDensity { Timed, AllDay, Month }

internal static class CalendarGlass
{
    internal sealed record Tone(Color Top, Color Bottom, Color Edge, Color Rail, Color RailEdge, Color Text, Color Focus, double Radius);

    internal static Tone Mix(Color surface, Color swatch, Color themeText, Color themeAccent, CalendarGlassDensity density)
    {
        bool dark = RelativeLuminance(surface) < .25;
        double tint = density switch
        {
            CalendarGlassDensity.Timed => dark ? .23 : .17,
            CalendarGlassDensity.AllDay => dark ? .16 : .11,
            _ => dark ? .055 : .037
        };
        var bottom = Blend(surface, swatch, tint);
        // Render the bright lip into the theme color, not as a transparent overlay.
        // Adjacent events therefore never share or muddy one another's category color.
        var top = density == CalendarGlassDensity.Month ? bottom :
            Blend(Blend(surface, swatch, tint * .68), Colors.White, dark ? .064 : .12);
        var edge = density == CalendarGlassDensity.Month ? Colors.Transparent :
            Blend(Blend(surface, swatch, dark ? .40 : .28), dark ? Colors.White : Colors.Black, dark ? .055 : .025);
        var text = Readable(themeText, 4.5, top, bottom);
        var focus = Readable(themeAccent, 3, top, bottom);
        var railEdge = Contrast(swatch, bottom) >= 2 ? Colors.Transparent :
            Blend(swatch, Readable(themeText, 3, top, bottom), dark ? .48 : .43);
        return new(top, bottom, edge, swatch, railEdge, text, focus, density switch
        {
            CalendarGlassDensity.Timed => 6, CalendarGlassDensity.AllDay => 4, _ => 3
        });
    }

    internal static Color? Parse(string hex) =>
        hex is { Length: 7 } && hex[0] == '#' &&
        uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;

    private static Color Readable(Color preferred, double minimum, Color first, Color second)
    {
        double Worst(Color ink) => Math.Min(Contrast(ink, first), Contrast(ink, second));
        return Worst(preferred) >= minimum ? preferred :
            Worst(Colors.Black) > Worst(Colors.White) ? Colors.Black : Colors.White;
    }

    internal static double Contrast(Color left, Color right)
    {
        double a = RelativeLuminance(left), b = RelativeLuminance(right);
        return (Math.Max(a,b) + .05) / (Math.Min(a,b) + .05);
    }

    private static double RelativeLuminance(Color value)
    {
        static double Convert(byte channel)
        {
            double s = channel / 255d;
            return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
        }
        return .2126 * Convert(value.R) + .7152 * Convert(value.G) + .0722 * Convert(value.B);
    }

    private static Color Blend(Color a, Color b, double f)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * f);
        return Color.FromRgb(Channel(a.R,b.R), Channel(a.G,b.G), Channel(a.B,b.B));
    }
}

internal sealed class CalendarGlassButton : Button
{
    private static DependencyProperty PaintSource(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(CalendarGlassButton),
            new PropertyMetadata(null, (control, _) => ((CalendarGlassButton)control).Repaint()));

    internal static readonly DependencyProperty BaseBrushProperty = PaintSource("BaseBrush");
    internal static readonly DependencyProperty ThemeTextProperty = PaintSource("ThemeText");
    internal static readonly DependencyProperty ThemeAccentProperty = PaintSource("ThemeAccent");

    public static readonly DependencyProperty GlassBodyProperty = BrushProperty(nameof(GlassBody));
    public static readonly DependencyProperty GlassEdgeProperty = BrushProperty(nameof(GlassEdge));
    public static readonly DependencyProperty GlassRailProperty = BrushProperty(nameof(GlassRail));
    public static readonly DependencyProperty GlassRailEdgeProperty = BrushProperty(nameof(GlassRailEdge));
    public static readonly DependencyProperty GlassTextProperty = BrushProperty(nameof(GlassText));
    public static readonly DependencyProperty GlassFocusProperty = BrushProperty(nameof(GlassFocus));
    public static readonly DependencyProperty GlassRadiusProperty =
        DependencyProperty.Register(nameof(GlassRadius), typeof(CornerRadius), typeof(CalendarGlassButton), new PropertyMetadata(default(CornerRadius)));
    public static readonly DependencyProperty HighContrastProperty =
        DependencyProperty.Register(nameof(HighContrast), typeof(bool), typeof(CalendarGlassButton), new PropertyMetadata(false));

    private static DependencyProperty BrushProperty(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(CalendarGlassButton), new PropertyMetadata(Brushes.Transparent));

    public Brush GlassBody => (Brush)GetValue(GlassBodyProperty);
    public Brush GlassEdge => (Brush)GetValue(GlassEdgeProperty);
    public Brush GlassRail => (Brush)GetValue(GlassRailProperty);
    public Brush GlassRailEdge => (Brush)GetValue(GlassRailEdgeProperty);
    public Brush GlassText => (Brush)GetValue(GlassTextProperty);
    public Brush GlassFocus => (Brush)GetValue(GlassFocusProperty);
    public CornerRadius GlassRadius => (CornerRadius)GetValue(GlassRadiusProperty);
    public bool HighContrast { get => (bool)GetValue(HighContrastProperty); set => SetValue(HighContrastProperty, value); }

    private readonly Color? _eventTone;
    private readonly CalendarGlassDensity _density;

    internal CalendarGlassButton(string hex, CalendarGlassDensity density, string backgroundKey)
    {
        _eventTone = CalendarGlass.Parse(hex);
        _density = density;
        SetResourceReference(StyleProperty, "CalendarGlassEvent");
        SetResourceReference(BaseBrushProperty, backgroundKey);
        SetResourceReference(ThemeTextProperty, "Text");
        SetResourceReference(ThemeAccentProperty, "Accent");
        Repaint();
    }

    private void Repaint()
    {
        Color Read(DependencyProperty source, Color fallback) =>
            GetValue(source) is SolidColorBrush brush ? brush.Color : fallback;
        var basis = Read(BaseBrushProperty, Color.FromRgb(236, 240, 243));
        var accent = Read(ThemeAccentProperty, Colors.SteelBlue);
        var paint = CalendarGlass.Mix(basis, _eventTone ?? accent, Read(ThemeTextProperty, Colors.Black), accent, _density);
        Brush glass = paint.Top == paint.Bottom ? Solid(paint.Bottom) : new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0.18, 1),
            ColorInterpolationMode = ColorInterpolationMode.SRgbLinearInterpolation,
            GradientStops = [new GradientStop(paint.Top, 0), new GradientStop(paint.Bottom, .84)]
        };
        if (glass.CanFreeze) glass.Freeze();
        SetValue(GlassBodyProperty, glass);
        SetValue(GlassEdgeProperty, Solid(paint.Edge));
        SetValue(GlassRailProperty, Solid(paint.Rail));
        SetValue(GlassRailEdgeProperty, Solid(paint.RailEdge));
        SetValue(GlassTextProperty, Solid(paint.Text));
        SetValue(GlassFocusProperty, Solid(paint.Focus));
        SetValue(GlassRadiusProperty, new CornerRadius(paint.Radius));
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
