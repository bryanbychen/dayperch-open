// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Media;

namespace Dayperch.App;

// Original layered landscape for the settings canvas. Frozen geometry is shared across themes.
internal sealed class MountainScene : FrameworkElement
{
    private static readonly Geometry[] Slopes = MakeSlopes();
    public MountainScene() => SetResourceReference(SkyProperty, "Sky");
    private static readonly DependencyProperty SkyProperty = DependencyProperty.Register(
        "Sky", typeof(Brush), typeof(MountainScene), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Geometry[] MakeSlopes()
    {
        var layers = new Geometry[6];
        var random = new Random(78);
        for (int layer = 0; layer < layers.Length; layer++)
        {
            var profile = new StreamGeometry();
            using (var c = profile.Open())
            {
                c.BeginFigure(new Point(0, 760), true, true);
                for (int x = 0; x <= 500; x += 2)
                {
                    var y = 310 + layer * 76 + 40 * Math.Sin(x * .011 + layer * 2)
                        + 29 * Math.Cos(x * .017 + layer) + 4 * Math.Sin(x * .056)
                        + random.NextDouble() * 5;
                    c.LineTo(new Point(x, y), true, false);
                    if (layer < 2 || random.NextDouble() < .35) continue;
                    double h = (1 + .36 * random.NextDouble()) * (layer - 1) * (2 + random.NextDouble() * 8);
                    for (int t = 0; t < 3; t++)
                    {
                        double w = h * (.15 - t * .028);
                        double b = y - t * h * .26;
                        c.LineTo(new Point(x - w, b), true, false);
                        c.LineTo(new Point(x, b - h * .49), true, false);
                        c.LineTo(new Point(x + w, b), true, false);
                    }
                    c.LineTo(new Point(x, y), true, false);
                }
                c.LineTo(new Point(500,760), true,false);
            }
            profile.FillRule = FillRule.Nonzero;
            profile.Freeze();
            layers[layer] = profile;
        }
        return layers;
    }

    protected override void OnRender(DrawingContext dc)
    {
        bool night = (GetValue(SkyProperty) as SolidColorBrush)?.Color.R < 90;
        var shades = night ? new[] { "#52587A", "#444D72", "#334261", "#253454", "#18293E", "#101B2B" } :
            new[] { "#B5C7CC", "#96B1B9", "#7395A2", "#577C83", "#335E64", "#204850" };
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        dc.PushTransform(new ScaleTransform(ActualWidth / 500, ActualHeight / 760));
        dc.DrawRectangle(new LinearGradientBrush(ColorOf(night ? "#101D37" : "#A4CAD7"),
            ColorOf(night ? "#846882" : "#FFE3C3"), 90), null, new Rect(0,0,500,434));
        if (night)
        {
            var random = new Random(379);
            for (int i = 0; i < 105; i++)
            {
                double r = random.NextDouble() * 1.15;
                dc.DrawEllipse(Brushes.AliceBlue, null, new Point(random.Next(500), random.Next(290)),r,r);
            }
        }
        var disk = new SolidColorBrush(ColorOf(night ? "#F2F3FA" : "#FFF2CD"));
        dc.PushOpacity(.14);
        dc.DrawEllipse(disk, null, new Point(378, 89), 73, 73);
        dc.Pop();
        dc.DrawEllipse(disk, null, new Point(378, 89), night ? 26 : 43, night ? 26 : 43);
        for (int i = 0; i < Slopes.Length; i++) dc.DrawGeometry(new SolidColorBrush(ColorOf(shades[i])), null, Slopes[i]);
        dc.Pop();
    }
}
