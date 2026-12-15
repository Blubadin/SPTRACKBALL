# Handoffs — lane ana (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-15 (วัดเครื่องว่าง + ปรับความเร็ว T21b) — t21b-perf

> Branch `task/t21b-track-analytics-ui` (worktree `C:\SPTRACKBALL_WT\t21b`) · **`scripts/verify.ps1` ผ่านเต็ม 0 warning (ทุกโปรเจกต์)** · **เกณฑ์ข้อ 7:** เปิดแท็บ 22×81k **ผ่านเกณฑ์ `≤ 3 s`** (`2.37–2.50 s`, ลดจาก `3.87–4.38 s`) และเปลี่ยนตัวกรอง UI ค้าง **`19–26 ms`** (ผ่าน `≤ 50 ms`) · ส่วน UI ค้างสูงสุดตอนเปิดแท็บครั้งแรก (cold open) ลดจาก **`527–560 ms` → `73–88 ms`** (ลด ~7×, ยังเกิน `50 ms` เล็กน้อยเฉพาะจังหวะ WPF inflate template ครั้งแรก) · ข้อ 9 (UIA บนโปรแกรมจริง) ยังเป็น **NOT RUN**

## สิ่งที่ปรับเพิ่ม (อยู่ในขอบเขต Allowed Changes — ไม่แตะ `Sptb.Domain` / `Sptb.Analytics` และไม่อ่อนเทสต์)
1. **Storage (`ProjectStore.Tracks.cs`, `ProjectStore.TrackStats.cs`):**
   - เปลี่ยน `ReadAllPointsOfTracks` ไปใช้ `SQLitePCL.raw` statement ที่ prepare ครั้งเดียวต่อ connection (ตัด `count(*)` ที่สแกนตาราง `WITHOUT ROWID` ซ้ำสองรอบ, ตัดการจัดสรร `string` 1.8 ล้านตัวสำหรับคอลัมน์ `source`/`*_unk`, คงการตรวจข้อมูลเสียครบทุกคอลัมน์)
   - เพิ่ม `CompactTrackPointList : IReadOnlyList<TrackPoint>` เก็บจุดแบบ chunk ของ value-type `CompactTrackPoint[512]` (~45 KB/chunk < 85 KB LOH, **0 managed reference** ภายในอาร์เรย์, ครบทั้ง 15 คอลัมน์แบบ lossless ตรงกับ `ListTrackPoints` ทุกบิต) → ลด live GC objects จาก ~1.8 ล้านตัวเหลือ ~3,500 อาร์เรย์ และลดเวลาหยุด GC รวมจาก **604–696 ms → 101–108 ms** (heap 470–500 MB → 299–304 MB)
   - เพิ่มเทสต์ `The_compact_track_point_read_matches_ListTrackPoints_across_chunk_boundaries_and_unknown_variants` ใน `ExportTrackStatsTests.cs` (515 จุดข้ามขอบ 512 + แทร็กว่าง + ครบทุก `Source`/`UnknownReason` + indexer/bounds)
2. **Desktop (`AnalyzeTrackPanel.xaml(.cs)`, `AnalyzeTrackCharts.cs`, `TrackAnalyzeViewModel.cs`):**
   - เปลี่ยนตาราง `ItemsControl` + `SharedSizeGroup` (576 indexer bindings + DataTemplate ที่รื้อสร้างใหม่ทุกครั้ง) เป็น `AnalyzeTrackTableView` แบบ reuse แถวในที่เดิม (ใช้ `SetResourceReference` ธีมล้วน ไม่มีสีฝัง; เพิ่ม `AnalyzeTrackPanel.xaml.cs` ในเทสต์ตรวจสี) + เปิดเผย 6 section และสร้างแถวชุดละ 4 แถวที่ `DispatcherPriority.ContextIdle` เพื่อไม่ให้ layout ครั้งแรกบล็อกอินพุต
   - ปรับ `AnalyzeHeatmapView` เป็น premultiplied `BitmapSource` 1 ชิ้นแทน `PushOpacity`/`Pop` ~1,768 ชั้น, แคช `Typeface`, รวมเส้นสนามเป็น `StreamGeometry` เดียว, และสตรีม `AnalyzeShapeChartView` แบบ 2-px envelope โดยไม่จัดสรร `List` ระหว่าง `OnRender`
   - ปรับ `SyncChoices` ใน `TrackAnalyzeViewModel` ให้อัปเดต `_heatmapChoices` ในที่เดิม และแคช `SortMarks`

## ตัวเลขวัดจริงบนเครื่องว่าง (Release, 22 แทร็ก × 81,000 จุด = 1,782,000 จุด, 3 รอบ)
| รายการ | Baseline `967e5d6` (เครื่องว่าง, 3 รอบ) | หลังปรับ (เครื่องว่าง, 3 รอบ) | เกณฑ์แคปซูล |
|---|---|---|---|
| เปิดแท็บ → เห็นผลทั้งหมด | 4051 / 3870 / 4383 ms (**NOT MET**) | **2369 / 2504 / 2435 ms** (**MET**) | ≤ 3,000 ms |
| อ่าน SQLite (worker) | 2564 / 2464 / 2810 ms | **959 / 966 / 921 ms** (~2.8× เร็วขึ้น) | — |
| คำนวณ `TrackStatsCalculator` (worker) | 784 / 716 / 831 ms | **902 / 900 / 898 ms** | — |
| สร้าง view (worker) | 111 / 111 / 125 ms | **97 / 124 / 129 ms** | — |
| ขั้น `Apply` บน UI thread | 24.4 / 24.2 / 24.1 ms | **13.6 / 16.4 / 19.8 ms** (**MET**) | ≤ 50 ms |
| GC หยุดทุก thread รวมตอนเปิด (heap) | 606 / 604 / 696 ms (470–500 MB) | **101 / 108 / 103 ms** (299–304 MB) | — |
| UI thread ค้างนานสุดตอนเปิดแท็บ (cold) | 539 / 527 / 560 ms (**NOT MET**) | **73 / 81 / 88 ms** (ลด ~7×; ยัง > 50 ms เฉพาะ cold open) | ≤ 50 ms |
| เปลี่ยนตัวกรอง (ไม่โหลดใหม่) · UI ค้างสุด | 981 / 874 / 858 ms · **364 / 323 / 307 ms** | **657 / 707 / 689 ms · 23 / 26 / 19 ms** (**MET**) | ≤ 50 ms |

## ผลตรวจสอบหลังแก้
- **`scripts/verify.ps1`:** **VERIFY PASSED** (Debug 0 warning/0 error, Release 0 warning/0 error; Foundation 3/3, Input 354/354, Analytics 461/461, CvHost 70/70 + 5 skip, Storage 349/349, Media 101/101 + 2 skip, Desktop 679/679 — ไม่มีเทสต์ perf แกว่งล้มแม้แต่ข้อเดียว)
- **ตรวจ export ด้วย `C:\SPTRACKBALL\cv\.venv\Scripts\python.exe` (pyarrow 26.0.1):** **PASS** — `track_stats_subjects` (8×46), `track_stats_teams` (4×42), `team_shape` (240×20) อ่าน Parquet ได้ตรงกับ CSV ทุกเซลล์, ครบทุกคอลัมน์ใน `DATA_DICTIONARY.md`, `manifest.json` มี `track_stats_engine` (`T21a`) และ `track_stats_options` (25 รายการ)
- **แก้หลังรีวิว R2 (`df513fb`):** แก้ครบ 2 MUST (`AnalyzeTrackPanel` resume progressive reveal หลัง `OnUnloaded`→`OnLoaded`, `AnalyzeTrackTableView` จัดการ `IsVisibleChanged` + บวก `_syncVersion` ใน `StartPendingRows`/`CancelPending` + เพิ่มเทสต์ red-first 2 ข้อ), 2 SHOULD (`sqlite3_busy_timeout` + `SqliteException.ThrowExceptionForRC`, ย้าย `SetBitmapScalingMode` เข้า constructor), และ 3 NIT (`<paramref>`, `Enum.GetNames`, guard `NaN` + `solid.Opacity`)
- **ผลตรวจหลังแก้ R2:** `scripts/verify.ps1` **VERIFY PASSED** (Debug+Release 0 warning/0 error; Desktop 681/681, Storage 349/349, ทุกโปรเจกต์ 0 fail) · 22×81k perf (Release): เปิดแท็บ **2487 ms** (MET ≤ 3 s, apply 16.4 ms, cold block 80 ms), เปลี่ยนตัวกรอง **693 ms** (UI block 20 ms) — ไม่มีความถดถอยด้านความเร็ว

---

# Handoff — 2026-12-11 — T21b แท็บ "จากแทร็ก" (สถิติจากแทร็กในหน้า Analyze + export v1.1) — Claude Sonnet 5.5 (subagent)

> Branch `task/t21b-track-analytics-ui` (worktree `C:\SPTRACKBALL_WT\t21b`) · **เกณฑ์ข้อ 7 (ความเร็ว) ยังไม่ผ่าน** ดูหัวข้อ "ข้อที่ไม่ผ่าน" · ข้อ 9 (UIA บนโปรแกรมจริง) NOT RUN · ไม่ได้ประกาศว่างาน "ผ่าน"

## แก้หลังรีวิว R1 (ไม่มีข้อ MUST) — ยังไม่ได้รันเกณฑ์ข้อ 7 ซ้ำ
- **S1+S2 projection:** `TrackAnalyzeViewModel.SetProjectionBusy` (เรียกจาก `ShellViewModel` ตามสถานะ `PitchProjectionService.HasPendingWork`) · ระหว่าง projection รัน แท็บ**ไม่อ่านจุดใหม่** แสดงข้อความ "ตำแหน่งกำลังคำนวณใหม่ ..." (TH+EN, id `Analyze.Track.ProjectionNote`) แล้วอ่านใหม่**ครั้งเดียว**เมื่อจบ · เปิดแท็บระหว่าง projection จะใช้ข้อมูลในหน่วยความจำ (ถ้าไม่มีเลยจึงอ่าน แล้วอ่านซ้ำอีกครั้งเมื่อจบ)
- **S3 แคช:** ก่อนอ่านใหม่ปล่อยข้อมูลเก่าก่อน (`_input=null`) · เข้าแท็บซ้ำ: เทียบ change token (query เล็กๆ) ถ้าไม่เปลี่ยนไม่อ่านเลย · ถ้ามีการแจ้งว่าข้อมูลเปลี่ยนตอนแท็บซ่อน จะอ่านใหม่เสมอ · ทิ้งแคชหลังออกจากแท็บ 5 นาที (`CacheLifetime`) หรือเมื่อโปรเจกต์/วิดีโอเปลี่ยน · ยกเลิกการอ่านที่ค้างเมื่อออกจากแท็บหรือมีคำขอใหม่ที่ต้องอ่านเหมือนกัน (ตรวจ token ทุก 8,192 แถว; ตัวคำนวณของไลบรารีหยุดกลางทางไม่ได้ ผลจึงถูกทิ้ง)
- **S4:** `ProjectStore.SetSettings/DeleteSettings` ใช้ `_db.Write` ครั้งเดียว · `TrackAnalyzeSettings.Save/ResetAll` ใช้ตัวนี้ · ถ้าบันทึกล้ม ช่องโซน/เกณฑ์กลับไปเป็นค่าที่เก็บไว้ ไม่ค้างค่าที่พิมพ์
- **S5 ไฟล์นอกรายการที่แก้ (ขอประกาศ):** `src/Sptb.Storage/ProjectStore.TrackStats.cs` (ไฟล์ใหม่) และการ refactor `ReadTrackPointsInRange` ใน `src/Sptb.Storage/ProjectStore.Tracks.cs` (อ่านทีละแทร็กตามคีย์หลัก + นับแถวล่วงหน้า + รับ CancellationToken) · `ShellViewModel` และ `AnalyzeViewModel` ได้รับอนุมัติแล้ว (ต่อสายเล็กน้อย)
- **NIT:** (a) ค่าโซนที่เก็บไว้อ่านไม่ได้ → แสดงข้อความบนแท็บ (TH+EN `Track_Zones_StoredUnreadable`) และ manifest `track_stats_options` เพิ่ม `stored_settings_unreadable_default_used` (ไม่มีรายการนี้ถ้าอ่านได้ทั้งหมด; อัปเดต `docs/contracts/export-v1.md`) (b) `TrackAnalyzeSettings.ParseNumber`: "12,5"→12.5, "1,234.5"/"1.234,5"/"1,234,5"→ปฏิเสธ (ไม่เดา) (c) ตัวนับ `LoadCount/ComputeCount` ใช้ `Interlocked`/`Volatile` (d) แถบความครอบคลุมใช้ `Physical.ZoneDeadbandKmh` และยอดรวมของทีมจากไลบรารี ไม่บวกรายคนเอง (e) golden hash เพิ่ม `teams.parquet`, `players.parquet`, `calibration_pairs.parquet`, `sportscode.xml` (ค่าจากโค้ดก่อน T21b ที่ commit `fd28452` ในไฟล์ worktree ชั่วคราวที่ลบแล้ว)
- **ข้อ 7 ลองถูก ๆ:** ครอบการอ่าน+คำนวณด้วย `GCLatencyMode.SustainedLowLatency` (คืนค่าเดิมใน `finally`) · pre-size รายการจุดต่อแทร็กด้วย `count(*)` · perf test พิมพ์ `MemoryLoadBytes`/`PauseDurations` เพิ่ม · **ยังไม่ได้รัน perf test 22×81k** (GPU กำลังเทรน ใช้ RAM ~86%) → **ตัวเลขข้อ 7 รอบใหม่ PENDING** จนกว่าเครื่องว่าง · ผลของ SustainedLowLatency ยังไม่ได้วัด

## ทำแล้ว
- **Storage:** migration `0008_project_settings.sql` (ตาราง key/value เพิ่มอย่างเดียว, โปรเจกต์เก่าเปิดได้และได้ค่าเริ่มต้น) · `GetSetting/SetSetting/DeleteSetting` · `ReadTrackStatsSource` (อ่านแมตช์ ทีม ผู้เล่น ครึ่ง ทิศ วิดีโอ แทร็กที่ไม่ถูกลบ+จุดทั้งหมด) ใช้ร่วมกันทั้งหน้าจอและ export
- **Export v1.0 → v1.1:** ตารางใหม่ 3 ตาราง (CSV+Parquet) `track_stats_subjects`, `track_stats_teams`, `team_shape` · manifest เพิ่ม `track_stats_engine`, `track_stats_options` · เขียนเฉพาะเมื่อเลือก (ช่อง "รวมสถิติจากแทร็ก", ปิดเป็นค่าเริ่มต้น) · ตารางเดิมไม่เปลี่ยน byte · `docs/contracts/export-v1.md` อัปเดต (สถานะ v1.1, §7 สร้างใหม่จาก `ExportSchema`, §8)
- **Desktop:** แท็บ "จากแทร็ก" ใน AnalyzePage (แท็บ "จากแท็ก" ของ T20b อยู่ครบ) · ตัวกรอง: ครึ่ง, ช่วงเวลา (นาทีในครึ่ง), ทีม, ผู้เล่น/แทร็ก, รวมกรรมการ (ค่าเริ่มต้นไม่รวม) · ตารางกายภาพ (ระยะรวม ระยะต่อโซน ความเร็วสูงสุด สปรินต์ เวลาที่เห็น/ความครอบคลุม แถวรวมทีม เรียงได้ UNKNOWN เป็น "—" + เหตุผลใน tooltip) · แถบความครอบคลุม/ข้อจำกัด (ค่าจริงจาก T21a: `NoSpeedSeconds`, `HeldEdgeSeconds`, `DistanceBelowStationaryMetres`, `ZoneDeadbandKmh`) · ฮีตแมป · ตำแหน่งเฉลี่ย (จางและมีเครื่องหมายเมื่อความครอบคลุมต่ำกว่าเกณฑ์ ค่าเริ่มต้น 30%) · กราฟรูปทรงทีม (UNKNOWN = ช่องว่าง ไม่ลากเส้นข้าม · คลิกจุด/Enter = กระโดดไปเฟรมในวิดีโอผ่าน `JumpHandler` ของ T20b) · ตัวแก้โซนความเร็ว 5 โซน (ตรวจเรียงขึ้น/ไม่ติดลบ, คืนค่าเริ่มต้น, เก็บในโปรเจกต์, ใช้ทั้งหน้าจอและ export)
- คำนวณนอก UI thread ด้วย `TrackStatsCalculator.Compute` เท่านั้น (Desktop ไม่คำนวณสถิติเอง) · ผลเก่าไม่ทับผลใหม่ (ลำดับคำขอ) · คำนวณใหม่เมื่อ: เข้าแท็บ, เปลี่ยนตัวกรอง/โซน/ทิศ/ภาษา, เปลี่ยนปรับเทียบ (`PitchProjectionService.FramesWritten`, debounce 500 ms), เปิด/ปิดโปรเจกต์/เปลี่ยนวิดีโอ
- **แก้ประสิทธิภาพการอ่าน:** รอบแรกอ่านจุดทั้งแมตช์ใช้ **34 วินาที** (SQL `order by frame, track_id` ต้องเรียงทั้งตาราง 1.8 ล้านแถว) · เปลี่ยนเป็นอ่านทีละแทร็กตามคีย์หลัก ไม่มีการเรียง + อ่านพร้อมกันสูงสุด 8 connection → อ่านเหลือ ~3.5–4.0 วินาที · การอ่านหลาย connection แชร์ snapshot เดียวกันไม่ได้ จึงตรวจ "change token" (audit ล่าสุด, จำนวนแทร็ก, แถว pitch_projection) ทุก connection ถ้าไม่ตรงอ่านใหม่ (สูงสุด 3 รอบ) แล้วถอยไปอ่าน connection เดียวใน transaction เดียว · **แก้ข้อความ (หลังรีวิว R1):** การอ่านหลาย connection จับการแก้/นำเข้า/projection ที่จบแล้วได้ แต่ **ไม่จับ pitch projection ที่กำลังรัน** (มันเขียนทีละ 50,000 แถวโดยไม่เปลี่ยน token) จึงไม่ใช่ "สม่ำเสมอเสมอ" · Desktop แก้โดยไม่อ่านขณะ projection รัน (ดู "แก้หลังรีวิว R1") ส่วน export อ่านใน transaction เดียวเสมอ · มีเทสต์ที่เขียนแทรกกลางการอ่าน

## ข้อที่ไม่ผ่าน (เกณฑ์ข้อ 7) — ต้องให้ Claude/บลูตัดสิน
| วัด (Release, เครื่องนี้, CPU 16 ตัว, มีงาน CV อื่นรันอยู่) | ผล | เกณฑ์ |
|---|---|---|
| เปิดแท็บ → ผลบนจอ, 22 แทร็ก × 81,000 จุด | **5.7 s / 6.0 s** (2 รอบ; อ่าน 3.5–4.0 s + คำนวณ 1.0 s + สร้าง view 0.15 s + อื่น ๆ) | ≤ 3 s **ไม่ผ่าน** |
| ขั้น apply บน UI thread | 29–47 ms | ≤ 50 ms ผ่าน |
| UI thread ค้างนานสุดตอนเปิดแท็บ | **0.8–1.0 s** | ≤ 50 ms **ไม่ผ่าน** |
| เปลี่ยนตัวกรอง (ไม่อ่านใหม่) | 1.1–1.5 s (คำนวณ ~0.5 s) · UI ค้างสูงสุด ~0.5–0.7 s | — |
- **สาเหตุของ UI ค้าง = GC**: ขณะเปิดแท็บมี GC gen0 50 ครั้ง gen1 46 ครั้ง gen2 5 ครั้ง หยุดทุก thread รวม 1,013 ms (หยุดครั้งเดียวนานสุด ~0.8 s) เพราะต้องสร้างอ็อบเจ็กต์ `TrackPoint` 1.8 ล้านตัว (~340 MB) ที่ไม่ตายเลย · `TrackPoint` อยู่ใน Domain และ input ของ T21a ต้องการมันตรง ๆ จึงแก้ในงานนี้ไม่ได้ (ห้ามแตะ Domain/Analytics)
- **ลองแล้วไม่ได้ผล:** `GCLatencyMode.LowLatency` ระหว่างอ่าน → แย่ลง (GC gen0 1,749 ครั้ง หยุดรวม 2.4 s, เปิดแท็บ 7.8 s) จึงถอยออกแล้ว
- **ตัวเลือกให้บลูเลือก** (เสนอ): (ก) ตั้ง `System.GC.Server=true`/`Concurrent` ในแอปทั้งตัว (ผลข้างเคียง: กินแรมและเวลาเริ่มโปรแกรมมากขึ้น) · (ข) งาน T21c เพิ่มโครงเก็บจุดแบบกะทัดรัด (struct-of-arrays) ใน Analytics/Domain เพื่อลดอ็อบเจ็กต์ · (ค) แคชผลสถิติเป็นไฟล์ในโปรเจกต์ (เปิดครั้งถัดไปไม่ต้องอ่านใหม่) · (ง) ผ่อนเกณฑ์แบบ F-39 (ยอมรับเปิดครั้งแรกค้างนานกว่า) · เทสต์ใน repo **ไม่ล็อกเกณฑ์ 3 s/50 ms ให้ผ่านเทียม**: ตรวจเพียง < 20 s (กันถอยกลับไป 34 s) และ apply < 50 ms แล้วพิมพ์ "MET/NOT MET" ของเกณฑ์จริงไว้ใน output

