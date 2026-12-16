// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class BackupChecks
{
    internal static void Run(ControlCenter center, string root, Action<bool,string> require)
    {
        string work = Path.Combine(root, "backup-fixtures");
        string current = Path.Combine(work, "current");
        Directory.CreateDirectory(current);
        var day = new DateTime(2026, 12, 14);
        var task = new PlanEntry(Guid.NewGuid(), day, "Fictional backup task", null, true, false,
            ScheduledStart: day.AddHours(9), ScheduledEnd: day.AddHours(10));
        var write = new PlanStore(current);
        write.Load();
        write.Put(task);
        new Preferences(current).Save(new Options(Choice: ThemeChoice.Light, Colors: ColorSet.Azure), true);
        File.WriteAllText(Path.Combine(current, "google-token.dpapi"), "fictional-excluded-file");
        string archive = Path.Combine(work, "current.dayperch-backup");
        BackupPack.Export(current, archive);
        var bytes = File.ReadAllBytes(archive);
        var pack = BackupPack.Inspect(archive);
        string target = Path.Combine(work, "recovered");
        BackupPack.Restore(pack, target);
        var recovered = new PlanStore(target);
        recovered.Load();
        require(pack.HasSettings && pack.HasPlans && recovered.Snapshot.Single() == task &&
            new Preferences(target).Load().Options.Colors == ColorSet.Azure, "backup restores current settings and scheduled local task");
        require(Directory.GetFiles(target).Length == 2 && !File.Exists(Path.Combine(target,"google-token.dpapi")),
            "backup publishes exactly the two allowlisted files and excludes credentials");
        require(Rejected(() => BackupPack.Restore(pack, target)) && Rejected(() => BackupPack.Export(current, archive)) &&
            bytes.AsSpan().SequenceEqual(File.ReadAllBytes(archive)),
            "backup never replaces an existing recovery folder or archive");
        bytes[^1] ^= 0x01;
        var bad = Path.Combine(work, "corrupt.dayperch-backup");
        File.WriteAllBytes(bad, bytes);
        require(Rejected(() => BackupPack.Inspect(bad)) && !Directory.EnumerateDirectories(work, ".dayperch-stage-*").Any(),
            "backup rejects corrupt archives without leaving staging data");
        string legacy = Path.Combine(root, "candidate-upgrade-041-fixture");
        CheckLegacy(legacy, "legacy", "backup round-trips simulated legacy 0.4.1 plans and preferences");
        if (Environment.GetEnvironmentVariable("DAYPERCH_SYNTHETIC_080_BACKUP_FIXTURE") is { Length: > 0 } old)
            CheckLegacy(old, "actual-080", "backup round-trips the original 0.8 verifier's fictional saved files");
        require(center.ManualPage.Children.OfType<Button>().Any(b => b.Name == "LocalBackupButton" && b.IsTabStop),
            "Help exposes a keyboard-accessible local backup entry");
        var window = new BackupWindow(center, current) { ShowActivated = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            require(window.IsLoaded && window.Title == L.T("Backup.Open"),
                "the local backup window renders without starting file pickers or modifying a profile");
        }
        finally { window.Close(); }

        void CheckLegacy(string source, string stem, string test)
        {
            string a = Path.Combine(work, stem + ".dayperch-backup"), d = Path.Combine(work, stem);
            BackupPack.Export(source, a);
            BackupPack.Restore(BackupPack.Inspect(a), d);
            require(new[] { BackupPack.Settings, BackupPack.Plans }.All(name =>
                File.ReadAllBytes(Path.Combine(source, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(d, name)))), test);
        }
    }

    private static bool Rejected(Action action)
    {
        try { action(); return false; }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return true; }
    }
}
