# 07: ของที่ใช้ซ้ำได้จาก SportScout v2 (สำรวจเมื่อ 2 ธ.ค. 2026)

v2 อยู่ที่ `C:\dev\SportScout` และเป็นแบบ**อ่านอย่างเดียว** path ทั้งหมดในไฟล์นี้นับจากโฟลเดอร์นั้น ผู้ช่วยเปิดอ่านทุกไฟล์ที่ระบุแล้ว และ Claude สุ่มตรวจแล้วว่ามีอยู่จริง

**ไลเซนส์ของ v2:** ไม่ได้ระบุ (ไม่มีไฟล์ LICENSE) แต่เป็นโค้ดของบลูเอง จึงลอกได้ เวลาลอกให้เปลี่ยน namespace และเขียนที่มาไว้ในคอมเมนต์หัวไฟล์ ส่วนฟอนต์ Inter และ Noto Sans Thai ของ v2 เป็น SIL OFL

## T05 Shell / ธีม / ภาษา
| v2 | ใช้ยังไง |
|---|---|
| `src/SportScout.Design/Themes/Tokens.{Shared,Dark,Light,HighContrast}.xaml` | ลอกแล้วแก้: เพิ่ม token สีทีม A/B และเลือกฟอนต์ไทย พร้อมเทสต์ว่าทุกธีมมี key ครบเท่ากัน |
| `src/SportScout.Design/ThemeManager.cs` | ลอกแนวทาง: แยกตัวตัดสินธีมให้ทดสอบได้ และสลับ dictionary ตอนรันผ่าน DynamicResource |
| `tests/SportScout.Design.Tests/{ContrastSpec,ContrastTests,TokenTests,ThaiTextTests}.cs` | ลอก: ตัวอักษรต้องเปรียบต่าง ≥ 4.5:1 ส่วนที่ไม่ใช่ตัวอักษร ≥ 3:1 และมีเทสต์สระ/วรรณยุกต์ไทยถูกตัด |
| `src/SportScout.Presentation/Mvvm/{ObservableObject,RelayCommand}.cs` | ลอก |
| `src/SportScout.Presentation/Resources/AppText*.resx`, `AppText.cs`, `UiFormat.cs` + `tests/.../Shell/TextResourceTests.cs` | ลอกแนวทาง: ทั้งสองภาษาต้องมี key และ placeholder ตรงกัน และห้ามมีข้อความฝังใน XAML |
| `src/SportScout.Desktop/Platform/WpfLanguageSwitcher.cs` | ไอเดียเท่านั้น เพราะ v2 รีสตาร์ตแอปเพื่อสลับภาษา ส่วนเราต้องสลับได้ทันที |
| `docs/testing/automation-ids.md`, `Navigation/AutomationIds.cs`, `tests/.../Shell/AutomationIdPolicyTests.cs` | ลอก: ตั้งชื่อแบบ `Area.Part` เก็บค่าคงที่ในคลาสเดียว และมีเทสต์สแกน XAML |
| `MainWindow.xaml`, `Shell/ShellViewModel.cs`, `Navigation/ShellShortcuts.cs` | ไอเดีย: แถบสถานะและลำดับ Tab ส่วนของเราใช้แถบหน้างานด้านล่างกับ Shift+1…6 |

