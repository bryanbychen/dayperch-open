// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;

namespace Dayperch.App;

internal readonly record struct TaskProgress(int NormalDone, int NormalCount, int Logged, int Planned, int Actual,
    int TimedCount, double Ratio, long CreditedWholeSeconds, long ActualWholeSeconds)
{
    internal const int MaxMinutes = 10080;
    internal int IntegerPercent => Math.Clamp((int)Math.Floor(Ratio * 100 + 0.000000001), 0, 100);

    internal static TaskProgress From(IEnumerable<PlanEntry> entries, Guid? activeTask = null, double activeSeconds = 0)
    {
        int normal = 0, done = 0, timed = 0;
        long plannedSeconds = 0;
        double creditedSeconds = 0, actualSeconds = 0, ratios = 0;
        foreach (var entry in entries)
        {
            if (!entry.IsTask) continue;
            if (entry.PlannedMinutes == 0)
            {
                normal++;
                if (entry.Done) done++;
            }
            else
            {
                timed++;
                int plan = entry.PlannedMinutes * 60;
                double worked = Math.Clamp(entry.Id == activeTask ? activeSeconds : entry.TotalLoggedSeconds, 0, MaxMinutes * 60);
                actualSeconds += worked;
                double credited = entry.Done ? plan : Math.Min(plan, worked);
                plannedSeconds += plan;
                creditedSeconds += credited;
                ratios += credited / plan;
            }
        }
        double ratio = normal + timed == 0 ? 0 : normal == 0 ? creditedSeconds / plannedSeconds : (done + ratios) / (normal + timed);
        return new(done, normal, (int)(creditedSeconds / 60), (int)(plannedSeconds / 60), (int)(actualSeconds / 60), timed, ratio,
            (long)creditedSeconds, (long)actualSeconds);
    }
}
