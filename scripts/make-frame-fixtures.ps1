param(
    [string]$OutDir = "",
    [int]$DurationSeconds = 600,
    [switch]$Force,
    [switch]$SkipVerify
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $dataDir = if ([string]::IsNullOrWhiteSpace($env:SPTB_DATA_DIR)) {
        "C:\SPTRACKBALL\data"
    } else {
        $env:SPTB_DATA_DIR
    }
    $OutDir = Join-Path $dataDir "fixtures-video"
}

$ffmpegCmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
$ffprobeCmd = Get-Command ffprobe.exe -ErrorAction SilentlyContinue
if (-not $ffmpegCmd -or -not $ffprobeCmd) {
    Write-Error "ffmpeg.exe and ffprobe.exe must be available on PATH."
    exit 2
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$resolvedOutDir = (Resolve-Path $OutDir).Path

function Build-BarcodeFilterChain {
    param([string]$PrefixFilter = "")
    $filters = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($PrefixFilter)) {
        $filters.Add($PrefixFilter)
    }
    # Solid black backdrop at top-left (704x80) for deterministic luma contrast.
    $filters.Add("drawbox=x=0:y=0:w=704:h=80:color=black:t=fill")
    # Left and right white alignment anchors (always 1).
    $filters.Add("drawbox=x=8:y=16:w=16:h=48:color=white:t=fill")
    $filters.Add("drawbox=x=676:y=16:w=16:h=48:color=white:t=fill")
    # 16-bit binary frame index barcode: bit 0 (LSB) at left, bit 15 (MSB) at right.
    for ($b = 0; $b -lt 16; $b++) {
        $pow2 = [int][Math]::Pow(2, $b)
        $x = 32 + $b * 40
        $filters.Add("drawbox=x=$x`:y=16:w=32:h=48:color=white:t=fill:enable='eq(mod(floor(n/$pow2),2),1)'")
    }
    return ($filters -join ",")
}

function Invoke-FfmpegGenerate {
    param(
        [string]$Name,
        [string[]]$FfmpegArgs
    )
    $targetPath = Join-Path $resolvedOutDir $Name
    if ((Test-Path $targetPath) -and (-not $Force)) {
        Write-Host "[SKIP] Already exists (use -Force to regenerate): $targetPath"
        return $targetPath
    }
    $tmpPath = "$targetPath.tmp.mp4"
    if (Test-Path $tmpPath) { Remove-Item -Force $tmpPath }

    Write-Host "[GEN] Generating $Name ..."
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $ffmpegCmd.Source @($FfmpegArgs + @($tmpPath))
    $exitCode = $LASTEXITCODE
    $sw.Stop()
    if ($exitCode -ne 0) {
        if (Test-Path $tmpPath) { Remove-Item -Force $tmpPath }
        throw "ffmpeg failed for $Name with exit code $exitCode"
    }
    Move-Item -Force $tmpPath $targetPath
    $sizeMb = [Math]::Round((Get-Item $targetPath).Length / 1MB, 2)
    Write-Host "[OK]  Generated $Name ($sizeMb MB) in $([Math]::Round($sw.Elapsed.TotalSeconds, 1)) s"
    return $targetPath
}

