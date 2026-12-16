// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Dayperch.Core;

namespace Dayperch.App;

internal static class Subscription
{
    public static LoadedSource Prepare(LoadedSource? prior, Uri address, string name, FeedResult result, DateTimeOffset now)
    {
        string url = FeedClient.Normalize(address.AbsoluteUri).AbsoluteUri;
        var previous = prior?.Source.Feed;
        bool same = previous?.Address == url;
        string text = result.State switch
        {
            FeedState.NotModified when same => prior!.Source.Text,
            FeedState.Updated when result.Text != null => result.Text,
            _ => throw new InvalidDataException(L.T("Sync.Invalid"))
        };
        var meta = new FeedInfo(url, result.ETag, result.Modified, now, Guid.NewGuid());
        var source = new CalendarSource(prior?.Source.Id ?? Guid.NewGuid(), name, null, text, meta,
            prior?.Source.Provider ?? "Other", prior?.Source.ColorHex);
        var calendar = prior?.Source.Text == text && previous?.CheckedAt.LocalDateTime.Date == now.LocalDateTime.Date
            ? prior.Calendar : LocalCalendar.Parse(text, now.LocalDateTime.Date);
        return new LoadedSource(source, calendar);
    }

    public static bool NeedsReview(LoadedSource previous, LoadedSource next) =>
        previous.Calendar.Count > 0 && next.Calendar.Count == 0 && previous.Source.Text != next.Source.Text;

    public static DateTimeOffset RetryAt(DateTimeOffset now, int attempts, TimeSpan? delay)
    {
        var backoff = TimeSpan.FromMinutes(Math.Min(120, 5 << Math.Clamp(attempts - 1, 0, 5)));
        if (delay > backoff) backoff = delay.Value;
        // A very large valid remote delay still must not open a request early or overflow clock arithmetic.
        return backoff > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now.ToUniversalTime() + backoff;
    }
}
