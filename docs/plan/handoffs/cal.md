# Handoff — 2026-12-16 — T28 (หน้ากากสนามจากสีหญ้า + แก้ polygon ใน Calibrate + กรองช็อตมุมกว้าง) — Sonnet 5.5

## สถานะ: ทำครบตามขอบเขตแคปซูลแล้ว รอบลูรีวิว · ผมไม่ประกาศว่า "ผ่าน" แทนบลู
สาขา `task/t28-pitch-grass-mask` (worktree `C:\SPTRACKBALL_WT\t28`) แตกจาก main `0550792` · งานนี้ Antigravity เริ่มไว้ ~29 ไฟล์โดยไม่มี handoff; Sonnet รับต่อ ตรวจรายข้อ แก้ที่ผิด แล้วทดสอบ

## รับต่อจาก Antigravity
**ที่ได้รับมา (commit `0fe5492` "T28 WIP snapshot (inherited from Antigravity, unreviewed)" เก็บไว้ตามที่เป็นก่อนตรวจ):** แก้ 19 ไฟล์ + ใหม่ 10 ไฟล์ ตามรายการด้านล่าง ไม่มี handoff

**ตรวจรายข้อเทียบแคปซูล (ข้อ "ทำอะไร" 1-4 และ Acceptance 1-4):**
| รายการ | สถานะที่รับมา | ผลตรวจ |
|---|---|---|
| Python `grass.py` (คง `grass_mask`/`grass_ratio`/`ShotFilter(0.35, 0.45)` เดิม, `extract_pitch_polygon`, `WideAngleShotClassifier`, `scan_video_shots`) | มีครบ | ถูก · API เดิมเข้ากันได้ (เรียก `grass_mask(img)` ไม่ใส่คีย์เวิร์ด = พฤติกรรม T30 เดิม; `grass_ratio` เพิ่มกันภาพว่าง) · ไม่พบจุดแก้ |
| `pitch_mask_cli.py` + คำสั่ง `pitch-mask` / `shot-filter` ใน `__main__.py` | มีครบ | ถูก (ทดสอบ CLI ผ่าน) |
| C# `GrassPitchMask.cs` อัลกอริทึมเดียวกับ Python | มี แต่ **บั๊ก 1 จุด** | **แก้แล้ว** (ดูด้านล่าง) |
| `PitchMask` domain, migration `0009_pitch_polygon.sql`, `ProjectStore.PitchMask.cs` (≥3 จุด finite, AuditEntry, `.bak-8`) | มีครบ | ถูก · ไม่แก้ |
| `domain-v1.md` v1.9 | มี | ถูก · ไม่แก้ |
| การ์ด Pitch Mask ใน Calibrate (TH+EN, AutomationId, token สี, ลาก/แทรก/ลบ ≥3, บันทึก/ล้าง) | มีเกือบครบ | **เพิ่ม** AutomationId 2 จุดที่ขาด + กันคลิกว่างตอนแก้หน้ากากไม่ให้สร้างจุดคาลิเบรตโดยไม่ตั้งใจ |
| `ReviewTracksConfigFactory` ส่ง `PitchPolygon` (null เมื่อไม่มี), ไม่แตะ `ReviewTracksViewModel.cs` | มีครบ | ถูก · ไม่แก้ |
| เทสต์ Storage 7 ไฟล์ที่แก้ | แก้เลข schema 8→9 | ดูหัวข้อ "เทสต์ Storage" ด้านล่าง |

**เก็บไว้ไม่แก้ (ตรวจแล้วถูก):** `grass.py`, `pitch_mask_cli.py`, `__main__.py`, `PitchMask.cs`, `0009_pitch_polygon.sql`, `ProjectStore.PitchMask.cs`, `domain-v1.md`, `CalibratePageViewModel.cs`, `Strings*.cs/.resx` (16 คีย์ TH+EN ตรงกัน), `ReviewTracksConfigFactory.cs`, เทสต์ Python 2 ไฟล์, `PitchMaskStorageTests.cs`, `CalibratePitchMaskTests.cs`

**แก้ (commit `0a73ded`):**
1. **บั๊ก overload ใน `GrassPitchMask.DetectFromBgra32`:** มี 2 overload `(span,w,h,workWidth=320)` กับ `(span,w,h,stride,workWidth=320)` เรียก 4 อาร์กิวเมนต์ `(pixels, w, h, stride)` แล้ว C# เลือกอันแรก → **stride ถูกใช้เป็น workWidth** = ประมวลผลที่ความละเอียดเต็ม (HD ~370 ms, เกณฑ์ < 30 ms ล้มทุกครั้ง ไม่ใช่แค่เครื่องช้า) และ stride จริงถูกมองเป็น width×4 (แถวมี padding จะอ่านผิด) · red-first: เพิ่มเทสต์ `Row_stride_larger_than_width_times_four_is_honoured_...` (stride = width×4+64) แดงจริง IoU 0.7887 → ลบ overload แรกทิ้ง เหลือ overload เดียวที่มี stride → เทสต์ใหม่ + เทสต์ความเร็วผ่าน (Release)
2. `CalibratePage.xaml` + `AutomationIds.Calibrate.cs`: เพิ่ม `Calibrate.Mask.Warning` และ `Calibrate.Mask.EditHint` (TextBlock 2 ตัวที่ไม่มี AutomationId)
3. `CalibrateImageView.cs`: ตอนเปิด "แก้ไขขอบสนาม" คลิกซ้ายที่ว่าง (ไม่โดนจุดยอด/เส้นหน้ากาก/จุดคาลิเบรต) ไม่เริ่มจุดคาลิเบรตใหม่ · **ไม่มีเทสต์อัตโนมัติ** (เป็นโค้ดเมาส์ของ FrameworkElement) ตรวจด้วยตาบนโปรแกรมจริงยัง NOT RUN