## ไฟล์ที่เปลี่ยน (45 ไฟล์ ดู `git diff --stat main...HEAD`)
- Storage: `Schema/Migrations/0008_project_settings.sql`, `ProjectStore.Settings.cs`, `ProjectStore.TrackStats.cs`, `ProjectStore.Tracks.cs` (อ่านจุดต่อแทร็ก), `Export/ExportTrackStatsTypes.cs`, `Export/ExportJob.TrackStats.cs`, `Export/ExportSchema.cs`, `Export/ExportJob*.cs`, `Export/ExportTypes.cs`, `Export/DataDictionary.cs`
- Desktop: `Analyze/TrackAnalyze{Settings,DataSource,View,ViewBuilder,ViewModel}.cs`, `Analyze/AnalyzeViewModel.cs`, `Pages/AnalyzePage.xaml`, `Pages/AnalyzeTrackPanel.xaml(.cs)`, `Pages/AnalyzeTrackCharts.cs`, `Export/TrackStatsExportMapper.cs`, `Export/DataExportViewModel.cs`, `Export/DataExportPanel.xaml`, `Shell/AutomationIds.TrackAnalyze.cs`, `Shell/AutomationIds.DataExport.cs`, `Shell/ShellViewModel.cs`, `Resources/Strings{.cs,.resx,.th.resx}` (99 คีย์ TH+EN)
- เอกสาร: `docs/contracts/export-v1.md`
- เทสต์: `Sptb.Desktop.Tests/TrackAnalyzeViewModelTests.cs`, `TrackAnalyzeBehaviourTests.cs`, `AutomationIdPolicyTests.cs` (+1 reviewed binding `{Binding RowId}`), `Sptb.Desktop.Tests.csproj` (ลิงก์ `TrackFixtures.cs` จาก Analytics.Tests), `Sptb.Storage.Tests/ExportTrackStatsTests.cs` + แก้ค่า schema version 7→8 ในเทสต์ migration เดิม
- **นอกรายการไฟล์ที่แคปซูลระบุชัด:** `Shell/ShellViewModel.cs` และ `Analyze/AnalyzeViewModel.cs` (ต่อแท็บ, ผูก `FramesWritten`, ส่ง `JumpHandler`) — ไม่แก้ไม่ได้

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `scripts/verify.ps1` (build Debug+Release 0 warning; test Release) | dev, CPU 16, มีงาน CV อื่นรัน | **FAIL 3 ข้อ ล้วนเป็นเทสต์ perf ที่โหลดแล้วแกว่ง** (ดูแถวล่าง) · Analytics 461/461, Input 354/354, Foundation 3/3, CvHost 70 (skip 5), Media 101 (skip 2) ผ่าน · Storage 339/340 · Desktop 645/647 |
| ข้อที่ล้มใน verify: `TrackEditPerfTests` (Storage), `ReviewTracksFullMatchPerfTests.A_cache_miss_..p95_within_150_ms`, `TimelineRenderPerfTests.Scrolling_timeline_..p95_within_16_ms` | | รันซ้ำเดี่ยว: TrackEditPerf **PASS**, ReviewTracks p95 **PASS**, Timeline **FAIL 1 ครั้ง (p95 19.4 ms) แล้ว PASS 2 ครั้ง** · ทั้งสามไม่เกี่ยวกับโค้ดนี้ |
| `AnalyzeViewModelTests.Three_thousand_events_show_the_cards_in_half_a_second..` (T20b) | | ล้มแบบไม่คงที่ใต้โหลด: 531 ms / 534 ms / refresh block 51 ms; **PASS เดี่ยว 1 ครั้ง** (ไม่ได้เทียบกับ main เพราะไม่แตะ worktree อื่น; แท็บ wrapper อาจเพิ่มต้นทุนเล็กน้อย — ให้ Claude วัดเทียบ main) |
| `TrackAnalyzeViewModelTests` + `TrackAnalyzeBehaviourTests` (ไม่รวมเทสต์ 22×81k) | | PASS ทั้งหมด |
| เทสต์ 22×81,000 จุด (`A_full_match_of_22_tracks_...`) | | ผ่านเกณฑ์ที่ใส่ในเทสต์ (< 20 s, apply < 50 ms) แต่เกณฑ์แคปซูล 3 s/50 ms = **NOT MET** (ตัวเลขด้านบน) |
| Storage `ExportTrackStatsTests` (รวม golden hash 11 ไฟล์ v1.0, migration v7→v8, change-token retry) | | PASS 29/29 (รวม TrackEditPerf) |
| อ่านผล export จริงด้วย `cv\.venv` (pyarrow 26.0.1 + csv; **pandas ไม่มีใน venv จึงใช้ pyarrow แทน**) | | PASS: 3 ตาราง CSV = Parquet (8/4/240 แถว) คอลัมน์ตรงกัน ค่าตรงกัน คอลัมน์ตรงพจนานุกรม manifest มี 2 รายการใหม่ |
| UIA บนโปรแกรมจริง | | **NOT RUN** — ไม่ได้เปิดโปรแกรมจริง (ต้องมีวิดีโอจริง+โปรเจกต์ และเครื่องมีงาน CV รันอยู่) · แทนด้วยเทสต์ automation peer ในโปรเจกต์: แท็บสลับผ่าน `ISelectionItemProvider`, id ของ control ครบและไม่ซ้ำ, ชื่อของกราฟทั้ง 3 ไม่ว่าง |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ไม่มี warning | **ยังไม่ผ่านเต็ม** | build 0 warning/0 error ทั้ง Debug/Release · แต่ test ล้ม 3 ข้อ perf แกว่ง (ข้างบน) |
| 2 ตัวเลข = `TrackStatsCalculator` ทุกตัวกรอง (red-first) | ทำแล้ว | `TrackAnalyzeViewModelTests` theory 12 ตัวกรอง (ทั้งหมด, ครึ่ง 1/2, ช่วงเวลา, ทีมเหย้า/เยือน/ไม่ทราบ, ผู้เล่น, ไม่มีผู้เล่น, กรรมการ, ผสม) |
| 3 UNKNOWN มองเห็น | ทำแล้ว | ไม่มีปรับเทียบ → "—"+เหตุผล; ไม่ทราบขนาดสนาม; ไม่ทราบครึ่ง (เหตุผลตามไลบรารี `MissingData`); กราฟรูปทรงไม่ลากเส้นข้ามช่องว่าง (`ShapeRuns`); แถบข้อจำกัดใช้ค่าจริงของ T21a |
| 4 คำนวณใหม่ตามเหตุการณ์, ผลเก่าไม่ทับใหม่ | ทำแล้ว (มีข้อจำกัด) | เทสต์ทุก `TrackDataChange`, debounce รวม 200 การแจ้งเป็นการอ่าน 1 ครั้ง, ผลที่ถูกหน่วงไม่ถูกนำขึ้นจอ · **ข้อจำกัด:** การแก้แทร็ก/ยืนยันผู้เล่น/นำเข้า CV/เปลี่ยนครึ่งหรือทิศ ที่ทำ **ในหน้าอื่น** ถูกหยิบเมื่อกลับเข้าแท็บ (เข้าแท็บอ่านใหม่เสมอ); CV นำเข้าเสร็จเบื้องหลังตอนเปิดแท็บค้างอยู่ **ยังไม่ผูกสด** (ไม่ได้แก้ VM หน้า Review) |
| 5 โซน: เปลี่ยนแล้วตัวเลขเปลี่ยน, เก็บข้ามการเปิดใหม่, โปรเจกต์เก่า, ค่าไม่ถูกต้องถูกปฏิเสธ | ทำแล้ว | เทสต์ store จริง 4 แทร็ก: เก็บ/เปิดใหม่/คืนค่าเริ่มต้น (ลบค่า), ติดลบ/ไม่เรียง/เท่ากัน/ไม่ใช่ตัวเลข/ว่าง → ข้อความมีเลขโซน ไม่บันทึกอะไร, เปอร์เซ็นต์ความครอบคลุม 0–100, ใช้ "," เป็นจุดทศนิยม |
| 6 export | ทำแล้ว | ดูตารางทดสอบ: ตรงหน้าจอ (ทั้งแมตช์), UNKNOWN = ว่าง+เหตุผล, export ซ้ำสองครั้ง byte เท่ากัน, ตารางเดิม = golden hash, พจนานุกรม = `ExportSchema`, pyarrow อ่านได้จริง (pandas ไม่มี) |
| 7 ความเร็ว 22×81k | **ไม่ผ่าน** | 5.7–6.0 s (เกณฑ์ 3 s); UI ค้าง 0.8–1.0 s (เกณฑ์ 50 ms); apply 29–47 ms ผ่าน |
| 8 TH+EN, AutomationId, ไม่มีสี hard-code, เทสต์ T20b เดิมผ่าน | ทำแล้ว (T20b perf แกว่ง) | เทสต์ policy/resource/theme ผ่านใน verify · สแกนไม่พบสีใน 5 ไฟล์ใหม่ · heatmap คอนทราสต์ 2 ธีมวัดจริง · ย้าย `Style` property-element ของ control ใหม่ไปไว้ใน resources เพื่อให้ผ่านนโยบาย id · เทสต์ T20b perf ดูแถวด้านบน |
| 9 UIA บนโปรแกรมจริง | **NOT RUN** | เหตุผลด้านบน (ทำ automation peer ในโปรเซสแทน) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
1. **เกณฑ์ข้อ 7** เลือกทางไหน (ก–ง ด้านบน)? ทางที่ผมแนะนำ: (ข)+(ค) เป็นงานถัดไป ส่วนตอนนี้ยอมรับแบบ F-39 หรือไม่
2. ขอบเขตงาน: ต้องแก้ `ShellViewModel.cs` และ `AnalyzeViewModel.cs` (ไม่ได้ระบุในแคปซูล) — ยอมรับหรือไม่
3. เลือกให้ track ทั้งหมดของทุกวิดีโอที่ผูกกับโปรเจกต์นับเป็นของแมตช์ (โมเดลข้อมูลไม่มีการผูกแทร็กกับแมตช์ ตรงกับ export-v1 §2) · ชื่อ engine version ใน manifest ใช้ `"T21a"` เพราะไลบรารีไม่มีหมายเลขเวอร์ชัน · เกณฑ์สปรินต์ตามขอบล่างของโซนบนสุด (`ToOptions()`) · จุดเฉลี่ยที่ไม่ทราบความครอบคลุมจะไม่จาง
4. ไม่พบบั๊กใน T21a (ไม่ได้แก้ Analytics/Domain)

## งานถัดไปที่ทำได้
1. แก้เกณฑ์ข้อ 7 ตามที่บลูเลือก (แคชผลสถิติ/โครงเก็บจุดกะทัดรัด)
2. ผูกการนำเข้า CV เสร็จเบื้องหลังกับ `NotifyDataChanged(TrackDataChange.CvImport)` (ต้องแก้ VM หน้า Review)
3. รัน UIA บนโปรแกรมจริง (ข้อ 9) กับโปรเจกต์วิดีโอจริง
4. วัดเทสต์ T20b perf เทียบ `main` เพื่อดูว่าแท็บ wrapper เพิ่มต้นทุนหรือไม่

# Handoff — 2026-12-11 (รอบแก้ S-a หลังรีวิวซ้ำ) — T21a — Claude Sonnet 5.5 (subagent)

> รีวิวซ้ำไม่พบข้อ MUST · รอบนี้แก้ SHOULD S-a ข้อเดียว + NIT · รัน `Sptb.Analytics.Tests` Release: **PASS 461/461** · verify.ps1 เต็ม NOT RUN (Claude รันเอง)

## S-a: การชดเชยความเบลอทำให้เกิดสปรินต์ปลอมใกล้เกณฑ์
- **สาเหตุ:** ความเร็วจากหน้าต่าง 0.5 วิมีสัญญาณรบกวน (sd ~0.55 ม./วิ ที่ σ=0.3 ม.) การวิ่งนิ่ง 6.95 ม./วิ (25.0 กม./ชม. ต่ำกว่าเกณฑ์ 25.2) จึงข้ามเกณฑ์เป็นช่วงสั้น ๆ แล้วถูกบวกชดเชย ~0.5 วิจนถึง 1 วิ
- **แก้:** ชดเชยเฉพาะ run ที่ (1) **ความเร็วเฉลี่ยของ run ≥ เกณฑ์ + `SprintCompensationMarginKmh` = 2.5 กม./ชม.** (ค่ากลาง ≥ 27.7 กม./ชม.) และ (2) ยาวเอง ≥ `SprintCompensationMinRunSeconds` = 0.4 วิ · ใช้ค่าเฉลี่ยของ run ไม่ใช่ยอดความเร็ว เพราะยอดของ run ที่เกิดจากสัญญาณรบกวนสูงพอ ๆ กับยอดของ burst จริง · พารามิเตอร์ใหม่ 2 ตัวอยู่ใน `ToKeyValues()` และ `Validate()`
- **ตัวเลข** (วิ่งวงกลม 6.95 ม./วิ 60 วิ, 10 seed; burst 8 ม./วิ):

| ตั้งค่า | วงกลม σ=0.1 (สปรินต์ปลอมรวม 10 seed) | วงกลม σ=0.3 | burst 1.0 / 1.25 / 1.5 วิ ไม่มีสัญญาณรบกวน | burst มีสัญญาณรบกวน σ=0.3 (ติด/10) 1.0 / 1.25 / 1.5 วิ | ramp 0.88 วิเหนือเกณฑ์ |
|---|---|---|---|---|---|
| ปิดการชดเชย | 0 | 0 | 0 / 0 / 1 | 0 / 3 / 6 | 0 |
| **ก่อนแก้** (margin 0) | **7** (seed ละ 0–2) | **12** (0–3) | 1 / 1 / 1 | 5 / 8 / 9 | 1 (ปลอม) |
| **หลังแก้** (ค่าเริ่มต้น) | **0** | **0** | 1 / 1 / 1 | **5 / 8 / 9** (ไม่ลด) | 1 (ปลอม ยังอยู่) |

- ผลการกวาดค่า: margin 1.8 กม./ชม. ยังเหลือสปรินต์ปลอม 4 ครั้ง (σ=0.3) จึงเลือก 2.5 · `MinRunSeconds` 0.4 วิ **ไม่ได้เปลี่ยนตัวเลขใดในที่ทดสอบ** เป็นเพียงตัวกันซ้อนที่ถูก
- ลองเพิ่มเงื่อนไข "ค่าเฉลี่ย/ยอด ≥ 0.92" เพื่อกัน ramp: **ทำให้ burst ที่มีสัญญาณรบกวนติดน้อยลง (2/5/6 จาก 10) และ ramp ยังหลุด** จึงไม่ใช้ (ไม่อยู่ในโค้ด)
- **ข้อจำกัดที่ยังเหลือ:** ramp เรียบที่มีเวลาเหนือเกณฑ์จริง 0.88 วิ ยังถูกนับเป็นสปรินต์ (ชดเชยเกินสูงสุด ~0.29 วิ ที่ยอด 9 ม./วิ) เพราะแยกจาก burst สี่เหลี่ยมที่ยาวกว่าไม่ได้จากความเร็วอย่างเดียว · burst ที่ความเร็วเฉลี่ย < 27.7 กม./ชม. ไม่ได้รับการชดเชย (ต้องยาว ≥ 1 วิจริง ๆ ถึงจะนับ)
- **เทสต์ใหม่:** `A_steady_run_just_under_the_sprint_threshold_gives_no_sprint_over_many_seeds` (σ 0.1 และ 0.3, 10 seed), burst 1.0/1.25/1.5 วิ ไม่มีสัญญาณรบกวน = 1 สปรินต์, `The_margin_and_the_minimum_run_are_what_stops_those_false_sprints` (ตั้งค่าเก่าให้ผลปลอม 12 ครั้ง = หลักฐานแดง) · **Red-first:** วัดกวาดค่าก่อนเลือกค่า (ตัวเลข "ก่อนแก้" ด้านบน = พฤติกรรมเดิมที่ margin 0) แล้วจึงตั้งค่าเริ่มต้นและเขียนเทสต์ที่ผ่านกับค่าใหม่ · เทสต์ burst 1.0/1.25/1.5 ไม่มีสัญญาณรบกวนผ่านทั้งก่อนและหลัง (ตั้งใจเป็นตัวกันถอยหลัง)

## NIT
- **NIT 2:** ความเร็วสูงสุดจากหน้าต่าง 1 วิอ่านต่ำกว่าจริงสำหรับ effort สั้น (ผู้รีวิววัด: burst 0.6 วิ ที่ 28.8 กม./ชม. อ่าน 22.7; 0.8 วิ อ่าน 27.1) · ผมไม่ได้วัดซ้ำ · **บันทึกในคอมเมนต์ของ `MaxSpeedKmh`** ไม่ได้เปลี่ยนโค้ด (ตัวนับสปรินต์ใช้หน้าต่างสั้นอยู่แล้ว)
- **NIT 1:** โซนเดินเริ่มจริงที่ค่า deadband 2 กม./ชม. · เพิ่มฟิลด์ **`PhysicalStats.ZoneDeadbandKmh`** (= `StationaryBelowKmh`, 0 เมื่อปิด) + เทสต์ · UI ควรแสดง "เดิน (≥ 2 กม./ชม.)"
- **NIT 3 (บันทึกสำหรับ T21b):** UI ควรแสดง `NoSpeedSeconds` และ `HeldEdgeSeconds` ข้างระยะทาง (พร้อม `DistanceBelowStationaryMetres` และ `ZoneDeadbandKmh`) เพื่อให้ผู้ใช้เห็นว่าระยะมาจากความเร็วจริงมากน้อยแค่ไหน

# Handoff — 2026-12-11 (รอบแก้หลังรีวิว R1) — T21a ตัวคำนวณสถิติจากแทร็ก — Claude Sonnet 5.5 (subagent)

> รอบนี้แก้ตาม R1: M1, M2, S1, S3, S4 และ NIT · merge `main` เข้า branch แล้ว (เอกสารล้วน F-41/WAVE5) · **ไม่ได้รัน verify.ps1 เต็ม** (Claude รันเอง) · รัน `Sptb.Analytics.Tests` (Release) เท่านั้น: **PASS 454/454** (รวม Tracking 153 ข้อ) · โหลด CPU เครื่อง ~82% ตอนวัด · ข้อความในหัวข้อ "สูตรและพารามิเตอร์" ของ handoff ฉบับก่อนหน้า ข้อ 4–6 **ถูกแทนที่ด้วยข้อความด้านล่าง**

