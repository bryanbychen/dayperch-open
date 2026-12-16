// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dayperch.App;

internal static class ProfileIsolationChecks
{
    internal static void Run(ControlCenter center, string directory, Action<bool, string> require)
    {
        string root = Path.Combine(directory, "profile-sentinel");
        string noFlag = Path.Combine(root, "ordinary-program");
        string flagged = Path.Combine(root, "preview-program");
        Directory.CreateDirectory(noFlag);
        Directory.CreateDirectory(flagged);
        File.WriteAllText(Path.Combine(flagged, "isolated-reliability-preview.flag"), "");
        string baseline = App.ProfileDirectory(root, noFlag);
        var chromeProgram = Path.Combine(root, "chrome-program");
        Directory.CreateDirectory(chromeProgram);
        File.WriteAllText(Path.Combine(chromeProgram, "window-polish-preview.flag"), "");
        var polish = App.ProfileDirectory(root, chromeProgram);
        var auditProgram = Path.Combine(root, "workflow-audit-program");
        Directory.CreateDirectory(auditProgram);
        File.WriteAllText(Path.Combine(auditProgram, "workflow-audit-preview.flag"), "");
        var auditProfile = App.ProfileDirectory(root, auditProgram);
        var liquidProgram = Path.Combine(root, "liquid-calendar-program");
        Directory.CreateDirectory(liquidProgram);
        File.WriteAllText(Path.Combine(liquidProgram, "liquid-calendar-preview.flag"), "");
        var liquid = App.ProfileDirectory(root, liquidProgram);
        var noteProgram = Path.Combine(root, "visual-note-program");
        Directory.CreateDirectory(noteProgram);
        File.WriteAllText(Path.Combine(noteProgram, "visual-color-notes-preview.flag"), "");
        var noteProfile = App.ProfileDirectory(root, noteProgram);
        var clockProgram = Path.Combine(root, "exact-time-program");
        Directory.CreateDirectory(clockProgram);
        File.WriteAllText(Path.Combine(clockProgram, "exact-time-preview.flag"), "");
        var timeProfile = App.ProfileDirectory(root, clockProgram);
        var restrictedProgram = Path.Combine(root, "google-dev-only-program");
        Directory.CreateDirectory(restrictedProgram);
        File.WriteAllText(Path.Combine(restrictedProgram, "google-dev-only-preview.flag"), "");
        var restricted = App.ProfileDirectory(root, restrictedProgram);
        var personalizedProgram = Path.Combine(root, "personalization-program");
        Directory.CreateDirectory(personalizedProgram);
        File.WriteAllText(Path.Combine(personalizedProgram, "personalization-preview.flag"), "");
        var personalized = App.ProfileDirectory(root, personalizedProgram);
        require(personalized == Path.Combine(root, "Dayperch-0.9-Personalization-Test") && personalized != restricted && personalized != baseline,
            "0.9 stored personalization cannot resolve to the .85 preview or ordinary vault");
        require(restricted == Path.Combine(root, "Dayperch-0.8.5-Google-Dev-Only-Test") && restricted != timeProfile && restricted != baseline,
            "Google developer-only preview has a different profile than .85 exact time and the normal install");
        require(timeProfile == Path.Combine(root, "Dayperch-0.8.5-Exact-Time-Test") &&
            timeProfile != noteProfile && timeProfile != liquid && timeProfile != baseline,
            "exact time preview keeps a new profile, separate from notes, prior previews and default app");
        require(noteProfile == Path.Combine(root, "Dayperch-0.8.5-Visual-Color-Notes-Test") &&
            noteProfile != liquid && noteProfile != auditProfile && noteProfile != baseline,
            "notes and visual color preview does not share a previous profile");
        require(liquid == Path.Combine(root, "Dayperch-0.8.5-Liquid-Calendar-Test") && liquid != auditProfile && liquid != baseline,
            "visual revision starts in a different profile from the prior 0.8.5 preview and default");
        var saveProgram = Path.Combine(root, "calendar-save-program");
        Directory.CreateDirectory(saveProgram);
        File.WriteAllText(Path.Combine(saveProgram, "calendar-save-preview.flag"), "");
        var saveProfile = App.ProfileDirectory(root, saveProgram);
        require(auditProfile == Path.Combine(root, "Dayperch-0.8.5-Workflow-Audit-Test") &&
            auditProfile != saveProfile && auditProfile != baseline,
            "0.8.5 uses a new profile distinct from the default and 0.8.4 calendar save preview");
        var typographyProgram = Path.Combine(root, "typography-program");
        Directory.CreateDirectory(typographyProgram);
        File.WriteAllText(Path.Combine(typographyProgram, "calendar-typography-preview.flag"), "");
        var typography = App.ProfileDirectory(root, typographyProgram);
        require(typography == Path.Combine(root, "Dayperch-0.8.4-Typography-Test") && typography != polish &&
            typography != baseline && typography != App.ProfileDirectory(root, flagged),
            "0.8.4 goes to a new local profile, including separation from 0.8.3");
        require(polish == Path.Combine(root, "Dayperch-0.8.3-Window-Polish-Test") &&
            polish != baseline && polish != App.ProfileDirectory(root, flagged),
            "window-polish preview has its own profile root, separate from ordinary and prior previews");
        string preview = App.ProfileDirectory(root, flagged);
        require(baseline == Path.Combine(root, "Dayperch") && preview != baseline,
            "normal and marked profiles resolve under the same local app-data root but cannot resolve to each other");
        var now = DateTime.Today.Date.AddHours(9);
        string Ics(string name) => "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Isolated startup//EN\r\n" +
            $"BEGIN:VEVENT\r\nUID:{Guid.NewGuid():N}@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
            $"DTSTART:{now:yyyyMMdd'T'HHmmss}\r\nDTEND:{now.AddHours(1):yyyyMMdd'T'HHmmss}\r\nSUMMARY:{name}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        string defaultIcs = Path.Combine(root, "must-not-read.ics");
        File.WriteAllText(defaultIcs, Ics("Default tracked sentinel edited afterward"));
        var otherId = Guid.NewGuid();
        var defaultSources = new CalendarSource[] {
            new(otherId, "Default must not load", defaultIcs, Ics("Default tracked sentinel")),
            new(Guid.NewGuid(), "Default subscription must not load", null, Ics("Default subscription sentinel"),
                new("https://example.invalid/default-sentinel", null, null, DateTimeOffset.UtcNow, Guid.NewGuid()))
        };
        new Vault(baseline).Save(defaultSources);
        var filters = new SourceFilters(baseline);
        if (!filters.Set(otherId, false)) throw new IOException("Unable to establish the default visibility sentinel.");
        string file = Path.Combine(baseline, "sources.dpapi");
        string marker = Path.Combine(baseline, "filters", otherId.ToString("N") + ".hidden");
        string Fingerprint(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        string first = Fingerprint(file), tracked = Fingerprint(defaultIcs), hidden = Fingerprint(marker);
        using (var lockedDefault = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var lockedTracked = new FileStream(defaultIcs, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var lockedFilter = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Pump(center.RestoreCalendars(personalized, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(personalized) &&
                center.GooglePreviewButton.Visibility == System.Windows.Visibility.Collapsed,
                "the new personalization profile never loads the locked normal vault or turns on the experimental Google entry");
            Pump(center.RestoreCalendars(restricted, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(restricted) &&
                center.GooglePreviewButton.Visibility == System.Windows.Visibility.Collapsed &&
                center.ImportButton.IsEnabled && center.SubscribeButton.IsEnabled,
                "Google developer mode off on an isolated startup leaves both local import and ordinary subscriptions usable");
            Pump(center.RestoreCalendars(timeProfile, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(timeProfile),
                "exact time preview leaves the locked default calendar and subscriptions untouched");
            Pump(center.RestoreCalendars(noteProfile, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(noteProfile),
                "notes and visual color preview leaves the locked normal source store untouched");
            Pump(center.RestoreCalendars(liquid, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(liquid),
                "visual revision does not recover the normal profile's locked day, sources or visibility");
            Pump(center.RestoreCalendars(auditProfile, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(auditProfile),
                "0.8.5 empty profile starts while the default vault and source sentinels are exclusively locked");
            Pump(center.RestoreCalendars(typography, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(typography),
                "0.8.4 startup does not import the locked neighboring normal calendar or its subscriptions");
            Pump(center.RestoreCalendars(polish, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(polish),
                "window-polish startup opens an empty profile without touching the locked default calendar");
            Pump(center.RestoreCalendars(preview, resumeAutomatic: false));
            require(center.Restored && center.ReminderSnapshot().Sources.Length == 0 && !Directory.Exists(preview),
                "fresh normal startup for the flagged profile shows no calendar with the entire sibling vault, tracking file and filter sentinel locked");
            var previewFolder = Path.Combine(root, "preview-input");
            Directory.CreateDirectory(previewFolder);
            var sourceFile = Path.Combine(previewFolder, "preview-tracked.ics");
            File.WriteAllText(sourceFile, Ics("Isolated updated preview event"));
            Guid previewId = Guid.NewGuid();
            Guid previewFeedId = Guid.NewGuid();
            new Vault(preview).Save([new(previewId, "Isolated tracked file", sourceFile, Ics("Prior preview snapshot")),
                new(previewFeedId, "Isolated subscription cache", null, Ics("Cached preview feed"),
                    new("https://example.invalid/isolated-sentinel", null, null, DateTimeOffset.UtcNow, Guid.NewGuid()))]);
            Pump(center.RestoreCalendars(preview, resumeAutomatic: false));
            var loaded = center.ReminderSnapshot().Sources;
            require(loaded.Length == 2 && loaded.Any(x => x.Source.Id == previewId &&
                x.Calendar.ForDay(now.Date).Any(i => i.Title == "Isolated updated preview event")) &&
                loaded.Any(x => x.Source.Id == previewFeedId && x.Source.Feed != null) &&
                new Vault(preview).Load().Any(x => x.Id == previewId && x.Text.Contains("Isolated updated preview event", StringComparison.Ordinal)),
                "startup refreshes only the isolated tracked file and reads only its own encrypted subscription cache");
            if (!new SourceFilters(preview).Set(previewFeedId, false)) throw new IOException("Preview filter could not be set.");
            Pump(center.RestoreCalendars(preview, resumeAutomatic: false));
            require(center.ReminderSnapshot().Sources.Select(x => x.Source.Id).SequenceEqual([previewId]),
                "startup applies visibility markers from the same isolation root as the calendar library");
        }
        require(Fingerprint(file) == first && Fingerprint(defaultIcs) == tracked && Fingerprint(marker) == hidden,
            "fictional default calendar vault, subscription metadata, tracking file and visibility marker remain byte-for-byte untouched");
    }

    private static void Pump(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = task.ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => frame.Continue = false)),
                TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        task.GetAwaiter().GetResult();
    }
}
