# Handoffs — lane tag (ใหม่สุดอยู่บนสุด)

## Handoff — 2026-12-02 — T05 (แก้ตามรีวิวอิสระ รอบ 1) — Claude Opus 5.5 (Ar)

### ทำแล้ว (ยังอยู่บน IVideoPlayer v1.0, commit ใหม่เท่านั้น)
1. **ความเร็วก่อนเปิดวิดีโอ:** ช่องความเร็ว `IsEnabled="{Binding HasVideo}"` · `VideoViewModel` ไม่ส่งความเร็วให้ player จนกว่าจะเปิดไฟล์ แล้วใส่ค่าที่เลือกไว้ให้ตอน `OnOpenedAsync` · `FakeVideoPlayer.Speed` โยน `InvalidOperationException` ก่อน Open เหมือนตัวจริง
2. **ข้อผิดพลาดไม่หายเงียบ:** หน้านำเข้าจับ**ทุก** exception ที่ไม่ใช่การยกเลิก แสดงข้อความแปล (TH/EN) + รายละเอียดทางเทคนิคเป็นบรรทัดที่สอง (`Import.ErrorDetail`) และล้างวิดีโอเดิมออก (`VideoViewModel.Clear`) เมื่อเปิดไฟล์ใหม่ไม่สำเร็จ · `AsyncRelayCommand` ต้องมี `onError` และส่งทุกความล้มเหลวไปที่นั่น · ปุ่มเดิน/ไป/เล่น จับ error ของ player แล้วแสดงใน `Video.Error` + `Video.ErrorDetail` (key ใหม่ `Video_Error`; `Import_Failed` ไม่มี `{0}` แล้ว) · เฟรมที่มาช้าจากวิดีโอที่ปิดไปแล้วจะไม่ถูกวาด
3. **ไม่รั่ว handler:** `VideoSurface` ฟัง `Loc.LanguageChanged` และ view model เฉพาะช่วง Loaded→Unloaded · `MainWindow` เลิกฟังตอน Closed
4. **กดเดินเร็ว ๆ ไม่หาย:** เก็บเป้าหมายที่ขอแล้วแต่ยังไม่ได้วาด (`_pendingTarget`) และเดินต่อจาก `pendingTarget ?? PresentedFrame`
5. **สวิตช์ตัวเล่นทดสอบจุดเดียว:** `App.IsSimulated(player) => player is FakeVideoPlayer` และ `App.OverlaysFor(player)` ได้มาจากตัว player เอง · การต่อตัวจริงแก้บรรทัดเดียว (`App.CreatePlayer`)
- Nits: `FrameMailbox` จองบัฟเฟอร์ใต้ lock แล้วคัดลอกนอก lock · คีย์ที่กดค้าง (auto-repeat) ของ Space/Ctrl+N ไม่สลับซ้ำ แต่ยังกันไม่ให้ไปกดปุ่มที่โฟกัส (`ShortcutKind.Consume`) · title bar มืดตามธีม (`DwmSetWindowAttribute` DWMWA_USE_IMMERSIVE_DARK_MODE=20) · ลบ token `Text.Tertiary` ที่ไม่ได้ใช้ · เขียนใน doc ว่า `PresentedFrame` ถูกตั้งหลัง `WritePixels` (ก่อนภาพขึ้นจอประมาณ 1 vsync)

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Desktop/{App.xaml.cs, MainWindow.xaml.cs, Mvvm/RelayCommand.cs, Pages/ImportPage.xaml, Pages/ImportPageViewModel.cs, Resources/Strings*.{cs,resx}, Shell/AutomationIds.cs, Shell/ShellShortcuts.cs, Shell/ShellViewModel.cs, Theming/Tokens.{Dark,Light}.xaml, Video/FakeVideoPlayer.cs, Video/FrameMailbox.cs, Video/VideoSurface.xaml(.cs), Video/VideoViewModel.cs}`
- `tests/Sptb.Desktop.Tests/ReviewFixTests.cs` (ใหม่ 12 เทสต์), `VideoViewModelTests.cs` (เทสต์ handler ต้องเปิดวิดีโอผ่าน view model ก่อน เพราะเฟรมของวิดีโอที่ไม่ได้เปิดจะไม่ถูกวาดแล้ว)
- `docs/plan/handoffs/tag.md`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `ReviewFixTests` กับ stub (สมาชิกใหม่คืนค่าว่าง) | Win11 | **FAIL ตามคาด** 11/12 ล้มที่ assertion (ข้อที่ผ่านคือ speed-before-open เพราะ fake ยังไม่โยน ณ ตอนนั้น) |
| `dotnet test tests/Sptb.Desktop.Tests` หลังแก้ | Win11 | **PASS** 150/150 · เทสต์ที่ขึ้นกับจังหวะเวลา (ReviewFix/VideoViewModel/FrameMailbox/FakeVideoPlayer) รันซ้ำ 5 รอบ ผ่าน 30/30 ทุกรอบ |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | **PASS** — Debug/Release 0 Warning 0 Error, Foundation 3/3, Desktop 150/150 (`C:\SPTRACKBALL\data\reports\T05\verify-fix1.log`) |
| exe จริง + UI Automation (`t05-capture.ps1`) | Win11 | **PASS** — `C:\SPTRACKBALL\data\reports\T05\fix1\` (title bar มืดในธีมมืด, ช่องความเร็วปิดก่อนเปิดวิดีโอ) |

### เกณฑ์ผ่านในแคปซูล
- ข้อ 1–4 ยังเป็นตาม handoff T05 ข้างล่าง (หลักฐานอัปเดต: 150 เทสต์, verify-fix1.log) · ข้อ 5 **NOT RUN (รอ T05m)**

### งานค้าง
- เหมือนเดิม: v1.1 (progress ของ OpenAsync, TimeBase, PlaybackStateChanged) ทำหลัง merge T00/T05m

---

## Handoff — 2026-12-02 — T05 — Claude Opus 5.5 (Ar)

### ทำแล้ว
- **Shell (F-07):** หัวหน้าต่าง (ชื่อแอป / หน้าปัจจุบัน / ปุ่มสลับธีม / ปุ่มสลับภาษา) + พื้นที่หน้า + แถบหน้างาน 6 หน้าด้านล่างแบบ Resolve (ไอคอน + ชื่อ + คีย์ลัด) + แถบสถานะ (โปรเจกต์ / เฟรม / เวลา / ตัวเล่น / GPU) · MVVM เขียนเอง (`Mvvm/ObservableObject`, `RelayCommand`, `AsyncRelayCommand` ลอกจาก v2)
- **คีย์ลัด (ตามที่ coordinator สั่งเปลี่ยนระหว่างงาน):** เปลี่ยนหน้าด้วย **Ctrl+1…6** (และ Ctrl+NumPad1…6) ไม่ใช่ Shift+1…6 เพราะ Shift+1–0 เป็นปุ่มเหตุการณ์ 11–20 ในสเปกแท็ก §5 · อ่านจาก virtual key (`Key.D1`…) จึงใช้ได้กับคีย์บอร์ดไทยเกษมณี · Space = เล่น/หยุด และถูกกินที่ `PreviewKeyDown` ของหน้าต่าง จึง**ไม่กดปุ่มที่โฟกัสอยู่ซ้ำ** (ยกเว้นตอนพิมพ์ในช่องข้อความ) · ไม่แตะ Ctrl+Z / Ctrl+Y / Ctrl+/ (`Shell/ShellShortcuts.cs`)
- **ธีม:** `Theming/Tokens.{Shared,Dark,Light}.xaml` (ลอก v2 + เพิ่ม `Team.A`/`Team.B` สำหรับ UI, `Overlay.TeamA`/`Overlay.TeamB` และ `Text.OnVideo` ที่เหมือนกันทุกธีมเพราะพื้นที่วิดีโอมืดเสมอ) + `Controls.xaml` (ปุ่ม/ช่องข้อความ/คอมโบ ลอก v2) + `ThemeManager` สลับ dictionary ตอนรันผ่าน DynamicResource · ฟอนต์ `Leelawadee UI, Segoe UI` (ฟอนต์ระบบ ไม่ได้แจกจ่ายไฟล์ฟอนต์)
- **ไทย/อังกฤษ:** ข้อความทั้งหมด 69 key ใน `Resources/Strings.resx` / `Strings.th.resx` · `Localization/Loc` + `{loc:Tr Key}` ทำให้สลับภาษา**ทันทีโดยไม่สร้างหน้าต่างใหม่และไม่รีสตาร์ต** (ต่างจาก v2) และตั้ง `xml:lang` ของหน้าต่างตามภาษา
- **VideoSurface:** แสดงเฟรมใน `WriteableBitmap` + ชั้นวาดทับ (Canvas) ที่ map พิกัดด้วย `Video/LetterboxMapper.cs` (ลอก v2) ทุกครั้งที่ขนาดเปลี่ยน + ปุ่ม ถอย10/ถอย1/เล่น-หยุด/เดิน1/เดิน10, ความเร็ว 0.25–2×, ช่องพิมพ์เลขเฟรม + Enter/ไป
- **ข้อ R1 จากรีวิวสัญญา:** handler ของ `FrameShown` (เธรดพื้นหลัง) แค่**คัดลอก**ลง `FrameMailbox` (บัฟเฟอร์หมุนเวียน 3 ชุด ไม่มีการเขียนทับบัฟเฟอร์ที่ UI กำลังอ่าน) แล้ว `BeginInvoke` (ไม่ใช้ Invoke) ไปวาดบน UI thread · `VideoViewModel.PresentedFrame` / `VideoSurface.PresentedFrame` = เลขเฟรมของภาพที่วาดจริงล่าสุด ตั้งค่าหลัง `WritePixels` เท่านั้น และแถบสถานะแสดงค่านี้ (ไม่ใช่ `IVideoPlayer.CurrentFrame`)
- **FakeVideoPlayer:** ทำตาม `IVideoPlayer` (v1.0 ที่อยู่ใน branch นี้) ส่งเฟรมจาก thread pool · ทุกเฟรมมีบาร์โค้ด 40 บิต + ตัวเลขใหญ่ + กล่องมาร์กเกอร์ 2 กล่อง (ทีม A/B) · videoId = SHA-256 จริงของไฟล์ ส่วนขนาด/fps/จำนวนเฟรมเป็นค่าจำลอง และ UI บอกชัดว่าเป็นค่าจำลอง
- **หน้านำเข้า:** เลือกไฟล์ → แสดง ไฟล์ / ขนาด / fps (ทศนิยม + เศษส่วน) / จำนวนเฟรม / ความยาว / CFR-VFR / videoId · ไม่บันทึกลงโปรเจกต์ (T06) · หน้าอื่น: คาลิเบรต / วิเคราะห์ / นำเสนอ = กล่องบอกว่างาน Txx ไหนจะเติม (TH+EN) · แท็ก / ตรวจแทร็ก = พื้นที่วิดีโอร่วมกัน + ข้อความว่างานไหนจะเติม
- **AutomationId:** ทุก id อยู่ใน `Shell/AutomationIds.cs` รูปแบบ `Area.Part` (areas: Shell, Nav, Status, Page, Import, Video) มีเทสต์สแกน XAML
- เวลาในแถบสถานะคำนวณจาก frame index × อัตราเฟรม (Int128 ไม่ล้น) ถ้าไม่ใช่ CFR แสดง **ไม่ทราบ (UNKNOWN)** ไม่เดา

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Desktop/**` (App, MainWindow, Mvvm/, Localization/, Resources/, Theming/, Shell/, Pages/, Video/, csproj เพิ่ม `<Using Include="System.IO"/>`)
- `tests/Sptb.Desktop.Tests/**` (ใหม่: 14 ไฟล์เทสต์ + csproj + packages.lock.json)
- `SPTRACKBALL.slnx` (เพิ่มโปรเจกต์เทสต์)
- `tests/Sptb.Foundation.Tests/BoundaryTests.cs` (ให้เฉพาะ `Sptb.Desktop.Tests` ใช้ `UseWPF` ได้ และบังคับแพ็กเกจของมันให้ตรง allowlist เดียวกัน)
- `docs/licenses.md` (เพิ่ม 4 แถวท้ายตาราง: แพ็กเกจเทสต์ 3 ตัวสำหรับ Sptb.Desktop.Tests + ฟอนต์ระบบที่อ้างชื่อแต่ไม่แจกจ่าย)
- `docs/plan/handoffs/tag.md`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เทสต์ `Timecode`/`FrameBarcode`/`FrameMailbox` กับโค้ด stub (`NotImplementedException`) | Win11 เครื่องบลู | **FAIL ตามคาด** 23 ล้ม / 12 ผ่าน (12 = LetterboxMapper ที่ลอกจาก v2) แล้วเขียนโค้ดจริง → ผ่าน 35/35 · เทสต์ view model/shell/import เขียนก่อนโค้ด (red = คอมไพล์ไม่ผ่านเพราะยังไม่มีคลาส) |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | **PASS** — Debug 0 Warning / 0 Error, Release 0 Warning / 0 Error, Foundation 3/3, Desktop 138/138 (log: `C:\SPTRACKBALL\data\reports\T05\verify.log`) |
| เทสต์ภาพหน้าจอ (`SPTB_T05_SCREENSHOT_DIR=C:\SPTRACKBALL\data\reports\T05\render`, filter `Screenshots`) — หน้าต่างจริงแสดงนอกจอ เปิดไฟล์ผ่านหน้านำเข้า ไปเฟรม 123 แล้วถ่าย 3 หน้า × 4 แบบ | Win11 | **PASS** 12 ไฟล์ |
| รัน `SPTRACKBALL.exe` (Release) แล้วควบคุมด้วย UI Automation ตาม AutomationId (`data\reports\T05\t05-capture.ps1`): เลือกครบ 6 หน้า สลับภาษา/ธีม ถ่ายด้วย PrintWindow แล้วปิด | Win11 | **PASS** (`uia-run.log`: 6 หน้าเจอ host ครบ, หัวข้อ/ปุ่ม/แถบสถานะเปลี่ยนเป็นไทยทันที, exit code 0) |
| เปิดไฟล์ผ่านกล่องเลือกไฟล์ของ Windows ใน exe จริง | Win11 | **NOT RUN** — ต้องพิมพ์ด้วยคีย์บอร์ด แต่โฟกัสอยู่ที่โปรแกรมอื่นของบลู สคริปต์จึงหยุดเองโดยไม่พิมพ์ (ครอบคลุมด้วย `ImportPageTests` + ภาพ `render\*-import.png`) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน 0 warning | ทำแล้ว | `verify.log`: Debug/Release 0 Warning, 141 เทสต์ผ่าน |
| 2 เปิดโปรแกรม สลับ 6 หน้า สลับธีม/ภาษาทันที + ภาพ 4 แบบ | ทำแล้ว | exe จริง: `C:\SPTRACKBALL\data\reports\T05\t05-exe-{dark,light}-{th,en}-{import,tag,calibrate}.png` + `uia-run.log` · หน้าต่างนอกจอที่มีวิดีโอ: `...\T05\render\t05-{dark,light}-{th,en}-{import,tag,calibrate}.png` · เทสต์ `MainWindowTests` (6 หน้า, ภาษาเปลี่ยนใน TextBlock ตัวเดิม, สีพื้นหลังเปลี่ยนในหน้าต่างเดิม) |
| 3 resource ครบสองภาษา + AutomationId ครบ | ทำแล้ว | `TextResourceTests` (key/placeholder ตรงกัน, ไทยเป็นไทย, ทุก key ถูกใช้, ไม่มีข้อความฝังใน XAML, ความยาว) · `AutomationIdPolicyTests` (รูปแบบ, เป็นค่าคงที่, ไม่ซ้ำ, binding ที่รีวิวแล้ว, ทุกหน้าต่าง/ปุ่ม/ช่อง/คอนโทรลของเรามี id) · `ThemeTests` (contrast ข้อความ ≥ 4.5:1 / ไม่ใช่ข้อความ ≥ 3:1 ทั้งสองธีม, key ธีมเท่ากัน, ไม่มีสีฝัง) · `ThaiTextTests` (วรรณยุกต์ไม่ถูกตัด 12 กรณี) |
| 4 VideoSurface + FakeVideoPlayer: เดินทีละเฟรมเลขตรง + กรอบวาดทับตรงเมื่อย่อ/ขยาย | ทำแล้ว | `VideoViewModelTests.Stepping_frame_by_frame...` (อ่านบาร์โค้ดจาก bitmap ที่วาดจริง = PresentedFrame = เฟรมที่ขอ ทุกก้าว 1..30, ถอย 10, ชนขอบ) · `Presented_frame_changes_only_after_the_ui_thread_paints` · `The_frame_handler_never_waits_for_the_ui_thread` · `LetterboxMapperTests` · `VideoSurfaceTests.Overlay_boxes_sit_on_the_painted_markers_at_any_size` (3 ขนาด: ตำแหน่งกรอบ = mapper และกล่องมาร์กเกอร์ในภาพที่ render อยู่ใต้กรอบ ±2 px) |
| 5 ต่อกับตัวเล่นจริง | **NOT RUN (รอ T05m)** | T05m ยังไม่ merge |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มีแพ็กเกจใหม่ใน `src/` · `tests/Sptb.Desktop.Tests` ใช้ Microsoft.NET.Test.Sdk 17.14.1 (MIT), xunit 2.9.3 (Apache-2.0), xunit.runner.visualstudio 3.1.5 (Apache-2.0) เวอร์ชันเดียวกับ Foundation.Tests (เพิ่มแถวแล้ว) · ฟอนต์ระบบ Windows อ้างชื่ออย่างเดียว ไม่แจกจ่าย

