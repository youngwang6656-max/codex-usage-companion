[CmdletBinding()]
param([string]$SourceDirectory)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($SourceDirectory)) {
    $SourceDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'publish\win-x64'
}

$exe = Join-Path $SourceDirectory 'CodexUsageCompanion.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'Source checkout only. Download the Windows x64 Setup.exe asset from https://github.com/youngwang6656-max/codex-usage-companion/releases/latest or run installer\Build.ps1 first.'
}

$exe = (Get-Item -LiteralPath $exe).FullName
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($version.ProductName -ne 'CodexUsageCompanion' -or [version]$version.FileVersion -lt [version]'1.1.0.0') {
    throw 'This file predates the integrated installer. Build or download the current release first.'
}

# Interactive by design. The integrated installer checks the full .NET bundle
# before changing the target, including when -SourceDirectory is supplied.
$setup = Start-Process -FilePath $exe -ArgumentList '--setup' -PassThru
# Only wait for the installer. A user-selected temporary process can outlive it.
$setup.WaitForExit()
switch ($setup.ExitCode) {
    0 { Write-Host 'Installation completed. Check the displayed startup and sync results.' }
    2 { Write-Host 'No installation requested.' }
    3 { Write-Warning 'Running for this session only. Automatic startup was not configured.' }
    default { throw "Setup failed (exit $($setup.ExitCode))." }
}
