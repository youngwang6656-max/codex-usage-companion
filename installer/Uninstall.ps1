[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$local = [Environment]::GetFolderPath('LocalApplicationData')
$installed = Join-Path $local 'Programs\CodexUsageCompanion\CodexUsageCompanion.exe'
$published = Join-Path (Split-Path -Parent $PSScriptRoot) 'publish\win-x64\CodexUsageCompanion.exe'
if (!(Test-Path -LiteralPath $installed -PathType Leaf)) {
    throw 'No installed component found for this Windows account. Check the desktop user and the installation path.'
}
foreach ($file in $installed,$published) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { continue }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($file)
    if ($version.ProductName -eq 'CodexUsageCompanion' -and [version]$version.FileVersion -ge [version]'1.1.0.0') {
        # Confirmation, task ownership checks and rollback live in the same UI as installation.
        Start-Process -FilePath $file -ArgumentList '--uninstall'
        return
    }
}
throw 'Use the current Windows x64 Setup.exe to remove the older version, or build it with installer\Build.ps1.'
