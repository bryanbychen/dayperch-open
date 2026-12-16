// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;

namespace Dayperch.App;

/// <summary>Short calendar labels; long culture-native dates remain available to assistive technology.</summary>
internal static class CalendarDateLabels
{
    internal static string ShortDay(DateTime date, CultureInfo culture, bool year = false) =>
        date.ToString(culture.TwoLetterISOLanguageName switch
        {
            "zh" or "ja" => year ? "yyyy'年'M'月'd'日'" : "M'月'd'日'",
            "ko" => year ? "yyyy'년' M'월' d'일'" : "M'월' d'일'",
            "de" => year ? "d. MMM yyyy" : "d. MMM",
            "fr" or "it" or "ru" => year ? "d MMM yyyy" : "d MMM",
            "es" or "pt" => year ? "d MMM 'de' yyyy" : "d MMM",
            _ => year ? "MMM d, yyyy" : "MMM d"
        }, culture);

    internal static string ShortMonth(DateTime date, CultureInfo culture, bool year = true) =>
        date.ToString(culture.TwoLetterISOLanguageName switch
        {
            "zh" or "ja" => year ? "yyyy'年'M'月'" : "M'月'",
            "ko" => year ? "yyyy'년' M'월'" : "M'월'",
            "es" or "pt" => year ? "MMM 'de' yyyy" : "MMM",
            _ => year ? "MMM yyyy" : "MMM"
        }, culture);

    internal static string Week(DateTime first, DateTime last, CultureInfo culture) =>
        culture.TwoLetterISOLanguageName switch
        {
            "zh" or "ja" or "ko" => $"{ShortDay(first, culture, year: true)}{(culture.TwoLetterISOLanguageName == "zh" ? "至" : " – ")}{ShortDay(last, culture, year: first.Year != last.Year)}",
            _ => $"{ShortDay(first, culture, year: first.Year != last.Year)} – {ShortDay(last, culture, year: true)}"
        };
}
