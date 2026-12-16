// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed record LoadedSource(CalendarSource Source, LocalCalendar Calendar)
{
    public string Caption => Source.Name + "  ·  " + (Source.Feed != null ? L.T("Sync.Kind") : Source.Path == null ? L.T("Import.CopyLabel") : L.T("Import.TrackedLabel"));
    public DateTime? FocusDate(DateTime today) => Calendar.NextDate(today) ?? Calendar.LastDate;
}

internal sealed record EmptyRefresh(LoadedSource Previous, LoadedSource Candidate);

// A single dispatcher command owns the library until its background work completes.
// Never expose a change to the cards before its encrypted snapshot is committed.
internal sealed class CalendarLibrary(Vault vault)
{
    public LoadedSource[] Snapshot { get; private set; } = [];
    public int FailedCount { get; private set; }
    private bool _ready;
    private CalendarSource[] _stored = [];

    public void Load(DateTime today)
    {
        _ready = false;
        var stored = vault.Load();
        var readable = new List<LoadedSource>(stored.Length);
        foreach (var source in stored)
        {
            try { readable.Add(new LoadedSource(source, LocalCalendar.Parse(source.Text, today))); }
            catch (InvalidDataException) { /* Leave this source intact in the original encrypted vault. */ }
        }
        Snapshot = readable.ToArray();
        FailedCount = stored.Length - Snapshot.Length;
        _stored = stored;
        _ready = true;
    }

    public static LoadedSource Prepare(string path, DateTime today)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            !Path.IsPathFullyQualified(path) || !path.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) ||
            path.AsSpan(2).IndexOfAny(':', '\0') >= 0 || new DriveInfo(path[..3]).DriveType == DriveType.Network)
            throw new InvalidDataException(L.T("Import.LocalOnly"));
        path = Path.GetFullPath(path);
        string name = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException(L.T("Import.NoName"));
        string text = ReadText(path);
        return new LoadedSource(new CalendarSource(Guid.NewGuid(), name, path, text), LocalCalendar.Parse(text, today));
    }

    private static string ReadText(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > LocalCalendar.MaxBytes)
            throw new InvalidDataException(L.T("Import.Size"));
        byte[] data = new byte[(int)file.Length];
        file.ReadExactly(data);
        try { return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new InvalidDataException(L.T("Import.Encoding")); }
    }

    public void Add(LoadedSource candidate, bool track)
    {
        EnsureWritable();
        if (FailedCount > 0) throw new InvalidDataException(L.T("Import.Partial", FailedCount));
        if (Snapshot.Length >= 8) throw new InvalidDataException(L.T("Import.Maximum"));
        if (Snapshot.Any(s => (candidate.Source.Feed is { } feed
            ? s.Source.Feed?.Address == feed.Address : s.Source.Text == candidate.Source.Text) || (candidate.Source.Path != null &&
            string.Equals(candidate.Source.Path, s.Source.Path, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException(L.T("Import.Duplicate"));
        string name = candidate.Source.Name;
        for (int n = 2; Snapshot.Any(s => string.Equals(s.Source.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{candidate.Source.Name} ({n})";
        candidate = candidate with { Source = candidate.Source with { Name = name, Path = track ? candidate.Source.Path : null } };
        Commit([.. Snapshot, candidate]);
    }

    public void Remove(Guid id)
    {
        if (FailedCount > 0) throw new InvalidDataException(L.T("Import.Partial", FailedCount));
        Commit(Snapshot.Where(s => s.Source.Id != id).ToArray());
    }

    // A transient empty export must never silently replace the last usable schedule.
    public EmptyRefresh? Refresh(Guid id, DateTime today)
    {
        EnsureWritable();
        var original = Snapshot.Single(s => s.Source.Id == id);
        var next = Prepare(original.Source.Path ?? throw new InvalidDataException(L.T("Import.Detached")), today);
        if (next.Source.Text == original.Source.Text) return null;
        var updated = next with { Source = original.Source with { Text = next.Source.Text } };
        if (original.Calendar.Count > 0 && updated.Calendar.Count == 0)
            return new EmptyRefresh(original, updated);
        Replace(original, updated);
        return null;
    }

    public void ConfirmEmpty(EmptyRefresh pending)
    {
        EnsureWritable();
        var (previous, candidate) = pending;
        if (!Snapshot.Contains(previous) || previous.Source.Path is not { } path ||
            ReadText(path) != candidate.Source.Text)
            throw new InvalidDataException(L.T("Import.Changed"));
        // Commit exactly the reviewed snapshot, never data read after confirmation.
        Replace(previous, candidate);
    }

    // Called under the dispatcher's commit lock. A new URL or a newer refresh supersedes this ticket.
    public bool CommitFeed(LoadedSource previous, LoadedSource candidate)
    {
        EnsureWritable();
        var prior = previous.Source;
        var next = candidate.Source;
        if (prior.Feed == null || next.Feed == null || next.Id != prior.Id ||
            !Snapshot.Any(x => x.Source.Id == prior.Id && x.Source.Feed?.Revision == prior.Feed.Revision))
            return false;
        if (_stored.Any(x => x.Id != prior.Id && x.Feed?.Address == next.Feed.Address))
            throw new InvalidDataException(L.T("Import.Duplicate"));
        Replace(previous, candidate);
        return true;
    }

    public void SetFileColor(Guid id, string? color)
    {
        EnsureWritable();
        var source = Snapshot.Single(s => s.Source.Id == id && s.Source.Feed == null);
        Replace(source, source with { Source = source.Source with { ColorHex = color } });
    }

    private void Replace(LoadedSource previous, LoadedSource next) =>
        Commit(Snapshot.Select(s => s.Source.Id == previous.Source.Id ? next : s).ToArray());

    private void EnsureWritable()
    {
        if (!_ready) throw new InvalidDataException(L.T("Import.NotReady"));
    }

    private void Commit(LoadedSource[] next)
    {
        EnsureWritable();
        // Retain unreadable sources verbatim in their original slots, even when a sibling refreshes.
        var output = FailedCount == 0 ? next.Select(s => s.Source).ToArray() :
            _stored.Select(original => next.FirstOrDefault(x => x.Source.Id == original.Id)?.Source ?? original).ToArray();
        vault.Save(output, _stored);
        _stored = output;
        Snapshot = next;
    }
}
