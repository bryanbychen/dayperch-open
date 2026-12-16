// SPDX-License-Identifier: Apache-2.0
namespace Dayperch.Core;

/// <summary>Display-local times, with an exclusive end for both timed and all-day events.</summary>
public sealed record AgendaItem(
    string Title,
    string Location,
    DateTime Start,
    DateTime End,
    bool AllDay)
{
    public string[] Categories { get; init; } = [];
    public string? ColorHex { get; init; }
    public string? EventColorHex { get; init; }
    public bool IsRepeating { get; init; }

    /// <summary>Original VEVENT identifier if supplied.</summary>
    public string? Uid { get; init; }

    public bool OverlapsDay(DateTime day) =>
        Start < End && Start.Date <= day.Date && End > day.Date;
}
