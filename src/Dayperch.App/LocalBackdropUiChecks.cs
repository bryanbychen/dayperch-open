// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dayperch.Core;

namespace Dayperch.App;

internal static class LocalBackdropUiChecks
{
    internal static void Run(App app, string root, Action<bool,string> require, Action<FrameworkElement,int,int,string> capture)
    {
        var center = app.Center;
        var panel = center.PersonalizationPage;
        var start = app.Saved;
        var profile = Path.Combine(root, "temp-photo-profile");
        var storeFolder = Path.Combine(profile, "background-images");
        string preferences = Path.Combine(root, "settings-write");
        string prefFile = Path.Combine(preferences, "preferences.json");
        var store = new Preferences(preferences);
        string source = Path.Combine(root, "fictional-private-photo.png");
        string bad = Path.Combine(root, "fictional-bad-photo.png");
        var fake = CreatePhoto(source);
        byte[] originalPixelsFile = File.ReadAllBytes(source);
        File.WriteAllText(bad, "not an image");
        double windowWidth = center.Width, windowHeight = center.Height;
        string language = L.Code;
        app.InitializeBackdropFiles(profile);
        try
        {
            app.SetLanguage("en");
            string fresh = Path.Combine(root, "no-photo-profile-yet");
            require(new Preferences(fresh).Load().Options is { AppBackdrop: PanelBackdrop.WarmGlow, PanelOpacity: 75, UserBackdropId.Length: 0 } &&
                !Directory.Exists(fresh), "fresh configuration uses temporary Warm glow and 75 percent without writing");
            var previous = start with { AppBackdrop = PanelBackdrop.CoolMist, PanelOpacity = 62 };
            require(app.ApplyPreferences(previous), "existing settings with 62 percent saved for photo check");
            center.ResetTo(previous);
            center.PersonalizationTab.IsChecked = true;
            byte[] before = File.ReadAllBytes(prefFile);
            center.PickBackdropPaths = _ => [source];
            Click(panel.ImportPhotoButton);
            require(center.Draft is { AppBackdrop: PanelBackdrop.LocalPhoto, PanelOpacity: 62 } &&
                center.Scene.Background is ImageBrush && panel.PhotoChoice(center.Draft.UserBackdropId)?.IsChecked == true &&
                LocalBackdropStore.ValidId(center.Draft.UserBackdropId) && !Directory.Exists(storeFolder) &&
                File.ReadAllBytes(prefFile).SequenceEqual(before),
                "real Import button previews the selected local PNG and keeps the previously saved 62 percent");
            Click(center.CancelAppearance);
            require(center.Draft == previous && center.Scene.Background is LinearGradientBrush &&
                !Directory.Exists(storeFolder) && File.ReadAllBytes(prefFile).SequenceEqual(before),
                "Cancel abandons the imported draft without storing an image copy or changing preferences");
            Click(panel.ImportPhotoButton);
            string id = center.Draft.UserBackdropId;
            string savedFile = Path.Combine(storeFolder, id + ".png");
            panel.PanelOpacitySlider.Value = 25;
            require(center.ApplicationPaint.Background.Opacity == .25 && center.SidebarPaint.Background.Opacity < 1 &&
                Math.Abs(app.Widget.Card.PanelBase.Opacity - previous.Opacity) < .001 && app.Saved == previous &&
                center.Scene.Background is ImageBrush { ImageSource: BitmapSource { PixelWidth: 640, PixelHeight: 360 } } &&
                center.WidgetPreviewArea.Background == null,
                "25 percent is real panel opacity; main surface and sidebar share a backdrop without changing the desktop widget");
            using (var locked = new FileStream(prefFile, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Click(center.SaveAppearance);
                require(!File.Exists(savedFile) && app.Saved == previous && center.Hint.Text == L.T("Personalization.SaveFailed") &&
                    center.Scene.Background is ImageBrush,
                    "failed preference save rolls back the new file and keeps the image preview");
            }
            Click(center.SaveAppearance);
            var saved = store.Load().Options;
            string json = File.ReadAllText(prefFile);
            require(saved is { AppBackdrop: PanelBackdrop.LocalPhoto, PanelOpacity: 25 } && saved.UserBackdropId == id &&
                File.Exists(savedFile) && !json.Contains("fictional-private-photo", StringComparison.OrdinalIgnoreCase) &&
                JsonNode.Parse(json)!["Version"]!.GetValue<int>() == 7,
                "Save records only a canonical image copy and opaque identifier, never the source path or filename");
            File.Delete(source);
            app.InitializeBackdropFiles(profile);
            center.RestoreAppearanceDraft(new Preferences(preferences).Load().Options);
            require(center.Scene.Background is ImageBrush { ImageSource: BitmapSource { PixelWidth: 640 } } &&
                panel.MissingPhoto.Visibility == Visibility.Collapsed && panel.PhotoChoice(center.Draft.UserBackdropId)?.IsChecked == true,
                "a fresh local reader restores photo and opacity after the original is removed");
            VerifyOneBackdrop(center, require);
            center.PickBackdropPaths = _ => [bad];
            Click(panel.ImportPhotoButton);
            require(center.Hint.Text == L.T("Personalization.PhotoBatchFailed") && center.Draft.UserBackdropId == id &&
                File.Exists(savedFile) && center.Scene.Background is ImageBrush,
                "invalid photo data does not replace the current picture or corrupt the saved file");
            Click(panel.RemovePhotoButton);
            require(center.Draft.AppBackdrop == PanelBackdrop.WarmGlow && center.Draft.UserBackdropId.Length == 0 &&
                File.Exists(savedFile), "draft removal previews the temporary fallback without deleting the saved photo");
            var settings = center.PrepareSettings();
            settings.BehaviorTab.IsChecked = true;
            settings.Quiet.IsChecked = !saved.QuietStart;
            Click(settings.SaveSettings);
            require(store.Load().Options.UserBackdropId == id && File.Exists(savedFile) && center.Draft.UserBackdropId.Length == 0,
                "saving the actual Settings dialog does not commit an unsaved photo removal");
            Click(center.CancelAppearance);
            require(center.Draft.UserBackdropId == id && center.Scene.Background is ImageBrush &&
                store.Load().Options.QuietStart != saved.QuietStart,
                "Cancel restores the last saved photo, not unrelated settings");

            string moved = savedFile + ".fixture";
            File.Move(savedFile, moved);
            app.InitializeBackdropFiles(profile);
            center.RestoreAppearanceDraft(store.Load().Options);
            require(center.Scene.Background is RadialGradientBrush && panel.MissingPhoto.Visibility == Visibility.Visible &&
                panel.PhotoChoice(id)?.IsEnabled == true && store.Load().Options.UserBackdropId == id,
                "a missing local copy falls back without erasing preferences");
            File.WriteAllBytes(source, originalPixelsFile);
            center.PickBackdropPaths = _ => [source];
            Click(panel.ImportPhotoButton);
            require(center.Draft.UserBackdropId == id && !File.Exists(savedFile),
                "reimporting identical pixels keeps the same ID without mutating the missing saved copy during preview");
            Click(center.CancelAppearance);
            require(!File.Exists(savedFile) && center.Scene.Background is RadialGradientBrush &&
                panel.MissingPhoto.Visibility == Visibility.Visible,
                "cancel discards a pending repair even when its ID matches the originally saved missing photo");
            Click(panel.ImportPhotoButton);
            Click(center.SaveAppearance);
            require(File.Exists(savedFile) && store.Load().Options.UserBackdropId == id,
                "explicit Save can restore an identical missing photo rather than only fixing the live preview");
            File.Delete(moved);
            app.InitializeBackdropFiles(profile);
            center.RestoreAppearanceDraft(store.Load().Options);
            center.Width = 1020; center.Height = 750;
            center.ApplyNavigationWidth(1020);
            center.Body.ScrollToTop();
            panel.ThemePicker.SelectedIndex = (int)ThemeChoice.Dark;
            capture(center.ChromeRoot, 1020, 750, "091-continuous-photo-dark-25.png");
            CheckUsePhotoContrast(true);
            panel.SelectBackdrop(PanelBackdrop.CoolMist);
            CheckUsePhotoContrast(false);
            panel.SelectBackdrop(PanelBackdrop.LocalPhoto);
            app.SetLanguage("zh-CN");
            panel.ThemePicker.SelectedIndex = (int)ThemeChoice.Light;
            capture(center.ChromeRoot, 1020, 750, "091-continuous-photo-light-25-zh.png");
            CheckUsePhotoContrast(true);
            Click(center.CancelAppearance);

            var selected = app.UiPalette(center.Draft);
            panel.RefreshBackdropSamples(selected, highContrast: true);
            require(!panel.ImportPhotoButton.IsEnabled && panel.PhotoChoice(id)?.IsEnabled == false && !panel.PanelOpacitySlider.IsEnabled &&
                panel.HighContrastNotice.Visibility == Visibility.Visible && ToolTipService.GetShowsToolTipOnKeyboardFocus(panel.HighContrastNotice) == true,
                "simulated high contrast disables photo controls and exposes keyboard-friendly explanation");
            panel.RefreshBackdropSamples(selected, highContrast: false);
            Click(panel.RemovePhotoButton);
            Click(center.SaveAppearance);
            require(store.Load().Options.UserBackdropId.Length == 0 && center.Scene.Background is RadialGradientBrush && !File.Exists(savedFile),
                "saving the explicit Remove clears only the selected app-owned copy and switches to the built-in fallback");
            foreach (bool dark in new[] { false, true })
            foreach (var accent in Enum.GetValues<ColorSet>())
            {
                var palette = Themes.Resolve(dark ? ThemeChoice.Dark : ThemeChoice.Light, dark, accent);
                bool Legible(Color color) => new[] { palette.Text, palette.Muted, palette.Accent }.All(hex =>
                    PersonalizationPolicy.Contrast((Color)ColorConverter.ConvertFromString(hex), color) >= 4.5);
                var paint = PersonalizationPolicy.Paint(palette, PanelBackdrop.LocalPhoto, 25, false, fake);
                require(paint.Backdrop is ImageBrush && paint.Panel.Opacity == .25 && paint.Sidebar.Opacity < 1 &&
                    PersonalizationPolicy.PanelSampleColors(palette, PanelBackdrop.LocalPhoto, 25, false, fake).All(Legible) &&
                    PersonalizationPolicy.PanelSampleColors(palette, PanelBackdrop.LocalPhoto, 25, false, fake, sidebar: true).All(Legible),
                    $"{dark}/{accent}: body and sidebar keep contrast on photo extremes at true 25 percent opacity");
            }
            var high = PersonalizationPolicy.Paint(selected, PanelBackdrop.LocalPhoto, 25, true, fake);
            require(high.Backdrop is SolidColorBrush && high.Panel.Opacity == 1 && high.Sidebar.Opacity == 1,
                "simulated high contrast suppresses the photo and uses opaque app surfaces");
            require(panel.OpacityInfo.Focusable && ToolTipService.GetShowsToolTipOnKeyboardFocus(panel.OpacityInfo) == true &&
                Equals(panel.OpacityInfo.ToolTip, L.T("Personalization.OpacityHelp")) &&
                AutomationProperties.GetHelpText(panel.OpacityInfo) == L.T("Personalization.OpacityHelp"),
                "opacity explanation uses a native tooltip on pointer hover and keyboard focus, with accessible help text");
            VerifyGallery(app, center, panel, root, store, prefFile, storeFolder, bad, require, capture);

            void CheckUsePhotoContrast(bool chosen)
            {
                var trade = app.UiPalette(center.Draft);
                var tile = panel.PhotoChoice(id) ?? throw new InvalidDataException("No photo card");
                var label = (TextBlock)((StackPanel)tile.Content).Children[1];
                var font = label.Foreground as SolidColorBrush ?? throw new InvalidDataException("No visible photo label brush");
                var artwork = (center.Scene.Background as ImageBrush)?.ImageSource;
                require(tile.IsChecked == chosen &&
                    font.Color == (Color)ColorConverter.ConvertFromString(trade.Text) &&
                    PersonalizationPolicy.PanelSampleColors(trade, center.Draft.AppBackdrop, center.Draft.PanelOpacity, false, artwork)
                        .All(back => PersonalizationPolicy.Contrast(back, font.Color) >= 4.5),
                    $"the actual photo card label reads at 4.5:1 or more across panel colors (selected={chosen}, {trade.IsDark})");
            }
        }
        finally
        {
            center.PickBackdropPaths = null;
            app.ApplyPreferences(start);
            app.InitializeBackdropFiles(Path.Combine(root, "after-photo-fixture"));
            center.RestoreAppearanceDraft(start);
            center.ShowCalendar();
            center.Width = windowWidth; center.Height = windowHeight;
            center.ApplyNavigationWidth(windowWidth);
            app.SetLanguage(language);
        }
    }

    private static void VerifyGallery(App app, ControlCenter center, PersonalizationPanel panel, string root, Preferences store,
        string prefFile, string storeFolder, string bad, Action<bool, string> require, Action<FrameworkElement,int,int,string> capture)
    {
        var original = store.Load().Options;
        string Make(int variant)
        {
            string path = Path.Combine(root, "fictional-gallery-source-" + variant + ".png");
            CreatePhoto(path, variant);
            return path;
        }
        var files = Enumerable.Range(1, 9).Select(Make).ToArray();
        var ids = files.Select(f => LocalBackdropStore.Prepare(f).Id).ToArray();
        var sourceBytes = File.ReadAllBytes(files[0]);
        center.PickBackdropPaths = _ => [files[0], bad, files[1]];
        Click(panel.ImportPhotoButton);
        require(center.Draft == original && center.Hint.Text == L.T("Personalization.PhotoBatchFailed") &&
            panel.PhotoChoice(ids[0]) == null, "one invalid file leaves the entire multi-selection untouched");
        center.PickBackdropPaths = _ => files;
        Click(panel.ImportPhotoButton);
        require(center.Draft == original && center.Hint.Text == L.T("Personalization.PhotoGalleryFull", 8),
            "choosing more than eight files is rejected before preparing or displaying a partial album");

        center.PickBackdropPaths = _ => [files[0], files[1], files[0]];
        Click(panel.ImportPhotoButton);
        require(center.Draft.UserBackdropId == ids[0] &&
            BackdropGalleryPolicy.Ids(center.Draft.BackdropGallery).SequenceEqual(ids[..2]) &&
            center.Scene.Background is ImageBrush && panel.PhotoChoice(ids[0])?.IsChecked == true &&
            panel.PhotoChoice(ids[1])?.IsChecked == false &&
            store.Load().Options == original && !File.Exists(Path.Combine(storeFolder, ids[0] + ".png")),
            "actual Import button drafts two independent swatch cards, deduplicates identical content and makes no writes");
        SelectPhoto(ids[1]);
        require(center.Draft.UserBackdropId == ids[1] && store.Load().Options == original, "actual second radio card previews its photo without saving");
        byte[] previous = File.ReadAllBytes(prefFile);
        using (var locked = new FileStream(prefFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Click(center.SaveAppearance);
            require(!File.Exists(Path.Combine(storeFolder, ids[0] + ".png")) &&
                !File.Exists(Path.Combine(storeFolder, ids[1] + ".png")) &&
                center.Draft.UserBackdropId == ids[1] && center.Hint.Text == L.T("Personalization.SaveFailed"),
                "failure writing preferences rolls back every newly installed gallery file and keeps both draft cards");
        }
        require(File.ReadAllBytes(prefFile).SequenceEqual(previous), "failed gallery save leaves prior preferences byte-for-byte");
        Click(center.SaveAppearance);
        var saved = store.Load().Options;
        string json = File.ReadAllText(prefFile);
        require(saved.UserBackdropId == ids[1] && BackdropGalleryPolicy.Ids(saved.BackdropGallery).SequenceEqual(ids[..2]) &&
            JsonNode.Parse(json)!["Version"]!.GetValue<int>() == 8 && !json.Contains("fictional-gallery-source") &&
            ids[..2].All(id => File.Exists(Path.Combine(storeFolder,id + ".png"))),
            "multi-photo write stores only opaque IDs, photographs live below the profile, and active card persists");
        app.InitializeBackdropFiles(Path.GetDirectoryName(storeFolder)!);
        center.RestoreAppearanceDraft(new Preferences(Path.GetDirectoryName(prefFile)!).Load().Options);
        require(panel.PhotoChoice(ids[1])?.IsChecked == true && panel.PhotoChoice(ids[0])?.IsChecked == false,
            "a new profile reader restores active choice and inactive photo card after reopening");
        SelectPhoto(ids[0]);
        Click(center.SaveAppearance);
        require(store.Load().Options.UserBackdropId == ids[0] && File.Exists(Path.Combine(storeFolder,ids[1] + ".png")),
            "saving a switch never deletes the previously displayed photo");
        SelectPhoto(ids[1]);
        Click(panel.RemovePhotoButton);
        require(panel.PhotoChoice(ids[1]) == null && panel.PhotoChoice(ids[0]) != null &&
            center.Draft.AppBackdrop == PanelBackdrop.WarmGlow && File.Exists(Path.Combine(storeFolder,ids[1] + ".png")),
            "Remove selected picture previews the fallback and hides only its card, without deleting before Save");
        Click(center.CancelAppearance);
        require(panel.PhotoChoice(ids[1])?.IsChecked == false && panel.PhotoChoice(ids[0])?.IsChecked == true &&
            File.Exists(Path.Combine(storeFolder,ids[1] + ".png")), "Cancel restores both saved cards in order and restores the active photo");
        SelectPhoto(ids[0]);
        Click(panel.RemovePhotoButton);
        Click(center.SaveAppearance);
        require(panel.PhotoChoice(ids[0]) == null && panel.PhotoChoice(ids[1]) != null &&
            !File.Exists(Path.Combine(storeFolder,ids[0] + ".png")) && File.Exists(Path.Combine(storeFolder,ids[1] + ".png")) &&
            File.ReadAllBytes(files[0]).SequenceEqual(sourceBytes),
            "saving Remove deletes only the selected app-owned file, not its original or another card");
        require(JsonNode.Parse(File.ReadAllText(prefFile))!["Version"]!.GetValue<int>() == 7 &&
            store.Load().Options is { AppBackdrop: PanelBackdrop.WarmGlow, UserBackdropId.Length: 0 } old && old.BackdropGallery == ids[1],
            "old version 7 single-image record with built-in background restores an inactive reusable card");
        SelectPhoto(ids[1]);
        require(center.Scene.Background is ImageBrush, "legacy inactive single photo card is directly reusable");

        center.PickBackdropPaths = _ => [files[0], .. files[2..8]];
        Click(panel.ImportPhotoButton);
        require(BackdropGalleryPolicy.Ids(center.Draft.BackdropGallery).Length == 8,
            "up to eight unique pictures may occupy real swatch cards in the draft");
        string full = center.Draft.BackdropGallery;
        center.PickBackdropPaths = _ => [files[8]];
        Click(panel.ImportPhotoButton);
        require(center.Draft.BackdropGallery == full && center.Hint.Text == L.T("Personalization.PhotoGalleryFull", 8) &&
            panel.PhotoChoice(ids[8]) == null,
            "a full album rejects a ninth unique picture without touching existing cards");

        foreach (var language in L.Languages)
        {
            app.SetLanguage(language.Code);
            center.Width = 520;
            center.ApplyNavigationWidth(520);
            center.Scene.Measure(new Size(520, 675));
            center.Scene.Arrange(new Rect(0, 0, 520, 675));
            var first = panel.PhotoChoice(ids[1])!;
            var last = panel.PhotoChoice(ids[7])!;
            require(panel.BackdropChoices.Children.Count == 11 && first.Template == panel.PlainBackdropChoice.Template &&
                last.Focusable && first.ActualWidth is > 85 and < 165 && last.ActualHeight > 45 &&
                AutomationProperties.GetName(first) == L.T("Personalization.PhotoSlot", "1") &&
                !L.T("Personalization.ImportPhotos").StartsWith("Personalization.", StringComparison.Ordinal),
                $"{language.Code}: 520 DIP gallery wraps eleven keyed, readable cards without duplicating the built-in style");
        }
        app.SetLanguage("zh-CN");
        center.Width = 1020; center.Height = 760;
        center.ApplyNavigationWidth(1020);
        center.Body.ScrollToTop();
        capture(center.ChromeRoot, 1020, 760, "091-photo-gallery-zh.png");
        Click(center.CancelAppearance);
        require(BackdropGalleryPolicy.Ids(center.Draft.BackdropGallery).SequenceEqual(new[] { ids[1] }) &&
            panel.PhotoChoice(ids[7]) == null, "canceling an eight-card draft leaves the saved single-image gallery untouched");

        void SelectPhoto(string id)
        {
            var radio = panel.PhotoChoice(id) ?? throw new InvalidDataException("Missing expected photo card");
            var peer = new System.Windows.Automation.Peers.RadioButtonAutomationPeer(radio);
            var select = (System.Windows.Automation.Provider.ISelectionItemProvider?)
                peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem);
            (select ?? throw new InvalidDataException("Photo card is not keyboard-selectable")).Select();
        }
    }

    private static void VerifyOneBackdrop(ControlCenter center, Action<bool, string> require)
    {
        var scene = center.Scene;
        var panel = center.PersonalizationPage;
        double priorWidth = center.Width, priorHeight = center.Height;
        try
        {
            foreach (var (width, dpi, percent) in new[] { (1120, 96, 25), (1020, 144, 75), (520, 144, 25), (1120, 96, 100) })
            {
                const int height = 680;
                center.Width = width;
                center.Height = height;
                center.ApplyNavigationWidth(width);
                panel.PanelOpacitySlider.Value = percent;
                var frame = center.ChromeRoot;
                frame.InvalidateMeasure();
                frame.InvalidateArrange();
                frame.Measure(new Size(width, height));
                frame.Arrange(new Rect(0, 0, width, height));
                // Do not let UpdateLayout reapply the previous detached Window viewport.
                var origin = scene.TranslatePoint(new Point(), frame);
                var photo = (ImageBrush)scene.Background;
                var scrim = (SolidColorBrush)center.SceneScrim.Background;
                var sidePaint = (SolidColorBrush)center.SidebarPaint.Background;
                var appPaint = (SolidColorBrush)center.ApplicationPaint.Background;
                bool wide = width >= 900;
                require(Math.Abs(scene.RenderSize.Width - width) <= 1 && FindPhotoPainters(scene, photo.ImageSource) == 1 &&
                    center.WidgetPreviewArea.Background == null && ((Panel)panel.SampleSurface.Parent).Background == null &&
                    center.WidgetPreviewArea.Visibility == (wide ? Visibility.Visible : Visibility.Collapsed) &&
                    Grid.GetColumnSpan(center.ApplicationPaint) == (wide ? 1 : 2) &&
                    Math.Abs(appPaint.Opacity - percent / 100d) < .001,
                    $"one root photo and unchanged panel alpha at {width} DIP, {dpi} DPI render and {percent} percent (actual width {scene.RenderSize.Width}; widget {center.WidgetPreviewArea.Visibility}; span {Grid.GetColumnSpan(center.ApplicationPaint)})");

                int pixelWidth = (int)Math.Round(width * dpi / 96d);
                int pixelHeight = (int)Math.Round(height * dpi / 96d);
                var actual = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
                actual.Render(frame);
                var reference = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen())
                {
                    var bounds = new Rect(origin, scene.RenderSize);
                    drawing.DrawRectangle(photo, null, bounds);
                    drawing.DrawRectangle(scrim, null, bounds);
                }
                reference.Render(visual);

                int seam = (int)Math.Round(center.SidebarColumn.ActualWidth);
                int second = (int)Math.Round(center.WidgetPreviewArea.TranslatePoint(new Point(), scene).X);
                int paintEnd = (int)Math.Round(center.ApplicationPaint.TranslatePoint(new Point(), scene).X +
                    center.ApplicationPaint.ActualWidth);
                Match(10, 14, sidePaint, "left sidebar");
                Match(seam - 9, 14, sidePaint, "before first seam");
                Match(seam + 15, 14, appPaint, "after first seam");
                if (wide)
                {
                    Match(paintEnd - 22, 14, appPaint, "before widget column");
                    Match(second + 22, 14, null, "after widget column");
                    Match(width - 20, 14, null, "far right of widget column");
                }
                else Match(paintEnd - 22, 14, appPaint, "right edge in compact single-panel mode");

                void Match(int x, int y, SolidColorBrush? tint, string location)
                {
                    int px = (int)((origin.X + x) * dpi / 96d), py = (int)((origin.Y + y) * dpi / 96d);
                    Color art = Pixel(reference, px, py);
                    Color expected = tint == null ? art : PersonalizationPolicy.Blend(art, tint.Color, tint.Opacity);
                    Color got = Pixel(actual, px, py);
                    int delta = Math.Max(Math.Abs(expected.R - got.R),
                        Math.Max(Math.Abs(expected.G - got.G), Math.Abs(expected.B - got.B)));
                    require(got.A == 255 && delta <= 5, $"shared crop pixels match {location} at {width} DIP / {dpi} DPI / {percent} percent (sample {x},{y}; panel ends {paintEnd}; widget starts {second}; expected {expected}, found {got})");
                }
            }
        }
        finally
        {
            center.Width = priorWidth;
            center.Height = priorHeight;
            center.ApplyNavigationWidth(priorWidth);
            panel.PanelOpacitySlider.Value = 25;
        }

        static Color Pixel(BitmapSource bitmap, int x, int y)
        {
            byte[] data = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), data, 4, 0);
            return Color.FromArgb(data[3], data[2], data[1], data[0]);
        }
    }

    private static int FindPhotoPainters(DependencyObject visual, ImageSource expected)
    {
        var background = visual switch { Panel p => p.Background, Border b => b.Background, Control c => c.Background, _ => null };
        int count = background is ImageBrush image && ReferenceEquals(image.ImageSource, expected) ||
            visual is Image control && ReferenceEquals(control.Source, expected) ? 1 : 0;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            count += FindPhotoPainters(VisualTreeHelper.GetChild(visual, i), expected);
        return count;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static BitmapSource CreatePhoto(string location, int variant = 0)
    {
        const int w = 640, h = 360;
        byte[] rgba = new byte[w*h*4];
        for (int y=0; y<h; y++)
        for (int x=0; x<w; x++)
        {
            int i = (y*w+x)*4;
            rgba[i] = (byte)(x < 320 ? 25+y*2/5 : 120+x/5);
            rgba[i+1] = (byte)(14+x/4);
            rgba[i+2] = (byte)(x < 320 ? 235-y/3 : 25+y/4);
            // A slanted line and an off-center vertical ruler make per-column crop/reset easy to spot.
            if (Math.Abs(y - (42 + x / 4)) < 5 || (x >= 431 && x < 441 && y > 30 && y < 295))
            {
                rgba[i] = 47; rgba[i+1] = 238; rgba[i+2] = 125;
            }
            if (variant > 0 && y < 38 + variant * 7 && x > 240) rgba[i+1] = (byte)(20 + variant * 23);
            rgba[i+3] = 255;
        }
        var picture = BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,rgba,w*4);
        picture.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(location);
        encoder.Save(file);
        return picture;
    }
}

