// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class TaskTimerChecks
{
    internal static void Run(string root, Action<bool, string> require)
    {
        DateTime day = new(2026, 12, 15);
        long stamp = 0;
        long delta(double seconds) => (long)(seconds * Stopwatch.Frequency);
        var model = new TaskWorkClock(Guid.NewGuid(), 0, 60, day, 0);
        require(model.Sample(day, delta(.5)) && model.Seconds == .5 && model.WholeSeconds == 0,
            "smooth timer retains fractional seconds for the bar");
        require(!model.Sample(day, delta(120)) && model.Seconds == .5,
            "long dispatcher or sleep gaps never count as work");
        require(!model.Sample(day, delta(120.5)) && model.Seconds == .5, "paused clocks do not resume on later ticks");
        var midnight = new TaskWorkClock(Guid.NewGuid(), 12, 60, day, 0);
        require(!midnight.Sample(day.AddDays(1), delta(.5)) && midnight.WholeSeconds == 12,
            "crossing the date pauses the clock instead of silently carrying it over");
        var overflow = new PlanEntry(Guid.NewGuid(), day, "Large fixture", null, true, false, PlannedMinutes: 10080);
        require(TaskProgress.From(Enumerable.Repeat(overflow, 5000)).Planned == 50_400_000,
            "a full store cannot overflow aggregate planned seconds");

        string folder = Path.Combine(root, "timer-check");
        var task = new PlanEntry(Guid.NewGuid(), day, "Focused work", null, true, false, PlannedMinutes: 2);
        var store = new PlanStore(folder);
        store.Load();
        store.Put(task);
        var editor = new PlanEditor(() => day, () => stamp);
        editor.Initialize(folder);
        editor.SelectDay(day);
        void click() => editor.WorkTimerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void step(double seconds) { stamp += delta(seconds); editor.TickTaskTiming(); }
        PlanEntry saved()
        {
            var reopened = new PlanStore(folder);
            reopened.Load();
            return reopened.Snapshot.Single();
        }
        step(15);
        require(editor.DayProgressBar.Value == 0 && saved().TotalLoggedSeconds == 0,
            "untouched tasks do not gain credit as scheduled time passes");
        click();
        step(.5);
        require(editor.DayProgressBar.Value > 0 && editor.DayProgressBar.Value < 1 &&
            editor.DayProgressText.Text.Contains(L.T("Progress.Percent", "0%"), StringComparison.Ordinal),
            "the fill moves before its integer percentage changes");
        step(1.75);
        require(Math.Abs(editor.DayProgressBar.Value - 1.875) < .001 &&
            editor.DayProgressText.Text.Contains(L.T("Progress.Percent", "1%"), StringComparison.Ordinal),
            "time raises the fractional fill linearly while the text shows only the integer part");
        click();
        require(saved().LoggedExtraSeconds == 2, "pausing persists exact whole seconds, including a partial minute");
        step(30);
        require(saved().TotalLoggedSeconds == 2, "time after manual pause is not added");
        var restarted = new PlanEditor(() => day, () => stamp);
        restarted.Initialize(folder);
        restarted.SelectDay(day);
        stamp += delta(60);
        restarted.TickTaskTiming();
        require(saved().TotalLoggedSeconds == 2 && Math.Abs(restarted.DayProgressBar.Value - (2d / 120 * 100)) < .001,
            "restart restores partial minutes without restarting the timer");

        restarted.Edit(saved());
        restarted.PlanTitle.Text = "Renamed focus task";
        restarted.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        require(saved().TotalLoggedSeconds == 2, "editing non-time fields preserves tracked seconds");
        restarted.Edit(saved());
        restarted.LoggedMinutesInput.Text = "1";
        restarted.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        require(saved().TotalLoggedSeconds == 60, "manual minute edits replace the old seconds total explicitly");

        restarted.WorkTimerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        stamp += delta(.25);
        restarted.TickTaskTiming();
        stamp += delta(1.5);
        restarted.PauseTaskTiming(false);
        require(saved().TotalLoggedSeconds == 60, "lock or suspend discards the unsampled gap");
        restarted.WorkTimerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 16; i++) { stamp += delta(1); restarted.TickTaskTiming(); }
        require(saved().TotalLoggedSeconds == 75, "a running timer checkpoints approximately every fifteen seconds");
        restarted.Toggle(task.Id);
        require(saved().Done && saved().TotalLoggedSeconds == 76, "checking the active task pauses and keeps the actual seconds");
        restarted.Toggle(task.Id);
        require(!saved().Done && saved().TotalLoggedSeconds == 76 &&
            Math.Abs(restarted.DayProgressBar.Value - (76d / 120 * 100)) < .001,
            "reopening shows the actual saved seconds rather than full completion");
        restarted.WorkTimerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 45; i++) { stamp += delta(1); restarted.TickTaskTiming(); }
        require(!saved().Done && saved().TotalLoggedSeconds == 120 && restarted.DayProgressBar.Value == 100 &&
            restarted.WorkTimerControls.Visibility == Visibility.Collapsed,
            "reaching the planned duration caps and stops the timer without checking the task off");
    }
}
