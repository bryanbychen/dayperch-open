// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;
using Microsoft.Win32;

namespace Dayperch.App;

public partial class App
{
    internal string BackupSource => _folder;
}

internal sealed class BackupWindow : Window
{
    private const string Extension = ".dayperch-backup";
    private BackupPack.Pack? _pack;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _restore;

    internal BackupWindow(Window owner, string source)
    {
        Owner = owner;
        Title = L.T("Backup.Open");
        Width = Math.Min(540, SystemParameters.WorkArea.Width);
        Height = Math.Min(520, SystemParameters.WorkArea.Height);
        ResizeMode = ResizeMode.NoResize;

        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Text");
        var body = new StackPanel { Margin = new(20) };
        var frame = new Grid();
        var caption = new WindowCaption();
        frame.RowDefinitions.Add(new() { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        frame.RowDefinitions.Add(new() { Height = GridLength.Auto });
        frame.Children.Add(caption);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        frame.Children.Add(scroll);
        Content = frame;
        caption.Attach(this, frame);

        body.Children.Add(new TextBlock { Text = L.T("Backup.Explain"), TextWrapping = TextWrapping.Wrap });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var footer = new StackPanel();
        _status.Margin = new Thickness(0, 0, 0, 6);
        footer.Children.Add(new ScrollViewer { Content = _status, MaxHeight = 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        footer.Children.Add(actions);
        var footerBorder = new Border { Child = footer };
        footerBorder.SetResourceReference(StyleProperty, "DialogFooter");
        AutomationProperties.SetAutomationId(footerBorder, "DialogActions");
        Grid.SetRow(footerBorder, 2);
        frame.Children.Add(footerBorder);

        body.Children.Add(new TextBlock { Text = L.T("Locales.RestoreSafely"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 14, 0, 4) });
        if (!string.IsNullOrWhiteSpace(source))
        {
            var profile = new TextBox { Text = source, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(profile, L.T("Backup.Profile"));
            body.Children.Add(profile);
        }
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        Add("Backup.Export", () => Export(source)).SetResourceReference(StyleProperty, "Primary");
        Add("Backup.Inspect", Inspect);
        _restore = Add("Backup.Restore", Restore);
        _restore.IsEnabled = false;
        Add("Backup.Close", Close).IsCancel = true;

        Button Add(string key, Action run)
        {
            var button = new Button { Content = L.T(key), MinHeight = 34, Margin = new(0, 0, 8, 8), Padding = new(9, 4, 9, 4) };
            button.Click += (_, _) =>
            {
                try { run(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or JsonException or ArgumentException or FormatException)
                {
                    _status.Text = L.T("Backup.Failed");
                }
            };
            actions.Children.Add(button);
            return button;
        }
    }

    private static string Filter => L.T("Backup.Type") + " (*" + Extension + ")|*" + Extension;

    private void Export(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return;
        var picker = new SaveFileDialog { Filter = Filter, DefaultExt = Extension, FileName = "Dayperch" + Extension, OverwritePrompt = false };
        if (picker.ShowDialog(this) != true) return;
        BackupPack.Export(source, picker.FileName);
        _status.Text = L.T("Backup.Exported");
    }

    private void Inspect()
    {
        _pack = null;
        _restore.IsEnabled = false;
        _status.Text = "";
        var picker = new OpenFileDialog { Filter = Filter, CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        _pack = BackupPack.Inspect(picker.FileName);
        _status.Text = L.T(_pack.HasSettings && _pack.HasPlans ? "Backup.Both" : _pack.HasPlans ? "Backup.Plans" : "Backup.Settings");
        _restore.IsEnabled = true;
    }

    private void Restore()
    {
        if (_pack == null) return;
        var picker = new OpenFolderDialog { Title = L.T("Backup.Folder") };
        if (picker.ShowDialog(this) != true) return;
        string output = Path.Combine(picker.FolderName, "Dayperch-Recovered");
        if (MessageBox.Show(this, L.T("Backup.Confirm", output), Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        BackupPack.Restore(_pack, output);
        _status.Text = L.T("Backup.Restored", output);
    }
}
