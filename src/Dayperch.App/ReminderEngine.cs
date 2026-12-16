// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dayperch.App;

internal sealed record ReminderCandidate(string Id, DateTime StartsAt);

/// <summary>
/// Local wall-clock occurrences only. The caller supplies the current set of eligible items.
/// The ledger cannot create notifications of its own, even for a snoozed occurrence.
/// </summary>
internal sealed class ReminderEngine(string folder)
{
    private sealed record Stamp(long Sent, long? Snooze);
    private sealed record Ledger(int Version, Dictionary<string, Stamp> Entries);
    private const int Version = 1, MaxEntries = 50000, MaxBytes = 8 * 1024 * 1024;
    private const long Minute = TimeSpan.TicksPerMinute;
    private const long Grace = 10 * Minute;
    private const long Retention = 90 * TimeSpan.TicksPerDay;
    private static readonly object Gate = new();
    private static readonly byte[] Purpose = "Dayperch.Reminders"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5
    };
    private readonly string _path = Path.Combine(folder, "reminders.dpapi");

    public ReminderCandidate[] Poll(DateTime now, int minutesBefore, IReadOnlyList<ReminderCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (minutesBefore is not (0 or 5 or 10 or 15 or 30 or 60))
            throw new ArgumentOutOfRangeException(nameof(minutesBefore));
        var ready = new List<ReminderCandidate>();
        Update(now.Ticks, entries =>
        {
            bool waiting = entries.Values.Any(s => s.Snooze.HasValue);
            foreach (var item in candidates)
            {
                long normal = item.StartsAt.Ticks - minutesBefore * Minute;
                if (!waiting && !Due(now.Ticks, normal)) continue;
                string key = Key(item);
                if (entries.TryGetValue(key, out var stamp))
                {
                    if (stamp.Snooze is not long until || !Due(now.Ticks, until)) continue;
                }
                else if (!Due(now.Ticks, normal)) continue;

                // Mark before checking the next item, including duplicate IDs in this batch.
                entries[key] = new Stamp(now.Ticks, null);
                ready.Add(item);
            }
            return ready.Count > 0;
        });
        return ready.ToArray();
    }

    public void Snooze(DateTime now, IReadOnlyList<ReminderCandidate> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0) return;
        long until = now.AddMinutes(5).Ticks;
        Update(now.Ticks, entries =>
        {
            bool changed = false;
            foreach (var item in items)
            {
                string key = Key(item);
                if (!entries.TryGetValue(key, out var stamp) || stamp.Snooze == until) continue;
                entries[key] = stamp with { Snooze = until };
                changed = true;
            }
            return changed;
        });
    }

    private static bool Due(long now, long trigger) => now >= trigger && now - trigger <= Grace;

    private static string Key(ReminderCandidate item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.Id)) throw Invalid();
        // Include the local start independently of the ID. A reschedule invalidates old snoozes.
        string identity = item.StartsAt.Ticks.ToString(CultureInfo.InvariantCulture) + "/" + item.Id;
        byte[] input = Encoding.UTF8.GetBytes(identity);
        try { return Convert.ToHexString(SHA256.HashData(input)); }
        finally { CryptographicOperations.ZeroMemory(input); }
    }

    private void Update(long now, Func<Dictionary<string, Stamp>, bool> edit)
    {
        // Each operation reads its own snapshot. A failed write cannot poison in-memory deduplication.
        lock (Gate)
        {
            try
            {
                var entries = Read(out var original);
                bool changed = false;
                foreach (var (key, stamp) in entries)
                {
                    if (Math.Max(stamp.Sent, stamp.Snooze ?? 0) < now - Retention)
                    {
                        entries.Remove(key);
                        changed = true;
                    }
                    else if (stamp.Snooze < now - Grace)
                    {
                        entries[key] = stamp with { Snooze = null };
                        changed = true;
                    }
                }
                if (edit(entries) || changed) Save(entries, original);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                or SecurityException or CryptographicException or JsonException or NotSupportedException or ArgumentException)
            {
                // Do not expose a user's path, occurrence, or original exception in error text.
                throw Invalid();
            }
        }
    }

    private byte[]? ReadFile()
    {
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxBytes) throw Invalid();
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private Dictionary<string, Stamp> Read(out byte[]? original)
    {
        original = ReadFile();
        if (original == null) return new(StringComparer.Ordinal);
        byte[] clear = ProtectedData.Unprotect(original, Purpose, DataProtectionScope.CurrentUser);
        try
        {
            var ledger = JsonSerializer.Deserialize<Ledger>(clear, Json);
            if (ledger is not { Version: Version } || ledger.Entries == null || ledger.Entries.Count > MaxEntries)
                throw Invalid();
            foreach (var (key, stamp) in ledger.Entries)
                if (key.Length != 64 || !key.All(char.IsAsciiHexDigitUpper) || stamp == null ||
                    stamp.Sent < 0 || stamp.Sent > DateTime.MaxValue.Ticks ||
                    stamp.Snooze < 0 || stamp.Snooze > DateTime.MaxValue.Ticks) throw Invalid();
            return ledger.Entries;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private void Save(Dictionary<string, Stamp> entries, byte[]? original)
    {
        if (entries.Count > MaxEntries) throw Invalid();
        var clear = JsonSerializer.SerializeToUtf8Bytes(new Ledger(Version, entries), Json);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        if (encrypted.Length > MaxBytes) throw Invalid();

        Directory.CreateDirectory(folder);
        string pending = Path.Combine(folder, $".reminders-{Guid.NewGuid():N}.tmp");
        bool staged = false;
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                stream.Write(encrypted);
                stream.Flush(flushToDisk: true);
            }
            if (original == null) File.Move(pending, _path);
            else
            {
                var current = ReadFile();
                if (current == null || !current.AsSpan().SequenceEqual(original)) throw Invalid();
                File.Replace(pending, _path, null);
            }
            staged = false;
        }
        finally { if (staged) File.Delete(pending); }
    }

    private static InvalidDataException Invalid() => new("Reminder storage unavailable.");
}
