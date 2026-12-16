// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Dayperch.Core;
using Microsoft.Win32;

namespace Dayperch.App;

internal sealed record Options(ThemeChoice Choice = ThemeChoice.System, Placement Layer = Placement.Desktop,
    string Cjk = "Microsoft YaHei UI", string Latin = "Segoe UI", double Opacity = .96, bool Locked = false, bool PassThrough = false,
    ColorSet Colors = ColorSet.Lagoon, int Radius = 2, int CardWidth = 376, int CardHeight = 488,
    int TextSize = 15, int LineGap = 4, bool Visible = true, bool ShowLocations = true,
    bool ShowProgress = true, bool QuietStart = false, DayOfWeek FirstDay = DayOfWeek.Monday, bool Compact = false,
    int RefreshMinutes = SubscriptionRefresh.DefaultMinutes, int ReminderMinutes = -1, bool ShowCompleted = false,
    int DefaultDuration = 0, string CategoryRules = "", bool DeveloperModeEnabled = false,
    string InterfaceFont = "", int InterfaceTextSize = PersonalizationPolicy.DefaultTextSize,
    PanelBackdrop AppBackdrop = PanelBackdrop.Plain, int PanelOpacity = PersonalizationPolicy.DefaultPanelOpacity,
    string UserBackdropId = "", string BackdropGallery = "");

internal sealed class Appearance
{
    private readonly ResourceDictionary _resources;
    public Appearance(ResourceDictionary resources) => _resources = resources;
    private readonly System.Collections.Generic.Dictionary<Palette, ResourceDictionary> _themes = [];
    private (string, string) _families;
    private (string Locale, string? Font, int Size) _interface;
    private (Palette Palette, PanelBackdrop Design, int Opacity, bool HighContrast, ImageSource? Photo) _panels;
    public bool IsDark { get; private set; }

    public static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    public void Set(Options options, bool systemDark, ImageSource? photo = null)
    {
        var selected = Themes.Resolve(options.Choice, systemDark, options.Colors);
        if (_families != (options.Cjk, options.Latin))
        {
            _resources["ReadingFamily"] = Composite(options.Cjk, options.Latin);
            _families = (options.Cjk, options.Latin);
        }
        var effective = PersonalizationPolicy.EffectiveFont(L.Code, options.InterfaceFont);
        if (_interface != (L.Code, effective, options.InterfaceTextSize))
        {
            if (_interface.Locale != L.Code) _resources["LocaleUiFamily"] = TypographyPolicy.InterfaceFamily(L.Code);
            if (_interface.Locale != L.Code || _interface.Font != effective)
                _resources["UiFamily"] = effective == null ? _resources["LocaleUiFamily"] : TypographyPolicy.InterfaceFamily(L.Code, effective);
            int size = options.InterfaceTextSize;
            _resources["UiTextSize"] = (double)size;
            _resources["UiCompactSize"] = (double)(size - 1);
            _resources["UiSectionSize"] = (double)(size + 2);
            _resources["UiHelpBodySize"] = (double)(size + 1);
            _resources["UiHelpHeadingSize"] = (double)(size + 3);
            _resources["UiHelpLineHeight"] = (size + 1) * 1.5 + 1.5;
            _interface = (L.Code, effective, size);
        }
        bool highContrast = SystemParameters.HighContrast;
        if (_panels != (selected, options.AppBackdrop, options.PanelOpacity, highContrast, photo))
        {
            var paint = PersonalizationPolicy.Paint(selected, options.AppBackdrop, options.PanelOpacity, highContrast, photo);
            _resources["AppBackdropBrush"] = paint.Backdrop;
            _resources["AppPanelBrush"] = paint.Panel;
            _resources["AppSidebarBrush"] = paint.Sidebar;
            _resources["AppBackdropScrim"] = paint.Scrim;
            _panels = (selected, options.AppBackdrop, options.PanelOpacity, highContrast, photo);
        }
        var dictionaries = _resources.MergedDictionaries;
        if (!_themes.TryGetValue(selected, out var theme)) _themes[selected] = theme = Create(selected);
        if (dictionaries.Count == 0) dictionaries.Add(theme);
        else if (dictionaries[0] != theme) dictionaries[0] = theme;
        IsDark = selected.IsDark;
    }

    private static ResourceDictionary Create(Palette palette)
    {
        var dictionary = new ResourceDictionary();
        void Put(string key, string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            dictionary.Add(key, brush);
        }
        Put("Background", palette.Background);
        Put("Surface", palette.Surface);
        Put("Text", palette.Text);
        Put("Muted", palette.Muted);
        Put("Tint", palette.Tint);
        Put("Accent", palette.Accent);
        Put("Border", palette.Border);
        Put("OnAccent", palette.OnAccent);
        Put("DangerText", palette.IsDark ? "#FFAAA3" : "#8D2620");
        Put("Sky", palette.IsDark ? "#172137" : "#D7E6EF");
        Put("Horizon", palette.IsDark ? "#5B607D" : "#F9DFC3");
        return dictionary;
    }

    // Keep CJK punctuation with Han text. Let WPF perform fallback and shaping.
    private static FontFamily Composite(string cjk, string latin)
    {
        var font = new FontFamily();
        font.FamilyMaps.Add(new FontFamilyMap
        {
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ja"),
            Unicode = "2E80-33FF,3400-9FFF,F900-FAFF,FE30-FE4F,FF00-FFEF,20000-323AF",
            Target = "Yu Gothic UI, Meiryo, Global User Interface"
        });
        font.FamilyMaps.Add(new FontFamilyMap
        {
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ko"),
            Unicode = "1100-11FF,2E80-33FF,3400-9FFF,AC00-D7AF,F900-FAFF,FE30-FE4F,FF00-FFEF",
            Target = "Malgun Gothic, Gulim, Global User Interface"
        });
        font.FamilyMaps.Add(new FontFamilyMap
        {
            Unicode = "2E80-33FF,3400-9FFF,F900-FAFF,FE30-FE4F,FF00-FFEF,20000-323AF",
            Target = cjk + ", Microsoft YaHei UI, SimSun, Global User Interface"
        });
        font.FamilyMaps.Add(new FontFamilyMap { Unicode = "0000-024F,0370-052F,1E00-1EFF,2000-206F", Target = latin + ", Segoe UI" });
        font.FamilyMaps.Add(new FontFamilyMap { Target = "Global User Interface" });
        return font;
    }

    public static string[] Available(params string[] candidates)
    {
        var names = Fonts.SystemFontFamilies.SelectMany(f => f.FamilyNames.Values.Append(f.Source))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matched = candidates.Where(names.Contains).ToArray();
        return matched.Length == 0 ? ["Global User Interface"] : matched;
    }
}
