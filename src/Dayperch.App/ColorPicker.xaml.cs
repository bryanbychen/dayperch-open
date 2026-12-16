// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Dayperch.App;

internal partial class ColorPicker : UserControl
{
    private readonly RadioButton[] _buttons;
    private readonly string?[] _colors;
    private string? _hex;
    public event EventHandler? ColorChanged;

    public ColorPicker()
    {
        InitializeComponent();
        Unloaded += (_, _) => Mixer.IsOpen = false;
        _buttons = Presets.Children.OfType<RadioButton>().ToArray();
        _colors = new string?[_buttons.Length];
        for (int index = 0; index < _buttons.Length; index++)
        {
            var button = _buttons[index];
            string? hex = index == 0 ? null : ((SolidColorBrush)button.Background).Color.ToString()[3..].Insert(0, "#");
            _colors[index] = hex;
            button.Checked += (_, _) => ColorHex = hex;
        }
    }

    public string? ColorHex
    {
        get => _hex;
        set
        {
            if (value != null && !CalendarSource.ValidColor(value)) throw new ArgumentException(nameof(ColorHex));
            string? next = value?.ToUpperInvariant();
            if (_hex == next) return;
            _hex = next;
            int selected = Array.IndexOf(_colors, next);
            for (int i = 0; i < _buttons.Length; i++) _buttons[i].IsChecked = i == selected;
            if (selected < 0)
            {
                var color = (Color)ColorConverter.ConvertFromString(next!);
                CustomDisk.Fill = new SolidColorBrush(color);
                CustomIcon.Stroke = (color.ScR * .2126 + color.ScG * .7152 + color.ScB * .0722) > .18 ? Brushes.Black : Brushes.White;
                CustomIcon.Data = Geometry.Parse("M0,5 L4,9 L11,1");
                Custom.SetResourceReference(BorderBrushProperty, "Text");
            }
            else
            {
                CustomDisk.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Background");
                CustomIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Text");
                CustomIcon.Data = Geometry.Parse("M0,5 H10 M5,0 V10");
                Custom.ClearValue(BorderBrushProperty);
            }
            ColorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static Color FromHsv(double hue, double saturation, double brightness)
    {
        double h = hue % 360 / 60, s = saturation / 100, v = brightness / 100;
        double c = v * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = v - c;
        (double r, double g, double b) = (int)h switch
        {
            0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x),
            3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x)
        };
        byte Chan(double n) => (byte)Math.Round((n + m) * 255);
        return Color.FromRgb(Chan(r), Chan(g), Chan(b));
    }

    private void PickCustom(object sender, RoutedEventArgs e)
    {
        Color c = ColorHex == null ? ((SolidColorBrush)FindResource("Accent")).Color :
            (Color)ColorConverter.ConvertFromString(ColorHex);
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double hi = Math.Max(r, Math.Max(g, b)), diff = hi - Math.Min(r, Math.Min(g, b));
        double h = diff == 0 ? 0 : hi == r ? (g - b) / diff : hi == g ? 2 + (b - r) / diff : 4 + (r - g) / diff;
        Hue.Value = (h * 60 + 360) % 360;
        Saturation.Value = hi == 0 ? 0 : diff / hi * 100;
        Brightness.Value = hi * 100;
        UpdatePreview();
        Mixer.IsOpen = true;
        Hue.Focus();
    }

    private void Adjust(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdatePreview();
    private void UpdatePreview()
    {
        if (PreviewChip == null || Hue == null || Saturation == null || Brightness == null || ValueRail == null) return;
        PreviewChip.Background = new SolidColorBrush(FromHsv(Hue.Value, Saturation.Value, Brightness.Value));
        SaturationRail.Background = new LinearGradientBrush(FromHsv(Hue.Value, 0, Brightness.Value), FromHsv(Hue.Value, 100, Brightness.Value), 0);
        ValueRail.Background = new LinearGradientBrush(Colors.Black, FromHsv(Hue.Value, Saturation.Value, 100), 0);
    }

    private void ApplyCustom(object sender, RoutedEventArgs e)
    {
        Color c = FromHsv(Hue.Value, Saturation.Value, Brightness.Value);
        CloseMixer();
        ColorHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private void CancelCustom(object sender, RoutedEventArgs e) => CloseMixer();
    private void CloseMixer()
    {
        Mixer.IsOpen = false;
        Custom.Focus();
    }
    private void MixerKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseMixer();
    }
}
