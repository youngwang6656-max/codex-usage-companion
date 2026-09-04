function Start-CompanionDetached {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Executable,

        [Parameter(Mandatory)]
        [string]$WorkingDirectory,

        [object]$ShellApplication
    )

    if ($null -eq $ShellApplication) {
        $ShellApplication = New-Object -ComObject Shell.Application
    }

    $ShellApplication.ShellExecute(
        $Executable,
        '--background',
        $WorkingDirectory,
        'open',
        0)
}
