// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal static class PersonalizationChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require,
        Action<FrameworkElement, int, int, string> capture)
    {
        var center = app.Center;
        string storage = Path.Combine(directory, "settings-write");
        string path = Path.Combine(storage, "preferences.json");
        var store = new Preferences(storage);
        var original = app.Saved;
        string language = L.Code;
        double width = center.Width, height = center.Height;
        var card = app.Widget.Card;
        try
        {
            app.SetLanguage("en");
            var customContent = original with { Cjk = "Noto Sans CJK SC", Latin = "Consolas", TextSize = 20, Opacity = .83 };
            require(app.ApplyPreferences(customContent), "saved fictional widget typography before changing the application interface");
            center.ResetTo(customContent);
            byte[] baseline = File.ReadAllBytes(path);
            var reading = (FontFamily)app.Resources["ReadingFamily"];
            var navOwner = (Panel)center.OptionsTab.Parent;
            var peer = new RadioButtonAutomationPeer(center.PersonalizationTab);
            var select = peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider ??
                throw new InvalidDataException("Personalization radio has no UI Automation selection provider.");
            select.Select();
            var panel = center.PersonalizationPage;
            require(navOwner.Children.IndexOf(center.PersonalizationTab) == navOwner.Children.IndexOf(center.OptionsTab) + 1 &&
                center.TitleText.Text == L.T("Personalization.Title") && panel.Visibility == Visibility.Visible &&
                center.CalendarPage.Visibility == Visibility.Collapsed &&
                AutomationProperties.GetName(center.PersonalizationTab) == L.T("Personalization.Title"),
                "the native sidebar selection opens Personalization next to Settings without exposing the Google entry");

            panel.ThemePicker.SelectedIndex = (int)ThemeChoice.Light;
            panel.AccentPicker.SelectedIndex = (int)ColorSet.Azure;
            panel.SelectBackdrop(PanelBackdrop.CoolMist);
            panel.PanelOpacitySlider.Value = 75;
            panel.SizePicker.SelectedIndex = PersonalizationPolicy.MaxTextSize - PersonalizationPolicy.MinTextSize;
            var choices = PersonalizationPolicy.FontChoices.Select(x => x.Name).ToList();
            int latinIndex = choices.IndexOf("Arial");
            if (latinIndex < 0) latinIndex = choices.IndexOf("Segoe UI");
            if (latinIndex < 1) throw new InvalidDataException("No suitable Latin fixture font on the local Windows system.");
            panel.FontPicker.SelectedIndex = latinIndex;
            string chosen = choices[latinIndex];
            var draft = center.Draft;
            require(draft is { Choice: ThemeChoice.Light, Colors: ColorSet.Azure, AppBackdrop: PanelBackdrop.CoolMist, PanelOpacity: 75,
                InterfaceTextSize: 18, Cjk: "Noto Sans CJK SC", Latin: "Consolas", TextSize: 20, Opacity: .83 } &&
                draft.InterfaceFont == chosen && center.FontFamily.FamilyMaps[0].Target.StartsWith(chosen + ",", StringComparison.Ordinal) &&
                center.FontSize == 18 && panel.FontSize == 18 && center.Editor.FontSize == 18 && panel.Opacity == 1 &&
                center.Scene.Background is GradientBrush && center.ApplicationPaint.Background.Opacity < 1 &&
                ReferenceEquals(reading, center.Editor.PlanTitle.FontFamily) &&
                !ReferenceEquals(card.DateTitle.FontFamily, center.FontFamily) &&
                File.ReadAllBytes(path).SequenceEqual(baseline) && app.Saved == customContent,
                "native choices preview theme, tint, background and font immediately without saving or changing widget/event typography");
            var settingsWindow = center.PrepareSettings();
            require(settingsWindow.FontSize == 18 && ReferenceEquals(settingsWindow.FontFamily, center.FontFamily) &&
                settingsWindow.Draft.InterfaceFont == chosen && settingsWindow.Draft.Choice == ThemeChoice.Light,
                "settings inherits the interface draft without taking ownership of saved event fonts");
            settingsWindow.AppearanceTab.IsChecked = true;
            require(settingsWindow.Designer.FindName("PaletteControls") == null && settingsWindow.Designer.FindName("Dark") == null &&
                settingsWindow.Designer.Alpha.Focusable && settingsWindow.Designer.Cjk.Focusable,
                "Settings widget appearance retains its own font and opacity but no theme or accent control");
            settingsWindow.Close();
            center.DesignTab.IsChecked = true;
            var beforeWidgetReset = center.Draft;
            require(center.DesignPage.FindName("PaletteControls") == null && center.DesignPage.FindName("Tone1") == null &&
                center.DesignPage.Alpha.Focusable && center.Draft.Choice == ThemeChoice.Light && center.Draft.Colors == ColorSet.Azure,
                "the desktop-widget page has no app theme or accent controls and retains its opacity editor");
            Click(center.ResetLook);
            require(center.Draft.Choice == ThemeChoice.Light && center.Draft.Colors == ColorSet.Azure &&
                center.Draft.PanelOpacity == 75 && center.Draft.AppBackdrop == PanelBackdrop.CoolMist,
                "resetting only the desktop widget cannot reset the application palette or background");
            center.DesignPage.ResetTo(beforeWidgetReset);
            app.Preview(center.Draft);
            select.Select();
            require(panel.ThemePicker.SelectedIndex == (int)ThemeChoice.Light && panel.SizePicker.SelectedIndex == 5 &&
                panel.FontPicker.SelectedIndex == latinIndex && center.Hint.Text == L.T("Personalization.Unsaved"),
                "returning to the single appearance entry preserves the live draft and shows it is unsaved");

            Click(center.CancelAppearance);
            require(app.Saved == customContent && center.Draft == customContent && center.FontSize == 14 &&
                center.FontFamily.FamilyMaps[0].Target == "Segoe UI" && File.ReadAllBytes(path).SequenceEqual(baseline) &&
                center.PersonalizationTab.IsChecked == true,
                "Cancel restores the last saved frame immediately without writing or closing the Personalization page");

            panel.SizePicker.SelectedIndex = 5;
            panel.SelectBackdrop(PanelBackdrop.WarmGlow);
            panel.PanelOpacitySlider.Value = 80;
            panel.FontPicker.SelectedIndex = latinIndex;
            using (var lockFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Click(center.SaveAppearance);
                require(center.Hint.Text == L.T("Personalization.SaveFailed") && center.Draft.AppBackdrop == PanelBackdrop.WarmGlow &&
                    center.FontSize == 18 && app.Saved == customContent,
                    "a real preference write failure keeps the preview and offers retry or cancel without falsely saving");
            }
            require(File.ReadAllBytes(path).SequenceEqual(baseline), "failed save leaves the previous preference file unchanged");
            Click(center.SaveAppearance);
            var saved = new Preferences(storage).Load().Options;
            var v6 = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            require(app.Saved == saved && saved is { Cjk: "Noto Sans CJK SC", Latin: "Consolas", TextSize: 20,
                InterfaceTextSize: 18, AppBackdrop: PanelBackdrop.WarmGlow, PanelOpacity: 80, DeveloperModeEnabled: false } &&
                saved.InterfaceFont == chosen && v6["Version"]!.GetValue<int>() == 6 &&
                !v6["DeveloperModeEnabled"]!.GetValue<bool>() && center.GooglePreviewButton.Visibility == Visibility.Collapsed,
                "Save persists the four new preferences and developer mode off while preserving existing content preferences");
            panel.SelectBackdrop(PanelBackdrop.CoolMist);
            var ordinary = center.PrepareSettings();
            ordinary.BehaviorTab.IsChecked = true;
            ordinary.Quiet.IsChecked = !saved.QuietStart;
            Click(ordinary.SaveSettings);
            var onlySettings = new Preferences(storage).Load().Options;
            require(onlySettings == saved with { QuietStart = !saved.QuietStart } &&
                center.Draft.AppBackdrop == PanelBackdrop.CoolMist && center.Hint.Text == L.T("Personalization.Unsaved"),
                "saving a real Settings preference does not silently apply unsaved personalization, and the preview survives");
            Click(center.CancelAppearance);
            require(center.Draft.AppBackdrop == saved.AppBackdrop && center.Draft.QuietStart == !saved.QuietStart,
                "Cancel reverts only the pending appearance, not the newly saved ordinary setting");
            app.ApplyPreferences(saved);
            center.ResetTo(new Preferences(storage).Load().Options);
            require(panel.SizePicker.SelectedIndex == 5 && panel.PanelOpacitySlider.Value == 80 && panel.FontPicker.SelectedIndex == latinIndex &&
                panel.WarmGlowBackdropChoice.IsChecked == true,
                "a fresh preference reader and page reload reconstruct the saved appearance selections");

            panel.SelectBackdrop(PanelBackdrop.CoolMist);
            foreach (var option in L.Languages)
            {
                app.SetLanguage(option.Code);
                center.Width = 500;
                center.Height = 515;
                center.ApplyNavigationWidth(500);
                center.Scene.Measure(new Size(500, 471));
                center.Scene.Arrange(new Rect(0, 0, 500, 471));
                // Keep the explicit test viewport until checking; UpdateLayout on a detached root can re-use the old parent size.
                string defaultFace = TypographyPolicy.PreferredFace(option.Code);
                string effective = PersonalizationPolicy.EffectiveFont(option.Code, chosen) ?? defaultFace;
                string rendered = center.FontFamily.FamilyMaps[0].Target.Split(',')[0];
                string label = L.T("Personalization.Title");
                var highDpi = new FormattedText(label + " 15:32", L.Culture, FlowDirection.LeftToRight,
                    new Typeface(center.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    center.FontSize, Brushes.Black, 1.5) { MaxTextWidth = 320 };
                var title = new DrawingGroup();
                using (var context = title.Open()) context.DrawText(highDpi, new Point());
                require(rendered == effective && card.DateTitle.FontFamily.FamilyMaps[0].Target.Split(',')[0] == defaultFace &&
                    center.Editor.PlanTitle.FontFamily.FamilyMaps.Select(x => x.Target).SequenceEqual(reading.FamilyMaps.Select(x => x.Target)) && panel.FontSize == 18 &&
                    center.SidebarColumn.ActualWidth == 64 && center.PersonalizationTab.Focusable &&
                    center.PersonalizationTab.HorizontalContentAlignment == HorizontalAlignment.Center &&
                    center.CompactLanguageEntry.Visibility == Visibility.Visible && center.CompactLanguageEntry.Focusable &&
                    AutomationProperties.GetName(center.CompactLanguageEntry) == L.T("Shell.Language") &&
                    new[] { panel.PlainBackdropChoice, panel.WarmGlowBackdropChoice, panel.CoolMistBackdropChoice }
                        .All(choice => choice.Focusable && choice.ActualWidth > 80 && choice.ActualHeight >= 58) &&
                    center.PersonalizationTab.ActualHeight >= 36 && center.PrimaryNavigation.ExtentHeight <= center.PrimaryNavigation.ViewportHeight + 1 &&
                    center.ScreenPrivacyEnable.ActualHeight is >= 36 and <= 42 && center.WorkingHoursEntry.ActualHeight is >= 36 and <= 42 &&
                    center.ScreenPrivacyEnable.HorizontalContentAlignment == HorizontalAlignment.Center &&
                    center.WorkingHoursEntry.HorizontalContentAlignment == HorizontalAlignment.Center &&
                    Equals(center.ScreenPrivacyEnable.ToolTip, L.T("Planning.Privacy")) &&
                    Equals(center.WorkingHoursEntry.ToolTip, L.T("Planning.Entry")) &&
                    panel.FontPicker.Focusable && panel.PanelOpacitySlider.Focusable && center.Body.ComputedVerticalScrollBarVisibility == Visibility.Visible &&
                    center.Hint.Text == L.T("Personalization.Unsaved") && center.Hint.ActualHeight is > 15 and <= 64 &&
                    center.SaveAppearance.ActualHeight is >= 33 and <= 60 && center.Body.ActualHeight >= 200 &&
                    panel.FontPicker.ActualWidth <= 430 && panel.FontPicker.ActualWidth > 150 &&
                    Equals(center.PersonalizationTab.ToolTip, label) && AutomationProperties.GetName(panel.FontPicker) == L.T("Personalization.Font") &&
                    panel.ThemePicker.Text == L.T("Personalization." + saved.Choice) &&
                    AutomationProperties.GetName(panel.WarmGlowBackdropChoice) == L.T("Personalization.WarmGlow") && panel.FontPicker.Text.StartsWith(chosen, StringComparison.Ordinal) &&
                    panel.SizePicker.Text == (18).ToString(L.Culture) &&
                    Equals(panel.FontPicker.ToolTip, panel.FontPicker.Text) &&
                    ToolTipService.GetShowsToolTipOnKeyboardFocus(panel.FontPicker) == true &&
                    AutomationProperties.GetHelpText(panel.FontPicker) == panel.FontPicker.Text &&
                    Glyphs(title).Any() && Glyphs(title).All(run => run.GlyphIndices.All(index => index != 0)) &&
                    (option.Code is not ("zh-CN" or "ja-JP" or "ko-KR") || panel.FontFallback.Visibility == Visibility.Visible),
                    $"{option.Code}: 500 DIP and simulated 150% glyphs retain named native controls, script fallback, scrolling and unchanged event fonts " +
                $"(family {rendered}/{effective}; widget {card.DateTitle.FontFamily.FamilyMaps[0].Target}; " +
                $"user same {ReferenceEquals(reading, center.Editor.PlanTitle.FontFamily)}; panel font {panel.FontSize}; " +
                $"sidebar {center.SidebarColumn.ActualWidth}; focus {panel.FontPicker.Focusable}/{panel.PanelOpacitySlider.Focusable}; " +
                $"scroll {center.Body.ComputedVerticalScrollBarVisibility}; picker {panel.FontPicker.ActualWidth}; " +
                $"nav extent/viewport {center.PrimaryNavigation.ExtentHeight}/{center.PrimaryNavigation.ViewportHeight}; " +
                $"nav row {center.PersonalizationTab.ActualHeight}; tools {center.ScreenPrivacyEnable.ActualHeight}/{center.WorkingHoursEntry.ActualHeight}; "  +
                $"thumbnail {panel.PlainBackdropChoice.ActualWidth}/{panel.PlainBackdropChoice.ActualHeight}; compact language {center.CompactLanguageEntry.Visibility}; " +
                $"footer/body {center.Hint.ActualHeight}/{center.SaveAppearance.ActualHeight}/{center.Body.ActualHeight}; " +
                $"tool tip {center.PersonalizationTab.ToolTip}/{label}; UIA {AutomationProperties.GetName(panel.FontPicker)}; " +
                $"glyphs {Glyphs(title).Count()}/{Glyphs(title).Sum(run => run.GlyphIndices.Count(index => index == 0))})");
            }

            capture(center.ChromeRoot, 500, 515, "091-personalization-ru-narrow-unsaved.png");
            app.SetLanguage("en");
            VerifyBackdropArt(app, center, panel, saved, require, capture);
            VerifyPersonalizationKeys(center, panel, saved, require);
            app.SetLanguage("zh-CN");
            center.Width = 965;
            center.Height = 780;
            center.ApplyNavigationWidth(965);
            panel.ThemePicker.SelectedIndex = (int)ThemeChoice.Dark;
            panel.AccentPicker.SelectedIndex = (int)ColorSet.Rust;
            int chinese = choices.IndexOf("Microsoft YaHei UI");
            if (chinese >= 0) panel.FontPicker.SelectedIndex = chinese;
            center.Body.ScrollToTop();
            capture(center.ChromeRoot, 965, 780, "091-personalization-zh.png");
            Click(center.CancelAppearance);
            app.SetLanguage("en");
            center.Width = 500;
            center.Height = 685;
            center.ApplyNavigationWidth(500);
            center.Body.ScrollToBottom();
            capture(center.ChromeRoot, 500, 685, "091-personalization-compact.png");
            Click(panel.ResetPreferences);
            require(center.Draft is { Choice: ThemeChoice.Dark, Colors: ColorSet.Rust, AppBackdrop: PanelBackdrop.WarmGlow,
                PanelOpacity: 75, InterfaceTextSize: 14, InterfaceFont: "", Latin: "Consolas", TextSize: 20 } &&
                new Preferences(storage).Load().Options == saved,
                "Reset restores Dark + Rust, language defaults and the temporary warm background as a reversible draft only");
            Click(center.CancelAppearance);
            require(center.Draft == saved && center.FontSize == 18 && center.Scene.Background is GradientBrush,
                "Cancel after Reset restores the customized saved appearance");
            center.DocsTab.IsChecked = true;
            var firstTopic = center.ManualPage.Children.OfType<Expander>().First();
            firstTopic.IsExpanded = true;
            require(firstTopic.FontSize == 21 && firstTopic.Content is Panel content &&
                content.Children.OfType<TextBlock>().Any(line => line.FontSize == 19 && line.LineHeight >= 28),
                "Help hierarchy and line spacing scale with interface typography, rather than the calendar typography");

            var separateStore = new Preferences(Path.Combine(directory, "appearance-migration"));
            var priorDeveloper = customContent with { DeveloperModeEnabled = true };
            separateStore.Save(priorDeveloper, true);
            require(separateStore.Load() == (priorDeveloper, true), "v5 developer profile keeps its previous settings and inherits the new defaults");
            var otherLanguageFont = priorDeveloper with { InterfaceFont = "Meiryo", InterfaceTextSize = 16 };
            separateStore.Save(otherLanguageFont, true);
            require(new Preferences(Path.Combine(directory, "appearance-migration")).Load() == (otherLanguageFont, true) &&
                PersonalizationPolicy.EffectiveFont("en", "Meiryo") == null && PersonalizationPolicy.KnownFont("Meiryo"),
                "a known font unavailable for the current locale falls back without erasing the stored preference or developer opt-in");
            string migrationPath = Path.Combine(directory, "appearance-migration", "preferences.json");
            var unsafeJson = JsonNode.Parse(File.ReadAllBytes(migrationPath))!.AsObject();
            unsafeJson["PanelOpacity"] = 24;
            File.WriteAllText(migrationPath, unsafeJson.ToJsonString());
            byte[] unsafeBefore = File.ReadAllBytes(migrationPath);
            bool blocked = false;
            try { separateStore.Save(priorDeveloper, true); } catch (InvalidDataException) { blocked = true; }
            require(blocked && File.ReadAllBytes(migrationPath).SequenceEqual(unsafeBefore),
                "invalid new transparency in a stored profile is rejected without overwriting the original file");

            foreach (bool dark in new[] { false, true })
            foreach (var accent in Enum.GetValues<ColorSet>())
            foreach (var background in Enum.GetValues<PanelBackdrop>().Where(mode => mode != PanelBackdrop.LocalPhoto))
            {
                var palette = Themes.Resolve(dark ? ThemeChoice.Dark : ThemeChoice.Light, dark, accent);
                var paints = PersonalizationPolicy.Backgrounds(palette, background, 75, highContrast: false);
                require(paints.Backdrop.IsFrozen && paints.Panel.IsFrozen &&
                    PersonalizationPolicy.PanelSampleColors(palette, background, 75, highContrast: false).All(c =>
                        PersonalizationPolicy.Contrast((Color)ColorConverter.ConvertFromString(palette.Text), c) >= 4.5 &&
                        PersonalizationPolicy.Contrast((Color)ColorConverter.ConvertFromString(palette.Muted), c) >= 4.5 &&
                        PersonalizationPolicy.Contrast((Color)ColorConverter.ConvertFromString(palette.Accent), c) >= 4.5),
                    $"personalization surface keeps 4.5:1 foreground contrast at each ambient stop: {dark}/{accent}/{background}");
            }
            var accessible = PersonalizationPolicy.Backgrounds(Themes.Resolve(ThemeChoice.Dark, true, ColorSet.Rust),
                PanelBackdrop.WarmGlow, 75, highContrast: true);
            require(accessible.Backdrop is SolidColorBrush && accessible.Panel.Opacity == 1,
                "simulated Windows high contrast suppresses the ambient gradient and uses an opaque panel");
        }
        finally
        {
            app.SetLanguage(language);
            app.ApplyPreferences(original);
            center.ResetTo(original);
            center.ShowCalendar();
            center.Width = width;
            center.Height = height;
            center.ApplyNavigationWidth(width);
        }
    }

    private static void VerifyBackdropArt(App app, ControlCenter center, PersonalizationPanel panel, Options saved,
        Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        center.Width = 1000;
        center.Height = 750;
        center.ApplyNavigationWidth(1000);
        center.Body.ScrollToTop();
        foreach (var theme in new[] { ThemeChoice.Light, ThemeChoice.Dark })
        {
            panel.ThemePicker.SelectedIndex = (int)theme;
            panel.PanelOpacitySlider.Value = 100;
            SelectTile(panel.PlainBackdropChoice);
            var plain = Pixel(center.Scene.Background, .21, .25);
            require(center.WidgetPreviewArea.Background == null && center.Scene.Background is SolidColorBrush &&
                plain == Pixel(center.Scene.Background, .78, .77) && center.ApplicationPaint.Background.Opacity == 1,
                $"{theme}: Plain is flat everywhere in the actual uncovered app preview at full panel opacity");
            capture(center.ChromeRoot, 1000, 750, $"091-backdrop-{theme}-plain.png");
            VerifyBackdropText(center, panel, PanelBackdrop.Plain, highContrast: false, require);
            SelectTile(panel.WarmGlowBackdropChoice);
            var warm = Pixel(center.Scene.Background, .21, .25);
            require(center.Scene.Background is RadialGradientBrush && warm.R > warm.B + 25 &&
                Delta(warm, plain) > 40 && Delta(warm, Pixel(center.Scene.Background, .78, .77)) > 30 &&
                center.ApplicationPaint.Background.Opacity == 1 && panel.WarmGlowBackdropChoice.IsChecked == true &&
                panel.WarmGlowBackdropSample.Background is RadialGradientBrush,
                $"{theme}: selecting the warm swatch renders a visible warm focal glow in the actual preview at 100%");
            capture(center.ChromeRoot, 1000, 750, $"091-backdrop-{theme}-warm.png");
            VerifyBackdropText(center, panel, PanelBackdrop.WarmGlow, highContrast: false, require);
            SelectTile(panel.CoolMistBackdropChoice);
            var cool = Pixel(center.Scene.Background, .21, .25);
            require(center.Scene.Background is LinearGradientBrush && cool.B > cool.R + 12 &&
                Delta(cool, warm) > 45 && Delta(cool, plain) > 28 && panel.CoolMistBackdropChoice.IsChecked == true &&
                panel.CoolMistBackdropSample.Background is LinearGradientBrush && panel.SampleSurface.Margin.Left >= 8 &&
                center.ApplicationPaint.Background.Opacity == 1,
                $"{theme}: selecting cool mist renders a distinct cool diagonal and leaves artwork visible outside the panel");
            capture(center.ChromeRoot, 1000, 750, $"091-backdrop-{theme}-cool.png");
            VerifyBackdropText(center, panel, PanelBackdrop.CoolMist, highContrast: false, require);
        }
        var contrastPalette = app.UiPalette(center.Draft);
        var draft = center.Draft;
        panel.RefreshBackdropSamples(contrastPalette, highContrast: true);
        require(!panel.PlainBackdropChoice.IsEnabled && !panel.WarmGlowBackdropChoice.IsEnabled &&
            !panel.CoolMistBackdropChoice.IsEnabled && !panel.PanelOpacitySlider.IsEnabled && panel.HighContrastNotice.Visibility == Visibility.Visible &&
            panel.CoolMistBackdropSample.Background is SolidColorBrush && panel.Read(draft) == draft,
            "simulated high contrast disables artwork controls and explains the solid backdrop without overwriting the user's choice");
        capture(center.ChromeRoot, 1000, 750, "091-backdrop-high-contrast-simulated.png");
        VerifyBackdropText(center, panel, PanelBackdrop.CoolMist, highContrast: true, require);
        panel.RefreshBackdropSamples(contrastPalette, highContrast: false);
        require(panel.CoolMistBackdropChoice.IsEnabled && panel.PanelOpacitySlider.IsEnabled && panel.HighContrastNotice.Visibility == Visibility.Collapsed &&
            panel.CoolMistBackdropSample.Background is LinearGradientBrush, "leaving simulated high contrast restores the choices and normal thumbnail paints");
        center.RestoreAppearanceDraft(saved);

        static void SelectTile(RadioButton tile)
        {
            var peer = new RadioButtonAutomationPeer(tile);
            ((ISelectionItemProvider?)peer.GetPattern(PatternInterface.SelectionItem) ??
                throw new InvalidDataException("Backdrop radio must have a selection provider.")).Select();
        }

        static int Delta(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        static Color Pixel(Brush background, double x, double y)
        {
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) drawing.DrawRectangle(background, null, new Rect(0, 0, 160, 100));
            var image = new RenderTargetBitmap(160, 100, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            byte[] data = new byte[4];
            image.CopyPixels(new Int32Rect((int)(x * 160), (int)(y * 100), 1, 1), data, 4, 0);
            return Color.FromRgb(data[2], data[1], data[0]);
        }
    }

    private static void VerifyBackdropText(ControlCenter center, PersonalizationPanel panel, PanelBackdrop selected, bool highContrast,
        Action<bool, string> require)
    {
        center.ChromeRoot.UpdateLayout();
        var labels = new (PanelBackdrop Kind, RadioButton Tile, TextBlock Label)[]
        {
            (PanelBackdrop.Plain, panel.PlainBackdropChoice, panel.PlainBackdropLabel),
            (PanelBackdrop.WarmGlow, panel.WarmGlowBackdropChoice, panel.WarmGlowBackdropLabel),
            (PanelBackdrop.CoolMist, panel.CoolMistBackdropChoice, panel.CoolMistBackdropLabel)
        };
        foreach (var (kind, tile, label) in labels)
        {
            tile.ApplyTemplate();
            var frame = tile.Template.FindName("ChoiceFrame", tile) as Border ??
                throw new InvalidDataException("Backdrop title has no actual template panel");
            var mark = tile.Template.FindName("Mark", tile) as Border ??
                throw new InvalidDataException("Backdrop selection mark not realized");
            var ink = label.Foreground as SolidColorBrush;
            var paper = frame.Background as SolidColorBrush;
            var expectedInk = highContrast ? SystemColors.WindowTextColor : ((SolidColorBrush)center.FindResource("Text")).Color;
            var expectedPaper = highContrast ? SystemColors.WindowColor : ((SolidColorBrush)center.FindResource("Surface")).Color;
            bool active = kind == selected;
            double ratio = ink != null && paper != null ? PersonalizationPolicy.Contrast(ink.Color, paper.Color) : 0;
            double rendered = paper != null ? RasterContrast(label, paper) : 0;
            require(ink?.Color == expectedInk && paper?.Color == expectedPaper && ratio >= 4.5 && rendered >= 4.5 &&
                tile.IsChecked == active && mark.Visibility == (active ? Visibility.Visible : Visibility.Collapsed) &&
                label.Text == AutomationProperties.GetName(tile),
                $"realized backdrop label {kind} selected={active} highContrast={highContrast} contrast {ratio:F2}:1 (painted {rendered:F2}:1)");
        }
    }

    private static double RasterContrast(TextBlock label, SolidColorBrush paper)
    {
        int width = (int)Math.Ceiling(label.ActualWidth), height = (int)Math.Ceiling(label.ActualHeight);
        if (width <= 0 || height <= 0) return 0;
        var source = new DrawingVisual();
        var bounds = new Rect(0, 0, width, height);
        using (var drawing = source.RenderOpen())
        {
            drawing.DrawRectangle(paper, null, bounds);
            drawing.DrawRectangle(new VisualBrush(label) { Stretch = Stretch.None }, null, bounds);
        }
        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(source);
        byte[] pixels = new byte[width * height * 4];
        rendered.CopyPixels(pixels, width * 4, 0);
        double maximum = 1;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            var observed = Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
            maximum = Math.Max(maximum, PersonalizationPolicy.Contrast(observed, paper.Color));
        }
        return maximum;
    }

    private static void VerifyPersonalizationKeys(ControlCenter center, PersonalizationPanel panel, Options saved,
        Action<bool, string> require)
    {
        bool shown = center.IsVisible, activated = center.ShowActivated;
        double opacity = center.Opacity;
        center.ShowActivated = false;
        center.Opacity = 0;
        center.Width = 500;
        center.Height = 550;
        if (!shown) center.Show();
        try
        {
            center.ApplyNavigationWidth(500);
            center.UpdateLayout();
            var source = HwndSource.FromHwnd(new WindowInteropHelper(center).EnsureHandle()) ??
                throw new InvalidDataException("No isolated test HWND.");
            KeyEventArgs KeyFor(Key key) => new(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            var before = center.Preview.Selected;
            var paged = KeyFor(Key.PageDown);
            center.RaiseEvent(paged);
            require(!paged.Handled && center.Preview.Selected == before,
                "Page Down on Personalization does not consume the key or change the hidden calendar date");
            panel.ThemePicker.SelectedIndex = saved.Choice == ThemeChoice.Dark ? (int)ThemeChoice.Light : (int)ThemeChoice.Dark;
            panel.ThemePicker.IsDropDownOpen = true;
            require(panel.ThemePicker.IsDropDownOpen, "the actual theme menu can open from the isolated Personalization window");
            var closePicker = KeyFor(Key.Escape);
            center.RaiseEvent(closePicker);
            require(closePicker.Handled && !panel.ThemePicker.IsDropDownOpen && center.PersonalizationTab.IsChecked == true &&
                center.Draft.Choice != saved.Choice && center.Hint.Text == L.T("Personalization.Unsaved"),
                "first Esc closes the menu only and keeps the unsaved preview");
            var cancel = KeyFor(Key.Escape);
            center.RaiseEvent(cancel);
            require(cancel.Handled && center.PersonalizationTab.IsChecked == true && center.IsVisible &&
                center.Draft.Choice == saved.Choice && center.Hint.Text == L.T("Personalization.Discarded"),
                "second Esc restores the saved appearance without hiding the window");
            bool languageReached = false;
            _ = center.Dispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<SettingsWindow>().SingleOrDefault(w => w.IsVisible);
                if (dialog == null) return;
                languageReached = dialog.BehaviorTab.IsChecked == true && dialog.LanguagePicker.IsVisible &&
                    dialog.LanguagePicker.Focusable && Equals(dialog.LanguagePicker.SelectedValue, L.Code);
                dialog.Close();
            }), DispatcherPriority.Background);
            Click(center.CompactLanguageEntry);
            require(languageReached, "keyboard-accessible narrow language shortcut opens the real language picker in Settings");
        }
        finally
        {
            if (!shown) center.Hide();
            center.Opacity = opacity;
            center.ShowActivated = activated;
            center.RestoreAppearanceDraft(saved);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<GlyphRun> Glyphs(Drawing drawing)
    {
        if (drawing is GlyphRunDrawing glyph) yield return glyph.GlyphRun;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var run in Glyphs(child)) yield return run;
    }
}

