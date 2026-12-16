// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dayperch.App;

internal static class ProgressChecks
{
    internal static void Run(string root, Action<bool,string> require)
    {
        var day = new DateTime(2026, 12, 14);
        PlanEntry Task(int plan = 0, int actual = 0, bool done = false) =>
            new(Guid.NewGuid(), day, "Synthetic task", null, true, done, PlannedMinutes: plan, LoggedMinutes: actual);
        bool Equal(double a, double b) => Math.Abs(a - b) < .00001;
        var ordinary = Enumerable.Range(0,5).Select(i => Task(done:i == 0)).ToArray();
        var timed = Enumerable.Range(0,5).Select(i => Task(120, i == 0 ? 60 : 0)).ToArray();
        require(Equal(TaskProgress.From(ordinary).Ratio, .2), "one of five checked ordinary tasks is twenty percent");
        require(Equal(TaskProgress.From(timed).Ratio, .1), "sixty logged minutes out of five two-hour tasks is ten percent");
        require(Equal(TaskProgress.From([Task(30,30), Task(90,30)]).Ratio, .5), "pure timed plans use minutes, not average percent");
        var mixed = TaskProgress.From([Task(done:true), Task(), Task(120,60), Task() with { IsTask = false }]);
        require(Equal(mixed.Ratio, .5) && mixed.NormalDone == 1 && mixed.NormalCount == 2 && mixed.Logged == 60
            && mixed.Planned == 120, "mixed progress weights each task equally and excludes events");
        var over = TaskProgress.From([Task(120, 300)]);
        require(TaskProgress.From([]).Ratio == 0 && over.Ratio == 1 && over.Logged == 120 && over.Actual == 300,
            "empty progress is zero; credited progress is capped without losing excess actual minutes");

        string folder = Path.Combine(root, "today-progress");
        var editor = new PlanEditor();
        editor.Initialize(folder);
        editor.SelectDay(day);
        require(editor.TaskProgressPanel.Visibility == Visibility.Collapsed, "empty day has no progress meter");
        var store = new PlanStore(folder);
        store.Load();
        var tracked = Task(120,30);
        store.Put(Task());
        store.Put(tracked);
        store.Toggle(tracked.Id);
        var reopened = new PlanStore(folder);
        reopened.Load();
        require(reopened.Snapshot.Single(x => x.Id == tracked.Id).Done && Equal(TaskProgress.From(reopened.Snapshot).Ratio, .5) && TaskProgress.From(reopened.Snapshot).Actual == 30,
            "checking off credits full duration and completion survives reload");
        reopened.Toggle(tracked.Id);
        editor.Initialize(folder);
        editor.SelectDay(day);
        require(Equal(editor.DayProgressBar.Value, 12.5), "undo preserves manually logged minutes after reload");
        editor.Edit(tracked);
        editor.LoggedMinutesInput.Text = "999";
        editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        store.Load();
        require(store.Snapshot.Single(x => x.Id == tracked.Id).LoggedMinutes == 999 && Equal(editor.DayProgressBar.Value, 50),
            "editing timed work stores actual overage but caps its credited progress");
        editor.Edit(store.Snapshot.Single(x => x.Id == tracked.Id));
        editor.PlannedMinutesInput.Text = "60";
        editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        store.Load();
        require(store.Snapshot.Single(x => x.Id == tracked.Id) is { PlannedMinutes: 60, LoggedMinutes: 999 },
            "reducing the estimate does not overwrite actual minutes or duplicate the task");
        editor.SelectDay(day.AddDays(1));
        require(editor.TaskProgressPanel.Visibility == Visibility.Collapsed, "moving to a different day refreshes the meter");
    }
}
