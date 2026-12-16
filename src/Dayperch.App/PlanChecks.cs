// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class PlanChecks
{
    internal static void Run(string root, Action<bool, string> require)
    {
        CheckRanges(root, require);
        var notes = Path.Combine(root, "plan-note-schema");
        var noteStore = new PlanStore(notes);
        var noteEntry = new PlanEntry(Guid.NewGuid(), new DateTime(2030, 1, 1), "Fictional schema check", null, false, false);
        noteStore.Load();
        noteStore.Put(noteEntry with { LocalNote = " \t  " });
        require(Schema() == 2, "blank event notes use the prior schema");
        noteStore.Put(noteEntry with { LocalNote = " first\r\n  second " });
        noteStore.Load();
        var roundTrip = noteStore.Snapshot.Single();
        require(Schema() == 8 && roundTrip.LocalNote == "first\n  second", "nonempty local event notes use v8 and round-trip through DPAPI");
        var home = new PlanEditor();
        home.Initialize(notes);
        home.Edit(roundTrip);
        home.PlanTitle.Text = "Fictional title-only edit";
        home.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        noteStore.Load();
        require(noteStore.Snapshot.Single() is { Title: "Fictional title-only edit", LocalNote: "first\n  second" },
            "the homepage's older edit route does not erase an event note");
        noteStore.Put(noteStore.Snapshot.Single() with { LocalNote = null });
        require(Schema() == 2, "dropping the last note restores the otherwise appropriate older schema");
        int Schema()
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(notes, "plans.dpapi")),
                "Dayperch.Plans"u8.ToArray(), DataProtectionScope.CurrentUser);
            try { using var json = JsonDocument.Parse(bytes); return json.RootElement.GetProperty("Version").GetInt32(); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        var folder = Path.Combine(Path.GetFullPath(root), $"plans-{Guid.NewGuid():N}");
        string file = Path.Combine(folder, "plans.dpapi");
        var day = new DateTime(2026, 12, 15);
        var editor = new PlanEditor();
        PlanEntry[] snapshot = [];
        int updates = 0;
        editor.Updated += all => { snapshot = all; updates++; };
        void ClickSave() => editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (InvalidDataException) { return true; }
        }

        try
        {
            editor.Initialize(folder);
            editor.SelectDay(day.AddHours(17));
            require(updates == 1 && snapshot.Length == 0 && !Directory.Exists(folder),
                "empty plan editor publishes without creating files");
            editor.PlanTitle.Text = "   ";
            ClickSave();
            editor.PlanTitle.Text = "Review-only-1973";
            editor.PlanTime.Text = "24:00";
            ClickSave();
            require(updates == 1 && !File.Exists(file), "blank titles and invalid times are not saved");
            editor.RefreshLanguage();
            require(editor.PlanTitle.Text == "Review-only-1973" && editor.PlanTime.Text == "24:00" &&
                editor.Problem.Text == L.T("Intro.InvalidTime") && updates == 1,
                "language refresh preserves the draft and localized validation");

            editor.PlanTime.Text = "09:05";
            ClickSave();
            var meeting = snapshot.Single();
            require(updates == 2 && !meeting.IsTask && meeting.Day == day && meeting.Time == new TimeSpan(9, 5, 0),
                "timed appointment saved on the selected day");
            editor.Toggle(meeting.Id);
            require(updates == 2 && !snapshot.Single().Done, "appointments cannot be checked off");

            editor.SelectDay(day.AddDays(1));
            editor.AsTask.IsChecked = true;
            editor.PlanTitle.Text = "整理资料";
            editor.RefreshLanguage();
            require(editor.AsTask.IsChecked == true && editor.PlanTitle.Text == "整理资料" &&
                editor.DateHeading.ToolTip?.ToString() == day.AddDays(1).ToString("D", L.Culture),
                "date labels localize without changing user-entered task text or type");
            ClickSave();
            var task = snapshot.Single(x => x.IsTask);
            require(updates == 3 && snapshot.Length == 2 && !task.Done && task.Time == null &&
                task.Day == day.AddDays(1) && editor.Entries.Items.Count == 1, "all-day task and per-day view");
            editor.Toggle(task.Id);
            require(updates == 4 && snapshot.Single(x => x.Id == task.Id).Done, "desktop task toggle publishes all plans");

            var encrypted = File.ReadAllBytes(file);
            require(encrypted.AsSpan().IndexOf(Encoding.UTF8.GetBytes(meeting.Title)) < 0
                && Directory.GetFileSystemEntries(folder).Length == 1, "plan file contains no plain title or staged files");
            var store = new PlanStore(folder);
            store.Load();
            require(store.Snapshot.SequenceEqual(snapshot), "encrypted plans survive restart");
            var changed = task with { Title = "整理会议材料", Time = TimeSpan.Zero, Done = true };
            store.Put(changed);
            require(store.Snapshot.Length == 2 && store.Snapshot.Contains(changed), "editing preserves identity and midnight");
            require(store.Toggle(task.Id) && !store.Snapshot.Single(x => x.IsTask).Done, "task can be reopened");

            // Older in-memory revisions must not overwrite a more recent valid plan file.
            editor.Toggle(task.Id);
            require(updates == 4 && !editor.Editor.IsEnabled, "stale editor cannot overwrite a newer snapshot");
            store.Remove(meeting.Id);
            store.Load();
            require(store.Snapshot.Single() == (changed with { Done = false }), "remove only the selected entry");
            var valid = File.ReadAllBytes(file);
            require(Rejected(() => store.Put(changed with { Time = TimeSpan.FromHours(24) })) &&
                Rejected(() => store.Put(changed with { Title = "" })) &&
                Rejected(() => store.Put(changed with { IsTask = false })) &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(valid), "invalid plans leave disk unchanged");

            var damaged = valid[..(valid.Length / 2)];
            File.WriteAllBytes(file, damaged);
            require(Rejected(() => store.Remove(task.Id)) && !store.Writable &&
                store.Snapshot.Length == 1, "damage since load blocks deletion");
            var reopened = new PlanStore(folder);
            require(Rejected(reopened.Load) && !reopened.Writable && Rejected(() => reopened.Put(meeting)) &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(damaged) &&
                Directory.GetFileSystemEntries(folder).Length == 1, "damaged plans are preserved and writes disabled");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                File.Delete(file);
                Directory.Delete(folder);
            }
        }
    }

    private static void CheckRanges(string root, Action<bool, string> require)
    {
        var folder = Path.Combine(Path.GetFullPath(root), $"plan-ranges-{Guid.NewGuid():N}");
        var file = Path.Combine(folder, "plans.dpapi");
        var day = new DateTime(2026, 12, 31);
        var next = day.AddDays(1);
        var original = new { Id = Guid.NewGuid(), Day = day, Title = "Legacy event", Time = new TimeSpan(8, 0, 0),
            IsTask = false, Done = false };
        var legacyData = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Entries = new[] { original } });
        var legacy = ProtectedData.Protect(legacyData, "Dayperch.Plans"u8.ToArray(), DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(file, legacy);
            var editor = new PlanEditor();
            PlanEntry[] plans = [];
            editor.Updated += all => plans = all;
            void Save() => editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.ConfigureTasks(false, 60);
            editor.Initialize(folder);
            editor.SelectDay(day);
            var single = plans.Single();
            var point = PersonalAgenda.ForDay(plans, day).Single();
            require(single.Id == original.Id && single.End == null && point.Start == point.End &&
                point.Start == day.AddHours(8) && File.ReadAllBytes(file).SequenceEqual(legacy),
                "v1 single-time appointment remains unchanged on load");
            editor.Edit(single);
            require(editor.PlanEnd.Text.Length == 0, "default duration never changes an old entry on edit");
            editor.PlanEnd.Text = "08:00";
            Save();
            require(editor.Problem.Visibility == Visibility.Visible && File.ReadAllBytes(file).SequenceEqual(legacy),
                "an equal start and end is rejected before a v1 upgrade");
            editor.PlanEnd.Text = "10:00";
            editor.Category.Text = "Fieldwork";
            editor.RefreshLanguage();
            editor.ConfigureTasks(false, 30);
            require(editor.PlanEnd.Text == "10:00" && editor.Category.Text == "Fieldwork",
                "settings and language changes preserve entered end and category");
            Save();
            var store = new PlanStore(folder);
            store.Load();
            var upgraded = store.Snapshot.Single();
            var eventItem = PersonalAgenda.ForDay(store.Snapshot, day).Single();
            require(upgraded.Id == original.Id && upgraded.End == day.AddHours(10) && eventItem.End == day.AddHours(10) &&
                eventItem.Start == day.AddHours(8) && eventItem.Categories.Single() == "Fieldwork" &&
                File.ReadAllBytes(file).AsSpan().IndexOf(Encoding.UTF8.GetBytes("Fieldwork")) == -1,
                "v1 to v2 edit keeps identity, encrypts category and persists both ends");
            var hidden = new CategoryMap();
            hidden.Set("fieldwork", false, null);
            editor.ConfigureTasks(false, 30, hidden);
            require(editor.Entries.Items.Count == 0 && plans.Length == 1, "filtered plans are hidden without deleting them");
            editor.ConfigureTasks(false, 30);
            require(editor.Entries.Items.Count == 1, "removing the filter reveals the original plan");
            editor.PlanTitle.Text = "Overnight";
            editor.PlanTime.Text = "09:30";
            require(editor.PlanEnd.Text == "10:00", "new events honor the default duration");
            editor.PlanTime.Text = "23:45";
            require(editor.PlanEnd.Text.Length == 0 && editor.EndDate.SelectedDate == day,
                "default duration cannot assume a date rollover");
            editor.PlanTime.Text = "23:30";
            editor.PlanEnd.Text = "01:00";
            Save();
            require(plans.Length == 1 && editor.Details.Visibility == Visibility.Visible,
                "overnight end requires an explicit end date");
            editor.EndDate.SelectedDate = next;
            Save();
            var night = plans.Single(p => p.Title == "Overnight");
            require(night.End == next.AddHours(1) && PersonalAgenda.ForDay(plans, next).Single().Start == day.AddHours(23.5)
                && PersonalAgenda.HasEvents(plans, day, false) && PersonalAgenda.HasEvents(plans, next, false) &&
                !PersonalAgenda.HasEvents(plans, next.AddDays(1), false) &&
                Occurrences.Candidates([], [night], next).Single().StartsAt == day.AddHours(23.5),
                "cross-year interval marks both dates but has only one reminder");
            editor.SelectDay(next);
            require(editor.Entries.Items.Count == 1, "the second date offers the original interval for editing");
            editor.Edit(night);
            editor.PlanEnd.Text = "00:00";
            Save();
            require(plans.Single(x => x.Id == night.Id).Day == day && !PersonalAgenda.HasEvents(plans, next, true),
                "editing from day two preserves the start and a midnight end is exclusive");
            editor.AllDay.IsChecked = true;
            editor.PlanTitle.Text = "Travel";
            editor.EndDate.SelectedDate = next.AddDays(1);
            Save();
            var travel = plans.Single(x => x.Title == "Travel");
            require(travel.End == next.AddDays(2) && travel.Time == null &&
                PersonalAgenda.ForDay(plans, next.AddDays(1)).Single().AllDay &&
                PersonalAgenda.ForDay(plans, next.AddDays(2)).Length == 0,
                "inclusive date selection stores an exclusive midnight for all-day events");

            editor.SelectDay(next.AddDays(3));
            editor.AsTask.IsChecked = true;
            editor.PlanTime.Text = "15:30";
            editor.PlanTitle.Text = "Unpack";
            Save();
            var task = plans.Single(x => x.IsTask);
            require(task.End == null && task.Time == new TimeSpan(15, 30, 0) &&
                PersonalAgenda.HasEvents(plans, task.Day, false) && PersonalAgenda.ForDay(plans, task.Day).Length == 0,
                "tasks keep one due time and remain separate from events");
            editor.Toggle(task.Id);
            require(!PersonalAgenda.HasEvents(plans, task.Day, false) && PersonalAgenda.HasEvents(plans, task.Day, true) &&
                editor.Entries.Items.Count == 0 && editor.CompletedEntries.Visibility == Visibility.Collapsed &&
                editor.Undo.Visibility == Visibility.Visible &&
                Occurrences.Candidates([], plans, task.Day).Length == 0,
                "completed tasks lose the date mark and reminder and move to a closed group by default");
            Click(editor.CompletedButton);
            require(editor.CompletedEntries.Visibility == Visibility.Visible && editor.CompletedEntries.Items.Count == 1,
                "the completed group can be expanded");
            Click(editor.Undo);
            require(editor.Entries.Items.Count == 1 && !plans.Single(p => p.Id == task.Id).Done &&
                editor.CompletedGroup.Visibility == Visibility.Collapsed, "undo reopens the most recently completed task");

            store.Load();
            var before = File.ReadAllBytes(file);
            foreach (var invalid in new[] { task with { End = task.Day.AddDays(1) }, upgraded with { End = day.AddDays(-1) },
                upgraded with { End = DateTime.SpecifyKind(day.AddHours(10), DateTimeKind.Utc) },
                upgraded with { End = day.AddHours(11).AddSeconds(1) }, travel with { End = next.AddHours(10) },
                travel with { Category = new string('X', PlanStore.MaxCategory + 1) } })
            {
                bool rejected = false;
                try { store.Put(invalid); } catch (InvalidDataException) { rejected = true; }
                require(rejected && File.ReadAllBytes(file).SequenceEqual(before), "invalid range or category rejected atomically");
            }
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
