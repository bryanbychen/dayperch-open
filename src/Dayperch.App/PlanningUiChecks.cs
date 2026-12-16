// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class PlanningUiChecks
{
    internal static void Run(App app, string directory, Action<bool, string> require)
    {
        var friday = new DateTime(2030, 7, 5);
        var monday = friday.AddDays(3);
        string folder = Path.Combine(directory, "planning-ui-checks");
        var store = new PlanStore(folder);
        store.Load();
        const string taskName = "Fictional private report";
        const string otherTaskName = "Fictional conflicting prep";
        const string eventName = "Fictional meeting";
        const string privateRoom = "Fictional private room";
        const string privateSource = "Fictional private calendar";
        var task = new PlanEntry(Guid.NewGuid(), monday, taskName, TimeSpan.FromHours(17), true, false,
            ScheduledStart: friday.AddHours(10), ScheduledEnd: friday.AddHours(11));
        var blocked = new PlanEntry(Guid.NewGuid(), monday, otherTaskName, null, true, false,
            ScheduledStart: friday.AddHours(13), ScheduledEnd: friday.AddHours(14));
        var meeting = new PlanEntry(Guid.NewGuid(), monday, eventName, TimeSpan.FromHours(13), false, false,
            End: monday.AddHours(14));
        store.Put(task);
        store.Put(blocked);
        store.Put(meeting);
        var cfg = app.Center;
        cfg.Editor.Initialize(folder);
        app.SetScreenPrivacy(false);
        var window = cfg.CreateWorkingHours();
        T Control<T>(string id) where T : DependencyObject =>
            Nodes(window).OfType<T>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        var apply = Control<Button>("ApplyCarry");
        var review = Control<Button>("PreviewCarry");
        Control<DatePicker>("PlanningDate").SelectedDate = friday;
        review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var option = Control<CheckBox>("CarryChoice");
        require(!apply.IsEnabled && option.Content is TextBlock label && label.Text.Contains(taskName, StringComparison.Ordinal) &&
            store.Snapshot.Single(x => x.Id == task.Id).ScheduledStart == friday.AddHours(10),
            "planning preview is read-only, omits a task whose proposed time conflicts with a meeting, and leaves every item untouched");
        option.IsChecked = true;
        require(apply.IsEnabled, "rollover requires explicitly checking at least one reviewed time block");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        store.Load();
        require(store.Snapshot.Length == 3 && store.Snapshot.Single(x => x.Id == task.Id) ==
            (task with { ScheduledStart = monday.AddHours(10), ScheduledEnd = monday.AddHours(11) }) &&
            store.Snapshot.Single(x => x.Id == meeting.Id) == meeting && store.Snapshot.Single(x => x.Id == blocked.Id) == blocked,
            "approved rollover commits only the selected original task to the next weekday, keeping the deadline and meetings intact");
        var agenda = new AgendaWindow((day, _) =>
            [new(day, taskName, day.AddHours(20), day.AddHours(21), AllDay: false, Task: false, Source: privateSource)]);
        string[] AgendaText() => Nodes(agenda).OfType<ListBox>().Single().Items.Cast<object>().Select(item => item.ToString() ?? "").ToArray();
        var card = app.Widget.Card;
        var cardClock = DateTime.Now.Date.AddHours(11);
        string date = cardClock.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Privacy verification//EN\r\n" +
            $"BEGIN:VEVENT\r\nUID:private-demo@example.invalid\r\nDTSTAMP:20261214T000000Z\r\nDTSTART:{date}T110000\r\nDTEND:{date}T120000\r\n" +
            $"SUMMARY:{eventName}\r\nLOCATION:{privateRoom}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        card.Configure(new Options { Compact = false, ShowLocations = true }, movable: false);
        card.SetPlans([]);
        card.SetCalendars([new(new CalendarSource(Guid.NewGuid(), privateSource, null, ics), LocalCalendar.Parse(ics, cardClock.Date))]);
        card.SetClock(cardClock);
        card.SelectDay(cardClock.Date);
        string[] CardText() => Nodes(card.Rows).SelectMany(node => new[]
            { AutomationProperties.GetName(node), (node as TextBlock)?.Text, (node as FrameworkElement)?.ToolTip as string })
            .OfType<string>().Append(card.SourceName.Text).ToArray();
        bool Contains(IEnumerable<string> strings, string expected) => strings.Any(x => x.Contains(expected, StringComparison.Ordinal));
        require(Contains(CardText(), eventName) && Contains(CardText(), privateRoom) && Contains(CardText(), privateSource) &&
            Contains(AgendaText(), taskName) && Contains(AgendaText(), privateSource),
            "fictional title, location and source are visible before presentation privacy is turned on");
        cfg.ScreenPrivacyEnable.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        agenda.Refresh();
        require(app.ScreenPrivacy && cfg.Scene.Visibility == Visibility.Hidden &&
            cfg.PresentationCover.Visibility == Visibility.Visible && cfg.TitleBar.Visibility == Visibility.Visible,
            "the actual sidebar button hides the main work area but retains the native window chrome");
        require(!Contains(CardText(), eventName) && !Contains(CardText(), privateRoom) && !Contains(CardText(), privateSource) &&
            !Contains(AgendaText(), taskName) && !Contains(AgendaText(), privateSource),
            "presentation privacy removes private titles and sources from agenda rows and private titles, locations and sources from the desktop control and its accessible text");
        cfg.ScreenPrivacyDisable.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        agenda.Refresh();
        require(!app.ScreenPrivacy && cfg.Scene.Visibility == Visibility.Visible &&
            cfg.PresentationCover.Visibility == Visibility.Collapsed && Contains(CardText(), eventName) && Contains(AgendaText(), taskName),
            "the restore control reveals the same unmodified records");
        agenda.Close();
        window.Close();
        card.SetCalendars([]);
    }

    private static IEnumerable<DependencyObject> Nodes(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var node in Nodes(child)) yield return node;
    }
}