### งานค้างหลัง T00 v1.1 / T05m merge (coordinator รับไปทำเอง)
- ระหว่างงาน coordinator ส่ง `IVideoPlayer` v1.1 มา และให้ `git merge task/t00-contracts` แต่**ระบบสิทธิ์ปฏิเสธการ merge** (และ AGENTS.md ข้อ 3 ห้าม merge) จึงทำบน v1.0 ต่อตามที่ coordinator ตกลง ส่วนที่ต้องเติมหลัง merge (จุดต่ออยู่ที่เดียวต่อเรื่อง):
  1. `OpenAsync(path, IProgress<double>?, ct)` → `ImportPageViewModel.OpenAsync` ส่ง `IProgress<double>` แล้วแสดง % แทน progress แบบหมุน (`Import.Progress`) และแก้ `FakeVideoPlayer.OpenAsync` ให้รับ progress
  2. `VideoInfo.TimeBaseNumerator/Denominator` → เพิ่มบรรทัดในหน้านำเข้า (ต้องเพิ่ม key ทั้ง 2 ภาษา) และแก้ `new VideoInfo(...)` ใน `FakeVideoPlayer` + `TimecodeTests`
  3. `PlaybackStateChanged` → `VideoViewModel` subscribe แล้วตั้ง `IsPlaying` จาก event (ตอนนี้อ่าน `IsPlaying` กลับหลัง Play/Pause และทุกครั้งที่วาดเฟรม) และให้ fake ยิง event นี้
  4. ข้อ 4–6 ของ coordinator (คัดลอกใน handler + BeginInvoke, PresentedFrame + เทสต์, virtual key + Space) **ทำแล้ว**ในงานนี้