function Verify-Fixture {
    param(
        [string]$Path,
        [bool]$ExpectVfr,
        [bool]$ExpectBFrames
    )
    $name = [System.IO.Path]::GetFileName($Path)
    Write-Host "[CHK] Probing $name ..."

    $streamJson = & $ffprobeCmd.Source -v error -select_streams v:0 `
        -show_entries "stream=width,height,codec_name,r_frame_rate,avg_frame_rate,nb_frames,duration,time_base" `
        -of json $Path | ConvertFrom-Json
    $stream = $streamJson.streams[0]
    if ([int]$stream.width -ne 1920 -or [int]$stream.height -ne 1080) {
        throw "$name resolution mismatch: $($stream.width)x$($stream.height)"
    }
    $nbFrames = [int]$stream.nb_frames

    # Inspect first 300 frames for PTS intervals and picture types.
    $framesJson = & $ffprobeCmd.Source -v error -select_streams v:0 `
        -show_entries "frame=pts_time,pict_type,key_frame" -read_intervals "%+#300" `
        -of json $Path | ConvertFrom-Json

    $ptsList = New-Object System.Collections.Generic.List[double]
    $hasB = $false
    $keyFrames = 0
    foreach ($fr in $framesJson.frames) {
        if ($fr.pict_type -eq 'B') { $hasB = $true }
        if ([int]$fr.key_frame -eq 1) { $keyFrames++ }
        $dbl = 0.0
        if ([double]::TryParse([string]$fr.pts_time, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$dbl)) {
            $ptsList.Add($dbl)
        }
    }

    $distinctIntervals = New-Object System.Collections.Generic.HashSet[double]
    for ($i = 1; $i -lt $ptsList.Count; $i++) {
        $dt = [Math]::Round($ptsList[$i] - $ptsList[$i - 1], 4)
        [void]$distinctIntervals.Add($dt)
    }

    if ($ExpectVfr -and $distinctIntervals.Count -lt 2) {
        throw "$name expected VFR (>=2 distinct intervals), found $($distinctIntervals.Count)"
    }
    if (-not $ExpectVfr -and $distinctIntervals.Count -ne 1) {
        throw "$name expected CFR (1 distinct interval), found $($distinctIntervals.Count)"
    }
    if ($ExpectBFrames -and (-not $hasB)) {
        throw "$name expected B-frames, none found in first 300 frames"
    }
    if (-not $ExpectBFrames -and $hasB) {
        throw "$name expected no B-frames, B-frames found"
    }

    # Stream raw 704x80 grayscale barcode strip for all frames and verify every decoded frame i == barcode i.
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ffmpegCmd.Source
    $psi.Arguments = "-v error -i `"$Path`" -vf `"crop=704:80:0:0`" -fps_mode passthrough -pix_fmt gray -f rawvideo pipe:1"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $proc = [System.Diagnostics.Process]::Start($psi)
    $stdout = $proc.StandardOutput.BaseStream
    $frameBytes = 704 * 80
    $buf = New-Object byte[] $frameBytes
    $frameIndex = 0
    $mismatches = 0

    while ($true) {
        $readTotal = 0
        while ($readTotal -lt $frameBytes) {
            $r = $stdout.Read($buf, $readTotal, $frameBytes - $readTotal)
            if ($r -eq 0) { break }
            $readTotal += $r
        }
        if ($readTotal -eq 0) { break }
        if ($readTotal -lt $frameBytes) {
            throw "$name truncated raw frame at index $frameIndex ($readTotal bytes)"
        }

        # Check left/right white calibration anchors at y=40, x=16 and x=684.
        $leftAnchor = $buf[40 * 704 + 16]
        $rightAnchor = $buf[40 * 704 + 684]
        if ($leftAnchor -lt 128 -or $rightAnchor -lt 128) {
            $mismatches++
            if ($mismatches -le 5) {
                Write-Warning "$name frame $frameIndex anchor failure (L=$leftAnchor, R=$rightAnchor)"
            }
        }

        $decoded = 0
        for ($b = 0; $b -lt 16; $b++) {
            $cx = 32 + $b * 40 + 16
            # Average a 4x4 block around (cx, 40) for noise resistance.
            $sum = 0
            for ($dy = 38; $dy -lt 42; $dy++) {
                $rowOff = $dy * 704
                for ($dx = $cx - 2; $dx -lt $cx + 2; $dx++) {
                    $sum += $buf[$rowOff + $dx]
                }
            }
            if (($sum / 16.0) -gt 128.0) {
                $decoded = $decoded -bor (1 -shl $b)
            }
        }
        if ($decoded -ne $frameIndex) {
            $mismatches++
            if ($mismatches -le 5) {
                Write-Warning "$name frame $frameIndex barcode mismatch: decoded=$decoded"
            }
        }
        $frameIndex++
    }

    $stderr = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    if ($proc.ExitCode -ne 0) {
        throw "ffmpeg decode verify failed on $name`: $stderr"
    }
    if ($frameIndex -ne $nbFrames) {
        throw "$name decoded frame count ($frameIndex) != ffprobe nb_frames ($nbFrames)"
    }
    if ($mismatches -gt 0) {
        throw "$name had $mismatches barcode mismatches out of $frameIndex frames"
    }

    Write-Host ("[PASS] {0}: {1}x{2}, frames={3}, dur={4}s, avg_fps={5}, intervals={6}, BFrames={7}, barcode=100% ({3}/{3})" -f `
        $name, $stream.width, $stream.height, $frameIndex, $stream.duration, $stream.avg_frame_rate, $distinctIntervals.Count, $hasB)
}

$vfCfr = Build-BarcodeFilterChain
$vfVfr = Build-BarcodeFilterChain -PrefixFilter "select='not(eq(mod(n,3),1))*not(eq(mod(n,7),2))'"

$cfrLongGop = Invoke-FfmpegGenerate -Name "cfr-long-gop.mp4" -FfmpegArgs @(
    "-hide_banner", "-loglevel", "error", "-y",
    "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=$DurationSeconds",
    "-vf", $vfCfr,
    "-r", "25",
    "-c:v", "libx264", "-preset", "ultrafast", "-crf", "25", "-pix_fmt", "yuv420p",
    "-g", "250", "-bf", "0", "-x264-params", "scenecut=0",
    "-movflags", "+faststart"
)

$cfrBframes = Invoke-FfmpegGenerate -Name "cfr-bframes.mp4" -FfmpegArgs @(
    "-hide_banner", "-loglevel", "error", "-y",
    "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=$DurationSeconds",
    "-vf", $vfCfr,
    "-r", "25",
    "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
    "-g", "50", "-bf", "3", "-x264-params", "scenecut=0:bframes=3",
    "-movflags", "+faststart"
)

$vfr = Invoke-FfmpegGenerate -Name "vfr.mp4" -FfmpegArgs @(
    "-hide_banner", "-loglevel", "error", "-y",
    "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=50:duration=$DurationSeconds",
    "-vf", $vfVfr,
    "-fps_mode", "vfr",
    "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
    "-g", "50", "-bf", "2", "-x264-params", "scenecut=0:bframes=2",
    "-movflags", "+faststart"
)

if (-not $SkipVerify) {
    Verify-Fixture -Path $cfrLongGop -ExpectVfr $false -ExpectBFrames $false
    Verify-Fixture -Path $cfrBframes -ExpectVfr $false -ExpectBFrames $true
    Verify-Fixture -Path $vfr -ExpectVfr $true -ExpectBFrames $true
}

Write-Host "All frame fixtures ready in: $resolvedOutDir"
