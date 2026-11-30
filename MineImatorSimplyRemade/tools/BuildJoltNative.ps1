param(
    [string]$Generator = 'Visual Studio 18 2026',
    [int]$Parallelism = 4
)

$ErrorActionPreference = 'Stop'

$projectDirectory = Split-Path -Parent $PSScriptRoot
$workDirectory = Join-Path $projectDirectory 'obj\joltc-no-avx2'
$joltCSource = Join-Path $workDirectory 'joltc'
$joltPhysicsSource = Join-Path $workDirectory 'JoltPhysics'
$buildDirectory = Join-Path $workDirectory 'build'
$nativeOutput = Join-Path $projectDirectory 'joltc.dll'
$licenseDirectory = Join-Path $PSScriptRoot 'JoltNative\licenses'
$joltCRepository = 'https://github.com/amerkoleci/joltc.git'
$joltCCommit = 'b0544cbf9547453d98f9433f05b6df44442db648'
$joltPhysicsRepository = 'https://github.com/jrouwe/JoltPhysics.git'
$joltPhysicsCommit = 'cf16769bb0ede9c45d57d06068ff0689e9702f5c'

if ($Parallelism -lt 1) {
    throw 'Parallelism must be at least 1.'
}

$git = (Get-Command 'git' -ErrorAction Stop).Source
$cmake = (Get-Command 'cmake' -ErrorAction Stop).Source

function Invoke-CheckedCommand {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $FilePath $($Arguments -join ' ')"
    }
}

function Get-SourceCheckout {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Repository,
        [Parameter(Mandatory = $true)][string]$Commit
    )

    if (Test-Path -LiteralPath (Join-Path $Path '.git')) {
        Invoke-CheckedCommand $git @('-C', $Path, 'fetch', '--depth', '1', 'origin', $Commit)
    } elseif (Test-Path -LiteralPath $Path) {
        throw "Source directory exists but is not a Git checkout: $Path"
    } else {
        Invoke-CheckedCommand $git @('clone', '--filter=blob:none', '--no-checkout', $Repository, $Path)
        Invoke-CheckedCommand $git @('-C', $Path, 'fetch', '--depth', '1', 'origin', $Commit)
    }

    Invoke-CheckedCommand $git @('-C', $Path, 'checkout', '--detach', $Commit)
    $actualCommit = (& $git '-C' $Path 'rev-parse' 'HEAD').Trim()
    if ($LASTEXITCODE -ne 0 -or $actualCommit -ne $Commit) {
        throw "Expected source commit $Commit at $Path, got '$actualCommit'."
    }
}

New-Item -ItemType Directory -Path $workDirectory -Force | Out-Null
Get-SourceCheckout $joltCSource $joltCRepository $joltCCommit
Get-SourceCheckout $joltPhysicsSource $joltPhysicsRepository $joltPhysicsCommit

$cmakeArguments = @(
    '-S', $joltCSource,
    '-B', $buildDirectory,
    '-G', $Generator,
    '-A', 'x64',
    "-DJOLT_PHYSICS_ROOT:PATH=$joltPhysicsSource",
    '-DJPH_BUILD_SHARED:BOOL=ON',
    '-DJPH_INSTALL:BOOL=OFF',
    '-DJPH_SAMPLES:BOOL=OFF',
    '-DJPH_TESTS:BOOL=OFF',
    '-DUSE_STATIC_MSVC_RUNTIME_LIBRARY:BOOL=ON',
    '-DUSE_SSE4_1:BOOL=OFF',
    '-DUSE_SSE4_2:BOOL=OFF',
    '-DUSE_AVX:BOOL=OFF',
    '-DUSE_AVX2:BOOL=OFF',
    '-DUSE_AVX512:BOOL=OFF',
    '-DUSE_LZCNT:BOOL=OFF',
    '-DUSE_TZCNT:BOOL=OFF',
    '-DUSE_F16C:BOOL=OFF',
    '-DUSE_FMADD:BOOL=OFF'
)
Invoke-CheckedCommand $cmake $cmakeArguments
Invoke-CheckedCommand $cmake @('--build', $buildDirectory, '--config', 'Distribution', '--target', 'joltc', '--parallel', "$Parallelism")

$builtDll = Join-Path $buildDirectory 'bin\Distribution\joltc.dll'
if (-not (Test-Path -LiteralPath $builtDll)) {
    throw "CMake completed without the expected native library: $builtDll"
}

Copy-Item -LiteralPath $builtDll -Destination $nativeOutput -Force
New-Item -ItemType Directory -Path $licenseDirectory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $joltCSource 'LICENSE') -Destination (Join-Path $licenseDirectory 'joltc-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $joltPhysicsSource 'LICENSE') -Destination (Join-Path $licenseDirectory 'JoltPhysics-LICENSE.txt') -Force

Get-FileHash -Algorithm SHA256 -LiteralPath $nativeOutput
Write-Host "Built SSE2-baseline joltc.dll: $nativeOutput"