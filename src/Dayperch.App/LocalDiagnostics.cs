// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using Dayperch.Core;

namespace Dayperch.App;

internal enum Fault { Startup, LoadPreferences, SavePreferences, Calendar, Refresh, Reminder, Vault, Host, Fatal }

// Don't accept messages, paths, stack traces or event data. A broken log must not mask the original error.
internal sealed class LocalDiagnostics(string folder)
{
    private readonly object _gate = new();
    internal void Record(Fault operation, Exception? error = null) =>
        Write($"{operation} {error?.GetType().Name ?? "Failure"} {error?.HResult:X8}");

    internal void Feed(Guid request, FeedState state) => Write($"Subscription {request:N} {state}");

    private void Write(string summary)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(folder);
                var file = new FileInfo(Path.Combine(folder, "diagnostic.log"));
                if (file.Exists && file.Length >= 128 * 1024)
                    File.Move(file.FullName, Path.Combine(folder, "diagnostic.previous.log"), true);
                File.AppendAllText(file.FullName,
                    $"{DateTimeOffset.UtcNow:O} {summary}\n");
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}
