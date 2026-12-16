// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private CalendarLibrary? _library;
    private TaskCompletionSource? _commit;
    private bool _busy => _commit != null;
    private bool _available;
    internal bool Restored { get; private set; }
    private LoadedSource[] _loaded = [];

    private string? _importStatusKey;
    private object[] _importStatusArgs = [];

    private void SetImportStatus(string? key, params object[] args)
    {
        _importStatusKey = key;
        _importStatusArgs = args;
        LibraryHint.Text = key == null ? "" : L.T(key, args);
        NotifySourceView();
    }

    internal void RefreshSourcesLanguage()
    {
        BuildSources(_loaded, reloadVisibility: false);
        UpdateSourceTitle();
        ShowImported(Preview.Selected);
        SetImportStatus(_importStatusKey, _importStatusArgs);
    }

    internal async Task RestoreCalendars(string profileFolder, bool resumeAutomatic = true)
    {
        await Execute(async () =>
        {
            var today = DateTime.Today;
            _filters = new SourceFilters(profileFolder);
            var library = new CalendarLibrary(new Vault(profileFolder));
            await Task.Run(() => library.Load(today));
            if (_app.IsStopping) return;
            _library = library;
            _available = true;
            DisplaySources(library.Snapshot);
            int failed = 0, empty = 0;
            foreach (var file in library.Snapshot.Where(x => x.Source.Path != null))
            {
                if (_app.IsStopping) return;
                try
                {
                    if (await Task.Run(() => library.Refresh(file.Source.Id, today)) != null) empty++;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _app.Diagnostics?.Record(Fault.Refresh, ex);
                    failed++;
                }
            }
            if (_app.IsStopping) return;
            DisplaySources(library.Snapshot);
            if (failed > 0 && empty > 0) SetImportStatus("Import.RefreshBoth", failed, empty);
            else if (failed > 0) SetImportStatus("Import.RefreshFailed", failed);
            else if (empty > 0) SetImportStatus("Import.RefreshEmpty", empty);
        });
        Restored = true;
        if (resumeAutomatic)
        {
            CheckSubscriptions(FeedNow);
            _app.PollReminders(DateTime.Now);
        }
    }

    private async Task Execute(Func<Task> command, bool background = false, bool queue = false,
        CancellationToken token = default)
    {
        // Acquire in the same dispatcher turn as the final busy check. Two waiters
        // resuming from the same completion must never both enter or lose a write.
        while (queue && _commit is { } prior && !_app.IsStopping) await prior.Task.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (_busy || _app.IsStopping) return;
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _commit = pending;
        SubscribeButton.IsEnabled = ImportButton.IsEnabled = SourceTools.IsEnabled = false;
        if (!background) ImportButton.SetResourceReference(ContentControl.ContentProperty, "Import.Busy");
        try { NotifySourceView(); await command(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _app.Diagnostics?.Record(_available ? Fault.Calendar : Fault.Vault, ex);
            string error = !_available ? L.T("Import.VaultProblem") : ex switch {
                FileNotFoundException or DirectoryNotFoundException => L.T("Import.Missing"),
                UnauthorizedAccessException => L.T("Import.Permission"),
                InvalidDataException data when data.Message.StartsWith("Invalid or unreadable") => L.T("Import.UnreadableVault"),
                InvalidDataException data => data.Message,
                IOException => L.T("Import.ReadWrite"),
                _ => L.T("Import.OtherError")
            };
            if (!_app.IsStopping)
            {
                SetImportStatus(_available ? "Import.Failed" : "Import.Blocked");
                if (!background && DialogOwner.IsVisible) MessageBox.Show(DialogOwner, error, L.T("Import.AppName"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _commit = null;
            pending.TrySetResult();
            SourceTools.IsEnabled = CanManageSources;
            SubscribeButton.IsEnabled = ImportButton.IsEnabled = CanAddSource;
            if (!background) ImportButton.SetResourceReference(ContentControl.ContentProperty, "Import.Button");
            if (!_app.IsStopping) NotifySourceView();
        }
    }

    internal void DisplaySources(LoadedSource[] sources, DateTime? focus = null)
    {
        if (_app.IsStopping) return;
        _loaded = sources;
        BuildSources(sources);
        UpdateCalendars();
        SourceTools.Visibility = sources.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        SetImportStatus(null);
        if (_library is { FailedCount: > 0 } partialLibrary)
            SetImportStatus("Import.Partial", partialLibrary.FailedCount);
        if (focus.HasValue && DialogOwner == this) Preview.SelectDay(focus.Value);
        RefreshSyncLanguage();
    }

    private async void ChooseFile(object sender, RoutedEventArgs e)
    {
        if (!CanAddSource) return;
        await Execute(async () =>
        {
            var dialog = new OpenFileDialog { Title = L.T("Import.Choose"), Filter = L.T("Import.Filter"),
                Multiselect = false, CheckFileExists = true, AddToRecent = false };
            if (dialog.ShowDialog(DialogOwner) == true) await Import(dialog.FileName);
        });
    }

    internal static bool IsFileImportDrag(IDataObject data) => data.GetDataPresent(DataFormats.FileDrop, autoConvert: false);

    internal static string? DroppedImportPath(IDataObject data) =>
        data.GetData(DataFormats.FileDrop, autoConvert: false) is string[] { Length: 1 } paths &&
        paths[0].EndsWith(".ics", StringComparison.OrdinalIgnoreCase) ? paths[0] : null;

    private void OnFileOver(object sender, DragEventArgs e)
    {
        // A window-level tunneling handler must not consume the schedule grid's private task payload.
        if (!IsFileImportDrag(e.Data)) return;
        e.Effects = !TourActive && !_app.ScreenPrivacy && ImportButton.IsEnabled && _available && !_busy &&
            DroppedImportPath(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!IsFileImportDrag(e.Data)) return;
        e.Handled = true;
        if (!TourActive && !_app.ScreenPrivacy && ImportButton.IsEnabled && _available && DroppedImportPath(e.Data) is { } path)
            await Execute(() => Import(path));
    }

    private async Task Import(string path)
    {
        var today = DateTime.Today;
        var candidate = await Task.Run(() => CalendarLibrary.Prepare(path, today));
        if (_app.IsStopping || !DialogOwner.IsVisible) return;
        var preview = new ImportPreview(candidate, today) { Owner = DialogOwner };
        if (preview.ShowDialog() != true || _app.IsStopping) return;
        bool track = preview.FollowFile;
        var library = _library!;
        await Task.Run(() => library.Add(candidate, track));
        DisplaySources(library.Snapshot, candidate.FocusDate(today) ?? today);
    }

    private void Locate(LoadedSource item)
    {
        if (item.FocusDate(DateTime.Today) is { } date) Preview.SelectDay(date);
        else SetImportStatus("Import.LocateEmpty");
    }

    private async void RefreshFile(LoadedSource item) => await RefreshTracked(item, batch: false);

    private async Task<SyncResult> RefreshTracked(LoadedSource item, bool batch)
    {
        if (!_available || _app.IsStopping || _library is not { } library) return SyncResult.Stopped;
        var result = SyncResult.Failed;
        await Execute(async () =>
        {
            var current = library.Snapshot.FirstOrDefault(x => x.Source.Id == item.Source.Id);
            if (current?.Source.Path == null || current.Source.Path != item.Source.Path)
            {
                result = SyncResult.Stopped;
                return;
            }
            var today = DateTime.Today;
            var pending = await Task.Run(() => library.Refresh(current.Source.Id, today));
            if (pending != null)
            {
                if (_app.IsStopping || !DialogOwner.IsVisible) return;
                if (MessageBox.Show(DialogOwner, L.T("Import.ReplacePrompt", current.Source.Name, current.Calendar.Count),
                    L.T("Import.ConfirmReplacement"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    result = SyncResult.Stopped;
                    if (!batch) SetImportStatus("Import.RefreshCanceled");
                    return;
                }
                if (_app.IsStopping) return;
                await Task.Run(() => library.ConfirmEmpty(pending));
            }
            result = library.Snapshot.Contains(current) ? SyncResult.Unchanged : SyncResult.Updated;
            if (!batch) ClearResolvedFailure(current.Source.Id);
            if (result == SyncResult.Updated) DisplaySources(library.Snapshot);
            if (!batch)
            {
                SetImportStatus(pending == null ? null : "Import.NoEvents");
                RefreshSyncLanguage();
            }
        }, background: batch, queue: true);
        return result;
    }

    private async void RemoveFile(LoadedSource item)
    {
        if (!_available || _library is not { } library) return;
        await Execute(async () =>
        {
            if (MessageBox.Show(DialogOwner, RemovalPrompt(item),
                L.T("Import.ConfirmRemoval"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (_app.IsStopping) return;
            await Task.Run(() => library.Remove(item.Source.Id));
            Forget(item.Source.Id);
            _filters?.Set(item.Source.Id, true);
            DisplaySources(library.Snapshot, focus: DateTime.Today);
        });
    }

    internal static string RemovalPrompt(LoadedSource item)
    {
        if (item.Source.Feed != null) return L.T("Sync.Remove", item.Source.Name);
        string kind = item.Source.Path == null ? L.T("Import.Copy") : L.T("Import.Tracked");
        return L.T("Import.RemovalPrompt", item.Source.Name, kind, item.Calendar.Count);
    }
}
