# T17a ball detector: cache -> train -> export -> DirectML check. ASCII only (Windows PowerShell 5.1 safe).
# Usage:  powershell -NoProfile -File cv\scripts\t17a_train.ps1 -Mode Smoke
#         powershell -NoProfile -File cv\scripts\t17a_train.ps1 -Mode Full -Run t17a-full-1
# Data and models come from SPTB_DATA_DIR / SPTB_MODELS_DIR (default C:\SPTRACKBALL\data, ...\models).
# Run ONE job at a time (RAM / CPU limit). The test split is never read by these commands.
param(
    [Parameter(Mandatory = $true)][ValidateSet("Smoke", "Full")][string]$Mode,
    [string]$Run = "",
    [string]$Repo = "C:\SPTRACKBALL",
    [string]$Src = ""
)
$ErrorActionPreference = "Stop"
if ($Src -eq "") { $Src = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) "src" }
$env:PYTHONPATH = $Src
$cuda = Join-Path $Repo "cv\.venv-cuda\Scripts\python.exe"
$rt = Join-Path $Repo "cv\.venv\Scripts\python.exe"
$tool = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) "tools\t17a_train_ball.py"
if ($Mode -eq "Smoke") {
    if ($Run -eq "") { $Run = "smoke" }
    $cache = "cache_smoke"
    & $cuda $tool cache --cache $cache --max-per-split 24
    & $cuda $tool train --cache $cache --run $Run --epochs 2 --max-steps 12 --batch-size 8 --seed 17
    & $cuda $tool export --cache $cache --run $Run --n-ref 8
    & $rt $tool check-onnx --run $Run
} else {
    if ($Run -eq "") { throw "-Run is required for Full" }
    & $cuda $tool cache --cache cache
    & $cuda $tool train --cache cache --run $Run --epochs 40 --batch-size 8 --seed 17
    & $cuda $tool export --cache cache --run $Run --n-ref 16
    & $rt $tool check-onnx --run $Run
}
