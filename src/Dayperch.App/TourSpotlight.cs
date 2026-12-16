// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Dayperch.App;

internal sealed record TourCard(string Title, string Body, string Progress, string Back, string Skip, string Exit, string Next,
    bool CanGoBack = true, bool ShowNext = true);

/// <summary>Place last in an overlay grid. Its only hit-test gap is the target's real bounds.</summary>
internal sealed class TourSpotlight : Canvas
{
    private readonly Border[] _mask = [new(), new(), new(), new()];
    private readonly Rectangle _ring = new() { IsHitTestVisible = false, StrokeThickness = 2, RadiusX = 7, RadiusY = 7 };
    private readonly Polygon _arrow = new() { IsHitTestVisible = false, StrokeThickness = 1 };
    private readonly Border _card;
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 17, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _body = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
    private readonly TextBlock _progress = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _back = new();
    private readonly Button _skip = new();
    private readonly Button _exit = new();
    private readonly Button _next = new();
    private Rect? _target;
    private readonly TranslateTransform _ringShift = new();
    internal Button BackControl => _back;
    internal Button SkipControl => _skip;
    internal Button ExitControl => _exit;
    internal Button NextControl => _next;

    internal event Action? BackRequested;
    internal event Action? SkipRequested;
    internal event Action? ExitRequested;
    internal event Action? NextRequested;

