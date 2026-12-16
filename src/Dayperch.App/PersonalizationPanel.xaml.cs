// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dayperch.Core;

namespace Dayperch.App;

public partial class PersonalizationPanel : UserControl
{
    private sealed record Choice<T>(T Value, string Label)
    {
        // The shared ComboBox paints its selected value through ComboBox.Text.
        public override string ToString() => Label;
    }
    private static readonly DependencyProperty BackdropHighContrastProperty = DependencyProperty.Register(
        nameof(BackdropHighContrast), typeof(bool), typeof(PersonalizationPanel), new PropertyMetadata(false));

    public bool BackdropHighContrast => (bool)GetValue(BackdropHighContrastProperty);

    private bool _resetting;
    private (Palette Palette, bool HighContrast)? _lastBackdropSamples;
    private Options _last = new();
    private string _photoId = "";
    private string _gallery = "";
    private readonly Dictionary<string, RadioButton> _cards = new();
    private readonly Dictionary<string, BitmapSource?> _thumbnails = new();
    internal Func<string, BitmapSource?>? ResolvePhotoThumbnail { get; set; }
    internal RadioButton? PhotoChoice(string id) => _cards.GetValueOrDefault(id);
    internal event Action? DraftChanged;
    internal event Action? ImportPhotoRequested;
    internal event Action<string>? RemovePhotoRequested;

