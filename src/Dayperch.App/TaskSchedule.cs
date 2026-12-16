// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Security.Cryptography;

namespace Dayperch.App;

internal sealed record TaskWorkBlock(Guid Id, DateTime Start, DateTime End);
internal enum TaskRepeatRule { None, Daily, Weekly }

internal static class TaskSchedule
{
    internal static bool Valid(PlanEntry entry)
    {
        if (!Enum.IsDefined(entry.TaskRepeat) || (!entry.IsTask && (entry.TaskRepeat != TaskRepeatRule.None || entry.RepeatGenerated)))
            return false;
        if (entry.WorkBlocks is { } blocks)
        {
            if (!entry.IsTask || entry.ScheduledStart.HasValue || entry.ScheduledEnd.HasValue ||
                blocks.Length is < 1 or > 64) return false;
            var ids = new System.Collections.Generic.HashSet<Guid>();
            DateTime? previous = null;
            foreach (var block in blocks)
            {
                if (block == null || block.Id == Guid.Empty || !ids.Add(block.Id) || !ValidRange(block.Start, block.End) ||
                    previous > block.Start) return false;
                previous = block.End;
            }
            return true;
        }
        return (entry.ScheduledStart, entry.ScheduledEnd) switch
        {
            (null, null) => true,
            (DateTime start, DateTime end) => entry.IsTask && ValidRange(start, end),
            _ => false
        };
    }

    private static bool ValidRange(DateTime start, DateTime end) =>
        start.Kind == DateTimeKind.Unspecified && end.Kind == DateTimeKind.Unspecified &&
        start.Ticks % TimeSpan.TicksPerMinute == 0 && end.Ticks % TimeSpan.TicksPerMinute == 0 &&
        end > start && end - start <= TimeSpan.FromDays(1);

    internal static TaskWorkBlock[] Blocks(PlanEntry entry) =>
        entry.WorkBlocks is { } blocks ? (TaskWorkBlock[])blocks.Clone() :
        entry.ScheduledStart is DateTime start && entry.ScheduledEnd is DateTime end ? [new(entry.Id, start, end)] : [];

    internal static CalendarSlot? Slot(PlanEntry entry) =>
        Blocks(entry).FirstOrDefault() is { } first ? new(first.Start, first.End) : null;

    internal static PlanEntry? Change(PlanEntry entry, CalendarSlot? slot) =>
        Blocks(entry).FirstOrDefault() is { } first
            ? slot == null ? RemoveBlock(entry, first.Id) : ChangeBlock(entry, first.Id, slot)
            : slot == null ? entry.IsTask ? entry : null : AddBlock(entry, slot);

    internal static PlanEntry? AddBlock(PlanEntry entry, CalendarSlot slot) =>
        !entry.IsTask || slot.AllDay ? null :
            Save(entry, [.. Blocks(entry), new(Guid.NewGuid(), slot.Start, slot.End)]);

    internal static PlanEntry? ChangeBlock(PlanEntry entry, Guid id, CalendarSlot slot)
    {
        var blocks = Blocks(entry);
        int index = Array.FindIndex(blocks, x => x.Id == id);
        if (!entry.IsTask || slot.AllDay || index < 0) return null;
        // Preserve the explicit identity when editing either legacy or modern blocks.
        if (entry.WorkBlocks == null)
        {
            var legacy = entry with { ScheduledStart = slot.Start, ScheduledEnd = slot.End };
            return Valid(legacy) ? legacy : null;
        }
        blocks[index] = new(id, slot.Start, slot.End);
        return Save(entry, blocks);
    }

    internal static PlanEntry? RemoveBlock(PlanEntry entry, Guid id)
    {
        var blocks = Blocks(entry);
        return !entry.IsTask || !blocks.Any(x => x.Id == id) ? null :
            Save(entry, blocks.Where(x => x.Id != id).ToArray());
    }

    private static PlanEntry? Save(PlanEntry entry, TaskWorkBlock[] blocks)
    {
        var next = entry with { ScheduledStart = null, ScheduledEnd = null,
            WorkBlocks = blocks.Length == 0 ? null : blocks.OrderBy(x => x.Start).ToArray() };
        return Valid(next) ? next : null;
    }

    internal static PlanEntry? RepeatNext(PlanEntry entry)
    {
        int step = entry.TaskRepeat switch { TaskRepeatRule.Daily => 1, TaskRepeatRule.Weekly => 7, _ => 0 };
        if (!entry.IsTask || step == 0 || entry.Day > DateTime.MaxValue.Date.AddDays(-step)) return null;
        // Namespace-separated deterministic identity plus persisted generation marker prevent duplicates after restart/undo.
        Span<byte> seed = stackalloc byte[32];
        entry.Id.TryWriteBytes(seed);
        "DayperchTaskNext"u8.CopyTo(seed[16..]);
        seed[31] = 1;
        var id = new Guid(SHA256.HashData(seed).AsSpan(0, 16));
        return entry with { Id = id, Day = entry.Day.AddDays(step), Done = false, RepeatGenerated = false,
            ScheduledStart = null, ScheduledEnd = null, WorkBlocks = null, LoggedMinutes = 0, LoggedExtraSeconds = 0 };
    }
}
