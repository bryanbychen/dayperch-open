// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed record PlanEntry(Guid Id, DateTime Day, string Title, TimeSpan? Time, bool IsTask, bool Done,
    [property: JsonRequired] DateTime? End = null, [property: JsonRequired] string Category = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int PlannedMinutes = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int LoggedMinutes = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int LoggedExtraSeconds = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EventColorHex = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CalendarRepeat Repeat = CalendarRepeat.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? RepeatUntil = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? ScheduledStart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? ScheduledEnd = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskWorkBlock[]? WorkBlocks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] TaskRepeatRule TaskRepeat = TaskRepeatRule.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RepeatGenerated = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LocalNote = null)
{
    [JsonIgnore] internal int TotalLoggedSeconds => LoggedMinutes * 60 + LoggedExtraSeconds;
}

internal static class PersonalAgenda
{
    internal static bool Includes(PlanEntry entry, DateTime day) =>
        CalendarRecurrence.OnDay(entry, day).Any();

    internal static bool HasEvents(PlanEntry[] plans, DateTime day, bool showCompleted, CategoryMap? categories = null) =>
        Array.Exists(plans, p => (showCompleted || !p.Done) && Includes(p, day) && categories?.Visible(p.Category) != false);

    internal static AgendaItem[] ForDay(PlanEntry[] plans, DateTime day, CategoryMap? categories = null) =>
        plans.Where(p => !p.IsTask && categories?.Visible(p.Category) != false)
            .SelectMany(p => CalendarRecurrence.OnDay(p, day).Select(slot =>
                new AgendaItem(p.Title, "", slot.Start, slot.End, slot.AllDay)
                {
                    Categories = p.Category.Length == 0 ? [] : [p.Category],
                    EventColorHex = p.EventColorHex,
                    ColorHex = CalendarProjection.PersonalColor,
                    IsRepeating = p.Repeat != CalendarRepeat.None
                })).OrderByDescending(x => x.AllDay).ThenBy(x => x.Start).ToArray();
}