    public PersonalizationPanel()
    {
        InitializeComponent();
        foreach (var picker in new[] { ThemePicker, AccentPicker, FontPicker, SizePicker })
            picker.SelectionChanged += (_, _) => Changed();
        foreach (var choice in new[] { PlainBackdropChoice, WarmGlowBackdropChoice, CoolMistBackdropChoice })
            choice.Checked += (_, _) => Changed();
        ImportPhotoButton.Click += (_, _) => { if (!BackdropHighContrast) ImportPhotoRequested?.Invoke(); };
        RemovePhotoButton.Click += (_, _) => { if (_photoId.Length != 0) RemovePhotoRequested?.Invoke(_photoId); };
        PanelOpacitySlider.ValueChanged += (_, _) => Changed();
        ResetPreferences.Click += (_, _) =>
        {
            var before = Read(_last);
            ResetTo(before with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust, AppBackdrop = BackdropHighContrast ? before.AppBackdrop : PersonalizationPolicy.PreviewDefaultBackdrop,
                PanelOpacity = BackdropHighContrast ? before.PanelOpacity : PersonalizationPolicy.PreviewDefaultOpacity, InterfaceFont = "", InterfaceTextSize = 14 });
            Changed();
        };
    }

    private void Changed()
    {
        if (_resetting) return;
        _last = Read(_last);
        _photoId = _last.UserBackdropId;
        UpdateLabels();
        DraftChanged?.Invoke();
    }

    private void UpdateLabels()
    {
        ImportPhotoButton.IsEnabled = !BackdropHighContrast;
        RemovePhotoButton.Visibility = _photoId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RemovePhotoButton.IsEnabled = !BackdropHighContrast;
        MissingPhoto.Visibility = !BackdropHighContrast && _photoId.Length > 0 && _thumbnails.GetValueOrDefault(_photoId) == null ? Visibility.Visible : Visibility.Collapsed;
        OpacityValue.Text = (_last.PanelOpacity / 100d).ToString("P0", L.Culture);
        FontFallback.Visibility = _last.InterfaceFont.Length > 0 &&
            PersonalizationPolicy.EffectiveFont(L.Code, _last.InterfaceFont) == null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal Options Read(Options existing) => existing with
    {
        Choice = (ThemePicker.SelectedItem as Choice<ThemeChoice>)?.Value ?? existing.Choice,
        Colors = (AccentPicker.SelectedItem as Choice<ColorSet>)?.Value ?? existing.Colors,
        UserBackdropId = _cards.GetValueOrDefault(_photoId)?.IsChecked == true ? _photoId : "",
        BackdropGallery = _gallery,
        AppBackdrop = _cards.GetValueOrDefault(_photoId)?.IsChecked == true ? PanelBackdrop.LocalPhoto :
            WarmGlowBackdropChoice.IsChecked == true ? PanelBackdrop.WarmGlow :
            CoolMistBackdropChoice.IsChecked == true ? PanelBackdrop.CoolMist : PanelBackdrop.Plain,
        InterfaceFont = (FontPicker.SelectedItem as Choice<string>)?.Value ?? existing.InterfaceFont,
        InterfaceTextSize = (SizePicker.SelectedItem as Choice<int>)?.Value ?? existing.InterfaceTextSize,
        PanelOpacity = (int)Math.Round(PanelOpacitySlider.Value)
    };

    internal void SelectBackdrop(PanelBackdrop design) => (design switch
    {
        PanelBackdrop.LocalPhoto => PhotoChoice(_photoId) ?? _cards.Values.FirstOrDefault() ?? WarmGlowBackdropChoice,
        PanelBackdrop.WarmGlow => WarmGlowBackdropChoice,
        PanelBackdrop.CoolMist => CoolMistBackdropChoice,
        _ => PlainBackdropChoice
    }).IsChecked = true;

    internal void InvalidatePhotoThumbnails()
    {
        _thumbnails.Clear();
        RefreshPhotoCards();
    }

    internal void RefreshPhotoCards()
    {
        var ids = BackdropGalleryPolicy.Ids(_gallery);
        foreach (var stale in _cards.Keys.Where(key => !ids.Contains(key)).ToArray())
        {
            BackdropChoices.Children.Remove(_cards[stale]);
            _cards.Remove(stale);
            _thumbnails.Remove(stale);
        }

        int index = 0;
        foreach (string id in ids)
        {
            if (!_cards.TryGetValue(id, out var tile))
            {
                var sample = new Border { Height = 35, CornerRadius = new CornerRadius(5),
                    BorderThickness = new Thickness(1), IsHitTestVisible = false };
                sample.SetResourceReference(Border.BorderBrushProperty, "Border");
                var caption = new TextBlock { Style = (Style)Resources["BackdropTitle"],
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
                var content = new StackPanel();
                content.Children.Add(sample);
                content.Children.Add(caption);
                tile = new RadioButton { GroupName = "PanelBackdrops", Template = (ControlTemplate)Resources["BackdropChoiceTemplate"],
                    Content = content, Margin = new Thickness(0, 0, 5, 0) };
                tile.Checked += (_, _) => { if (!_resetting) { _photoId = id; Changed(); } };
                _cards.Add(id, tile);
                BackdropChoices.Children.Add(tile);
            }
            int position = 3 + index; // The built-in cards are the first three elements.
            if (BackdropChoices.Children.IndexOf(tile) != position)
            {
                BackdropChoices.Children.Remove(tile);
                BackdropChoices.Children.Insert(position, tile);
            }
            var parts = (StackPanel)tile.Content;
            string label = L.T("Personalization.PhotoSlot", (++index).ToString(L.Culture));
            ((TextBlock)parts.Children[1]).Text = label;
            AutomationProperties.SetName(tile, label);
            if (!BackdropHighContrast && _thumbnails.GetValueOrDefault(id) == null)
                _thumbnails[id] = ResolvePhotoThumbnail?.Invoke(id);
            var thumb = _thumbnails.GetValueOrDefault(id);
            tile.IsEnabled = !BackdropHighContrast;
            var preview = (Border)parts.Children[0];
            if (!BackdropHighContrast && thumb != null)
                preview.Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill };
            else
                preview.SetResourceReference(Border.BackgroundProperty, "Tint");
            tile.ToolTip = !BackdropHighContrast && thumb == null ? L.T("Personalization.MissingPhoto") : label;
        }
        UpdateLabels();
    }

    internal void ApplyPhotos(string gallery, string selectedId)
    {
        _resetting = true;
        try
        {
            _gallery = gallery;
            _photoId = selectedId;
            _thumbnails.Remove(selectedId);
            RefreshPhotoCards();
            SelectBackdrop(PanelBackdrop.LocalPhoto);
        }
        finally { _resetting = false; }
        Changed();
    }

    internal void RemovePhoto(string id)
    {
        if (BackdropHighContrast || id.Length == 0 || !_cards.ContainsKey(id)) return;
        bool restoreFocus = RemovePhotoButton.IsKeyboardFocusWithin || _cards[id].IsKeyboardFocusWithin;
        _resetting = true;
        try
        {
            _gallery = BackdropGalleryPolicy.Encode(BackdropGalleryPolicy.Ids(_gallery).Where(key => key != id));
            if (_photoId == id)
            {
                _photoId = "";
                SelectBackdrop(PersonalizationPolicy.PreviewDefaultBackdrop);
            }
            RefreshPhotoCards();
        }
        finally { _resetting = false; }
        Changed();
        if (restoreFocus) WarmGlowBackdropChoice.Focus();
    }

    internal void RefreshBackdropSamples(Palette palette, bool highContrast)
    {
        if (_lastBackdropSamples == (palette, highContrast)) return;
        _lastBackdropSamples = (palette, highContrast);
        PlainBackdropChoice.IsEnabled = WarmGlowBackdropChoice.IsEnabled = CoolMistBackdropChoice.IsEnabled =
            PanelOpacitySlider.IsEnabled = !highContrast;
        HighContrastNotice.Visibility = highContrast ? Visibility.Visible : Visibility.Collapsed;
        SetValue(BackdropHighContrastProperty, highContrast);
        RefreshPhotoCards();
        PlainBackdropSample.Background = PersonalizationPolicy.Backgrounds(palette, PanelBackdrop.Plain, 100, highContrast).Backdrop;
        WarmGlowBackdropSample.Background = PersonalizationPolicy.Backgrounds(palette, PanelBackdrop.WarmGlow, 100, highContrast).Backdrop;
        CoolMistBackdropSample.Background = PersonalizationPolicy.Backgrounds(palette, PanelBackdrop.CoolMist, 100, highContrast).Backdrop;
    }

    internal void RefreshLanguage() => ResetTo(Read(_last));

    internal void ResetTo(Options options)
    {
        _resetting = true;
        try
        {
            _last = options;
            _gallery = options.BackdropGallery;
            _photoId = options.UserBackdropId;
            static void Bind<T>(ComboBox picker, IEnumerable<Choice<T>> list, T value)
            {
                var choices = list.ToArray();
                picker.ItemsSource = choices;
                picker.SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value));
            }
            static IEnumerable<Choice<T>> Named<T>() where T : struct, Enum =>
                Enum.GetValues<T>().Select(x => new Choice<T>(x, L.T("Personalization." + x)));
            Bind(ThemePicker, Named<ThemeChoice>(), options.Choice);
            Bind(AccentPicker, Named<ColorSet>(), options.Colors);
            RefreshPhotoCards();
            SelectBackdrop(options.AppBackdrop);
            var fonts = PersonalizationPolicy.FontChoices.Select(f => new Choice<string>(f.Name, f.Name.Length == 0
                ? L.T("Personalization.FollowLanguage") : f.Name + " · " + L.T(f.Languages))).ToList();
            if (!fonts.Any(f => f.Value.Length == 0)) fonts.Insert(0, new("", L.T("Personalization.FollowLanguage")));
            if (options.InterfaceFont.Length > 0 && !fonts.Any(f => f.Value == options.InterfaceFont))
                fonts.Add(new(options.InterfaceFont, options.InterfaceFont + " · " + L.T("Personalization.NotInstalled")));
            Bind(FontPicker, fonts, options.InterfaceFont);
            Bind(SizePicker, Enumerable.Range(13, 6).Select(i => new Choice<int>(i, i.ToString(L.Culture))), options.InterfaceTextSize);
            PanelOpacitySlider.Value = options.PanelOpacity;
            UpdateLabels();
        }
        finally { _resetting = false; }
    }
}