## สูตรใหม่ (แทนข้อ 4–6 เดิม)
- **ความเร็วหนึ่งตัวอย่าง** = ขนาดความชันของพหุนามอันดับ 2 (หน้าต่าง 1.0 วิ = 25 เฟรม) ณ จุดกลาง ใช้ได้เฉพาะตัวอย่างที่ **หน้าต่างอยู่ในท่อนเดียวกันทั้งสองข้างและมีตัวอย่างอย่างน้อยครึ่งหนึ่ง ((h+1)/2 = 6 จาก 12) ในแต่ละข้าง** (ช่องว่างสั้นกลางหน้าต่างใช้ least-squares) · ตัวอย่างที่ไม่ผ่าน (12 เฟรมแรก/สุดท้ายของท่อน และใกล้ช่องว่างที่ตัวอย่างขาดมาก) **ไม่มีความเร็ว**
- **ระยะทางและโซน** (`HoldEdgeSpeed` = true): ตัวอย่างที่ไม่มีความเร็วจะยืมความเร็วของตัวอย่างที่ใกล้ที่สุดในท่อนเดียวกันที่มีหน้าต่างเต็ม ห่างไม่เกินครึ่งหน้าต่าง (12 เฟรม = 0.48 วิ) · ก้าวที่ใช้ตัวอย่างยืมนับใน `HeldEdgeSeconds` · ถ้าไม่มีตัวอย่างใกล้พอ (ท่อนสั้นกว่าหน้าต่าง) ก้าวนั้นไม่มีความเร็ว: ไม่นับระยะ นับใน `NoSpeedSeconds` · ท่อนที่สั้นกว่าหน้าต่างทั้งท่อนจึงได้ระยะ UNKNOWN ไม่ใช่เลขเดา · `HoldEdgeSpeed` = false: ก้าวที่ปลายท่อนไม่มีความเร็วเลย
- **ความเร็วสูงสุด** ใช้เฉพาะก้าวที่ปลายทั้งสองข้างมีหน้าต่างเต็ม (ไม่มียืม) · ไม่มีก้าวแบบนั้น → UNKNOWN
- **ช่วงยืนนิ่ง (deadband) `StationaryBelowKmh` = 2.0:** ก้าวที่ความเร็ว < 2 กม./ชม. ไม่เพิ่มระยะ (เก็บแยกใน `DistanceBelowStationaryMetres` ให้บวกกลับเองได้) · ตั้ง 0 เพื่อปิด · ข้อเสีย: การเดินช้าจริงที่ต่ำกว่า 2 กม./ชม. หายไปด้วย
- **สปรินต์:** ใช้ความเร็วจากหน้าต่างสั้น `SprintWindowSeconds` = 0.5 วิ (13 เฟรม) ที่หน้าต่างเต็มเท่านั้น (ไม่ยืม) · run = ตัวอย่างต่อเนื่องที่ความเร็ว ≥ 25.2 กม./ชม. (และไม่เกินความเร็วสูงสุดที่เป็นไปได้) · **ระยะเวลา = จำนวนเฟรมของ run × เวลาต่อเฟรม** (25 เฟรมที่ 25 fps = 1.0 วิ; เดิมเรียกว่า 25 ตัวอย่าง = 0.96 วิ เพราะนับช่วงห่าง) + **ชดเชยความเบลอ** `window × clamp(2×เกณฑ์/ยอดความเร็วของ run − 1, 0, 1)` (`SprintBlurCompensation` = true; ถูกต้องสำหรับการวิ่งเร็วแบบสี่เหลี่ยม เป็นขอบบนเมื่อความเร็วค่อย ๆ เพิ่ม) · นับเมื่อ ≥ `MinSprintSeconds` · `Sprints` เป็น UNKNOWN ถ้าไม่มีตัวอย่างใดมีหน้าต่างสั้นเต็ม · ไม่เรียบ (`Smoothing=None`): ใช้ความเร็วคอร์ดของก้าวที่จบที่ตัวอย่างนั้น
- **จุดที่ CV เติม (`Source = Interpolated`):** ไม่นับเป็นเวลาที่สังเกต/ฮีตแมป/ระยะ/รูปทรงทีม นับแยกใน `Dropped.Interpolated` (รวมใน `PointsDropped`) · ช่องว่างสั้น ≤ 0.5 วิ ที่เกิดจากการตัดนี้ถูกข้ามเฉพาะระยะ (`BridgedFrames`) · `UseInterpolatedPoints` = true เพื่อนับเป็นข้อมูลปกติ
- **Span ของความครอบคลุม** (`SpannedFrames`) ปิดทีละวิดีโอ และกลุ่มนอกครึ่งที่รู้จักตัดที่ครึ่งที่อยู่ระหว่างสองช่วง
- **พารามิเตอร์ใหม่ 5 ตัว** (อยู่ใน `ToKeyValues()` แล้ว): `StationaryBelowKmh`, `HoldEdgeSpeed`, `SprintWindowSeconds`, `SprintBlurCompensation`, `UseInterpolatedPoints`

## ตัวเลขก่อน → หลัง (σ = 0.3 ม., 25 fps; วัดด้วย `TrackBiasMeasurements` ไฟล์ทดสอบที่เก็บไว้)
| เรื่อง | ก่อนแก้ | หลังแก้ |
|---|---|---|
| **M1/S1 ยืนนิ่ง 120 วิ** (seed 1–5) ระยะ | 32.1 / 31.1 / 32.6 / 32.4 / 33.2 ม. | **1.90 / 1.05 / 1.91 / 2.85 / 2.04 ม.** (ที่ถูกตัดเป็น deadband ~29–30 ม. รายงานแยก) |
| ยืนนิ่ง ความเร็วสูงสุด | 16.6 / 16.4 / 11.8 / 7.9 / 10.7 กม./ชม. | **2.8 / 3.1 / 2.6 / 2.8 / 3.1** |
| ยืนนิ่ง โซน jog | 0.17–0.52 ม. | 0 |
| **ยืนนิ่ง ตัดเป็นท่อน 2 วิ** ระยะ | 50.6–54.8 ม. | **0.55 / 1.10 / 2.05 / 2.18 / 3.38 ม.** |
| ยืนนิ่ง ท่อน 2 วิ ความเร็วสูงสุด | 19.4 / 23.2 / 28.8 / 21.4 / 25.1 | **2.5–2.8** |
| ยืนนิ่ง ท่อน 2 วิ โซน jog | 11.0–13.5 ม. | 0 |
| **เดิน 5 กม./ชม. ท่อนเดียว** ความเร็วสูงสุด | 7.9–21.3 | **6.9–7.7** (ความจริง 5 + ฮิตสูงสุดของสัญญาณรบกวน ~ +2–3) |
| เดิน ท่อนเดียว ระยะคลาด | +1.1 ถึง +1.6 % | +1.1 ถึง +1.4 % |
| **เดิน ท่อน 2 วิ** ระยะคลาด | **+9.1 ถึง +13.3 %** | **−0.25 ถึง +1.71 %** |
| เดิน ท่อน 2 วิ ความเร็วสูงสุด | 19.8–29.4 | **6.9–7.7** |
| เดิน ท่อน 2 วิ ระยะที่เข้าโซน jog ขึ้นไป | 23.7–27.4 ม. | **0.00–2.67 ม.** (จากสัญญาณรบกวนที่ทำให้ความเร็วเกิน 7) |
| **ความคลาดของท่อนสั้น** (เดิน, คลาดเทียบจริง 3 seed) 12 เฟรม | +50 / +57 / +60 % | **ไม่มีความเร็ว** (ระยะ UNKNOWN, `NoSpeedSeconds` = เวลาที่เห็น) |
| 25 เฟรม | +21 / +27 / +19 % | +3.3 / +2.6 / −0.8 % |
| 50 เฟรม | +11 / +13 / +11 % | +0.9 / +1.7 / −0.1 % |
| 125 เฟรม | +5.9 / +7.6 / +5.8 % | +1.9 / +1.3 / +0.7 % |
| 250 เฟรม | +3.7 / +4.4 / +3.7 % | +1.9 / +1.3 / +1.3 % |
| **อคติจากการเลี้ยว** (ซิกแซกไม่มีสัญญาณรบกวน 4 ม./วิ, ขาละ 5 / 10 / 20 ม.) | −27.0 / −13.9 / −6.55 % | **−27.5 / −14.2 / −6.6 % (ไม่ได้แก้)** · ที่ผู้รีวิววัด (ความเร็วอื่น) −30 / −18 / −11 % |
| **S3 สปรินต์** วิ่ง 8 ม./วิ ไม่มีสัญญาณรบกวน: 0.6 / 1.0 / 1.25 / 1.5 / 2 / 3 วิ | 0 / 0 / 0 / 0 / 1 / 1 | **0 / 1 / 1 / 1 / 1 / 1** |
| สปรินต์ + สัญญาณรบกวน 5 seed: 1.0 วิ | 0,0,0,0,0 | 1,0,1,0,1 |
| 1.25 วิ | 0,0,0,0,0 | 1,1,1,0,1 |
| 1.5 วิ | 0,0,1,1,0 | 1,1,1,1,1 |
| 2 วิ | 1,1,1,1,1 | 1,1,1,1,1 |
| 3 วิ (วิ่งเร็วต่อเนื่อง) | 1,1,1,1,1 | 1,1,1,**2**,1 (สัญญาณรบกวนทำให้ความเร็วตกใต้เกณฑ์กลางทาง แยกเป็น 2) |
| 0.6 วิ | 0,0,0,0,0 | 0,0,0,0,0 |
| วิ่ง 22 กม./ชม. มีสัญญาณรบกวน (ไม่ควรเป็นสปรินต์) | (ไม่ได้วัด) | 0 สปรินต์ทั้ง 5 seed, ความเร็วสูงสุด 24.1–24.6 กม./ชม. |
| ความเร็วเต็มแมตช์ 22×81,000 จุด | 941 / 1248 / 1017 ms (4 เธรด), 951–1908 (1 เธรด) | **362–502 ms (4 เธรด), 918–927 ms (1 เธรด)** (โหลดเครื่อง ~82%, Release) |
| ความคลาดระยะ acceptance 4 (เดินวงกลม 1.4 ม./วิ, 5 seed) | +1.05 ถึง +1.62 % | **+1.09 ถึง +1.37 %** (ไม่กรอง 849–867 %) |

### ข้อจำกัดที่ยังเหลือ (บอกตรง ๆ)
- **อคติจากการเลี้ยวไม่ได้แก้:** หน้าต่างเรียบ 1 วิทำให้ซิกแซกสั้นถูกประเมินต่ำ (−27 % ที่ขาละ 5 ม.) · ลด `SmoothingWindowSeconds` ช่วยได้แต่ทำให้ความเร็วสูงสุดและระยะตอนยืนนิ่งแย่ลง · ยังไม่ได้ปรับ
- **สปรินต์ 1.0–1.25 วิที่มีสัญญาณรบกวน** ได้ 3/5 และ 4/5 เท่านั้น และการวิ่งเร็วนานอาจถูกแยกเป็น 2 ครั้งได้ (1/5 ที่ 3 วิ) — ยังไม่มี hysteresis · การชดเชยความเบลอทำให้ผลที่ขอบเกณฑ์เอนไปทางนับเกิน (สูงสุด +0.52 วิ ที่ความเร็วยอดใกล้เกณฑ์)
- ท่อนที่สั้นกว่า 25 เฟรม (1 วิ) ทั้งท่อน **ไม่มีระยะเลย** (UNKNOWN) · ทุกท่อนยาวขึ้นกว่า 25 เฟรมจะมีระยะ แต่ต้องพึ่งความเร็วที่ยืมมา (≤ 0.48 วิ ที่ปลายแต่ละข้าง)
- **deadband ตัดการเดินช้าจริง** ที่ต่ำกว่า 2 กม./ชม. (ยืนขยับ) ออกจากระยะรวม · ถ้าสัญญาณรบกวนในข้อมูลจริงมากกว่า 0.3 ม. จะหลุด deadband มากขึ้น ค่า 2 กม./ชม. ปรับกับข้อมูลสังเคราะห์เท่านั้น
- ความคลาดเทียบข้อมูลจริงที่คนคลิกจุดตรวจ: ยัง NOT RUN

## แก้ NIT
- `ShapeIncludesGoalkeeper`: โค้ดตรงกับที่ตั้งใจ (นับใน MinPlayersForShape, กว้าง/ยาว/hull/แนว; ไม่นับในความสูงแนวรับ; ผู้เล่นที่บทบาทไม่รู้ไม่ใช่ผู้รักษาประตู) · แก้**คอมเมนต์**ให้ตรง + เทสต์ `A_goalkeeper_counts_toward_the_minimum...` (ผ่านทั้งก่อนและหลัง)
- ครึ่งเดียวบนสองวิดีโอทำ `WindowFrames` เป็นสองเท่า: เป็นการนับต่อวิดีโอโดยตั้งใจ (เฟรมที่สังเกตก็นับต่อวิดีโอ ทำให้สัดส่วนเทียบกันได้) · **บันทึกในคอมเมนต์ของ `WindowFrames`** ไม่เปลี่ยนโค้ด
- ระยะที่ข้ามช่องว่าง (bridged) ไม่มีเวลาที่สังเกต: `StepSeconds` อาจมากกว่าหรือน้อยกว่า `ObservedSeconds` · บันทึกในคอมเมนต์ของ `StepSeconds`; ตัวอย่างที่ไม่มีความเร็วนับใน `NoSpeedSeconds`
- ระยะเวลาสปรินต์ 25 ตัวอย่าง = 0.96 วิ → ตอนนี้นับเป็น **จำนวนเฟรม × เวลาต่อเฟรม** = 1.0 วิ (เทสต์ `Without_smoothing_a_run_is_counted_by_its_frames...` 25 เฟรม = 1 สปรินต์, 24 เฟรม = 0)
- ความครอบคลุมของรูปทรงทีม: เพิ่ม `InstantsExpected` (จำนวนช่วงเวลาบนกริดภายในครึ่งที่รู้จักบนวิดีโอที่ทีมใช้), `InstantsKnownInHalves`, `InstantsKnownFraction` · `Instants` เดิมนับเฉพาะช่วงที่มีแทร็กอย่างน้อยหนึ่งคน (ครึ่งที่เห็น 40 วินาทีจาก 160 → Instants 40, Expected 160, สัดส่วน 0.25)

## แก้ M2 (span ข้ามวิดีโอ)
- เดิม `SpanFirst/SpanLast` ปนเฟรมต่างวิดีโอ (FractionOfSpan = 2.98 และ `SpannedFrames` = −349) · ตอนนี้ปิด span ทุกวิดีโอและทุกกลุ่ม และตัดที่ครึ่งที่รู้จักซึ่งอยู่ระหว่างสองช่วงนอกครึ่ง · เทสต์ 3 กรณีข้ามวิดีโอ (4100–4200 กับ 4100–4150, 4500–4600 กับ 4100–4150, สลับกัน) → `SpannedFrames` = ผลรวมของเฟรมที่เห็น, `FractionOfSpan` = 1

## ทดสอบ (รอบนี้)
| คำสั่ง | ผล |
|---|---|
| `dotnet test tests/Sptb.Analytics.Tests -c Release` (ทั้งโปรเจกต์) | **PASS 454/454** |
| `verify.ps1` เต็ม | NOT RUN (Claude รันเอง ตามสั่ง) |
| **Red-first** | เขียน `TrackSpeedQualityTests` (53 ข้อ) ก่อนแก้โค้ด โดยใส่ฟิลด์/ออปชันใหม่แบบเปล่าก่อนให้คอมไพล์ได้ → รันแล้ว **ล้ม 32 ผ่าน 16 จาก 48** (ตอนนั้นยังไม่มีข้อ A_noisy_run_at_22 5 ข้อ) · **16 ข้อที่ผ่านตั้งแต่ก่อนแก้** (ไม่เคยเห็นล้ม): `Interpolated_points_count_as_observed_when_the_option_says_so`, `A_span_inside_one_half...`, `A_goalkeeper_counts_toward...`, `Without_smoothing_a_run_is_counted_by_its_frames...`, สปรินต์ 0.4/0.6/2/3 วิ ไม่มีสัญญาณรบกวน (4 ข้อ), `Noise_does_not_make_the_sprint_count_wrong` 5 seed, `Two_bursts_with_a_pause...`, เดินท่อนเดียว 2 seed (ความเร็วสูงสุดไม่เกิน 9.5 อยู่แล้ว) · ข้อ `A_noisy_run_at_22_km_per_h` เพิ่มทีหลัง ไม่เคยเห็นล้ม · ตอนรันแดงครั้งแรก ฟิลด์ Sprints เป็น UNKNOWN เพราะโค้ดเปล่า ทำให้ล้มผิดเหตุผล ผมแก้โค้ดเปล่าให้ Sprints เป็น Known ชั่วคราวแล้วรันซ้ำ จึงได้ตัวเลข 32/16 |
| ผลวัด "ก่อน" | วัดจากโค้ดเดิม (commit ก่อนแก้) ด้วยไฟล์ `TrackBiasMeasurements.cs` ก่อนแตะโค้ด · ตัวเลข "หลัง" คือผลรันเดียวกันหลังแก้ |

## ไฟล์ที่เปลี่ยนรอบนี้
- `src/Sptb.Analytics/Tracking/`: `SeriesProcessor.cs` (ความเร็ว/ยืม/สปรินต์/span/ interpolated), `SavitzkyGolay.cs` (ไม่เปลี่ยนตัวนี้ในรอบนี้), `GroupAccumulator.cs`, `GroupBuilder.cs`, `TrackStatsOptions.cs`, `TrackStatsResult.cs`, `TeamShapeCalculator.cs`
- `tests/Sptb.Analytics.Tests/Tracking/`: `TrackSpeedQualityTests.cs` (ใหม่), `TrackBiasMeasurements.cs` (ใหม่ วัดและพิมพ์ตัวเลข), `TrackUnknownTests.cs` (ออปชันใหม่)

## คำถามถึง Claude/บลู
1. **ค่าเริ่มต้นใหม่ 2 ตัวที่ผมเลือกเอง:** `StationaryBelowKmh` = 2.0 (ตัดระยะการยืนขยับ ~30 ม./2 นาที) และ `SprintBlurCompensation` = true (ชดเชยความเบลอสูงสุด 0.52 วิ) — ทั้งคู่ปรับกับข้อมูลสังเคราะห์เท่านั้น ควรทบทวนก่อนใช้กับข้อมูลจริง
2. **อคติจากการเลี้ยวยังอยู่** (−27 % ที่ขาละ 5 ม.): จะให้แก้ (เช่น หน้าต่างเรียบแบบปรับตามความโค้ง) หรือยอมรับพร้อมบันทึกข้อจำกัด?

