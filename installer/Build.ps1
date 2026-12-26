[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $projectRoot 'src\CodexUsageCompanion\CodexUsageCompanion.csproj'
$output = Join-Path $projectRoot 'publish\win-x64'
$staging = Join-Path $projectRoot ('artifacts\bundle-' + [Guid]::NewGuid().ToString('N'))
$nugetConfig = Join-Path $projectRoot 'NuGet.Config'
. (Join-Path $PSScriptRoot 'DotNetSdk.ps1')

# This script can run in an interactive developer shell. Restore its environment
# before returning, so the installed program sees the real user's login context.
$environment = @{}
foreach ($name in 'DOTNET_CLI_HOME','DOTNET_SKIP_FIRST_TIME_EXPERIENCE','DOTNET_CLI_TELEMETRY_OPTOUT','DOTNET_ROOT','APPDATA') {
    $environment[$name] = [Environment]::GetEnvironmentVariable($name)
}
Push-Location -LiteralPath $projectRoot
try {
    $env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-cli-home'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:APPDATA = Join-Path $projectRoot '.build-appdata'
    $dotnet = Find-CompanionSdk
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    Write-Host "Building with $dotnet"

    & $dotnet restore $project --runtime win-x64 --configfile $nugetConfig -p:NuGetAudit=false --nologo -m:1
    if ($LASTEXITCODE -ne 0) {
        throw "NuGet restore failed (exit $LASTEXITCODE). Check access to nuget.org or the local package cache."
    }

    & $dotnet publish $project --configuration $Configuration --runtime win-x64 --self-contained true --output $staging --no-restore --nologo -m:1 -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
    if ($LASTEXITCODE -ne 0) { throw "Publish failed (exit $LASTEXITCODE)." }

    $exe = Join-Path $staging 'CodexUsageCompanion.exe'
    $files = @(Get-ChildItem -LiteralPath $staging -Force)
    if ($files.Count -ne 1 -or !(Test-Path -LiteralPath $exe -PathType Leaf)) {
        throw 'Unexpected publish layout. A dependency was left outside the self-contained bundle. Refusing to release an incomplete package.'
    }

    # Keep this footer in sync with PackageIntegrity.Verify. The public SHA-256 below
    # covers the entire finalized file, including this corruption check.
    $stream = [IO.File]::Open($exe, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash($stream)
        $marker = [Text.Encoding]::ASCII.GetBytes('CUC-WIN-X64-V1')
        $stream.Write($marker, 0, $marker.Length)
        $stream.Write($digest, 0, $digest.Length)
    } finally { $sha.Dispose(); $stream.Dispose() }

    $version = ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe)).ProductVersion.Split('+')[0]
    $probe = Start-Process -FilePath $exe -ArgumentList '--verify-package' -PassThru -WindowStyle Hidden -WorkingDirectory $staging
    if (!$probe.WaitForExit(30000) -or $probe.ExitCode -ne 0) {
        throw 'Self-contained integrity and WPF load verification failed. No release was produced.'
    }
    $release = Join-Path $projectRoot "artifacts\$($Configuration.ToLowerInvariant())\v$version"
    $asset = "CodexUsageCompanion-v$version-win-x64-Setup.exe"
    $package = Join-Path $release $asset
    New-Item -ItemType Directory -Path $output,$release -Force | Out-Null
    # Historical builds left native libraries and debug symbols next to the EXE.
    # Archive only those known artifacts. Never sweep unrelated files in publish/.
    $legacy = @('D3DCompiler_47_cor3.dll','PenImc_cor3.dll','PresentationNative_cor3.dll',
        'vcruntime140_cor3.dll','wpfgfx_cor3.dll','CodexUsageCompanion.pdb','CodexUsageCompanion.Core.pdb')
    $archive = Join-Path $projectRoot ('artifacts\legacy-publish-' + [Guid]::NewGuid().ToString('N'))
    foreach ($folder in @((Split-Path -Parent $output), $output, (Join-Path $projectRoot 'artifacts'))) {
        if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Refusing to replace a linked publish directory.'
        }
    }
    $old = @(Get-ChildItem -LiteralPath $output -File | Where-Object { $_.Name -in $legacy })
    if ($old.Count) {
        New-Item -ItemType Directory -Path $archive | Out-Null
        foreach ($item in $old) {
            if ($item.DirectoryName -ne $output -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw 'Unexpected publish file location.'
            }
            Move-Item -LiteralPath $item.FullName -Destination $archive
        }
    }
    Copy-Item -LiteralPath $exe -Destination (Join-Path $output 'CodexUsageCompanion.exe') -Force
    Copy-Item -LiteralPath $exe -Destination $package -Force
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $package).Hash.ToLowerInvariant()
    if ($hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash) { throw 'Copy verification failed.' }
    [IO.File]::WriteAllText("$package.sha256", "$hash  $asset" + [Environment]::NewLine, [Text.Encoding]::ASCII)
    # Only remove this run's verified staging file and its now-empty directory.
    if ((Get-Item -LiteralPath $staging -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Unexpected linked staging directory.'
    }
    [IO.File]::Delete($exe)
    [IO.Directory]::Delete($staging, $false)
    Write-Host "Package: $package"
    Write-Host "SHA-256: $hash"
} finally {
    Pop-Location
    foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, $environment[$name]) }
}
