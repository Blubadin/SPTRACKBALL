# Handoffs — lane core (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-02 — T06 — Claude Opus 5.5 — WIP (paused)

**สถานะ: หยุดชั่วคราวตามที่บลูสั่ง (WIP commit บน `task/t06-storage`) ยังไม่ได้รัน verify.ps1 / ยังไม่ได้รันเทสต์ (NOT RUN: หยุดก่อน) โซลูชันยัง build ไม่ผ่านทั้งชุด เพราะ FaultHelper ยังไม่มี Program.cs**

## ทำแล้ว
- `src/Sptb.Domain`: `Known<T>`/`UnknownReason`/`Source`, `VideoId`, `FrameSpan`, `PitchPoint`/`ImagePoint`/`ImageBox` (IoU), `Rgb`, `LabColour`, entity ทั้งหมดของ domain-v1 §4, `VerifiedVideo` (constructor เป็น internal; `InternalsVisibleTo` ให้ Sptb.Media และ Sptb.Storage.Tests เท่านั้น) — build ผ่าน 0 warning
- `src/Sptb.Storage` (build ผ่าน 0 warning ตอนลองครั้งล่าสุด):
  - แพ็กเกจ `Microsoft.Data.Sqlite` 10.0.15 และ `Parquet.Net` 6.1.0 + lock files (Desktop lock เปลี่ยนตามเพราะอ้าง Storage)
  - `Sqlite/`: ProjectDatabase (WAL, synchronous=FULL, foreign_keys, BEGIN IMMEDIATE, ผลเขียน 3 แบบ, precheck แบบ read-only, migration ทีละขั้นใน transaction + สำรอง `<name>.sptb.bak-<ver>` ผ่าน backup API + integrity_check), ProjectLock, StorageLocationPolicy (ลอกจาก v2), SqliteVersionPolicy, AtomicFile, Sql helpers
  - `Schema/Migrations/0001_initial.sql` (ทุกตารางของ domain-v1 + audit_entries, relocation_queue, track_identity_proposals; CHECK ให้ค่า Known ต้องมีค่าหรือเหตุผล UNKNOWN อย่างใดอย่างหนึ่ง)
  - `ProjectStore` (public API): Create/Open, BindVideo(VerifiedVideo), Save/List ของ entity อื่น, Event Create/Edit/Delete (กันส่งซ้ำด้วย CommandId) + Undo/Redo ตาม UndoGroupId, ImportCvRunAsync (ตรวจ manifest/video/decoded count/parts ก่อนเขียน แล้วเขียนใน transaction เดียว; ปักหมุด, IoU proposal/ธงต้องตรวจ, ตำแหน่ง inferred ที่อ้างแทร็กที่ถูกแทนที่ → UNKNOWN + คิว), human edit (SetTrackPoint/SetTrackIdentity/PinTrack)
  - `StorageErrorCodes` + `StorageErrorText` (ข้อความไทย/อังกฤษสำหรับ OneDrive/ไดรฟ์เครือข่าย/เปิดซ้ำ)
- `tests/Sptb.Storage.Tests`: csproj, TestKit (temp folder, seed, ตัวเขียน CV run สังเคราะห์ด้วย Parquet.Net), DomainTests, ProjectStoreTests (ยังไม่ได้รัน)
- `SPTRACKBALL.slnx` เพิ่ม 2 โปรเจกต์เทสต์

## ยังเหลือ
1. `tests/Sptb.Storage.Tests/FaultHelper/Program.cs` (โหมด `events` เขียน Event ทีละรายการแล้วพิมพ์ `ACK <id>`, โหมด `gate` pre/post-commit ผ่าน `ProjectDatabase.BeforeCommit/AfterCommit`, โหมด `hold` ถือโปรเจกต์ค้าง)
2. เทสต์: KillTests (เกณฑ์ 2: ฆ่า 20 รอบ, ACK ทุกตัวต้องอยู่, integrity_check ok), MigrationTests (เกณฑ์ 3: plan ทดสอบ 1→2 + ไฟล์ .bak-1), CvImportTests (เกณฑ์ 4: นำเข้า 2 รอบ, แทร็กปักหมุด/แถว Human ไม่เปลี่ยน, pts_sha256 ต่าง → ปฏิเสธทั้งชุด; + cancelled/decoded/width), OpenSafetyTests (เกณฑ์ 5 สองโปรเซส → ST-LOCKED; OneDrive/UNC ด้วย fake env → ปฏิเสธ; schema ใหม่กว่า/ไม่ใช่โปรเจกต์)
3. `tests/Sptb.Foundation.Tests/BoundaryTests.cs`: อนุญาต PackageReference `Microsoft.Data.Sqlite` + `Parquet.Net` เฉพาะ Sptb.Storage (ตอนนี้เทสต์นี้จะล้ม)
4. `docs/licenses.md`: เพิ่มแถว Microsoft.Data.Sqlite(.Core) 10.0.15 MIT, SQLitePCLRaw.* 2.1.13 Apache-2.0 (SQLite = public domain), Parquet.Net 6.1.0 MIT, CommunityToolkit.HighPerformance 8.4.2 MIT, K4os.Compression.LZ4 1.3.8 MIT, Microsoft.IO.RecyclableMemoryStream 3.0.1 MIT, Snappier 1.3.1 BSD-3-Clause, ZstdSharp.Port 0.8.8 MIT
5. รายงานรุ่น SQLite จริงที่ bundle มากับ SQLitePCLRaw 2.1.13 เทียบเกณฑ์ ≥ 3.51.3 (ยังไม่ได้วัด)
6. รัน `scripts/verify.ps1` (ต้อง 0 warning), mutation check เล็กน้อยเพื่อยืนยันว่าเทสต์จับบั๊กได้ (red-first ทำไม่ครบ: เขียนโค้ดก่อนเทสต์ ต้องรายงานตรง ๆ), เขียน handoff ฉบับเต็มแทนข้อความ WIP นี้

## ขั้นถัดไปที่ต้องทำทันที
เขียน `tests/Sptb.Storage.Tests/FaultHelper/Program.cs` แล้ว build ทั้งโซลูชันด้วย `%LOCALAPPDATA%\SportScoutTools\dotnet\dotnet.exe build SPTRACKBALL.slnx` (dotnet บน PATH ไม่มี SDK 10.0.401) และแก้ error/analyzer ที่เจอ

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

