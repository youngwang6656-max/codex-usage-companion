[CmdletBinding()]
param(
    [string]$SourceDirectory
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SourceDirectory)) {
    $SourceDirectory = Join-Path $projectRoot 'publish\win-x64'
}

$installDirectory = Join-Path $env:LOCALAPPDATA 'Programs\CodexUsageCompanion'
$executable = Join-Path $installDirectory 'CodexUsageCompanion.exe'
$shutdownEventName = 'Local\CodexUsageCompanion.Shutdown'

. (Join-Path $PSScriptRoot 'Start-CompanionDetached.ps1')
. (Join-Path $PSScriptRoot 'CompanionStartupTask.ps1')

if (-not (Test-Path -LiteralPath (Join-Path $SourceDirectory 'CodexUsageCompanion.exe'))) {
    throw "Published component not found in $SourceDirectory. Run installer\Build.ps1 first."
}

$taskFolder = Get-CompanionStartupTaskFolder
$startupTaskExisted = Disable-CompanionStartupTask -TaskFolder $taskFolder

try {
    $running = @(Get-Process -Name 'CodexUsageCompanion' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        try {
            $shutdownEvent = [System.Threading.EventWaitHandle]::OpenExisting($shutdownEventName)
            $null = $shutdownEvent.Set()
            $shutdownEvent.Dispose()
        }
        catch {
            foreach ($process in $running) {
                $null = $process.CloseMainWindow()
            }
        }

        $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
        $remaining = @(Get-Process -Name 'CodexUsageCompanion' -ErrorAction SilentlyContinue)
        if ($remaining.Count -gt 0) {
            $remaining | Stop-Process -Force -ErrorAction SilentlyContinue
            $remaining | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
        }
    }

    New-Item -ItemType Directory -Path $installDirectory -Force | Out-Null
    $maximumCopyAttempts = 10
    for ($attempt = 1; $attempt -le $maximumCopyAttempts; $attempt++) {
        try {
            Copy-Item -Path (Join-Path $SourceDirectory '*') -Destination $installDirectory -Recurse -Force
            break
        }
        catch {
            if ($attempt -eq $maximumCopyAttempts) {
                throw
            }

            Start-Sleep -Milliseconds 500
        }
    }

    Install-CompanionStartup `
        -Executable $executable `
        -WorkingDirectory $installDirectory `
        -TaskFolder $taskFolder
    Start-CompanionStartupTask -TaskFolder $taskFolder
}
catch {
    $installFailure = $_
    try {
        if ($startupTaskExisted) {
            $null = Enable-CompanionStartupTask -TaskFolder $taskFolder
            Start-CompanionStartupTask -TaskFolder $taskFolder
        }
        else {
            Start-CompanionDetached `
                -Executable $executable `
                -WorkingDirectory $installDirectory
        }
    }
    catch {
        Write-Warning "Startup rollback failed: $($_.Exception.Message)"
    }

    throw $installFailure
}

Write-Host 'Codex Usage Companion installed.'
Write-Host "Executable: $executable"
Write-Host 'Startup: current Windows user (logon and Codex Desktop launch triggers)'
