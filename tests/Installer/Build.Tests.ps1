Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$installer = Join-Path $PSScriptRoot '..\..\installer'
. (Join-Path $installer 'DotNetSdk.ps1')

function Assert-FailureContains {
    param([scriptblock]$Operation, [string]$Phrase)
    try { & $Operation }
    catch {
        if ($_.Exception.Message.Contains($Phrase)) { return }
        throw
    }
    throw "Expected failure: $Phrase"
}

# Use existing files as stubs. No SDK installation, registry edits or network calls.
$a = Join-Path $installer 'Build.ps1'
$b = Join-Path $installer 'Install.ps1'
foreach ($candidates in @(@($a,$b), @($b,$a))) {
    $result = Find-CompanionSdk -Candidates $candidates -ReadVersion {
        param($file)
        if ($file -eq $b) { return '8.0.423' }
        return '10.0.100'
    }
    if ($result -ne $b) { throw 'The matching 8.0 SDK must be selected regardless of PATH order.' }
}
Assert-FailureContains { Find-CompanionSdk -Candidates @($a) -ReadVersion { '9.0.100' } } 'Incompatible'
Assert-FailureContains { Find-CompanionSdk -Candidates @($a) -ReadVersion { return $null } } 'No .NET SDK'
Assert-FailureContains { Find-CompanionSdk -Candidates @() } 'No .NET SDK'
Assert-FailureContains {
    & (Join-Path $installer 'Install.ps1') -SourceDirectory $PSScriptRoot
} 'Setup.exe'
Write-Host 'PASS: SDK selection, missing/incompatible SDK, missing release instructions.'
