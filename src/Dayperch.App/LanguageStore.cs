// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;

namespace Dayperch.App;

// Kept separate from appearance drafts so language changes also work in the first-run guide.
internal sealed class LanguageStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "language.txt");

    public string Load()
    {
        try
        {
            var file = new FileInfo(_path);
            if (!file.Exists || file.Length > 32) return "en";
            var code = File.ReadAllText(_path).Trim();
            return Dayperch.Core.L.IsSupported(code) ? code : "en";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "en"; }
    }

    public void Save(string code)
    {
        if (!Dayperch.Core.L.IsSupported(code)) throw new ArgumentOutOfRangeException(nameof(code));
        Directory.CreateDirectory(folder);
        string pending = Path.Combine(folder, $".language-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(pending, code);
            File.Move(pending, _path, true);
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }
}