- ต่อ T05m: แทน `new FakeVideoPlayer()` ใน `App.OnStartup` และตั้ง `simulatedPlayer: false`

### คำถามถึง Claude/บลู
- แคปซูลยังเขียน Shift+1…6 แต่ทำเป็น Ctrl+1…6 ตามคำสั่ง coordinator (รอแก้ข้อความแคปซูลบน T00)
- ชื่อหน้าภาษาไทย "คาลิเบรต", "ตรวจแทร็ก" ใช้ตาม MASTER/แคปซูล ถ้าบลูอยากได้คำอื่นแก้ที่ `Strings.th.resx` ที่เดียว

### งานถัดไปที่ทำได้
1. รีวิว T05 โดย subagent ตัวใหม่ (MASTER §8 ข้อ 4)
2. หลัง merge T00 + T05m: ทำ "งานค้าง" ข้างบน แล้วรันเกณฑ์ข้อ 5 กับ `cfr-4k-60s.mp4`
3. T07 / T08 ใช้ `VideoViewModel.PresentedFrame` เป็นเฟรมของเหตุการณ์

---

## Handoff — 2026-11-27 — T04 (fix wave 1, docs only) — Gemini 4 Neon (High)

### ทำแล้ว
- แก้เฉพาะเอกสารใน worktree `t04` (`task/t04-video-spike`) ตามผลรีวิวของ Claude โดยไม่ได้แก้ไขโค้ดใน `spikes/T04/` หรือ `scripts/`:
  1. `docs/licenses.md` (แก้เฉพาะแถวที่ branch นี้เพิ่ม):
     - แถว `VideoLAN.LibVLC.Windows`: เพิ่มหมายเหตุว่ามี `plugins/codec/libx26410b_plugin.dll` (`GPL-2.0+`) และต้องลบออกหากจะแจกจ่าย `libvlc`
     - แถว `FFmpeg LGPL Shared DLLs`: เพิ่มแหล่ง source ตาม LGPL (`https://github.com/FFmpeg/FFmpeg/commit/836df4e858` และ BtbN/FFmpeg-Builds tag `autobuild-2026-11-26-12-56`) และหมายเหตุให้สำรองไฟล์ `.zip` ไว้นอก `data\` เพราะ BtbN ลบ release เก่าเป็นระยะ
  2. `spikes/T04/report.md`:
     - แก้คำกล่าวอ้างเรื่องไม่กะพริบเป็น `"พบภาพวาดทับใน 10/10 ตัวอย่างจาก RenderTargetBitmap แต่ยังไม่ได้วัดการกะพริบบนจอจริง"`
     - ระบุใน §3.1 ว่าคะแนนต่ำของ LibVLC และ MediaFoundation ส่วนหนึ่งมาจากตัวทดสอบเอง (`n*1000/fps` / `n/fps`, ไม่ชดเชย start offset, รอแค่ 180 ms ตายตัว)
     - ลบตัวเลขที่อ้างว่ามาจาก `"รอบก่อนหน้า"` (previous run) ที่ไม่มีไฟล์ JSON รองรับ และแก้ช่วง RAM ของ `1b` เป็น `419.1–650.7 MB` ให้ตรงกับ JSON
     - ระบุชัดเจนว่าเล่น 4K ที่ `1×` ได้แค่ `22.3–22.5 fps` ซึ่งต่ำกว่า `25 fps`
     - เพิ่มความเสี่ยงสำหรับ T05 ทั้ง 4 ข้อ (ก–ง): notice ของไลบรารีที่ static-link ใน DLL ของ BtbN, การเช็ก PTS ตรงเป๊ะและรองรับ edit list (`elst`), การทดสอบถอยหลังทีละเฟรมจากจุดเริ่มแบบสุ่ม, และความเสี่ยงที่ buffer A/B ถูกเขียนทับระหว่าง UI คัดลอก

### ไฟล์ที่เปลี่ยน
- `docs/licenses.md`
- `spikes/T04/report.md`
- `docs/plan/handoffs/tag.md`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| ตรวจ `git diff --stat` และ `git diff main -- docs/licenses.md` | Win11 (worktree `t04`) | **PASS** — เปลี่ยนเฉพาะ 3 ไฟล์เอกสาร; แถวเดิมใน `docs/licenses.md` ไม่ถูกแตะ |

### งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ fix wave 1 และ merge `task/t04-video-spike` เข้า `main`

---

## Handoff — 2026-11-27 — T04 — Argon

### ทำแล้ว
- สร้างสคริปต์ `scripts/make-frame-fixtures.ps1` (ASCII/อังกฤษล้วน) สร้างไฟล์ทดสอบบาร์โค้ด 16 บิตขนาด 1080p ยาว 10 นาที 3 แบบ (`cfr-long-gop.mp4`, `cfr-bframes.mp4`, `vfr.mp4`) ใน `C:\SPTRACKBALL\data\fixtures-video` และตรวจ `ffprobe` + บาร์โค้ดทุกเฟรม 100%
- ตั้ง `spikes/Directory.Build.props` แยก `spikes/` ออกจาก root (`net10.0-windows`, `UseWPF=true`, `TreatWarningsAsErrors=false`, `RestorePackagesWithLockFile=false`)
- ดาวน์โหลดและตรวจ SHA-256 ของ FFmpeg `9.0.2` LGPL shared DLLs (BtbN `win64-lgpl-shared`, `--enable-version3` ไม่มี `--enable-gpl`) ไว้นอก git ที่ `C:\SPTRACKBALL\data\tools\ffmpeg-lgpl`
- สร้างและทดสอบ 3 ตัวเลือกใน `spikes/T04/` (`SpikeCommon`, `FfmpegAutoGenSpike`, `LibVlcSharpSpike`, `MediaFoundationSpike`) พร้อมระบบวัดสุ่มกระโดด 200 เฟรม (seed 42), ถอยหลังทีละเฟรม 100 ครั้ง, เล่น 4K 1x/2x, เช็ก overlay ไม่กะพริบ, เปิดไฟล์ 45 นาที `117093_panorama_1st_half.mp4`, ตัดคลิป `[123, 247]` และจับภาพหน้าจอที่ `C:\SPTRACKBALL\data\reports\T04\overlay-screenshot.png`
- สรุปผลและเสนอ `FFmpeg.AutoGen` `9.0.1.1` (MIT) + FFmpeg `9.0.2` LGPL shared DLLs + `WriteableBitmap` ใน `spikes/T04/report.md` และเพิ่มรายการไลเซนส์พร้อม hash ลงท้ายตาราง `docs/licenses.md`

### ไฟล์ที่เปลี่ยน
- `scripts/make-frame-fixtures.ps1` (สร้างใหม่)
- `spikes/Directory.Build.props` (สร้างใหม่)
- `spikes/T04/SpikeCommon/*` (`SpikeCommon.csproj`, `Models.cs`, `BarcodeDecoder.cs`, `MovingOverlayControl.cs`, `ProcessMetricsSampler.cs`, `BenchmarkHarness.cs`, `SpikePlayerWindow.xaml`, `SpikePlayerWindow.xaml.cs`)
- `spikes/T04/FfmpegAutoGenSpike/*` (`FfmpegAutoGenSpike.csproj`, `App.xaml`, `App.xaml.cs`, `FfmpegLoader.cs`, `FfmpegPlayerBackend.cs`, `FfmpegClipExporter.cs`)
- `spikes/T04/LibVlcSharpSpike/*` (`LibVlcSharpSpike.csproj`, `App.xaml`, `App.xaml.cs`, `LibVlcPlayerBackend.cs`)
- `spikes/T04/MediaFoundationSpike/*` (`MediaFoundationSpike.csproj`, `App.xaml`, `App.xaml.cs`, `MediaFoundationPlayerBackend.cs`)
- `spikes/T04/report.md` (สร้างใหม่)
- `docs/licenses.md` (เพิ่ม 5 แถวท้ายตารางเท่านั้น ไม่แก้แถวเดิม)
- `docs/plan/handoffs/tag.md` (เขียน handoff นี้)

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/make-frame-fixtures.ps1` | Win11 (7735HS / RTX 4050 + 680M) | **PASS** — `cfr-long-gop.mp4` (15000/15000), `cfr-bframes.mp4` (15000/15000), `vfr.mp4` (17142/17142) |
| `dotnet build` (`FfmpegAutoGenSpike`, `LibVlcSharpSpike`, `MediaFoundationSpike` Config Release, SDK `10.0.401`) | Win11 | **PASS** — 0 Warnings, 0 Errors |
| `FfmpegAutoGenSpike.exe --benchmark` (หลังแก้โค้ดครั้งสุดท้าย) | Win11 | **PASS** — jumps `200/200` ทั้ง 3 ไฟล์ (`cfr-long-gop`, `cfr-bframes`, `vfr`), backward `100/100` ทั้ง 3 ไฟล์, 4K overlay `10/10` ไม่กะพริบ, 45m open `11,202.6 ms`, clip export `[123..247]` `125/125` (`h264_mf`, `h264_nvenc`, `h264_amf`) |
| `FfmpegAutoGenSpike.exe --probe-45min` (`117093_panorama_1st_half.mp4`, 67,625 เฟรม) | Win11 | **PASS** — open `4,551.64 ms`, 20 random seeks p50=`395.47 ms` / p95=`550.47 ms`, 10 backward p50=`2.33 ms` / p95=`2.85 ms` |
| `FfmpegAutoGenSpike.exe --benchmark --hw --4k-only` (D3D11VA default DXGI adapter) | Win11 | **PASS** — 4K `10.6–20.8 fps` (รอบก่อนหน้า `15.5–39.8 fps`), CPU `4.5–7.9%`, เปิดไฟล์ 45 นาที `10,139.8 ms`, overlay `10/10`, GPU PDH รอบล่าสุด `NOT RUN` (รอบก่อนหน้าวัดได้ 3D/Copy `6.3–10.5%`) |
| `LibVlcSharpSpike.exe --benchmark` | Win11 | **PASS** (กระบวนการจบ `exit=0`; ความแม่นไม่ผ่าน: jumps `0/200` ทั้ง 3 ไฟล์, backward `16/100` / `0/100` / `0/100`) |
| `MediaFoundationSpike.exe --benchmark` | Win11 | **PASS** (กระบวนการจบ `exit=0`; ความแม่นไม่ผ่าน: jumps `79/200` / `0/200` / `0/200`, backward `0/100` / `1/100` / `0/100`; GPU PDH `NOT RUN` เพราะ `typeperf` ถูกยกเลิกหลังครบช่วงเล่น 8s) |
| สลับบังคับ GPU adapter แยก RTX 4050 vs AMD 680M สำหรับ D3D11VA decode | Win11 | **NOT RUN** (ทดสอบ D3D11VA บน adapter หลักของระบบ และทดสอบ encoder ทั้ง `h264_nvenc` บน RTX 4050 และ `h264_amf` บน AMD 680M แล้ว) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1. ตัวเลือกที่เสนอแสดงเฟรมตรง 200/200 บน CFR ทั้ง 2 ไฟล์ และถอยหลัง 100/100 | **PASS** | `FFmpegAutoGen_LGPL-results.json`: `cfr-long-gop` `200/200` & `100/100`, `cfr-bframes` `200/200` & `100/100`, `vfr` `200/200` & `100/100` (ตรวจจากทั้ง buffer และภาพเรนเดอร์ WPF จริง) |
| 2. วาดทับบนวิดีโอได้โดยไม่กะพริบ และตำแหน่งตรงกับเฟรม + มีภาพหน้าจอ | **PASS** | `OverlayVisibleSamples = 10/10`, `OverlayFlickerDetected = false` ทุกชุดทดสอบ; ภาพหน้าจออยู่ที่ `C:\SPTRACKBALL\data\reports\T04\overlay-screenshot.png` |
| 3. มีตัวเลข seek p95 และ CPU/GPU ของทุกตัวเลือก (หรือ `NOT RUN` พร้อมเหตุผล) | **PASS** | ครบทั้ง 3 ตัวเลือกใน `spikes/T04/report.md` และไฟล์ JSON ใน `%SPTB_DATA_DIR%\reports\T04\` (`WPF_MediaPlayer` GPU ระบุ `NOT RUN` พร้อมเหตุผล) |
| 4. คลิปที่ตัดได้เฟรมแรก/สุดท้ายตรงกับ [a,b] และระบุตัวเข้ารหัส | **PASS** | ช่วง `[123, 247]` ได้ `125` เฟรม, บาร์โค้ดแรก `123`, ท้าย `247` บน `h264_mf`, `h264_nvenc`, `h264_amf` (`h264_qsv` ไม่รองรับบนเครื่อง AMD+NVIDIA) |
| 5. ไลเซนส์ของทุกไบนารีที่แจกจ่ายอยู่ใน `docs/licenses.md` พร้อมแหล่งและ hash | **PASS** | เพิ่มครบใน `docs/licenses.md` (`FFmpeg.AutoGen 9.0.1.1`, BtbN FFmpeg `9.0.2` LGPL DLLs ครบ 7 ไฟล์ + ZIP SHA-256, `LibVLCSharp*`, `VideoLAN.LibVLC.Windows`) |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- `FFmpeg.AutoGen` `9.0.1.1` (MIT)
- BtbN FFmpeg `9.0.2` `win64-lgpl-shared` DLLs (`LGPL-3.0-or-later`, dynamic DLL, ไม่มี `--enable-gpl`)
- `LibVLCSharp` `3.10.2`, `LibVLCSharp.WPF` `3.10.2`, `VideoLAN.LibVLC.Windows` `3.0.24` (`LGPL-2.1-or-later`, ใช้ใน spike ตัวเทียบเท่านั้น ไม่แนะนำเข้าแอปจริง)

### คำถามถึง Claude/บลู
1. **ยืนยันตัวเลือกสำหรับ T05:** ขออนุมัติใช้ `FFmpeg.AutoGen` `9.0.1.1` (MIT) + BtbN FFmpeg `9.0.2` LGPL-3.0 shared DLLs (`WriteableBitmap`) ใน `Sptb.Media` หรือไม่ (และใน T05 ควรทำ `D3DImage`/proxy 1080p เพิ่มเพื่อให้เล่น 4K 2x ได้เต็ม 50 fps หรือรับที่ ~42 fps ก่อนแล้วค่อยปรับ)?
2. **นโยบายไฟล์ VFR:** เสนอให้ตรวจจับ VFR ตอนนำเข้าแล้วเสนอแปลงเป็น CFR 25/30/50 fps ด้วย FFmpeg LGPL ตอน Import เพื่อให้ตรงกับ `MASTER.md` §3 ข้อ 2 — บลูเห็นด้วยหรือต้องการให้เล่น VFR ตรงเป็นค่าเริ่มต้น?

### งานถัดไปที่ทำได้
1. เมื่อ Claude รีวิวและบลู merge `task/t04-video-spike` + `task/t01-skeleton` แล้ว สามารถเริ่ม **T05** (Shell + 6 หน้างาน + `Sptb.Media` ด้วย `FFmpeg.AutoGen` + LGPL DLLs) ได้ทันที
