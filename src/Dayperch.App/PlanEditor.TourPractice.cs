// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dayperch.App;

internal partial class PlanEditor
{
    private sealed record TourText(TextBox Box, string Text, int SelectionStart, int SelectionLength)
    {
        internal static TourText Capture(TextBox box) => new(box, box.Text, box.SelectionStart, box.SelectionLength);
        internal void Restore()
        {
            Box.Text = Text;
            Box.Select(SelectionStart, SelectionLength);
        }
    }

    private sealed record TourDraft(
        TourText[] Inputs, DateTime Day, DateTime? Start, DateTime? End,
        DateTime StartDisplay, DateTime EndDisplay, bool? Task, bool? AllDay, Guid? Editing,
        bool CustomEnd, bool MinutesEdited, bool Expanded, bool DetailsOpen, bool CancelVisible,
        Visibility ProblemVisibility, string? ProblemKey, string ProblemText, Guid? TimerTask, bool AsEventEnabled, bool SaveEnabled,
        TaskRepeatRule Repeat);

    private TourDraft? _tourDraft;
    private Action? _tourCompleted;
    private bool _tourSaved, _tourTaskChosen;
    private PlanEntry? _tourPracticeRow;
    private string? _problemResourceKey;

    internal bool TourPracticeActive => _tourDraft != null;
    internal bool TourPracticeCanSave { get; set; } = true;
    internal bool TourPracticeHasValidTitle => TourPracticeActive && ValidPlanTitle(PlanTitle.Text.Trim());
    private static bool ValidPlanTitle(string title) => title.Length > 0 && !title.Any(char.IsControl);

    internal bool BeginTourPractice(Action completed, bool waitForTaskChoice = false)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (_tourDraft != null || _workClock != null) return false;
        _tourDraft = new TourDraft(
            [TourText.Capture(PlanTitle), TourText.Capture(PlanTime), TourText.Capture(PlanEnd),
                TourText.Capture(Category), TourText.Capture(PlannedMinutesInput), TourText.Capture(LoggedMinutesInput)],
            _day, StartDate.SelectedDate, EndDate.SelectedDate, StartDate.DisplayDate, EndDate.DisplayDate,
            AsTask.IsChecked, AllDay.IsChecked, _editing, _customEnd, _manualMinutesEdited, _expanded,
            Details.Visibility == Visibility.Visible, CancelPlan.Visibility == Visibility.Visible,
            Problem.Visibility, _problemResourceKey, Problem.Text, (WorkTimerTask.SelectedItem as PlanEntry)?.Id,
            AsEvent.IsEnabled, SavePlan.IsEnabled, ChosenTaskRepeat);
        _tourCompleted = completed;
        _tourSaved = false;
        _tourPracticeRow = null;
        _tourTaskChosen = !waitForTaskChoice;
        ResetForm();
        if (waitForTaskChoice) AsEvent.IsChecked = true;
        else AsTask.IsChecked = true;
        AsEvent.IsEnabled = false;
        SavePlan.IsEnabled = _tourTaskChosen;
        Problem.Visibility = Visibility.Collapsed;
        UpdateTiming();
        Render();
        return true;
    }

    internal void ChooseTourTask()
    {
        if (!TourPracticeActive || _tourSaved) return;
        _tourTaskChosen = true;
        AsTask.IsChecked = true;
        SavePlan.IsEnabled = true;
        UpdateTiming();
    }

    internal void EndTourPractice()
    {
        if (_tourDraft is not { } original) return;
        _tourDraft = null;
        TourPracticeCanSave = true;
        _tourCompleted = null;
        _tourSaved = _tourTaskChosen = false;
        _tourPracticeRow = null;

        _filling = true;
        _day = original.Day;
        _editing = original.Editing;
        _customEnd = original.CustomEnd;
        _manualMinutesEdited = original.MinutesEdited;
        _expanded = original.Expanded;
        StartDate.SelectedDate = original.Start;
        EndDate.SelectedDate = original.End;
        StartDate.DisplayDate = original.StartDisplay;
        EndDate.DisplayDate = original.EndDisplay;
        if (original.Task == true) AsTask.IsChecked = true;
        else AsEvent.IsChecked = true;
        AsEvent.IsEnabled = original.AsEventEnabled;
        SavePlan.IsEnabled = original.SaveEnabled;
        AllDay.IsChecked = original.AllDay;
        SetTaskRepeat(original.Repeat);
        foreach (var input in original.Inputs) input.Restore();
        _filling = false;

        SavePlan.SetResourceReference(ContentControl.ContentProperty, _editing.HasValue ? "Intro.Save" : "Intro.Add");
        CancelPlan.Visibility = original.CancelVisible ? Visibility.Visible : Visibility.Collapsed;
        SetDetails(original.DetailsOpen);
        Render();
        if (original.TimerTask is { } task)
            WorkTimerTask.SelectedItem = WorkTimerTask.Items.OfType<PlanEntry>().FirstOrDefault(entry => entry.Id == task);
        _problemResourceKey = original.ProblemKey;
        if (original.ProblemKey is { } key) Problem.SetResourceReference(TextBlock.TextProperty, key);
        else Problem.Text = original.ProblemText;
        Problem.Visibility = original.ProblemVisibility;
    }

    private void CompleteTourPractice(string title, TimeSpan? time)
    {
        if (_tourSaved || !_tourTaskChosen) return;
        _tourSaved = true;
        // Keep the example on the visible practice day, even if the learner tried the date controls.
        _tourPracticeRow = new PlanEntry(Guid.NewGuid(), _day, title, time, true, false);
        ResetForm();
        Problem.Visibility = Visibility.Collapsed;
        SavePlan.IsEnabled = false;
        Render();
        _tourCompleted?.Invoke();
    }
}
