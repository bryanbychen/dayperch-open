// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class CalendarSaveChecks
{
    internal static void Run(ControlCenter owner, string run, Action<bool, string> require)
    {
        string root = Path.Combine(run, "calendar-save-fictional");
        var first = new DateTime(2030, 7, 3, 10, 15, 0, DateTimeKind.Local);
        var last = first.AddHours(1);
        var slot = new CalendarSlot(first, last);
        var categoryMap = new CategoryMap("");
        var picker = new DatePicker { SelectedDate = first.Date };
        string comparison = Path.Combine(root, "old-path");
        var oldStore = new PlanStore(comparison);
        oldStore.Load();
        bool oldRejected = false;
        try
        {
            oldStore.Put(new(Guid.NewGuid(), picker.SelectedDate!.Value.Date, "Prior calendar date pipeline",
                first.TimeOfDay, false, false, last));
        }
        catch (InvalidDataException) { oldRejected = true; }
        require(DateTime.Today.Kind == DateTimeKind.Local && picker.SelectedDate?.Kind == DateTimeKind.Local &&
            oldRejected && !File.Exists(Path.Combine(comparison, "plans.dpapi")),
            "0.8.4 prior save is reproduced: a real WPF picker preserves a Local default day and the local store rejects it");

        string clean = Path.Combine(root, "no-imported-calendars");
        var editor = new PlanEditor();
        editor.Initialize(clean);
        var observer = new PlanStore(clean);
        int committed = 0;
        var window = Form(editor, slot, original: null);
        try
        {
            Title(window).Text = "Fictional default calendar save";
            Find<TextBox>(window, "CalendarEntryLocalNote").Text = "  Fictional line one\r\nLine two  ";
            Click(window);
            observer.Load();
            var made = observer.Snapshot.SingleOrDefault();
            require(committed == 1 && made is { Day.Kind: DateTimeKind.Unspecified, End.Kind: DateTimeKind.Unspecified } &&
                made.Title == "Fictional default calendar save" && made.Day == first.Date && made.End == last &&
                made.Time == first.TimeOfDay && !File.Exists(Path.Combine(clean, "sources.dpapi")),
                "the actual calendar form saves the exact timed local day and end with no imported or Google calendars");
            require(made?.LocalNote == "Fictional line one\nLine two", "calendar form persists normalized multiline notes on reopen");
            if (made == null) return;

            // The main editor already holds the same entry as a draft. Do not mutate or erase either form.
            editor.Edit(made);
            var edit = Form(editor, slot, made);
            try
            {
                require(Find<TextBox>(edit, "CalendarEntryLocalNote").Text == made.LocalNote, "editing the same event loads its full note");
                Find<TextBox>(edit, "CalendarEntryLocalNote").Text = "Fictional unsaved note";
                Title(edit).Text = "Fictional edited but not written";
                Click(edit);
                observer.Load();
                require(committed == 1 && observer.Snapshot.Single() == made && editor.PlanTitle.Text == made.Title &&
                    Title(edit).Text == "Fictional edited but not written" &&
                    Find<TextBox>(edit, "CalendarEntryLocalNote").Text == "Fictional unsaved note" && Notice(edit).Text == L.T("CalView.SaveError"),
                    "a real same-entry draft conflict leaves both editors and the stored event unchanged");
            }
            finally { edit.Close(); }

            var allDay = Form(editor, new(first.Date, first.Date.AddDays(2), true), original: null);
            try
            {
                Title(allDay).Text = "Fictional all-day default";
                var repeat = Controls<ComboBox>(allDay).Single(x => x.Items.OfType<CalendarViewChoice<CalendarRepeat>>().Any());
                repeat.SelectedItem = repeat.Items.OfType<CalendarViewChoice<CalendarRepeat>>().Single(x => x.Value == CalendarRepeat.Daily);
                var dates = Controls<DatePicker>(allDay).ToArray();
                dates[2].SelectedDate = first.Date.AddDays(7);
                Click(allDay);
                observer.Load();
                var saved = observer.Snapshot.SingleOrDefault(x => x.Title == Title(allDay).Text);
                require(committed == 2 && saved is { Time: null, End.Kind: DateTimeKind.Unspecified,
                    Repeat: CalendarRepeat.Daily, RepeatUntil.Kind: DateTimeKind.Unspecified } &&
                    saved.End == first.Date.AddDays(2) && saved.RepeatUntil == first.Date.AddDays(7) &&
                    editor.PlanTitle.Text == made.Title,
                    "all-day and daily-repeat limits keep the chosen dates; another existing draft does not block a new event");
            }
            finally { allDay.Close(); }
        }
        finally { window.Close(); }

        string stale = Path.Combine(root, "stale");
        var staleEditor = new PlanEditor();
        staleEditor.Initialize(stale);
        var writer = new PlanStore(stale);
        writer.Load();
        writer.Put(new(Guid.NewGuid(), DateTime.SpecifyKind(first.Date, DateTimeKind.Unspecified), "Fictional separate writer",
            null, false, false));
        string blocker = Path.Combine(stale, "plans.dpapi");
        var originalBytes = File.ReadAllBytes(blocker);
        var failure = Form(staleEditor, slot, original: null);
        try
        {
            Title(failure).Text = "Fictional unsaved title left in the form";
            var chosen = Controls<DatePicker>(failure).First().SelectedDate;
            Click(failure);
            require(committed == 2 && Title(failure).Text == "Fictional unsaved title left in the form" &&
                chosen == Controls<DatePicker>(failure).First().SelectedDate &&
                Notice(failure).Text == L.T("Intro.ReadOnly") && File.ReadAllBytes(blocker).SequenceEqual(originalBytes),
                "a stale local vault refuses the update without accepting, closing or clearing the populated calendar form");
        }
        finally { failure.Close(); }

        string transient = Path.Combine(root, "write-blocked");
        var blockedEditor = new PlanEditor();
        blockedEditor.Initialize(transient);
        Directory.CreateDirectory(Path.Combine(transient, "plans.dpapi"));
        var retry = Form(blockedEditor, slot, original: null);
        try
        {
            Title(retry).Text = "Fictional retry keeps its draft";
            Click(retry);
            require(committed == 2 && Notice(retry).Text == L.T("Intro.SaveFailed") &&
                Title(retry).Text == "Fictional retry keeps its draft",
                "a real storage I/O refusal keeps the tentative event and shows a storage message, not a subscription error");
            Directory.Delete(Path.Combine(transient, "plans.dpapi")); // empty filesystem sentinel created by this check
            Click(retry);
            var reread = new PlanStore(transient);
            reread.Load();
            require(committed == 3 && reread.Snapshot.Single().Title == "Fictional retry keeps its draft",
                "retrying the very same form after removing the test obstruction saves exactly one event");
        }
        finally { retry.Close(); }

        Window Form(PlanEditor source, CalendarSlot selected, PlanEntry? original) =>
            CalendarEditWindow.CreateEditor(owner, original, selected, categoryMap, [],
                row => source.CalendarViewSaveFailure(row, original), _ => committed++);
        static void Click(Window form) => Find<Button>(form, "CalendarEntrySave").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static TextBox Title(Window form) => Find<TextBox>(form, "CalendarEntryTitle");
        static TextBlock Notice(Window form) => Find<TextBlock>(form, "CalendarEntryNotice");
        static T Find<T>(Window window, string id) where T : DependencyObject =>
            Controls<T>(window).Single(element => AutomationProperties.GetAutomationId(element) == id);
    }

    private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var part in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var child in Controls<T>(part)) yield return child;
    }
}
