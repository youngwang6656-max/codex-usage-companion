Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$helperPath = Join-Path $PSScriptRoot '..\..\installer\Start-CompanionDetached.ps1'
if (-not (Test-Path -LiteralPath $helperPath)) {
    throw "Expected detached-launch helper at $helperPath."
}

. $helperPath

function Assert-Equal {
    param(
        [Parameter(Mandatory)]
        [object]$Expected,

        [Parameter(Mandatory)]
        [object]$Actual,

        [Parameter(Mandatory)]
        [string]$Description
    )

    if ($Expected -cne $Actual) {
        throw "$Description. Expected '$Expected', actual '$Actual'."
    }
}

function Assert-True {
    param(
        [Parameter(Mandatory)]
        [bool]$Condition,

        [Parameter(Mandatory)]
        [string]$Description
    )

    if (-not $Condition) {
        throw $Description
    }
}

class RecordingShellApplication {
    [int]$CallCount
    [object[]]$LastCall
    [System.Exception]$Failure

    [void] ShellExecute(
        [string]$file,
        [string]$arguments,
        [string]$directory,
        [string]$verb,
        [int]$showCommand) {

        $this.CallCount++
        $this.LastCall = @($file, $arguments, $directory, $verb, $showCommand)

        if ($null -ne $this.Failure) {
            throw $this.Failure
        }
    }
}

function Test-DetachedLaunchUsesExpectedShellExecuteArguments {
    $shell = [RecordingShellApplication]::new()
    $executable = 'C:\Temp\Installed Companion\CodexUsageCompanion.exe'
    $workingDirectory = 'C:\Temp\Installed Companion'

    Start-CompanionDetached `
        -Executable $executable `
        -WorkingDirectory $workingDirectory `
        -ShellApplication $shell

    Assert-Equal -Expected 1 -Actual $shell.CallCount -Description 'ShellExecute should be called exactly once'
    Assert-Equal -Expected $executable -Actual $shell.LastCall[0] -Description 'ShellExecute should receive the installed executable'
    Assert-Equal -Expected '--background' -Actual $shell.LastCall[1] -Description 'ShellExecute should receive the background argument'
    Assert-Equal -Expected $workingDirectory -Actual $shell.LastCall[2] -Description 'ShellExecute should receive the installed working directory'
    Assert-Equal -Expected 'open' -Actual $shell.LastCall[3] -Description 'ShellExecute should use the open verb'
    Assert-Equal -Expected 0 -Actual $shell.LastCall[4] -Description 'ShellExecute should use the hidden show command'
}

function Test-DetachedLaunchPropagatesShellFailure {
    $shell = [RecordingShellApplication]::new()
    $shell.Failure = [System.InvalidOperationException]::new('Explorer shell launch failed.')
    $didThrow = $false

    try {
        Start-CompanionDetached `
            -Executable 'C:\Temp\Installed Companion\CodexUsageCompanion.exe' `
            -WorkingDirectory 'C:\Temp\Installed Companion' `
            -ShellApplication $shell
    }
    catch {
        $didThrow = $true
        Assert-Equal -Expected ([System.InvalidOperationException]) -Actual $_.Exception.GetType() -Description 'Shell launch failure should keep its exception type'
        Assert-Equal -Expected 'Explorer shell launch failed.' -Actual $_.Exception.Message -Description 'Shell launch failure should keep its message'
    }

    Assert-True -Condition $didThrow -Description 'Shell launch failure should be propagated'
    Assert-Equal -Expected 1 -Actual $shell.CallCount -Description 'The shell should receive the failing launch request once'
}

Test-DetachedLaunchUsesExpectedShellExecuteArguments
Test-DetachedLaunchPropagatesShellFailure

Write-Host 'Start-CompanionDetached behavior tests passed.'
