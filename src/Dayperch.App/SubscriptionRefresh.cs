// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;

namespace Dayperch.App;

internal static class SubscriptionRefresh
{
    internal const int DefaultMinutes = 10, Never = 0, OneDay = 1440;
    private static readonly int[] Values = [1, 3, 5, DefaultMinutes, 30, 60, 120, OneDay, Never];
    internal static IReadOnlyList<int> Choices { get; } = Array.AsReadOnly(Values);

    internal static int IndexOf(int minutes) => Array.IndexOf(Values, minutes);
    internal static int At(int index) => (uint)index < (uint)Values.Length ? Values[index] : DefaultMinutes;

    // This was the one retired offering. Don't increase polling for existing subscriptions.
    internal static int FromSaved(int? minutes) => minutes switch { null => DefaultMinutes, 15 => 30, _ => minutes.Value };

    internal static bool Due(DateTimeOffset now, DateTimeOffset checkedAt, int minutes, DateTimeOffset? retryAt)
    {
        if (minutes <= Never || IndexOf(minutes) < 0 || now < retryAt) return false;
        // An older machine clock must not hold the subscription indefinitely on a future last-check time.
        return now < checkedAt || now - checkedAt >= TimeSpan.FromMinutes(minutes);
    }
}
