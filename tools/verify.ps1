# SPDX-License-Identifier: Apache-2.0
# PowerShell 7, .NET 10 SDK, interactive Windows desktop session.
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $license = Get-Content -Raw -Encoding UTF8 -LiteralPath 'LICENSE'
    if ($license -notmatch 'Apache License\s+Version 2\.0, January 2004' -or
        $license -notmatch 'END OF TERMS AND CONDITIONS') { throw 'Missing Apache License 2.0' }
    $credit = Get-Content -Raw -Encoding UTF8 -LiteralPath 'NOTICE.md'
    if ($credit -notmatch 'Akila Sella Hennedige' -or $credit -notmatch 'WastedDesigner/KinetikCalendar' -or
        $credit -notmatch 'GPL-3.0-or-later') { throw 'Missing reference project credit' }
    Get-ChildItem src,tests,tools -Recurse -File -Include *.cs,*.xaml,*.csproj,*.ps1 |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        ForEach-Object {
            if ((Get-Content -LiteralPath $_.FullName -TotalCount 1) -notmatch 'SPDX-License-Identifier: Apache-2\.0') {
                throw "Review license header in $($_.Name)"
            }
        }
    dotnet restore Dayperch.slnx --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed' }
    dotnet build Dayperch.slnx -c Release -warnaserror --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    dotnet run -c Release --no-build --project tests/Dayperch.Checks
    if ($LASTEXITCODE -ne 0) { throw 'Core checks failed' }
    $dest = Join-Path (Get-Location) ('artifacts/verify-' + [Guid]::NewGuid().ToString('N'))
    $verifyBuild = "$dest-build"
    dotnet build src/Dayperch.App -c Release -warnaserror --no-restore -p:DayperchVerification=true -o $verifyBuild
    if ($LASTEXITCODE -ne 0) { throw 'Internal verification build failed' }
    $exe = Join-Path $verifyBuild 'Dayperch.exe'
    $proc = Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList @('--verify', ('"' + $dest + '"')) -PassThru
    if (!$proc.WaitForExit(60000)) { throw 'WPF verification timed out' }
    if ($proc.ExitCode -ne 0) { throw "WPF verification failed. Inspect $dest" }
    Get-Content -LiteralPath (Join-Path $dest 'checks.txt')
    Write-Output "Snapshots saved to $dest"
} finally {
    Pop-Location
}