// User-authored plans have a separate file and protection purpose from imported calendars.
internal sealed class PlanStore(string folder)
{
    private sealed record Document(int Version, PlanEntry[] Entries);
    private sealed record LegacyEntry(Guid Id, DateTime Day, string Title, TimeSpan? Time, bool IsTask, bool Done);
    private sealed record LegacyDocument(int Version, LegacyEntry[] Entries);
    private const int Version = 8;
    private const int MaxBytes = 8 * 1024 * 1024;
    internal const int MaxTitle = 180, MaxCategory = 48, MaxLocalNote = 1000;
    private static readonly byte[] Purpose = "Dayperch.Plans"u8.ToArray();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // v7 nests bounded work-block objects under each task; the depth stays intentionally capped.
        MaxDepth = 8
    };
    private readonly string _path = Path.Combine(Path.GetFullPath(folder), "plans.dpapi");
    private byte[]? _revision;
    private PlanEntry[] _entries = [];
    internal bool Writable { get; private set; }
    internal PlanEntry[] Snapshot => (PlanEntry[])_entries.Clone();

    internal void Load()
    {
        Writable = false;
        var bytes = ReadFile();
        if (bytes == null)
        {
            _entries = [];
            _revision = null;
        }
        else
        {
            try
            {
                byte[] clear = ProtectedData.Unprotect(bytes, Purpose, DataProtectionScope.CurrentUser);
                try
                {
                    // Read v1 into memory. Only the next successful edit upgrades the encrypted document.
                    var root = JsonSerializer.Deserialize<JsonElement>(clear, Json);
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var schema) ||
                        schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version)) throw Invalid();
                    var entries = version switch
                    {
                        1 => root.Deserialize<LegacyDocument>(Json)!.Entries.Select(x => x == null ? throw Invalid() :
                            new PlanEntry(x.Id, x.Day, x.Title, x.Time, x.IsTask, x.Done)).ToArray(),
                        2 or 3 or 4 or 5 or 6 or 7 or Version => root.Deserialize<Document>(Json)!.Entries,
                        _ => throw Invalid()
                    };
                    if (version == 2 && entries.Any(x => x != null && (x.PlannedMinutes != 0 || x.LoggedMinutes != 0))) throw Invalid();
                    if (version < 4 && entries.Any(x => x != null && x.LoggedExtraSeconds != 0)) throw Invalid();
                    if (version < 5 && root.TryGetProperty("Entries", out var oldEntries) && oldEntries.ValueKind == JsonValueKind.Array &&
                        oldEntries.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object &&
                            (x.TryGetProperty("EventColorHex", out _) || x.TryGetProperty("Repeat", out _) ||
                             x.TryGetProperty("RepeatUntil", out _)))) throw Invalid();
                    if (version < 6 && root.TryGetProperty("Entries", out var scheduleEntries) &&
                        scheduleEntries.ValueKind == JsonValueKind.Array && scheduleEntries.EnumerateArray().Any(x =>
                            x.ValueKind == JsonValueKind.Object && (x.TryGetProperty("ScheduledStart", out _) ||
                            x.TryGetProperty("ScheduledEnd", out _)))) throw Invalid();
                    if (version < 7 && root.TryGetProperty("Entries", out var v7Entries) &&
                        v7Entries.ValueKind == JsonValueKind.Array && v7Entries.EnumerateArray().Any(x =>
                            x.ValueKind == JsonValueKind.Object && (x.TryGetProperty("WorkBlocks", out _) ||
                            x.TryGetProperty("TaskRepeat", out _) || x.TryGetProperty("RepeatGenerated", out _)))) throw Invalid();
                    if (version < 8 && root.TryGetProperty("Entries", out var noteEntries) && noteEntries.ValueKind == JsonValueKind.Array &&
                        noteEntries.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("LocalNote", out _))) throw Invalid();
                    Validate(entries);
                    _entries = entries;
                    _revision = SHA256.HashData(bytes);
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                throw Invalid();
            }
        }
        Writable = true;
    }

    internal static bool TryNormalizeLocalNote(string? value, out string? note)
    {
        note = null;
        if (value == null) return true;
        string normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalized.Any(c => char.IsControl(c) && c is not ('\n' or '\t'))) return false;
        normalized = normalized.Trim();
        if (normalized.Length == 0) return true;
        if (normalized.Length > MaxLocalNote) return false;
        try { _ = Utf8.GetByteCount(normalized); }
        catch (EncoderFallbackException) { return false; }
        note = normalized;
        return true;
    }

    internal void Put(PlanEntry entry)
    {
        if (!TryNormalizeLocalNote(entry.LocalNote, out var note)) throw Invalid();
        entry = entry with { LocalNote = note };
        int index = Array.FindIndex(_entries, x => x.Id == entry.Id);
        if (index < 0) Commit([.. _entries, entry]);
        else
        {
            var next = Snapshot;
            next[index] = entry;
            Commit(next);
        }
    }

    internal bool TryReplace(PlanEntry[] expected, PlanEntry[] replacements)
    {
        if (!Writable || expected.Length == 0 || expected.Length != replacements.Length) return false;
        var next = Snapshot;
        var indices = next.Select((entry, i) => (entry.Id, i)).ToDictionary(x => x.Id, x => x.i);
        HashSet<Guid> seen = [];
        for (int i = 0; i < expected.Length; i++)
        {
            var before = expected[i];
            var after = replacements[i];
            if (!before.IsTask || !after.IsTask || before.Id != after.Id || !seen.Add(before.Id) ||
                !indices.TryGetValue(before.Id, out int index) || next[index] != before ||
                !TaskSchedule.Valid(after) ||
                before != (after with { ScheduledStart = before.ScheduledStart, ScheduledEnd = before.ScheduledEnd, WorkBlocks = before.WorkBlocks }))
                return false;
            next[index] = after;
        }
        Commit(next);
        return true;
    }

    internal bool Toggle(Guid id)
    {
        var task = _entries.FirstOrDefault(x => x.Id == id && x.IsTask);
        if (task == null) return false;
        var completed = task with { Done = !task.Done };
        if (completed.Done && !task.RepeatGenerated && task.TaskRepeat != TaskRepeatRule.None)
        {
            var next = TaskSchedule.RepeatNext(task);
            completed = completed with { RepeatGenerated = true };
            var all = _entries.Select(x => x.Id == task.Id ? completed : x).ToArray();
            if (next != null && !all.Any(x => x.Id == next.Id)) Commit([.. all, next]);
            else Commit(all);
        }
        else Put(completed);
        return true;
    }

    internal void Remove(Guid id)
    {
        var next = _entries.Where(x => x.Id != id).ToArray();
        if (next.Length != _entries.Length) Commit(next);
    }

    private byte[]? ReadFile()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is <= 0 or > MaxBytes) throw Invalid();
            byte[] data = new byte[checked((int)file.Length)];
            file.ReadExactly(data);
            return data;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private void Commit(PlanEntry[] next)
    {
        if (!Writable) throw Invalid();
        Validate(next);
        next = next.Select(x => x.EventColorHex is { } color ? x with { EventColorHex = color.ToUpperInvariant() } : x).ToArray();
        int version = next.Any(x => x.LocalNote != null) ? Version :
            next.Any(x => x.WorkBlocks != null || x.TaskRepeat != TaskRepeatRule.None || x.RepeatGenerated) ? 7 :
            next.Any(x => x.ScheduledStart.HasValue) ? 6 :
            next.Any(x => x.EventColorHex != null || x.Repeat != CalendarRepeat.None) ? 5 : next.Any(x => x.LoggedExtraSeconds != 0) ? 4 : next.Any(x => x.PlannedMinutes > 0) ? 3 : 2;
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new Document(version, next), Json);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        if (encrypted.Length > MaxBytes) throw Invalid();
        byte[] nextRevision = SHA256.HashData(encrypted);

        string folderPath = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(folderPath);
        string pending = Path.Combine(folderPath, $".plans-{Guid.NewGuid():N}.tmp");
        bool staged = false;
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                stream.Write(encrypted);
                stream.Flush(flushToDisk: true);
            }

            // Never overwrite a file removed, replaced or damaged since the last successful read.
            byte[]? existing;
            try { existing = ReadFile(); }
            catch (InvalidDataException) { Writable = false; throw; }
            if (existing == null ? _revision != null :
                _revision == null || !_revision.AsSpan().SequenceEqual(SHA256.HashData(existing)))
            {
                Writable = false;
                throw Invalid();
            }
            if (existing == null) File.Move(pending, _path);
            else File.Replace(pending, _path, null);
            staged = false;
            _revision = nextRevision;
            _entries = next;
        }
        finally
        {
            if (staged) File.Delete(pending);
        }
    }

    private static void Validate(PlanEntry[] entries)
    {
        if (entries == null || entries.Length > 5000) throw Invalid();
        HashSet<Guid> ids = [];
        HashSet<Guid> workIds = [];
        foreach (var entry in entries)
        {
            if (entry == null || entry.Id == Guid.Empty || !ids.Add(entry.Id) || entry.Day.TimeOfDay != TimeSpan.Zero ||
                entry.Day.Kind != DateTimeKind.Unspecified || string.IsNullOrWhiteSpace(entry.Title) ||
                entry.Title.Length > MaxTitle || entry.Title.Any(char.IsControl) ||
                entry.Category == null || entry.Category.Length > MaxCategory || entry.Category.Any(char.IsControl) ||
                entry.Category != entry.Category.Trim() || (!entry.IsTask && entry.Done) ||
                (!entry.IsTask && entry.Time == null && entry.Day == DateTime.MaxValue.Date)) throw Invalid();
            if (entry.PlannedMinutes is < 0 or > TaskProgress.MaxMinutes || entry.LoggedMinutes is < 0 or > TaskProgress.MaxMinutes ||
                entry.LoggedExtraSeconds is < 0 or >= 60 || entry.TotalLoggedSeconds > TaskProgress.MaxMinutes * 60 ||
                (entry.PlannedMinutes == 0 && entry.TotalLoggedSeconds > 0) || (!entry.IsTask && entry.PlannedMinutes != 0)) throw Invalid();
            if (!TaskSchedule.Valid(entry) || TaskSchedule.Blocks(entry).Any(block => !workIds.Add(block.Id))) throw Invalid();
            if (!Enum.IsDefined(entry.Repeat) ||
                (entry.Repeat == CalendarRepeat.None ? entry.RepeatUntil != null : entry.IsTask) ||
                (entry.RepeatUntil is { } until && (until.Kind != DateTimeKind.Unspecified || until.TimeOfDay != TimeSpan.Zero ||
                    until < entry.Day)) || (entry.Repeat != CalendarRepeat.None && entry.End is { } repeatEnd &&
                    (repeatEnd - entry.Day - entry.Time.GetValueOrDefault()).TotalDays > 31)) throw Invalid();
            if (entry.LocalNote != null && (entry.IsTask || !TryNormalizeLocalNote(entry.LocalNote, out var note) ||
                note != entry.LocalNote)) throw Invalid();
            if (entry.EventColorHex is { } eventColor && (entry.IsTask || !CalendarSource.ValidColor(eventColor))) throw Invalid();
            if (entry.Time is { } time && (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1) ||
                time.Ticks % TimeSpan.TicksPerMinute != 0)) throw Invalid();
            if (entry.End is { } end && (entry.IsTask || end.Kind != DateTimeKind.Unspecified ||
                end.Ticks % TimeSpan.TicksPerMinute != 0 || end <= entry.Day + entry.Time.GetValueOrDefault() ||
                (!entry.Time.HasValue && end.TimeOfDay != TimeSpan.Zero))) throw Invalid();
            try { _ = Utf8.GetByteCount(entry.Title); _ = Utf8.GetByteCount(entry.Category); }
            catch (EncoderFallbackException) { throw Invalid(); }
        }
    }

    private static InvalidDataException Invalid() => new("Invalid, changed or unreadable plans.");
}
