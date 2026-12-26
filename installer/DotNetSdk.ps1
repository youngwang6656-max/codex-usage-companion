function Find-CompanionSdk {
    [CmdletBinding()]
    param(
        [string[]]$Candidates,
        [scriptblock]$ReadVersion = { param($exe) & $exe --version 2>$null }
    )

    if (!$PSBoundParameters.ContainsKey('Candidates')) {
        $Candidates = @(
            if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT 'dotnet.exe' }
            if ($env:USERPROFILE) { Join-Path $env:USERPROFILE '.dotnet\dotnet.exe' }
            if ($env:ProgramW6432) { Join-Path $env:ProgramW6432 'dotnet\dotnet.exe' }
            if ($env:ProgramFiles) { Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }
            Get-Command 'dotnet.exe' -CommandType Application -All -ErrorAction SilentlyContinue |
                ForEach-Object { $_.Source }
        )
    }

    $installed = @()
    foreach ($exe in ($Candidates | Select-Object -Unique)) {
        if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { continue }
        try {
            $version = & $ReadVersion $exe
            if ($version -match '^8\.\d+\.\d+$') { return $exe }
        } catch { }
        if (!$PSBoundParameters.ContainsKey('ReadVersion')) {
            $installed += @(& $exe --list-sdks 2>$null | Where-Object { $_ -match '^\d+\.' })
        } elseif ($version) { $installed += $version }
    }

    if ($installed.Count) {
        throw 'Incompatible .NET SDK. Install the x64 .NET 8 SDK (8.0.100 or newer 8.0 feature band).'
    }
    throw 'No .NET SDK found. Building from source requires the .NET 8 x64 SDK. For installation, download the Setup.exe asset from GitHub Releases.'
}