## T05m ตัวเล่นวิดีโอ
| v2 | ใช้ยังไง |
|---|---|
| `src/SportScout.Media/FrameIndexBuilder.cs`, `VideoFrameIndex.cs` | ลอก logic: index จาก PTS ของ packet, กรอง packet ที่ discard, ห้ามเดาค่าเมื่อไม่รู้ และเวลาคิดจาก PTS × timebase เสมอ **เปลี่ยนจาก ffprobe เป็นการอ่าน packet ด้วย FFmpeg.AutoGen** |
| `src/SportScout.Media/FrameTimingClassifier.cs` | ลอกตามเดิม: แยก CFR/VFR จาก PTS |
| `src/SportScout.Media/FileFrameIndexGuard.cs`, `docs/contracts/frame-identity.md` | ลอกแนวทาง: ตรวจว่า index ตรงกับไฟล์ (hash, stream, จำนวนเฟรม, timebase) |
| `src/SportScout.Media/LetterboxMapper.cs`, `docs/contracts/court-frame.md` | ลอก: แปลงพิกัดภาพ ↔ พิกัดจอ ใช้กับชั้นวาดทับใน T05 |
| `src/SportScout.Desktop/Video/VideoSurface.cs` และ README | ลอกหน้าตา API (`FrameShown(index, pts)`) และกฎ "ถ้าถอยไปใช้ทางสำรองต้องแสดงให้เห็น ห้ามเงียบ" |
| `tests/SportScout.Media.Tests/`, `tests/SportScout.Media.Harness/` | ไอเดีย: คลิปสังเคราะห์ที่มีแถบเลขเฟรม แล้วอ่านกลับจากจอ |
| `docs/adr/0003-video-presentation-path.md`, `evidence/S1/README.md` | อ่านเพื่อดูตัวเลขอ้างอิง: seek p95 ราว 256–614 ms และพบว่า MF ปัดเวลาใหม่หลัง seek |

## T06 ฐานข้อมูล
| v2 | ใช้ยังไง |
|---|---|
| `docs/contracts/sqlite-store.md`, `src/SportScout.Storage/Sqlite/ProjectDatabase.cs` | ลอกแนวทาง: `BEGIN IMMEDIATE`, WAL, `synchronous=FULL`, busy timeout ที่ต้องตั้งใหม่ทุก statement และผลการเขียน 3 แบบ (สำเร็จ / ล้ม / ไม่รู้) |
| `src/SportScout.Storage/Sqlite/ProjectLock.cs` | ลอก: ไฟล์ `.lock` ข้างไฟล์โปรเจกต์ กันการเปิดซ้ำ |
| `ProjectIntegrity.cs`, `SqliteVersionPolicy.cs`, `StorageLocationPolicy.cs` | ลอกแนวทาง: quick-check ก่อนเขียน, รุ่น SQLite ≥ 3.51.3 และ**ปฏิเสธการเก็บโปรเจกต์ใน OneDrive หรือไดรฟ์เครือข่าย** (เครื่องบลูใช้ OneDrive) |
| `Migrations/SchemaMigrationRunner.cs`, `ProjectBackupService.cs` | ลอกแนวทาง: สำรองก่อน migrate และใช้ทั้ง `application_id` และ `user_version` |
| `tests/SportScout.Storage.FaultHelper/Program.cs`, `tests/.../Storage/Faults/{KillBeforeCommit,KillAfterCommit,RandomKillAndTruncation,DiskFullFault}Tests.cs`, `docs/contracts/storage-recovery.md` | ลอกชุดเทสต์ฆ่าโปรเซส: kill ที่จุดก่อนและหลัง commit, ตัดท้าย WAL และจำลองดิสก์เต็ม ใช้เป็นแบบของเกณฑ์ "ปิดกลางคันไม่หาย" |
| `Ledger/CommandLedger.cs`, `docs/contracts/command-ledger.md` | ไอเดีย: ใช้ทำ AuditLog / undo |
| `docs/contracts/tracking-run-store.md`, `TrackingRunStoreBackupTests.cs` | ไอเดีย: เก็บผล CV เป็นไฟล์ chunk แยกจาก SQLite และสำรองพร้อมกัน |
| `src/SportScout.EngineHost/Startup/AtomicFile.cs` | ลอก: เขียนไฟล์แบบ atomic |

