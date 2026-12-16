// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class PlanEditor
{
    internal bool HasCaptureDraft => _editing.HasValue || PlanTitle.Text.Length > 0 || PlanTime.Text.Length > 0 ||
        PlanEnd.Text.Length > 0 || Category.Text.Length > 0 || PlannedMinutesInput.Text.Length > 0 ||
        LoggedMinutesInput.Text.Length > 0 || _customEnd;

    private void SetTaskMinutes(int planned, int logged, int extra = 0)
    {
        PlannedMinutesInput.Text = planned == 0 ? "" : planned.ToString(CultureInfo.InvariantCulture);
        LoggedMinutesInput.Text = logged == 0 && extra == 0 ? "" : logged.ToString(CultureInfo.InvariantCulture);
        _manualMinutesEdited = false;
    }

    private bool TryTaskMinutes(bool task, out int planned, out int logged)
    {
        planned = logged = 0;
        if (!task) return true;
        static bool Parse(string value, out int minutes)
        {
            minutes = 0;
            return string.IsNullOrWhiteSpace(value) ||
                int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes);
        }
        if (!Parse(PlannedMinutesInput.Text, out planned) || planned > TaskProgress.MaxMinutes)
        {
            Report("Progress.BadPlanned");
            PlannedMinutesInput.Focus();
            return false;
        }
        if (!Parse(LoggedMinutesInput.Text, out logged) || logged > TaskProgress.MaxMinutes || (logged > 0 && planned == 0))
        {
            Report("Progress.BadLogged");
            LoggedMinutesInput.Focus();
            return false;
        }
        return true;
    }

    private void RenderTaskProgress(IEnumerable<PlanEntry> entries)
    {
        var progress = TaskProgress.From(entries, _workClock?.Task, _workClock?.Seconds ?? 0);
        TaskProgressPanel.Visibility = _store?.Writable == true && progress.NormalCount + progress.TimedCount > 0
            ? Visibility.Visible : Visibility.Collapsed;
        var percent = progress.IntegerPercent.ToString(L.Culture) + "%";
        DayProgressBar.Value = progress.Ratio * 100;
        var detail = L.T("Progress.Percent", percent);
        if (progress.NormalCount > 0) detail += " · " + L.T("Progress.Count", progress.NormalDone, progress.NormalCount);
        if (progress.TimedCount > 0) detail += " · " + L.T("Progress.Minutes", progress.Logged, progress.Planned);
        if (progress.Actual != progress.Logged) detail += " · " + L.T("Progress.Actual", progress.Actual);
        if (DayProgressText.Text != detail)
        {
            DayProgressText.Text = detail;
            AutomationProperties.SetHelpText(DayProgressBar, detail);
        }
    }
}
