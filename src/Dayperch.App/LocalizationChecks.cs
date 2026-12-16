// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class LocalizationChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require)
    {
        var center = app.Center;
        const string dateKey = "CalView.Date";
        string[] essential = ["Shell.Settings", "Shell.Help", "Shell.Calendar", "Shell.Today", "Settings.Calendars",
            "CalView.Title", "CalView.Day", "CalView.Week", "CalView.Month", "TaskInbox.Title", "TaskInbox.Schedule",
            "TaskBlocks.Add", "TaskSchedule.DialogSave", "TaskBlocks.Repeat", "Backup.Open", "Feedback.Copy",
            "Tour.Start.Title", "Tour.Finish.Title", "Tour.InboxPractice.Title", "Tour.BlockPractice.Title", "Tour.BackupPractice.Title",
            "Planning.Privacy", "Planning.Entry", "Locales.RestoreSafely", "Batch.Now", "Desktop.QuickAdd", "Desktop.Shortcut",
            "Sync.Snooze", "Sync.Subscribe", "Import.Button", "Import.Local", "LocalClock.Repeated", dateKey];
        var original = L.Code;
        var native = L.Languages.Skip(2).ToArray();
        require(L.Languages.Count == 10 && L.IsSupported("en") && L.IsSupported("zh-CN") && L.IsSupported("es-ES") &&
            L.IsSupported("pt-BR") && !L.IsSupported("unknown"), "language chooser preserves eight locales and adds Spanish and Brazilian Portuguese");
        var saved = new LanguageStore(Path.Combine(directory, "locale-roundtrips"));
        var english = essential.ToDictionary(key => key, key => L.T(key));
        try
        {
            foreach (var locale in native)
            {
                string code = locale.Code;
                require(essential.All(key => L.HasNativeKey(code, key)) && L.NativeKeyCount(code) == L.NativeKeyCount("en"),
                    $"{code} covers every packaged English resource key as well as mandatory visible workflows");
                saved.Save(code);
                require(new LanguageStore(Path.Combine(directory, "locale-roundtrips")).Load() == code,
                    $"{code} persists using the same language store after re-opening");
                center.LanguagePicker.SelectedValue = code;
                require(L.Code == code && L.Culture.Name == code && CultureInfo.CurrentCulture.Name == code &&
                    string.Equals(center.Language.IetfLanguageTag, code, StringComparison.OrdinalIgnoreCase) &&
                    essential.Count(key => L.T(key) != english[key]) >= essential.Length - 2,
                    $"{code} uses its own labels, current Windows app culture and native date/number formats");
                using var manual = new StreamReader(ControlCenter.OpenManual(code));
                string help = manual.ReadToEnd();
                int headings = Regex.Matches(help, "^## ", RegexOptions.Multiline).Count;
                require(headings == 10 && help.Length > 650 && !help.Contains("Report a problem", StringComparison.Ordinal),
                    $"{code} embeds a substantive non-English ten-section Help manual");
                var localized = new CalendarViewsPane();
                var date = new DateTime(2030, 7, 5);
                string localDay = L.T("Plans.Day", date);
                string prefix = code switch { "ja-JP" => "7月5日", "ko-KR" => "7월 5일", "de-DE" => "5.", _ => "5 " };
                require(localDay.StartsWith(prefix, StringComparison.Ordinal) &&
                    L.T("Plans.DayRange", date, date.AddDays(1)).StartsWith(localDay, StringComparison.Ordinal),
                    $"{code} shows its own month/day order in plan labels and date ranges");
                localized.Switch(CalendarViewMode.Week, date, persist: false);
                localized.Measure(new Size(530, 530));
                localized.Arrange(new Rect(0, 0, 530, 530));
                localized.UpdateLayout();
                require(localized.ViewSelector.ActualWidth >= 96 && localized.CalendarSelector.ActualHeight >= 36 &&
                    localized.CategorySelector.Focusable &&
                    string.Equals(localized.Language.IetfLanguageTag, code, StringComparison.OrdinalIgnoreCase),
                    $"{code} preserves the main calendar controls and keyboard access at a 530 DIP viewport");
                if (code is "es-ES" or "pt-BR")
                {
                    var last = new DateTime(2029, 12, 31);
                    var first = last.AddDays(1);
                    string dateStart = CalendarDateLabels.ShortDay(last, L.Culture, year: true);
                    string dateEnd = CalendarDateLabels.ShortDay(first, L.Culture, year: true);
                    string range = CalendarDateLabels.Week(last, first, L.Culture);
                    require(dateStart.StartsWith("31 ", StringComparison.Ordinal) && dateStart.EndsWith("de 2029", StringComparison.Ordinal) &&
                        dateEnd.StartsWith("1 ", StringComparison.Ordinal) && dateEnd.EndsWith("de 2030", StringComparison.Ordinal) &&
                        range.Contains(dateStart, StringComparison.Ordinal) && range.Contains(dateEnd, StringComparison.Ordinal) &&
                        !range.Contains('/'), $"{code}: short dates use day before localized month, including both sides of New Year");
                }
                string specimen = code switch { "ja-JP" => "予定表を表示", "ko-KR" => "일정을 확인", "ru-RU" => "Расписание",
                    "fr-FR" => "Échéance", "de-DE" => "Übersicht", "es-ES" => "Próxima reunión",
                    "pt-BR" => "Próximos horários", _ => "Disponibilità" };
                var text = new FormattedText(specimen, L.Culture, FlowDirection.LeftToRight,
                    new Typeface((FontFamily)center.FindResource("ReadingFamily"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    14, Brushes.Black, 1.5);
                require(text.Width > 0 && text.Height > 0 && text.BuildGeometry(new Point()).Bounds.Width > 1,
                    $"{code} creates a non-empty WPF glyph outline for its native script at 150 percent text layout");
            }
            require(!L.IsSupported("xx-XX") && L.T("Shell.Name").Length > 0, "unsupported locale codes cannot enter the app resource state");
        }
        finally { center.LanguagePicker.SelectedValue = original; }
    }
}