## T00 สเปกแท็ก/จอย
| v2 | ใช้ยังไง |
|---|---|
| `docs/plan/specs/input-keyboard-gamepad.md` | ลอกแล้วแก้: คีย์บอร์ดกับจอยใช้คำสั่งชุดเดียวกัน, แยกร่างกับยืนยัน, ผังปุ่มเริ่มต้น (§3), ล้อเลือกแบบกดค้าง (§2), คำใบ้ปุ่มบนจอ (§5d) และกติกา lead/lag (§5c) ว่าคนกดช้าราว 0.5–2 วินาที ถ้าหาจุดสัมผัสไม่เจอให้เป็น UNKNOWN |
| `docs/contracts/gamepad-profiles.md`, `Input/Pad/*`, `GamepadPoller.cs`, `Desktop/Input/XInputNative.cs` | ลอกแล้วแก้: XInput ผ่าน `xinput1_4.dll`, deadzone 0.18, เสียบ/ถอดจอยระหว่างใช้งานได้, เปลี่ยนผังปุ่มเองได้ และกดค้างซ้ำได้ (350 ms แล้วทุก 70 ms) |
| `docs/plan/ref/spike-windows-gaming-input-2026-11.md` | ใช้ข้อสรุป: เริ่มที่ XInput ก่อน ส่วนจอย PS ยังไม่ได้ลองกับเครื่องจริง (เกี่ยวกับ Q3) |
| `Input/Hints/*`, `Desktop/Shell/GamepadTestWindow.xaml` | ไอเดีย: แผงผังปุ่มบนจอ และหน้าทดสอบจอย |
| `docs/plan/specs/sport-vocabulary.md`, `docs/contracts/time-quality.md` | ไอเดีย: ทำคำศัพท์เหตุการณ์แบบมีรุ่น และระดับคุณภาพของเวลา |

## T13 / T14 CV
| v2 | ใช้ยังไง |
|---|---|
| `src/SportScout.Workers.Cv/Program.cs`, `docs/contracts/worker-protocol.md` | ลอกรูปแบบ protocol: บรรทัด JSON แบบ started/progress/completed/failed/cancelled, ส่ง `cancel` ทาง stdin, รหัสออก 0/1/2/64 และการรีสตาร์ตโดยไม่ commit ซ้ำ (v2 เป็น .NET ของเราเป็น Python) |
| `src/SportScout.Workers.Cv/Video/ChildProcessJob.cs` | ลอกไอเดียใช้ใน T15: ใช้ Windows Job Object แบบ kill-on-close กันโปรเซสลูกค้าง |
| `Workers.Cv/Players/Yolox.cs`, `docs/plan/demo/licenses.md` | ไอเดีย: v2 ใช้ YOLOX + DirectML เหมือนเรา แต่ tracker ง่ายเกินไป ส่วนรูปแบบบัญชีไลเซนส์เอามาใช้ได้ |
| v2 ไม่มีโค้ดแยกทีมจากสี | T14 ต้องเขียนเอง |

## งานวิศวกรรม
| v2 | ใช้ยังไง |
|---|---|
| `scripts/scan-foundation.ps1` | ลอก: ทำให้ล้มเมื่อมีไบนารี (.mp4/.onnx/.pt/.zip หรือใหญ่เกิน 5 MB) หรือข้อมูลลับหลุดเข้า git (กฎข้อ 9) |
| `scripts/verify.ps1` | ไอเดีย: `MSBUILDDISABLENODEREUSE`, ล็อกตอนรันเทสต์หน้าต่าง และตัวเลือก `-UnitOnly` |
| `.claude/skills/sportscout-evidence/SKILL.md` | ลอกรูปแบบหลักฐาน: `manifest.json` ที่มี commit, สภาพเครื่อง, SHA-256 ของ input/output และคำ PASS/FAIL/NOT RUN |
| `scripts/premerge-check.ps1` | ไอเดีย: ลอง merge ใน worktree ชั่วคราวก่อน แล้วรันเทสต์ ใช้ตอนมีหลายงานคู่ขนาน |

## ห้ามลอก
- **ทางที่เรียก ffmpeg.exe เป็นโปรเซสลูก:** `VideoPlayer.cs`, `FfmpegFrameSession.cs`, `ProcessRunner.cs`, `ProxyVideoBuilder.cs`, `ThumbnailStripBuilder.cs` และทางสำรองใน `VideoSurface` ผิดกฎข้อ 12 ของเรา
- **เครื่องมือ ffmpeg แบบ GPL** ใน `benchmarks/s1-video/`
- **น้ำหนัก TrackNetV3:** ไม่รู้เงื่อนไขข้อมูลที่ใช้เทรน และเป็นโมเดลตามลูกขนไก่
- **โค้ดกีฬาอื่น:** `SportPacks.*` และสื่อใน `evidence/`, `fixtures/video`
- **อะไรก็ตามที่เป็น Ultralytics/AGPL**
