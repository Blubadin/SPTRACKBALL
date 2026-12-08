# Handoffs — lane core (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-08 — T15-UI — dev-t15ui (gemini-4-hydrogen-high)

## ทำแล้ว
- **ตัวสร้างค่าตั้งและแมตช์ (`src/Sptb.Desktop/Review/ReviewTracksConfigFactory.cs`):**
  - รวม `CvConfigBuilder` (T15-UIa) กับ `MatchCvMapping` (T07): ส่งสีเสื้อทีมเหย้า/เยือน + ผู้รักษาประตูจากแมตช์ที่ตั้งค่าแล้วไปที่ `team.references.a`/`b` (`team.enabled = true`) และขนาดสนาม + สถานะ `assumed`/`confirmed` ไปที่ `camera.pitch` พร้อมคืน `CvTeamMapping` (`TeamA`, `TeamB`) สำหรับการนำเข้า
  - กรณีไม่มีแมตช์หรือมีเฉพาะ placeholder ของ TagPage (`__sptb_default_match__`) จะตั้ง `team.enabled = false` / `references = null` และค่าที่ไม่ได้ตั้งเป็นค่าเริ่มต้นตามสัญญา `cv-io-v1 §2`
  - วิดีโอ VFR ถูกปฏิเสธด้วย `CV-VFR-NOT-SUPPORTED` ทั้งใน UI ก่อนรันและใน `CvConfigBuilder`
- **ตัวรัน CV และหน้า Review Tracks (`src/Sptb.Desktop/Review/CvRunService.cs`, `src/Sptb.Desktop/Pages/ReviewTracksViewModel.cs`, `ReviewTracksPage.xaml*`):**
  - เลือกวิดีโอที่ผูกกับโปรเจกต์ (`Review.VideoSelect`), อุปกรณ์ (`DirectML (GPU)` / `CPU`), ช่วงเฟรม (`ทั้งวิดีโอ` / `ช่วงที่เลือก`), ปุ่ม `รัน CV` / `ทำต่อ` / `ยกเลิก` / `เปิดในตัวเล่น` / `เปิดไฟล์ log`
  - แสดงความคืบหน้าแยกตาม stage (`verifying` / `hash` / `index` / `detect` / `track` / `team` / `write` / `importing`), แถบสถานะ, เปอร์เซ็นต์/FPS และ ETA (แสดง `"ไม่ทราบ"` / `"Unknown"` เมื่อไม่ทราบค่า)
  - ยกเลิกขณะรัน → ส่ง `cancel` ทาง stdin → นำเข้าผลบางส่วน (`CvRunStatus.Cancelled`) → กด `ทำต่อ` (`--resume`) ด้วย layout/config/device เดิมจนจบ `Completed`
  - สถานะ `stalled`, `failed` (`decode_error`, `usage`, ฯลฯ), `cancel_timeout`, `crashed`, `protocol error` (`provider_fallback`, invalid stdout lines) และ `ST-*` (`ST-CV-COVERAGE`, `ST-CV-VIDEO-MISMATCH`, `ST-CV-FRAMECOUNT`, `ST-CV-MANIFEST`, `ST-CV-CONTRACT`, `ST-CV-STATUS`, `ST-CV-PART`, `ST-VIDEO-NOT-BOUND`) แสดงข้อความ TH+EN พร้อมปุ่มเปิดไฟล์ `stderr.log`
  - รันไม่บล็อก UI (สามารถสลับไปแท็กบนหน้า Tag ระหว่างที่ CV รันได้), จำกัดสูงสุด 1 งานต่อครั้ง, และ `MainWindow.OnClosing` ถามยืนยันก่อนปิดเมื่อ CV กำลังทำงาน พร้อมยกเลิก/ปิด Job Object (`StopForShutdownAsync` + `Dispose`) จนไม่เหลือโปรเซส `python.exe`
  - รองรับ env `SPTB_CV_PYTHONPATH` (ส่งต่อเป็น `PYTHONPATH` เฉพาะใน `CvHostRunService` สำหรับรันจาก source checkout โดยไม่แก้ `CvRun`)
- **กรอบแทร็กทับวิดีโอ (`src/Sptb.Desktop/Review/TrackOverlayCache.cs`, `src/Sptb.Desktop/Video/{OverlayBox,VideoViewModel,VideoSurface.xaml}.cs`, `Tokens.*.xaml`):**
  - อ่าน `Track` + `TrackPoint` + `CvRun` จาก `ProjectStore` นอก UI thread (`Task.Run`) พร้อมแคชตามช่วงเฟรมแบบ LRU (`WindowSize=250`, `MaxCachedWindows=8`) และ invalidate เมื่อนำเข้า CV ใหม่
  - วาดกรอบ + เลขแทร็ก (`#<CvTrackId>`) เฉพาะเฟรมของ `VideoSurface.PresentedFrame` (ห้ามใช้ `CurrentFrame`) แยกสีตามทีม CV (`Overlay.TeamA`, `Overlay.TeamB`, และสีเทา `Overlay.Unknown` เมื่อไม่ทราบทีม/กรรมการ) เปิด-ปิดได้ (`Review.OverlayToggle`)
