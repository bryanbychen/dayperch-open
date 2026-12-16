// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;

namespace Dayperch.App;

// Count short, observed intervals only. No wall-clock interval is stored or restored.
internal sealed class TaskWorkClock(Guid task, int initialSeconds, int targetSeconds, DateTime localDay, long timestamp)
{
    internal Guid Task { get; } = task;
    internal int TargetSeconds { get; } = targetSeconds;
    internal double Seconds { get; private set; } = initialSeconds;
    internal int WholeSeconds => (int)Math.Floor(Seconds + 0.0000001);
    private long _last = timestamp;
    private bool _running = true;

    internal bool Sample(DateTime day, long now)
    {
        if (!_running) return false;
        double elapsed = Stopwatch.GetElapsedTime(_last, now).TotalSeconds;
        _last = now;
        if (day.Date != localDay.Date || elapsed < 0 || elapsed > 2.5)
        {
            _running = false;
            return false;
        }
        Seconds = Math.Min(TargetSeconds, Seconds + elapsed);
        _running = Seconds < TargetSeconds;
        return _running;
    }
}
