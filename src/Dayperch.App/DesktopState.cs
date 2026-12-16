// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Interop;

namespace Dayperch.App;

internal sealed class DesktopState(string folder)
{
    internal readonly record struct Value(int? X, int? Y, bool QuickAdd);
    private string PathName => Path.Combine(folder, "desktop-layout.json");
    internal Value Read()
    {
        try
        {
            using var input = File.OpenRead(PathName);
            return input.Length > 4096 ? default : JsonSerializer.Deserialize<Value>(input);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return default; }
    }
    internal bool Write(Value value)
    {
        string temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, PathName, true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}

internal sealed class QuickAddShortcut : IDisposable
{
    private const int Id = 0x5D41;
    private readonly HwndSource _source;
    private readonly Action _activate;

    private QuickAddShortcut(HwndSource source, Action activate)
    {
        _source = source;
        _activate = activate;
        source.AddHook(OnMessage);
    }

    internal static QuickAddShortcut? TryRegister(HwndSource source, Action activate) =>
        RegisterHotKey(source.Handle, Id, 0x4003, 0x44) // Ctrl+Alt+D, no autorepeat
        ? new(source, activate) : null;

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam == Id)
        {
            handled = true;
            _source.Dispatcher.BeginInvoke(_activate);
        }
        return 0;
    }

    public void Dispose()
    {
        if (_source.IsDisposed) return;
        _source.RemoveHook(OnMessage);
        UnregisterHotKey(_source.Handle, Id);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
