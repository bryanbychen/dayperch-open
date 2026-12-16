// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Text;
using Dayperch.Core;

namespace Dayperch.App;

internal static class LibraryChecks
{
    internal static void Run(string root, Action<bool, string> require)
    {
        var today = new DateTime(2026, 12, 14);
        string fixture = Path.Combine(Path.GetFullPath(root), $"library-{Guid.NewGuid():N}");
        string folder = Path.Combine(fixture, "protected");
        string database = Path.Combine(folder, "sources.dpapi");
        string copy = Path.Combine(fixture, "副本.ics");
        string tracked = Path.Combine(fixture, "tracked-private-marker.ics");
        const string marker = "Dayperch-Secret-Calendar-35219";
        const string latest = "Updated session";

        CalendarLibrary Reopen()
        {
            var instance = new CalendarLibrary(new Vault(folder));
            instance.Load(today);
            return instance;
        }

        void Reject(Action operation, string check, bool allowIo = false)
        {
            bool rejected = false;
            try { operation(); }
            catch (InvalidDataException) { rejected = true; }
            catch (IOException) when (allowIo) { rejected = true; }
            require(rejected, check);
        }

        string Title(CalendarLibrary library, Guid id) => library.Snapshot
            .Single(s => s.Source.Id == id).Calendar.ForDay(today).Single().Title;

        Directory.CreateDirectory(fixture);
        try
        {
            File.WriteAllText(copy, Ics("copy", marker), new UTF8Encoding(true));
            var library = Reopen();
            var untitled = LocalCalendar.Parse(Ics("untitled", ""), today);
            require(untitled.ForDay(today).Single().Title == (L.English ? "Untitled event" : "无标题") &&
                untitled.Preview(today).Single().Title == untitled.ForDay(today).Single().Title &&
                LocalCalendar.Parse(Ics("literal", "无标题"), today).ForDay(today).Single().Title == "无标题",
                "missing summaries get a localized label without translating literal event titles");
            var draft = CalendarLibrary.Prepare(copy, today);
            require(draft.Calendar.ForDay(today).Single().Title == marker &&
                library.Snapshot.Length == 0 && !Directory.Exists(folder) &&
                Directory.GetFileSystemEntries(fixture).Length == 1,
                "preview can be discarded without creating a store or changing the library");

            library.Add(draft, false);
            var imported = library.Snapshot.Single().Source;
            var duplicate = CalendarLibrary.Prepare(copy, today);
            Reject(() => library.Add(duplicate, false), "reimporting the same calendar is rejected");

            File.WriteAllText(copy, Ics("copy-2", "Second copy"));
            var second = CalendarLibrary.Prepare(copy, today);
            library.Add(second, false);
            File.WriteAllText(copy, Ics("copy-3", "New version"));
            var third = CalendarLibrary.Prepare(copy, today);
            library.Add(third, true);
            File.WriteAllText(copy, Ics("copy-3", "Edited version"));
            library.Refresh(third.Source.Id, today);
            var named = Reopen().Snapshot;
            require(named.Select(s => s.Source.Name).SequenceEqual(new[] { "副本", "副本 (2)", "副本 (3)" }),
                "same-name imports receive distinct persistent names even after tracked refresh");
            string standalonePrompt = ControlCenter.RemovalPrompt(named[1]);
            string trackedPrompt = ControlCenter.RemovalPrompt(named[2]);
            string countText = L.English ? "Events in range  1" : "1 项日程";
            require(standalonePrompt.Contains("副本 (2)") && standalonePrompt.Contains(L.English ? "Standalone copy" : "独立副本") &&
                standalonePrompt.Contains(countText) && trackedPrompt.Contains(L.English ? "Tracked file" : "跟踪文件") &&
                trackedPrompt.Contains("副本 (3)") && trackedPrompt.Contains(countText),
                "removal confirmation identifies the source, storage mode and occurrence count");
            library.Remove(third.Source.Id);
            library.Remove(second.Source.Id);
            File.Delete(copy);
            library = Reopen();
            require(library.Snapshot.Single().Source.Path == null && Title(library, imported.Id) == marker,
                "standalone copy survives deletion of the original and a fresh load");

            File.WriteAllText(tracked, Ics("tracked", "Original session"));
            library.Add(CalendarLibrary.Prepare(tracked, today), true);
            Guid id = library.Snapshot.Single(s => s.Source.Path == tracked).Source.Id;
            File.WriteAllText(tracked, Ics("tracked", latest));
            library = Reopen();
            require(Title(library, id) == "Original session", "startup uses the tracked snapshot until refresh");
            library.Refresh(id, today);
            require(Title(library, id) == latest && Title(Reopen(), id) == latest &&
                Title(library, imported.Id) == marker, "refresh updates only the tracked calendar and persists it");

            var encrypted = File.ReadAllBytes(database);
            require(encrypted.Length != 0 && !Contains(encrypted, marker) &&
                !Contains(encrypted, Path.GetFileName(tracked)) && !Contains(encrypted, latest) &&
                Directory.GetFileSystemEntries(folder).Length == 1,
                "saved library has no plaintext title, tracked filename, temp or backup file");

            File.WriteAllText(tracked, "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\n");
            Reject(() => library.Refresh(id, today), "truncated update rejected", allowIo: true);
            File.Delete(tracked);
            Reject(() => library.Refresh(id, today), "missing tracked file rejected", allowIo: true);
            require(Title(library, id) == latest && Title(Reopen(), id) == latest &&
                File.ReadAllBytes(database).AsSpan().SequenceEqual(encrypted),
                "failed refresh preserves both the visible event and the last good encrypted snapshot");

            const string empty = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Empty//EN\r\nEND:VCALENDAR\r\n";
            File.WriteAllText(tracked, empty);
            var pending = library.Refresh(id, today);
            require(pending != null && Title(library, id) == latest && Title(Reopen(), id) == latest &&
                File.ReadAllBytes(database).AsSpan().SequenceEqual(encrypted),
                "automatic refresh and discarded empty preview leave the good encrypted snapshot untouched");
            File.WriteAllText(tracked, empty.Replace("Empty", "AnotherExport"));
            Reject(() => library.ConfirmEmpty(pending!), "approval cannot transfer to a different empty export");
            require(Title(library, id) == latest && File.ReadAllBytes(database).AsSpan().SequenceEqual(encrypted),
                "a stale confirmation never modifies the original entry");
            var reviewed = library.Refresh(id, today);
            library.ConfirmEmpty(reviewed!);
            var confirmed = Reopen().Snapshot.Single(s => s.Source.Id == id);
            require(confirmed.Calendar.Count == 0 && confirmed.Source.Text == File.ReadAllText(tracked) &&
                Title(library, imported.Id) == marker, "only an explicitly reviewed empty document can clear the tracked schedule");

            File.WriteAllText(tracked, Ics("tracked", "Do not overwrite"));
            var original = File.ReadAllBytes(tracked);
            library.Remove(id);
            require(Reopen().Snapshot.Single().Source.Id == imported.Id &&
                File.ReadAllBytes(tracked).AsSpan().SequenceEqual(original),
                "removing a tracked source leaves the original file byte-for-byte intact");
            library.Remove(imported.Id);
            require(Reopen().Snapshot.Length == 0, "removing the final source persists an empty library");

            var broken = new CalendarSource(Guid.NewGuid(), "Broken", null,
                "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nEND:VCALENDAR\r\n");
            var store = new Vault(folder);
            store.Save([broken, imported]);
            var beforePartialRead = File.ReadAllBytes(database);
            var partialLibrary = Reopen();
            require(partialLibrary.FailedCount == 1 && partialLibrary.Snapshot.Length == 1 &&
                Title(partialLibrary, imported.Id) == marker, "a malformed calendar does not hide a readable sibling");
            Reject(() => partialLibrary.Remove(imported.Id), "partial library rejects destructive edits");
            Reject(() => partialLibrary.Add(second, false), "partial library rejects new imports");
            require(store.Load().Single(s => s.Id == broken.Id) == broken &&
                File.ReadAllBytes(database).AsSpan().SequenceEqual(beforePartialRead),
                "partial reads and rejected writes preserve all encrypted source bytes");

            store.Save([broken, draft.Source]);
            var mixed = Reopen();
            File.WriteAllText(draft.Source.Path!, Ics("tracked", "Healthy feed"));
            // Hold a Windows handle that permits reading but denies deletion/replacement.
            var lockedBytes = File.ReadAllBytes(database);
            using (File.Open(database, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool refused = false;
                try { mixed.Refresh(draft.Source.Id, today); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { refused = true; }
                require(refused && File.ReadAllBytes(database).AsSpan().SequenceEqual(lockedBytes) &&
                    Title(mixed, draft.Source.Id) == marker && Directory.GetFiles(folder, "*.tmp").Length == 0,
                    "G08 denied replacement leaves previous data and the current view intact with no staged copy");
            }
            mixed.Refresh(draft.Source.Id, today);
            require(store.Load()[0] == broken && Title(Reopen(), draft.Source.Id) == "Healthy feed",
                "refresh of a healthy file preserves a malformed sibling and its position");
            store.Save([broken, imported]);
            File.WriteAllText(draft.Source.Path!, Ics("tracked", "Outdated view"));
            Reject(() => mixed.Refresh(draft.Source.Id, today), "a stale in-memory view cannot overwrite a changed vault");
            require(store.Load()[1] == imported, "stale write leaves the newer snapshot intact");
            var damaged = File.ReadAllBytes(database)[..16];
            File.WriteAllBytes(database, damaged);
            Reject(() => Reopen(), "corrupt vault cannot be loaded as an empty library");
            Reject(() => new Vault(folder).Save([]), "corrupt vault blocks subsequent overwrite");
            require(File.ReadAllBytes(database).AsSpan().SequenceEqual(damaged),
                "unreadable vault preserved for recovery");
        }
        finally
        {
            File.Delete(copy);
            File.Delete(tracked);
            if (Directory.Exists(folder))
            {
                File.Delete(database);
                Directory.Delete(folder);
            }
            Directory.Delete(fixture);
        }
    }

    private static bool Contains(byte[] bytes, string value) =>
        bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) >= 0 ||
        bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)) >= 0;

    private static string Ics(string id, string title) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Library checks//EN\r\n" +
        $"BEGIN:VEVENT\r\nUID:{id}@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
        $"DTSTART:20261214T090000\r\nDTEND:20261214T093000\r\nSUMMARY:{title}\r\n" +
        "END:VEVENT\r\nEND:VCALENDAR\r\n";
}
