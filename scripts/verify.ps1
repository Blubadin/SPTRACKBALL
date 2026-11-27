$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Path $PSScriptRoot -Parent
$solutionPath = Join-Path $repoRoot "SPTRACKBALL.slnx"
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$logPath = Join-Path $env:TEMP "sptb-verify-$timestamp.log"

function Resolve-DotNet {
    if (-not [string]::IsNullOrWhiteSpace($env:SPTB_DOTNET) -and (Test-Path -LiteralPath $env:SPTB_DOTNET)) {
        return $env:SPTB_DOTNET
    }

    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $toolsDotNet = Join-Path $env:LOCALAPPDATA "SportScoutTools\dotnet\dotnet.exe"
        if (Test-Path -LiteralPath $toolsDotNet) {
            return $toolsDotNet
        }
    }

    $cmd = Get-Command "dotnet" -ErrorAction SilentlyContinue
    if ($null -ne $cmd) {
        return $cmd.Source
    }

    return $null
}

function Write-LogLine {
    param([string]$Line)
    Write-Host $Line
    Add-Content -Path $logPath -Value $Line -Encoding ascii
}

function Invoke-LoggedStep {
    param(
        [Parameter(Mandatory = $true)][string]$Title,
        [Parameter(Mandatory = $true)][string]$DotNetExe,
        [Parameter(Mandatory = $true)][string[]]$Arguments
    )

    Write-LogLine "=== $Title ==="
    Write-LogLine ("Command: $DotNetExe " + ($Arguments -join " "))

    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $DotNetExe @Arguments 2>&1 | ForEach-Object {
            $text = $_.ToString()
            Write-LogLine $text
        }
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevPref
    }

    if ($exitCode -ne 0) {
        throw "$Title failed with exit code $exitCode."
    }
}

$dotnetExe = Resolve-DotNet
if ($null -eq $dotnetExe) {
    $msg = @"
Could not find .NET SDK 10.0.401 in any expected location:
  1. env:SPTB_DOTNET
  2. %LOCALAPPDATA%\SportScoutTools\dotnet\dotnet.exe
  3. dotnet on PATH

Install .NET SDK 10.0.401 (for example via winget or https://dotnet.microsoft.com/download/dotnet/10.0) or set SPTB_DOTNET to dotnet.exe.
"@
    [Console]::Error.WriteLine($msg)
    exit 2
}

$prevSdkPref = $ErrorActionPreference
$ErrorActionPreference = "Continue"
$sdkList = & $dotnetExe --list-sdks 2>&1 | ForEach-Object { $_.ToString() }
$sdkCheckExit = $LASTEXITCODE
$ErrorActionPreference = $prevSdkPref

if ($sdkCheckExit -ne 0 -or -not ($sdkList | Where-Object { $_ -match '^10\.0\.401\b' })) {
    $msg = @"
.NET SDK 10.0.401 was not found under '$dotnetExe'.
Detected SDKs:
$($sdkList -join [Environment]::NewLine)

Install .NET SDK 10.0.401 or point env:SPTB_DOTNET to a dotnet.exe that provides SDK 10.0.401.
"@
    [Console]::Error.WriteLine($msg)
    exit 2
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

"SPTRACKBALL verify started at $(Get-Date -Format 'o')" | Out-File -FilePath $logPath -Encoding ascii
Write-LogLine "Using dotnet: $dotnetExe"

$exitStatus = 0
Push-Location $repoRoot
try {
    Invoke-LoggedStep -Title "Restore (locked mode)" -DotNetExe $dotnetExe -Arguments @("restore", $solutionPath, "--locked-mode")
    Invoke-LoggedStep -Title "Build Debug" -DotNetExe $dotnetExe -Arguments @("build", $solutionPath, "-c", "Debug", "--no-restore")
    Invoke-LoggedStep -Title "Build Release" -DotNetExe $dotnetExe -Arguments @("build", $solutionPath, "-c", "Release", "--no-restore")
    Invoke-LoggedStep -Title "Test Release" -DotNetExe $dotnetExe -Arguments @("test", $solutionPath, "-c", "Release", "--no-build", "--no-restore")
    Write-LogLine "VERIFY PASSED"
} catch {
    Write-LogLine ($_ | Out-String)
    $exitStatus = 1
} finally {
    Pop-Location
}

Write-Host "Log file: $logPath"
exit $exitStatus