    internal TourSpotlight()
    {
        Visibility = Visibility.Collapsed;
        ClipToBounds = true;
        // Do not set Canvas.Background, even to Transparent: that would block the hole.
        foreach (var block in _mask)
        {
            block.Background = Brushes.Black;
            block.Opacity = .57;
            Children.Add(block);
        }
        _ring.RenderTransform = _ringShift;
        Children.Add(_ring);
        Children.Add(_arrow);

        _card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(12) };
        var layout = new DockPanel { LastChildFill = true };
        var text = new StackPanel();
        var header = new DockPanel { LastChildFill = true };
        _exit.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(_exit, Dock.Right);
        header.Children.Add(_exit);
        header.Children.Add(_progress);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        text.Children.Add(_title);
        text.Children.Add(_body);
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var button in new[] { _back, _skip, _next })
        {
            button.Margin = new Thickness(0, 0, 5, 3);
            actions.Children.Add(button);
        }
        _next.SetResourceReference(StyleProperty, "Primary");
        // Keep navigation fixed and scroll only the explanation; a long translation must never hide Skip.
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        layout.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = text
        });
        _card.Child = layout;
        Children.Add(_card);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _back.Click += (_, _) => BackRequested?.Invoke();
        _exit.Click += (_, _) => ExitRequested?.Invoke();
        _skip.Click += (_, _) => SkipRequested?.Invoke();
        _next.Click += (_, _) => NextRequested?.Invoke();
        SizeChanged += (_, _) => Relayout();
    }

    internal void Show(Rect? targetBounds, TourCard model)
    {
        _title.Text = model.Title;
        _body.Text = model.Body;
        _progress.Text = model.Progress;
        _back.Content = model.Back;
        _skip.Content = model.Skip;
        _exit.Content = model.Exit;
        _next.Content = model.Next;
        _back.IsEnabled = model.CanGoBack;
        _next.Visibility = model.ShowNext ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
        var previous = _target;
        SetTarget(targetBounds);
        if (previous is Rect from && targetBounds is Rect to && from != to &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            // The thin outline moves, while the actual opening and hit-testing update together.
            var duration = TimeSpan.FromMilliseconds(165);
            _ringShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from.X - to.X, 0, duration)
                { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _ringShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from.Y - to.Y, 0, duration)
                { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        if (!SystemParameters.HighContrast && SystemParameters.ClientAreaAnimation)
            _card.BeginAnimation(OpacityProperty,
                new DoubleAnimation(.88, 1, TimeSpan.FromMilliseconds(130)) { FillBehavior = FillBehavior.Stop });
    }

    internal void SetTarget(Rect? targetBounds)
    {
        _target = targetBounds;
        Relayout();
    }

    internal void FocusCard()
    {
        if (Visibility != Visibility.Visible) return;
        if (_next.IsVisible && _next.IsEnabled) _next.Focus();
        else if (_skip.IsEnabled) _skip.Focus();
        else if (_back.IsEnabled) _back.Focus();
        else _exit.Focus();
    }

    internal bool FocusNext(FrameworkElement? target, bool reverse)
    {
        var items = new System.Collections.Generic.List<FrameworkElement>();
        if (target is { Focusable: true, IsEnabled: true, IsVisible: true }) items.Add(target);
        foreach (var button in new[] { _back, _skip, _exit, _next })
            if (button.IsVisible && button.IsEnabled) items.Add(button);
        if (items.Count == 0) return false;
        int i = items.FindIndex(item => item.IsKeyboardFocusWithin);
        if (i < 0) i = reverse ? 0 : items.Count - 1;
        return items[(i + (reverse ? items.Count - 1 : 1)) % items.Count].Focus();
    }

    internal bool CanSeeNavigation()
    {
        if (!_skip.IsVisible || _skip.ActualHeight <= 0 || _card.ActualHeight <= 0) return false;
        Rect footer = _skip.TransformToAncestor(_card).TransformBounds(new Rect(_skip.RenderSize));
        return footer.Bottom <= _card.ActualHeight + 1 && footer.Right <= _card.ActualWidth + 1;
    }

    internal void Hide()
    {
        _target = null;
        Visibility = Visibility.Collapsed;
        _card.BeginAnimation(OpacityProperty, null);
    }

    internal static Rect PlaceCard(Size viewport, Rect? hole, Size desired)
    {
        const double margin = 8;
        const double gap = 12;
        double width = Math.Min(desired.Width, Math.Max(0, viewport.Width - margin * 2));
        double height = Math.Min(desired.Height, Math.Max(0, viewport.Height - margin * 2));
        double maxX = Math.Max(margin, viewport.Width - margin - width);
        double maxY = Math.Max(margin, viewport.Height - margin - height);
        Rect Clamp(double x, double y) => new(Math.Clamp(x, margin, maxX), Math.Clamp(y, margin, maxY), width, height);
        if (hole is not Rect target || target.IsEmpty)
            return Clamp((viewport.Width - width) / 2, (viewport.Height - height) / 2);
        Rect[] candidates =
        [
            Clamp(target.Right + gap, target.Top + (target.Height - height) / 2),
            Clamp(target.Left - width - gap, target.Top + (target.Height - height) / 2),
            Clamp(target.Left + (target.Width - width) / 2, target.Bottom + gap),
            Clamp(target.Left + (target.Width - width) / 2, target.Top - height - gap)
        ];
        double BestScore(Rect candidate)
        {
            var overlap = Rect.Intersect(candidate, target);
            double area = overlap.IsEmpty ? 0 : overlap.Width * overlap.Height;
            double dx = Math.Max(0, Math.Max(target.Left - candidate.Right, candidate.Left - target.Right));
            double dy = Math.Max(0, Math.Max(target.Top - candidate.Bottom, candidate.Top - target.Bottom));
            return area * 10000 + Math.Abs(dx + dy - gap);
        }
        var best = candidates[0];
        foreach (var rect in candidates)
            if (BestScore(rect) < BestScore(best)) best = rect;
        return best;
    }

    private void Relayout()
    {
        if (Visibility != Visibility.Visible || ActualWidth < 1 || ActualHeight < 1) return;
        var viewport = new Rect(0, 0, ActualWidth, ActualHeight);
        var clipped = _target is Rect target ? Rect.Intersect(viewport, target) : Rect.Empty;
        bool usableHole = !clipped.IsEmpty && clipped.Width >= 1 && clipped.Height >= 1;

        bool contrast = SystemParameters.HighContrast;
        foreach (var block in _mask)
        {
            block.Background = contrast ? SystemColors.WindowBrush : Brushes.Black;
            block.Opacity = contrast ? .82 : .57;
        }
        _card.SetResourceReference(BackgroundProperty, contrast ? SystemColors.WindowBrushKey : "Surface");
        _card.SetResourceReference(Border.BorderBrushProperty, contrast ? SystemColors.WindowTextBrushKey : "Accent");
        _ring.SetResourceReference(Shape.StrokeProperty, contrast ? SystemColors.HighlightBrushKey : "Accent");
        _arrow.SetResourceReference(Shape.FillProperty, contrast ? SystemColors.WindowBrushKey : "Surface");
        _arrow.SetResourceReference(Shape.StrokeProperty, contrast ? SystemColors.WindowTextBrushKey : "Accent");
        foreach (var text in new[] { _title, _body, _progress })
            text.SetResourceReference(TextBlock.ForegroundProperty, contrast ? SystemColors.WindowTextBrushKey : "Text");

        if (usableHole)
        {
            ArrangeAt(_mask[0], new Rect(0, 0, ActualWidth, clipped.Top));
            ArrangeAt(_mask[1], new Rect(0, clipped.Bottom, ActualWidth, ActualHeight - clipped.Bottom));
            ArrangeAt(_mask[2], new Rect(0, clipped.Top, clipped.Left, clipped.Height));
            ArrangeAt(_mask[3], new Rect(clipped.Right, clipped.Top, ActualWidth - clipped.Right, clipped.Height));
            var ring = clipped;
            ring.Inflate(2, 2);
            ArrangeAt(_ring, ring);
            _ring.Visibility = Visibility.Visible;
        }
        else
        {
            ArrangeAt(_mask[0], viewport);
            for (int i = 1; i < _mask.Length; i++) ArrangeAt(_mask[i], new Rect());
            _ring.Visibility = Visibility.Collapsed;
        }

        _card.Width = Math.Max(0, Math.Min(346, ActualWidth - 16));
        _card.Height = double.NaN;
        _card.MaxHeight = Math.Max(0, ActualHeight - 16);
        if (usableHole && clipped.Left - 20 < _card.Width && ActualWidth - clipped.Right - 20 < _card.Width)
        {
            double room = Math.Max(clipped.Top - 20, ActualHeight - clipped.Bottom - 20);
            if (room >= 160) _card.MaxHeight = Math.Min(_card.MaxHeight, room);
        }
        _card.Measure(new Size(_card.Width, _card.MaxHeight));
        var cardRect = PlaceCard(viewport.Size, usableHole ? clipped : null, _card.DesiredSize);
        ArrangeAt(_card, cardRect);
        LayoutArrow(cardRect, usableHole ? clipped : null);
    }

    private void LayoutArrow(Rect card, Rect? hole)
    {
        _arrow.Visibility = Visibility.Collapsed;
        if (hole is not Rect target) return;
        Point a, b, tip;
        const double half = 5;
        if (card.Left - target.Right >= 4 || target.Left - card.Right >= 4)
        {
            double x = card.Left > target.Right ? card.Left : card.Right;
            double tipX = x + (card.Left > target.Right ? -10 : 10);
            double y = Math.Clamp(target.Top + target.Height / 2, card.Top + 8, Math.Max(card.Top + 8, card.Bottom - 8));
            a = new(x, y - half); b = new(x, y + half); tip = new(tipX, y);
        }
        else if (card.Top - target.Bottom >= 4 || target.Top - card.Bottom >= 4)
        {
            double y = card.Top > target.Bottom ? card.Top : card.Bottom;
            double tipY = y + (card.Top > target.Bottom ? -10 : 10);
            double x = Math.Clamp(target.Left + target.Width / 2, card.Left + 8, Math.Max(card.Left + 8, card.Right - 8));
            a = new(x - half, y); b = new(x + half, y); tip = new(x, tipY);
        }
        else return;
        _arrow.Points = new PointCollection { a, tip, b };
        _arrow.Visibility = Visibility.Visible;
    }

    private static void ArrangeAt(FrameworkElement element, Rect rect)
    {
        SetLeft(element, rect.Left);
        SetTop(element, rect.Top);
        element.Width = rect.Width;
        element.Height = rect.Height;
    }
}
