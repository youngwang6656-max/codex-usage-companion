Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$helperPath = Join-Path $PSScriptRoot '..\..\installer\CompanionStartupTask.ps1'
if (-not (Test-Path -LiteralPath $helperPath)) {
    throw "Expected startup-task helper at $helperPath."
}

. $helperPath

function Assert-Equal {
    param(
        [Parameter(Mandatory)]
        [AllowNull()]
        [object]$Expected,

        [AllowNull()]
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

class RecordingRegisteredTask {
    [int]$RunCount
    [object]$LastRunParameter
    [bool]$Enabled = $true

    [object] Run([object]$parameters) {
        $this.RunCount++
        $this.LastRunParameter = $parameters
        return $null
    }
}

class RecordingTaskFolder {
    [System.Collections.Generic.List[string]]$Events
    [object[]]$LastRegisterCall
    [string]$LastDeletedTaskName
    [bool]$FailRegistration
    [bool]$FailGetAsMissing
    [bool]$FailDeletionAsMissing
    [bool]$FailDeletionUnexpectedly
    [RecordingRegisteredTask]$RegisteredTask

    RecordingTaskFolder() {
        $this.Events = [System.Collections.Generic.List[string]]::new()
        $this.RegisteredTask = [RecordingRegisteredTask]::new()
    }

    [object] RegisterTask(
        [string]$path,
        [string]$xml,
        [int]$flags,
        [object]$userId,
        [object]$password,
        [int]$logonType,
        [object]$securityDescriptor) {

        $this.Events.Add('register')
        $this.LastRegisterCall = @(
            $path,
            $xml,
            $flags,
            $userId,
            $password,
            $logonType,
            $securityDescriptor)

        if ($this.FailRegistration) {
            throw [System.InvalidOperationException]::new('Registration failed.')
        }

        return $this.RegisteredTask
    }

    [object] GetTask([string]$path) {
        if ($this.FailGetAsMissing) {
            throw [System.Runtime.InteropServices.COMException]::new(
                'The system cannot find the file specified.',
                -2147024894)
        }

        return $this.RegisteredTask
    }

    [void] DeleteTask([string]$path, [int]$flags) {
        $this.Events.Add('delete')
        $this.LastDeletedTaskName = $path

        if ($this.FailDeletionAsMissing) {
            throw [System.Runtime.InteropServices.COMException]::new(
                'The system cannot find the file specified.',
                -2147024894)
        }

        if ($this.FailDeletionUnexpectedly) {
            throw [System.UnauthorizedAccessException]::new('Deletion denied.')
        }
    }
}

function Select-TaskXmlText {
    param(
        [Parameter(Mandatory)]
        [xml]$Document,

        [Parameter(Mandatory)]
        [string]$XPath
    )

    $namespaceManager = [System.Xml.XmlNamespaceManager]::new($Document.NameTable)
    $namespaceManager.AddNamespace('t', 'http://schemas.microsoft.com/windows/2004/02/mit/task')
    $node = $Document.SelectSingleNode($XPath, $namespaceManager)
    if ($null -eq $node) {
        throw "Task XML node not found: $XPath"
    }

    return $node.InnerText
}

function Test-TaskDefinitionStartsAtLogonAndWhenCodexLaunches {
    $executable = 'C:\Program Files\Codex Usage Companion\CodexUsageCompanion.exe'
    $workingDirectory = 'C:\Program Files\Codex Usage Companion'
    $userId = 'MATEBOOK14\WangYan'
    [xml]$document = New-CompanionStartupTaskXml `
        -Executable $executable `
        -WorkingDirectory $workingDirectory `
        -UserId $userId

    Assert-Equal -Expected $executable -Actual (Select-TaskXmlText $document '//t:Actions/t:Exec/t:Command') -Description 'Task action should launch the installed executable'
    Assert-Equal -Expected '--background' -Actual (Select-TaskXmlText $document '//t:Actions/t:Exec/t:Arguments') -Description 'Task action should use background mode'
    Assert-Equal -Expected $workingDirectory -Actual (Select-TaskXmlText $document '//t:Actions/t:Exec/t:WorkingDirectory') -Description 'Task action should use the install directory'
    Assert-Equal -Expected $userId -Actual (Select-TaskXmlText $document '//t:Triggers/t:LogonTrigger/t:UserId') -Description 'Logon trigger should target the current user'
    $expectedSubscription = "<QueryList><Query Id='0' Path='Microsoft-Windows-AppModel-Runtime/Admin'><Select Path='Microsoft-Windows-AppModel-Runtime/Admin'>*[System[Provider[@Name='Microsoft-Windows-AppModel-Runtime'] and EventID=201] and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select></Query></QueryList>"
    Assert-Equal -Expected $expectedSubscription -Actual (Select-TaskXmlText $document '//t:Triggers/t:EventTrigger/t:Subscription') -Description 'Event trigger should match the stable Codex application identity across package versions'
    Assert-Equal -Expected 'true' -Actual (Select-TaskXmlText $document '//t:Triggers/t:EventTrigger/t:Enabled') -Description 'Codex launch recovery trigger should be enabled'
    Assert-Equal -Expected $userId -Actual (Select-TaskXmlText $document '//t:Principals/t:Principal/t:UserId') -Description 'Task principal should target the current user'
    Assert-Equal -Expected 'InteractiveToken' -Actual (Select-TaskXmlText $document '//t:Principals/t:Principal/t:LogonType') -Description 'Task should require only the interactive user token'
    Assert-Equal -Expected 'LeastPrivilege' -Actual (Select-TaskXmlText $document '//t:Principals/t:Principal/t:RunLevel') -Description 'Task should not request elevation'
    Assert-Equal -Expected 'IgnoreNew' -Actual (Select-TaskXmlText $document '//t:Settings/t:MultipleInstancesPolicy') -Description 'Task Scheduler should suppress duplicate launches'
    $namespaceManager = [System.Xml.XmlNamespaceManager]::new($document.NameTable)
    $namespaceManager.AddNamespace('t', 'http://schemas.microsoft.com/windows/2004/02/mit/task')
    $restartNode = $document.SelectSingleNode('//t:Settings/t:RestartOnFailure', $namespaceManager)
    Assert-True -Condition ($null -eq $restartNode) -Description 'Task should not claim unsupported recovery from arbitrary external termination'
    Assert-Equal -Expected 'PT0S' -Actual (Select-TaskXmlText $document '//t:Settings/t:ExecutionTimeLimit') -Description 'The background listener should not have a time limit'
    Assert-Equal -Expected 'true' -Actual (Select-TaskXmlText $document '//t:Settings/t:StartWhenAvailable') -Description 'A missed logon launch should run when available'
    Assert-Equal -Expected 'false' -Actual (Select-TaskXmlText $document '//t:Settings/t:DisallowStartIfOnBatteries') -Description 'Laptop battery power should not suppress the listener'
    Assert-Equal -Expected 'false' -Actual (Select-TaskXmlText $document '//t:Settings/t:StopIfGoingOnBatteries') -Description 'Switching to battery should not stop the listener'
}

function Test-InstallRegistersSupervisorBeforeRemovingLegacyRunEntry {
    $folder = [RecordingTaskFolder]::new()
    $removeRun = {
        $folder.Events.Add('remove-run')
    }.GetNewClosure()

    Install-CompanionStartup `
        -Executable 'C:\Installed\CodexUsageCompanion.exe' `
        -WorkingDirectory 'C:\Installed' `
        -UserId 'MATEBOOK14\WangYan' `
        -TaskFolder $folder `
        -RemoveLegacyRunEntry $removeRun

    Assert-Equal -Expected 'register,remove-run' -Actual ([string]::Join(',', $folder.Events)) -Description 'Legacy Run fallback should remain until task registration succeeds'
    Assert-Equal -Expected 'CodexUsageCompanion' -Actual $folder.LastRegisterCall[0] -Description 'Task should use the stable product name'
    Assert-Equal -Expected 6 -Actual $folder.LastRegisterCall[2] -Description 'Task should be created or updated atomically'
    Assert-Equal -Expected 'MATEBOOK14\WangYan' -Actual $folder.LastRegisterCall[3] -Description 'Task registration should use the same concrete user as the task principal'
    Assert-Equal -Expected 3 -Actual $folder.LastRegisterCall[5] -Description 'Task registration should use the interactive token logon type'
}

function Test-InstallKeepsLegacyRunEntryWhenRegistrationFails {
    $folder = [RecordingTaskFolder]::new()
    $folder.FailRegistration = $true
    $runState = [pscustomobject]@{ Removed = $false }
    $removeRun = {
        $runState.Removed = $true
    }.GetNewClosure()
    $didThrow = $false

    try {
        Install-CompanionStartup `
            -Executable 'C:\Installed\CodexUsageCompanion.exe' `
            -WorkingDirectory 'C:\Installed' `
            -UserId 'MATEBOOK14\WangYan' `
            -TaskFolder $folder `
            -RemoveLegacyRunEntry $removeRun
    }
    catch {
        $didThrow = $true
        Assert-Equal -Expected 'Registration failed.' -Actual $_.Exception.Message -Description 'Registration failure should propagate'
    }

    Assert-True -Condition $didThrow -Description 'Registration failure should not be swallowed'
    Assert-True -Condition (-not $runState.Removed) -Description 'Legacy Run fallback should survive registration failure'
}

function Test-StartUsesTheRegisteredTask {
    $folder = [RecordingTaskFolder]::new()

    Start-CompanionStartupTask -TaskFolder $folder

    Assert-Equal -Expected 1 -Actual $folder.RegisteredTask.RunCount -Description 'Installed task should be started exactly once'
    Assert-Equal -Expected $null -Actual $folder.RegisteredTask.LastRunParameter -Description 'Task should start without runtime parameters'
}

function Test-DisableStopsFutureRestartsWithoutStoppingTheCurrentInstance {
    $folder = [RecordingTaskFolder]::new()

    $taskExisted = Disable-CompanionStartupTask -TaskFolder $folder

    Assert-True -Condition $taskExisted -Description 'Disable should report that existing supervision was suspended'
    Assert-True -Condition (-not $folder.RegisteredTask.Enabled) -Description 'Update should disable supervision before requesting graceful shutdown'
}

function Test-EnableRestoresSuspendedSupervisionAndMissingTasksAreReported {
    $folder = [RecordingTaskFolder]::new()
    $folder.RegisteredTask.Enabled = $false

    $taskExisted = Enable-CompanionStartupTask -TaskFolder $folder

    Assert-True -Condition $taskExisted -Description 'Enable should report that existing supervision was restored'
    Assert-True -Condition $folder.RegisteredTask.Enabled -Description 'Failed updates should be able to restore existing supervision'

    $missingFolder = [RecordingTaskFolder]::new()
    $missingFolder.FailGetAsMissing = $true

    $missingDisableResult = Disable-CompanionStartupTask -TaskFolder $missingFolder
    $missingEnableResult = Enable-CompanionStartupTask -TaskFolder $missingFolder

    Assert-True -Condition (-not $missingDisableResult) -Description 'Disable should report that no previous task exists during first migration'
    Assert-True -Condition (-not $missingEnableResult) -Description 'Enable should report that there is no previous task to restore'
}

function Test-UninstallRemovesSupervisorBeforeLegacyRunEntry {
    $folder = [RecordingTaskFolder]::new()
    $removeRun = {
        $folder.Events.Add('remove-run')
    }.GetNewClosure()

    Uninstall-CompanionStartup `
        -TaskFolder $folder `
        -RemoveLegacyRunEntry $removeRun

    Assert-Equal -Expected 'delete,remove-run' -Actual ([string]::Join(',', $folder.Events)) -Description 'Supervision should stop before the process is shut down'
    Assert-Equal -Expected 'CodexUsageCompanion' -Actual $folder.LastDeletedTaskName -Description 'Uninstall should delete the product task'
}

function Test-UninstallIgnoresOnlyAMissingTask {
    $missingFolder = [RecordingTaskFolder]::new()
    $missingFolder.FailDeletionAsMissing = $true
    $missingRunState = [pscustomobject]@{ Removed = $false }
    $removeMissingRun = {
        $missingRunState.Removed = $true
    }.GetNewClosure()

    Uninstall-CompanionStartup `
        -TaskFolder $missingFolder `
        -RemoveLegacyRunEntry $removeMissingRun

    Assert-True -Condition $missingRunState.Removed -Description 'A missing task should not block legacy Run cleanup'

    $deniedFolder = [RecordingTaskFolder]::new()
    $deniedFolder.FailDeletionUnexpectedly = $true
    $deniedRunState = [pscustomobject]@{ Removed = $false }
    $removeDeniedRun = {
        $deniedRunState.Removed = $true
    }.GetNewClosure()
    $didThrow = $false

    try {
        Uninstall-CompanionStartup `
            -TaskFolder $deniedFolder `
            -RemoveLegacyRunEntry $removeDeniedRun
    }
    catch {
        $didThrow = $true
        Assert-Equal -Expected ([System.UnauthorizedAccessException]) -Actual $_.Exception.GetType() -Description 'Unexpected task deletion failure should keep its exception type'
    }

    Assert-True -Condition $didThrow -Description 'Unexpected task deletion failure should propagate'
    Assert-True -Condition (-not $deniedRunState.Removed) -Description 'Legacy Run cleanup should wait until task deletion succeeds'
}

Test-TaskDefinitionStartsAtLogonAndWhenCodexLaunches
Test-InstallRegistersSupervisorBeforeRemovingLegacyRunEntry
Test-InstallKeepsLegacyRunEntryWhenRegistrationFails
Test-StartUsesTheRegisteredTask
Test-DisableStopsFutureRestartsWithoutStoppingTheCurrentInstance
Test-EnableRestoresSuspendedSupervisionAndMissingTasksAreReported
Test-UninstallRemovesSupervisorBeforeLegacyRunEntry
Test-UninstallIgnoresOnlyAMissingTask

Write-Host 'Companion startup-task behavior tests passed.'