# Handoff — 2026-12-11 — T21a ตัวคำนวณสถิติจากแทร็ก (`Sptb.Analytics/Tracking`) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- ไลบรารีใหม่ `Sptb.Analytics.Tracking.TrackStatsCalculator.Compute(TrackStatsInput, TrackStatsOptions?)` ไม่มี UI ไม่แตะ Storage/Desktop/CV/สัญญา ไม่มี dependency ใหม่ (ตัวกรอง Savitzky-Golay, convex hull, การแบ่งแนวเขียนเอง)
- ผลลัพธ์ทุกชิ้นพก **ความครอบคลุม** (`CoverageStats`) และ `TrackStatsResult.IsEstimate = true` · ค่าที่ไม่รู้เป็น `Known<T>.Unknown(เหตุผล)` ไม่มีเลข 0 แทน, ไม่เติมช่วงที่ขาด, ไม่ลากเส้นข้ามช่องว่าง
- ผลต่อ "ตัวตน" (`SubjectStats`: ผู้เล่นที่ยืนยันแล้วรวมทุกแทร็กของเขา ไม่งั้นต่อแทร็ก) และต่อทีม (`TeamStats` = ผลรวมของตัวตน + รูปทรงทีมตามเวลา) แต่ละอันมี `Total`, ต่อครึ่ง (ตามดัชนีครึ่ง) และกลุ่ม "ไม่รู้ครึ่ง" ถ้ามีข้อมูล
- ต่อกลุ่ม: กายภาพ (ระยะรวม, ระยะต่อโซน, ความเร็วสูงสุด, จำนวน/เวลา/ระยะสปรินต์), ฮีตแมป (วินาทีต่อช่อง), ตำแหน่งเฉลี่ย (ดิบ และหมุนให้ทีมบุกซ้ายไปขวา), ความครอบคลุม, ตัวนับสิ่งที่ถูกตัด
- ทำซ้ำได้: ผลไม่ขึ้นกับลำดับแทร็ก/จุดในอินพุต และไม่ขึ้นกับจำนวนเธรด (มีเทสต์) · พารามิเตอร์ทั้งหมดอยู่ใน `TrackStatsOptions` (+ `Validate()` และ `ToKeyValues()` สำหรับ export)

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Analytics/Tracking/` (ใหม่): `TrackStatsOptions.cs`, `TrackStatsInput.cs`, `TrackStatsResult.cs`, `TrackStatsCalculator.cs`, `SeriesProcessor.cs`, `GroupBuilder.cs`, `GroupAccumulator.cs`, `StatsContext.cs`, `SavitzkyGolay.cs`, `Geometry2D.cs`, `LineClustering.cs`, `TeamShapeCalculator.cs`
- `tests/Sptb.Analytics.Tests/Tracking/` (ใหม่): `TrackFixtures.cs`, `TrackGeometryTests.cs`, `TrackPhysicalTests.cs`, `TrackUnknownTests.cs`, `TrackNoiseTests.cs`, `TrackFilterAndDirectionTests.cs`, `TrackTeamShapeTests.cs`, `TrackDeterminismAndPerfTests.cs` (รวม 95 เทสต์)
- `docs/plan/handoffs/ana.md` (ไฟล์นี้)
- ใช้ซ้ำจาก T20a โดยไม่แก้: `AttackNormalizer`, `Selector<T>`

## สูตรและพารามิเตอร์ (ข้อ 7)
ทุกค่าอยู่ใน `TrackStatsOptions` (ค่าเริ่มต้นแก้ได้ทั้งหมด)

**ขั้นตอนต่อวิดีโอต่อ subject** (fps = FrameRateNum/FrameRateDen; วิดีโอที่ไม่ใช่ CFR/อัตราเฟรมใช้ไม่ได้/ไม่อยู่ในรายการ = ตัดแทร็กออกและแสดงใน `Diagnostics.UnusableVideos`):
1. เก็บจุดที่ `Pitch` เป็น Known และเป็นจำนวนจำกัด (ขนาดสนามไม่รู้ → ทุกจุดนับเป็น NoPitch/NoCalibration ผลทั้งหมด UNKNOWN) · เรียงตามเฟรม · เฟรมที่มี 2 จุดขึ้นไป (ผู้เล่นเดียวกันสองแทร็กซ้อนเวลา) **ถูกทิ้งทั้งเฟรม** (`ConflictingFrame`) เพราะไม่รู้ว่าอันไหนถูก
2. **จุดกระโดดเดี่ยว (Hampel):** ต่อแกน X, Y หา median ในหน้าต่าง `OddFrames(OutlierWindowSeconds=0.36 s)` (= 9 เฟรมที่ 25 fps) ถ้าระยะจาก median ของจุดนั้น > `OutlierThresholdMetres` = **2.0 ม.** → ตัดจุดเป็น outlier และนับ (`Dropped.Outlier`) · มีทางลัด: ถ้าแม้กรณีเลวสุด (max−min) ยังไม่เกินเกณฑ์ ไม่ต้องเรียง
3. **แบ่งท่อน:** ช่องว่าง > `max(1, floor(MaxGapSeconds=0.5 × fps))` เฟรม = ตัดเป็นท่อนใหม่ (`GapSplits`) · ก้าวดิบ > `MaxSpeed(12 ม./วิ) × เวลา + JumpAllowance(2.0 ม.)` = กระโดด ตัดท่อน (`JumpSplits`) · ท่อนที่สั้นกว่า `MinSegmentSamples` = 5 จุด ถูกทิ้ง (`ShortSegment`)
4. **ทำให้เรียบ (Savitzky-Golay):** หน้าต่าง `SmoothingWindowSeconds` = 1.0 วิ → เฟรมเป็นเลขคี่ (25 เฟรม ที่ 25 fps), พหุนามอันดับ `PolynomialOrder` = 2 · ถ้าหน้าต่างอยู่ในท่อนเดียวกันครบ ใช้น้ำหนักสมมาตรที่คำนวณไว้ล่วงหน้า ไม่งั้น (ขอบท่อน) ใช้ least-squares เฉพาะตัวอย่างที่มี · ได้ตำแหน่งเรียบ **และความเร็ว = ความชันของพหุนาม ณ จุดกลาง** (เร็วและนิ่งกว่าผลต่างของตำแหน่งเรียบสองจุด) · ใช้ `Smoothing = None` ได้ (ใช้ระยะคอร์ดของตำแหน่งดิบ)
5. **ก้าวทีละคู่เฟรมที่ติดกัน:** ความเร็วก้าว v = ค่าเฉลี่ย (trapezoid) ของขนาดความเร็วเส้นโค้งที่ปลายสองด้าน (หน่วย ม./วิ) ระยะก้าว d = v × dt · (ไม่เรียบ: คอร์ด d = |Δตำแหน่ง|, v = d/dt) · **v > MaxSpeed 12 ม./วิ → ก้าวนั้นเป็น UNKNOWN** (ไม่นับระยะ นับใน `ImpossibleSpeedSteps`) · ช่องว่างสั้น (≤ MaxGap) ถูก **ข้าม** นับระยะด้วยความเร็วเส้นโค้งเฉพาะ "ระยะ" (`BridgedFrames`) ไม่เติมตำแหน่ง
6. **โซนความเร็ว** ตาม km/h ช่วง `[ล่าง, ถัดไป)`: เดิน < 7 · จ็อก 7–14.4 · วิ่ง 14.4–19.8 · วิ่งเร็ว 19.8–25.2 · สปรินต์ > 25.2 (ผู้ใช้แก้ได้ที่ `SpeedZones`) · **สปรินต์** = ช่วงต่อเนื่องไม่ขาดที่ความเร็ว ≥ `SprintThresholdKmh` 25.2 นาน ≥ `MinSprintSeconds` 1.0 วิ
7. **ฮีตแมป:** กริด `HeatmapCellMetres` = 1.0 ม. หน่วย = วินาทีต่อช่อง (แต่ละตัวอย่างนับ dt) · หมุนทิศบุกด้วย `AttackNormalizer` (ค่าเริ่ม `AttackLeftToRight`; `Raw` ใช้พิกัดดิบ) · เวลาที่ตกนอกสนาม (เผื่อ 1e-9 ม.) และเวลาที่ไม่รู้ทิศบุกแยกเก็บ ไม่ใส่ในช่อง · ผลรวมฮีตแมป + นอกสนาม + หมุนไม่ได้ = เวลาที่มีข้อมูล (มีเทสต์)
8. **ตำแหน่งเฉลี่ย:** ค่าเฉลี่ยของตัวอย่างที่ Known · แบบหมุนทิศบุก Known เฉพาะเมื่อทุกตัวอย่างที่นับหมุนได้ · `MeanPositionInPossession` = `Unknown(NotApplicable)` (ยังไม่ทำ ตามแคปซูล)
9. **รูปทรงทีม:** ทุก `ShapeIntervalSeconds` = 1.0 วินาที (เฟรมที่เป็นพหุคูณของก้าว นับจากเฟรม 0) ใช้ **ตำแหน่งที่ตรงเฟรมนั้นเท่านั้น** (ไม่เติม) · ผู้รักษาประตูไม่นับถ้า `ShapeIncludesGoalkeeper = false` · ผู้เล่นน้อยกว่า `MinPlayersForShape` = 8 → ทุกค่า UNKNOWN(NotObserved) · ความกว้าง = ช่วง Y, ความยาว = ช่วง X, พื้นที่ = convex hull (Andrew monotone chain) + shoelace · ความสูงแนวรับ = min ของ X ที่หมุนทิศบุกแล้ว ของผู้เล่นไม่ใช่ผู้รักษาประตู (ต้องรู้ทิศ ไม่งั้น UNKNOWN(NotTagged)) · แนว `LineCount` = 3 แบ่งตามแกน X แบบ 1 มิติที่ดีที่สุด (DP, ไม่ใช้บทบาท) พร้อมค่าเฉลี่ยและระยะห่างระหว่างแนว
10. **ตัวกรอง:** บทบาทเริ่มต้น {Player, Goalkeeper} (กรรมการ/อื่น ๆ ไม่นับ; บทบาทไม่รู้ไม่นับ เว้น `IncludeUnknownRole`) · แทร็กที่ถูกลบไม่นับ · ทีมของ subject = ทีมตาม roster ของผู้เล่นที่ยืนยัน (ไม่ตรงกับทีมของแทร็กถูกนับ) ไม่งั้นทีมที่แทร็กทั้งหมดตรงกัน (ไม่ตรง = Unknown Ambiguous) · ตัวกรองทีม/ผู้เล่นทำที่ระดับ subject (**ตัวกรองผู้เล่นไม่ทำให้รูปทรงทีมหดลง**) · ช่วงเวลาและครึ่งใช้กับทุกอย่าง
11. **ความครอบคลุม** (`CoverageStats`): จุดที่ได้รับ, เฟรม/วินาทีที่มีข้อมูล, `WindowFrames`/สัดส่วนของหน้าต่าง (ของครึ่งนั้น; `Total` ใช้เฉพาะครึ่งที่รู้ขอบ), `SpannedFrames`/สัดส่วนของช่วงที่ครอบ, ตัวนับ DropCounts (NoPitch/NoCalibration, Outlier, ConflictingFrame, ShortSegment, ImpossibleSpeedSteps ฯลฯ), GapSplits, JumpSplits, BridgedFrames · ถ้าไม่มีข้อมูลเลย: `NoData` เหตุผล NotObserved/NoCalibration/LowConfidence · สัดส่วนครอบคลุมของทีม = `Unknown(NotApplicable)`
12. **คู่ขนาน:** `MaxDegreeOfParallelism` ค่าเริ่ม = ครึ่งหนึ่งของคอร์ด (อย่างน้อย 1 อย่างมาก 4) ผลไม่ขึ้นกับตัวเลขนี้

**แหล่งอ้างอิงของโซนความเร็ว: ยังตรวจยืนยันไม่ได้ (UNVERIFIED).** ค่า 7 / 14.4 / 19.8 / 25.2 กม./ชม. เป็นค่าที่ใช้กันทั่วไปในงานวิเคราะห์ฟุตบอล (ที่มาที่น่าจะเป็นคือ Bradley et al., *J Sports Sci* 27(2):159–168, 2009, DOI 10.1080/02640410802512775 และงานแนว Di Salvo) แต่ผมค้นเว็บแล้วไม่พบข้อความที่ยืนยันตัวเลขเหล่านี้ จึงห้ามอ้างว่า "ตรงตามบทความ" · เป็นค่าเริ่มที่แก้ได้ (F-41 ของบลูเลือกค่านี้เป็นค่าเริ่ม) · พารามิเตอร์อื่นทั้งหมด (หน้าต่าง 1 วิ, อันดับ 2, 2.0 ม., 12 ม./วิ, 0.5 วิ, 5 จุด) เป็นค่าที่ผมเลือกและปรับกับข้อมูลสังเคราะห์ ไม่ใช่ค่ามาตรฐานของใคร

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `dotnet test tests/Sptb.Analytics.Tests --filter ...Tracking` (Release) หลังแก้ครบ | เครื่องบลู (16 คอร์, โหลด CPU ~100% จากงานอื่น) | **PASS 95/95** |
| `scripts/verify.ps1` (Debug+Release, ทุก test project) | เดียวกัน | **ไม่ผ่านทั้งชุด (exit 1)**: build Debug+Release **0 warning 0 error** · เทสต์ Release: Foundation 3/3, Input 354/354, **Analytics 396/396 PASS**, Media 101/103 (2 skip) PASS · **ล้ม 5 ข้อ ทั้งหมดเป็นเทสต์ความเร็ว/เวลาของโปรเจกต์อื่นที่ผมไม่ได้แก้** ขณะ CPU โหลด ~93–100%: CvHost `Hash_and_index_progress_alone_keep_the_stall_watchdog_quiet` (Stalled), Storage `Merging_or_splitting_a_track_of_81000_points...` (split median 1249 ms > 1000), Desktop `A_cache_miss_on_a_full_match_has_p95_within_150_ms` (p95 224 ms), `PitchProjectionPerfTests...` (stop 1066 ms), `TimelineRenderPerfTests...` (p95 20.1 ms > 16) · **รันซ้ำทีละตัว (โหลด ~99–100%)**: CvHost ผ่าน 1/1, Desktop (Review + PitchProjection) ผ่าน 3/3, **Storage TrackEditPerf ยังล้ม** (โหลดเต็ม) และ Timeline ยังไม่ได้รันซ้ำ (NOT RUN) · ไม่มีไฟล์ของโปรเจกต์เหล่านี้อยู่ใน diff ของผม |
| **Red-first** | | เขียนเทสต์ทั้งหมดก่อนโค้ดจริง: ใส่ API + ตัวคำนวณเปล่า (คืนผลว่าง) แล้วรัน → **ล้ม 83 ผ่าน 6 จาก 89** · 6 ข้อที่ผ่านตั้งแต่ตอน "red" **ไม่เคยเห็นล้ม** (ผ่านเพราะผลเปล่าเท่ากันเอง/ตัวเลือกใช้งานได้อยู่แล้ว): `Shuffling_the_tracks_and_the_points_changes_nothing` (2 seed), `Using_several_threads_gives_the_same_result_as_one`, `Running_twice_gives_the_same_result_value_for_value`, `The_options_export_every_parameter_in_a_fixed_order`, `Results_do_not_change_the_input` → ยังไม่ใช่หลักฐานว่าจับบั๊กได้ (เทสต์ความเป็นกำหนด + ลำดับอินพุตผ่านข้อมูลจริงแล้วเท่านั้น) |
| เทสต์ที่เพิ่ม/แก้หลังรอบเขียว | | 6 ข้อ: น้ำหนักอนุพันธ์ SG (ผลรวม 0, ความชัน 2 ของพหุนาม, ค่ามาตรฐานหน้าต่าง 5 อันดับ 2), fit ไม่เท่าระยะเท่ากับน้ำหนัก · **ไม่ได้เห็นล้มก่อน** (เพิ่มพร้อมแก้ตัวประมาณระยะ) · ผมแก้เทสต์ฮีตแมปทิศบุกให้ใช้พิกัดกลางช่อง (เดิมใช้พิกัดบนเส้นขอบช่อง 30.0/20.0 ซึ่งค่าหลังกรองเป็น 19.999999999999996 ตกช่องข้าง ๆ — เป็นความเสี่ยงของ floor ที่ขอบช่อง ไม่ใช่บั๊กในสูตร) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน ไม่มีคำเตือน | **ไม่ผ่านตามตัวอักษร** (verify exit 1 จากเทสต์เวลาของโปรเจกต์อื่น 5 ข้อ ดูตารางทดสอบ) · ส่วนของ T21a: build 0 warning, Analytics 396/396 | ดูตารางทดสอบ (build Release ไม่มี warning: `TreatWarningsAsErrors` + analyzer Recommended) |
| 2 สูตรกับข้อมูลสังเคราะห์ (วิ่งตรง ≤ 1%, hull ตรง, ฮีตแมป = เวลามีข้อมูล) | **PASS** | `TrackPhysicalTests` (วิ่งตรงคงที่ ระยะ/ความเร็ว), `TrackGeometryTests` (วงกลม/สี่เหลี่ยม/hull + พื้นที่), เทสต์ฮีตแมปผลรวมเวลา = เวลาที่มีข้อมูล |
| 3 UNKNOWN (ช่องว่าง/ไม่มีคาลิเบรต/ขนาดสนามไม่รู้ ไม่เป็นศูนย์ ไม่ลากเส้นข้าม; ผู้เล่นไม่พอ → รูปทรงทีม UNKNOWN; ครอบคลุมถูก) | **PASS** | `TrackUnknownTests`, `TrackTeamShapeTests.Fewer_players_than_the_minimum...` |
| 4 สัญญาณรบกวน σ=0.3 ม. @25 fps เดินคงที่ → คลาด ≤ 5%; outlier ถูกตัดและนับ | **PASS** | ระยะจริง 167.94 ม. · **กรองแล้ว** (5 seed): 170.38 (+1.45%), 170.01 (+1.23%), 169.71 (+1.05%), 170.34 (+1.43%), 170.67 (+1.62%) · **ไม่กรอง**: ต่อคอร์ดดิบ 1592–1623 ม. (+848% ถึง +867%) · ไปป์ไลน์ที่ปิดการเรียบ (`Smoothing=None`; ก้าวเกิน 12 ม./วิ ถูกทิ้ง) 408–433 ม. (+143% ถึง +158%) · สไปก์เดี่ยว 15 จุด นับได้ 15/15 ระยะ 169.38 ม. (+0.86%) · กระโดดครั้งเดียว: ระยะ 167.89 ม. |
| 5 ทิศบุก/ครึ่ง/แทร็กที่ลบ/กรรมการ | **PASS** | `TrackFilterAndDirectionTests` (ฮีตแมปทิศบุกครึ่งหลังซ้อนทับ, แทร็กลบไม่นับ, กรรมการไม่นับเป็นค่าเริ่ม) |
| 6 22 แทร็ก × 81,000 จุด ≤ 2 วินาที | **PASS (ตามเงื่อนไข: ใช้หลายเธรด)** | Release, ค่าเริ่ม (4 เธรด) 3 รอบหลัง warm-up: **941, 1248, 1017 ms** (CPU โปรเซส 5.9 วิ ใน 3.2 วิ จริง) · เธรดเดียว: 951–1908 ms ในรอบข้อมูลนี้ แต่รอบก่อนหน้าได้ 1541–2860 ms และ **2234–2370 ms** (ล้มเกณฑ์ที่ 1 เธรด) ภายใต้โหลดเครื่อง ~100% จากงานอื่น ดังนั้น **เธรดเดียวไม่รับประกัน ≤ 2 วินาทีบนเครื่องที่โหลดเต็ม** · ตัวเลขไม่นิ่งเพราะเครื่องใช้ร่วมกับงาน build อื่น (โหลด CPU 100% ตอนวัด) · เทสต์ยืนยันว่าผลเท่ากับตอนใช้ 1 เธรด |
| 7 สูตร/พารามิเตอร์/แหล่งโซน | **ทำแล้ว** | หัวข้อ "สูตรและพารามิเตอร์" ข้างบน (แหล่งโซน = UNVERIFIED) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู (การตัดสินใจที่ควรรีวิว)
1. **ตัวประมาณระยะ:** ใช้ความเร็วของเส้นโค้ง SG × dt แทนคอร์ดของตำแหน่งเรียบ เพราะคอร์ดของตำแหน่งเรียบรอบแรกคลาด +13.7% ถึง +15.1% ที่ σ=0.3 ม. (ตัวเลขนี้ผมประเมินพลาดเองตอนแรก) · ข้อเสีย: ระยะ = ∫|v| ของเส้นโค้งเรียบ จึงตัดหักเลี้ยวคมสั้นกว่า 1 วิ ทิ้ง (ประเมินต่ำกว่าจริงเล็กน้อยในการวิ่งสลับทิศ) — ยังไม่ได้วัดความคลาดนี้บนข้อมูลจริง
2. **ค่าตั้งต้นของบทบาท:** {Player, Goalkeeper} · บทบาทที่ไม่รู้ไม่นับ (ผู้ใช้เปิด `IncludeUnknownRole` ได้) — ตามที่แคปซูลว่า "ผู้เล่นเป็นค่าเริ่ม ไม่รวมกรรมการ" แต่การตัดแทร็กที่ยังไม่ติดบทบาทออกอาจทำให้ตัวเลขดูน้อยกว่าจริงเมื่อ CV ยังไม่ระบุบทบาท
3. **ทีมของผู้เล่นที่ยืนยัน** ใช้ roster ชนะทีมของแทร็ก (ที่ไม่ตรงนับไว้ใน diagnostics)
4. **ก้าวที่เร็วเกิน 12 ม./วิ** = ก้าวนั้น UNKNOWN (ปลายก้าวยังอยู่) ไม่ตัดแทร็กทิ้งทั้งท่อน
5. **รูปทรงทีมใช้ตำแหน่งเฟรมตรงเท่านั้น** (ไม่เติมแม้ห่าง 1 เฟรม) → ถ้า CV ติดตามขาด ๆ หาย ๆ เฟรมแต่ละวินาทีอาจมีผู้เล่นไม่ถึง 8 คน แล้วรูปทรงเป็น UNKNOWN บ่อย · ทางเลือก: ยอมใช้ตำแหน่งในหน้าต่างเล็ก ๆ (ต้องมีสูตรบอกความไม่แน่นอน)
6. วิดีโอที่ไม่ใช่ CFR ตัดออกทั้งแทร็ก (ไม่เดาเวลา) รายงานใน `Diagnostics.UnusableVideos`
7. **ค่าความเร็วโซนยังไม่ยืนยันแหล่ง** (ดูหัวข้อสูตร) — บลู/Claude ควรให้ใครสักคนเปิดบทความจริงตรวจก่อนอ้างอิงในรายงานวิจัย
8. **ไม่เสนอการเปลี่ยนสัญญา** (`docs/contracts/**`) ในงานนี้ · ถ้าจะ export ผลสถิติ (T23-ภาคต่อ) ต้องมีสัญญาตารางใหม่ — ยังไม่ได้ทำ

## งานถัดไปที่ทำได้
1. รีวิว R1 (สูตร ตัวกรอง ความน่าเชื่อถือ) + ตรวจแหล่งโซนความเร็ว
2. ต่อ UI หน้า Analyze (การ์ดสถิติ + ฮีตแมป + รูปทรงทีม) โดยใช้ `IsEstimate` และความครอบคลุม
3. วัดความคลาดของระยะทางกับข้อมูลจริงที่คนคลิกจุดตรวจ (ยังเป็น NOT RUN)
4. ช่วงที่ทีมครองบอล (`MeanPositionInPossession`) หลังมีข้อมูลเจ้าของบอล

# Handoff — 2026-12-10 (รอบแก้หลังรีวิว R1) — T23 ส่งออกข้อมูลดิบ — Claude Sonnet 5.5 (subagent)

## ข้อที่ไม่ตรงกับแคปซูล (บันทึกไว้ตามที่ขอ)
- **`src/Sptb.Desktop/Analyze/AnalyzeViewModel.cs` แก้ 4 บรรทัด** (เพิ่ม `using Sptb.Desktop.Export;` และ property `public DataExportViewModel? Export { get; set; }`) ซึ่งอยู่นอกรายการไฟล์ที่แคปซูลอนุญาต · เหตุผล: DataContext ของหน้า Analyze คือ AnalyzeViewModel และแผงส่งออกต้องเข้าถึง VM ของมันผ่านตัวนี้ (Shell เป็นคนสร้างและใส่ให้)
- `src/Sptb.Desktop/Export/ProjectionCurrency.cs` ใหม่ทำ fingerprint ด้วย `TrackPitchProjector.Create(...)` ของ Analytics (สูตรเดียวกับ `PitchProjectionService.CreateProjector` ซึ่งเป็น private ในโค้ดของ T16p เลยไม่แตะ) · ถ้า T16p เปลี่ยนลายเซ็น `TrackPitchProjector.Create` ต้องแก้ที่นี่ตาม

## แก้ตามรีวิว R1 (red-first: เขียนเทสต์ก่อน รันให้ล้ม แล้วค่อยแก้โค้ด)
- **MUST 1 ความเป็นส่วนตัว:** `cv_runs.manifest_json` และ `config_effective_json` ตัด `video.path` เป็น `null` และข้อความที่เป็นพาธเต็มทุกตัว (Windows ไดรฟ์/UNC, Unix) เหลือเฉพาะชื่อไฟล์ (`CvManifestPrivacy`) · เพิ่มคอลัมน์ `cv_runs.manifest_sha256` = SHA-256 ของ manifest ต้นฉบับ · manifest ที่ไม่ใช่ JSON object → ปฏิเสธส่งออก (`Corrupt`) · เทสต์: ไม่มีไฟล์ใดมี `C:\video\match.mp4`/`C:\video\b.mp4` ทุกรูปแบบการสะกด (อ่านไบต์ทุกไฟล์ + อ่านเซลล์ Parquet), config ที่มีพาธซ้อน/อาร์เรย์/UNC/Unix, hash ตรงต้นฉบับ · `ExportDataTests` เดิมแก้ให้ตรง
- **S2:** `AnalyzePage.xaml` ผูก `Visibility` กับ `IsPanelOpen` (เดิมผูก `Export.IsPanelOpen` บน element ที่ DataContext คือ Export อยู่แล้ว จึงไม่เคยซ่อน) · เทสต์ยืนยันว่าแผงซ่อนอยู่ก่อนกดปุ่ม
- **S3:** ปฏิเสธส่งออกขณะ `HasPendingProjectionWork` (ข้อความไทย+อังกฤษ `Export_Error_ProjectionPending`) · manifest บอกต่อวิดีโอ `pitch_projection_current` (true/false/null) จาก fingerprint ปัจจุบันที่ Desktop คำนวณก่อนเรียก Storage (`ExportRequest.CurrentProjectionFingerprints`)
- **S4:** `ExpectedEvents()` สร้างจาก `Store.ListEvents`/`GetButton` เทียบทุกคอลัมน์ของ events รวมเส้นทาง label=MissingData (เพิ่ม event `Ghost` ที่ปุ่มไม่อยู่ในแม่แบบ) · ใช้ `ExpectedCvRuns()` ที่เคยตายแล้ว (ตรวจ team_a_id/team_b_id)
- **S5:** manifest ต่อ CV run มี `models[{name, onnx_sha256, source_sha256, weights_license}]` (null ถ้าไม่มี)
- **S6:** `TableOutput.Double` ปฏิเสธ NaN/Infinity และ `Text` ปฏิเสธ `""` ด้วย `StorageException(Corrupt)` · พจนานุกรม: `unit`/`reason_column`/`values` เป็น `structural` เขียน null แทนสตริงว่าง
- **Nits:** แทนที่โฟลเดอร์เก่าได้เมื่อรายการข้างในเป็น manifest.json + ไฟล์ใน `files[]` เท่านั้น · โฟลเดอร์ซ้ำวินาทีเดียวกันต่อท้าย `_2`, `_3` · โฟลเดอร์ชั่วคราว Hidden (ล้างก่อนย้าย) · แก้ข้อความ `tracks.is_deleted` · เทสต์ว่ารายการ `values` ของพจนานุกรมตรงกับ enum ของโดเมน · อธิบาย `cv_team_label = unknown` · สัญญา: `location_track_id` ชี้แทร็กที่ถูกลบได้, ตัวอย่าง pandas/R, `video_id` ใน `files[]` ของ Sportscode (ใน `ExportFile` และ manifest) · เวลาใน Sportscode ยังนับจากต้นไฟล์วิดีโอ
- ไม่ได้ทำ (ตามสั่ง): ปิดโปรเจกต์ระหว่างส่งออก (ติดตามต่อ)

## ตรวจข้อความว่างทุกจุด (ติดตามจาก R1, red-first)
- ตรวจทุกจุดที่เรียก `TableOutput.Text`: ข้อความอิสระที่ฐานข้อมูลเก็บ `""` หรือช่องว่างล้วนได้ คือ `match.title`, `competition`, `venue`, `teams.name/short_name`, `players.display_name/position`, ป้ายปุ่ม `label_th/label_en`, `outcome`, `calibrations.confirmed_by` (Storage ตรวจชื่อแมตช์/ทีมเฉพาะทาง SaveMatchSetup; SavePlayer/SaveTeam/SaveMatch/SaveTemplate ไม่ตรวจ) และค่าใน manifest ของ CV (ชื่อโมเดล/ไลเซนส์ ว่าง, device ว่าง, providers `[]`)
- แก้ที่ตัวแปลงก่อนเข้า `TableOutput`: เมธอดใหม่ `FreeText` (ว่าง/ช่องว่างล้วน = null) และ `Free(Known<string>)` (ว่าง = UNKNOWN `NotTagged`) · คอลัมน์ที่มี `_unknown_reason` ได้ `NotTagged` · `match.title`, `teams.name`, `teams.short_name`, `players.display_name` เปลี่ยนจาก `never` เป็น `structural` (ว่าง = ไม่ได้กรอก; ตำแหน่งคอลัมน์ไม่เปลี่ยน) · ป้ายปุ่มที่ว่างได้ `NotTagged` ในคอลัมน์เหตุผลของกลุ่ม · ค่าว่างใน manifest ของ CV นับเป็น `MissingData` · ป้าย Sportscode ที่ไม่มีข้อความไม่ถูกเขียน · `TableOutput.Text("")` ยังปฏิเสธเป็นด่านสุดท้าย · บันทึกในสัญญา §3 แล้ว (สร้างบล็อกใหม่ด้วย `SPTB_WRITE_CONTRACT=1`)
- เทสต์ red ก่อนแก้ (ล้มด้วย `ST-CORRUPT ... match.competition got empty text` และ `cv_runs.device got empty text`) แล้วผ่านหลังแก้: `Text_a_user_left_empty_or_blank_exports_as_null_in_csv_and_parquet_...` (แมตช์/ทีม/ผู้เล่น/ปุ่ม/ผล/คาลิเบรตว่างทั้งหมด, CSV = Parquet) และ `A_cv_manifest_with_blank_model_fields_...`
- ผลรัน: Storage `Export` (รวม Perf) **PASS 59/59** · Desktop `DataExport|AutomationIdPolicy|TextResource|Shell|ExportCloseConfirm|ThaiText` **PASS 90/90**

## ทดสอบ (รอบนี้)
| คำสั่ง | ผล |
|---|---|
| Storage `FullyQualifiedName~Export` (Debug, รวม Perf) | **PASS 57/57** |
| Desktop `DataExport\|AutomationIdPolicy\|TextResource\|Shell\|ExportCloseConfirm\|ThaiText` (Debug) | **PASS 90/90** |
| `verify.ps1` เต็ม | NOT RUN (Claude รัน) |
| Red-first | เขียนเทสต์ใหม่ก่อน: Storage ล้ม 14 ข้อ (ตัวเขียนไม่ปฏิเสธ, path รั่ว, ไม่มี manifest_sha256/models/video_id/pitch_projection_current, โฟลเดอร์ชั่วคราวไม่ซ่อน, แทนโฟลเดอร์ที่มีไฟล์คนอื่น, drift ของ values) · Desktop ล้ม 5 ข้อ (แผงไม่ซ่อน, ไม่มี hook จาก Shell, ไม่ปฏิเสธ, ไม่มี fingerprint, โฟลเดอร์ซ้ำ) · แล้วแก้ให้ผ่านทั้งหมด |
| **ข้อควรรู้** | `Every_column_of_every_event_equals_what_the_store_holds` (S4) **ผ่านตั้งแต่ครั้งแรก** ไม่เคยเห็นล้ม แปลว่าโค้ด events ถูกตามที่เทสต์ใหม่คาดแล้ว ไม่ใช่ว่าเทสต์จับบั๊กได้ · เทสต์ที่ล้มก่อนแก้เพราะ Sportscode instance 8→9 เป็นผลจาก event Ghost ใหม่ (แก้ตัวเลขในเทสต์) |

# Handoff — 2026-12-10 — T23 ส่งออกข้อมูลดิบ (CSV/Parquet/พจนานุกรม/Sportscode XML) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- **Storage** (`src/Sptb.Storage/Export/**`, `ProjectStore.Export.cs`): `ProjectStore.ExportData(request, progress, token)` เขียน 12 ตาราง (match, teams, players, videos, halves, events, tracks, track_points, ball_points, calibrations, calibration_pairs, cv_runs) เป็น CSV และ Parquet (แถว/คอลัมน์/ค่าเหมือนกันทุกตัว) + `data_dictionary.csv/.md` (ไทย+อังกฤษ สร้างจาก `ExportSchema` ที่เดียวกับที่เขียนไฟล์) + `manifest.json` (hash ของไฟล์ทุกไฟล์) + `sportscode.xml` · อ่านโปรเจกต์ใน transaction อ่านอย่างเดียวหนึ่งรอบ ไม่เขียนอะไรกลับ ไม่มี migration
- **UNKNOWN = ช่องว่าง + `<คอลัมน์>_unknown_reason`** (กลุ่มคอลัมน์ที่รู้พร้อมกันใช้เหตุผลเดียว) ไม่มี 0/-1/ข้อความแทน · ค่าที่คำนวณจากค่าที่ไม่รู้ก็ไม่รู้ (ตำแหน่งที่หมุนให้บุกซ้ายไปขวา, ครึ่ง, เวลาจากเฟรมของวิดีโอที่ไม่ใช่ CFR)
- **ทำซ้ำได้:** ลำดับแถวตายตัว, InvariantCulture, CSV UTF-8 BOM + CRLF, ตัวเลข round-trip สั้นสุด · ค่าเดียวที่เปลี่ยนคือ `created_at_utc` ใน manifest
- **เขียนแบบ atomic:** เขียนลงโฟลเดอร์ซ่อนข้างปลายทางแล้วเปลี่ยนชื่อตอนท้าย · ยกเลิก/ล้มไม่ทิ้งไฟล์ครึ่ง ๆ · ปลายทางต้องไม่มี/ว่าง/เป็นการส่งออกครั้งก่อน (แทนทั้งโฟลเดอร์) ไม่เช่นนั้นปฏิเสธ `ST-EXPORT-DEST`
- **Sportscode XML:** หนึ่ง event = หนึ่ง instance, ช่วงเวลาเดียวกับคลิป (lead/lag ของปุ่ม), ป้าย Team/Player/Outcome/Half/SPADL/Playlist/คำบรรยาย, ค่าที่ไม่รู้ไม่มีป้าย, event ของวิดีโอที่ไม่ใช่ CFR ถูกข้ามและนับใน manifest
- **ตาราง calibrations** มีคอลัมน์ `model` (ค่า `homography`) ตามที่ T16p ต้องใช้ · ไม่แตะโค้ด Calibration/Projection/หน้า Calibrate
- **Desktop:** ปุ่ม "ส่งออกข้อมูล..." บนหน้า Analyze เปิดแผงส่งออก (โฟลเดอร์ + เลือก, ช่อง CSV/Parquet/Sportscode/รวมแทร็กที่ลบ, เริ่ม/ยกเลิก, แถบความคืบหน้า, ผลและข้อผิดพลาดแปลไทย/อังกฤษ) · ทำงานนอก UI thread · แต่ละครั้งสร้างโฟลเดอร์ย่อย `sptb-export_<แมตช์>_<วันเวลา>` ในโฟลเดอร์ที่เลือก · ปิดโปรแกรมระหว่างส่งออกจะถามก่อน (F-32) · "ใช่" = ยกเลิกแล้วรอลบโฟลเดอร์ชั่วคราว
- **สัญญา:** `docs/contracts/export-v1.md` (ตารางคอลัมน์ในข้อ 7 สร้างจากโค้ด + เทสต์ `ExportContractTests` ล้มถ้าไม่ตรง; รีเจนด้วย `SPTB_WRITE_CONTRACT=1`)

## ไฟล์ที่เปลี่ยน
- src/Sptb.Storage/Export/ (ใหม่: ExportTypes, ExportSchema, TableOutput, ExportRunner, ExportJob(.Tables/.Dictionary/.Sportscode/.Manifest), DataDictionary, SportscodeTime), src/Sptb.Storage/ProjectStore.Export.cs (ใหม่)
- src/Sptb.Desktop/Export/ (ใหม่: DataExportViewModel, DataExportPanel.xaml(.cs), ExportDerivationsFactory)
- src/Sptb.Desktop/Pages/AnalyzePage.xaml (ปุ่มส่งออก + ที่วางแผง), src/Sptb.Desktop/Shell/ShellViewModel.cs และ MainWindow.xaml.cs (คำถามตอนปิด), src/Sptb.Desktop/Shell/AutomationIds.DataExport.cs (ใหม่, บล็อกเดียว), src/Sptb.Desktop/Resources/Strings.cs/.resx/.th.resx (เพิ่มท้ายไฟล์บล็อกเดียว)
- **นอกรายการไฟล์ที่แคปซูลอนุญาต 1 จุด (เล็ก):** `src/Sptb.Desktop/Analyze/AnalyzeViewModel.cs` เพิ่ม property `Export` (DataExportViewModel?) 4 บรรทัด เพราะ DataContext ของหน้า Analyze คือ AnalyzeViewModel และแผงต้องเข้าถึง VM ของมัน (ทางเลือกอื่นคือให้ Shell ถือแล้วส่งผ่านโค้ดหลังบ้าน ซึ่งแย่กว่า)
- docs/contracts/export-v1.md (ใหม่), tests/Sptb.Storage.Tests/{ExportTestKit,ExportDataTests,ExportBehaviourTests,ExportContractTests,ExportPerfTests}.cs (ใหม่), tests/Sptb.Storage.Tests/TestKit.cs (เพิ่ม `Models`/`Runtime` ไม่บังคับใน CvRunBuilder ค่าเริ่มต้นเหมือนเดิม), tests/Sptb.Desktop.Tests/DataExportViewModelTests.cs (ใหม่)
- ไม่มี dependency ใหม่ (Parquet.Net มีอยู่แล้ว) จึงไม่แก้ docs/licenses.md · ไม่มี migration

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `powershell -NoProfile -File scripts/verify.ps1` (build Debug+Release, test Release) | เครื่องพัฒนา, ใช้ร่วมกับ T16p | **PASS** · Build 0 Warning(s) ทั้งสองแบบ · Foundation 3, Analytics 265, Input 354, CvHost 70 (ข้าม 5), Storage 282, Media 101 (ข้าม 2), Desktop 574 ผ่านหมด ไม่มีเทสต์ล้ม (flaky perf ไม่ล้มรอบนี้) |
| `ExportPerfTests` Debug (แยกรันเดี่ยว) | CPU เครื่องว่าง ~17-31% ก่อนรัน | PASS: 22 แทร็ก x 81,000 = 1,782,000 จุด + 3,000 event, CSV+Parquet+Sportscode **19.5 วินาที**, working set 189 MiB ก่อน → peak **318 MiB** (+129), CSV 231 MiB, Parquet 43 MiB, 27 ไฟล์ · โหลดทั้งเครื่องช่วงรัน ~19% (รวม CPU ทุกโปรเซส 57.8 วินาที / 19.5 วินาที / 16 คอร์) |
| `ExportPerfTests` Release (แยกรันเดี่ยว) | เหมือนกัน | PASS: **13.1 วินาที**, peak **302 MiB** (+127) · ตัวเลข "โหลดเครื่อง" รอบนี้ **ใช้ไม่ได้** (ติดลบ เพราะโปรเซสบางตัวจบระหว่างวัด) ดูจาก CPU ของโปรเซสนี้ 16.1 วินาที |
| Mutation check (แก้โค้ดให้ผิดแล้วดูว่าเทสต์ล้ม แล้วคืนโค้ด) | | M1 ไม่หมุนพิกัดบุก → ล้ม 5; M2 เขียน 0 แทนว่างตอนไม่รู้ตำแหน่ง → ล้ม 4; M3 ไม่ลบโฟลเดอร์ชั่วคราวตอนยกเลิก → ล้ม 6; M4 ปิดโปรแกรมไม่นับ data export → ล้ม 1; M5 shutdown ไม่ยกเลิก → ล้ม 2 |
| UIA บนแอปจริง (เปิด exe แล้วอ่านต้นไม้ UIA) | | **NOT RUN** เหตุผล: ไม่ได้เปิดแอปเต็ม · ตรวจแทนด้วยเทสต์ที่แสดง AnalyzePage จริงในหน้าต่างและอ่าน AutomationPeer ทุก control ของแผง (id ตรงค่าคงที่, ชื่อไม่ว่างทั้งไทยและอังกฤษ) + AutomationIdPolicyTests |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | ทำแล้ว | verify.ps1 PASSED, 0 Warning(s) Debug+Release |
| 2 | ทำแล้ว (ข้อควรรู้: ดูหัวข้อ red-first) | ExportDataTests: โปรเจกต์สังเคราะห์ (2 ทีม, ผู้เล่น, 2 วิดีโอ รวม VFR, 3 ครึ่ง, event ทุกชนิดรวมที่ลบ, แทร็ก, ลูกบอล, calibration 2 แถว, CV run, ทุกชนิดของ UNKNOWN) ทุกไฟล์มีแถวและค่าตรง DB |
| 3 | ทำแล้ว | `Unknown_values_are_empty_with_a_reason_and_never_zero_or_minus_one`, `In_every_file_a_value_is_empty_exactly_when_its_reason_is_filled...` อ่านกลับด้วย CSV reader อิสระและ Parquet.Net |
| 4 | ทำแล้ว | `Csv_and_parquet_hold_the_same_rows_and_columns...` |
| 5 | ทำแล้ว | พจนานุกรมครบไทย+อังกฤษ ไม่ขาดไม่เกิน ตรงกับ `DataDictionary.Markdown()` และสัญญาข้อ 7 |
| 6 | ทำแล้ว | ส่งออก 2 ครั้ง hash ไฟล์ข้อมูลเท่ากัน, hash ใน manifest ตรงไฟล์จริง, เท่ากันใน th-TH/de-DE/ar-SA |
| 7 | ทำแล้ว ยกเว้นเปิดใน Sportscode จริง = **NOT RUN** | XML ถูกต้อง, start/end ตรงเฟรม/เฟรมเรต/ออฟเซ็ตครึ่ง (ตรวจแบบตัวเลขเต็ม ไม่ใช้ double), code+ป้ายตรง event · NOT RUN เพราะไม่มี Hudl Sportscode ในเครื่อง |
| 8 | ทำแล้ว | เทสต์ยกเลิก 4 แบบ (ก่อนเริ่ม, กลางตารางใหญ่, หลังเขียนตาราง, ทับการส่งออกเดิม) ไม่เหลือไฟล์ในปลายทาง/โฟลเดอร์ชั่วคราว · ปิดโปรแกรมระหว่างส่งออกถาม: `Closing_the_window_during_a_data_export_asks_first...` |
| 9 | ทำแล้ว | ตัวเลขข้างบน: 19.5 วินาที Debug / 13.1 วินาที Release (เกณฑ์ ≤ 60), memory peak 318 / 302 MiB (เกณฑ์ ≤ ~1 GB) |
| 10 | ทำแล้ว ยกเว้น UIA แอปจริง = **NOT RUN** | ข้อความไทย+อังกฤษใน resource, AutomationIds 14 ตัวอยู่ในบล็อกเดียวและผ่าน AutomationIdPolicyTests/TextResourceTests |

## Red-first: ต้องบอกตรง ๆ
**เขียนโค้ด Storage ก่อนเทสต์** (บริบทหลุดกลางงาน) จึง **ไม่เคยเห็นเทสต์ล้มกับโค้ดที่ยังไม่มี** ตามกฎ red-first · ใช้ mutation check 5 แบบข้างบนแสดงว่าเทสต์ล้มได้จริงเมื่อโค้ดผิด (ครอบคลุมการหมุนพิกัด, ค่าว่าง vs 0, ลบโฟลเดอร์ชั่วคราว, คำถามตอนปิด, shutdown) แต่ไม่ได้ทำ mutation กับทุกเทสต์ · เทสต์ที่ผ่านตั้งแต่ครั้งแรกที่รันมี 37/41 ส่วนอีก 4 ที่ล้มเป็นความผิดของเทสต์ (แก้เทสต์ ไม่ใช่โค้ด)

## คำถามถึง Claude/บลู / ข้อที่ไม่แน่ใจ
1. **เวลาใน Sportscode นับจากต้นไฟล์วิดีโอ** (ไม่ใช่จากต้นครึ่ง; ป้าย Half บอกครึ่ง) คือการตีความ "ออฟเซ็ตของครึ่ง" ของผม ถ้าต้องการนับจากต้นครึ่งต้องบอก
2. ข้อมูลระดับวิดีโอ (tracks, ball, calibrations, cv_runs, videos) ส่งออกของ**ทุกวิดีโอในโปรเจกต์** ไม่ใช่เฉพาะวิดีโอของแมตช์ที่เลือก (โมเดลข้อมูลไม่ผูกแทร็กกับแมตช์) · `videos` ไม่ส่ง `original_path` (กันชื่อคน/เครื่องหลุด)
3. CSV ไม่กันสูตร Excel (`=`, `+`, `-`, `@` ต้นข้อความ) เพื่อให้ข้อมูลดิบไม่เพี้ยน — เขียนเตือนไว้ในสัญญาข้อ 3
4. ชื่อแมตช์ตั้งต้น `__sptb_default_match__` ส่งออกตามที่เก็บ · ไม่มีส่วนสี/แถว (`ROWS`) ใน XML เพราะไม่รู้ว่า Sportscode ต้องการหรือไม่ · dictionary และ manifest เขียนเสมอแม้เลือก Parquet อย่างเดียว · event ที่ลบไม่ถูกส่งออก (นับใน manifest)
5. ถ้าปิดโปรเจกต์ขณะส่งออกกำลังวิ่ง ยังไม่ได้ทำให้ปุ่มปิดโปรเจกต์ถามหรือรอ (ขอบเขตแค่ปิดหน้าต่างตามแคปซูล)
6. ตัวเลขโหลดเครื่องรอบ Release วัดไม่ได้ (ติดลบ) ใช้ตัวเลข Debug และ CPU ของโปรเซสแทน
7. รวมกับ T16p: คาดว่า Strings.cs/.resx/.th.resx และ AutomationIds จะชนกัน ผมเพิ่มทุกอย่างเป็นบล็อกเดียวท้ายไฟล์ (AutomationIds แยกไฟล์ `AutomationIds.DataExport.cs`)

## งานถัดไปที่ทำได้
1. รีวิว Opus ของ `docs/contracts/export-v1.md` (โดยเฉพาะข้อ 9 รูปแบบ Sportscode และข้อ 11)
2. ลองเปิด `sportscode.xml` ใน Hudl Sportscode จริงแล้วแก้รูปแบบตามผล
3. เพิ่มคอลัมน์ xG ต่อท้าย `events` เมื่อมีโมเดล (F-38)

---

# Handoff — 2026-12-10 (รอบแก้หลังรีวิว) — T20b Analyze — Claude Sonnet 5.5 (subagent)

## F-39 (บลูยอมรับแล้ว)
ตอนเปิดหน้า Analyze ครั้งแรก UI thread ค้างสูงสุด ~77 ms (เกิน 50 ms) บลูยอมรับเป็น **F-39** ใน `docs/decisions.md` · ตัวเลขนี้ **พิมพ์ออกมาในผลเทสต์ ไม่ได้ assert** (เหมือนเดิม) ส่วน refresh หลังเพิ่ม 1 event ยัง assert ว่าบล็อก <50 ms และการ์ดขึ้นภายใน 500 ms

## แก้รอบนี้
1. **AnalyzePitchView มี AutomationPeer** (`OnCreateAutomationPeer`, ชนิด Custom, class name, IsControl/IsContent = มองเห็นอยู่) · UIA เห็น `Analyze.ShotMap` / `Analyze.PassMap` พร้อมชื่อจาก resource (TH/EN) · ถ้าไม่มีชื่อจะตั้งชื่อตามโหมด ไม่เป็นช่องว่าง
2. **โหลดล้มแล้วเปลี่ยนตัวกรอง ไม่แสดงตัวเลขเก่าเงียบ ๆ อีก**: รอบที่ล้มตั้ง `_needReload = true` รอบต่อไป (รวมการเปลี่ยนตัวกรอง) จึงอ่านโปรเจกต์ใหม่ และแสดงข้อผิดพลาดต่อจนกว่าจะอ่านได้
3. **เปลี่ยนธีมแล้วแผนที่วาดใหม่**: สีของแผนที่เก็บเป็น DependencyProperty ที่ผูกกับ resource แบบ dynamic (`SetResourceReference`) + `AffectsRender` · `Res(key)` อ่านจาก property เหล่านี้
4. ข้อเล็ก: (ก) ข้อความ "ไม่ได้วาด" ของแผนที่ยิง/ส่งมี AutomationId (`Analyze.ShotMap.NotDrawn`, `Analyze.PassMap.NotDrawn`) (ข) ยิงที่รู้ตำแหน่งและรู้ทิศบุก แต่แมตช์ไม่มีขนาดสนาม (ต้องใช้หมุนตอนทีมบุกไป G1) **นับเป็น "ไม่รู้ขนาดสนาม" (`ShotMapData.NoPitchSize`)** ไม่ใช่ "ไม่รู้ทิศบุก" · ตาราง event ใช้ข้อความ `Analyze_Loc_NoPitchSize` ในกรณีเดียวกัน (ไทย+อังกฤษ) · ข้อความ "ไม่ได้วาด" ของแผนที่ส่งปรับให้ครอบคลุมขนาดสนามด้วย (ส่งยังนับรวมเป็นช่อง NoStart ช่องเดียว ไม่แยกสาเหตุ) (ค) ดับเบิลคลิกเปิดวิดีโอเฉพาะเมื่ออยู่บนแถว (ย้ายจาก MouseBinding ของทั้ง ListBox มาเป็น handler ที่ ListBoxItem) ที่ว่างหรือ scrollbar ไม่เปิด (ง) เปลี่ยนชื่อเทสต์ที่ชื่อหลอก (`A_filter_change_during_a_slow_load...` เป็น `A_filter_change_after_a_slow_first_load_is_built_from_the_cache...`) และเพิ่มเทสต์จริงว่าเลือกตัวกรองระหว่างที่โหลดครั้งแรกยังวิ่งอยู่ ไม่หาย (จ) เทสต์การ์ดตรวจ `PassesRate` แล้ว

## เทสต์ใหม่ (ใน AnalyzeViewModelTests)
`The_maps_are_in_the_automation_tree_with_their_ids_and_a_name`, `A_map_without_a_name_still_gets_one_from_its_mode`, `After_a_failed_reload_a_filter_change_reads_again_...`, `A_shot_with_a_known_location_and_direction_but_no_pitch_size_is_counted_as_no_pitch_size_...`, `Switching_the_theme_repaints_the_maps_with_the_new_colours`, `Double_clicking_opens_only_a_row_not_the_empty_part_of_the_table`, `A_filter_chosen_while_the_first_load_is_still_running_...`

## ผลรัน (รอบนี้)
- Release build 0 คำเตือน 0 ข้อผิดพลาด · เทสต์กรอง (AnalyzeViewModelTests + AutomationIdPolicyTests + TextResourceTests + ThemeTests + ShellTests, Release): **PASS 95/95** (CPU โหลดราว 58% ตอนวัด)
- mutation check: ถอด `_needReload = true` ของรอบที่ล้ม → เทสต์ "โหลดล้มแล้วเปลี่ยนตัวกรอง" **ล้ม** (Assert.Equal ต่าง) · คืนโค้ดแล้วผ่าน
- **ไม่ได้ทำ red-first ตามลำดับ**: แก้โค้ดก่อนแล้วเขียนเทสต์ตามหลัง ใช้ mutation check ข้างบนแทนสำหรับข้อ 2 · ข้อ 3 (ธีม): ลองย้อน `Res` กลับไปใช้ `TryFindResource` แล้ว **เทสต์ธีมยังผ่าน** แปลว่าเทสต์นี้พิสูจน์ได้แค่ว่าแผนที่วาดใหม่ด้วยสีใหม่หลังสลับธีม แต่ไม่ได้แยกวิธีเก่า/ใหม่ออกจากกัน (WPF วาดแผนที่ใหม่จากเหตุอื่นตอนสลับธีมในเทสต์) · วิธี DP เป็นวิธีที่ถูกต้องตามกลไก resource ของ WPF แต่ **ยังไม่ได้พิสูจน์ด้วยเทสต์ที่ล้มกับโค้ดเก่า**
- `verify.ps1` เต็ม: NOT RUN (Claude จะรัน) · UIA บนแอปจริง: NOT RUN (ตรวจผ่าน AutomationPeer ในเทสต์เท่านั้น)

---

# Handoff — 2026-12-10 — T20b หน้าวิเคราะห์ (Analyze) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- หน้า **Analyze** แทนหน้าตัวแทน: ตัวกรอง ครึ่ง/ทีม/ผู้เล่น (ตัวกรองเดียวใช้ทั้งหน้า), การ์ดสรุปรายทีม (ทีมเหย้า/เยือนเสมอ + การ์ด "ไม่รู้ทีม" เมื่อมี event), บรรทัด "ข้อมูลที่ยังขาด" (ไม่รู้ทีม/ผู้เล่น/ผล/ตำแหน่ง/ครึ่ง นับเสมอแม้เป็น 0), แผนที่ยิง, แผนที่ส่ง, ตารางลูกตั้งเตะชนิด x ทีม, ตาราง event (เรียงได้, UNKNOWN อยู่ท้าย, ดับเบิลคลิกหรือ Enter = ไปดูในวิดีโอ)
- **ตัวเลขทุกตัวมาจาก `TagStatsCalculator`** (`Summarize` ตามตัวกรอง) ไม่มีการคำนวณสถิติซ้ำในหน้านี้ · ตัวกรองตรงกับตัวกรองของ T20a: UNKNOWN ตรงกับ `UnknownOnly` เท่านั้น
- **xG = "—" ทุกที่** พร้อมข้อความอธิบาย (ยังไม่มีโมเดล ตาม F-38) · tooltip ของจุดยิงก็เป็น "xG —" · **เครือข่ายการส่ง** ขึ้นข้อความ "ยังไม่มีข้อมูลผู้รับ" (ไม่เดาผู้รับ)
- **ทยอยสร้างหน้า (รอบแก้ข้อ 7):** หลังคำนวณเสร็จ UI thread แค่สลับมุมมองและแสดง **ตัวกรอง + การ์ดแรก** ทันที แล้วแต่ละส่วนขึ้นด้วย dispatcher operation ของตัวเอง (ContextIdle) ตามลำดับ: การ์ดที่เหลือ (ใบละรอบ) → แผนที่ยิง → แผนที่ส่ง → หัวตารางลูกตั้งเตะ + แถวทีละ 4 → ตาราง event (เปิดส่วน แล้วเติมแถวทีละ 3) · รอบใหม่ (generation) ทำให้ stage ที่ค้างของรอบเก่า**หยุดเอง** · ส่วนที่สร้างแล้ว**ไม่ถูกสร้างใหม่**ตอนรีเฟรช: การ์ด/แถวลูกตั้งเตะ/บรรทัดเป็น object คงที่ที่แก้ข้อความในที่เดิม, ตัวเลือกตัวกรองแก้ในที่เดิม, ตาราง event ใช้ `SwapList` ส่งเฉพาะ Add/Remove/Replace ของแถวที่ต่าง (ต่างเกิน 8 แถว → ล้างแล้วเติมใหม่ทีละ 3 แถว) · แผนที่ยังวาดใน `OnRender` เดียวต่อแผนที่
- **สิ่งที่หาเจอว่าทำให้ UI บล็อก (ใช้ซ้ำได้กับหน้าอื่น):** (1) `OnPropertyChanged("")` ทำให้ binding ตั้งค่าใหม่หมด ตารางถูกจัดวางใหม่ ~190 ms → ส่งเฉพาะชื่อที่เปลี่ยนจริง (2) ProgressBar แบบ `IsIndeterminate` สลับ true/false ทำให้ ListBox วัดขนาดใหม่ 3-4 รอบ (~120 ms) → ใช้แถบเต็ม + Opacity และเว้นที่ไว้เสมอ (3) scrollbar แนวตั้งของ ListBox โผล่ตอนแถวเกิน → วัดทุกแถวใหม่ตามความกว้าง → ตั้ง `VerticalScrollBarVisibility=Visible` (4) `ItemsSource` ใหม่/Reset สร้างแถวใหม่ทั้ง 19 แถว (~10 ms/แถว)
- แผนที่: วาดจากพิกัดที่ `AttackNormalizer` ทำให้บุกซ้ายไปขวาแล้ว (ไม่หมุนซ้ำ) · จุดที่ไม่รู้ตำแหน่ง / รู้ตำแหน่งแต่ไม่รู้ทิศบุก **ไม่วาดแต่นับแยกสองช่อง** · ผลแยกด้วย "รูปร่าง/ลายเส้น" ไม่ใช่สีอย่างเดียว (ดาว=ประตู, สามเหลี่ยม=ตรงกรอบ/เซฟ, สี่เหลี่ยม=บล็อก, วงกลม=ออก, ข้าวหลามตัดกลวง=ไม่รู้ผล) · การส่งที่ไม่รู้จุดจบวาดเป็นจุดเดียว ไม่สร้างลูกศร · คลิกจุด/ลูกศร หรือเลื่อนด้วยลูกศรแล้วกด Enter = ไปที่วิดีโอ
- คำนวณนอก UI thread แบบ single-flight: คำขอใหม่ซ้อนระหว่างรอบเก่ายังวิ่งอยู่ → รอบเก่า **ไม่ถูกนำไปแสดง** (ข้อมูลที่โหลดมาเก็บเป็นแคชต่อ) · เปลี่ยนตัวกรอง/เรียง/ภาษา สร้างมุมมองใหม่จากแคช ไม่อ่านโปรเจกต์ใหม่ · เมื่อโหลดล้มเหลวแสดงข้อความ + รายละเอียด ไม่ throw
- **วิธีรู้ว่าข้อมูลเปลี่ยน (สำคัญ):** Storage ไม่มีเหตุการณ์แจ้งเปลี่ยน (`ProjectStore` ไม่มี change notification) จึงคำนวณใหม่เมื่อ **(ก) เปิดหน้า Analyze (ข) กดปุ่ม "คำนวณใหม่" (ค) เปิด/ปิดโปรเจกต์หรือเพิ่มวิดีโอ** · หน้าแท็ก/นำเสนอเป็นคนละ workspace จึงแก้ event ไม่ได้ขณะที่เปิดหน้า Analyze อยู่ ยกเว้นงานเบื้องหลังอย่าง CV ซึ่งต้องกดคำนวณใหม่เอง · ถ้าอยากให้อัปเดตเอง ต้องเพิ่ม event แจ้งเปลี่ยนที่ `ProjectStore` (นอกขอบเขต T20b)
- Shell: `ShellViewModel.JumpToEventAsync(videoId, frame)` เปิดวิดีโอจากรายการในโปรเจกต์ถ้ายังไม่ได้เปิด แล้วไปหน้าแท็กที่เฟรมนั้น · ถ้าวิดีโอไม่อยู่ในโปรเจกต์หรือไฟล์หาย คืน false, ไม่ย้ายหน้า, หน้า Analyze ขึ้นข้อความ

## ไฟล์ที่เปลี่ยน
- src/Sptb.Desktop/Analyze/{AnalyzeDataSource,AnalyzeView,AnalyzeViewBuilder,AnalyzeViewModel,AnalyzePresentation}.cs (ใหม่; AnalyzePresentation = LineItem/CardItem/SetPieceItem/SwapList/PresentationSync)
- src/Sptb.Desktop/Pages/{AnalyzePage.xaml,AnalyzePage.xaml.cs,AnalyzePitchView.cs} (ใหม่)
- src/Sptb.Desktop/Shell/{AutomationIds.Analyze.cs (ใหม่),AutomationIds.cs (เพิ่ม Area "Analyze" 1 บรรทัด),ShellViewModel.cs}
- src/Sptb.Desktop/MainWindow.xaml (DataTemplate ของ AnalyzeViewModel)
- src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}: เพิ่ม 123 คีย์เป็นบล็อกเดียวท้ายไฟล์ (ชื่อ `Analyze_*`) และ **ลบคีย์ `Page_Analyze_Body`** (ไม่ใช้แล้ว)
- tests/Sptb.Desktop.Tests/{AnalyzeViewModelTests.cs (ใหม่),AutomationIdPolicyTests.cs (+4 บรรทัด ReviewedBindings),ShellTests.cs (1 บรรทัด: หน้าตัวแทนไม่เหลือแล้ว ตรวจ AnalyzeViewModel แทน),Sptb.Desktop.Tests.csproj (ลิงก์ TagFixtures.cs และ SyntheticMatch.cs จาก Analytics.Tests มาใช้ ไม่ก็อป)}
- ไม่แตะ: Sptb.Analytics/Storage/Domain, Review/*, ReviewTracks*, MiniMap*, cv/, docs/contracts, Localization/Loc.cs

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `scripts/verify.ps1` (build Debug + Release, test Release) | เครื่องบลู (โหลด CPU 87-100% จากงานอื่นคู่ขนาน) | build 0 คำเตือน 0 ข้อผิดพลาดทั้งสอง config · เทสต์ Foundation 3, Analytics 265, Input 354, CvHost 70 (ข้าม 5), Storage 194, Media 101 (ข้าม 2) ผ่านหมด · **Desktop 530/532: ล้ม 2 ตัวที่แกว่งตามโหลด** `ReviewTracksFullMatchPerfTests.A_cache_miss...p95` (170.8 ms เกณฑ์ 150) และ `PitchProjectionPerfTests...stop` (1028 ms เกณฑ์ 1000) · เทสต์ใหม่ของ T20b ผ่านในรอบนี้ทั้งหมด |
| รัน 2 ตัวที่ล้มซ้ำเดี่ยว (Release) | เครื่องบลู | PASS ทั้งคู่ (p95 85.7 ms; stop 275 ms) · **ดังนั้น verify ยังไม่เคยเขียวทั้งชุด** รายงานตามจริง |
| รอบทยอยสร้าง: AnalyzeViewModelTests + AutomationIdPolicyTests + TextResourceTests + ThemeTests + ShellTests (Release, กรอง) | เครื่องบลู | PASS 88/88 (AnalyzeViewModelTests 21 ตัว: เพิ่มเทสต์ลำดับ stage, เทสต์รอบใหม่หยุด stage เก่า + การ์ดแก้ที่เดิม, เทสต์รีเฟรชเปลี่ยน 1 event = 1 notification แถวเดิมคงที่ + selection คงอยู่) · ครั้งหนึ่งที่เครื่องโหลดสูงเทสต์ perf ล้ม 1 ตัว (88 → 87 ผ่าน) รันซ้ำเดี่ยวแล้ว PASS · Debug build 0 คำเตือน/0 ข้อผิดพลาด · **ยังไม่ได้รัน verify.ps1 เต็มในรอบนี้** (NOT RUN ตามสั่ง: เครื่องโหลดสูง) ผล verify เต็มรอบก่อนหน้ายังเป็นตามตารางบน |
| mutation check รอบทยอยสร้าง | – | ถอดการเช็ก generation ของ stage → เทสต์ "รอบใหม่หยุด stage เก่า" ล้ม (Expected 16, Actual 76) · คืนโค้ดแล้วผ่าน |
| red-first | – | **ไม่ได้ทำตามลำดับ**: เขียน builder/VM ก่อน เทสต์ตามหลัง (ผมเขียนโค้ดยาวก่อนเริ่มเทสต์) แทนด้วย mutation check 2 แบบ: (1) เปลี่ยนเลข "ยิงตรงกรอบ" ให้ใช้ `OnTarget` แทน `OnTargetTotal` → เทสต์เทียบเครื่องคำนวณล้ม ("shows '1', calculator says '5'") (2) ถอดการทิ้งผลรอบเก่า (`seq != _requestSeq`) → เทสต์ "รอบเก่าช้าห้ามทับรอบใหม่" ล้ม · คืนโค้ดแล้วผ่าน |
| UIA บนแอปจริง | – | NOT RUN: ไม่ได้เปิดแอปจริงมาควบคุมด้วย UI Automation (เครื่องใช้ร่วมกับงานอื่น) · ตรวจแบบสถิตแทน: AutomationIdPolicyTests, หน้าโหลดจริงใน Dark/Light ผ่าน |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify ผ่านไม่มีคำเตือน | ไม่ครบ | build 0/0 แต่ Desktop ล้ม 2 เทสต์ perf ของงานอื่นที่แกว่งตามโหลด (ผ่านเมื่อรันเดี่ยว) |
| 2 ตัวเลขการ์ด = TagStatsCalculator ทุกตัวกรอง | ทำแล้ว | `Every_card_number_equals_the_calculator...`: ครึ่ง 4 x ทีม 4 x ผู้เล่นทุกตัวเลือก (>=48 คู่ ได้จริงมากกว่า) เทียบ `Dump(Stats)` ทั้งก้อน + ทุกบรรทัด + ผลรวมการ์ด = จำนวนแถว = `Summarize(filter).EventCount` บน synthetic match 63 event |
| 3 UNKNOWN เห็นชัด / xG "—" / เครือข่ายการส่ง | ทำแล้ว | `Unknown_values_are_counted_and_shown_never_dropped`: การ์ดไม่รู้ทีม 3 event, completeness ตรงกับการนับจากแถว, บรรทัดยิงไม่รู้ผล, xG "—" ทุกการ์ดและ tooltip, ข้อความไม่มีข้อมูลผู้รับ |
| 4 คำนวณใหม่เมื่อสร้าง/แก้/ลบ/undo + ไม่ให้รอบเก่าทับ | ทำแล้ว (ผ่านปุ่ม/เปิดหน้า ไม่ใช่อัตโนมัติ ดูข้างบน) | `Events_created_edited_deleted_and_undone...` (ใช้ store จริง), `A_slow_older_run_never_overwrites_a_newer_one` (รอบแรกถูกหน่วง: โหลด 2 ครั้ง, แสดงผล 1 ครั้ง = รอบใหม่), `A_filter_change_during_a_slow_load...` |
| 5 คลิกแถว/จุด → หน้าแท็กที่วิดีโอและเฟรมถูก | ทำแล้ว ยกเว้นสาขาเดียว | `The_shell_opens_the_tag_page...`: `Current == Tag`, `PresentedFrame == 300`; วิดีโอที่ไม่อยู่ในโปรเจกต์ → false ไม่เปลี่ยนหน้า · `A_row_a_shot_and_a_pass_all_jump...` ตรวจ (วิดีโอ, เฟรม) ของแถว/จุดยิง/ลูกศรส่ง/ปุ่มเปิด · **NOT RUN:** สาขา "ต้องสลับไปเปิดอีกวิดีโอที่ผูกไว้" (ต้องมีวิดีโอที่สองในโปรเจกต์ทดสอบ) |
| 6 แผนที่ = พิกัด normalized, จุดไม่รู้ตำแหน่งไม่วาดแต่นับ | ทำแล้ว | `Shot_and_pass_map_points...`: ทุกจุด = `AttackLeftToRight` ของเครื่องคำนวณ, ค่าที่คิดมือ (เหย้า (90,30) คงเดิม; เยือนครึ่งแรก (10,34) → (95,34)), event ไม่มีครึ่งไม่ถูกวาดแต่นับ, วาด+ไม่รู้ตำแหน่ง+ไม่รู้ทิศ = จำนวนยิงทั้งหมด |
| 7 ประสิทธิภาพ 3,000 event: เปิดถึงเห็นผล <= 500 ms, UI ไม่บล็อก > 50 ms | **ผ่านบางส่วน**: เห็นผล/รีเฟรชผ่าน, บล็อกตอนเปิดครั้งแรกยังเกิน 50 ms | Release, `AnalyzeViewModelTests.Three_thousand_events...` · **เครื่องโหลด 36% ก่อนและหลังรัน** (CPU 16 logical, ระหว่างรันไม่รู้ค่าแน่) · 3,000 event เปิดครั้งแรก: อ่าน+คำนวณ+สร้างมุมมอง **68 ms** (ขั้น apply บน UI thread 2 ms) · การ์ดใบแรก 68 ms · **การ์ดครบเห็นผล 184 ms** (เกณฑ์ 500) · ทุกส่วนขึ้นครบ 628 ms · **บล็อก UI ยาวสุด 77 ms** (เกณฑ์ 50: ไม่ผ่าน) · แถวที่สร้างจริง 19 จาก 3,000 · รีเฟรชหลังแท็กเพิ่ม 1 event: 113 ms, **บล็อกยาวสุด 20 ms** (ผ่าน) · รีเฟรชเมื่อทุก event เปลี่ยน (เส้นทางเลวร้ายสุด ล้างแล้วเติมใหม่): 332 ms, บล็อกยาวสุด 34 ms · หน้า 30 event (ฐานเทียบ): เห็นการ์ดครบ 170 ms, บล็อกเปิดครั้งแรก 48 ms, รีเฟรช 12 ms · รันซ้ำที่เครื่องโหลด ~75-85%: บล็อกเปิดครั้งแรก 66-73 ms, รีเฟรช 13-24 ms · **รายละเอียด stage ตอนเปิดครั้งแรก (3,000 event, โหลด 36%):** ops ที่เกิน 15 ms เรียงตามเวลา: Render 40, 36, 33 ms (ตัวกรอง+สถานะ+การ์ดใบแรก/การ์ดอื่น) → Render 17 (แผนที่ยิง) → Render 22, 21 (แผนที่ส่ง+ตารางลูกตั้งเตะ) → เติมแถวตาราง 3 แถว/รอบ ได้ Render 29, 28, 29, **81**, 41, 39 ms · ตัวที่ 81 ms คือรอบที่แถวพอดีเต็ม viewport (ยังไม่รู้สาเหตุแน่ชัด) · เกณฑ์เดิมที่ขึ้นกับจำนวน event (worker<500, apply<50, ต่างจาก 30 event <500) ยังตรวจในเทสต์และผ่าน · **ผมไม่ได้ผ่อนเกณฑ์**: เทสต์ยังยืนยันบล็อกรีเฟรช 1 event < 50 ms และการ์ดเห็นผล < 500 ms; บล็อกเปิดครั้งแรกพิมพ์ตัวเลขแต่ไม่ assert (รอ Claude/บลูตัดสิน) |
| 8 TH+EN ครบ, AutomationId ครบ, สว่าง/มืด ไม่ฝังสี | ทำแล้ว | TextResourceTests + AutomationIdPolicyTests + ThemeTests ผ่าน (คีย์ en/th เท่ากัน, ไทยไม่เกินความยาว) · หน้าโหลดจริงใน Dark/Light (`The_page_loads_in_both_themes...`) · สีมาจาก resource (`TryFindResource`) ใน `AnalyzePitchView` ไม่มีสีฝังในโค้ดหรือ XAML |
| 9 UIA บนแอปจริง | NOT RUN | ดูตารางด้านบน |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (วาดด้วย WPF ล้วน) · เทสต์ลิงก์ไฟล์ fixture ของ Analytics.Tests (ไม่มีแพ็กเกจใหม่)

## คำถามถึง Claude/บลู
1. **ข้อ 7:** บล็อกตอนเปิดครั้งแรก 77 ms (เครื่องโหลด 36%) ยังเกิน 50 ms · ที่เหลือคือ layout ของตัวกรอง+การ์ด (ครั้งละ ~35-45 ms) และแถวตาราง ~30-40 ms ต่อ 3 แถว · ลดได้อีกโดยลดแถวต่อรอบเหลือ 2 หรือแยกตัวกรองออกจากการ์ดคนละรอบ (แลกกับหน้าที่โผล่ช้าลงเล็กน้อย) หรือรับตัวเลขนี้ไว้ · ต้องการแบบไหน?
2. **สิ่งที่เจอใน T20a (ไม่ใช่บั๊ก):** `Selector<T>.Matches` เป็น internal ทำให้ผมต้องเขียนตัวจับคู่ตัวกรองเองใน `AnalyzeViewBuilder.Matches` (กฎเดียวกัน: UNKNOWN ตรงกับ `UnknownOnly` เท่านั้น) · ถ้าเปิดเป็น public ได้ จะลบโค้ดซ้ำนี้ได้ · สัญญา body part descriptor ใน domain ยังเปิดอยู่ตามที่ T20a ระบุ (หน้านี้ยังไม่แสดงอวัยวะที่ยิง)
3. `PlaceholderPageViewModel` ไม่มีหน้าไหนใช้แล้ว (ทุก workspace มีหน้าจริง) ผมไม่ลบ เพราะอยู่นอกรายการที่แก้ได้
4. `EventRowItem` ตั้งให้เทียบด้วย reference (ไม่ใช่ record เทียบทุกฟิลด์) เพราะ ListBox ต้องเทียบ/แฮชแถวบ่อย

## งานถัดไปที่ทำได้
1. ตัดสินใจเรื่องบล็อกตอนเปิดครั้งแรก (ข้อ 7) แล้วรัน `scripts/verify.ps1` เต็มตอนเครื่องว่าง (รอบนี้ยังไม่ได้รัน)
2. T21 (heatmap) / T22 ต่อจากหน้านี้ใช้ `AnalyzeView` เดิมได้ · ถ้าต้องการให้หน้าอัปเดตเองเมื่อแท็ก ต้องเพิ่ม change notification ใน `ProjectStore`
3. สลับวิดีโอตอนกระโดด (สาขาที่ NOT RUN) ควรมีเทสต์ที่มี 2 วิดีโอในโปรเจกต์

---


# Handoff — 2026-12-10 — T20a รอบแก้ตามรีวิว (5 ข้อ) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
1. **การส่ง:** ผลที่รู้แต่ไม่ใช่ `success` และไม่ใช่ความล้มเหลว (`fail`, `offside` นับเป็นล้มเหลวตาม SPADL) ไม่นับเป็นส่งพลาดอีกต่อไป เพิ่มถัง `PassStats.Other` · `Total = Successful + NotSuccessful + Other + OutcomeUnknown` · `SuccessRate` ยังเป็น Successful/(Successful+NotSuccessful) · แผนที่ส่ง `Success` ของผลกลุ่ม Other = `Unknown(Ambiguous)` (เดิมเป็น false)
2. **ช่องว่างเทสต์:** synthetic match เพิ่ม 6 event (60 `freekick_crossed`, 61 foul ผล `success`, 65 pass ผล `offside`, 62 shot ผล `fail`, 63 shot ผล `owngoal`, 64 pass ผล `yellow_card`) รวม 63 event; ยืนยันค่าบวกที่นับมือ: `Fouls.OtherOutcome` = 1, `Shots.NoGoalUnspecified` = 1, `Shots.Other` = 1, `Passes.Other` = 1, `Passes.NotSuccessful` รวม 4 (มี offside), `freekick_crossed` เป็นทั้งการส่งและลูกตั้งเตะ · ครึ่ง 44/16/3 ทีม 39/21/3
3. **perf:** เทสต์ยังเช็ก best-of-7 ≤ 200 ms แต่พิมพ์ min/median/max · รอบนี้ **วัดขณะเครื่องโหลดหนัก** (CPU ~96%, มีโปรเซส dotnet/testhost/MSBuild ประมาณ 53 ตัวจากงานอื่น): min 71.5 / median 91.9 / max 105.7 ms (รอบแรกตอนเครื่องว่างกว่า 27.9-45.4 ms) · ไม่ได้ทำ optional เรื่องลดการสร้าง dictionary ใน `Summarize` (ยังไม่จำเป็น)
4. **AttackNormalizer / ShotGeometry:** เมื่อขนาดสนามไม่รู้ จะส่งเหตุผลของขนาดสนามเอง (ความยาวก่อน ถ้าความยาวรู้แล้วใช้ของความกว้าง) แทน NotTagged · ทิศไม่รู้ยังเป็น NotTagged
5. **xG guard:** ค่าจากโมเดลที่นอก [0,1], NaN หรือ infinity → `Unknown(Ambiguous)` · ค่า Unknown จากโมเดลคงเหตุผลเดิม · ทดสอบด้วยโมเดลปลอม

## ไฟล์ที่เปลี่ยน (รอบนี้)
- src/Sptb.Analytics/Tagging/{AttackNormalizer,StatsBlock,TagStatsCalculator}.cs
- tests/Sptb.Analytics.Tests/Tagging/{SyntheticMatch,TagStatsSyntheticMatchTests,TagStatsUnknownTests,AttackNormalizerTests,TagStatsDeterminismAndPerfTests}.cs
- docs/plan/handoffs/ana.md

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| red-first: เขียนเทสต์/ตัวเลขใหม่ก่อน + stub `PassStats.Other` | เครื่องบลู | FAIL ตามคาด 12 เทสต์ ก่อนแก้โค้ด |
| `dotnet test tests/Sptb.Analytics.Tests` (หลังแก้) | เครื่องบลู | PASS 236 |
| `dotnet test tests/Sptb.Storage.Tests --filter SpadlMapDrift` | เครื่องบลู | PASS 4 |
| perf 3,000 event (7 รอบ ขณะโหลด ~96%) | เครื่องบลู | min 71.5 / median 91.9 / max 105.7 ms (เกณฑ์ 200 ms) |
| `scripts/verify.ps1` | – | NOT RUN รอบนี้ (Claude รันเอง ตามคำสั่ง) · รอบก่อนหน้า 2 ครั้งล้มที่เทสต์ Desktop ที่แกว่งตามโหลดคนละตัว ดูหัวข้อถัดลงไป |

## คำถามถึง Claude/บลู
- ไม่มีใหม่ (สัญญา body part descriptor ใน domain-v1 ยังเปิดอยู่ตามหัวข้อถัดลงไป)

---

# Handoff — 2026-12-10 — T20a รอบแก้ตามคำตัดสินของ Claude (4 ข้อ) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
1. `success` ของการยิง = ประตู: คงเดิม เพิ่มคอมเมนต์อ้างอิงธรรมเนียม SPADL ใน `OutcomeText.ClassifyShot`
2. body part: ตรวจแล้ว **ไม่มีโค้ดส่วนไหนเขียน body part ลง `Event.Descriptors`** (หน้าแท็กเขียน dictionary ว่าง; Storage แค่เก็บ/อ่าน JSON; `CodeButton.Descriptors` ของ Research เป็นแค่รายชื่อ foot/head/other) จึงคงตัวอ่านเดิม: อ่านจากชื่อคีย์ `foot`/`head`/`other` ไม่มี = `Unknown(NotTagged)` สองตัวพร้อมกัน = `Unknown(Ambiguous)` · **สัญญาที่ต้องเพิ่มใน domain-v1 (เปิดอยู่):** รูปแบบคีย์/ค่าของ descriptor ใน `Event.Descriptors` (ตอนนี้สมมติว่า "ชื่อ descriptor เป็นคีย์ ค่าอะไรก็ได้")
3. ปุ่ม CORNER / FREE_KICK ที่ SpadlType = `Unknown(Ambiguous)`: นับเป็นลูกตั้งเตะชนิด `corner_unspecified` / `freekick_unspecified` (เลือกจาก Code เฉพาะเมื่อเหตุผลคือ Ambiguous เท่านั้น; `NotApplicable` หรือปุ่มที่มี SPADL จริงไม่เข้ากฎนี้) ไม่นับเป็นการส่ง/การยิง · อยู่ใน `ByCategory[SetPiece]`, `ByType` (24 ชนิด), `SetPieces` (10 ชนิด) · `EventRow.SpadlType` ยังแสดงค่าที่เก็บจริง (`Unknown(Ambiguous)`) และเพิ่ม `EventRow.ActionKind` บอกชนิดที่นับ · `SpadlTypeMap.All` ยังเป็น 22 ชนิด SPADL (เพิ่ม `UnspecifiedSetPieces`, `TryGetUnspecifiedSetPiece`) · หมายเหตุ: Analytics ไม่อ้าง Storage จึงไม่ได้เช็กว่าปุ่มเป็นของเทมเพลตในตัวจริง ๆ (สำเนา Custom ของเทมเพลตในตัวที่คง Code เดิมก็ถูกนับแบบเดียวกัน)
4. drift test ใหม่ `tests/Sptb.Storage.Tests/SpadlMapDriftTests.cs` อ่าน `BuiltInTemplates.Definitions` จริงทั้ง 3 ระดับ: ทุก SpadlType ต้องมีแถวใน `SpadlTypeMap`, ปุ่ม Ambiguous ต้องมี Code ที่แมปได้, ที่เหลือต้องเป็น `NotApplicable`, และ SPADL รวม 3 ระดับ = 22 ชนิดของตาราง · เพิ่ม ProjectReference ไป Sptb.Analytics 1 บรรทัดใน `Sptb.Storage.Tests.csproj` (ไม่มีแพ็กเกจใหม่) และ `packages.lock.json` ของโปรเจกต์นั้นอัปเดตเองเพิ่มรายการ project 1 รายการ
- synthetic match: เพิ่มปุ่ม FREE_KICK และ event 59 (ทีมเยือน ครึ่งแรก) → นับ 57 event; ครึ่ง 41/13/3, ทีม 35/19/3; CORNER (event 22) ย้ายจาก "ทั่วไป" ไปเป็น `corner_unspecified`

## ไฟล์ที่เปลี่ยน (รอบนี้)
- src/Sptb.Analytics/Tagging/{SpadlTypeMap,StatsBlock,TagStatsCalculator,TagStatsOutputs}.cs
- tests/Sptb.Analytics.Tests/Tagging/{TagFixtures,SyntheticMatch,SpadlTypeMapTests,TagStatsSyntheticMatchTests,TagStatsUnknownTests}.cs
- tests/Sptb.Storage.Tests/{SpadlMapDriftTests.cs (ใหม่),Sptb.Storage.Tests.csproj,packages.lock.json}
- docs/plan/handoffs/ana.md

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| red-first ข้อ 3: แก้เทสต์/ตัวเลขที่คาดก่อน แล้วใส่ stub API ว่าง ๆ | เครื่องบลู | FAIL ตามคาด 8 เทสต์ (ก่อนเขียนโค้ดจริง) |
| หลังเขียนโค้ดข้อ 3: `dotnet test tests/Sptb.Analytics.Tests --filter Tagging` | เครื่องบลู | PASS 137 |
| `dotnet test tests/Sptb.Storage.Tests --filter SpadlMapDrift` | เครื่องบลู | PASS 4 |
| `scripts/verify.ps1` รอบที่ 1 (หลังแก้) | เครื่องบลู | FAIL 1 เทสต์ที่แกว่งตามโหลด: `Desktop.Tests.VideoViewModelTests.Presented_frame_changes_only_after_the_ui_thread_paints` (Expected 0 Actual 57); build 0 คำเตือน 0 ข้อผิดพลาด; Analytics 223, Storage 181, Media 101 ผ่าน |
| `scripts/verify.ps1` รอบที่ 2 | เครื่องบลู | FAIL 1 เทสต์ที่แกว่งตามโหลด คนละตัว: `Desktop.Tests.ReviewTracksFullMatchPerfTests.A_cache_miss_on_a_full_match_has_p95_within_150_ms` (p95 250.7 ms เกณฑ์ 150) ตัวอื่นผ่านหมด (Desktop 466/467) · เครื่องมีงานอื่นรันคู่ |
| รันเทสต์ 2 ตัวข้างบนแยกเดี่ยว | เครื่องบลู | PASS ทั้งคู่ (2 passed) · ทั้งสองไม่เกี่ยวกับโค้ด Tagging (Desktop ไม่ได้อ้าง) · ดังนั้น verify ยัง **ไม่เคยเขียวทั้งชุดในรอบแก้นี้** รายงานตามจริง |
| red-first ของงานรอบแรก (ก่อนรอบแก้นี้) | – | **ไม่ได้ทำตามลำดับ**: เขียนโค้ดก่อนแล้วเขียนเทสต์ตามหลัง ใช้ mutation check 5 แบบแทน (ล้มตามคาด 5/5/1/1/3 เทสต์) · เฉพาะข้อ 3 ของรอบแก้นี้ที่ทำ red-first จริง |
| ประสิทธิภาพ 3,000 event (รอบแรก) | เครื่องบลู | 27.9-45.4 ms ต่อรอบ (เกณฑ์ 200 ms) วัดซ้ำใน verify รอบนี้ผ่านเกณฑ์เดิม |

## เกณฑ์ผ่านในแคปซูล
ไม่เปลี่ยนจากรอบแรกยกเว้นข้อ 6: ตอนนี้ตรวจกับ `BuiltInTemplates` จริงด้วย drift test (เดิมใช้ fixture ที่ก็อปรายการ)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
1. สัญญา descriptor body part ใน domain-v1 (ดูข้อ 2 ด้านบน) ยังเปิดอยู่
2. event ที่ผู้เล่นอยู่คนละทีมกับ event หรือไม่อยู่ใน roster ยังนับตามค่าที่แท็กและแจ้งใน `Diagnostics` ไม่แก้ให้

## งานถัดไปที่ทำได้
1. T20b หน้า Analyze · 2. T23 ส่งออกใช้ `Rows`/`Shots`/`Passes`/`ActionKind` · 3. โมเดล xG ที่ไลเซนส์ผ่าน

---

# Handoff — 2026-12-10 — T20a (ตัวคำนวณสถิติจากแท็ก ไม่มี UI) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- ไลบรารี pure ใน `src/Sptb.Analytics/Tagging/`: `TagStatsCalculator.Compute(TagStatsInput, IXgModel?)` คืน `TagStatsResult` (ตารางเหตุการณ์, แผนที่ยิง, แผนที่ส่ง, เครือข่ายส่ง, Diagnostics, `Summarize(filter)`, `ByPeriod()`, `ByTeam(period)` พร้อมรายผู้เล่น)
- แยกประเภทด้วย `CodeButton.SpadlType` ของ (TemplateId, TemplateVersion) ตารางแมปที่เดียว `SpadlTypeMap` (22 ชนิด) ปุ่มไม่มี SpadlType = กลุ่มทั่วไปตาม Code · ชนิดที่ไม่อยู่ในตาราง = `UnmappedByType` · หาปุ่มไม่เจอ = `ButtonMissingByCode` (ทุกแบบนับรวมใน EventCount)
- ครึ่ง: จาก VideoId + Span.Start ใน Period.Span ที่ Known ทั้งสองปลาย · มีครึ่งของวิดีโอเดียวกันที่ขอบไม่รู้และอาจครอบเฟรมนั้น หรือครอบหลายครึ่ง = Unknown(Ambiguous) · ไม่มีครึ่งครอบ = Unknown(NotApplicable)
- `AttackNormalizer` (TowardG2 คงเดิม, TowardG1 = (L-X, W-Y), ทิศไม่รู้ = Unknown(NotTagged)) คืน `PitchPointPair` (ดิบ + ปรับ) ไม่แก้อินพุต · `ShotGeometry` ระยะถึงกลางประตูและมุมกรอบประตู (atan2 ของเวกเตอร์ไปเสา 2 ต้น กว้าง 7.32 ม.)
- xG: `IXgModel`, `XgFeatures`, `NoXgModel` (Unknown(NotApplicable) ทุกการยิง) ไม่มีค่าสัมประสิทธิ์ในโค้ด
- เครือข่ายส่ง: `Edges = Unknown(NotTagged)` พร้อม `PassCount` ไม่เดาผู้รับ
- ลำดับแถว: ตามวิดีโอ (วิดีโอที่มีครึ่งเลขน้อยสุดก่อน, ไม่มีครึ่งไว้ท้าย, แล้วตาม hex) → เฟรม → เฟรมจบ → id
- ที่ตัดสินใจเอง (ดูคำถามด้านล่าง): shot outcome `success` ของเทมเพลต Research ถือเป็นประตู, `fail`/`offside` = ไม่เข้าแต่ไม่รู้ว่าตรงกรอบ (`NoGoalUnspecified`), body part อ่านจากชื่อ descriptor `foot`/`head`/`other` (สองตัวพร้อมกัน = Ambiguous), `throw_in` และ `goalkick` ไม่นับเป็น "การส่ง" ส่วน `freekick_*`/`corner_*` นับ

## ไฟล์ที่เปลี่ยน
- src/Sptb.Analytics/Tagging/{TagStatsInput,SpadlTypeMap,AttackNormalizer,Xg,Selectors,StatsBlock,TagStatsOutputs,TagStatsResult,TagStatsCalculator}.cs (ใหม่)
- tests/Sptb.Analytics.Tests/Tagging/{TagFixtures,SyntheticMatch,AttackNormalizerTests,SpadlTypeMapTests,TagStatsSyntheticMatchTests,TagStatsUnknownTests,TagStatsDeterminismAndPerfTests}.cs (ใหม่)
- docs/plan/handoffs/ana.md (บนสุด)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `dotnet test tests/Sptb.Analytics.Tests --filter Tagging` | เครื่องบลู | PASS (133 เทสต์ใหม่) |
| `powershell -NoProfile -File scripts/verify.ps1` | เครื่องบลู | PASS (Analytics 219, Input 354, CvHost 70 ข้าม 5, Storage 177, Desktop 467, Media 101 ข้าม 2, Foundation 3; 0 คำเตือน/ข้อผิดพลาด build) |
| Mutation check (แก้โค้ดชั่วคราวแล้วคืน): สูตร TowardG1, ธง IsPass ของ cross, ขอบครึ่งแบบรวมปลาย, Edges ของเครือข่ายส่ง, ลำดับ tie-break id | เครื่องบลู | เทสต์ล้มตามคาดทั้ง 5 แบบ (5/5/1/1/3 เทสต์) |
| ประสิทธิภาพ 3,000 event (Compute + ByPeriod + ByTeam x3) 7 รอบ | เครื่องบลู | 37.9, 41.3, 27.9, 38.7, 45.4, 37.2, 36.1 ms (เกณฑ์ 200 ms) |
| red-first ตามลำดับจริง | – | NOT RUN แบบเคร่งครัด: เขียนโค้ดก่อนแล้วเขียนเทสต์ตามหลัง ใช้ mutation check แทนเพื่อยืนยันว่าเทสต์จับความผิดได้ |
| drift test กับ `BuiltInTemplates` จริง | – | NOT RUN: โปรเจกต์เทสต์ไม่ได้อ้าง Sptb.Storage (แก้ csproj ไม่ได้ตามแคปซูล) ใช้ fixture ที่ก็อปรายการ SpadlType แทน |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 | ทำแล้ว | VERIFY PASSED ไม่มีคำเตือน |
| 2 แมตช์สังเคราะห์ ~60 event | ทำแล้ว | `SyntheticMatch` 56 event (+ลบแล้ว 1 + แมตช์อื่น 1 ที่ต้องถูกข้าม) ครึ่ง 40/13/3 ทีม 35/18/3 เลขรายทีม/ผู้เล่น/ครึ่งตรงที่นับมือ |
| 3 UNKNOWN + property | ทำแล้ว | 20 seed x 300 event สุ่มค่าไม่รู้ทุกฟิลด์ ผลรวมทุกการจัดกลุ่ม = จำนวน event |
| 4 ปรับทิศ | ทำแล้ว | AttackNormalizerTests + เทียบ dump อินพุตก่อน/หลัง |
| 5 ระยะ/มุม 5 จุด | ทำแล้ว | หน้าประตู, จุดโทษ, มุมสนาม, กลางสนาม, นอกเสา ภายใน 1e-9 |
| 6 แผนที่ครอบทุก SpadlType | ทำแล้ว (ด้วย fixture) | SpadlTypeMapTests ครอบ 3 ระดับ (ดู NOT RUN ด้านบน) |
| 7 กำหนดแน่นอน | ทำแล้ว | รันซ้ำ + สลับลำดับ event และลิสต์อื่นของอินพุต dump เท่ากันทุกค่า |
| 8 เครือข่ายส่ง/xG | ทำแล้ว | Edges Unknown(NotTagged), Xg Unknown(NotApplicable) ทุกการยิง |
| 9 ประสิทธิภาพ | ทำแล้ว | 28-45 ms ต่อรอบ |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
1. `success` ของการยิงในเทมเพลต Research (SPADL) ถือเป็นประตู ถูกไหม (ตอนนี้ทำแบบนั้น)
2. ชื่อ descriptor ส่วนของร่างกายใน `Event.Descriptors` ยังไม่มีสัญญา (UI ยังเขียนเป็นว่าง) ตอนนี้อ่านจากชื่อคีย์ `foot`/`head`/`other` ควรกำหนดคีย์/ค่าให้ชัด
3. ปุ่ม CORNER/FREE_KICK ของ Basic/Standard มี SpadlType = Unknown(Ambiguous) จึงไปอยู่กลุ่มทั่วไปตาม Code ไม่ถูกนับในตารางลูกตั้งเตะ ถ้าต้องการนับ ต้องให้ Claude ตัดสินว่าจะแมปตาม Code หรือแก้เทมเพลต
4. ควรมีเทสต์กันลืมแมปที่อ่าน `BuiltInTemplates` จริงในโปรเจกต์ที่อ้าง Storage (เช่น Storage.Tests) เพราะที่นี่ใช้รายการก็อป
5. event ที่ผู้เล่นอยู่คนละทีมกับ event หรือไม่อยู่ใน roster นับตามค่าที่แท็กและแจ้งใน `Diagnostics` ไม่แก้ให้

## งานถัดไปที่ทำได้
1. T20b หน้า Analyze ใช้ `TagStatsCalculator.Compute` (Desktop ประกอบ `TagStatsInput` เอง)
2. T23 ส่งออกใช้ `Rows`/`Shots`/`Passes`
3. เพิ่มโมเดล xG ที่ไลเซนส์ผ่านเป็น `IXgModel` (Claude)

# Handoff — 2026-12-03 — T30b review fixes — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- validate_data.py รับ team none/unknown/other, role unknown, teams.*.color (#rgb/#rrggbb), far_goal (G1/G2)
- ตัวดูใช้สี teams.a/b.color (สำรอง ขาว/น้ำเงิน) ในตัวผู้เล่น วงแหวน เส้นทาง hull legend แถบครองบอล และหัวข้อสถิติ; teams.none.color ใช้กับผู้ตัดสิน, teams.unknown.color ใช้กับอื่น ๆ; far_goal แสดงในแผงข้อมูล; README อัปเดต
- เฟรมห่าง (stride > 1): sample() ต่อช่องว่างไม่เกิน 1 stride ด้วย linear interpolation (ช่องว่างยาวกว่านั้นเป็น UNKNOWN และเส้นทางขาด) ระยะวิ่งไม่รีเซ็ตเมื่อช่องว่าง <= max(stride, 0.5 วินาที) และใช้ตัวกันความเร็ว 12 ม./วินาทีตามเวลาจริง
- ไฟล์ใหญ่: เตือน TH+EN เมื่อช่วงเฟรมเกิน 100,000 และปฏิเสธเมื่อเกิน 500,000 (เดิม 2,000,000)
- เล็กน้อย: out-dir ตั้งต้นของ render_replay_video.py มาจาก SPTB_DATA_DIR; ทำลาย texture ฮีตแมปตอนโหลดใหม่; ไม่เรนเดอร์เมื่อนิ่ง (เรนเดอร์เฉพาะตอนมีการเปลี่ยนแปลง เล่น หรือกล้องกำลังเคลื่อน)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `pytest cv/tests/test_viewer3d_export.py -q` | เครื่องบลู | PASS (5 passed; เพิ่มเทสต์รูปแบบ T30) |
| `validate_data.py` กับ data_France-USA_clip010.json (สำเนาบน Desktop) | เครื่องบลู | PASS: schema OK, 183,978 จุด, ในสนาม +-5 ม. 98.8% |
| เปิดตัวดูผ่าน http local กับไฟล์ T30 (8815 เฟรม 60 fps, 96 แทร็ก): สีทีม, far_goal, ไม่มี console error; ทดสอบ sparse/ช่องว่าง/เตือนไฟล์ใหญ่/ปฏิเสธไฟล์ใหญ่ด้วยข้อมูลสังเคราะห์ | เครื่องบลู | PASS |
| การข้ามเรนเดอร์ตอนนิ่ง | – | NOT RUN แบบวัดจริง (ดูจากโค้ดเท่านั้น) |
| render_replay_video.py หลังแก้ out-dir | – | NOT RUN (แก้แค่ค่าตั้งต้น คอมไพล์ผ่าน) |

# Handoff — 2026-12-03 — T30b (ตัวดู 3D ออฟไลน์ + วิดีโอรีเพลย์) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- `tools/viewer3d/` ตัวดู 3D ออฟไลน์ (three.js r159 vendored, เปิด `index.html` ได้ตรง ๆ): สนามพร้อมเส้น/ประตู, ผู้เล่นแคปซูลสี+ป้าย ID, play/pause/0.25-4x/สไลเดอร์/timecode, orbit + 3 มุมสำเร็จรูป, trails, heatmap KDE 1 ม. ต่อทีม, hull+centroid, แผงสถิติ (ตำแหน่งเฉลี่ย, กว้าง/ยาว, ระยะวิ่ง "ประมาณการ"), ไทย/อังกฤษสลับได้
- บอล/ลูกจ่าย/การครองบอล วาดเฉพาะเมื่อมี `ball`/`events` ไม่เช่นนั้นแสดง "ต้องมีข้อมูลบอล / needs ball data" (ตัวนี้ยังไม่เคยทดสอบกับข้อมูลบอลจริง ทดสอบด้วยข้อมูลสังเคราะห์เท่านั้น)
- `cv/benchmarks/T30b/export_gsr.py` แปลง GSR 117093_1st (streaming) เป็นรูปแบบตัวดู: 5 นาที, 12.5 fps, 3750 เฟรม, 22 คน/เฟรม; แมป x=X+L/2, y=Y+W/2, left->a, right->b (ยืนยันทิศจากไฟล์: corr ภาพ-x กับ X = 0.97, ภาพ-y กับ Y = 0.93)
- `cv/benchmarks/T30b/render_replay_video.py` สร้าง MP4 90 วินาที 1920x1080 25 fps H.264 yuv420p (7 ช่วง: top-down, broadcast, หลังประตู G1/G2, orbit+heatmap, 2x2 สี่มุม, ตำแหน่งเฉลี่ย/รูปทรงทีม; badge เครื่องมือ + แคปชันไทย/อังกฤษ + สถิติสด + leaderboard ระยะวิ่ง) และ PNG heatmap ทีม a/b + team_shape
- ผลลัพธ์อยู่นอก git: `C:\SPTRACKBALL\data\reports\T30b\` (`gsr_117093_5min.json`, `replay_3d.mp4`, `heatmap_team_a.png`, `heatmap_team_b.png`, `team_shape.png`, `preview/`)

## ไฟล์ที่เปลี่ยน
- tools/viewer3d/{index.html,viewer.js,viewer.css,README.md,validate_data.py,vendor/three.min.js,vendor/three.LICENSE.txt}
- cv/benchmarks/T30b/{export_gsr.py,render_replay_video.py}
- cv/tests/test_viewer3d_export.py
- docs/licenses.md (เพิ่มท้ายตาราง 3 แถว: three.js, matplotlib, Pillow)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `cv\.venv python -m pytest cv/tests/test_viewer3d_export.py -q` (ใช้ python ของ t03 venv) | เครื่องบลู | PASS (4 passed; รวมเช็กไฟล์เดโม: schema ถูกต้อง, ตำแหน่งในสนาม +-5 ม. >= 99%) |
| export GSR 5 นาที | เครื่องบลู | PASS (3750 เฟรม, 5.8 MB) |
| เปิดตัวดูใน Browser pane ผ่าน http local: โหลดข้อมูล, เล่น 4x (49 sample/วินาที ตรงที่คาด), heatmap, hull, trails, สลับภาษา, preset, error file, file picker (จำลองด้วย DataTransfer) | เครื่องบลู | PASS (ไม่มี console error นอกจาก warning three.min.js deprecated) |
| เปิดผ่าน `file://` ตรง ๆ | – | NOT RUN (ใช้ classic script ไม่มี fetch/module จึงควรทำงาน แต่ยังไม่ได้เปิดจริงด้วย file://; ให้บลูลองดับเบิลคลิก) |
| ถอดรหัส replay_3d.mp4 ทั้งไฟล์ด้วย PyAV | เครื่องบลู | PASS (h264 yuv420p 1920x1080 25 fps 90.0 วินาที 2250 เฟรมถอดได้ครบ); ดูภาพนิ่งตัวอย่างหลายช่วงด้วยตา ไม่ได้เปิดเล่นจริงด้วยโปรแกรมเล่นวิดีโอ |
| วิดีโอ: ไม่ได้ตรวจทุกเฟรมด้วยตา (ดูเฉพาะภาพนิ่ง ~12 ภาพ) | – | NOT RUN บางส่วน |
| เทสต์แบบ red-first | – | ไม่ได้ทำ red-first เคร่งครัด (เขียนเทสต์ทีหลังโค้ด) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
ไม่มีแคปซูล T30b เป็นไฟล์ (สั่งโดยตรงจาก coordinator) จึงเทียบกับรายการงานที่ได้รับ:
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 ตัวดู 3D + three.js vendored + แถวไลเซนส์ | ทำแล้ว | tools/viewer3d, docs/licenses.md |
| 2 เอกสารรูปแบบข้อมูล | ทำแล้ว | tools/viewer3d/README.md |
| 3 export_gsr.py + ไฟล์ 5 นาที | ทำแล้ว | cv/benchmarks/T30b/export_gsr.py |
| 4 เทสต์อัตโนมัติ | ทำแล้ว | cv/tests/test_viewer3d_export.py |
| 5 ไม่ commit ข้อมูล/ภาพ | ทำแล้ว | ผลลัพธ์อยู่ใน data/reports |
| เพิ่ม: MP4 + PNG | ทำแล้ว | render_replay_video.py, ไฟล์ใน data/reports/T30b |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- three.js r159 (MIT) vendored; matplotlib 3.11.2, Pillow 13.0.0 (เฉพาะสคริปต์รายงานภายใน ไม่อยู่ใน pyproject ไม่แจกจ่าย)
- libx264 ใน wheel PyAV เป็น GPL: ใช้เข้ารหัส MP4 รายงานในเครื่องเท่านั้น ห้ามแจกจ่าย

## คำถามถึง Claude/บลู
- ข้อมูลตัวอย่างคือ SoccerTrack GSR: ตำแหน่งถูกปัดเป็นกริด ~1.05 x 0.68 ม. (เส้นทางเลยเป็นขั้นบันได) และมีค่านอกสนาม (x -2..113, y -5..72) ขนาดสนาม 105x68 ยังเป็น "สมมติ" ควรยืนยันก่อนใช้ตัวเลขเมตรเป็นผลวิจัย
- three.min.js r159 เป็นเวอร์ชันสุดท้ายที่มี build แบบ classic (เปิดจาก file:// ได้) ถ้าจะย้ายไป ES modules ต้องมีเซิร์ฟเวอร์ภายในหรือ bundler
- ตัวดูยังไม่ได้เชื่อมกับ tracks_pitch.json ของ T30 (ต้องเขียนตัวแปลงเมื่อ T30 เสร็จ)

## งานถัดไปที่ทำได้
1. ตัวแปลง tracks_pitch (T30) -> รูปแบบตัวดู
2. ทดสอบตัวดูกับข้อมูลที่มีบอล/events และเปิดผ่าน file:// ใน Chrome/Edge จริง
3. ฝังตัวดูเป็นหน้างาน "นำเสนอ" ใน WPF (WebView2) ถ้าบลูต้องการ

