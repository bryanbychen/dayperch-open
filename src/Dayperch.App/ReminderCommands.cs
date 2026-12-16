// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Threading.Tasks;
using Dayperch.Core;
using Forms = System.Windows.Forms;

namespace Dayperch.App;

public partial class ControlCenter
{
    private PlanEntry[] _personal = [];

    internal (LoadedSource[] Sources, PlanEntry[] Plans) ReminderSnapshot() =>
        (ActiveSources.ToArray(), _personal);
}

public partial class App
{
    private ReminderEngine? _reminders;
    private Forms.ToolStripMenuItem? _snooze;
    private ReminderCandidate[] _lastReminder = [];
    private DateTime _displayedAt;
    private bool _polling;

    internal async void PollReminders(DateTime now)
    {
        if (IsStopping || !Center.Restored || _reminders == null || _snooze == null || _tray == null) return;
        var lead = Saved.ReminderMinutes;
        if (lead < 0 || now - _displayedAt > TimeSpan.FromMinutes(10))
        {
            _snooze.Available = false;
            _lastReminder = [];
        }
        if (lead < 0 || _polling) return;
        _polling = true;
        try
        {
            var snapshot = Center.ReminderSnapshot();
            string rules = Saved.CategoryRules;
            var due = await Task.Run(() =>
            {
                var candidates = Occurrences.Candidates(snapshot.Sources, snapshot.Plans, now.Date, new CategoryMap(rules));
                return _reminders.Poll(now, lead, candidates);
            });
            if (IsStopping || Saved.ReminderMinutes != lead || due.Length == 0) return;
            // A user can hide a source, delete an item or complete a task while the ledger is flushing.
            var current = Center.ReminderSnapshot();
            if (current.Plans != snapshot.Plans || !current.Sources.SequenceEqual(snapshot.Sources) || Saved.CategoryRules != rules)
                due = due.Intersect(Occurrences.Candidates(current.Sources, current.Plans, now.Date,
                    new CategoryMap(Saved.CategoryRules))).ToArray();
            if (due.Length == 0) return;
            _lastReminder = due;
            _displayedAt = now;
            _snooze.Available = true;
            var summary = due.Length == 1 ? L.T("Sync.Due", due[0].StartsAt) : L.T("Sync.DueMany", due.Length);
            _tray.ShowBalloonTip(5000, "Dayperch", summary, Forms.ToolTipIcon.Info);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ReminderError(ex); }
        finally { _polling = false; }
    }

    private void OpenReminder()
    {
        if (IsStopping) return;
        Open();
        Center.ShowCalendar();
        Center.Preview.SelectDay(_lastReminder.FirstOrDefault()?.StartsAt.Date ?? DateTime.Today);
    }

    private async void Snooze()
    {
        if (IsStopping || _reminders == null || _snooze == null || Saved.ReminderMinutes < 0) return;
        var items = _lastReminder;
        _snooze.Available = false;
        try { await Task.Run(() => _reminders.Snooze(DateTime.Now, items)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ReminderError(ex); }
    }

    private void ReminderError(Exception ex)
    {
        Diagnostics?.Record(Fault.Reminder, ex);
        if (!IsStopping) Center.UpdateStatus(L.T("Sync.ReminderError"));
    }
}