- **ทรัพยากรและ AutomationId:**
  - เพิ่มข้อความ TH+EN ครบใน `Strings.cs` / `Strings.resx` / `Strings.th.resx` และลงทะเบียน `AutomationIds` (Area `Review`) ทุก control
  - ลบ `VideoPage.xaml*` และ `VideoPageViewModel` ที่หมดหน้าที่หลังแทนที่ด้วย `ReviewTracksPage` (และปิด `DataContext = null` ใน `MainWindow.Closed` เพื่อคืน command binding ทันทีหลังปิดหน้าต่าง)
  - ไม่ได้แก้ `src/Sptb.CvHost/**`, `cv/**`, `src/Sptb.Storage/**`, `TagPage*`, `ImportPage*`, `MatchSetup*` หรือ `C:\dev\SportScout` (เพิ่มเฉพาะ scenario `cancel_resume` ใน `tests/Sptb.CvHost.Tests/FakeCv/sptb_cv/__main__.py`)

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Desktop/`: `MainWindow.xaml`, `MainWindow.xaml.cs`, `Sptb.Desktop.csproj` (`InternalsVisibleTo` สำหรับ tests), `Pages/PageViewModels.cs`, `Pages/ReviewTracksPage.xaml`, `Pages/ReviewTracksPage.xaml.cs`, `Pages/ReviewTracksViewModel.cs`, ลบ `Pages/VideoPage.xaml*`, `Project/ProjectViewModel.cs`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `Review/{CvRunService.cs,ReviewTracksConfigFactory.cs,TrackOverlayCache.cs}`, `Shell/{AutomationIds.cs,ShellViewModel.cs}`, `Theming/Tokens.{Dark,Light}.xaml`, `Video/{OverlayBox.cs,VideoSurface.xaml.cs,VideoViewModel.cs}`
- `tests/Sptb.Desktop.Tests/`: `ReviewTracksConfigAndCacheTests.cs`, `ReviewTracksViewModelTests.cs`, `ShellTests.cs`, `ThemeTests.cs`
- `tests/Sptb.CvHost.Tests/`: `FakeCv/sptb_cv/__main__.py`
- `docs/plan/handoffs/core.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เขียน `ReviewTracksConfigAndCacheTests` + `ReviewTracksViewModelTests` แล้ว build `Sptb.Desktop.Tests` ก่อนเขียน `ReviewTracksViewModel` | เครื่องบลู | FAIL (compile error: ไม่มี `ReviewTracksViewModel` ฯลฯ) ก่อนเขียนโค้ด |
| `dotnet restore SPTRACKBALL.slnx --locked-mode` | เครื่องบลู | PASS (exit 0) |
| `powershell -NoProfile -File scripts/verify.ps1` | เครื่องบลู | **VERIFY PASSED** (Debug+Release 0 warn/err; Foundation 3/3, Input 101/101, CvHost 70/70 +5 skipped, Storage 164/164, Desktop 247/247, Media 101/101 +2 skipped; log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-170811.log`) |
| `SPTB_CVHOST_REAL_TESTS=1` `ConfigBuilderRealPythonTests` (Release) | เครื่องบลู | **PASS** 3/3 (ตรวจสอบกับ `sptb_cv.cvio.config.parse_config` จริง) |
| Live UIA + Real CV CPU (`C:\SPTRACKBALL\data\reports\T15-UI\t15ui-capture.ps1` บน Release `SPTRACKBALL.exe`, `t13-crop-132877-60f.mp4` + `vfr.mp4`) | เครื่องบลู | **T15-UI UIA RUN PASSED** (รัน CPU จริงนำเข้า 28 tracks / 1015 points เฟรม 0..59 → เฟรม 30 แสดง `17 track boxes` ตรงกับ SQLite `track_points` = 17, สลับ TH/EN + toggle off, VFR ปิดปุ่ม Run + แสดง `CV-VFR-NOT-SUPPORTED`, ปิดโปรแกรมระหว่างรันและยืนยัน → `python.exe` PID 19752 หายหมดไม่ค้าง; log + PNGs ที่ `C:\SPTRACKBALL\data\reports\T15-UI\`) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | ทำแล้ว | `scripts/verify.ps1` = VERIFY PASSED (`sptb-verify-20261208-170811.log`) |
| 2 | ทำแล้ว | `ReviewTracksConfigAndCacheTests` (MatchCvMapping + contract defaults + VFR refusal) + `ReviewTracksViewModelTests.Custom_frame_range_and_match_kits_flow_into_cv_config_and_invalid_range_is_refused` + `ConfigBuilderRealPythonTests` 3/3 PASS |
| 3 | ทำแล้ว | `ReviewTracksViewModelTests` ผ่านครบด้วย T15 fake script (`cancel_resume`, `failed`, `stall`, `bad_lines`, `hang_child`) + `PresentedFrame` vs `CurrentFrame` + team colours A/B/grey |
| 4 | ทำแล้ว | `C:\SPTRACKBALL\data\reports\T15-UI\uia-run.log`: `T15-UI UIA RUN PASSED` (`28 tracks / 1015 points`, frame 30 UI `17` == SQLite `17`) + screenshots ที่ `C:\SPTRACKBALL\data\reports\T15-UI\` |
| 5 | ทำแล้ว | `ReviewTracksViewModelTests.Closing_window_while_cv_runs_prompts_confirmation_and_stops_python` + live UIA (`python.exe PID=19752` หายหลังปิดแอป) |
| 6 | ทำแล้ว | `ReviewTracksViewModelTests.Vfr_video_disables_run_with_th_en_explanation` + live UIA (`vfr.mp4`: `Review.Run` disabled + `CV-VFR-NOT-SUPPORTED`) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## หมายเหตุถึง Claude / ผู้รีวิว
- ตรวจพบพฤติกรรมเดิมของ `Sptb.Storage` (`ProjectStore.CvImport.cs:185`, ไม่ได้แก้ในแคปซูลนี้เพราะ Storage นอกขอบเขต): หากผู้ใช้เลือกช่วงเฟรมย่อย (`IsCustomRange = true`) แล้ว CV รันจนจบ `completed` ของช่วงนั้น Storage จะปฏิเสธการนำเข้าด้วย `ST-CV-COVERAGE` (ข้อความ TH+EN และปุ่มเปิด log ทำงานถูกต้องแล้ว)
- หมายเหตุเรื่องภาพหน้าจอ UIA: `t15ui-*.png` ใน `C:\SPTRACKBALL\data\reports\T15-UI\` อาจแสดงเฟรม DWM ขาวหาก Windows session ถูกล็อกระหว่างจับภาพ แต่ตัวเลขและการตรวจ UIA + SQLite + `RenderTargetBitmap` ใน test (`VideoSurfaceTests`) ผ่านครบถ้วน

## งานถัดไปที่ทำได้
1. `@reviewer-core` รีวิว R1 สำหรับสาขา `task/t15ui-review-tracks`
2. Merge เข้า `main` และเปิด T18 (แก้ไข ID/ทีมแทร็กด้วยมือ + เส้นบอล)

---

# Handoff — 2026-12-03 — T15-UIa (แก้ตามรีวิว) — Claude Sonnet 5.5

## แก้แล้ว (commit ใหม่ต่อจาก 2072043)
- **สีเสื้อต้องเปิดตรวจทีม:** `References` ตั้งไว้แต่ `Enabled` ไม่ใช่ true → `CV-BAD-CONFIG`; เพิ่ม `CvTeamOptions.WithKits(a, b, referee)` ตั้งคู่กัน (เทสต์ 1 ตัวครอบทั้งสองอย่าง + กรณี Enabled อย่างเดียวไม่มีสียังใช้ได้) ส่วนโค้ดแก้ก่อนเขียนเทสต์ จึงไม่ได้เห็นเทสต์ข้อนี้ล้มก่อนแก้
- **เทสต์ Python จริงเพิ่ม:** `camera.orientation`, `camera.params` (`min_inliers`, `ok_residual_px` ซึ่งเป็นฟิลด์จริงของ `CameraParams` ใน `cv/src/sptb_cv/camera/tracker.py`), `team.references.b = null`, `referee = null` (CV อ่านเป็นลิสต์ว่าง), `detector.batch` เป็น true และ false
- **หมายเหตุ:** `min_inliers` ในเทสต์เดิมเป็นฟิลด์จริงอยู่แล้ว (ไม่ใช่ชื่อปลอม) แต่เปลี่ยนเทสต์ `Every_option` เป็น `ok_residual_px` ตามที่ขอ
- **เทสต์ขั้นต่ำ:** `lost_buffer` (-1 ล้ม, 0 ผ่าน), `min_consec` (0/1), `detect_stride` (0/1), `Tiles.Grid(0,3)` และ `Grid(2,0)` (ล้ม; `Grid(1,3)`/`Grid(2,1)` ผ่าน), `Batch.Of(0)`/`Of(1)`, `checkpoint_every` (0/1)
- แก้ตารางทดสอบด้านล่างเป็น Release

## ทดสอบ (รอบแก้)
- CvHost Release: 70 ผ่าน, 5 SKIPPED (opt-in)
- opt-in Python จริง (`SPTB_CVHOST_REAL_TESTS=1`, Release): ConfigBuilder 15/15 รวมเทสต์ Python จริง 3 ตัว
- verify.ps1 (ถือ lock): VERIFY PASSED — Foundation 3/3, Desktop 165/165, CvHost 70 + 5 SKIPPED, Storage 60/60, Media 97 + 2 SKIPPED; log `%TEMP%\sptb-verify-20261203-222313.log`

---

# Handoff — 2026-12-03 — T15-UIa — Claude Sonnet 5.5

## ทำแล้ว
- **`CvConfigBuilder`** (`src/Sptb.CvHost`): `Build(VerifiedVideo, CvConfigOptions?)` ให้ข้อความ `config.json` ตาม cv-io-v1 §2 + camera §10/§10.1; `BuildRequest(video, videoPath, layout, options, device, resume, extraEnvironment)` ให้ `CvRunRequest` ที่ `ConfigJson` เป็นข้อความเดียวกัน ส่งต่อ `CvRunner.Start/RunAsync` ได้เลย (ไม่ได้แก้ `CvRunner`/`CvRun`; `CvRun` เขียนไฟล์เองเป็น UTF-8 ไม่มี BOM) · `Build`/`BuildRequest` ไม่เขียนไฟล์
- **ชนิดตัวเลือก** (`CvConfigOptions.cs`): `CvConfigOptions { Detector, Tracker, PitchPolygon, Team, Frames, CheckpointEvery, Camera }` + `CvRgb`, `CvPoint`, `CvTeamKit`, `CvTeamReferences {A,B,Referee}`, `CvTeamOptions {Enabled,References}`, `CvFrameRange(Start, End)` (inclusive ทั้งสองฝั่ง), `CvTiles.Auto/Grid`, `CvBatch.Auto/On/Off/Of(n)`, enum ของ strategy/tracker/camera ค่าที่ไม่ตั้ง (null) = ค่าตามสัญญา
- **ค่าเริ่มต้นที่เขียนจริง** (ทุกค่ามาจากตัวอย่างใน §2/§10): detector `yolox-m`/`tiled`/`"auto"`/0.1/`"auto"`/1 · tracker `bytetrack`/0.75/0.35/60/2 · `pitch_polygon` null · `team {enabled:false, references:null}` · `frames {0, null}` · `checkpoint_every` 500 · camera `static`, `anchors` null, `far_goal` G2, `tracking` pitch, `pitch` 105×68 `assumed` · **ค่าที่สัญญาไม่ได้กำหนดเริ่มต้น** (`camera.orientation`, `camera.pitch_box_m`, `camera.params`) **ไม่เขียนจนกว่าจะตั้ง** · ค่าที่ไม่รู้ (polygon, สี, goalkeeper, referee, end) เป็น null ไม่ใช่ 0
- **สีเสื้อ** ไปที่ `team.references.a/b.{kit,goalkeeper}` และ `referee` (ไม่ตั้ง = null) · `Team.Enabled` ไม่ถูกเปิดให้เอง (ค่าเริ่มต้น false ตามสัญญา) ผู้เรียกต้องตั้ง `Enabled = true` คู่กับสี มิฉะนั้น CV จะไม่สนสี
- **VFR:** `VerifiedVideo.IsConstantFrameRate == false` → `CvHostException` รหัสใหม่ `CV-VFR-NOT-SUPPORTED` (`CvHostErrorCodes.VfrNotSupported`) ก่อนสร้างอะไรเลย (เทสต์ยืนยันว่าไม่มีไฟล์/โฟลเดอร์ run เกิดขึ้น) มีข้อความไทย+อังกฤษใน `CvHostErrorText`
- **รหัสใหม่ `CV-BAD-CONFIG`** (`BadConfig`) + ข้อความไทย/อังกฤษ: ตัวเลขไม่ finite, ช่วงเฟรมอยู่นอกวิดีโอ (`start` 0..last, `end` start..last; last = IndexFrameCount−1), polygon < 3 จุด, path ของ camera ไม่ใช่แบบเต็ม, ค่าต่ำกว่าขั้นต่ำที่ค่านั้นยังมีความหมาย (checkpoint_every/detect_stride/min_consec/ tiles/batch ≥ 1, lost_buffer ≥ 0)
- **ข้อความเหมือนเดิมทุก culture** (เทสต์ de-DE/th-TH)

## ข้อจำกัดที่ตั้งใจไว้
- ช่วงค่าอื่นของ Python (เช่น `min_score` 0..1, `detect_stride` ≤ 30, `low_conf ≤ op_threshold`, `botsort_cmc` ต้องใช้ tracker `botsort`, ชื่อโมเดลต้องอยู่ใน registry) **ไม่ตรวจซ้ำในฝั่ง C#** เพราะสัญญาไม่ได้กำหนด ปล่อยให้ CV ตอบ `usage`/exit 64 (UI ควรแสดงข้อความ `usage` ที่มีอยู่)
- `camera.params` รับเฉพาะตัวเลข (Python รับ boolean ด้วย ถ้าต้องการให้เพิ่มทีหลัง)
- **Resume:** ต้องส่ง options และ device ชุดเดิม (CV ปฏิเสธ `resume_mismatch`); ผู้เรียก (T15-UI) ต้องเก็บ options ของรอบแรกไว้ หรืออ่านจาก `config.json` ในโฟลเดอร์ run
- `TestVerified.Create` (tests) ได้พารามิเตอร์ `isConstantFrameRate` (ค่าเริ่มต้น true)

## ไฟล์ที่เปลี่ยน
`src/Sptb.CvHost/{CvConfigBuilder,CvConfigOptions,CvHostErrors}.cs`, `tests/Sptb.CvHost.Tests/{ConfigBuilderTests,ConfigBuilderRealPythonTests,ParserAndLocatorTests,TestSupport}.cs`, `docs/plan/handoffs/core.md` (ไม่แตะ `cv/**`, `src/Sptb.Desktop`, ไม่มี NuGet ใหม่)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เขียน `ConfigBuilderTests` ก่อน แล้ว build โปรเจกต์เทสต์ | เครื่องบลู | ล้ม (compile error: ไม่มี `CvConfigBuilder`, `CvBatch`, ฯลฯ) ก่อนเขียนโค้ด |
| `dotnet test tests/Sptb.CvHost.Tests` (Release) เฉพาะ ConfigBuilder + ParserAndLocator | เครื่องบลู | PASS 10, SKIPPED 2 (opt-in) |
| `SPTB_CVHOST_REAL_TESTS=1` เทสต์ `ConfigBuilderRealPythonTests` 2 ตัว กับ `C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe` + `PYTHONPATH=C:\SPTRACKBALL\cv\src` (โหลดด้วย `sptb_cv.cvio.config.parse_config` จริง ไม่รัน CV) | เครื่องบลู | PASS 2/2 (config ค่าเริ่มต้นถูกอ่านเป็นค่าเริ่มต้นของ CV ตรงทุกช่อง ยกเว้น `pitch_box_m`/`params` ที่ไม่เขียน; config ตั้งครบทุกช่องถูกอ่านเป็นค่าเดียวกัน) |
| `powershell -NoProfile -File scripts/verify.ps1` (ถือ lock `.verify-lock`, ปล่อยแล้ว) | เครื่องบลู | VERIFY PASSED: Foundation 3/3, Desktop 165/165, CvHost 68 ผ่าน + 4 SKIPPED (opt-in CV จริง 2 + opt-in Python config 2), Storage 60/60, Media 97 ผ่าน + 2 SKIPPED; log `%TEMP%\sptb-verify-20261203-220039.log` |
| `verify.ps1` รันเทสต์ opt-in ของ Python จริง | – | NOT RUN (ใน verify ไม่ตั้ง `SPTB_CVHOST_REAL_TESTS`; รันแยกข้างบนแล้ว) |
| เทสต์ CV จริงบนคลิป 60 เฟรม (`RealCvTests`) | – | NOT RUN (นอกขอบเขตแคปซูลนี้ ไม่ได้ผูก builder เข้ากับมัน) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | ทำแล้ว | verify.ps1 = VERIFY PASSED (ตารางข้างบน) |
| 2 | ทำแล้ว | เทสต์ builder 10 ตัวผ่าน (ครบทุกช่อง, ค่าเริ่มต้น, สีใน `team.references`, VFR ถูกปฏิเสธ) + opt-in Python จริง 2/2 ผ่าน |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## งานถัดไปที่ทำได้
1. T15-UI (ส่วน UI) เรียก `CvConfigBuilder.BuildRequest` แล้วแปลง `CvHostException.Code` (`CV-VFR-NOT-SUPPORTED`, `CV-BAD-CONFIG`) เป็นข้อความจาก `CvHostErrorText`

---

# Handoff — 2026-12-03 — T31 (Project flow: สร้าง/เปิด/บันทึกโปรเจกต์ + นำเข้าวิดีโอ) — Claude Sonnet 5.5

## ทำแล้ว
- **Media (`FfmpegVideoPlayer.cs`):** เพิ่ม `Task<VerifiedVideo> CreateVerifiedVideoAsync(IProgress<double>?, CancellationToken)` เรียก `VerifyVideoIdAsync` (hash ไฟล์ทั้งไฟล์; `VideoIdMismatchException` ออกไปตามเดิม) แล้ว `VerifyDecodedFrameCountAsync` แล้วสร้าง `VerifiedVideo` จาก `Info` + `DecodedFrameCount = Known.Of(จำนวนที่ decode จริง)` แถบความคืบหน้าเดียว: 0–0.5 = hash, 0.5–1 = นับเฟรม (ไม่ย้อนกลับ จบที่ 1) ถ้ามีไฟล์อื่นถูกเปิดระหว่างตรวจ → `InvalidOperationException`
- **Desktop (โฟลเดอร์ใหม่ `src/Sptb.Desktop/Project/`):**
  - `RecentProjectsStore` → `%LOCALAPPDATA%\SPTRACKBALL\recent.json` (สูงสุด 10, ซ้ำ = ย้ายขึ้นบน, ไฟล์เสีย = ว่าง, เขียนไฟล์ชั่วคราว + flush + `File.Move(overwrite)` แบบ atomic)
  - `ProjectViewModel`: ใหม่ / เปิด / ปิด / รายการล่าสุด / เพิ่มวิดีโอ / ชี้ไฟล์ที่ย้าย / ยกเลิก ทุกการเรียก `ProjectStore` (Create, Open, GetProjectInfo, GetVideo, BindVideo, Dispose) ทำใน `Task.Run` ไม่แตะ UI thread (มีเทสต์ตรวจ thread ของ Create/Open)
  - **path ใน OneDrive/เครือข่าย:** ใช้ `StorageException` ของ T06 (ตรวจก่อนสร้างไฟล์ใด ๆ) แล้วแสดงข้อความไทย/อังกฤษ (ข้อความใน resx ตรงกับ `StorageErrorText` ทุกตัวอักษร มีเทสต์กันเพี้ยน) พร้อมปุ่ม "สร้างในโฟลเดอร์ที่แนะนำ" (`ProjectFolderAdvisor` เลือกโฟลเดอร์แรกที่ policy บอกว่า Local จาก `Documents\SPTRACKBALL Projects` → `%USERPROFILE%\SPTRACKBALL Projects` → `C:\SPTRACKBALL\projects`)
  - `ST-LOCKED` → ข้อความไทย/อังกฤษ; `ST-MISSING` → ข้อความ + ลบออกจากรายการล่าสุด; `Location.Kind == Unknown` → แสดงคำเตือน (ตามที่ handoff T06 ขอ)
  - **หน้านำเข้า:** ส่วนโปรเจกต์ (`ProjectPanel`) + ปุ่ม "เพิ่มเข้าโปรเจกต์" + คำอธิบายว่าทำไมกดไม่ได้ (ยังไม่เลือกไฟล์ / ยังไม่เปิดโปรเจกต์ / ตัวเล่นทดสอบ / อยู่ในโปรเจกต์แล้ว) แถบความคืบหน้ารวม + ข้อความบอกขั้น ("อ่านไฟล์ทั้งไฟล์เพื่อหารหัสวิดีโอ: n%" → "กำลังนับเฟรมทุกเฟรม: n%") + ปุ่มยกเลิก
  - ตัวตรวจ (`FfmpegVideoVerifier`) ใช้ **ตัวเล่นของมันเอง** (FrameCache 32 MiB) ไม่รบกวนวิดีโอที่แสดงอยู่ และเทียบ id ที่ตรวจเต็มไฟล์กับ id ที่หน้าแสดง ถ้าไม่ตรง = ไม่ผูก
  - **VFR:** ผูกได้ แต่แสดงคำเตือนไทย/อังกฤษ "CV จะไม่รับไฟล์นี้" ทั้งตอนเพิ่มและในรายการ
  - **เปิดโปรเจกต์เดิม:** แสดงรายการวิดีโอ (ขนาด fps จำนวนเฟรม CFR/VFR, path, VideoId เต็ม, พบไฟล์/ไม่พบ) ปุ่ม "เปิด" เปิดในตัวเล่นแล้ว**เทียบ id ของตัวเล่นกับ id ที่ผูกไว้** ไม่ตรง = ไม่แสดงภาพ + ข้อความ; ไฟล์ย้ายที่ → "ชี้ไฟล์…" → ตรวจเต็มไฟล์ → รับเมื่อ VideoId ตรง (และ `BindVideo` ตรวจ index facts ซ้ำ) ไม่ตรง = ปฏิเสธ ไม่บันทึกอะไร
  - แถบสถานะแสดงชื่อโปรเจกต์ (เปลี่ยนตามภาษา); `Status_NoProject` เปลี่ยนจาก "(T06)" เป็น "No project open / ยังไม่ได้เปิดโปรเจกต์"; `Import_Hint` ตัดข้อความ "T06" ออก
  - ข้อความใหม่ 51 คีย์ TH+EN, AutomationId ใหม่ทุก control (area ใหม่ `Project`; id ของแถวสร้างจาก builder `ProjectRecent(i)` / `ProjectVideo(i, part)` และขึ้นทะเบียนใน `ReviewedBindings`)
  - `App.CreateProject` ประกอบ: ตัวตรวจเต็มไฟล์มีเฉพาะกับตัวเล่นจริง; Exit ปิดโปรเจกต์ก่อน (คืน lock)

## แก้ตามรีวิว R1 (รอบแก้ commit e65f892 + ตรวจยืนยันรอบหลัง)
agent ตัวแก้เดิมล่มหลัง commit e65f892 ก่อนรันอะไร รอบนี้ตรวจ diff ทีละข้อ รันเทสต์/verify เอง ไม่มีข้อไหนขาด จึงไม่มีโค้ดเพิ่ม
1. **recent.json มี null:** `RecentProjectsStore.cs:92` ใช้ `.Select(e => e?.Path).OfType<string>()` · เทสต์ `Null_entries_in_the_recent_file_are_skipped_not_a_crash` (`{"Projects":[null,{"Path":null}]}` ได้ว่าง แล้วเขียนใหม่ได้)
2. **`SuggestFolder` นอก UI thread:** `ProjectViewModel.cs:351-361` (โปรเจกต์ใหม่), `:377` (เปิดโปรเจกต์), `:754` (ข้อเสนอโฟลเดอร์ตอนถูกปฏิเสธ; `ShowProjectErrorAsync`) ล้วน `Task.Run` · เทสต์ `The_folder_suggestion_runs_off_the_ui_thread_in_every_place_it_is_used`
3. **ปุ่ม "เปิด" ของแถวตามสถานะ busy ของหน้านำเข้า:** `ProjectViewModel.cs:53` (CanExecute มี `!owner.IsVideoPageBusy`), `:223-226` (`VideoPageBusy`), `ImportPageViewModel.cs:76` (ตั้ง hook), `:245` (return เมื่อ busy), เทียบ id เฉพาะเมื่อ `_path == row.PathText` · เทสต์ `A_row_cannot_open_its_video_while_the_import_page_is_busy_opening_a_file`, `A_cancelled_open_of_a_row_does_not_judge_the_file_that_was_already_shown`
4. **เปิดเสร็จหลัง Dispose:** `ProjectViewModel.cs:626` ปิด store ที่เพิ่งเปิดแล้ว return; `CloseAsync` (`:414`) ตั้ง `_store = null` ก่อน dispose (`:417-420`) · เทสต์ `A_project_that_finishes_opening_after_the_view_model_was_disposed_is_closed`
5. **เทสต์ thread ครอบ Bind/Relocate/ListVideos:** hook `StorageCallObserver` (`ProjectViewModel.cs:223`, เรียกที่ `:668 :684 :692 :700 :419`) · เทสต์ `Every_storage_call_of_the_view_model_runs_off_the_ui_thread` (Create/Open/Bind/Relocate/ListVideos/Dispose)

ผลรอบนี้ (ทั้งหมดรันจริง บนเครื่องบลู ใน worktree t31 ที่ commit e65f892):
| คำสั่ง | ผล |
|---|---|
| `dotnet test tests/Sptb.Desktop.Tests -c Release` | PASS 209/209 |
| `dotnet test tests/Sptb.Storage.Tests -c Release` | PASS 67/67 |
| `scripts/verify.ps1` (ถือ `.verify-lock` แล้วคืน) | PASS: Build Debug+Release 0 warning/0 error; Foundation 3/3, Desktop 209/209, Storage 67/67, Media 101 ผ่าน + 2 ข้าม (ช้า ต้องตั้ง SPTB_MEDIA_SLOW_TESTS=1) จาก 103 |
| UI Automation บน exe จริง (acceptance ข้อ 2-4) หลังแก้รอบนี้ | NOT RUN: รอบนี้ไม่ได้รันซ้ำ ผลเดิมในตารางด้านบนเป็นของก่อนแก้ตามรีวิว (แก้ครั้งนี้แตะเฉพาะ logic เบื้องหลังที่เทสต์หน่วยครอบแล้ว) |

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Media/Playback/FfmpegVideoPlayer.cs`
- `src/Sptb.Desktop/Project/{RecentProjectsStore,ProjectServices,ProjectViewModel}.cs` (ใหม่), `Pages/ProjectPanel.xaml(.cs)` (ใหม่), `Pages/ImportPage.xaml`, `Pages/ImportPageViewModel.cs`, `Shell/ShellViewModel.cs`, `Shell/AutomationIds.cs`, `App.xaml.cs`, `Resources/Strings.cs`, `Strings.resx`, `Strings.th.resx`
- `tests/Sptb.Media.Tests/CreateVerifiedVideoTests.cs` (ใหม่), `tests/Sptb.Desktop.Tests/ProjectFlowTests.cs`, `ProjectStoresTests.cs` (ใหม่), `AutomationIdPolicyTests.cs`
- `docs/plan/handoffs/core.md`
- `src/Sptb.Storage/ProjectStore.Videos.cs` (ใหม่), `src/Sptb.Storage/StorageErrors.cs` (เพิ่ม 1 โค้ด + ข้อความ), `tests/Sptb.Storage.Tests/VideoTests.cs` (ใหม่) — ขยายขอบเขตตามคำสั่งของ Claude
- ไม่มี packages.lock.json เปลี่ยน, ไม่มี dependency ใหม่, ไม่มี schema เปลี่ยน

## ข้อที่ต่างจากแคปซูล (ต้องให้ Claude/บลูตัดสิน)
1. **(แก้แล้วตามคำตัดสินของ Claude) Storage ขาด API 2 อย่าง:** ไฟล์โปรเจกต์ต้องเป็นแหล่งความจริง จึงเพิ่มใน `ProjectStore` (ไฟล์ใหม่ `ProjectStore.Videos.cs`, ไม่เปลี่ยน schema): `ListVideos()` (เรียงตาม video_id) และ `RelocateVideo(VerifiedVideo, newPath, actor)` (แก้เฉพาะ `original_path`, ตรวจ frame index เดิม, audit ใน transaction เดียว, id ที่ยังไม่ผูก = `ST-RELOCATE-UNBOUND` ใหม่ใน `StorageErrorCodes` + ข้อความไทย/อังกฤษใน `StorageErrorText`, path เดิมซ้ำ = ไม่ทำอะไร) ลบ `BoundVideoPaths`/`IBoundVideoPaths`/`video-paths.json` ออกแล้ว; `ProjectViewModel` ใช้ API ใหม่ทั้งรายการและการย้ายไฟล์ (ไม่มีดัชนีต่อเครื่องอีก)
2. `VerifyVideoIdAsync` รับพารามิเตอร์ที่ไม่บังคับ `IProgress<double>? progress = null` เพิ่ม (แคปซูลให้เพิ่ม "เมธอดเดียว") เพื่อให้แสดงความคืบหน้าระหว่าง hash ได้ตามข้อกำหนด; ผู้เรียกเดิมไม่ต้องแก้
3. โฟลเดอร์ที่แนะนำ: บนเครื่องบลู `Documents` อยู่ใน OneDrive อยู่แล้ว (`Documents\SPTRACKBALL Projects` จึงถูกข้าม) ระบบเลยเสนอ `C:\Users\sport\SPTRACKBALL Projects` และ**สร้างโฟลเดอร์ที่แนะนำเปล่า ๆ ตอนกด "โปรเจกต์ใหม่"** เพื่อให้ dialog เริ่มที่นั่น (ไม่ให้เริ่มใน OneDrive)
4. Red-first: เทสต์ทั้งหมดเขียนก่อนโค้ด (build ล้มด้วย CS0246/CS1061 = red ก่อน) ไม่ได้รันแบบ "ล้มด้วยเหตุผลของ logic" ทีละตัว ชดเชยด้วย mutation check: ปิดการเทียบ VideoId ตอนย้ายไฟล์ + การเทียบ id ที่หน้าแสดง → `A_different_file_in_place_of_the_moved_one_is_refused...` และ `A_file_that_changed_since_it_was_shown_is_not_bound` ล้ม แล้วคืนโค้ด → ผ่าน

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `scripts/verify.ps1` (worktree t31; รอบสุดท้ายหลังแก้ตามคำสั่ง Storage; ถือ `.verify-lock`; log `C:\SPTRACKBALL\data\reports\T31\verify.log`) | เครื่องบลู Win11 | PASS: restore locked, Debug 0 warning/0 error, Release 0 warning/0 error; Foundation 3/3, Storage 67/67 (เดิม 60), Desktop 203/203, Media 101 ผ่าน + 2 ข้าม (ช้า ต้องตั้ง SPTB_MEDIA_SLOW_TESTS=1) จาก 103 |
| `dotnet test tests\Sptb.Media.Tests --filter CreateVerifiedVideoTests` (จริง: cfr-bframes, vfr, edit-list) | เครื่องบลู | PASS 4/4: ข้อเท็จจริงของ VerifiedVideo ตรงกับ `VideoInfo`, decode count = จำนวนเฟรมใน index, progress ไม่ย้อนกลับ มี 0.5 และจบ 1.0, VFR ตั้ง `IsConstantFrameRate=false`, id ที่ reuse ผิดโยน `VideoIdMismatchException`, cancel หยุดได้ |
| `dotnet test tests\Sptb.Desktop.Tests --filter ProjectFlowTests\|ProjectStoresTests` (Storage จริงบนไฟล์ชั่วคราวใน %TEMP%) | เครื่องบลู | PASS 38/38 (รวม: ปฏิเสธ OneDrive **จริงของเครื่อง** `C:\Users\sport\OneDrive`, ไฟล์ย้าย รับเมื่อ id ตรง/ปฏิเสธเมื่อไม่ตรง ผ่าน `RelocateVideo`, รายการวิดีโอมาจากไฟล์โปรเจกต์อย่างเดียว, thread ของ Storage, ภาษาไทย/อังกฤษ, ปิดแล้วเปิดใหม่) |
| `dotnet test tests\Sptb.Storage.Tests --filter VideoTests` (เขียนก่อนโค้ด: build ล้ม CS1061/CS0117 ก่อน) | เครื่องบลู | PASS 7/7: `ListVideos` ว่าง/เรียงตาม id/ไม่ซ้ำ/อยู่หลังเปิดใหม่; `RelocateVideo` แก้เฉพาะ path (record ที่เหลือเท่าเดิม) อยู่หลังเปิดใหม่ มีแถว audit `RelocateVideo` (before/after path) ใน transaction เดียว, path เดิมซ้ำ = ไม่แก้ไม่ audit, id ที่ยังไม่ผูก = `ST-RELOCATE-UNBOUND` (มีข้อความไทย/อังกฤษ) ไม่เปลี่ยนอะไร, id เดิมแต่ frame index ต่าง = `ST-VIDEO-MISMATCH`, อาร์กิวเมนต์ว่าง |
| mutation check (ดูข้อ 4 ด้านบน) | เครื่องบลู | ล้ม 2 ตัวตามคาด แล้วคืนโค้ดผ่านครบ |
| UI Automation บน `SPTRACKBALL.exe` Release จริง `data\reports\T31\t31-capture.ps1` (dialog ด้วย WM_CHAR + BM_CLICK ทาง handle ไม่ใช้คีย์บอร์ด/เมาส์) | เครื่องบลู | PASS ทั้ง 3 ชุด (รันซ้ำบน exe ที่ build หลังเปลี่ยนไปใช้ ListVideos/RelocateVideo (ถือ .verify-lock)): ดู `uia-run.log` และผลสรุป `ACCEPTANCE 2/3/4 RESULT` ในไฟล์นั้น; ระหว่างทำมีรันล้มก่อนหน้า 4 ครั้งจากสคริปต์ (save dialog ต้องพิมพ์ชื่อไฟล์ด้วย WM_CHAR) ไม่ใช่จากแอป |
| pytest (CV) | – | NOT RUN: งานนี้ไม่แตะ Python |
| โปรเจกต์บนไดรฟ์เครือข่ายจริง | – | NOT RUN: ไม่มีไดรฟ์เครือข่าย (ครอบคลุมด้วยเทสต์ fake `ST-NETWORK-PATH` และเทสต์ policy ของ T06) |
| วิดีโอยาว (แมตช์ 45 นาที) ผูกเข้าโปรเจกต์ | – | NOT RUN: ใช้ cfr-bframes 15,000 เฟรม 1080p = 19.5 s (hash เสร็จเร็ว นับเฟรมเป็นส่วนใหญ่) แมตช์เต็มจะนานตามสัดส่วน (นาที) |

ภาพและ log: `C:\SPTRACKBALL\data\reports\T31\` (`t31-1…t31-9-*.png`, `uia-run.log`, `t31-capture.ps1`)

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน | ทำแล้ว | ตารางด้านบน |
| 2 สร้างโปรเจกต์ → นำเข้า `cfr-bframes.mp4` → ปิด → เปิดใหม่ วิดีโอยังอยู่ VideoId ตรง | ทำแล้ว (UIA บน exe จริง) | ภาพ `t31-1…t31-4`; log: เพิ่มวิดีโอ 15,000 เฟรม 19.5 s (แถบ: อ่านไฟล์ทั้งไฟล์ → นับเฟรม 1–95%), ปิดแอป (exit 0) เปิดใหม่ เลือก `Derby` จากรายการล่าสุด → `Project.Video.Row0.VideoId` = `9cce0a6a…ed6ae9` ตรงกับตอนเพิ่ม และกับ `Import.Info.VideoId` หลังกด `เปิด` (Tag page เฟรม 0 ไม่มี error) |
| 3 ย้ายไฟล์: ตรงรับ / ไม่ตรงปฏิเสธ | ทำแล้ว (UIA บน exe จริง + เทสต์หน่วย) | ภาพ `t31-5…t31-7`; ย้ายไฟล์ → แถวขึ้น 'ไม่พบไฟล์' + ปุ่มชี้ไฟล์; ชี้ `vfr.mp4` (คนละวิดีโอ) → REFUSED ข้อความ 'ไฟล์นั้นไม่ใช่วิดีโอเดียวกัน…' path เดิม ยังมี 1 แถว; ชี้ไฟล์ที่ย้าย → ACCEPTED id เดิม path ใหม่ 'พบไฟล์'; เปิดแอปใหม่ path ใหม่ยังอยู่ |
| 4 path ใน OneDrive ปฏิเสธพร้อมข้อความไทย+อังกฤษ | ทำแล้ว (UIA บน exe จริง + เทสต์หน่วย) | ภาพ `t31-8` (อังกฤษ) `t31-9` (ไทย): `C:\Users\sport\OneDrive\sptb-t31-uia-refused.sptb` ถูกปฏิเสธ ไม่มีโปรเจกต์ ไม่มีไฟล์/.lock ใน OneDrive มีข้อเสนอ `C:\Users\sport\SPTRACKBALL Projects` กดแล้วสร้างได้ (ไฟล์ทดสอบถูกลบหลังรัน) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## ความเสี่ยงที่ยังเปิดอยู่
- ปุ่ม "เปิด" วิดีโอที่ผูกไว้เทียบ id ที่ตัวเล่นรายงาน (hash เต็มครั้งแรก; ครั้งต่อไปไฟล์เดิมไม่เปลี่ยนใช้ fingerprint เดิมตาม T05m) ไม่ hash ใหม่ทั้งไฟล์ทุกครั้ง; การตรวจเต็มไฟล์ทำเฉพาะตอนเพิ่มและตอนชี้ไฟล์ที่ย้าย
- ระหว่างตรวจเต็มไฟล์ (นาทีสำหรับแมตช์ยาว) ปุ่มโปรเจกต์ทั้งหมดถูกล็อก ยกเลิกได้ด้วยปุ่ม "ยกเลิก"
- `ProjectViewModel.Store` เปิดให้หน้าอื่น (T07/T08) ใช้ ต้องเรียกนอก UI thread เอง (ตามหมายเหตุ T06)
- UI Automation ต้องใช้ WM_CHAR กับช่องชื่อไฟล์ของ **save dialog** (WM_SETTEXT อย่างเดียว dialog ละเลยและบันทึกด้วยชื่อเริ่มต้น) — บันทึกไว้ใน `t31-capture.ps1`

## คำถามถึง Claude/บลู
- ไม่มีคำถามค้างสำหรับ T31 (ข้อ 1 เดิมเรื่องดัชนี path ถูกแก้แล้ว: ใช้ Storage API)

## งานถัดไปที่ทำได้
1. ให้ Claude (Opus, R1) ตรวจ T31 แล้วบลูสั่ง merge (ลำดับ merge: T31 → T15 → …; ไฟล์ที่ชนกับ T15/T07/T08: `Strings.resx`, `Strings.th.resx`, `Strings.cs`, `AutomationIds.cs`)
2. T07 ตั้งแมตช์ใช้ `ProjectViewModel.Store` และ `IsOpen`/`PropertyChanged` ได้เลย

---

# Handoff — 2026-12-03 — T15 (แก้ตามรีวิวแยก) — Claude Sonnet 5.5

## แก้แล้ว (commit ต่อจาก f885687)
- **B1 เทสต์ค้างแล้วแกว่ง:** `stall` ใน Python ปลอมส่งข้อความ hash/index/started ก่อน แล้วค่อยเปิดลูกและเขียน `pids.txt`; เทสต์ใช้ stall timeout 5 วิ รอ `CvStarted` และรอ `pids.txt` (ครบ 2 บรรทัด, timeout 30 วิ) ก่อนอ่าน PID ไม่ถือว่ามีไฟล์ตอนจบรัน
- **S1:** `CvJob.Terminate()` จับ `ObjectDisposedException` (dispose พร้อมกันจาก finally ของตัวคุม) + เทสต์ terminate หลัง dispose
- **S2:** `Process.Kill(entireProcessTree)` ใน `CvRun` ครอบ try/catch (`InvalidOperationException`/`Win32Exception`) `Completion` จะไม่ fault จากจุดนี้ (ไม่มีเทสต์: จำลองการแข่งกับการออกของโปรเซสไม่ได้แน่นอน)
- **S3:** `CvImporter` แปลง `IOException`/`UnauthorizedAccessException` เป็น `Rejected` รหัส `CV-HOST-IO` (`CvHostErrorCodes.Io`) พร้อมข้อความไทย/อังกฤษใน `CvHostErrorText` + เทสต์ 2 เคส
- **Nits:** ข้ามการเขียนไฟล์ `cancel` เมื่อโปรเซสออกแล้ว; เตือนใน XML doc ของ `CvRunner.Start` ว่า callback รันบน thread อ่าน stdout ห้ามบล็อก; ล้าง `PYTHONHOME`/`PYTHONPATH` ที่สืบทอดมาก่อนใส่ `ExtraEnvironment` (`BuildStartInfo` เป็น internal ให้เทสต์) + เทสต์; เทสต์ว่า hash/index progress อย่างเดียวกัน watchdog ไม่ฆ่าเกิน StallTimeout (scenario `hash_heartbeat`)

## ไฟล์ที่เปลี่ยน
`src/Sptb.CvHost/{CvJob,CvRun,CvRunner,CvImporter,CvHostErrors}.cs`, `tests/Sptb.CvHost.Tests/{RunnerFakeTests,ImporterTests}.cs`, `tests/Sptb.CvHost.Tests/FakeCv/sptb_cv/__main__.py`, `docs/plan/handoffs/core.md`

## ทดสอบ
- `verify.ps1` (worktree t15): VERIFY PASSED; Foundation 3/3, Desktop 165/165, CvHost 58 ผ่าน + 2 SKIPPED (CV จริง opt-in), Storage 60/60, Media 97 ผ่าน + 2 SKIPPED; log `%TEMP%\sptb-verify-20261203-212934.log`
- เทสต์ค้าง (Release, `--no-build`) รัน 5 ครั้งติดกัน: PASS ทุกครั้ง (รันทีละครั้ง ไม่ได้ทดสอบภายใต้โหลดสูงเทียม)
- Red-first: เขียนเทสต์ก่อนโค้ด; ก่อนแก้โค้ดโปรเจกต์เทสต์ compile ไม่ผ่าน (ยังไม่มี `CvHostErrorCodes.Io`, `BuildStartInfo` internal) จึงไม่ได้เห็นเทสต์รันแล้วล้มรายตัว; เทสต์ B1 ไม่ได้ทำให้ล้มซ้ำ (การแกว่งเกิดเฉพาะตอนโหลดสูง) NOT RUN

---

# Handoff — 2026-12-03 — T15 — Claude Sonnet 5.5

## ทำแล้ว
- **`Sptb.CvHost`** (library ล้วน ไม่มี NuGet ใหม่; อ้างอิง `Sptb.Domain` + `Sptb.Storage`):
  - `CvPythonLocator`: `SPTB_CV_PYTHON` (ตั้งแล้วแต่ไม่มีไฟล์ = error ไม่ถอยไปใช้ตัวอื่นเงียบ ๆ) → `<app>\cv\python.exe` → `C:\SPTRACKBALL\cv\.venv\Scripts\python.exe` ไม่เจอ = `CV-PYTHON-NOT-FOUND` พร้อมรายการที่ลอง
  - `CvRunLayout`: `%LOCALAPPDATA%\SPTRACKBALL\cv-runs\<projectId>\<runId>\` มี `out\` (`--out`), `config.json`, `stderr.log` (นอก `out\`)
  - `CvRunner.Start/RunAsync` + `CvRun` (`Completion`, `Cancel()`, `DisposeAsync()`): เรียก `python -m sptb_cv run --video --out --config --device [--resume]` โดยตั้ง cwd = โฟลเดอร์ run (กัน `-m` ไปหยิบโมดูลจาก cwd) และ `PYTHONIOENCODING/PYTHONUTF8`; ส่ง env เพิ่มได้ผ่าน `ExtraEnvironment` (เช่น `PYTHONPATH` ของ dev)
  - **Job Object ต่อ 1 run** (`CvJob`, KILL_ON_JOB_CLOSE; ลอกแนวจาก v2 `ChildProcessJob.cs` ใส่ที่มาที่หัวไฟล์): ฆ่าทั้งต้นไม้ด้วย `TerminateJobObject` ตอนค้าง/ยกเลิกไม่ทัน และเมื่อโปรเซสแอปตายด้วยเหตุใดก็ตาม OS ปิด handle แล้วฆ่า python ทั้งหมด ถ้าใส่ job ไม่สำเร็จ = ไม่รัน (`CV-START-FAILED`) เพราะ CV อาจรอดแอป
  - event ชัดเจน: `CvStarted`, `CvProgress` (รวม `hash`/`index`), `CvWarning`, `CvCompleted`, `CvCancelled`, `CvFailed` + `CvProtocolError` (บรรทัดเสีย รายงานแล้วข้าม ไม่ทำให้ล้ม) + `CvStalled`; ส่งตามลำดับผ่าน `IProgress<CvEvent>` (callback ที่โยน exception ไม่ทำให้ตัวคุมล้ม)
  - **ค้าง:** ไม่มีข้อความที่ถูกต้องเกิน 30 วินาที (ตั้งได้ `StallTimeout`) → ฆ่าทั้ง job → `Stalled`
  - **ยกเลิก:** ส่งบรรทัด `cancel` ทาง stdin (ถ้า stdin พังจะสร้างไฟล์ `<out>\cancel`) รอ 10 วินาที (`CancelGrace`) ไม่จบ → ฆ่าทั้ง job → `CancelTimedOut`
  - รหัสออก → `CvRunOutcomeKind`: 0+completed=`Completed`, 0 ไม่มี completed=`Crashed(no_terminal_message)`, 1=`Failed`, 2=`Cancelled`, 64=`UsageError`, อื่น ๆ=`Crashed(exit_code)`; `CvRunResult.IsImportable` = Completed/Cancelled เท่านั้น
  - `CvImporter.ImportAsync` เรียก `ProjectStore.ImportCvRunAsync` ผ่าน `Task.Run` (นอก UI thread/sync context) แล้วแปลง `StorageException` เป็น `CvImportStatus.Rejected` พร้อมรหัส `ST-*` (run ที่ไม่ใช่ completed/cancelled ไม่ถูกส่งให้ Storage); `CvPipeline.RunAndImportAsync` = รันแล้วนำเข้า (token ยกเลิกหยุดเฉพาะตัวรัน; ผลที่ยกเลิกแล้วยังถูกนำเข้าเฉพาะช่วงที่ทำ)
  - `CvHostErrorText.Thai/English` สำหรับรหัส host และรหัส `failed` ของ CV (ให้ Desktop เอาไปใส่ resx)
- **เทสต์** `tests/Sptb.CvHost.Tests` (55 ตัว): parser/locator/layout, **Python ปลอม** (`FakeCv\sptb_cv\__main__.py` เรียกด้วย `-m sptb_cv` จริง คุมด้วย env `SPTB_FAKE_SCENARIO`) ครอบคลุม ลำดับข้อความ / ค้าง / ยกเลิก (รหัส 2 ภายใน 10 วิ) / ยกเลิกไม่เชื่อฟัง / 64 / 1 / บรรทัดเสีย 7 แบบ / crash + log นอก out / exit 0 ไม่มี completed / argv + config + env / resume / request ผิด; `HostHelper` (โปรเซสโฮสต์จริง ถูกเทสต์ฆ่าด้วย TerminateProcess แล้วตรวจว่าไม่มี python เหลือ); เทสต์ import กับ Storage จริง; เทสต์ CV จริง 2 ตัว (opt-in)

## ไฟล์ที่เปลี่ยน
- `src/Sptb.CvHost/**` (csproj เพิ่ม ProjectReference → Storage, `AllowUnsafeBlocks` เพราะ LibraryImport generator, `packages.lock.json`; ไฟล์ใหม่ `CvPythonLocator/CvRunLayout/CvEvents/CvMessageParser/CvRunRequest/CvRunResult/CvRunner/CvRun/CvJob/CvImporter/CvHostErrors.cs`)
- `tests/Sptb.CvHost.Tests/**` (ใหม่ รวม `HostHelper/` และ `FakeCv/`), `SPTRACKBALL.slnx`
- `tests/Sptb.Foundation.Tests/BoundaryTests.cs` (CvHost อ้าง Storage ได้; เพิ่ม `Sptb.CvHost.Tests` ในรายการที่ห้ามมีแพ็กเกจนอกชุดมาตรฐาน)
- `src/Sptb.Desktop/packages.lock.json` และ `tests/Sptb.Desktop.Tests/packages.lock.json` (**นอกรายการที่อนุญาต** บรรทัดละ 1 จุด: CvHost อ้าง Storage ทำให้ lock ของโปรเจกต์ที่อ้าง CvHost ต้องมี `Sptb.Storage` ในรายการ dependency ของ `sptb.cvhost`; ถ้าไม่แก้ `--locked-mode` ล้ม; ไม่ได้แตะโค้ด Desktop)
- `docs/plan/handoffs/core.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| red ก่อน: stub `CvRun/CvImporter` โยน NotImplemented แล้วรัน `dotnet test tests/Sptb.CvHost.Tests` | เครื่องบลู Win11 | FAIL 27 / PASS 26 (26 ตัวที่ผ่านคือ parser/locator/layout ที่เขียนโค้ดไว้ก่อนเทสต์ ดูด้านล่าง) |
| หลังเขียนโค้ด: เทสต์ CvHost (Debug) | เครื่องบลู | PASS 53/53 (10 วินาที) |
| `powershell -NoProfile -File scripts/verify.ps1` (worktree t15) | เครื่องบลู | PASS: restore locked, Debug 0 warning, Release 0 warning, Foundation 3/3, Desktop 165/165, CvHost 53 ผ่าน + 2 SKIPPED (CV จริง opt-in), Storage 60/60, Media 97 ผ่าน + 2 SKIPPED (6 นาที 12 วินาที), log `%TEMP%\sptb-verify-20261203-210941.log` |
| mutation: ให้ `TryAssign` ไม่ใส่ job จริง แล้วรัน KillTests + เทสต์ dispose | เครื่องบลู | FAIL ทั้ง 2 ตัวตามคาด ("process ... is still running") แล้วคืนโค้ด → PASS; ล้าง python กำพร้าของ mutation แล้ว (เฉพาะ PID ที่เทสต์รายงาน) |
| mutation: locator ถอยไปตัวอื่นเมื่อ env ตั้งแต่ไฟล์ไม่มี / parser ไม่ตรวจชนิด number | เครื่องบลู | FAIL 3 ตัวตามคาด แล้วคืนโค้ด |
| เทสต์ CV จริง `SPTB_CVHOST_REAL_TESTS=1` (CPU, yolox-s, คลิป 60 เฟรม, python `C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe`, `PYTHONPATH=C:\SPTRACKBALL\cv\src`) | เครื่องบลู | PASS ทั้ง 2 ตัว (รันทีละตัว): (1) รัน→นำเข้า = 17 แทร็ก 923 จุด 52 วินาที; (2) ยกเลิกที่เฟรม 17 → นำเข้าเฉพาะช่วงนั้น → `--resume` เริ่มที่เฟรม 17 → completed → นำเข้า (2 CvRun, 17 แทร็ก) 40 วินาที |
| เทสต์ CV จริง ตอน `verify.ps1` (ไม่ตั้ง env) | – | SKIPPED 2 ตัว (opt-in; เหตุผลขึ้นใน output) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `verify.ps1` ผ่าน | ทำแล้ว | ดูตาราง (0 warning ทั้ง Debug และ Release) |
| 2 เทสต์สคริปต์ปลอมทุกกรณี | ทำแล้ว | `RunnerFakeTests`: `A_run_reports_its_messages_in_contract_order_and_completes`, `A_silent_process_is_declared_stalled_and_the_whole_tree_is_killed`, `Cancel_makes_the_process_stop_with_exit_code_2_within_ten_seconds` (ใช้ grace 10 วิจริง), `A_process_that_ignores_cancel_is_killed_after_the_grace_time`, `Exit_code_64_is_a_usage_error...`, `Bad_lines_are_reported_as_errors_and_skipped...` |
| 3 ฆ่าโปรเซสเทสต์แล้วไม่มี python เหลือ | ทำแล้ว | `KillTests.Killing_the_host_process_leaves_no_python_process_behind` (ฆ่าโฮสต์ด้วย TerminateProcess ตรวจ PID ของ launcher + python + ลูกหลาน ทุกตัวหายภายใน 15 วิ) + `A_process_the_test_disposes_while_running...`; mutation ยืนยันว่าเทสต์นี้จับได้ |
| 4 เทสต์ CV จริง (opt-in) | ทำแล้ว (รันด้วยมือ) | ดูแถว "เทสต์ CV จริง" ในตาราง; ใน `verify.ps1` ปกติเป็น SKIPPED |

## ข้อที่ต่างจากแคปซูล / สิ่งที่ Claude ควรดู
- **Red-first ไม่ครบ:** `CvPythonLocator`, `CvMessageParser`, `CvRunLayout` เขียนโค้ดก่อนเทสต์ (ส่วน process/import ทำ red จริง) ชดเชยด้วย mutation check 2 จุด (ด้านบน)
- **`CvHost` อ้าง `Sptb.Storage`:** กฎเดิมให้ไลบรารีอ้างได้แค่ Domain แต่ `ImportCvRunAsync` อยู่ใน Storage แคปซูลอนุญาตให้แก้ BoundaryTests "เฉพาะส่วนที่จำเป็น" จึงแก้ให้ CvHost อ้าง Storage ได้ (กราฟยังไม่วน) ทางเลือกอื่นคือให้ Desktop ต่อสายผ่าน interface ซึ่งไม่ทำเพราะต้องแตะ Desktop
- **`VerifiedVideo` ในเทสต์สร้างด้วย reflection** (`TestVerified.Create`): ctor เป็น internal และ `Sptb.Domain` ให้ InternalsVisibleTo แค่ Media/Storage.Tests (แก้ Domain ไม่อยู่ในไฟล์ที่อนุญาต) และ T31 ยังไม่ได้ทำตัวสร้างใน Media ใน production ไม่มีโค้ดแบบนี้ เทสต์ CV จริงคำนวณ id/ดัชนีเฟรม/จำนวนเฟรมที่ decode ด้วย `FfmpegVideoPlayer` ของแอปเอง (อิสระจาก CV) แล้วค่อยนำเข้า
- `AllowUnsafeBlocks=true` ใน CvHost.csproj เพราะ LibraryImport source generator สร้างโค้ด unsafe (โค้ดที่เขียนเองไม่มี unsafe)
- `config.json` ส่งเป็นข้อความ JSON (`CvRunRequest.ConfigJson`) host ตรวจแค่ว่าเป็น JSON object ส่วนการตรวจค่าให้ฝั่ง Python (ยังไม่มี builder ค่าตั้งแบบมีชนิด: T15-UI/T31 ตัดสินใจ)
- ข้อความ `unknown type` (JSON ถูกแต่ type ไม่รู้จัก) ถูกข้ามเงียบ ๆ และนับเป็นสัญญาณว่ายังมีชีวิต (ตามสัญญา v1.x ที่เพิ่มข้อความได้) แต่บรรทัดเสียไม่นับเป็นสัญญาณชีวิต

## ความเสี่ยงที่ยังเปิดอยู่
- **ช่วงแข่งก่อนใส่ Job:** `Process.Start` ไม่สร้างแบบ suspended จึงมีช่องว่างสั้น ๆ ระหว่างสร้างโปรเซสกับ `AssignProcessToJobObject` ถ้า python (หรือ venv launcher ซึ่งเปิด python จริงเป็นลูก) เปิดลูกก่อนถึงตอนนั้นลูกจะหลุด job; เทสต์ที่รัน (venv launcher + ลูกหลาน 3 ชั้นในเทสต์ฆ่า) ไม่พบหลุด แต่ไม่ได้ทดสอบซ้ำจำนวนมาก (ถ้าต้องการแน่นอน 100%: ใช้ `CreateProcess` + `CREATE_SUSPENDED` เอง)
- venv launcher ทำให้ `CvRun.ProcessId` เป็น PID ของ launcher ไม่ใช่ PID ของ python จริง (ใช้เพื่อวินิจฉัยเท่านั้น)
- การวัด RAM/เวลา ของ `ImportCvRunAsync` กับผลครึ่งเกม (ค้างจาก T06 S4): NOT RUN (วัดแค่คลิป 60 เฟรม)
- `DisposeAsync` ระหว่างรัน = ฆ่าทั้ง job (ผลเป็น `Crashed`/`disposed`) ผลในโฟลเดอร์ out ไม่น่าเชื่อถือแต่ resume ได้ถ้า CV เขียน checkpoint ไว้ (CV ตัดสินเองตอน `--resume`)
- ไม่ได้ทดสอบกับ GPU (DirectML/CUDA) เพราะแคปซูลกำหนด CPU

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (CvHost ไม่มี PackageReference; Parquet.Net/SQLite มากับ Storage ที่มีในตารางแล้ว)

## คำถามถึง Claude/บลู
- ต้องการให้ `ConfigJson` มี builder แบบมีชนิดใน `Sptb.CvHost` หรือให้ T15-UI ประกอบเอง?

## งานถัดไปที่ทำได้
1. T15-UI: ปุ่มรัน CV จากหน้าตรวจแทร็ก ใช้ `CvPipeline.RunAndImportAsync` + `CvHostErrorText`
2. T31: ตัวสร้าง `VerifiedVideo` ใน `Sptb.Media` แล้วเอา reflection ออกจาก `TestVerified`

---

# Handoff — 2026-12-02 — T06 — Claude Opus 5.5

## แก้ตามรีวิวแยก (รอบ 2, commit ต่อจาก bf30241)
ทุกข้อเขียนเทสต์ก่อน (`tests/Sptb.Storage.Tests/ReviewFixTests.cs` 9 เทสต์) แล้วรันให้เห็นว่าล้มครบทั้ง 9 ตัวด้วยเหตุผลที่ถูก (red) จากนั้นจึงแก้โค้ดจนผ่าน
- **S1 undo/redo ทับการเปลี่ยนแปลงที่มาทีหลัง:**
  - ก่อนเขียนกลับ undo/redo จะเทียบแถวปัจจุบันกับ `after_json` (สำหรับ redo เทียบกับ `before_json` หรือแถวที่ถูก soft-delete ถ้าเป็น CreateEvent) ไม่ตรง = `ST-UNDO-CONFLICT` และไม่มีอะไรเปลี่ยน
  - การนำเข้า CV ที่ตั้งตำแหน่ง Inferred เป็น UNKNOWN จะทิ้ง (Discarded) ทุก undo group ของ event นั้น จึงไม่มีทางเอาตำแหน่งที่อ้างแทร็กที่ถูกลบกลับมาได้
  - เทสต์: import แล้ว undo / import แล้ว redo / แก้นอกระบบแล้ว undo / แก้นอกระบบแล้ว redo
- **S2:** run ที่ `status=completed` ต้องมี `frames_done = [0, index_frame_count-1]` ไม่งั้นได้ `ST-CV-COVERAGE` (ปฏิเสธทั้งชุด) ส่วน run ที่ cancelled ยังแทนที่เฉพาะ frames_done เหมือนเดิม
- **S3:** `Undo(commandId, actor)` / `Redo(commandId, actor)` กันส่งซ้ำด้วย `audit_entries.command_id` แล้ว ถ้าส่งซ้ำได้ `Outcome = Duplicate` และ undo แค่ group เดียว (`UndoResult` มีฟิลด์ `Outcome` เพิ่ม)
- **S4 (บันทึกไว้ ไม่ได้แก้โค้ด):**
  - `ImportCvRunAsync` อ่านทุก part เข้าหน่วยความจำก่อนเขียน แล้วถือ writer lock ตลอด transaction เดียว ระหว่างนั้นคำสั่งเขียนจาก UI (เช่นแท็ก) ต้องรอจนนำเข้าเสร็จ
  - T15 ต้องเรียกนอก UI thread และควรแสดงสถานะ "กำลังนำเข้า"
  - การวัด RAM และเวลาของ transaction กับผลจริงของ T13 (ครึ่งเกม) ยังไม่ได้ทำ เป็นงานต่อของ T15 (NOT RUN)
- **Nits:**
  - `in_pitch` ที่เป็น null → `Unknown(MissingData)`
  - run ที่ไม่มี ball part จะไม่ลบจุดบอลของ run ก่อนหน้า
  - การย้ายไฟล์สำรองใช้ `MoveFileEx(MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)`
  - ชื่อ enum หรือเหตุผล UNKNOWN ที่ผิดในไฟล์ → `ST-CORRUPT` (เดิมเป็น ArgumentException)
  - ระบุหน่วยของ `DurationTicks` ไว้แล้ว (100 ns = `TimeSpan.Ticks`)
  - licenses: ใส่ URL ไลเซนส์ของ K4os และหมายเหตุว่าต้องใส่ข้อความ BSD-3 ของ Snappier ใน NOTICE ของตัวติดตั้ง (T25)
- **ผลทดสอบรอบ 2:** ดูตาราง "ทดสอบ" (แถวบนสุด)

## ทำแล้ว
- **Sptb.Domain** (C# ล้วน ไม่มีแพ็กเกจ): `Known<T>` (ค่าเริ่มต้น = `Unknown(MissingData)` ไม่ใช่ 0), `UnknownReason`, `Source`, `VideoId` (hex ตัวเล็ก 64 ตัวเท่านั้น), `FrameSpan`, `PitchPoint`/`ImagePoint`/`ImageBox` (IoU), `Rgb`, `LabColour` และ entity ทั้ง 17 ตัวของ domain-v1 §4
- **`VerifiedVideo`** (ใน Domain): constructor เป็น `internal` และ `InternalsVisibleTo` ให้แค่ `Sptb.Media` กับ `Sptb.Storage.Tests` แอปจึงสร้างเองไม่ได้ ต้องได้จากตัวตรวจของ T05m (SHA-256 เต็มไฟล์ + frame index + จำนวนเฟรมที่ decode จริงถ้ามี) Storage บังคับใช้ชนิดนี้ตอน `BindVideo` และ `ImportCvRunAsync`
- **Sptb.Storage** (`ProjectStore` = ผู้เขียนคนเดียว ไม่มี SQL หลุดออกนอก assembly):
  - เปิด/สร้าง: ตรวจตำแหน่ง (ปฏิเสธ OneDrive/Dropbox/Google Drive/iCloud และไดรฟ์เครือข่าย ก่อนสร้างไฟล์ใด ๆ แม้แต่ `.lock`) → ตรวจรุ่น SQLite → ล็อกไฟล์ `.lock` (OS ถือ handle; โปรเซสที่สองได้ `ST-LOCKED` ทันที) → ตรวจ application_id/user_version/quick_check/foreign_key_check บน connection อ่านอย่างเดียวก่อนแตะไฟล์ → WAL + `synchronous=FULL` + `foreign_keys=ON`
  - เขียน: ทุกคำสั่งเป็น transaction เดียว (`BEGIN IMMEDIATE`) ผล 3 แบบ (สำเร็จ / rollback / `ST-OUTCOME-UNKNOWN`) ลอกจาก v2
  - Schema v1 = `Schema/Migrations/0001_initial.sql` (ฝังใน assembly) ครบทุก entity + `audit_entries`, `track_identity_proposals`, `relocation_queue` ทุกคอลัมน์ Known มีคู่ `_unk` และ CHECK ว่าต้องมีค่าหรือเหตุผลอย่างใดอย่างหนึ่ง
  - Migration: `user_version`, ทีละขั้นใน transaction ของตัวเอง, สำรอง `<name>.sptb.bak-<รุ่นเดิม>` ก่อนทุกครั้ง (backup API → ไฟล์เดียว → integrity_check → ย้ายแบบ atomic) สำรองไม่ได้ = ไม่ migrate
  - Event: Create/Edit/Delete (soft) + กันส่งซ้ำด้วย CommandId + Undo/Redo ตาม UndoGroupId ผ่าน AuditEntry (คำสั่งใหม่ล้าง redo)
  - CRUD/List ของ Team, Match, Period, Player, AttackingDirection, CodeTemplate+Button, BallInPlay, Calibration ทุกครั้งเขียน AuditEntry
  - นำเข้า CV (`ImportCvRunAsync`): ตรวจทุกอย่างก่อนเขียน (contract major 1, status, video_id, width/height, index_frame_count, pts_sha256, จำนวนเฟรมที่ decode จริงจากแอปหรือจาก manifest, คอลัมน์/ชนิด/ค่าใน part, ทุกแถวอยู่ใน frames_done) ไม่ผ่าน = ปฏิเสธทั้งชุด แล้วเขียนใน transaction เดียว: แทนที่แทร็ก CV ที่ไม่ปักหมุด (completed = ทั้งวิดีโอ, cancelled = เฉพาะ frames_done), ไม่แตะแทร็กปักหมุดและแถว `Source=Human`, เสนอย้ายตัวตนด้วย IoU (≥ 0.5 และทับกัน ≥ 50% ของแทร็กที่สั้นกว่า; คู่เดียว = proposal, ไม่มีหรือหลายคู่ = `NeedsReview`), Event ที่ตำแหน่ง Inferred อ้างแทร็กที่ถูกแทนที่ → `Unknown(MissingData)` + เข้าคิว T19, บอลที่คนแก้ไม่ถูกทับ, เขียน AuditEntry
  - คนแก้แทร็ก: `SetTrackPoint` (จุดเป็น Human + ปักหมุดทั้งเส้น), `SetTrackIdentity` (ตัวตนเป็น Human + ปักหมุด), `PinTrack`
  - `StorageErrorCodes` + `StorageErrorText` (ข้อความไทย/อังกฤษของ OneDrive / ไดรฟ์เครือข่าย / เปิดซ้ำ ให้ Desktop เอาไปใส่ resx)
- ลอกจาก v2 (อ่านอย่างเดียว ใส่ที่มาที่หัวไฟล์): StorageLocationPolicy (เกือบทั้งไฟล์), ProjectLock, SqliteVersionPolicy, AtomicFile, แนวทาง ProjectDatabase/ProjectIntegrity/SchemaMigrationRunner/ProjectBackupService, FaultHelper + FaultHelperProcess, แนวคิด CommandLedger

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Domain/{Known,Primitives,Entities,VerifiedVideo}.cs`, `Sptb.Domain.csproj` (InternalsVisibleTo)
- `src/Sptb.Storage/**` (csproj, packages.lock.json, ProjectStore*.cs, ProjectStoreOptions.cs, StorageErrors.cs, Sqlite/*, Schema/*, CvImport/*)
- `tests/Sptb.Storage.Tests/**` (รวม `FaultHelper/` โปรเซสลูกสำหรับเทสต์ฆ่า/ล็อก), `tests/Sptb.Foundation.Tests/BoundaryTests.cs`, `SPTRACKBALL.slnx`
- `docs/licenses.md` (เพิ่มแถวท้ายตาราง), `docs/plan/handoffs/core.md`
- `src/Sptb.Desktop/packages.lock.json` (**นอกรายการไฟล์ที่อนุญาต** แต่เลี่ยงไม่ได้: Desktop อ้าง Storage จึงได้แพ็กเกจใหม่แบบ transitive ถ้าไม่สร้าง lock ใหม่ verify แบบ locked-mode จะล้ม)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| รอบ 2 (หลังแก้ตามรีวิว): `scripts/verify.ps1` | เครื่องบลู Win11 | PASS: Debug 0 warning, Release 0 warning, Foundation 3/3, Storage 60/60 (รวม ReviewFixTests 9 ตัวที่ล้มก่อนแก้ทั้ง 9), log `%TEMP%sptb-verify-20261202-225427.log` |
| `powershell -NoProfile -File scripts/verify.ps1` (worktree t06) | เครื่องบลู Win11 | PASS: restore locked, Debug 0 warning, Release 0 warning, Foundation 3/3, Storage 51/51 (57 s), log `%TEMP%\sptb-verify-20261202-223202.log` |
| เทสต์ฆ่าโปรเซส 20 รอบ (ผลรายรอบจาก output ของเทสต์) | เครื่องบลู | PASS: ทุกรอบถูกฆ่าระหว่างเขียน (ACK 9–54 ต่อรอบ รวม 593), ในไฟล์มี 600 (commit แล้วแต่ยังไม่ทันพิมพ์ ACK 7 รายการ ไม่เกิน 1 ต่อรอบ), หาย 0, integrity_check ok ทุกรอบ |
| mutation check: ลบเงื่อนไข `is_pinned = 0` และปิดการตรวจ pts_sha256 ชั่วคราว | เครื่องบลู | เทสต์ CV ล้ม 3 ตัวตามคาด แล้วคืนโค้ด → ผ่าน |
| ดับไฟจริง / ดิสก์เต็มจริง | – | NOT RUN (ทำในเทสต์หน่วยไม่ได้; kill = TerminateProcess ไม่ใช่ไฟดับ) |
| เปิดโปรเจกต์ในโฟลเดอร์ OneDrive จริงของเครื่อง | เครื่องบลู | PASS เมื่อมี env `OneDrive` (เทสต์ข้ามเองถ้าไม่มี; กรณีจำลองด้วย fake environment รันทุกครั้ง) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน | ทำแล้ว | รอบ 2: 0 warning, เทสต์ 63/63 (รอบแรก 54/54) |
| 2 ฆ่า 20 รอบ ไม่หาย + integrity_check | ทำแล้ว | `KillAndLockTests.Twenty_random_kills_lose_no_acknowledged_event_and_leave_a_sound_file` + เทสต์ gate ก่อน/หลัง commit (ก่อน commit = ไม่บันทึก, หลัง commit = บันทึกแม้ไม่มี ACK) |
| 3 migrate v1→v2 ข้อมูลครบ + มีไฟล์สำรอง | ทำแล้ว | `MigrationAndOpenTests.Migrating_v1_to_v2_keeps_all_data_and_writes_a_backup_first` (ขั้นทดสอบ 1→2 เพิ่มคอลัมน์+ตาราง; `.bak-1` เป็นไฟล์เดียว รุ่น 1 ข้อมูลครบ integrity ok) + ขั้นที่ล้มถูก rollback และไฟล์ยังเป็น v1 |
| 4 นำเข้า CV ซ้ำ: แทร็กปักหมุดครบ, Human ไม่เปลี่ยน, pts_sha256 ต่าง → ปฏิเสธทั้งชุด | ทำแล้ว | `CvImportTests.Importing_twice_keeps_pinned_tracks_whole_and_human_rows_unchanged` (นำเข้า 3 รอบ), `A_run_whose_pts_sha256_differs_is_refused_whole_and_nothing_changes` + เทสต์ width/frames/video/contract/status/decoded/ชนิดคอลัมน์/นอก frames_done, cancelled แทนเฉพาะ frames_done, event inferred → UNKNOWN + คิว |
| 5 สองโปรเซส → error ชัดเจน ไม่ใช่ไฟล์เสีย | ทำแล้ว | `KillAndLockTests.A_second_process_gets_ST_LOCKED_and_the_file_stays_sound` (ทั้งสองทิศ มีข้อความไทย/อังกฤษ integrity ok หลังปิด) + ผู้ถือถูกฆ่าแล้วเปิดต่อได้ |

## Dependency ใหม่ (อยู่ใน docs/licenses.md แล้ว)
- Microsoft.Data.Sqlite 10.0.15 (MIT) → SQLitePCLRaw 2.1.13 (Apache-2.0, SQLite = public domain) **SQLite ที่โหลดจริง = 3.53.3** ผ่านเกณฑ์ ≥ 3.51.3 (เทสต์ `Loaded_sqlite_meets_the_wal_reset_fix_version`)
- Parquet.Net 6.1.0 (MIT) → CommunityToolkit.HighPerformance 8.4.2 (MIT), K4os.Compression.LZ4 1.3.8 (MIT), Microsoft.IO.RecyclableMemoryStream 3.0.1 (MIT), Snappier 1.3.1 (BSD-3-Clause), ZstdSharp.Port 0.8.8 (MIT) ทั้งหมดเป็น managed ไม่มี native

## สิ่งที่ชั้นแอปต้องทำ (T05m/T15/T07)
- **T05m** สร้าง `VerifiedVideo` (มีสิทธิ์ internal แล้ว) หลัง `VerifyVideoIdAsync` (SHA-256 เต็มไฟล์) จาก `VideoInfo` และใส่ `DecodedFrameCount` เมื่อรัน `VerifyDecodedFrameCountAsync` แล้ว ไม่งั้นให้เป็น UNKNOWN (ผล CV ที่ถูกยกเลิกจะนำเข้าไม่ได้จนกว่าแอปจะ decode ครบ เพราะ manifest ของรันที่ยกเลิกมี `decoded_frame_count = null`)
- **Desktop/T05** เอา `StorageErrorText.Thai/English` ไปใส่ resx และแสดงคำเตือนเมื่อ `ProjectStore.Location.Kind == Unknown`
- **T15** เรียก `ImportCvRunAsync` นอก UI thread

## ข้อที่ต่างจากแคปซูล / ความเสี่ยงที่ยังเปิดอยู่
- Red-first ทำไม่ครบ: เขียนโค้ดก่อนเทสต์ในรอบเดียวกัน ชดเชยด้วย mutation check 2 จุด (ด้านบน)
- `src/Sptb.Desktop/packages.lock.json` เปลี่ยน (นอกรายการไฟล์ที่อนุญาต เหตุผลด้านบน)
- ไม่นำเข้า `detections/` (domain ไม่มี entity นี้) อ่านเฉพาะ tracks/teams/ball
- การนำเข้า CV อ่านทุก part เข้าหน่วยความจำก่อนเขียน ครึ่งเกม 22 คน ≈ 1.5 ล้านจุด คาดว่าใช้ RAM ราว 100–200 MB (ยังไม่ได้วัด: NOT RUN)
- Undo/Redo ครอบคลุมเฉพาะคำสั่ง Event ส่วนการแก้แทร็กและการนำเข้าเขียน audit แต่ undo ไม่ได้
- การนำเข้าตั้ง/ล้างธง `needs_review` บนแถวของแทร็กที่ปักหมุด (เป็นธงของระบบ ไม่ใช่ค่าที่คนใส่) จุดและตัวตนไม่ถูกแตะ
- การตรวจ OneDrive ลอกจาก v2: client sync ที่ไม่ใช้ชื่อโฟลเดอร์มาตรฐานและไม่ใช้ Cloud Filter ยังหลุดได้ (ข้อจำกัดเดิมของ v2)
- ไม่ได้ลอก StatementGuard ของ v2 (API สาธารณะไม่เปิด SQL ให้ใคร) และ backup หลายรุ่น (มีแค่สำรองก่อน migrate)

## คำถามถึง Claude/บลู
- ไม่มีคำถามค้าง

## งานถัดไปที่ทำได้
1. รีวิวแยก T06 แล้วให้บลูสั่ง merge
2. T05m เพิ่มการสร้าง `VerifiedVideo`; T07/T08 ใช้ `ProjectStore` ได้เลย

---

# Handoff — 2026-12-02 — T00 — Claude Opus 5.5

## ทำแล้ว
- `src/Sptb.Media/Playback/IVideoPlayer.cs` + `VideoTypes.cs`: API ตัวเล่นวิดีโอที่ T05m กับ T05 ใช้ร่วมกัน ส่งภาพออกเป็นบัฟเฟอร์ BGRA32 เพราะ Media ใช้ WPF ไม่ได้
- `docs/contracts/domain-v1.md`:
  - ชนิดพื้นฐาน `Known<T>`/`UnknownReason`/`Source` และพิกัดสนาม
  - entity ทั้งหมด และกติกาของ Event
  - กติกานำเข้า CV ซ้ำโดยคนชนะ CV
- `docs/contracts/cv-io-v1.md`:
  - คำสั่ง, ค่าตั้ง และนิยามหมายเลขเฟรม (ต้องเทียบจำนวนเฟรมกับแอปก่อนนำเข้า)
  - ข้อความ JSON Lines, การยกเลิก และรหัสออก 0/1/2/64
  - คอลัมน์ Parquet, manifest และ `--resume`
- `docs/specs/tagging-and-gamepad.md`:
  - เทมเพลต 3 ระดับพร้อมรายการปุ่ม และ lead/lag
  - กติกาตำแหน่ง (F-08 + การเติมด้วย CV ตามแนว v2 §5c)
  - ผังคีย์บอร์ดและจอย XInput 20 ปุ่ม, ป้ายคีย์ และเกณฑ์สำหรับ T08/T09/T10
- แก้แคปซูล T05/T05m ให้ชี้ไปที่ API นี้

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Media/Playback/IVideoPlayer.cs`, `src/Sptb.Media/Playback/VideoTypes.cs`
- `docs/contracts/domain-v1.md`, `docs/contracts/cv-io-v1.md`, `docs/specs/tagging-and-gamepad.md`
- `docs/plan/capsules/T05.md`, `docs/plan/capsules/T05m.md`, `docs/plan/handoffs/core.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `scripts/verify.ps1` หลังเพิ่ม interface | เครื่องบลู | PASS (Debug+Release 0 warning, test 3/3) |

## เกณฑ์ผ่าน
T00 ไม่มีแคปซูลแยก เกณฑ์คือสัญญาต้องครอบคลุมสิ่งที่ T05m/T05/T06/T13 อ้างถึง และต้องผ่านการรีวิวแยกก่อน merge

## คำถามถึงบลู
- Q3 ยังค้าง (จอย PlayStation): สเปกนี้รองรับเฉพาะ XInput ไปก่อน

## งานถัดไปที่ทำได้
1. T06 และ T13 เริ่มได้หลัง T00 merge

# Handoff — 2026-11-27 — T01 (fix wave 1) — Gemini 4 Neon (High)

## ทำแล้ว
- แก้ `scripts/verify.ps1` เปลี่ยน `Write-Error` ทั้ง 2 จุด (ตอนไม่พบ `dotnet` และตอนไม่พบ SDK `10.0.401`) เป็น `[Console]::Error.WriteLine(...)` เพื่อไม่ให้ `$ErrorActionPreference = "Stop"` โยน error จนจบด้วย exit `1` ก่อนถึง `exit 2`
- ตรวจสอบแล้วว่า `scripts/verify.ps1` เป็น ASCII ล้วน (0 non-ASCII bytes)

## ไฟล์ที่เปลี่ยน
- `scripts/verify.ps1`
- `docs/plan/handoffs/core.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| ตรวจ byte `> 127` ใน `scripts/verify.ps1` | Win11 (worktree `t01`) | **PASS** — `Non-ASCII bytes: 0` |
| ตั้ง `SPTB_DOTNET=C:\nonexistent\dotnet.exe` และ `LOCALAPPDATA=<empty temp dir>` แล้วรัน `powershell.exe -NoProfile -File C:\SPTRACKBALL_WT\t01\scripts\verify.ps1` (ทั้งกรณีมี `C:\Program Files\dotnet\dotnet.exe` บน `PATH` และกรณีไม่มี `dotnet` บน `PATH`) | Win11 (worktree `t01`) | **PASS** — ได้ `ExitCode=2` ทั้งสองกรณี พร้อมข้อความแจ้งเตือนทาง stderr |
| `powershell -NoProfile -File C:\SPTRACKBALL_WT\t01\scripts\verify.ps1` (สภาพแวดล้อมปกติ) | Win11 (worktree `t01`) | **PASS** — `ExitCode=0` (`VERIFY PASSED`, Debug 0 warnings, Release 0 warnings, Test 3/3 passed; log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261127-095643.log`) |

## งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ fix wave 1 และ merge `task/t01-skeleton` เข้า `main`

---

# Handoff — 2026-11-27 — T01 — Anti-Gravity (Neon slot)

## ทำแล้ว
- สร้างไฟล์ตั้งค่าบิลด์และแพ็กเกจ: `global.json` (ปักหมุด SDK `10.0.401`, `rollForward: disable`), `Directory.Build.props` (`net10.0`, `Nullable=enable`, `TreatWarningsAsErrors=true`, `Deterministic=true`, `RestorePackagesWithLockFile=true`, `AnalysisMode=Recommended`, `AnalysisModeSecurity=All`, `NuGetAudit=true`, `NuGetAuditMode=direct`, ยกเว้น NU1901–NU1904 และ NU1603 จาก warnings-as-errors), `NuGet.Config` (เฉพาะ `nuget.org` พร้อม `packageSourceMapping`), และ `tests/.editorconfig` (คัดลอกกฎผ่อนปรนสำหรับโค้ดเทสต์จาก SportScout v2)
- สร้าง `SPTRACKBALL.slnx` พร้อม 7 โปรเจกต์ใน `src/` และ 1 โปรเจกต์เทสต์ใน `tests/`:
  - `Sptb.Domain` (ไม่อ้างอิงโปรเจกต์อื่น) + `AssemblyMarker.cs`
  - `Sptb.Storage`, `Sptb.Analytics`, `Sptb.Input`, `Sptb.Media`, `Sptb.CvHost` (อ้างอิงเฉพาะ `Sptb.Domain`) + `AssemblyMarker.cs`
  - `Sptb.Desktop` (`WinExe`, `net10.0-windows`, `UseWPF=true`, `AssemblyName=SPTRACKBALL`, อ้างอิงไลบรารีทั้ง 6 ตัว) พร้อม `App.xaml(.cs)`, `MainWindow.xaml(.cs)` ที่ผูก `Title` กับ resource สองภาษา (`Resources/Strings.resx` และ `Resources/Strings.th.resx`) และใส่ `AutomationProperties.AutomationId` (`MainWindow`, `MainRoot`)
  - `Sptb.Foundation.Tests` (xUnit + `BoundaryTests.cs` ตรวจขอบเขตชั้นสถาปัตยกรรม, การห้าม WPF/WinForms/WinUI ในไลบรารี/เทสต์, allowlist ของ `PackageReference`, และตรวจ cycle ด้วย DFS โดยไม่สแกน `spikes/`)
- สร้าง `packages.lock.json` ครบทั้ง 8 โปรเจกต์จากการ restore เริ่มต้น
- ทดสอบ Red-first โดยเพิ่ม `ProjectReference` ผิดทิศจาก `Sptb.Domain` → `Sptb.Storage` ชั่วคราว แล้วรันเทสต์จนเห็นผลล้มทั้งการตรวจขอบเขตและ cycle detection จากนั้นย้อนกลับและรัน `restore --force-evaluate`
- สร้าง `scripts/verify.ps1` (ASCII/อังกฤษล้วน) และรันตรวจสอบจนเสร็จสิ้น (exit 0, 0 warnings)
- ทดลองเปิด `src/Sptb.Desktop/bin/Debug/net10.0-windows/SPTRACKBALL.exe` ตรวจชื่อหน้าต่าง `SPTRACKBALL` และจับภาพหน้าต่างไปที่ `C:\SPTRACKBALL\data\reports\T01\window.png`
- เขียน `README.md` และเพิ่มแถวไลเซนส์ของแพ็กเกจเทสต์ 3 ตัวท้ายตารางใน `docs/licenses.md`

## ไฟล์ที่เปลี่ยน
- `global.json`, `Directory.Build.props`, `NuGet.Config`, `SPTRACKBALL.slnx`
- `tests/.editorconfig`
- `src/Sptb.Domain/Sptb.Domain.csproj`, `src/Sptb.Domain/AssemblyMarker.cs`, `src/Sptb.Domain/packages.lock.json`
- `src/Sptb.Storage/Sptb.Storage.csproj`, `src/Sptb.Storage/AssemblyMarker.cs`, `src/Sptb.Storage/packages.lock.json`
- `src/Sptb.Analytics/Sptb.Analytics.csproj`, `src/Sptb.Analytics/AssemblyMarker.cs`, `src/Sptb.Analytics/packages.lock.json`
- `src/Sptb.Input/Sptb.Input.csproj`, `src/Sptb.Input/AssemblyMarker.cs`, `src/Sptb.Input/packages.lock.json`
- `src/Sptb.Media/Sptb.Media.csproj`, `src/Sptb.Media/AssemblyMarker.cs`, `src/Sptb.Media/packages.lock.json`
- `src/Sptb.CvHost/Sptb.CvHost.csproj`, `src/Sptb.CvHost/AssemblyMarker.cs`, `src/Sptb.CvHost/packages.lock.json`
- `src/Sptb.Desktop/Sptb.Desktop.csproj`, `App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `Resources/Strings.cs`, `Resources/Strings.resx`, `Resources/Strings.th.resx`, `packages.lock.json`
- `tests/Sptb.Foundation.Tests/Sptb.Foundation.Tests.csproj`, `BoundaryTests.cs`, `packages.lock.json`
- `scripts/verify.ps1`
- `README.md`, `docs/licenses.md`, `docs/plan/handoffs/core.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `%LOCALAPPDATA%\SportScoutTools\dotnet\dotnet.exe restore SPTRACKBALL.slnx` | Win11 (worktree `t01`) | PASS (สร้าง `packages.lock.json` ครบ 8 โปรเจกต์) |
| Red-first: เพิ่ม `Sptb.Domain -> Sptb.Storage` แล้วรัน `dotnet test tests\Sptb.Foundation.Tests\Sptb.Foundation.Tests.csproj --no-restore` | Win11 (worktree `t01`) | PASS ตามคาดหมายของขั้น Red-first (Failed: 2, Passed: 1, Total: 3) |
| `%LOCALAPPDATA%\SportScoutTools\dotnet\dotnet.exe restore SPTRACKBALL.slnx --force-evaluate` (หลังย้อนคืน) | Win11 (worktree `t01`) | PASS |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 (worktree `t01`) | PASS (exit 0, Debug 0 warnings, Release 0 warnings, Test 3/3 passed) |
| เปิด `src/Sptb.Desktop/bin/Debug/net10.0-windows/SPTRACKBALL.exe` และปิดหน้าต่าง | Win11 (worktree `t01`) | PASS (`MainWindowTitle=SPTRACKBALL`, `Rect=1280x800`, `CleanExit=True`) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | ทำแล้ว | `powershell -NoProfile -File scripts/verify.ps1` จบด้วย exit code `0`, log ที่ `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261127-022608.log` (ดู 20 บรรทัดสุดท้ายด้านล่าง) |
| 2 | ทำแล้ว | ผล Red-first: `BoundaryTests.Project_reference_graph_is_acyclic_across_src_and_tests` ล้มด้วย `Dependency cycle detected at Sptb.Domain` และ `BoundaryTests.Source_projects_obey_layer_boundaries_and_ui_isolation` ล้มด้วย `Assert.Empty() Failure: Collection was not empty / Collection: ["Sptb.Storage"]` (`Failed: 2, Passed: 1, Total: 3`) หลังย้อนกลับรัน `verify.ps1` ผ่าน 3/3 |
| 3 | ทำแล้ว | รัน `SPTRACKBALL.exe` ได้ `MainWindowTitle=SPTRACKBALL`, `HasWindowHandle=True`, `CleanExit=True` และบันทึกภาพหน้าต่างไว้ที่ `C:\SPTRACKBALL\data\reports\T01\window.png` (`1280x800`) |
| 4 | ทำแล้ว | `Build Debug` (`0 Warning(s), 0 Error(s)`) และ `Build Release` (`0 Warning(s), 0 Error(s)`) |
| 5 | ทำแล้ว | commit `packages.lock.json` ครบทั้ง 8 โปรเจกต์ และ `scripts/verify.ps1` ใช้คำสั่ง `restore ... --locked-mode` |

### 20 บรรทัดสุดท้ายของ verify log
```text
  Sptb.Foundation.Tests -> C:\SPTRACKBALL_WT\t01\tests\Sptb.Foundation.Tests\bin\Release\net10.0\Sptb.Foundation.Tests.dll
  Sptb.Storage -> C:\SPTRACKBALL_WT\t01\src\Sptb.Storage\bin\Release\net10.0\Sptb.Storage.dll
  Sptb.Input -> C:\SPTRACKBALL_WT\t01\src\Sptb.Input\bin\Release\net10.0\Sptb.Input.dll
  Sptb.Media -> C:\SPTRACKBALL_WT\t01\src\Sptb.Media\bin\Release\net10.0\Sptb.Media.dll
  Sptb.CvHost -> C:\SPTRACKBALL_WT\t01\src\Sptb.CvHost\bin\Release\net10.0\Sptb.CvHost.dll
  Sptb.Analytics -> C:\SPTRACKBALL_WT\t01\src\Sptb.Analytics\bin\Release\net10.0\Sptb.Analytics.dll
  Sptb.Desktop -> C:\SPTRACKBALL_WT\t01\src\Sptb.Desktop\bin\Release\net10.0-windows\SPTRACKBALL.dll

Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:07.24
=== Test Release ===
Command: C:\Users\sport\AppData\Local\SportScoutTools\dotnet\dotnet.exe test C:\SPTRACKBALL_WT\t01\SPTRACKBALL.slnx -c Release --no-build --no-restore
Test run for C:\SPTRACKBALL_WT\t01\tests\Sptb.Foundation.Tests\bin\Release\net10.0\Sptb.Foundation.Tests.dll (.NETCoreApp,Version=v10.0)
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 356 ms - Sptb.Foundation.Tests.dll (net10.0)
VERIFY PASSED
```

### ผลรัน Red-first (ก่อนย้อนกลับ)
```text
[xUnit.net 00:00:01.93]     Sptb.Foundation.Tests.BoundaryTests.Project_reference_graph_is_acyclic_across_src_and_tests [FAIL]
[xUnit.net 00:00:01.99]     Sptb.Foundation.Tests.BoundaryTests.Source_projects_obey_layer_boundaries_and_ui_isolation [FAIL]
  Failed Sptb.Foundation.Tests.BoundaryTests.Project_reference_graph_is_acyclic_across_src_and_tests [425 ms]
  Error Message:
   Dependency cycle detected at Sptb.Domain
  Failed Sptb.Foundation.Tests.BoundaryTests.Source_projects_obey_layer_boundaries_and_ui_isolation [59 ms]
  Error Message:
   Assert.Empty() Failure: Collection was not empty
Collection: ["Sptb.Storage"]
Failed!  - Failed:     2, Passed:     1, Skipped:     0, Total:     3, Duration: 504 ms - Sptb.Foundation.Tests.dll (net10.0)
```

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- `Microsoft.NET.Test.Sdk` `17.14.1` (MIT) — บันทึกใน `docs/licenses.md` แล้ว
- `xunit` `2.9.3` (Apache-2.0) — บันทึกใน `docs/licenses.md` แล้ว
- `xunit.runner.visualstudio` `3.1.5` (Apache-2.0) — บันทึกใน `docs/licenses.md` แล้ว

## คำถามถึง Claude/บลู
- ไม่มี

## งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ T01 และ merge เข้า `main` ก่อนเริ่มงานที่พึ่งพา T01 (T05, T06)

