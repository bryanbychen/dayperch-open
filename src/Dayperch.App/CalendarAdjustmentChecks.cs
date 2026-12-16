// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dayperch.App;

internal static class CalendarAdjustmentChecks
{
    internal static void Run(string directory, Action<bool, string> require)
    {
        var day = new DateTime(2026, 12, 14);
        var original = new PlanEntry(Guid.NewGuid(), day, "Synthetic schedule", TimeSpan.FromHours(9).Add(TimeSpan.FromMinutes(32)), false, false,
            day.AddHours(10).AddMinutes(41), "Work", EventColorHex: "#AA4433");
        var grid = new CalendarTimeGrid();
        var item = CalendarProjection.Build([], [original], new CategoryMap(), day, day.AddDays(7)).Single();
        grid.Render(day, 7, [item]);
        grid.Measure(new Size(820, 480));
        grid.Arrange(new Rect(0, 0, 820, 480));
        grid.UpdateLayout();
        var canvas = FindCanvas(grid) ?? throw new InvalidDataException("Missing calendar canvas");
        double lane = (canvas.ActualWidth - 53) / 7;
        var originalPoint = new Point(53 + lane / 2, (10 + 2.0 / 60) * grid.HourHeight);
        var targetPoint = new Point(originalPoint.X + lane, originalPoint.Y + grid.HourHeight * (6.0 / 60));
        var button = canvas.Children.OfType<Button>().Single();
        CalendarSlot? proposed = null;
        int commits = 0;
        grid.ChangeRequested += (_, span) => { proposed = span; commits++; };
        var expected = new CalendarSlot(day.AddDays(1).AddHours(9).AddMinutes(37), day.AddDays(1).AddHours(10).AddMinutes(46));
        require(grid.BeginGesture(item, button, originalPoint, 0, 0) && grid.UpdateGesture(targetPoint) &&
            grid.GestureLabel == CalendarTimeGrid.SlotLabel(expected) && commits == 0,
            "calendar drag shows the snapped target date and time before any local write");
        require(grid.CancelGesture() && grid.GestureLabel == null && !grid.CompleteGesture() && commits == 0,
            "calendar Escape cancellation path clears time preview and releasing afterward cannot commit");
        grid.BeginGesture(item, button, originalPoint, 0, 0);
        grid.UpdateGesture(targetPoint);
        require(grid.CompleteGesture() && proposed == expected && commits == 1 && grid.GestureLabel == null,
            "calendar completes one five-minute snapped drag across dates without rounding the original :32 or changing the duration");
        grid.BeginGesture(item, button, originalPoint, 0, 1);
        grid.UpdateGesture(new(originalPoint.X, originalPoint.Y + grid.HourHeight * (6.0 / 60)));
        require(grid.CompleteGesture() && proposed == new CalendarSlot(item.Start, item.End.AddMinutes(5)),
            "calendar edge resize previews and commits duration without moving the opposite edge");
        grid.BeginGesture(item, button, originalPoint, 0, 1);
        grid.UpdateGesture(new(originalPoint.X, originalPoint.Y - 2 * grid.HourHeight));
        require(grid.GestureLabel == CalendarTimeGrid.SlotLabel(null) && grid.CompleteGesture() && commits == 2,
            "invalid resize clears previous legal target and cannot save times in reverse");
        require(!grid.BeginGesture(item with { Editable = false }, button, originalPoint, 0, 0) &&
            !grid.BeginGesture(item with { Repeating = true }, button, originalPoint, 0, 0) &&
            !grid.BeginGesture(item with { AllDay = true }, button, originalPoint, 0, 0),
            "calendar read-only, repeating and all-day blocks reject direct drag and resize");
        string folder = Path.Combine(directory, "calendar-adjustments");
        var editor = new PlanEditor();
        editor.Initialize(folder);
        require(editor.SaveCalendarViewEntry(original, null), "calendar adjustment fixture saved to an isolated local profile");
        var journal = CalendarLocalAdjustment.Create(original, item, expected)
            ?? throw new InvalidDataException("Missing known calendar adjustment");
        require(editor.SaveCalendarViewEntry(journal.After, journal.Before), "calendar time change saves using the same PlanEditor path as the day/week interface");
        var reopened = new PlanStore(folder);
        reopened.Load();
        require(reopened.Snapshot.Single() == journal.After && journal.After.Category == original.Category &&
            journal.After.EventColorHex == original.EventColorHex, "calendar move persists on reopen, retaining identity, title, category and color");
        require(editor.SaveCalendarViewEntry(journal.Before, journal.After), "calendar undo restores original time using exact current revision");
        require(editor.SaveCalendarViewEntry(journal.After, journal.Before) &&
            editor.SaveCalendarViewEntry(journal.After with { Title = "Synthetic later edit" }, journal.After) &&
            !editor.SaveCalendarViewEntry(journal.Before, journal.After),
            "calendar undo never silently overwrites another change to the same event");
        reopened.Load();
        require(reopened.Snapshot.Single().Title == "Synthetic later edit" &&
            CalendarLocalAdjustment.Create(original, item with { Repeating = true }, expected) == null,
            "calendar keeps the newer edit after refused undo and refuses an occurrence at the mutation boundary");
    }

    private static Canvas? FindCanvas(DependencyObject root)
    {
        if (root is ScrollViewer { Content: Canvas canvas }) return canvas;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindCanvas(VisualTreeHelper.GetChild(root, i)) is { } match) return match;
        return null;
    }
}
