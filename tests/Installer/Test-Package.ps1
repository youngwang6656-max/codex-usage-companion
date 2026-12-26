[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package)

$ErrorActionPreference = 'Stop'
$asset = Get-Item -LiteralPath $Package
$hash = (Get-FileHash -LiteralPath $asset.FullName -Algorithm SHA256).Hash
if (Test-Path -LiteralPath "$($asset.FullName).sha256") {
    $expected = (Get-Content -LiteralPath "$($asset.FullName).sha256" -Raw).Split(' ')[0]
    if ($hash -ne $expected) { throw 'Downloaded asset SHA-256 mismatch.' }
}
$root = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) ('artifacts\package-test-' + [Guid]::NewGuid().ToString('N'))
$work = Join-Path $root (([char]0x5b89).ToString() + [char]0x88c5 + ' isolated test')
New-Item -ItemType Directory -Path $work -Force | Out-Null
$exe = Join-Path $work 'Setup.exe'
Copy-Item -LiteralPath $asset.FullName -Destination $exe
$oldEnvironment = @{}
foreach ($name in 'PATH','DOTNET_ROOT','DOTNET_ROOT_X64','NUGET_PACKAGES','DOTNET_BUNDLE_EXTRACT_BASE_DIR','DOTNET_MULTILEVEL_LOOKUP') {
    $oldEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"
    $env:DOTNET_ROOT = Join-Path $root 'no-sdk'
    $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:NUGET_PACKAGES = Join-Path $root 'no-cache'
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $root 'extracted'
    if (@(Get-ChildItem -LiteralPath $work).Count -ne 1) { throw 'Test directory must contain only Setup.exe.' }
    $process = Start-Process -FilePath $exe -ArgumentList '--verify-package' -WorkingDirectory $work -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(30000)) { throw 'Package test timed out.' }
    if ($process.ExitCode -ne 0) { throw "Self-contained WPF verification failed (exit $($process.ExitCode))." }
    $native = @(Get-ChildItem -LiteralPath $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Recurse -File | ForEach-Object { $_.Name })
    foreach ($name in 'D3DCompiler_47_cor3.dll','PenImc_cor3.dll','PresentationNative_cor3.dll','vcruntime140_cor3.dll','wpfgfx_cor3.dll') {
        if ($name -notin $native) { throw "Incomplete native bundle: $name" }
    }
    # Corrupt the integrity footer, preserving the PE header and the .NET host.
    $stream = [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None')
    try {
        $stream.Position = $stream.Length - 1
        $last = $stream.ReadByte()
        $stream.Position = $stream.Length - 1
        $stream.WriteByte($last -bxor 1)
    } finally { $stream.Dispose() }
    $bad = Start-Process -FilePath $exe -ArgumentList '--verify-package' -WorkingDirectory $work -WindowStyle Hidden -PassThru
    if (!$bad.WaitForExit(30000) -or $bad.ExitCode -ne 12) { throw 'Damaged package was not rejected.' }
    # Never leave a deliberately corrupted installer in the test output.
    [IO.File]::Delete($exe)
    [IO.Directory]::Delete($work, $false)
    Write-Host "PASS: standalone WPF render, Unicode + spaces, SDK/cache paths excluded, five native dependencies, corruption rejected. SHA256 $hash"
} finally {
    foreach ($name in $oldEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $oldEnvironment[$name]) }
}
