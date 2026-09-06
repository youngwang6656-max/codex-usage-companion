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

    $escapedExecutable = [System.Security.SecurityElement]::Escape($Executable)
    $escapedWorkingDirectory = [System.Security.SecurityElement]::Escape($WorkingDirectory)
    $escapedUserId = [System.Security.SecurityElement]::Escape($UserId)

    return @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Starts Codex Usage Companion at user logon and whenever Codex Desktop launches.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>$escapedUserId</UserId>
    </LogonTrigger>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription><![CDATA[<QueryList><Query Id='0' Path='Microsoft-Windows-AppModel-Runtime/Admin'><Select Path='Microsoft-Windows-AppModel-Runtime/Admin'>*[System[Provider[@Name='Microsoft-Windows-AppModel-Runtime'] and EventID=201] and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select></Query></QueryList>]]></Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="CurrentUser">
      <UserId>$escapedUserId</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>true</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="CurrentUser">
    <Exec>
      <Command>$escapedExecutable</Command>
      <Arguments>--background</Arguments>
      <WorkingDirectory>$escapedWorkingDirectory</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"@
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
