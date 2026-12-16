// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class TypographyChecks
{
    internal static void Run(App app, Action<bool, string> require)
    {
        var center = app.Center;
        string original = L.Code;
        Options saved = app.Saved;
        try
        {
            app.Preview(saved with { Cjk = "SimSun", Latin = "Consolas" });
            var reading = (FontFamily)center.FindResource("ReadingFamily");
            require(reading.FamilyMaps.Any(map => map.Target.StartsWith("Consolas", StringComparison.Ordinal)) &&
                ReferenceEquals(center.Editor.PlanTitle.FontFamily, reading), "the saved custom font remains on the user-authored title");
            foreach (var code in L.Languages.Select(x => x.Code))
            {
                app.SetLanguage(code);
                var ui = (FontFamily)center.FindResource("UiFamily");
                string preferred = TypographyPolicy.PreferredFace(code);
                string[] render = code switch
                {
                    "zh-CN" => ["日程 123", "语"],
                    "ja-JP" => ["予定ア 123", "日"],
                    "ko-KR" => ["일정 123", "한"],
                    "ru-RU" => ["Расписание 123", "Ж"],
                    "fr-FR" => ["Échéance 123", "É"],
                    "de-DE" => ["Übersicht 123", "Ü"],
                    "it-IT" => ["Disponibilità 123", "à"],
                    "es-ES" => ["Próxima reunión 123", "ñ"],
                    "pt-BR" => ["Próximos horários 123", "ç"],
                    _ => ["Calendar 123", "A"]
                };
                require(ReferenceEquals(center.FontFamily, ui) && ReferenceEquals(center.Editor.PlanTime.FontFamily, ui) &&
                    ReferenceEquals(app.Widget.Card.DateTitle.FontFamily, ui) && ReferenceEquals(center.Editor.PlanTitle.FontFamily, reading) &&
                    ui.FamilyMaps[0].Target.Split(',')[0] == preferred &&
                    Typography.GetNumeralAlignment(center.Editor.PlanTime) == FontNumeralAlignment.Tabular &&
                    Typography.GetNumeralAlignment(center.Editor.PlanTitle) == FontNumeralAlignment.Normal,
                    $"{code}: interface controls, numbers and widget date take the language face while the user's title keeps the selected font");
                var actual = Draw(ui, render[0], FontWeights.Normal).ToArray();
                require(actual.Length > 0 && actual.All(run => run.GlyphIndices.All(index => index != 0)) &&
                    actual.All(run => run.GlyphTypeface.FamilyNames.Values.Any(name => name.Equals(preferred, StringComparison.OrdinalIgnoreCase))),
                    $"{code}: 150 percent WPF glyph layout uses the same installed {preferred} face for language characters and digits");
                var mixed = Draw(ui, render[1] + " 語语 ひ 한 7 Ж", FontWeights.Normal).ToArray();
                require(mixed.Length > 0 && mixed.All(run => run.GlyphIndices.All(index => index != 0)),
                    $"{code}: mixed Chinese, Japanese, Korean, Cyrillic and Latin text resolves through WPF font fallback");
                var physical = new Typeface(new FontFamily(preferred), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                if (physical.TryGetGlyphTypeface(out var glyph))
                {
                    var widths = "0123456789".Select(number => glyph.AdvanceWidths[glyph.CharacterToGlyphMap[number]]).ToArray();
                    require(widths.Max() - widths.Min() < .005, $"{code}: default numeral advances really align in fixed-width clock columns");
                }
                if (code == "ja-JP")
                {
                    var heading = Draw(ui, "予定 12", FontWeights.SemiBold).ToArray();
                    require(actual.All(run => run.GlyphTypeface.Weight == FontWeights.Normal) &&
                        heading.Length > 0 && heading.All(run => run.GlyphTypeface.Weight == FontWeights.SemiBold &&
                            run.GlyphTypeface.FamilyNames.Values.Any(name => name.Equals(preferred, StringComparison.OrdinalIgnoreCase))),
                        "Japanese WPF text resolves actual Regular and Semibold faces, not Light or Black");
                }
            }
        }
        finally
        {
            app.SetLanguage(original);
            app.Preview(saved);
        }

        static IEnumerable<GlyphRun> Draw(FontFamily family, string content, FontWeight weight)
        {
            var sample = new FormattedText(content, L.Culture, FlowDirection.LeftToRight,
                new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), 14, Brushes.Black, 1.5);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) context.DrawText(sample, new Point());
            return Runs(drawing);
        }

        static IEnumerable<GlyphRun> Runs(Drawing drawing)
        {
            if (drawing is GlyphRunDrawing sample) yield return sample.GlyphRun;
            if (drawing is DrawingGroup group)
                foreach (var part in group.Children)
                    foreach (var run in Runs(part)) yield return run;
        }
    }
}