**ย้อนกลับ (revert):** ไม่มีไฟล์นอกรายการ Allowed · รายการที่ตรวจเพิ่ม: `git diff main...HEAD --stat` ไม่มีไฟล์ใน "ห้ามแตะ" (ball/**, cvio/**, CvHost, Video, MiniMap*, ReviewTracksViewModel.cs, Projection, Tokens*, cv-io-v1.md)

### เทสต์ Storage ที่ Antigravity แก้ (ต้องเป็นแค่การเลื่อนเลข schema)
| ไฟล์ | สิ่งที่เปลี่ยน | ตัดสิน |
|---|---|---|
| `PlaylistTests.cs`, `ProjectStoreTests.cs`, `TrackEditTests.cs`, `ExportTrackStatsTests.cs`, `PitchProjectionStorageTests.cs` | `Assert.Equal(8, ...SchemaVersion)` → `9` เท่านั้น | เก็บ (แค่เลื่อนเลข) |
| `CalibrationStorageTests.cs` | เลื่อนเลข 8→9 **และ** เพิ่ม `drop table video_pitch_masks;` ในสคริปต์ที่ถอย schema เป็น v6 | **เก็บไว้ ต่างจากคำสั่ง "เลขเท่านั้น" 1 จุด:** สคริปต์นี้จำลองไฟล์ v6 โดยลบตาราง/คอลัมน์ที่ migration 7..9 สร้าง ถ้าไม่ลบ `video_pitch_masks` migration 0009 จะ `create table` ซ้ำแล้วล้ม (เป็นส่วนของการเลื่อน schema เดียวกัน ไม่ใช่เปลี่ยนความหมายเทสต์) |
| `KitPrimaryUnknownTests.cs` | เลื่อนเลข 8→9 **และ** เพิ่ม `drop table if exists video_pitch_masks;` ในสคริปต์ถอยเป็น v3 | เก็บ เหตุผลเดียวกัน |
| `MigrationAndOpenTests.cs` (อยู่ในรายการ Allowed) | เทสต์ "ขั้นทดสอบ 8→9" เลื่อนเป็น 9→10 (`.bak-8` → `.bak-9`) เพราะ 9 เป็นขั้นจริงแล้ว + `drop table video_pitch_masks` ในสคริปต์ถอย | เก็บ · การย้าย v8→v9 **ของจริง** (ข้อมูลเดิมครบ + `.bak-8`) ทดสอบใน `PitchMaskStorageTests.Migrating_v8_project_to_v9_creates_bak_8_and_preserves_all_data` |
ถ้าบลู/Claude ต้องการ "เลขเท่านั้น" เคร่งครัด ต้องย้ายการถอย schema 2 บรรทัดนั้นไปไว้ในไฟล์ที่อนุญาต (แต่เทสต์ 2 ข้อนั้นจะล้ม)

## แก้ตามรีวิวอิสระ (independent review fixes)
รีวิวอิสระสรุปว่า merge ได้ ไม่มี blocker/major · แก้รายการเล็กต่อไปนี้ใน commit ใหม่ (red-first เท่าที่ทดสอบได้ระดับ VM)
- **M1/M2 การเลือกจุดยอด:** ย้ายสถานะ "จุดยอดที่เลือก" จาก `CalibrateImageView` ไปไว้ใน `CalibratePageViewModel.SelectedPitchMaskVertex` (+ `SelectPitchMaskVertex`, `ClearPitchMaskSelection`) เพื่อทดสอบได้ · รีเซ็ตเป็น -1 เมื่อ: ตรวจจับใหม่, โหลดหน้ากากจากโปรเจกต์/เปลี่ยนวิดีโอ, ล้าง, ปิดโหมดแก้ไข, กด Escape · ลบจุดที่ index ต่ำกว่า = เลื่อนการเลือกลง 1, ลบจุดที่เลือก = -1 · แทรกจุดก่อนจุดที่เลือก = เลื่อนขึ้น 1 · ลูกศร/Delete ถูกใช้เฉพาะตอนกำลังแก้ไขและมีจุดที่เลือกอยู่จริง (ไม่กลืนปุ่มอื่น) · เทสต์ `Vertex_selection_follows_edit_mode_removal_and_polygon_replacement` (แดงก่อน: คอมไพล์ไม่ผ่านเพราะยังไม่มี API)
- **M3:** `OnMouseLeftButtonDown` ตรวจ `HitPair` (จุดคาลิเบรต) ก่อน `HitMaskEdge` (ลำดับ: จุดยอดหน้ากาก > จุดคาลิเบรต > เส้นหน้ากาก) · ไม่มีเทสต์อัตโนมัติ (โค้ดเมาส์), NOT RUN บนแอปจริง
- **M4:** `GrassPitchMask` เปลี่ยน `Math.Clamp(workWidth, 32, width)` เป็น `Math.Min(Math.Max(workWidth, 32), width)` กันเฟรมกว้าง 16-31 px โยน exception · เทสต์ `Frames_narrower_than_the_minimum_work_width_do_not_throw` (3 ขนาด) แดงจริง (`ArgumentException '32' cannot be greater than ...`) แล้วเขียว
- **NIT:** ล้างหน้ากากล้มเหลวแสดงข้อความของตัวเอง (คีย์ใหม่ `Calibrate_Mask_ClearFailed` TH+EN) ไม่ยืม `Calibrate_SaveFailed` · เทสต์ `A_failed_clear_shows_its_own_message_...`
- **NIT:** `sptb_cv shot-filter` ที่ `--enter-below` > `--resume-above` ออกด้วยรหัส usage 64 (เดิม 1) · เทสต์ `test_shot_filter_cli_rejects_inverted_thresholds_with_usage_exit_code` แดงก่อนแก้
- รันเฉพาะที่แตะ (Release): `GrassPitchMaskTests` 11/11, Desktop `CalibratePitchMask|TextResource|AutomationIdPolicy|ThaiText` 49/49, Foundation (BoundaryTests) 3/3, pytest `test_shot_filter.py` + `test_camera_grass_mask.py` 13/13 · build 0 Warning · **ไม่ได้รัน `verify.ps1` เต็ม** ตามคำสั่ง (ผู้ประสานงานจะรันเมื่อเครื่องว่าง)
- **งานต่อที่ยังไม่ทำ:** (M5) ส่งโพลีกอนคงที่ไปให้ CV แม้โหมดกล้องเคลื่อนที่ (กล้องแพน โพลีกอนเดียวไม่ตรงทุกเฟรม) · (M6) ยังไม่มีทางวาดหน้ากากเองเมื่อ auto-detect ได้ UNKNOWN · ตัวเลือก: ธง "แก้ไขหลังตรวจจับ" เพื่อให้หน้ากากอัตโนมัติที่ไม่ได้แตะบันทึกเป็น `Source.Cv`

## ทำแล้ว (สรุปทั้งงาน)
- Python: HSV grass mask แบบปรับได้ (`adaptive=True`), `extract_pitch_polygon` (close/open, largest component, fill holes, convex hull + approxPolyDP 4-16 จุด, คืน `polygon=None` เมื่อไม่ใช่สนามมุมกว้าง), `WideAngleShotClassifier` (hysteresis + coverage + ความสูงผู้เล่น + กันแฟลช), `scan_video_shots`, CLI `pitch-mask` / `shot-filter`
- C#: `GrassPitchMask.DetectFromBgra32` อัลกอริทึมเดียวกัน (BGRA32, ไม่มี dependency ใหม่)
- Storage: ตาราง `video_pitch_masks`, `SavePitchMask`/`GetPitchMask`/`ListPitchMasks`/`DeletePitchMask` (+AuditEntry), schema 8→9 สร้าง `.bak-8`
- UI: การ์ด Pitch Mask ในหน้า Calibrate, วาด polygon โปร่งแสง, ลากจุด/คลิกเส้นแทรก/คลิกขวาจุดลบ/ปุ่มลูกศร+Delete, บันทึก/ล้าง
- `ReviewTracksConfigFactory.ReadMatchContext` อ่านหน้ากากทุกวิดีโอแล้วส่งเป็น `CvConfigOptions.PitchPolygon` (null เมื่อไม่มี)

## ไฟล์ที่เปลี่ยน
ดู `git diff --stat main...HEAD` (30 ไฟล์) · Python: `camera/grass.py`, `camera/pitch_mask_cli.py`, `__main__.py`, `tests/test_camera_grass_mask.py`, `tests/test_shot_filter.py` · .NET: `Sptb.Domain/PitchMask.cs`, `Sptb.Analytics/Calibration/GrassPitchMask.cs`, `Sptb.Storage/Schema/Migrations/0009_pitch_polygon.sql`, `Sptb.Storage/ProjectStore.PitchMask.cs`, `Sptb.Desktop/Pages/CalibratePage.xaml|ViewModel|ImageView`, `Shell/AutomationIds.Calibrate.cs`, `Resources/Strings.cs|.resx|.th.resx`, `Review/ReviewTracksConfigFactory.cs` · เทสต์: `GrassPitchMaskTests`, `PitchMaskStorageTests`, `CalibratePitchMaskTests` + เลื่อนเลข schema 8 ไฟล์ Storage.Tests · Docs: `domain-v1.md` (v1.9), handoff นี้

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `C:\SPTRACKBALL\cv\.venv\Scripts\python -m pytest cv\tests\test_camera_grass_mask.py cv\tests\test_shot_filter.py cv\tests\test_camera_*.py cv\tests\test_cvio_camera.py -q -p no:cacheprovider` (รันใน worktree, `pythonpath=src` ของ worktree) | เครื่องบลู (แชร์กับเบนช์มาร์กหนัก) | **PASS 56/56** (12 ข้อของ T28 + ชุดกล้อง T30 เดิมทั้งหมด = เข้ากันย้อนหลัง) |
| pytest ทั้งชุด `cv\tests` | - | **NOT RUN** (ใช้ ~2 ชม. บนเครื่องที่โหลดอยู่) |
| `scripts/verify.ps1` รอบ 1 (ก่อนแก้ overload) | เดียวกัน | Build Debug+Release **0 Warning 0 Error** · Test Release: FAIL 2 ข้อ: `GrassPitchMaskTests.Detection_on_hd_frame_is_fast_under_budget` (**บั๊กจริง** 355-450 ms, แก้แล้ว) และ `RunnerFakeTests.Hash_and_index_progress_alone_keep_the_stall_watchdog_quiet` (ข้อวัดเวลา ไม่เกี่ยวกับงานนี้; รันซ้ำเดี่ยว 2 รอบ PASS 70/70) · Foundation 3, Input 354, Analytics 467/468, Storage 352, Media 101 (+2 skip), Desktop **683/683** PASS |
| `scripts/verify.ps1` รอบ 2 (หลังแก้ overload, commit `0a73ded`) | เดียวกัน | Build 0 Warning 0 Error · Test Release **exit 1 จากเทสต์วัดเวลา 6 ข้อที่เครื่องโหลดหนัก (ไม่แตะโค้ดที่เทสต์ใช้):** Input `GamepadPollerTests.A_held_control_keeps_a_steady_stream...`, CvHost `RunnerFakeTests...stall_watchdog_quiet`, Storage `TrackEditPerfTests...81000_points` (split median 2443 ms, เกณฑ์ 1000) + `ExportPerfTests...22_tracks...60_seconds` (150.5 s, เกณฑ์ 60), Desktop `ReviewTracksFullMatchPerfTests...p95_within_150_ms` (607.8 ms) + `PitchProjectionPerfTests...stop...` (1050 ms, เกณฑ์ 1000) · ที่เหลือ PASS: Foundation 3, Analytics **469/469** (รวม `GrassPitchMaskTests` 8 ข้อ รวมความเร็ว < 30 ms Release), Media 101 (+2 skip), Desktop 681/683 · `TextResourceTests`/`AutomationIdPolicyTests`/`BoundaryTests` อยู่ใน Desktop/Foundation และ PASS (ไม่อยู่ในรายการที่ล้ม) |
| รันซ้ำเฉพาะที่ล้มรอบ 2 (Release) | เดียวกัน | CvHost: **PASS 70/70** (2 รอบ) · Input `GamepadPollerTests`: FAIL 1/10 ซ้ำ (เครื่องยังโหลด) · Storage `TrackEditPerfTests`: FAIL ซ้ำ (split median 1691 ms) · Desktop 2 ข้อ: FAIL ซ้ำ (p95 179.5 ms) · **ผลไม่เหมือนรอบ 1 ที่ Storage/Desktop ผ่านครบ** → เป็นเรื่องโหลดเครื่อง (ตรงกับ handoff T16p ที่ TrackEditPerf ล้มแบบเดียวกัน) · ผมไม่ได้ลองรันเทสต์เหล่านี้บน main เพื่อยืนยัน (ห้ามแตะ checkout main) |
| UIA / ลองกดบนโปรแกรมจริง (ลาก จุดยอด คลิกเส้น คลิกขวา ธีมมืด/สว่าง) | - | **NOT RUN** (ไม่มี UIA test ของหน้านี้; ไม่ได้เปิดแอปรอบนี้) |
| วัดความแม่นหน้ากากบนคลิปจริง | - | **NOT RUN** (ทดสอบเฉพาะภาพสังเคราะห์: IoU ≥ 0.90 ทั้ง Python/C#) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 Red-first (Python+C#) | ทำแล้ว | non-pitch/close-up → `polygon=None` + `is_wide_shot=False` ทั้ง Python (`test_non_grass_studio_frame_...`, `test_closeup_frame_...`) และ C# (`Non_grass_frame_...`, `Closeup_frame_...`) · สี่เหลี่ยมคางหมูเขียว IoU ≥ 0.90 ทั้ง Python (`test_synthetic_green_trapezoid_...`) และ C# (`Synthetic_green_trapezoid_...`, 3 สีหญ้า, padded stride) · `WideAngleShotClassifier` ตัด close-up/กราฟิก/แฟลช 1 เฟรมโดยไม่ตัดช็อตกว้าง (`test_shot_filter.py` 4 ข้อ) · red-first ของไฟล์ที่รับมา: **ตรวจย้อนหลังไม่ได้** (เทสต์มากับโค้ด); ส่วนที่ผมเพิ่ม (padded stride) แดงก่อนแก้จริง |
| 2 Storage & Migration | ทำแล้ว | `PitchMaskStorageTests` 3 ข้อ: round-trip + AuditEntry, ปฏิเสธ <3 จุด/ไม่ finite/source ผิด, migration v8→v9 ข้อมูลครบ + `.bak-8` |
| 3 Calibrate UI & Wiring | ทำแล้ว (ส่วนที่ทดสอบได้) | `CalibratePitchMaskTests`: ตรวจจับ/ย้าย/แทรก/ลบ (ไม่ต่ำกว่า 3)/บันทึก/โหลดใหม่/ล้าง ผ่าน VM · `ReviewTracksConfigFactory` มีหน้ากาก → `pitch_polygon` ใน config, ไม่มี → null · **การลาก/คลิกด้วยเมาส์จริงบนโปรแกรม: NOT RUN** (ไม่มี UIA test ของ `CalibrateImageView`) |
| 4 Full Verification | ยังไม่ครบ: build 0 warning, เทสต์ของงานนี้และเทสต์ที่ตรวจ TH+EN/AutomationId/Boundary ผ่าน แต่ `verify.ps1` ทั้งชุดยังเป็น exit 1 เพราะเทสต์วัดเวลา 6 ข้อล้มตอนเครื่องโหลด (ไม่เกี่ยวกับงานนี้) ต้องรันซ้ำตอนเครื่องว่างจึงจะเขียวทั้งชุด | ดูตารางทดสอบ |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (ใช้ OpenCV/NumPy ที่มีอยู่ฝั่ง Python; C# เขียนเอง)

## คำถามถึง Claude/บลู
- เทสต์ Storage 2 ไฟล์ (`CalibrationStorageTests`, `KitPrimaryUnknownTests`) มีบรรทัด `drop table ... video_pitch_masks` เพิ่มนอกจากเลขเวอร์ชัน เก็บไว้ (ดูตารางด้านบน) · ต้องการให้ย้อนหรือเก็บ?
- แหล่งของหน้ากากที่ผู้ใช้ตรวจจับอัตโนมัติแล้วกดบันทึกถูกเก็บเป็น `Source.Human` เสมอ (ไม่แยกว่าไม่ได้แก้) · แคปซูลมีค่า `Cv` ไว้ แต่ยังไม่มีทางที่ UI ใช้ · ต้องการให้แยกไหม

## งานถัดไปที่ทำได้
1. ตรวจ UI ด้วยตาบนโปรแกรมจริง (ลาก/แทรก/ลบจุด, ธีมมืด/สว่าง) และเพิ่ม UIA test ถ้าบลูต้องการ
2. วัดคุณภาพหน้ากากบนคลิปจริง (008/117093 ฯลฯ) เทียบ polygon ที่คนวาด — **NOT RUN** ที่นี่ (ทดสอบแค่ภาพสังเคราะห์)
3. ต่อ `shot-filter` เข้ากับ pipeline (ตอนนี้เป็น CLI เดี่ยว ไม่ได้ถูกเรียกจาก runner ตามขอบเขตแคปซูล)

---

# Handoff — 2026-12-10 — T16p (ระยะ A + ระยะ B) — Sonnet 5.5

## สถานะ: ทำระยะ B ครบตามที่บลูเลือก (F-40) · ผมไม่ประกาศว่า "ผ่าน" แทนบลู
ระยะ A (ตัวเลขด้านล่างส่วน "ระยะ A") รายงานไปแล้ว รอบนี้ทำระยะ B: แบบ cylinder ใน .NET, migration 0007, ตัวฉาย T16m ตามชนิด, หน้า Calibrate เลือกชนิด/เส้นโค้ง/ค่าคลาดจุดตรวจ

## รอบ M1: export บอกชนิดแบบจำลอง (หลัง merge T23 cc015ac)
- merge `main` เข้าสาขา (edc0e81): ชนกันที่ `Strings.cs`, `Strings.resx`, `Strings.th.resx` เก็บทั้งสองบล็อก; resx ทั้งสองไฟล์ parse ได้ ไม่มีคีย์ซ้ำ (877 คีย์ต่อไฟล์)
- `calibrations` (ตารางเดิม ตำแหน่งคอลัมน์เดิมไม่ขยับ): `model` = `homography` | `cylinder` จากชนิดที่เก็บจริง (เดิมเขียน `homography` ตายตัว) · เพิ่ม **ท้ายตาราง** 2 คอลัมน์: `model_params` (อาร์เรย์ JSON: homography = `[]`, cylinder = `[f,cy]`; cylinder ที่ไม่ valid และไม่มีพารามิเตอร์ = `[]`) และ `matrix_maps` (`image_to_pitch` = จากจุดในภาพ, `straightened_image_to_pitch` = จากภาพที่ทำให้ตรงแล้วด้วย x=f*tan((u-cx)/f), y=(v-cy)/cos((u-cx)/f), cx = ครึ่งความกว้างภาพ) · คำอธิบายกลุ่ม h00..h22 ในพจนานุกรม TH+EN ชี้ไปที่ `matrix_maps` (คำอธิบายคอลัมน์หนึ่งต้องคงที่ จึงใช้คอลัมน์บอกแทนการให้คำอธิบายเปลี่ยนตามแบบ)
- ปรับ `ExportSchema.cs`, `ExportTypes.cs` (ค่าคงที่ใหม่), `ExportJob.cs` (อ่าน `model_kind`/`model_params_json`), `ExportJob.Tables.cs`; สร้าง `docs/contracts/export-v1.md` ใหม่ด้วย `SPTB_WRITE_CONTRACT=1` (diff: แถว model, คำอธิบาย h00..h22, 2 แถวใหม่) และเทสต์ drift ผ่านโดยไม่ตั้งตัวแปร
- เทสต์ (เขียนก่อนโค้ด): `ExportCalibrationModelTests` 5 ข้อ: cylinder ส่งออกชนิด+พารามิเตอร์+matrix_maps, homography ส่งออกเหมือนเดิม (ชื่อ/ตำแหน่งคอลัมน์เดิมคงที่, ใหม่อยู่ท้าย), cylinder ที่ไม่ valid, CSV = Parquet ทุกเซลล์, พจนานุกรม TH+EN · แดงจริงก่อนแก้ตัวเขียน ("a row has 26 values but the table has 28 columns") แล้วเขียวหลังแก้ · แก้ `ExpectedCalibrations` ใน `ExportDataTests` และรายการค่าของ `model`/`matrix_maps` ใน `ExportHardeningTests` (เทสต์พจนานุกรมกับ enum)
- fingerprint "projection current": `ProjectionCurrency` ใช้ `TrackPitchProjector.Create(store.ListCalibrations(...))` ตัวเดียวกับ `PitchProjectionService.CreateProjector` อยู่แล้ว จึงตรงกันโดยโครงสร้าง ไม่ต้องแก้โค้ด · เพิ่มเทสต์กันถอยหลัง `The_export_projection_current_fingerprint_equals_...` (ผ่านตั้งแต่รันแรก ไม่ใช่ red-first): fingerprint ที่ service เก็บ = ที่ export คำนวณสำหรับ cylinder, เปลี่ยน f แล้วเปลี่ยนตาม, ชนิดเปลี่ยนแล้วเปลี่ยน

## รอบแก้ตามรีวิว R1 (S1-S5 + nits) · เพิ่มบนสาขาเดิม ไม่แตะ export (รอ T23 merge)
**S1** ชุดจุด 13 จุด/สนาม 105x68 คงที่ เป็น `FIT_SETS["NET13"]` ใน `cv/tools/t16p_panorama.py` พร้อมพิกเซลที่คลิกไว้ในไฟล์เป็นตัวเลข (ไม่ต้องใช้ dataset): `python -I cv/tools/t16p_panorama.py --net13` ได้ cylinder median **0.5601** / max 1.1084 ม., homography (ฟิตแบบลด reprojection) median 4.5386 ม. · เทสต์ pytest `test_net13_reference_figure_reruns_...` (10/10 ผ่านในไฟล์นี้) · คอมเมนต์ใน `CylinderModelTests.cs` ชี้ไปที่คำสั่งนี้แล้ว (เป็นจริง)

**S2 สองตัวเลข สองฐาน (ห้ามเทียบกันตรง ๆ)**
| | S19 (ฐานของ F-40) | NET13 (เทสต์ .NET) |
|---|---|---|
| จุดฟิต | 19 คลิก (รวมจุดเสาประตูและจุดบนเส้นข้าง) | 13 จุดสำเร็จรูปของแอป |
| ขนาดสนาม | ฟิต L/W ด้วย | 105x68 คงที่ |
| จุดวัดที่ไม่ใช้ฟิต | 14 | 12 (จุดเสาประตูไม่มีใน `PitchModel` จึงตัดออก) |
| cylinder / homography (median) | 0.917 / 3.806 ม. = **4.2 เท่า** | 0.560 / 4.539 ม. = **8.1 เท่า** |
เทสต์ .NET ตรวจ "ดีกว่า >= 3 เท่า" กับ homography แบบ **DLT** (7.07 ม. ซึ่งอ่อนกว่าฐานที่ลด reprojection) จึงผ่านง่ายกว่า; ฐาน geometric-fit อยู่ใน pytest ข้างบน (ไม่ได้เขียนตัวฟิต homography แบบลด reprojection ใน C# เพิ่ม: ไม่ถูก ต้องเขียน LM อีกชุด) · ตัวเลขที่ F-40 ใช้คือ S19 (4.2 เท่า)

**S3 เหตุผลที่ล้มบอกตรงขึ้น** (red-first: เทสต์เขียนก่อนโค้ด แดงแบบคอมไพล์ไม่ผ่าน; ข้อ "คอลัมน์ระหว่างขอบ" ผมถอดการแก้ชั่วคราวเพื่อดูว่าแดงจริง: FAIL แล้วใส่คืน PASS)
- จุดคลิกครอบคลุม < ครึ่งความกว้าง -> `HomographyErrorCode.ClicksTooNarrow` / `CalibrationIssue.ClicksTooNarrow` (เดิมใช้ NearSingular) · ตรวจก่อนทำ DLT
- ค่า f/cy นอกช่วงหรือไม่ใช่ตัวเลข -> `ModelImplausible`; มุมจุดคลิกเกิน 1.4 rad -> `OutsideFieldOfView` (เดิมทั้งคู่เป็น NoConvergence)
- DLT เริ่มต้นล้ม (PointBehindCamera) หรือไม่มีค่าเริ่มต้นใดนิ่งเลย -> ลองจุดเริ่มต้นที่ 2: "ทำจุดคลิกให้ตรง" ด้วย f เดา (7 ค่า) แล้วฟิต homography จากจุดที่ตรงแล้ว (`StraightenedStart`) · **ไม่ลองซ้ำ** หลังได้คำตอบที่นิ่งแต่ถูกปฏิเสธ (ไม่ได้อะไรและเสียเวลา) · **ข้อจำกัดที่บอกตรง:** สุ่มกล้องสังเคราะห์ 20,000 ตัว (f 150-650, ภาพกว้าง 800-2600, เปอร์สเปกทีฟแรง) ไม่เจอกรณีที่ DLT เริ่มต้นล้มแล้วเส้นทางใหม่ช่วยได้ จึง**ไม่มีตัวอย่างธรรมชาติ**; เทสต์ของเส้นทางที่ 2 ใช้โหมดบังคับ (`CylinderStart.StraightenedOnly`, internal) ยืนยันว่าได้กล้องเดิม (f 1500) จากจุดแม่นและได้ rms เดียวกับทางปกติบนคลิปจริง
- ข้อความ TH+EN 3 ข้อใหม่ท้าย `Strings.cs`/`.resx`/`.th.resx` (`Calibrate_Issue_ClicksTooNarrow/ModelImplausible/OutsideFieldOfView`) และแมปใน `IssueText` ของหน้า Calibrate

**S4 ขีดจำกัดมุมมอง:** `MaxAngle` = 1.4 rad ต่อข้างจากแกน -> รวมประมาณ **160 องศา** ตลอดภาพ จุดที่ไกลกว่านั้นถูกถือว่าใช้ไม่ได้ (ทั้ง ภาพ->สนาม และ สนาม->ภาพ ตอนนี้ตรงกันแล้ว) · หน้า Calibrate แสดงเหตุผล `OutsideFieldOfView` เมื่อมีจุดคลิกเกินมุมนี้ (ผลลัพธ์ของฟิตที่นิ่งแต่ไม่รับ)

**S5 อัตราส่วนความเร็ว:** ตัวเลขเดียวที่ถูกคือ Release median **1.26 เท่า** (ดีที่สุด cylinder 12.7 ms / homography 10.1 ms; แย่สุด 1.85) · 1.36 ในรายงานแรกเป็นตัวเลขของ Debug ฉบับแรกที่ถูกแทนที่แล้ว

**Nits**
- ตัวแปร `pitchToPlane` ใน `Fit` เป็นค่า plane->pitch จริง ๆ: เปลี่ยนชื่อเป็น `planeToPitchValues` (และ `pitchToPlane` สำหรับผกผัน)
- `PitchToImage` บังคับ `MaxAngle` เหมือนทิศกลับ (เทสต์ `A_pitch_point_that_lands_past_...`)
- เศษ NaN ข้างคอลัมน์สุดท้ายก่อน `MaxAngle`: ถ้าคอลัมน์ข้างเคียงในตารางเป็น NaN ใช้สูตรตรง (เทสต์ `A_column_between_...` แดงก่อนแก้จริง)
- `FromStored` จำกัดความกว้างภาพ <= 16,384 px (`MaxImageWidthPx`) กันแถวเสียขอตารางใหญ่
- จุดปรับสเกลค่าเริ่มต้น: เดิมหาร `w` ที่จุดกำเนิดสนาม ตอนนี้ใช้ `w` ที่จุดกึ่งกลางของจุดที่คลิก (`NormalisedStart`)
- เวลา `Recompute` (7 รอบ LM, Release, เครื่องมีโหลดจาก T23): ฟิตจุดดี 13 จุด median ~10 ms (ครั้งแรกรวม JIT ~45 ms, ช่วงโหลดหนักเห็นถึง ~30 ms median/100 ms max); ป้ายสลับกัน/จุดผิดมาก ~1 ms (DLT ล้มเร็ว); จุดมีสัญญาณรบกวน ~8 ms · ต่ำกว่าเกณฑ์ ~50 ms **จึงไม่ย้ายออกจาก UI thread** · ข้อยกเว้นที่วัดได้: คลิกที่อยู่นอกภาพ (ไม่เกิดจริง) ทำให้ LM วนไม่นิ่งถึง ~250-770 ms; ไม่ได้แก้ (ย้ายออก UI thread ต้องแก้ผู้เรียก `Recompute` ทั้งหมดและเทสต์ที่ถือว่าผลพร้อมทันที)

**ทดสอบรอบแก้ (จริงที่รัน)**
- Analytics Debug 301/301 PASS, Release 301/301 PASS (รวมเทสต์ความเร็ว) · Desktop Debug กรอง (CalibratePage/TextResource/AutomationId/ThaiText/PitchProjection) 95/95 PASS · pytest `cv/tests/test_t16p_panorama.py` 10/10 PASS (ใช้ python ระบบ `-I`; ไม่มี `cv\.venv`)
- `verify.ps1` 1 รอบเต็ม: **exit 1 ที่ขั้น Debug (ยังไม่ถึง Release)**: Foundation 3, Analytics 301, Input 354, CvHost 70 (+5 skip), Media 101 (+2 skip) PASS · FAIL 3 เทสต์ **วัดเวลา** ที่ไม่เกี่ยวกับงานนี้ (ไม่แตะโค้ดที่เทสต์ใช้): `TrackEditPerfTests...81000_points...` (split median 1077 ms, เกณฑ์ 1000), `ReviewTracksFullMatchPerfTests...p95_within_150_ms` (173.6 ms), `TimelineRenderPerfTests...p95_frame_render_within_16_ms` · เครื่องแชร์กับ T23 และโหลดหนักตลอด (Media ใช้ 8 นาที 40 วินาที) · รันซ้ำเดี่ยว ๆ ตอนเครื่องยังโหลด: TrackEditPerf ได้ split 2759 ms (แย่กว่า) แสดงว่าเป็นโหลดเครื่อง ไม่ใช่โค้ด · NOT RUN: verify ขั้น Release (หยุดที่ Debug)

## ทำแล้ว (ระยะ B)
- `CylinderModel` (`src/Sptb.Analytics/Calibration/CylinderModel.cs`): สนาม -> homography 8 ตัว -> ระนาบอุดมคติ -> ทรงกระบอก (`u = cx + f*atan(x/f)`, `v = cy + f*y/hypot(x,f)`, cx = กว้าง/2) พารามิเตอร์ f, cy · ทั้ง 2 ทิศ (`ImageToPitch`, `PitchToImage`) · ฟิตด้วย Levenberg-Marquardt เขียนเอง (ไม่มี dependency ใหม่) เริ่มจาก `Homography.Fit` และลอง f เริ่มต้น 7 ค่า เลือกค่าที่ error ต่ำสุด · `MinPairs = 8`
- กฎเสื่อม (ไม่เดา คืน "ไม่ valid" พร้อมเหตุผล): จุดน้อยกว่า 8, ค่าไม่ใช่ตัวเลข/ขนาดภาพไม่เป็นบวก, จุดร่วมเส้นตรง (`CollinearPoints`), จุดคลิกครอบคลุมน้อยกว่าครึ่งความกว้างภาพ (วัดความโค้งไม่ได้), จุดอยู่หลังกล้อง/เกินหนึ่งในสี่รอบทรงกระบอก, ไม่ลู่เข้า (`NoConvergence` ใหม่ -> `CalibrationIssue.ModelNotConverged` ใหม่ ต่อท้าย enum)
- ภาพที่ไม่โค้งเลย (กล้อง pinhole ปกติ) ฟิตได้ f ชนขอบบน 20,000 px = ภาพตรง ถือเป็นผล ไม่ใช่ล้มเหลว (เจอจากการรัน debug แล้วแก้ ดูข้อ "red-first")
- `ICalibrationMap` + `HomographyMap` (ทางภาพ->สนามของ homography เหมือนเดิมเป๊ะ) · `CalibrationInput.ModelKind` (พารามิเตอร์ท้าย ค่าเริ่มต้น Homography) · `CalibrationEvaluation.ModelKind/ModelParameters/Map` · ทางโค้ด homography ใน `CalibrationEvaluator` **ไม่ถูกแก้** (เพิ่มแค่การแตกกิ่งไป `EvaluateCylinder` ก่อนถึงโค้ดเดิม และ `Map`) · `CalibrationOverlay.ProjectLines(ICalibrationMap, ...)` ตัดเส้นตรงเป็นท่อน <= 1 ม. เพื่อให้เส้นโค้งโค้งจริง (overload เดิมไม่แตะ)
- `TrackPitchProjector`: เลือกแบบจำลองตามชนิดของแต่ละ calibration (ชนิดที่ไม่รู้จัก = ไม่ใช้) · fingerprint: แถว homography **ข้อความเดิมทุกตัวอักษร** (AlgorithmVersion เดิม) ส่วนชนิดอื่นเพิ่ม `kind=Cylinder|f,cy|` หน้าค่า 9 ตัว · `PitchProjectionService` ไม่ต้องแก้ (อ่านผ่านตัวฉาย) มีเทสต์ว่าเปลี่ยนพารามิเตอร์แล้วคำนวณใหม่
- Migration `0007_calibration_model.sql`: `calibrations.model_kind` (default `Homography`, CHECK) + `model_params_json` (default `[]`) · `SaveCalibration` ตรวจ: Homography ต้องไม่มีพารามิเตอร์, Cylinder ต้องมี 2 ค่า finite (ว่างได้เมื่อ IsValid = false) · `ListCalibrations` อ่านทั้งสอง
- หน้า Calibrate: การ์ด "แบบจำลองกล้อง" ปุ่มเลือก 2 แบบ (`Calibrate.Model.Homography`, `Calibrate.Model.Cylinder`), เส้นซ้อนภาพวาดผ่านแบบจำลองที่เลือก, ค่าคลาดจุดตรวจแสดงเหมือนเดิม, บันทึก/เปิดคืนชนิด · การเลือกชนิดไม่อยู่ใน undo (เหมือนการเลือกด้าน G1) และเปลี่ยนชนิดแล้วชนิดค้างไว้ตอนกด "ใหม่" (เหมือน G1/ขนาดสนาม)
- ข้อความ TH+EN 5 ข้อ ต่อท้าย `Strings.cs`/`.resx`/`.th.resx` · AutomationId ใหม่แยกไฟล์ `AutomationIds.Calibrate.cs`
- ระยะ A อ้างอิงใน .NET: เทสต์ใช้จุดฟิต 13 จุด (ตัวเลขใน `PanoramaClipData.cs` ไม่มีไฟล์ข้อมูลใน git) สนาม 105x68 ตรึง

## ผลตามเกณฑ์ข้อ 2 (ตาม F-40: จุดป้ายสนามที่ไม่ได้ใช้ฟิต median <= 1.0 ม. และดีกว่า homography >= 3 เท่า)
| ตัววัด | cylinder (.NET) | cylinder (Python ระยะ A, จุดชุดเดียวกัน) | homography เดียว |
|---|---|---|---|
| rms บนจุดฟิต 13 จุด | 2.58 px (ระยะทาง; Python รายงาน 1.82 px ต่อแกน) | 1.82 px | 166 px (DLT .NET) |
| จุดป้ายที่ไม่ใช้ฟิต 12 จุด median | **0.56 ม.** | 0.560 ม. | 4.54 ม. (Python) / 7.07 ม. ค่าเฉลี่ย (.NET DLT) |
| max | 1.108 ม. | 1.108 ม. | - |
| อัตราส่วน homography/cylinder | >= 3 (เทสต์ .NET ยืนยัน: 7.07/0.56 ใช้ DLT ซึ่งอ่อนกว่า; ชุด NET13 ที่ฟิต homography แบบลด reprojection ได้ 4.539 ม. = **8.1 เท่า** จาก `python -I cv/tools/t16p_panorama.py --net13`) | | |
f = 1519.3, cy = 511.1 · เทสต์: `CylinderModelTests.Real_clip_117093_held_out_landmarks_...` · **ผลนี้ยังเป็น "ผ่านบางส่วน" ตาม F-40**: ตัวเลขเท้าจริงเป็นเมตร **NOT RUN** (ต้องคนคลิกจุดตรวจบนเฟรมจริง) และตัวเลขเทียบผู้เล่น gsr (1.60/8.77 ม., กล่อง gsr; 1.54/3.17 ม., MOT) เป็นการรายงาน ไม่ใช่เกณฑ์

## Red-first (บอกตามจริง)
- **แดงก่อนเขียนโค้ดจริง** (ขั้นแรกเป็นแดงแบบคอมไพล์ไม่ผ่าน): Analytics `CylinderModelTests`/`HomographyGoldenTests` (CS0246 ไม่พบ `CylinderModel`), Storage (รัน 18 ข้อแดง: migration/ผลทดสอบ schema 7, `model_kind`), Desktop `CalibratePageViewModelTests` ใหม่ (CS1061 ไม่มี `ModelKind`/`IsModelCylinder`), Storage ข้อ "invalid cylinder ไม่มีพารามิเตอร์ได้" (แดง 1 ข้อแล้วแก้)
- **ไม่ใช่ red-first:** (ก) `A_picture_with_no_curve_...` (เขียนหลังเจอ NoConvergence กับกล้อง pinhole จาก debug test ชั่วคราวที่ลบแล้ว แล้วแก้ตัวฟิตให้ f ชนขอบ = ภาพตรง) (ข) `PitchProjectionServiceTests` ข้อ cylinder: ผ่านตั้งแต่รันครั้งแรกที่คอมไพล์ได้ในส่วนบริการ เพราะบริการไม่ต้องแก้ ใช้เป็นตัวกันถอยหลัง (ค) เทสต์ความเร็วและเทสต์ fingerprint ของตัวฉาย: เขียนก่อนแก้ตัวฉายและมี 3 ข้อแดงจริง (fingerprint, ตำแหน่ง, ชนิดไม่ถูกใช้) แล้วค่อยผ่าน
- golden ของ homography: บันทึกจากโค้ด main ที่ยังไม่แก้ (ค่า 9 ตัว, reprojection 166.0984 px, check 7.0685 ม., issues) แล้วเทสต์ยืนยันว่าหลังแก้ค่าตรงกันทุกบิต

## ความเร็ว (ข้อ 5): ฉายจุดเท้า 400,000 จุดผ่าน `TrackPitchProjector.Project` (วัด 21 รอบสลับกัน cylinder/homography)
- **Release:** ดีที่สุด cylinder 12.7 ms เทียบ homography 10.1 ms, อัตราส่วนกลาง (median) **1.26 เท่า**, แย่สุด 1.85 (เกณฑ์ <= 2 เท่า) · ช่วงที่วัดซ้ำหลายรอบระหว่างแก้: median 1.3-1.9 ตามโหลดเครื่อง
- **Debug:** ~1.0 เท่า (ต้นทุนส่วนอื่นของตัวฉายครอบงำ)
- เจอจริงระหว่างทาง: ฉบับแรกใช้ `atan/tan/hypot` ต่อจุด วัดใน Release ได้ 1.8-2.4 เท่า (เฉียดเกณฑ์) จึงแก้: คำนวณการ "ทำให้ตรง" ต่อคอลัมน์ภาพครั้งเดียว (ตาราง ~4,100 แถว สร้างตอนสร้างโมเดล) แล้วประมาณค่าระหว่างคอลัมน์ · เทสต์ `The_fast_picture_to_pitch_path_agrees_with_the_exact_formula...` ยืนยันว่าต่างจากสูตรตรง < 0.1 มม. บนและรอบสนาม (นอกตารางใช้สูตรตรง) · เทสต์ความเร็วถูกแยกไปคอลเลกชันที่ไม่รันขนานกับเทสต์อื่น (`TrackPitchProjectorCylinderSpeedTests`) เพราะตอนรันพร้อมกันในชุดเต็มเคยได้ 2.4 เท่า
- เครื่อง: CPU ~38% จาก session อื่น (T23) ระหว่างรัน

## ไฟล์ที่เปลี่ยน (ระยะ B)
- ใหม่: `src/Sptb.Analytics/Calibration/{CylinderModel,ICalibrationMap}.cs`, `src/Sptb.Storage/Schema/Migrations/0007_calibration_model.sql`, `src/Sptb.Desktop/Shell/AutomationIds.Calibrate.cs`, `tests/Sptb.Analytics.Tests/{CylinderModelTests,HomographyGoldenTests,PanoramaClipData}.cs`, `tests/Sptb.Analytics.Tests/Projection/TrackPitchProjectorCylinderTests.cs`
- แก้: `Calibration/{CalibrationEvaluator,CalibrationOverlay,Homography}.cs`, `Projection/TrackPitchProjector.cs`, `Sptb.Storage/ProjectStore.Entities.cs` (ส่วน calibration), `Sptb.Desktop/Pages/{CalibratePage.xaml,CalibratePageViewModel.cs}`, `Resources/Strings{.cs,.resx,.th.resx}`, เทสต์ Desktop (`CalibratePageViewModelTests`, `Projection/PitchProjectionServiceTests`) และเทสต์ Storage (เลื่อนเลขเวอร์ชัน schema 6->7 และ test-step 7->8 ใน `MigrationAndOpenTests`, ตัวลดเวอร์ชันใน `KitPrimaryUnknownTests`/`PitchProjectionStorageTests`/`PlaylistTests` ต้อง drop คอลัมน์ใหม่, `ProjectStoreTests`, `TrackEditTests`, `CalibrationStorageTests`)
- **นอกรายการไฟล์ที่แคปซูลอนุญาต 1 จุด:** `src/Sptb.Domain/Entities.cs` เพิ่ม enum `CalibrationModelKind` และฟิลด์ `Calibration.ModelKind`/`ModelParams` (ค่าเริ่มต้นเข้ากันได้กับข้อมูลเก่า) · จำเป็น เพราะ `Calibration` อยู่ใน Domain และ Storage/Analytics/Desktop ต้องใช้ร่วมกัน · ขอให้ Claude/บลูยืนยัน
- ไม่แตะ: `docs/contracts`, `Storage/Export/**`, หน้า Analyze, SportScout v2

## ข้อเสนอแถว domain-v1 v1.8 (Claude เป็นคนเขียนสัญญา ผมไม่ได้แก้ docs/contracts)
| v1.8 | `Calibration` เพิ่ม `model_kind` (`Homography` \| `Cylinder`, ข้อมูลเก่าและค่าเริ่มต้น = `Homography`) และ `model_params` (JSON array: `[]` สำหรับ homography; cylinder = `[f, cy]` หน่วย px, `cx` = ครึ่งความกว้างภาพคงที่ ไม่เก็บ) · `homography` ของ cylinder = homography จากภาพที่ถูกทำให้ตรงแล้ว (ระนาบอุดมคติ) -> สนาม (9 ค่า) · แปลงได้ทั้ง ภาพ->สนาม และ สนาม->ภาพ · valid เมื่อ: จุดใช้ >= 8 (`MinPairs`), ทุกค่า finite, 100 <= f <= 20000, ไม่ร่วมเส้นตรง, จุดคลิกครอบคลุม >= ครึ่งความกว้างภาพ, ลู่เข้า, ไม่เป็นภาพกลับด้าน, rms <= 0.5% ของเส้นทแยงภาพ, ค่าคลาดจุดตรวจเฉลี่ย <= 1.0 ม. · ไม่ valid = เก็บคู่จุดไว้ แต่ `homography` เป็นศูนย์ 9 ตัวและ `model_params` ว่างได้ · fingerprint ของ pitch_projection (T16m) รวมชนิดและพารามิเตอร์ของทุก calibration ที่ใช้ได้ (แถว homography ข้อความเดิม) · schema 6 -> 7 (`0007_calibration_model`) |

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `dotnet test` Analytics Debug / Release (ชุดเต็มของโปรเจกต์) | เครื่องบลู | PASS 294/294 ทั้งสองแบบ (รวม `TrackPitchProjectorCylinderSpeedTests`) |
| `dotnet test` Storage (ชุดเต็ม) | เครื่องบลู | PASS 248/248 (ใน verify.ps1) |
| `dotnet test` Desktop Debug ชุดเต็ม | เครื่องบลู | PASS 570/570 |
| `dotnet test -c Release` Desktop เฉพาะ PitchProjectionService/CalibratePage/AutomationIdPolicy/TextResource/ThaiText/PitchProjectionPerf | เครื่องบลู | PASS 95/95 |
| `scripts/verify.ps1` (รัน 3 ครั้ง) | เครื่องบลู, โหลด CPU ~38% (T23 รันพร้อมกัน) | **FAIL ใน Release ทุกครั้งเพราะ 2 เทสต์เดิมของ T18b** `TrackEditViewModelTests.No_refusal_of_the_store_shows_its_english_message_in_either_language(Thai)` และ `...Switching_the_language_on_another_thread_never_changes_a_list_a_window_is_bound_to` (`The calling thread cannot access this object because a different thread owns it`, ตั้ง `Loc.Language` จาก thread อื่นขณะมี `CanExecuteChanged` ค้างจากเทสต์ก่อนหน้า) · **ยืนยันว่าไม่ใช่งานนี้:** รัน `dotnet test -c Release` ของโปรเจกต์ Desktop บน main ที่ d3741c8 (worktree ชั่วคราว ลบแล้ว) ได้ 2 ข้อนี้ล้มเหมือนกัน (561 PASS / 2 FAIL) ส่วน Debug ผ่านหมด · ผลข้างเคียง: เมื่อข้อ Thai ล้ม ภาษากลาง process ค้างเป็นไทย ทำให้เทสต์เดิมที่ดูข้อความ ("px") ใน `CalibratePageViewModelTests` ล้มตามเป็นบางรอบ (ขึ้นกับลำดับเทสต์; รอบหนึ่งของผมไม่เกิด) ซึ่งเกิดกับ main ได้เหมือนกัน · ขั้นตอนอื่นใน verify (restore locked, build Debug+Release, Foundation 3, Input 354, Analytics, CvHost 70 (+5 skip), Storage 248, Media 101 (+2 skip)) PASS |
| เทสต์ความเร็วในชุดเต็มรอบแรก (ก่อนแยกคอลเลกชัน) | เครื่องบลู | FAIL 2.4 เท่า (รันขนานกับเทสต์อื่น) -> แก้แล้ว (ดูหัวข้อความเร็ว) |
| `python -I -m pytest cv/tests/test_t16p_panorama.py -q` | เครื่องบลู (python ระบบ ไม่มี cv\.venv) | PASS 9/9 |
| `python -I -m pytest cv/tests -q` ทั้งชุด | เครื่องบลู | 193 PASS, 2 FAIL, 28 ERROR (ตัวเลขจากรอบระยะ A) สาเหตุคือไม่มี `cv\.venv` (เช่น `ModuleNotFoundError: sklearn`) ไม่ใช่ไฟล์ของผม · ต้องรันซ้ำหลังสร้าง venv |
| UIA บนแอปจริง | - | NOT RUN: ไม่ได้เปิดแอปเดสก์ท็อปจริง (ตรวจผ่านเทสต์ view model + AutomationIdPolicyTests) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify + pytest ไม่มีคำเตือน | **ยังไม่ผ่านทั้งหมด** (ไม่ใช่เพราะงานนี้) | verify.ps1 ล้มที่ 2 เทสต์ Desktop เดิมที่ล้มบน main ด้วยใน Release (ดูตารางทดสอบ) · ดูตารางทดสอบ; pytest ไฟล์ของผม 9/9; pytest ทั้งชุด `cv/tests` ได้ 193 PASS / 2 FAIL / 28 ERROR มาจาก**ไม่มี `cv\.venv`** (เช่น `ModuleNotFoundError: sklearn`) ไม่ใช่ไฟล์ของผม (ไฟล์ของผมผ่าน) ต้องรันซ้ำหลังสร้าง venv |
| 2 ระยะ A (ตาม F-40) | ผ่านบางส่วน (ผู้ตัดสินคือบลู) | จุดป้ายที่ไม่ใช้ฟิต median 0.56 ม. (<= 1.0) และดีกว่า homography 8.1 เท่า (>= 3); เท้าจริงเป็นเมตร NOT RUN (รอคนคลิกจุดตรวจ); เทียบ gsr รายงานอย่างเดียว |
| 3 คณิตศาสตร์ red-first | ทำแล้ว | ภาพ->สนาม->ภาพกลับ <= 0.5 px (เทสต์ round-trip), เส้นข้างโค้งจริง (sagitta > 5 px), ฟิตคืน f/cy จากกล้องสังเคราะห์, ข้อมูลเสื่อม (น้อย/ร่วมเส้น/NaN/ไม่ลู่เข้า) = ไม่ valid |
| 4 homography เดิมตรงทุกบิต + migration | ทำแล้ว | `HomographyGoldenTests` (ค่าเท่าเดิมทุกบิตกับ main); เทสต์ T16/T16m เดิมผ่าน; โปรเจกต์ v6 เปิดได้ `foreign_key_check` ว่าง (`A_v6_project_opens_...`) |
| 5 ตัวฉายใช้แบบจำลองใหม่, fingerprint, ความเร็ว | ทำแล้ว | เปลี่ยนชนิด/พารามิเตอร์ -> fingerprint เปลี่ยน -> คำนวณใหม่ (เทสต์ตัวฉาย + บริการ); Release median **1.26 เท่า** (ดีที่สุด 12.7 เทียบ 10.1 ms; 1.36 ที่เคยเขียนเป็นตัวเลขของ Debug ฉบับแรก ตัดทิ้งแล้ว) (<= 2) |
| 6 TH+EN, AutomationId, UIA บนแอปจริง | ทำบางส่วน | TH+EN ใน resx และเทสต์ภาษา; AutomationId 2 ตัวผ่าน `AutomationIdPolicyTests`; **UIA บนแอปจริง NOT RUN** (ไม่ได้เปิดแอปเดสก์ท็อปจริงในรอบนี้ ตรวจผ่านเทสต์ view model เท่านั้น) |

## Dependency ใหม่
- ไม่มี (LM/Gauss elimination เขียนเอง; ไม่มีโมเดลน้ำหนัก; ไม่ใช้ PnLCalib/NBJW)

## คำถามถึง Claude/บลู
- ยืนยันการแก้ `Sptb.Domain/Entities.cs` (นอกรายการแคปซูล)
- `MinPairs = 8` และ "จุดคลิกครอบคลุม >= ครึ่งความกว้างภาพ" เป็นกฎที่ผมตั้งเอง (ข้อแรกจากข้อสรุประยะ A, ข้อหลังกันการเดา f จากจุดตรงกลางล้วน) ปรับได้
- "ผ่านภาพตรงได้": ถ้าผู้ใช้เลือกแบบโค้งกับภาพที่ไม่โค้ง ได้ f = 20,000 ซึ่งใช้ได้ (ไม่ใช่ข้อผิดพลาด)

## งานถัดไปที่ทำได้
1. คนคลิกจุดตรวจเท้าจริงบนเฟรมสุ่ม แล้ววัดเมตรจริง (ตัวเลขที่ NOT RUN)
2. Claude เขียนแถว v1.8 ลง `docs/contracts` จากข้อเสนอด้านบน
3. รัน pytest ทั้งชุดหลังสร้าง `cv\.venv`
4. UIA บนแอปจริงสำหรับการ์ด "แบบจำลองกล้อง"

---

# Handoff — 2026-12-10 — T16p (ระยะ A เท่านั้น, หยุดก่อนระยะ B) — Sonnet 5.5

## สถานะ: **หยุดหลังระยะ A เพราะเกณฑ์ข้อ 2 ไม่ถึง** (ไม่ได้ทำระยะ B ไม่มีโค้ด .NET/migration/UI)
ตามแคปซูลข้อ 3: ผมไม่ได้ลดเกณฑ์ และไม่ได้ประกาศว่าผ่าน ตัวเลขทั้งหมดมาจากการรันจริงข้างล่าง

## ทำแล้ว
- เขียนตัวดึงข้อมูลแบบ streaming ครั้งเดียว `cv/tools/t16p_extract_gsr.py` (ใช้ตัวอ่านเดิม `sptb_cv.ball.gsr` ไม่โหลดไฟล์ 2.7 GB ทั้งก้อน, ~61 วินาที) เก็บทุก 5 เฟรม (13,525 เฟรม, 297,542 แถวคน) + เส้นสนามที่คนติดป้าย ไว้ที่ `C:\SPTRACKBALL\data\derived\t16p\117093_1st_step5.npz` (นอก git)
- เขียน `cv/tools/t16p_panorama.py`: แบบจำลอง 4 ชนิด (homography / cylinder / radial / cylrad) ที่แปลงสนาม<->ภาพได้ทั้งสองทาง, ตัวฟิตจากจุดคลิก (จุดที่รู้พิกัด + จุดที่รู้แค่ "อยู่บนเส้นนี้"), ตัววัดผล, `python -I cv/tools/t16p_panorama.py` รันระยะ A ทั้งชุด รายงาน JSON ไปที่ `data\reports\t16p\phaseA_S19.json`
- เทสต์ `cv/tests/test_t16p_panorama.py` (9 ข้อ ผ่าน): ภาพ->สนาม->ภาพกลับที่เดิม < 0.5 px ทุกชนิด, ฟิตคืนค่าได้จากข้อมูลสังเคราะห์, homography เดียวตามเส้นโค้งไม่ได้, ข้อมูลเสื่อม (จุดน้อย/NaN) ได้ ValueError ไม่เดา · **ไม่ได้ทำ red-first จริง**: เทสต์เขียนหลังเครื่องมือสำรวจ จึงบอกตรง ๆ ว่าไม่ใช่ red-first

## แบบจำลองที่ใช้ (cylinder)
สนาม --H(8 ตัว)--> ระนาบอุดมคติ (x,y) --> ภาพ: `u = cx + f*atan(x/f)`, `v = cy + f*y/hypot(x,f)` โดย cx = ครึ่งความกว้างภาพคงที่ (ยุบรวมกับ yaw ใน H), พารามิเตอร์ฟิต = H 8 + f + cy + ความยาว/กว้างสนามครึ่งหนึ่ง a, b รวม 12 ตัว
- ฟิตจาก **19 จุดคลิก** (15 จุดรู้พิกัด + 4 จุด "อยู่บนเส้นข้าง") จากป้ายเส้นสนามของเฟรมเดียว (ป้ายเหมือนกันทั้ง 67,625 เฟรม กล้องนิ่ง): มุมสนาม 4, ปลายเส้นกลาง 2, จุดโทษกลาง+วงกลม 3, มุมเขตโทษ (เส้น 16.5 ม.) 4, จุดบนเส้นข้าง 4 (บน 2 ล่าง 2), เสาประตู 2
- ผลฟิต: rms บนจุดฟิต **1.34 px**, f = 1511.5, cy = 513.2, ขนาดสนามที่ได้จากป้ายเส้นล้วน (ใช้ขนาดเครื่องหมายมาตรฐาน IFAB ตรึงสเกล) **L = 104.88 ม., W = 68.76 ม.** (ไม่ได้เดา: ฟิตเอง; สอดคล้องกับพิกัด gsr ที่เป็นกริด 105x68) · ฟิตด้วยจุดทั้งหมด 37 จุด ได้ L = 106.0, W = 68.6 (rms 1.8 px)
- homography เดียวบนจุดชุดเดียวกัน: rms บนจุดฟิต **67 px** (ตามเส้นโค้งไม่ได้เลย)

## ผลระยะ A (ฟิตจาก 19 คลิก, วัดกับข้อมูลที่ไม่ได้ใช้ฟิต)
### (1) ตามโปรโตคอลในแคปซูล: gsr bbox_image ล่างกลาง เทียบ bbox_pitch (เมตร) — 13,525 เฟรมทั้งครึ่ง, 294,601 จุด (เฉพาะในสนาม ±1 ม.; ตัด 2,941 จุดนอกสนาม)
| โซน | จุด | cylinder median / p95 / max | homography เดียว median / p95 |
|---|---:|---|---|
| ทั้งหมด | 294,601 | **1.60 / 8.77 / 66.5** | 8.21 / 11.35 |
| ไกล-ซ้าย | 39,458 | 4.60 / 14.47 / 19.7 | 6.41 / 10.68 |
| ไกล-กลาง | 70,240 | 2.15 / 3.89 / 66.5 | 9.72 / 11.31 |
| ไกล-ขวา | 62,172 | 1.48 / 3.51 / 5.7 | 3.88 / 8.53 |
| ใกล้-ซ้าย | 32,213 | 2.73 / 12.42 / 16.2 | 10.28 / 12.09 |
| ใกล้-กลาง | 54,414 | 1.02 / 1.77 / 2.7 | 9.72 / 11.43 |
| ใกล้-ขวา | 36,104 | 1.04 / 2.38 / 6.7 | 7.94 / 10.94 |
(โซน: ไกล = Y<=0, ใกล้ = Y>0; ซ้าย/กลาง/ขวา = สามส่วนเท่ากันของความยาวสนามตามพิกัด gsr) **เกณฑ์ median <= 0.5 / p95 <= 1.0: ไม่ถึง**

### (2) จุดเท้าจริงอิสระ: กล่อง MOT แบบแน่น (ล่างกลาง) ของคลิป 4 นาทีแรก จับคู่กับตำแหน่ง gsr ทีละเฟรมด้วย Hungarian (ไม่ใช้ id) — 1,196 เฟรม, 26,299 คู่ (gate 6 ม.)
| โซน | คู่ | cylinder median / p95 / max |
|---|---:|---|
| ทั้งหมด | 26,299 | **1.54 / 3.17 / 5.9** |
| ไกล-ซ้าย / กลาง / ขวา | 3,077 / 4,505 / 7,484 | 1.24 / 1.84 / 2.42 (median) |
| ใกล้-ซ้าย / กลาง / ขวา | 3,602 / 4,237 / 3,394 | 0.78 / 1.25 / 1.33 (median) |
homography เดียว: 3.18 / 5.71 (แต่จับคู่ได้เพียง 10,828 คู่ เพราะ gate 6 ม. ตัดคู่ที่ห่างทิ้ง จึงดูดีเกินจริง) · ตัวเลขนี้**มองโลกในแง่ดี** (จับคู่ใกล้สุด) และคลิป MOT ครอบคลุมแค่ 4 นาทีแรก ไม่ใช่ทั้งครึ่ง

### (3) จุดป้ายสนามที่ไม่ได้ใช้ฟิต (14 จุด, เมตร, ป้ายชุดเดียวกัน แต่คนละจุด)
cylinder median **0.92 / max 1.65** · homography median 3.81 / max 10.5 (จุดที่คลาดมากสุดเป็นจุดฝั่งไกล ที่ภาพ 1 px ~ 0.3 ม. ในแนวลึก ป้ายคลาด 3 px ก็ ~1 ม.)

### ทางเลือกอื่นที่ลอง (ไม่ได้ดีกว่า): fit ทุกจุด 37 จุด, cylinder + radial (rms 1.17 px) ได้ MOT median 1.39-1.62 ไม่ต่างจาก cylinder ธรรมดา แบบ radial เดี่ยวฟิตไม่เข้า (rms 8 px) ส่วน homography ที่ให้ขนาดสนามเป็นอิสระไม่ลู่เข้า (rms 34 px, L = 166 ม.) จึงเทียบด้วยขนาดสนามตรึงเท่า cylinder และตรึง 105x68

## ทำไมเกณฑ์ไม่ถึง: หลักฐานว่าตัวอ้างอิง (gsr) เองมีอคติ ไม่ใช่เพียงแบบจำลองผิด
1. **กล่อง gsr ไม่ใช่จุดเท้า** สูงคงที่ 43 px (รู้จากรายงาน T16b) และเมื่อเทียบด้วยตา (ซ้อนจุดฉาย/จุดล่างกลางของกล่องบนภาพเฟรม 5000, 20000, 45000) จุดล่างกลางกล่องอยู่ที่ลำตัว/อกในโซนซ้าย (เหนือเท้า ~24 px) และบางโซนต่ำกว่าเท้า; ความต่างพิกเซลระหว่าง "ฉาย gsr เมตรด้วยแบบจำลอง" กับ "ล่างกลางกล่อง" มีค่า median ขึ้นกับ x: +24 px (x~750), +10 (1250), -3 (1750), -8 (2250), +2 (3250), -18 (3750) และ std 10-12 px
2. แต่กล่อง gsr **ไม่ใช่สุ่ม** แต่เป็นฟังก์ชันเรียบของพิกัดสนาม: polynomial องศา 7 ที่ฟิตกับคู่ (กล่อง, เมตร) ครึ่งหนึ่งได้ผลบนอีกครึ่ง median **0.30 / p95 0.86** แปลว่ากล่องถูกสร้างจากพิกัดสนามด้วยการคาลิเบรตภายในของเขาเอง ซึ่งเบี่ยงจากเท้าจริง · cylinder ที่ฟิตกับคู่ gsr เอง (ไม่ใช่ป้ายเส้น) ได้ held-out 0.74 / 2.23 โดย cy = 453 (ฟิตจากเส้นได้ 513): คนละสนามกัน
3. **พิกัดเมตรของ gsr เป็นกริด** x ทีละ 1.05 ม., y ทีละ 0.68 ม. (=105/100, 68/100; 114 และ 116 ค่าไม่ซ้ำ) ความคลาดจากการปัดอย่างเดียว ~0.33 ม. median ต่อให้แบบจำลองสมบูรณ์
4. **เวลา gsr กับวิดีโอไม่ตรงทุกเฟรม** (T16b: +-5 เฟรม): คนวิ่ง 5 ม./วิ x 0.12 วิ ~0.6 ม. ในคลิป MOT เลื่อนเวลา 0 ดีที่สุด (median 1.54; เลื่อน +-5 เฟรมได้ 1.6)
5. **แม้ใช้จุดเท้าอิสระ (MOT) polynomial องศา 5 ที่ฟิตกับคู่ MOT-gsr เอง (ใช้คู่เป็นหมื่น ไม่ใช่ 19) ก็ได้ held-out แค่ 0.60 / 1.53**: ตัวอ้างอิงนี้เองมีพื้นที่ต่ำสุด ~0.6/1.5 จึงไม่อาจแสดงว่า "<= 0.5 / <= 1.0" ได้ ไม่ว่าแบบจำลองจะดีแค่ไหน
6. ความคลาดของแบบจำลองเทียบ gsr (MOT) **เอนเอียงเป็นระบบ**: ฝั่งขวา-ไกล dx = -1.4..-2.4 ม., dy = +2.3 ม.; กลาง dy ~ +1.5..1.7 ม.; ซ้ายใกล้ ~0.6-0.9 ม. ผมแยกไม่ได้ว่าเป็นอคติของแบบจำลองหรือของ gsr (ดูด้วยตา 1 ตัวอย่างเฟรม 20000: ผู้เล่นที่เท้าอยู่บนเส้นวงกลมกลางสนาม แต่จุดฉายจากพิกัด gsr อยู่ห่างเส้น ~0.7-1 ม. ซึ่งเอนไปทาง gsr คลาด แต่เป็นตัวอย่างเดียว ไม่ใช่การพิสูจน์) · ไม่มีตัวอ้างอิงเมตรอิสระที่ดีกว่านี้ในเครื่อง

## ข้อสรุปตรง ๆ
- แบบจำลอง cylinder ดีกว่า homography เดียวชัดเจนในทุกการวัด (ป้ายสนาม: rms 1.3 px vs 67 px; จุดป้ายที่ไม่ใช้ 0.92 vs 3.8 ม.; MOT 1.5 vs 3.2 ม. แม้ homography ถูก gate เข้าข้าง) และให้ขนาดสนาม 104.9 x 68.8 ม. ที่สมเหตุสมผลโดยไม่ต้องเดา
- **เกณฑ์ข้อ 2 ตามที่เขียนไว้ (median <= 0.5, p95 <= 1.0 กับผู้เล่น gsr) ไม่ถึง ทุกโปรโตคอล:** 1.60 / 8.77 (กล่อง gsr) และ 1.54 / 3.17 (เท้า MOT) และผมเชื่อว่า**วัดให้ถึงไม่ได้**ด้วยข้อมูลนี้ (ข้อ 3-5 ข้างบน) ไม่ใช่เพราะหาแบบจำลองไม่ถึง

## ทางเลือก (ให้บลู/Claude ตัดสิน; ผลของแต่ละทาง)
1. **ทำระยะ B ต่อด้วย cylinder และยอมรับข้อ 2 แบบ "ผ่านบางส่วน"** (เหมือน F-26/F-28) · ผล: ได้ฟีเจอร์เร็วที่สุด ความแม่นเป็นเมตรบนคลิปจริงยังรายงาน "ไม่ทราบ" จนกว่าจะมีตัวอ้างอิงดีกว่า (ตัวเลขที่รู้: ป้ายสนาม 0.92 ม. median / 1.65 ม. max บนจุดป้ายที่ไม่ใช้ฟิต)
2. **ก่อนทำระยะ B ให้คนคลิกจุดตรวจ** ด้วย `cv/tools/calib_anchor.py --check` สไตล์ T30 (คลิกจุดสนามที่ไม่ใช่จุดฟิตบนเฟรมสุ่ม >= 20 เฟรม) แล้ววัดเป็นเมตรได้จริง ไม่พึ่ง gsr · ผล: ใช้เวลาคนราว 1-2 ชม. แต่ได้ตัวเลขที่เชื่อได้ (ตัวเครื่องมือนั้นเป็น T30 รองรับ homography ต่อเฟรม ต้องต่อกับแบบ cylinder อีกนิดในระยะ B)
3. **เปลี่ยนเกณฑ์ข้อ 2** เป็นเกณฑ์ที่วัดได้ เช่น "จุดป้ายที่ไม่ใช้ฟิต median <= 1.0 ม. และดีกว่า homography >= 3 เท่า" (ผมไม่ลดเกณฑ์เอง ต้องบลูตัดสิน)
4. ไม่ทำ T16p (ใช้ได้เฉพาะกล้องที่ไม่โค้ง) · ผล: คลิป SoccerTrack panorama ใช้คาลิเบรตไม่ได้ตามที่วัดไว้ใน WAVE4

## ข้อเสนอแถว domain-v1 v1.8 (ไว้ใส่เมื่อเลือกทางเลือก 1 หรือ 2; ผมไม่ได้แก้ docs/contracts)
| v1.8 | `Calibration` เพิ่มฟิลด์ `model_kind` (`homography` | `cylinder`, ค่าเริ่มต้นและข้อมูลเก่า = `homography`) และ `model_params` (cylinder: `{f, cy}` หน่วย px; `cx` = ครึ่งความกว้างภาพคงที่) · pitch->image และ image->pitch ต้องมีทั้งคู่ · valid เมื่อ: จุดที่รู้พิกัด >= 4 และจุดทั้งหมด >= 8 (cylinder), ค่า finite, f > 0, ไม่ร่วมเส้นตรง, rms ต่ำกว่าเกณฑ์ที่ตั้ง; ข้อมูลเสื่อมคืน invalid ไม่เดา · fingerprint ของตัวฉาย T16m ต้องรวม `model_kind` และ `model_params` |
(ชื่อฟิลด์เป็นข้อเสนอ ปรับได้)

## ไฟล์ที่เปลี่ยน
- `cv/tools/t16p_extract_gsr.py` (ใหม่), `cv/tools/t16p_panorama.py` (ใหม่), `cv/tests/test_t16p_panorama.py` (ใหม่), `docs/plan/handoffs/cal.md` (ใหม่)
- ไม่แตะ `.NET`, Storage, UI, docs/contracts

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `python -I -m pytest cv/tests/test_t16p_panorama.py -q` | เครื่องบลู (python 3.12 ระบบ ไม่มี cv\.venv) | PASS 9/9 |
| `python -I cv/tools/t16p_panorama.py` (ระยะ A) | เครื่องบลู | ตัวเลขข้างบน |
| `python -I -m pytest cv/tests -q --continue-on-collection-errors` ทั้งชุด | เครื่องบลู (python ระบบ ไม่มี `cv\.venv`) | 193 PASS, 2 FAIL, 28 ERROR ใน 250 วินาที: **ไม่ใช่จากงานนี้** (รอบนี้เพิ่มแต่ไฟล์ใหม่) สาเหตุที่เห็นคือไม่มี venv: `ModuleNotFoundError: sklearn` (test_cli_team) และชุด test_cli_run ต้อง venv; ไม่ได้ไล่ดู 2 FAIL ทีละตัว จึงสรุปว่า **ชุดเต็มไม่ผ่านบนเครื่องนี้และต้องรันซ้ำหลังสร้าง `cv\.venv`** |
| `scripts/verify.ps1` | - | NOT RUN: ไม่ได้แตะ .NET ในรอบนี้ (หยุดก่อนระยะ B) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify + pytest ผ่านไม่มีคำเตือน | ทำบางส่วน | pytest ไฟล์ใหม่ผ่าน 9/9; verify.ps1 NOT RUN (ไม่แตะ .NET); pytest ทั้งชุด 193 PASS / 2 FAIL / 28 ERROR เพราะไม่มี cv\.venv (ดูตารางทดสอบ) |
| 2 ระยะ A median <= 0.5 / p95 <= 1.0 | **FAIL (ไม่ถึง)** | 1.60/8.77 (กล่อง gsr, 294,601 จุด, 13,525 เฟรม), 1.54/3.17 (เท้า MOT, 26,299 คู่, 1,196 เฟรม); พร้อมหลักฐานว่าตัวอ้างอิงจำกัดที่ ~0.3-0.6 / 0.9-1.5 |
| 3 คณิต | ทำแล้วฝั่ง Python | ภาพ->สนาม->ภาพ < 0.5 px, ข้อมูลเสื่อม -> ValueError; ไม่มีแถบ (ไม่ใช้แบบแถบ) |
| 4-6 | NOT RUN | อยู่ในระยะ B ซึ่งหยุดไว้ |

## Dependency ใหม่
- ไม่มี (NumPy, OpenCV, SciPy มีอยู่แล้วใน runtime ของ cv; ไม่แตะ docs/licenses.md) · ข้อมูล SoccerTrack v2 CC BY 4.0 ใช้เฉพาะวัดผล ไม่ commit ข้อมูลหรือภาพ · ไม่ใช้โมเดลคาลิเบรตที่ไลเซนส์ไม่ผ่าน (F-06)

## คำถามถึง Claude/บลู
- เลือกทางเลือก 1-4 ข้างบน (ผมแนะนำ 2 ถ้าอยากได้ตัวเลขเมตรที่เชื่อได้ หรือ 1 ถ้าต้องการฟีเจอร์ก่อน)

## งานถัดไปที่ทำได้
1. ถ้าเลือก 1/2: ระยะ B ตามแคปซูล (Calibration.model_kind + migration 0007 + ตัวฉาย T16m + หน้า Calibrate) โดยพอร์ต `Model` cylinder จาก `cv/tools/t16p_panorama.py` เป็น .NET (ฟังก์ชัน forward/backward ปิดรูปแบบ ไม่ต้อง Newton)
2. ถ้าเลือก 2: คลิกจุดตรวจ 20 เฟรมด้วย `calib_anchor.py --check` แล้วเพิ่มสคริปต์ให้ใช้โมเดล cylinder ตรวจ
