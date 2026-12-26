$script:CompanionStartupTaskName = 'CodexUsageCompanion'
$script:TaskCreateOrUpdate = 6
$script:TaskLogonInteractiveToken = 3
$script:FileNotFoundHResult = -2147024894

function New-CompanionStartupTaskXml {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Executable,

        [Parameter(Mandatory)]
        [string]$WorkingDirectory,

        [Parameter(Mandatory)]
        [string]$UserId
    )

    $template = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'StartupTask.xml')
    return $template.Replace('encoding="UTF-8"', 'encoding="UTF-16"').Replace(
        '{USER}', [System.Security.SecurityElement]::Escape($UserId)).Replace(
        '{EXE}', [System.Security.SecurityElement]::Escape($Executable)).Replace(
        '{DIRECTORY}', [System.Security.SecurityElement]::Escape($WorkingDirectory))
}

function Get-CompanionStartupTaskFolder {
    [CmdletBinding()]
    param()

    $service = New-Object -ComObject 'Schedule.Service'
    $service.Connect()
    return $service.GetFolder('\')
}

function Install-CompanionStartup {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Executable,

        [Parameter(Mandatory)]
        [string]$WorkingDirectory,

        [string]$UserId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name,

        [object]$TaskFolder,

        [scriptblock]$RemoveLegacyRunEntry
    )

    if ($null -eq $TaskFolder) {
        $TaskFolder = Get-CompanionStartupTaskFolder
    }

    $taskXml = New-CompanionStartupTaskXml `
        -Executable $Executable `
        -WorkingDirectory $WorkingDirectory `
        -UserId $UserId

    $null = $TaskFolder.RegisterTask(
        $script:CompanionStartupTaskName,
        $taskXml,
        $script:TaskCreateOrUpdate,
        $UserId,
        $null,
        $script:TaskLogonInteractiveToken,
        $null)

    if ($null -eq $RemoveLegacyRunEntry) {
        Remove-ItemProperty `
            -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' `
            -Name 'CodexUsageCompanion' `
            -ErrorAction SilentlyContinue
    }
    else {
        & $RemoveLegacyRunEntry
    }
}

function Start-CompanionStartupTask {
    [CmdletBinding()]
    param(
        [object]$TaskFolder
    )

    if ($null -eq $TaskFolder) {
        $TaskFolder = Get-CompanionStartupTaskFolder
    }

    $task = $TaskFolder.GetTask($script:CompanionStartupTaskName)
    $null = $task.Run($null)
}

function Disable-CompanionStartupTask {
    [CmdletBinding()]
    param(
        [object]$TaskFolder
    )

    if ($null -eq $TaskFolder) {
        $TaskFolder = Get-CompanionStartupTaskFolder
    }

    return Set-CompanionStartupTaskEnabled `
        -TaskFolder $TaskFolder `
        -Enabled $false
}

function Enable-CompanionStartupTask {
    [CmdletBinding()]
    param(
        [object]$TaskFolder
    )

    if ($null -eq $TaskFolder) {
        $TaskFolder = Get-CompanionStartupTaskFolder
    }

    return Set-CompanionStartupTaskEnabled `
        -TaskFolder $TaskFolder `
        -Enabled $true
}

function Remove-CompanionStartupTask {
    [CmdletBinding()]
    param(
        [object]$TaskFolder
    )

    if ($null -eq $TaskFolder) {
        $TaskFolder = Get-CompanionStartupTaskFolder
    }

    try {
        $TaskFolder.DeleteTask($script:CompanionStartupTaskName, 0)
    }
    catch {
        if (-not (Test-CompanionTaskMissingError -Exception $_.Exception)) {
            throw
        }
    }
}

function Uninstall-CompanionStartup {
    [CmdletBinding()]
    param(
        [object]$TaskFolder,

        [scriptblock]$RemoveLegacyRunEntry
    )

    Remove-CompanionStartupTask -TaskFolder $TaskFolder

    if ($null -eq $RemoveLegacyRunEntry) {
        Remove-ItemProperty `
            -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' `
            -Name 'CodexUsageCompanion' `
            -ErrorAction SilentlyContinue
    }
    else {
        & $RemoveLegacyRunEntry
    }
}

function Test-CompanionTaskMissingError {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [System.Exception]$Exception
    )

    $current = $Exception
    while ($null -ne $current) {
        if ($current.HResult -eq $script:FileNotFoundHResult) {
            return $true
        }

        $current = $current.InnerException
    }

    return $false
}

function Set-CompanionStartupTaskEnabled {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$TaskFolder,

        [Parameter(Mandatory)]
        [bool]$Enabled
    )

    try {
        $task = $TaskFolder.GetTask($script:CompanionStartupTaskName)
        $task.Enabled = $Enabled
        return $true
    }
    catch {
        if (Test-CompanionTaskMissingError -Exception $_.Exception) {
            return $false
        }

        throw
    }
}
