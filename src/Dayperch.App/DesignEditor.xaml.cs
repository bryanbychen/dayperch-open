// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

// The quick editor and the full settings dialog use the same controls and defaults.
internal partial class DesignEditor : UserControl
{
    private bool _updating = true;
    private (string Saved, string? Shown) _cjk, _latin;
    internal event Action? DraftChanged;

    public DesignEditor()
    {
        InitializeComponent();
        Cjk.ItemsSource = Appearance.Available("Microsoft YaHei UI", "Microsoft YaHei", "SimSun", "SimHei", "DengXian", "KaiTi", "Noto Sans CJK SC");
        Latin.ItemsSource = Appearance.Available("Segoe UI", "Segoe UI Variable", "Arial", "Verdana", "Georgia", "Consolas", "Calibri");
    }

    internal void ShowLayout(bool layout)
    {
        Widgets.Visibility = Dimensions.Visibility = Spacing.Visibility = layout ? Visibility.Visible : Visibility.Collapsed;
        Transparency.Visibility = Typography.Visibility = layout ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ResetTo(Options options)
    {
        _updating = true;
        Cjk.SelectedItem = options.Cjk;
        Latin.SelectedItem = options.Latin;
        if (Cjk.SelectedIndex < 0) Cjk.SelectedIndex = 0;
        if (Latin.SelectedIndex < 0) Latin.SelectedIndex = 0;
        _cjk = (options.Cjk, Cjk.SelectedItem as string);
        _latin = (options.Latin, Latin.SelectedItem as string);
        Alpha.Value = options.Opacity * 100;
        WidgetSwitch.IsChecked = options.Visible;
        Compact.IsChecked = options.Compact;
        CardW.Value = options.CardWidth;
        CardH.Value = options.CardHeight;
        Roundness.Value = options.Radius;
        TypeSize.Value = options.TextSize;
        Leading.Value = options.LineGap;
        _updating = false;
        UpdateLabels();
    }

    internal Options Read(Options basis) => basis with
    {
        Cjk = ReadFamily(Cjk, _cjk, basis.Cjk), Latin = ReadFamily(Latin, _latin, basis.Latin),
        Opacity = Alpha.Value / 100, Radius = (int)Roundness.Value, CardWidth = (int)CardW.Value, CardHeight = (int)CardH.Value,
        TextSize = (int)TypeSize.Value, LineGap = (int)Leading.Value, Visible = WidgetSwitch.IsChecked == true,
        Compact = Compact.IsChecked == true
    };

    private static string ReadFamily(ComboBox picker, (string Saved, string? Shown) original, string fallback)
    {
        var selected = picker.SelectedItem as string;
        // Do not replace a saved widget font simply because it isn't installed here.
        return selected == original.Shown && original.Saved != null ? original.Saved : selected ?? fallback;
    }

    internal void UpdateLabels()
    {
        AlphaValue.Text = $"{Alpha.Value:0}%";
        CardWValue.Text = CardW.Value.ToString("0");
        CardH.IsEnabled = Compact.IsChecked != true;
        CardH.Opacity = CardH.IsEnabled ? 1 : .35;
        CardHValue.Text = CardH.IsEnabled ? CardH.Value.ToString("0") : L.T("Shell.Auto");
        TypeSizeValue.Text = TypeSize.Value.ToString("0");
        LeadingValue.Text = Leading.Value.ToString("0");
        RoundnessValue.Text = Roundness.Value.ToString("0");
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        UpdateLabels();
        DraftChanged?.Invoke();
    }
}
