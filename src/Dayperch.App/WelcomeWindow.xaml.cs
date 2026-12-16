// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class WelcomeWindow : Window
{
    private static readonly (string Title, string Description)[] Steps =
    [
        ("Intro.CalendarTitle", "Intro.CalendarText"),
        ("Intro.StyleTitle", "Intro.StyleText"),
        ("Intro.MoveTitle", "Intro.MoveText")
    ];

    private readonly string _folder;
    private int _index;
    private bool _wasVisible;

    internal WelcomeWindow(string folder)
    {
        _folder = folder;
        InitializeComponent();
        Width = Math.Min(500, SystemParameters.WorkArea.Width);
        Height = Math.Min(500, SystemParameters.WorkArea.Height);
        WelcomeCaption.Attach(this, Sheet);
        LanguagePicker.ItemsSource = L.Languages;
        LanguagePicker.SelectedValuePath = nameof(L.LanguageOption.Code);
        LanguagePicker.SelectedValue = L.Code;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
        LanguagePicker.SelectionChanged += (_, _) =>
        {
            if (LanguagePicker.SelectedValue is not string code || code == L.Code) return;
            ((App)Application.Current).SetLanguage(code);
            Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
            ShowStep(_index);
        };
        IsVisibleChanged += (_, _) => _wasVisible |= IsVisible;
        ShowStep(0);
    }

    private static string Marker(string folder) => Path.Combine(folder, "welcome.dismissed");

    internal static bool ShouldShow(string folder) => !File.Exists(Marker(folder));

    internal static void Remember(string folder, bool dismissed)
    {
        string path = Marker(folder);
        if (dismissed)
        {
            Directory.CreateDirectory(folder);
            using var marker = File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        }
        else if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    internal void ShowStep(int index)
    {
        if ((uint)index >= Steps.Length) return;
        _index = index;
        StepScroll.ScrollToTop();
        StepNumber.Text = $"{index + 1} / {Steps.Length}";
        Heading.Text = L.T(Steps[index].Title);
        Description.Text = L.T(Steps[index].Description);
        for (int i = 0; i < Steps.Length; i++)
        {
            Illustrations.Children[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            Progress.Children[i].Opacity = i <= index ? 1 : .2;
        }
        bool last = index == Steps.Length - 1;
        BackButton.Visibility = index == 0 ? Visibility.Hidden : Visibility.Visible;
        SkipButton.Visibility = last ? Visibility.Hidden : Visibility.Visible;
        NextButton.Content = L.T(last ? "Intro.Finish" : "Intro.Next");
    }

    private void Back(object sender, RoutedEventArgs e) => ShowStep(_index - 1);
    private void Skip(object sender, RoutedEventArgs e) => Close();

    private void Next(object sender, RoutedEventArgs e)
    {
        if (_index == Steps.Length - 1) Close();
        else ShowStep(_index + 1);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || LanguagePicker.IsDropDownOpen ||
            (LanguagePicker.IsKeyboardFocusWithin && e.Key != Key.Escape)) return;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.Left:
            case Key.Right:
                e.Handled = true;
                ShowStep(_index + (e.Key == Key.Left ? -1 : 1));
                break;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // Measuring the sheet for an offline preview must not dismiss the real guide.
        if (_wasVisible)
        {
            try { Remember(_folder, Dismiss.IsChecked == true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                new LocalDiagnostics(_folder).Record(Fault.SavePreferences, error);
            }
        }
        base.OnClosed(e);
    }
}
