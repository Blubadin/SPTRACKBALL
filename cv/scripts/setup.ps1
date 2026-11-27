[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("runtime", "cuda")]
    [string]$Profile
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$cvDir = (Resolve-Path (Join-Path $scriptDir "..")).Path

if ($Profile -eq "runtime") {
    $venvDir = Join-Path $cvDir ".venv"
    $lockFile = Join-Path $cvDir "requirements-runtime.lock"
    $expectedOrt = "onnxruntime-directml"
    $forbiddenOrt = @("onnxruntime", "onnxruntime-gpu")
} else {
    $venvDir = Join-Path $cvDir ".venv-cuda"
    $lockFile = Join-Path $cvDir "requirements-cuda.lock"
    $expectedOrt = "onnxruntime-gpu"
    $forbiddenOrt = @("onnxruntime", "onnxruntime-directml")
}

if (-not (Test-Path $lockFile)) {
    throw "Lockfile not found: $lockFile"
}

Write-Host "Setting up sptb-cv ($Profile) in $venvDir ..."
& py -3.12 -m venv $venvDir
if ($LASTEXITCODE -ne 0) {
    throw "Failed to create Python 3.12 venv at $venvDir"
}

$pythonExe = Join-Path $venvDir "Scripts\python.exe"
if (-not (Test-Path $pythonExe)) {
    throw "Python executable not found in venv: $pythonExe"
}

& $pythonExe -m pip install --upgrade pip
if ($LASTEXITCODE -ne 0) {
    throw "Failed to upgrade pip"
}

# Install pinned dependencies with --no-deps so transitive extras (e.g., trackers -> opencv-python)
# cannot re-introduce non-headless OpenCV or conflicting onnxruntime packages.
& $pythonExe -m pip install --no-deps -r $lockFile
if ($LASTEXITCODE -ne 0) {
    throw "Failed to install pinned requirements from $lockFile"
}

& $pythonExe -m pip install --no-deps -e $cvDir
if ($LASTEXITCODE -ne 0) {
    throw "Failed to install editable sptb-cv package"
}

# Defensive check: ensure only the intended onnxruntime package is installed,
# opencv-python (non-headless) is absent, and ultralytics is absent.
$verifyCode = @"
from importlib import metadata
import sys

installed = {d.metadata['Name'].lower(): d.version for d in metadata.distributions() if d.metadata.get('Name')}
expected_ort = '$expectedOrt'
forbidden_ort = [$(($forbiddenOrt | ForEach-Object { "'$_'" }) -join ", ")]

if expected_ort not in installed:
    print(f'ERROR: missing {expected_ort}', file=sys.stderr)
    sys.exit(1)
for pkg in forbidden_ort:
    if pkg in installed:
        print(f'ERROR: forbidden conflicting package installed: {pkg}', file=sys.stderr)
        sys.exit(1)
if 'opencv-python' in installed:
    print('ERROR: non-headless opencv-python must not be installed', file=sys.stderr)
    sys.exit(1)
if 'opencv-python-headless' not in installed:
    print('ERROR: opencv-python-headless is missing', file=sys.stderr)
    sys.exit(1)
if 'ultralytics' in installed:
    print('ERROR: forbidden package ultralytics is installed', file=sys.stderr)
    sys.exit(1)

print(f'Verified {len(installed)} packages; sole ORT={expected_ort}=={installed[expected_ort]}')
"@

& $pythonExe -c $verifyCode
if ($LASTEXITCODE -ne 0) {
    throw "Post-install package verification failed"
}

Write-Host "Setup complete for profile '$Profile': $venvDir"
