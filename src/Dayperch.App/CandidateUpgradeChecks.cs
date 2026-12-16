// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Dayperch.Core;

namespace Dayperch.App;

internal static class CandidateUpgradeChecks
{
    internal static void Run(string directory, Action<bool, string> require)
    {
        string legacy = Path.Combine(directory, "candidate-upgrade-041-fixture");
        string upgraded = Path.Combine(directory, "candidate-upgrade-050-copy");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(upgraded);
        var day = new DateTime(2026, 12, 14);
        const string category = "Fictional study";
        const string categoryColor = "#28447A";
        var rules = new CategoryMap();
        rules.Set(category, true, categoryColor);
        // Reconstruct the 0.4.1 v4 wire shapes, not the current app's writer.
        File.WriteAllBytes(Path.Combine(legacy, "preferences.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 4, Choice = ThemeChoice.Light, Layer = Placement.Normal, Cjk = "Microsoft YaHei UI",
            Latin = "Segoe UI", Opacity = .88, Locked = false, PassThrough = false, Month = true,
            Colors = ColorSet.Azure, Radius = 2, CardWidth = 420, CardHeight = 490, TextSize = 15, LineGap = 4,
            Visible = true, ShowLocations = true, ShowProgress = true, QuietStart = true,
            FirstDay = DayOfWeek.Monday, Compact = false, RefreshMinutes = 30, ReminderMinutes = 10,
            ShowCompleted = true, DefaultDuration = 45, CategoryRules = rules.Encode()
        }));
        var timed = new { Id = Guid.NewGuid(), Day = day, Title = "Fictional timed task", Time = (TimeSpan?)null,
            IsTask = true, Done = false, End = (DateTime?)null, Category = category, PlannedMinutes = 30,
            LoggedMinutes = 12, LoggedExtraSeconds = 37 };
        var local = new { Id = Guid.NewGuid(), Day = day, Title = "Fictional local event", Time = (TimeSpan?)TimeSpan.FromHours(9),
            IsTask = false, Done = false, End = (DateTime?)day.AddHours(10), Category = category, PlannedMinutes = 0,
            LoggedMinutes = 0, LoggedExtraSeconds = 0 };
        ProtectFile(legacy, "plans.dpapi", "Dayperch.Plans"u8.ToArray(), new { Version = 4, Entries = new[] { timed, local } });

        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Fictional upgrade//EN\r\n" +
            "BEGIN:VEVENT\r\nUID:fixture-041@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
            "DTSTART:20261214T110000\r\nDTEND:20261214T120000\r\nSUMMARY:Fictional imported event\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var source = new { Id = Guid.NewGuid(), Name = "Fictional imported copy", Path = (string?)null, Text = ics, ColorHex = "#5577AA" };
        ProtectFile(legacy, "sources.dpapi", "Dayperch.Sources"u8.ToArray(), new { Version = 3, Sources = new[] { source } });

        string[] names = ["preferences.json", "plans.dpapi", "sources.dpapi"];
        var originalHashes = names.Select(name => Hash(Path.Combine(legacy, name))).ToArray();
        foreach (string name in names) File.Copy(Path.Combine(legacy, name), Path.Combine(upgraded, name));
        var preferences = new Preferences(upgraded);
        var (options, month) = preferences.Load();
        var plans = new PlanStore(upgraded);
        plans.Load();
        var loaded = new CalendarLibrary(new Vault(upgraded));
        loaded.Load(day);
        var task = plans.Snapshot.Single(entry => entry.Id == timed.Id);
        var item = plans.Snapshot.Single(entry => entry.Id == local.Id);
        require(month && options.Choice == ThemeChoice.Light && options.Colors == ColorSet.Azure && options.CardWidth == 420 &&
            options.QuietStart && options.ShowCompleted && options.ReminderMinutes == 10 && options.DefaultDuration == 45 &&
            !options.DeveloperModeEnabled && new CategoryMap(options.CategoryRules).Color(category) == categoryColor,
            "0.4.1 synthetic v4 preferences and category color load from an isolated copy without enabling developer mode");
        require(plans.Writable && task.IsTask && !task.Done && task.PlannedMinutes == 30 && task.TotalLoggedSeconds == 757 &&
            task.Category == category && !item.IsTask && item.Category == category && item.Time == TimeSpan.FromHours(9) &&
            item.End == day.AddHours(10) && item.EventColorHex == null && item.Repeat == CalendarRepeat.None,
            "0.4.1 synthetic encrypted v4 task seconds, dates, event duration and categories survive loading");
        require(loaded.Snapshot.Single().Source is { Path: null, ColorHex: "#5577AA" } &&
            loaded.Snapshot.Single().Source.Id == source.Id &&
            loaded.Snapshot.Single().Calendar.ForDay(day).Single().Title == "Fictional imported event",
            "0.4.1 synthetic encrypted v3 source keeps the imported copy and original color");

        preferences.Save(options with { CardWidth = 432 }, month);
        plans.Put(task with { Title = "Fictional timed task, edited after copying" });
        require(PlanVersion(upgraded) == 4,
            "an ordinary write keeps v4 compatibility for the copied timed task");
        plans.Put(item with { EventColorHex = "#AA6677" });
        require(PlanVersion(upgraded) == 5, "adding a new explicit event color upgrades only the copied plan file to v5");
        var restarted = new PlanStore(upgraded);
        restarted.Load();
        var restartedLibrary = new CalendarLibrary(new Vault(upgraded));
        restartedLibrary.Load(day);
        var restartedOptions = new Preferences(upgraded).Load();
        require(restartedOptions.Month && restartedOptions.Options.CardWidth == 432 &&
            new CategoryMap(restartedOptions.Options.CategoryRules).Color(category) == categoryColor &&
            restarted.Snapshot.Single(entry => entry.Id == timed.Id) is
                { TotalLoggedSeconds: 757, Title: "Fictional timed task, edited after copying" } &&
            restarted.Snapshot.Single(entry => entry.Id == local.Id) == (item with { EventColorHex = "#AA6677" }) &&
            restartedLibrary.Snapshot.Single().Source.Id == source.Id,
            "candidate saves and reloads the copied settings and updated event without losing seconds, category or imported source");
        require(names.Select(name => Hash(Path.Combine(legacy, name))).SequenceEqual(originalHashes),
            "all original synthetic 0.4.1 profile files remain byte-for-byte intact after upgrading the copy");
    }

    private static int PlanVersion(string folder)
    {
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder, "plans.dpapi")),
            "Dayperch.Plans"u8.ToArray(), DataProtectionScope.CurrentUser);
        try
        {
            using var json = JsonDocument.Parse(clear);
            return json.RootElement.GetProperty("Version").GetInt32();
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void ProtectFile(string folder, string name, byte[] purpose, object document)
    {
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(document);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, name), ProtectedData.Protect(clear, purpose, DataProtectionScope.CurrentUser));
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
}
