param(
    [string]$OutDir = "",
    [int]$DurationSeconds = 600,
    [switch]$Force,
    [switch]$SkipVerify,
    # Only generate/verify these fixture file names (default: all).
    [string[]]$Only = @()
)

$ErrorActionPreference = "Stop"

# powershell -File passes "a,b" as one string; accept both forms.
$Only = @($Only | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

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
        [bool]$ExpectBFrames,
        [int]$ExpectWidth = 1920,
        [int]$ExpectHeight = 1080,
        # Filter that turns one decoded frame into the 704x80 barcode strip in 1080p coordinates.
        [string]$StripFilter = "crop=704:80:0:0",
        # Barcode value expected on decoded frame 0 (non-zero when an edit list hides leading frames).
        [int]$BarcodeOffset = 0,
        [switch]$ExpectEditList
    )
    $name = [System.IO.Path]::GetFileName($Path)
    Write-Host "[CHK] Probing $name ..."

    $streamJson = & $ffprobeCmd.Source -v error -select_streams v:0 `
        -show_entries "stream=width,height,codec_name,r_frame_rate,avg_frame_rate,nb_frames,duration,time_base" `
        -of json $Path | ConvertFrom-Json
    $stream = $streamJson.streams[0]
    if ([int]$stream.width -ne $ExpectWidth -or [int]$stream.height -ne $ExpectHeight) {
        throw "$name resolution mismatch: $($stream.width)x$($stream.height), expected ${ExpectWidth}x${ExpectHeight}"
    }

    # Packets the demuxer flags as discard (D) lie outside the MP4 edit list and are never shown.
    $packetFlags = & $ffprobeCmd.Source -v error -select_streams v:0 -show_entries "packet=flags" -of "compact=p=0:nk=1" $Path
    $discarded = @($packetFlags | Where-Object { $_ -match 'D' }).Count
    if ($ExpectEditList -and $discarded -lt 1) {
        throw "$name expected packets outside the edit list (discard flag), found none"
    }
    if (-not $ExpectEditList -and $discarded -ne 0) {
        throw "$name has $discarded discarded packets but no edit list was expected"
    }
    $nbFrames = [int]$stream.nb_frames - $discarded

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
    # The probe stops after 300 packets; with B-frames (and open GOPs) the last few decoded frames can be missing,
    # so the tail of the list is not used for the interval check.
    $usable = [Math]::Max(2, $ptsList.Count - 10)
    for ($i = 1; $i -lt $usable; $i++) {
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
    $psi.Arguments = "-v error -i `"$Path`" -vf `"$StripFilter`" -fps_mode passthrough -pix_fmt gray -f rawvideo pipe:1"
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
        if ($decoded -ne ($frameIndex + $BarcodeOffset)) {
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

function Test-Wanted {
    param([string]$Name)
    return ($Only.Count -eq 0) -or ($Only -contains $Name)
}

$generated = New-Object System.Collections.Generic.List[object]

if (Test-Wanted "cfr-long-gop.mp4") {
    $p = Invoke-FfmpegGenerate -Name "cfr-long-gop.mp4" -FfmpegArgs @(
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=$DurationSeconds",
        "-vf", $vfCfr,
        "-r", "25",
        "-c:v", "libx264", "-preset", "ultrafast", "-crf", "25", "-pix_fmt", "yuv420p",
        "-g", "250", "-bf", "0", "-x264-params", "scenecut=0",
        "-movflags", "+faststart"
    )
    $generated.Add(@{ Path = $p; Vfr = $false; BFrames = $false })
}

if (Test-Wanted "cfr-bframes.mp4") {
    $p = Invoke-FfmpegGenerate -Name "cfr-bframes.mp4" -FfmpegArgs @(
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=$DurationSeconds",
        "-vf", $vfCfr,
        "-r", "25",
        "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
        "-g", "50", "-bf", "3", "-x264-params", "scenecut=0:bframes=3",
        "-movflags", "+faststart"
    )
    $generated.Add(@{ Path = $p; Vfr = $false; BFrames = $true })
}

if (Test-Wanted "vfr.mp4") {
    $p = Invoke-FfmpegGenerate -Name "vfr.mp4" -FfmpegArgs @(
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=50:duration=$DurationSeconds",
        "-vf", $vfVfr,
        "-fps_mode", "vfr",
        "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
        "-g", "50", "-bf", "2", "-x264-params", "scenecut=0:bframes=2",
        "-movflags", "+faststart"
    )
    $generated.Add(@{ Path = $p; Vfr = $true; BFrames = $true })
}

# edit-list.mp4: a 60 s CFR B-frame barcode clip (GOP 50) cut with stream copy at 4.48 s (frame 112, inside the
# GOP that starts at frame 100). The MP4 muxer keeps packets 100..111 so frame 112 can be decoded and writes an
# edit list that hides them; the demuxer flags those packets as discard. Decoded frame 0 therefore shows barcode
# 112 ($EditListBarcodeOffset). Tests in tests/Sptb.Media.Tests rely on this offset.
$EditListBarcodeOffset = 112
if (Test-Wanted "edit-list.mp4") {
    $editTarget = Join-Path $resolvedOutDir "edit-list.mp4"
    if ((Test-Path $editTarget) -and (-not $Force)) {
        Write-Host "[SKIP] Already exists (use -Force to regenerate): $editTarget"
    } else {
        $editSource = Invoke-FfmpegGenerate -Name "edit-list-source.tmp.mp4" -FfmpegArgs @(
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=60",
            "-vf", $vfCfr,
            "-r", "25",
            "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
            "-g", "50", "-bf", "3", "-x264-params", "scenecut=0:bframes=3"
        )
        $cutSeconds = ($EditListBarcodeOffset / 25.0).ToString([Globalization.CultureInfo]::InvariantCulture)
        Invoke-FfmpegGenerate -Name "edit-list.mp4" -FfmpegArgs @(
            "-hide_banner", "-loglevel", "error", "-y",
            "-ss", $cutSeconds, "-i", $editSource,
            "-c", "copy", "-movflags", "+faststart"
        ) | Out-Null
        Remove-Item -Force $editSource
    }
    $generated.Add(@{ Path = $editTarget; Vfr = $false; BFrames = $true; EditList = $true; Offset = $EditListBarcodeOffset })
}

# cfr-4k-60s.mp4: 3840x2160, 25 fps, 60 s (1,500 frames). The barcode is drawn in 1080p space and scaled up 2x
# with nearest-neighbour so the same decoder (scale = min(w/1920, h/1080)) reads it.
if (Test-Wanted "cfr-4k-60s.mp4") {
    $p = Invoke-FfmpegGenerate -Name "cfr-4k-60s.mp4" -FfmpegArgs @(
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=60",
        "-vf", "$vfCfr,scale=3840:2160:flags=neighbor",
        "-r", "25",
        "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
        "-g", "50", "-bf", "2", "-x264-params", "scenecut=0:bframes=2",
        "-movflags", "+faststart"
    )
    $generated.Add(@{ Path = $p; Vfr = $false; BFrames = $true; Width = 3840; Height = 2160; Strip = "crop=1408:160:0:0,scale=704:80:flags=area" })
}

# open-gop.mp4: 60 s CFR 1080p with x264 open GOPs (GOP 50, 3 B-frames). Leading B-frames after each recovery
# I-frame reference the previous GOP, so a decoder started at that I-frame must not show them.
if (Test-Wanted "open-gop.mp4") {
    $p = Invoke-FfmpegGenerate -Name "open-gop.mp4" -FfmpegArgs @(
        "-hide_banner", "-loglevel", "error", "-y",
        "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=60",
        "-vf", $vfCfr,
        "-r", "25",
        "-c:v", "libx264", "-preset", "superfast", "-crf", "25", "-pix_fmt", "yuv420p",
        "-g", "50", "-bf", "3", "-x264-params", "scenecut=0:bframes=3:b_adapt=0:open_gop=1",
        "-movflags", "+faststart"
    )
    $generated.Add(@{ Path = $p; Vfr = $false; BFrames = $true })
}

# rotated.mp4: 2 s, 640x360, stream-copied with a 90 degree display matrix. The player must refuse it
# (IVideoPlayer v1.1: rotated video is not supported). Checked here with ffprobe only (no barcode).
if (Test-Wanted "rotated.mp4") {
    $rotTarget = Join-Path $resolvedOutDir "rotated.mp4"
    if ((Test-Path $rotTarget) -and (-not $Force)) {
        Write-Host "[SKIP] Already exists (use -Force to regenerate): $rotTarget"
    } else {
        $rotSource = Invoke-FfmpegGenerate -Name "rotated-source.tmp.mp4" -FfmpegArgs @(
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=2",
            "-c:v", "libx264", "-preset", "superfast", "-pix_fmt", "yuv420p"
        )
        Invoke-FfmpegGenerate -Name "rotated.mp4" -FfmpegArgs @(
            "-hide_banner", "-loglevel", "error", "-y",
            "-display_rotation:v:0", "90", "-i", $rotSource,
            "-c", "copy"
        ) | Out-Null
        Remove-Item -Force $rotSource
    }
    if (-not $SkipVerify) {
        $rotation = & $ffprobeCmd.Source -v error -select_streams v:0 -show_entries "stream_side_data=rotation" -of "default=nw=1:nk=1" $rotTarget
        if (-not ($rotation -match '90')) {
            throw "rotated.mp4 has no 90 degree display matrix (ffprobe said: $rotation)"
        }
        Write-Host "[PASS] rotated.mp4: display rotation $rotation"
    }
}

if (-not $SkipVerify) {
    foreach ($g in $generated) {
        $verifyArgs = @{ Path = $g.Path; ExpectVfr = $g.Vfr; ExpectBFrames = $g.BFrames }
        if ($g.ContainsKey("Width")) { $verifyArgs.ExpectWidth = $g.Width; $verifyArgs.ExpectHeight = $g.Height }
        if ($g.ContainsKey("Strip")) { $verifyArgs.StripFilter = $g.Strip }
        if ($g.ContainsKey("Offset")) { $verifyArgs.BarcodeOffset = $g.Offset }
        if ($g.ContainsKey("EditList")) { $verifyArgs.ExpectEditList = $true }
        Verify-Fixture @verifyArgs
    }
}

Write-Host "All frame fixtures ready in: $resolvedOutDir"
