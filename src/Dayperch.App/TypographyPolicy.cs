// SPDX-License-Identifier: Apache-2.0
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Dayperch.App;

internal static class TypographyPolicy
{
    private const string Common = "0000-052F,1E00-1EFF,2000-206F,20A0-20CF";
    private const string Kana = "3000-303F,3040-30FF,31F0-31FF,FF00-FFEF";
    private const string Hangul = "1100-11FF,3130-318F,A960-A97F,AC00-D7FF";
    private const string Han = "2E80-2FFF,31C0-31EF,3400-4DBF,4E00-9FFF,F900-FAFF,20000-323AF";
    private const string Japanese = "Yu Gothic UI, Meiryo, Segoe UI";
    private const string Korean = "Malgun Gothic, Gulim, Segoe UI";
    private const string Chinese = "Microsoft YaHei UI, Microsoft YaHei, SimSun, Segoe UI";

    internal static string PreferredFace(string locale) => locale switch
    {
        "zh-CN" => "Microsoft YaHei UI",
        "ja-JP" => "Yu Gothic UI",
        "ko-KR" => "Malgun Gothic",
        _ => "Segoe UI"
    };

    internal static FontFamily InterfaceFamily(string locale, string? preference = null)
    {
        var result = new FontFamily();
        void Map(string range, string targets) => result.FamilyMaps.Add(new FontFamilyMap { Unicode = range, Target = targets });
        // Keep plain numbers, punctuation and Latin words in the same main UI face.
        string main = locale switch
        {
            "zh-CN" => Chinese, "ja-JP" => Japanese, "ko-KR" => Korean, _ => "Segoe UI"
        };
        string Main(string fallback) => preference == null ? fallback : preference + ", " + fallback;
        Map(Common, Main(main));
        Map(Kana, locale switch { "zh-CN" => Chinese + ", " + Japanese, "ko-KR" => Korean + ", " + Japanese,
            "ja-JP" => Main(Japanese), _ => Japanese });
        Map(Hangul, locale == "ko-KR" ? Main(Korean) : Korean);
        Map(Han, locale switch { "ja-JP" => Main(Japanese) + ", Microsoft YaHei UI",
            "ko-KR" => Main(Korean) + ", Microsoft YaHei UI", "zh-CN" => Main(Chinese), _ => Chinese });
        result.FamilyMaps.Add(new FontFamilyMap { Target = "Global User Interface" });
        return result;
    }

    internal static void ApplyUi(Window window)
    {
        window.SetResourceReference(Control.FontFamilyProperty, "UiFamily");
        window.SetResourceReference(Control.FontSizeProperty, "UiTextSize");
        window.SetResourceReference(FrameworkElement.LanguageProperty, "UiLanguage");
    }

    internal static void UseReadingFont(FrameworkElement element) => element.SetResourceReference(TextBlock.FontFamilyProperty, "ReadingFamily");
    internal static void UseAlignedNumbers(DependencyObject element) => Typography.SetNumeralAlignment(element, FontNumeralAlignment.Tabular);
}
