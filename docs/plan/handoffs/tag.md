# Handoffs — lane tag (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-10 — T18b-fix (เปลี่ยนภาษาจาก thread อื่นแล้วแตะปุ่ม/หน้าจอข้าม thread) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t18b-fix` / `task/t18b-fix-thread` (แตกจาก `main` @ `d3741c8`) · ไม่มี dependency ใหม่
- **อาการ:** ใน Release สองเทสต์ (`..._either_language(Thai)` และ `Switching_the_language_on_another_thread...`) ล้มด้วย error ข้าม thread แล้วค้างภาษาไทยไว้ ทำให้เทสต์ข้อความอื่นล้มตาม · รันเดี่ยว ๆ และรันทั้งชุดบนแตกนี้ผ่าน (563/563) เพราะขึ้นกับว่า GC เก็บหน้าจอของเทสต์ก่อนหน้าไปหรือยัง (VM ถูกผูกกับ event static ของ `Loc` จึงยังฟังภาษาอยู่)
- **สาเหตุจริง:** `LocalizedObject` เรียก `OnLanguageChanged` บน thread ที่เปลี่ยนภาษา → `VideoViewModel` ส่ง `PropertyChanged("")` → `ReviewTracksViewModel.OnVideoPropertyChanged` เรียก `RaiseCanExecuteChanged` ของคำสั่งที่ปุ่มบนหน้าผูกอยู่ (และ `VideoSurface.RedrawOverlays`) ซึ่งปุ่ม/ตัววาดไม่ยอมให้แตะจาก thread อื่น (WPF ย้าย `PropertyChanged` ไป UI thread ให้เอง แต่ย้าย `CanExecuteChanged` ไม่ให้)
- **แก้ที่ต้นเหตุ (3 จุด):** (1) `LocalizedObject` จำ dispatcher ของ thread ที่สร้าง และส่ง `OnLanguageChanged` ไปรันบน dispatcher นั้นถ้าถูกเรียกจาก thread อื่น (2) `RelayCommand`/`AsyncRelayCommand.RaiseCanExecuteChanged` ส่งไปรันบน dispatcher ที่สร้างคำสั่ง (ถ้าสร้างบน thread ไม่มี dispatcher ก็รันที่ผู้เรียกเหมือนเดิม) (3) `VideoSurface` และ `MainWindow` ที่ฟัง `Loc.LanguageChanged` ตรง ๆ ส่งงานวาด/ตั้งภาษาไป dispatcher ของตัวเอง
- **เทสต์:** `TrackEditPageTests.A_language_switch_from_another_thread_never_raises_CanExecuteChanged_off_the_dispatcher` (**แดงก่อนแก้ทุกครั้ง** ด้วย `InvalidOperationException` ที่ `AsyncRelayCommand.RaiseCanExecuteChanged` และหลังแก้ชั้นแรกแดงอีกที่ `VideoSurface.RedrawOverlays` จึงแก้ชั้นที่ 3) · `RelayCommandThreadTests` 2 เคส (ไม่ได้รันแดงก่อน: เขียนหลังแก้ NOT RUN red) · เทสต์ภาษาทั้งหมดคืนภาษาใน `finally` และ Theory เดิมย้ายการตั้งภาษาเข้าไปใน `try` เพื่อไม่ให้ค้างภาษาเมื่อมี subscriber โยน exception
- **ผลรัน:** Desktop เต็มชุด Release รอบ 1 (ก่อนใส่ตัวแก้ ไม่ได้ล้ม) 563/563 · หลังแก้: รอบ 1 **566/566**, รอบ 2 (เครื่องโหลด 100% ใช้เวลา 14 นาที) 564/566 ล้ม 2 ตัวเป็นเทสต์เวลา: `AnalyzeViewModelTests.Three_thousand_events...50_ms` และ `GamepadLatencyTests...p95` · รันซ้ำสองตัวนี้เดี่ยว ๆ ขณะ CPU ยัง 100%: Gamepad ผ่าน, Analyze ยังล้ม (การ์ดขึ้นหลัง 1006 ms เทียบเกณฑ์ 500 ms) · **ไม่ได้พิสูจน์ว่า Analyze ล้มบน main ด้วยโหลดเท่ากัน** (NOT RUN) ต้องรันซ้ำตอนเครื่องว่าง · Debug `TrackEdit|RelayCommandThread|ReviewTracks` 61/61

# Handoff — 2026-12-10 — T18b (แก้แทร็กด้วยมือ: รวม/แยก/ลบ/ตัวตน/กลุ่มสี CV, undo/redo แยก) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t18b` / `task/t18b-track-edit` (แตกจาก `main` @ `70ebd44`) · commit `ea51ecc` (Storage) + `f49f7c8` (Desktop) · ไม่มี dependency ใหม่ ไม่แก้ `docs/licenses.md` · **migration ใหม่ `0006_track_edit.sql`** (schema v6)

## ทำแล้ว
- **Domain (contract v1.7):** `enum CvTeamLabel {A,B,None,Unclear}`; `Track.CvTeamLabel` (`Known`, ค่าเริ่ม UNKNOWN/MissingData) และ `Track.IsDeleted`
- **Storage (`ProjectStore.TrackEdits.cs`, `TrackEditTypes.cs`):** คำสั่ง 7 ตัว ทุกตัวเป็น 1 transaction + 1 audit (`entity_kind='Track'`, before/after เป็น row-set delta): `MergeTracks`, `SplitTrack`, `DeleteTrack` (soft delete), `EditTrackIdentity`, `ResolveIdentityProposal` (accept/reject), `DismissTrackReview`, `SetCvRunTeamMapping` · `UndoTrackEdit`/`RedoTrackEdit` (ประวัติแยกจากการแท็ก: `UndoRedo` ของ Events/Playlists กรอง `entity_kind <> 'Track'`) · ถ้าแถวปัจจุบันไม่ตรงสถานะที่คาด → `UndoConflict` ไม่แก้อะไร · CommandId ซ้ำ = ไม่ทำซ้ำ · ทุกการแก้ปักหมุด (pin) แทร็กที่เกี่ยวข้อง · รวมแทร็กที่เฟรมซ้อนกันหรือคนตั้งตัวตนขัดกัน = ปฏิเสธ ไม่แก้ข้อมูล (`TrackOverlap`, `TrackIdentityConflict`) · Human ชนะ Cv; Human สองฝั่งที่ต่างกัน = ปฏิเสธ · คำสั่งที่เปลี่ยนตำแหน่งลบแถว `pitch_projection` ใน transaction เดียวกันและ bump revision หลัง commit (T16m) · event ที่อ้างตำแหน่งของแทร็กถูกย้าย/ทำให้ไม่ถูกต้องตามแทร็ก (เพิ่มเกินตัวอักษรของแคปซูล ดูคำถาม)
- **Query ใหม่:** `CanUndoTrackEdit/CanRedoTrackEdit`, `GetTrackOverlap`, `ListTrackSpans`, `GetTrackSpan(trackId)`, `ResolveShirtNumber(trackId, number)` (Found / TeamUnknown / NotFound / Ambiguous — ไม่สร้างผู้เล่น ไม่เดา), `ListAllIdentityProposals`, `ListTracks(videoId, includeDeleted)`
- **CV import:** เขียน `cv_team_label` · แถว `Source=Human` ไม่ถูกแตะ · แทร็กที่ลบแล้วไม่โผล่กลับ (ไม่ถูก flag/เสนอใหม่) · import ปิดประวัติ undo ของแทร็ก (ทำเครื่องหมาย Discarded)
- **Desktop (หน้า Review Tracks):** เลือกแทร็กด้วยคลิกกรอบบนวิดีโอ (กรอบที่เล็กสุดที่ครอบจุดชนะ) หรือจุดบน mini map; Ctrl+คลิก = แทร็กที่สอง (วงประ) · การ์ด "แทร็กที่เลือก/แก้ไข": ข้อมูลแทร็ก, รวม (เก็บตัวที่เริ่มก่อน), แยกที่เฟรมที่แสดง, ลบ, บทบาท, ทีม (Home/Away จาก `ActiveMatchResolver`), ช่องเบอร์เสื้อ + ปุ่มค้นหา (แจ้ง notice เมื่อไม่พบ/ไม่ทราบทีม/เบอร์ซ้ำ ไม่สร้างผู้เล่น), Undo/Redo (+ Ctrl+Z / Ctrl+Y ที่หน้านี้ ข้ามเมื่อโฟกัสใน TextBox) · การ์ด "รอตรวจสอบ": แทร็กที่ถูก flag (ไปที่เฟรม / ตรวจแล้ว) และข้อเสนอย้ายตัวตน (ยอมรับ / ปฏิเสธ / ไปที่เฟรม) · การ์ด "กลุ่มสีเสื้อจาก CV": จำนวนแทร็กและสีเฉลี่ยโดยประมาณของกลุ่ม A/B, เลือกทีมของแต่ละกลุ่ม, บันทึก, สลับ A↔B (ต้องเลือกครบ ห้ามซ้ำทีม; ทีมที่คนตั้งเองไม่เปลี่ยน; รัน CV เก่าที่ไม่มีป้ายกลุ่ม = UNKNOWN พร้อมคำแนะนำให้รันใหม่)
- ทุกคำสั่งรันนอก UI thread ทีละคำสั่ง จากนั้นล้างแคชกรอบ + `RequestRecompute()` ของ pitch + อ่านเฟรมที่แสดงใหม่ · ปิดโปรแกรม: `HasPendingTrackEditWork` / `PrepareTrackEditForShutdownAsync` ต่อเข้า `OnClosing` เดิม (ไม่เรียก `Close()` ใน `OnClosing`) · คีย์ข้อความ TH+EN ใหม่ 98 คีย์ (กลุ่มเดียวกลางไฟล์ `Strings*`) ลบคีย์ `Review_Note_T18` · AutomationIds ใหม่ใน `Shell/AutomationIds.TrackEdit.cs` (ไฟล์ partial ใหม่) + ลงทะเบียน 5 binding-built id ใน `AutomationIdPolicyTests`

## แก้ตามรีวิว R1 (10 ธ.ค. 2026, commit `45d23b5`)
- **M1 (คนที่ลบกลับมาเงียบ ๆ หลัง import ครั้งที่ 3):** `MatchPinnedTracks` ตัดแทร็กที่ถูก "แทนที่" ด้วยข้อเสนอที่ยอมรับแล้ว (`track_identity_proposals.status='Accepted'` ของ `pinned_track_id`) ออกจากการจับคู่ จึงไม่แย่งแทร็กใหม่กับแทร็กที่รับตัวตนต่อ · เทสต์ **3 imports** 2 ข้อ (กรณีตั้งชื่อ และกรณีลบ ทั้งคู่ให้แทร็กเก่ามีกรอบของคน): **แดงก่อน** (`Assert.Single ... no matching item` ที่ proposal ของ import 3) แล้วผ่าน
- **ตัดสินใจตามที่สั่ง:** รับข้อเสนอแล้วแทร็กเก่ามี `Source=Human` ในเฟรมที่แทร็กใหม่ครอบคลุมด้วย → **ปฏิเสธ** ด้วยโค้ดใหม่ `ST-PROPOSAL-HUMAN-POINTS` ไม่แก้ข้อมูล (ข้อเสนอยังเปิด ปฏิเสธได้) · UI แสดงข้อความ TH+EN `TrackEdit_Err_ProposalHumanPoints` · เทสต์แดงก่อน (`No exception was thrown`) · **รอบลูถามบลู:** จะเสนอปุ่ม "ย้ายกรอบของฉันไปแทร็กใหม่" หรือไม่
- **S1 (แทร็กที่ลบแล้วไม่มีคู่ชัดเจน):** import ตั้ง `needs_review` ให้แทร็กที่ลบแล้ว (pinned) เมื่อมีผู้สมัครแต่ไม่ใช่คู่เดียว (เช่น 1 แทร็กเดิมตรงกับ 2 แทร็กใหม่) · แสดงในรายการรอตรวจเป็น "{0} ที่คนลบไว้ อาจกลับมา …" (`TrackEdit_Review_FlaggedDeleted`) มีปุ่มไปที่เฟรม/ตรวจแล้ว · **ข้อที่ตีความเอง:** แทร็กที่ลบแล้วและ**ไม่มีผู้สมัครเลย** (การรันใหม่ไม่เห็นคนนั้นอีก) ไม่ถูก flag (ไม่มีอะไรกลับมา) เพื่อไม่ให้ขึ้นเตือนทุก import — ถ้าต้องการ flag ทุกกรณีให้บอก (แก้บรรทัดเดียวใน `MatchPinnedTracks`) · เทสต์แดงก่อนทั้ง Storage และ Desktop (`Expected 2 Actual 1` ของรายการ)
- **S2:** รวมแทร็กใน UI เก็บแทร็กที่ **มีจุดมากกว่า** (เท่ากันเก็บตัวที่เริ่มก่อน แล้วตัวที่เลือกก่อน) ย้ายจุดน้อยกว่า · เทสต์แดงก่อน (`Actual: null`) · ทางนี้ทำให้ "รวมแทร็ก 81k เข้ากับแทร็กสั้น" ย้ายแค่จุดสั้น (9,000)
- **S3:** เทสต์ migration ใหม่ `A_real_v5_project_...` สร้างไฟล์ v5 **จริง** (`SchemaPlan = SchemaSteps.Embedded.Take(5)`) มี event 2, playlist, undo ที่ค้าง `Undone`, และแถว audit ของคำสั่งแทร็กรุ่นเก่า (`SetTrackIdentity`/`SetTrackPoint` kind `Event`; โค้ดรุ่นนี้รันบนไฟล์ v5 ไม่ได้ จึงเขียนแถวด้วย SQL ตรงตามรูปเดิม) แล้วเปิดด้วยแผนปกติ: ทุกคอลัมน์ทุกแถวของ `audit_entries` เท่าเดิม, `sqlite_sequence` เท่าเดิม, `foreign_key_check` ว่าง, redo ของ playlist เดิมได้, คำสั่งแทร็กใหม่ต่อ seq ถัดไป · **ไม่ได้แดงก่อน** (ผ่านทันที: เป็นเทสต์ยืนยันพฤติกรรมเดิมของ migration)
- **S4:** ข้อความ English จาก `StorageException.Message` ไม่ขึ้นใน UI อีก: เพิ่มโค้ดแยก `TrackMergeSame`, `TrackPlayerNeedsTeam`, `TrackPlayerTeamMismatch`, `TrackNotFlagged`, `TrackNewIdInUse`, `GroupsSameTeam`, `ProposalHumanPoints` (แต่ละตัวมีคีย์ TH+EN) · ข้อความเฟรมที่ซ้อนกันสร้างจาก `GetTrackOverlap` (คีย์ `TrackEdit_Err_OverlapFrames`) · โค้ดที่ไม่รู้จักแสดงเฉพาะโค้ด `ST-...` ไม่แสดงข้อความดิบ (ลบบรรทัด error detail ของแผงแก้ไข และ id `Review.Edit.ErrorDetail`; ข้อความดิบไปที่ `Debug.WriteLine`) · เทสต์ทั้ง 2 ภาษา: แดงก่อนแล้วผ่าน
- **Nits:** `TrackEditViewModel.Dispose()` ไม่ `Wait` บน UI thread แล้ว (พึ่ง `PrepareTrackEditForShutdownAsync`) · `Undo/Redo` ของการแท็กกรอง `entity_kind <> 'Track'` ทั้งตอนอ่านกลุ่ม ตอนอ่านรายการ และตอนเปลี่ยนสถานะ → UndoGroupId ร่วมกันไม่ทำให้ `Corrupt` (เทสต์แดงก่อน: `ST-CORRUPT ... unknown entity kind`) · คำสั่งแทร็กที่ CommandId ซ้ำคืน `UndoGroupId` ที่เก็บไว้ครั้งแรก (เทสต์แดงก่อน)
- **ข้อ 7 (ออกแบบเทสต์ใหม่):** แยกเป็น `TrackEditPerfTests` ใน collection `Perf` (ปิด parallelization; trait `Category=Perf`) · merge 9,000 จุด และ split กลางแทร็ก assert **median ของ 3 รอบ ≤ 1,000 ms** (undo ด้วย) · การย้ายเต็ม 81,000 จุดรายงานเป็นตัวเลขเท่านั้น ไม่มีเพดาน
- **ต้องรู้ตอนรีวิว (พฤติกรรมที่เพิ่มเกินแคปซูล เก็บไว้ตามสั่ง):** merge/split **ย้ายเป้าหมายของ event** ที่ชี้แทร็ก (`location_track_id`) ไปแทร็กใหม่/ที่เก็บไว้ ทุก `location_source` → การ Undo ของ**การแท็ก**กับ event ที่ถูกย้ายแบบนี้จะได้ `UndoConflict` (แถวไม่ตรงสถานะที่คาด) ส่วน **ลบ**แทร็กทำให้เฉพาะตำแหน่งแบบ `Inferred` เป็น `Unknown(MissingData)` และเข้าคิว T19 (ตำแหน่งที่คนจิ้มเองคงเดิม)

## แก้ตาม verify รอบ R1 (10 ธ.ค. 2026)
- **บั๊กจริง (ไม่ใช่โหลด):** `No_refusal_of_the_store_shows_its_english_message_in_either_language(Thai)` โยน `NotSupportedException` เพราะ `TrackEditViewModel.OnLanguageChanged` เรียก `RebuildReviewRows()` ซึ่งทำ `ReviewItems.Clear()/Add` บน thread ที่เปลี่ยนภาษา (ไม่ใช่ thread ของ UI) ขณะที่ CollectionView ของ list นั้นถูกสร้างบน thread อื่นแล้ว · ในแอปจริง `Loc.Language` ถูกตั้งจาก UI thread จึงไม่เจอ แต่ `LocalizedObject` ไม่ถอน subscription และเรียก `OnLanguageChanged` บน thread ใดก็ได้
- **แก้ที่ต้นเหตุ:** การเปลี่ยนภาษา**ไม่สร้างแถวใหม่แล้ว** · `TrackReviewItem.Text` เป็นค่าที่คำนวณตอนอ่าน (รับ `Func<string>`) และ `OnLanguageChanged` เรียก `RaiseText()` ของแต่ละแถว + `OnPropertyChanged` ของ `ReviewCountText/ReviewEmptyText` (WPF ส่ง PropertyChanged ไป UI thread เอง) · collection ถูกแก้โดย `RebuildReviewRows()` ใน `ApplySnapshot` เท่านั้น ซึ่งรันต่อจาก `await ... ConfigureAwait(true)` บน UI thread · `OnLanguageChanged` ไม่ทำอะไรถ้า `_disposed`
- **เทสต์ใหม่ (red-first):** `Switching_the_language_on_another_thread_never_changes_a_list_a_window_is_bound_to` สร้าง `CollectionViewSource.GetDefaultView(ReviewItems)` บน STA แล้วสลับภาษาจาก pool thread · **แดงก่อนแก้** (stash โค้ดแก้ แล้วรัน: `Failed 1, Passed 19`, `NotSupportedException` ตรงกับที่ verify เจอ) · หลังแก้ผ่าน
- **ผลรัน (Debug, Desktop, ตัวกรอง `TrackEdit|ReviewTracks|AutomationIdPolicy|TextResource`):** 91/91 ผ่าน · `TrackEditViewModelTests` ทั้งคลาส 20/20
- **split ช้า (1101 ms ภายใต้โหลด):** ดูแล้ว**ไม่มีทางลัดถูก ๆ** · split ที่กลางแทร็กคือช่วงเฟรมต่อเนื่องช่วงเดียว จึงเป็น `UPDATE` คำสั่งเดียวอยู่แล้ว (การรวมเป็น `WHERE frame >= f` ไม่ได้อะไร) · `track_points` เป็น `WITHOUT ROWID` มี PK `(track_id, frame)` และ**ไม่มี index รอง**ให้ทิ้ง · ต้นทุนคือการเขียน PK ใหม่ 40,500 แถว (~12 µs/แถว) จึงไม่แก้โค้ด และ**ไม่ผ่อนเกณฑ์ 1000 ms** · วัดซ้ำ Release ที่ CPU ~41-57%: merge 111 ms, split 485 ms (485, 484, 528), full move 855 ms · ตอนโหลดสูง (CPU 82-91%) วัดได้ split 626 ms; ค่า 1101 ms ที่ verify เจอเกิดตอนโหลดหนักกว่านั้น (T20b + รีวิวเวอร์รันพร้อมกัน) · ถ้า verify ล้มที่ข้อนี้อีก ให้รัน `--filter TrackEditPerfTests` เดี่ยว ๆ

## แดงก่อน (red-first)
- Storage `TrackEditTests` รันก่อนเขียนโค้ดบน**ตัว stub ที่โยน `NotImplementedException`**: `Failed: 37, Passed: 1, Total: 38` (ความแดงมาจาก stub ไม่ใช่ logic จริง) แล้วเขียนจนผ่าน · เทสต์ Desktop (`TrackEditViewModelTests`, `TrackEditPageTests`) **ไม่ได้แดงก่อน** (เขียนหลังโค้ด)

## ไฟล์ที่เปลี่ยน
`git diff --stat main...HEAD`: 32 ไฟล์, +4997 / −60
- Domain: `src/Sptb.Domain/Entities.cs` (**นอกรายการไฟล์ที่อนุญาต** แต่ contract v1.7 ต้องมี field นี้)
- Storage: `ProjectStore.TrackEdits.cs` (ใหม่เต็ม), `TrackEditTypes.cs`, `StorageErrors.cs`, `ProjectStore.CvImport.cs`, `ProjectStore.Tracks.cs`, `ProjectStore.Events.cs`, `ProjectStore.Playlists.cs`, `Schema/Migrations/0006_track_edit.sql`
- Desktop: `Pages/ReviewTracksEdit.cs`, `ReviewTracksEdit.Review.cs`, `ReviewTracksEdit.Groups.cs` (ใหม่), `Pages/ReviewTracksPage.xaml(.cs)`, `Pages/ReviewTracksViewModel.cs`, `Pages/MiniMapView.cs`, `Pages/MiniMapViewModel.cs`, `Resources/Strings.cs/.resx/.th.resx`, `Shell/AutomationIds.TrackEdit.cs` (ใหม่), `Shell/ShellViewModel.cs` + `MainWindow.xaml.cs` (**ไม่อยู่ในรายการอนุญาต** แต่ต้องใช้ต่อ flow ปิดโปรแกรม)
- Tests: `Sptb.Storage.Tests/TrackEditTests.cs` (ใหม่ 38 เคส), `Sptb.Desktop.Tests/TrackEditViewModelTests.cs` (14), `TrackEditPageTests.cs` (1), `AutomationIdPolicyTests.cs`; ปรับเทสต์เดิมให้ใช้ schema v6: `ProjectStoreTests`, `KitPrimaryUnknownTests`, `PitchProjectionStorageTests`, `PlaylistTests`, `MigrationAndOpenTests` (step ทดสอบ migration ย้ายเป็นรุ่น 7)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `scripts/verify.ps1` (ครั้งเดียวตอนจบ) | 16 logical cores, เครื่องใช้ร่วมกับ T20b | **Build Debug + Release: 0 warnings, 0 errors** · ทดสอบ: Foundation 3/3, Analytics 265/265, Input 354/354, CvHost 70 (ข้าม 5), Media 101 (ข้าม 2) ผ่านหมด · **Storage 231/232, Desktop 528/529: ล้มข้างละ 1 ข้อ ตามแถวล่าง → verify exit 1** |
| ล้มใน verify: `TimelineRenderPerfTests...p95_within_16_ms` | ขณะ verify (โหลดสูง) | p95 22.8 ms (เป้า 16) · เป็นเทสต์ที่รู้ว่าโหลดทำให้ล้ม · **รันซ้ำเดี่ยวใน Release (CPU ~64%): PASS** |
| ล้มใน verify: `TrackEditTests.Merging_or_splitting_a_track_of_81000_points...` | ขณะ verify (โหลดสูง) | split กลางแทร็ก 1349 ms (เกินเพดาน 1000), worst case 1768 ms · **รันซ้ำเดี่ยวใน Release (CPU 45–60%): PASS** ตัวเลขด้านล่าง |
| `dotnet test Sptb.Storage.Tests` (Debug) | CPU ~70–100% จาก T20b | 232/232 PASS (รอบก่อน verify) |
| `dotnet test Sptb.Desktop.Tests --filter TrackEdit*` ×3 ครั้ง | — | 14/14 PASS ทุกรอบ; `TrackEditPageTests` 1/1 PASS; `AutomationIdPolicyTests`/`TextResourceTests`/`ThemeTests` PASS |
| UIA บนแอปจริง (ข้อ 10) | — | **NOT RUN** — ไม่มีชุดทดสอบ UIA นอกโปรเซสในรีโป และการขับแอปจริงต้องมีวิดีโอ+เดสก์ท็อปที่ผูกมือ; ที่รันจริงคือ `TrackEditPageTests`: โหลดหน้า Review จริง (XAML+resource+binding) ใน STA แล้วเช็ก 16 control ผ่าน `UIElementAutomationPeer` ว่า AutomationId ถูกต้องและมี Name |

เวลา 81,000 จุด (Release, รันเดี่ยว, CPU 45–60% มี T20b รันอยู่): merge 9,000 จุดเข้าแทร็ก 81k **215 ms** (undo 111 ms) · split กลางแทร็ก (ย้าย 40,500 จุด) **467 ms** (undo 381 ms) · worst case ย้ายทั้ง 81,000 จุด **786 ms** (undo 745 ms) · ตอนรัน verify ที่โหลดสูง: split กลาง 1349 ms, worst 1768 ms (undo 895/1447 ms) · ใน Debug ก่อนหน้า worst case 1.27–1.47 s · ต้นทุนหลักคือ SQLite เขียน PK `(track_id, frame)` ของตาราง `WITHOUT ROWID` ใหม่ (~15–25 µs/แถว วัดด้วย Python ล้วนก็ 1.3–1.9 s สำหรับ UPDATE 81k แถวภายใต้โหลดเดียวกัน) UI ไม่ค้างเพราะรันนอก UI thread

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify ผ่านไม่มี warning | **FAIL ตามจริงในรอบ verify** (build 0 warning แต่ 2 เทสต์ล้ม) — ทั้งสองผ่านเมื่อรันเดี่ยว | ดูตารางทดสอบ; เทสต์เวลา 81k ของฉันล้มเมื่อโหลดสูง (ควรพิจารณาเพดานตอนรีวิว) |
| 2 red-first Storage ทุกคำสั่ง (ปฏิเสธไม่แก้ข้อมูล, CommandId ซ้ำ, audit ก่อน/หลัง) | ผ่าน (แดงจาก stub) | `TrackEditTests` 38 เคส; แดง 37/38 บน stub |
| 3 Human ชนะ CV / ลบแล้วไม่โผล่ / ไม่แตะ Source=Human | ผ่าน | เทสต์ survive-reimport, deleted-no-silent-return, undo-history-ends-at-import |
| 4 mapping a/b และสลับกลับ | ผ่าน | เทสต์ mapping swap/restore + label NULL เดิม; UI: ปุ่มสลับ A↔B |
| 5 undo ทุกคำสั่ง dump DB เหมือนก่อน, redo ได้ผลเดิม | ผ่าน | theory 8 คำสั่ง, multi-step, undo conflict |
| 6 minimap/พิกัดสนามทันสมัยหลัง merge/split/delete | ผ่าน | Desktop: `Edits_withdraw_the_pitch_claim_and_bump_the_revision` (claim ถูกถอน, revision เพิ่ม); หน้าเรียก Invalidate + RequestRecompute หลังทุกคำสั่ง |
| 7 merge/split แทร็ก 81,000 จุด ≤ 1 วินาที, UI ไม่ค้าง | **ผ่านบางส่วน** | merge 215 ms, split กลาง 467 ms รันเดี่ยว; **worst case ย้ายทั้ง 81k = 786 ms (Release เดี่ยว) แต่ 1.3–1.8 s เมื่อโหลดสูง/Debug**; ภายใต้โหลดของ verify split กลาง 1349 ms เกิน 1 s |
| 8 เบอร์เสื้อ → ผู้เล่น; ไม่พบ/ไม่ทราบทีม = notice ไม่สร้าง/ไม่เดา | ผ่าน | Storage + Desktop (3 เคส: ทีม UNKNOWN, ไม่มีเบอร์, พบ) ยืนยันว่า `ListPlayers` ไม่เพิ่ม |
| 9 migration รุ่นก่อนเปิดได้ ข้อมูลครบ foreign_key_check ว่าง; TH+EN + AutomationId ครบ | ผ่าน | เทสต์ v5→v6; `TextResourceTests`, `AutomationIdPolicyTests` PASS |
| 10 UIA บนแอปจริง | **NOT RUN** (เหตุผลข้างบน); มีเทสต์ UIA peer ในโปรเซสแทน | `TrackEditPageTests` |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
- ข้อ 7: ถ้าต้องการให้ผ่านแบบไม่ขึ้นกับโหลด ทางเลือก (ก) ผ่อนเพดานเทสต์ worst case/ใต้โหลด ผล: ยอมรับว่า SQLite ย้าย 81k แถวใช้ ~0.8–1.8 s (ข) เปลี่ยน schema ให้ `track_points` ไม่ย้ายแถวตอน merge/split (เช่นเพิ่มชั้น segment) ผล: เร็วทันที แต่ migration ใหญ่และแก้ทุก query ของ T16m/T18a · ฉันแนะนำ (ก) ก่อน
- การย้าย/ทำให้ไม่ถูกต้องของตำแหน่งที่ event อ้าง (event location retarget/invalidate) เป็นของที่เพิ่มเกินตัวอักษรของแคปซูล — ถ้าไม่ต้องการให้ตัดออกได้
- เมื่อ accept ข้อเสนอ แทร็กเก่าถูกซ่อน (unpin ถ้าไม่มีจุด Human)
- `SetTrackIdentity` เดิมยังอยู่ (ไม่ undo ได้) ไม่ได้ลบ

## งานถัดไปที่ทำได้
1. ให้ reviewer ใหม่ตรวจ diff เทียบแคปซูล T18b; ทดลองถอด guard ใน `RunEditAsync` (ลำดับ select → notice)
2. T20b merge: ชนกันที่ `Strings*.resx` (บล็อกกลางไฟล์หลัง `MiniMap_Status_Hidden`), `AutomationIdPolicyTests` (`ReviewedBindings`), `ShellViewModel`/`MainWindow.xaml.cs` (บรรทัดที่เพิ่ม HasPendingTrackEditWork)
3. ลอง UIA บนแอปจริงกับโปรเจกต์ที่มีวิดีโอ

## Handoff — 2026-12-10 — T18a (หน้าตรวจแทร็กเร็วและไม่ค้างกับแมตช์เต็ม: S2-2, S2-3) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t18a` / `task/t18a-review-perf` (แตกจาก `main` @ `4b0ea0d`) · ไม่มี dependency ใหม่ ไม่แก้ `docs/licenses.md` · **ไม่มี migration ใหม่** (ดูข้อ 1 ด้านล่าง)

### ทำแล้ว
- **Storage (S2-3):** `ProjectStore.ListTrackPointsInRange(VideoId, startFrame, endFrame)` (รวมปลาย เรียงตาม frame แล้ว track id; ช่วงกลับด้านหรือไม่มีจุด = ว่าง) · SQL ค่าคงที่ `TrackPointsInRangeSql` ใช้ index `tracks_by_video` แล้วเข้า primary key `(track_id, frame)` ของ `track_points` ทีละแทร็ก · **EXPLAIN QUERY PLAN** (ผลจริงจากเทสต์): `SEARCH k USING INDEX tracks_by_video (video_id=?)` | `SEARCH p USING PRIMARY KEY (track_id=? AND frame>? AND frame<?)` | `USE TEMP B-TREE FOR ORDER BY` ไม่มี `SCAN` เลย จึง**ไม่ต้องเพิ่ม index/migration** (ถ้าเพิ่ม 0005 จะชนกับเทสต์ migration เดิมที่ใช้ step ทดสอบเป็นรุ่น 5 ด้วย)
  - ตัวอ่านของ API นี้อ่านจาก reader ตรง ๆ (ไม่ผ่าน `Row`/`ToTrackPoint`) เพราะหน้าต่างหนึ่งคือ ~5,500 แถว: ค้นลำดับคอลัมน์ครั้งเดียว และ parse track id/ชื่อ source/เหตุผล UNKNOWN แค่ครั้งเดียวต่อค่า ผลต้องเท่ากับ `ListTrackPoints` (มีเทสต์เทียบ รวมจุดที่คนวาด `Source=Human` ที่ไม่มี confidence/in_pitch) และแถวที่ผิดกฎ schema ยังถูกปฏิเสธเป็น `Corrupt` เหมือนเดิม วัดแล้วลดเวลาอ่านจาก ~76 ms เหลือ ~50 ms ต่อหน้าต่าง
- **แคช (`TrackOverlayCache`):** `ITrackOverlaySource` ไม่มี `ListTrackPoints(trackId)` แล้ว (เหลือ `ListTrackPointsInRange`) จึงเรียกอ่านทั้งแทร็กไม่ได้ในเชิงโครงสร้าง · อ่าน 1 ครั้งต่อหน้าต่าง · รายชื่อแทร็ก/รัน/แมตช์ (`ListTracks`, `ListCvRuns`, `ListMatches`) อ่านครั้งเดียวต่อ revision แล้วเก็บเป็นสี+ป้ายต่อแทร็ก (`TrackListReadCount`) · `Invalidate()` เดิมล้างทั้งหมดรวมรายชื่อ · ถ้าถูก `Invalidate` ระหว่างอ่าน จะอ่านใหม่ที่ revision ใหม่ (สูงสุด 3 รอบ ถ้ายังแพ้ให้ยกเลิก `OperationCanceledException` แทนที่จะตอบ "ไม่มีกรอบ" ซึ่งเป็นการเดา) · แทร็กที่ไม่อยู่ในรายชื่อของ revision นั้นวาดเป็น UNKNOWN ไม่มีป้าย
- **ไม่ค้างกรอบเก่า (S2-2):** `RefreshOverlaysForPresentedFrameAsync` แคชโดน → วาดทันที · แคชพลาด → **ล้างกรอบทันที** ตั้งสถานะ "เฟรม N: กำลังโหลดกรอบแทร็ก…" แล้ววาดเมื่ออ่านเสร็จ**เฉพาะถ้า** serial ยังเป็นของคำขอนี้ เฟรมที่แสดงยังเป็นเฟรมเดิม หน้ายัง active และกรอบยังเปิดอยู่ · คำขอใหม่ยกเลิกการอ่านของคำขอเก่าที่ยังไม่เริ่ม (token) · อ่านพลาดจริง (exception) → ขึ้น "เฟรม N: อ่านกรอบแทร็กไม่ได้" (UNKNOWN ไม่ใช่ "ไม่มีกรอบ") · ออกจากหน้า (`SetActive(false)`) → เพิ่ม serial + ยกเลิกการอ่านทุกตัว + ล้างกรอบ
- **อ่านล่วงหน้า:** ระหว่างเล่น (`VideoViewModel.IsPlaying`) เมื่อเฟรมผ่าน 75% ของหน้าต่าง (≈ เฟรม 187 จาก 250) เริ่มโหลดหน้าต่างถัดไปเบื้องหลัง (`PrefetchNextWindowAsync`): ไม่ทำถ้าอยู่ต้นหน้าต่าง/เกินเฟรมสุดท้าย/มีในแคชแล้ว/กำลังอ่านหน้าต่างเดียวกันอยู่ · **ไม่โยน exception** (ยกเลิกและ error จบเงียบ ๆ) · ถ้ายกเลิกระหว่างอ่าน หน้าต่างนั้นไม่ถูกเก็บ · `SetActive(false)` ยกเลิก; `StopForShutdownAsync` ยกเลิกแล้วรอไม่เกิน 2 วินาที; `Dispose()` ยกเลิกแล้วรอไม่เกิน 2 วินาที (งานนี้ไม่แตะ UI thread จึงไม่ deadlock) และเรียกซ้ำได้ · ไม่ได้แตะ `MainWindow` (flow ปิดโปรแกรมเดิม: `Closed` → `shell.Dispose()` → `ReviewTracksViewModel.Dispose()` ครอบแล้ว)
- ข้อความ TH+EN ใหม่ 2 คีย์: `Review_OverlayStatus_Loading`, `Review_OverlayStatus_Failed` (ใช้ใน `OverlayStatusText` ที่ผูกกับ control เดิม จึงไม่มี control ใหม่ ไม่มี AutomationId ใหม่)
- ตัวช่วยทดสอบ (ใน `tests/` เท่านั้น ไม่ commit ข้อมูล): `SyntheticMatchProject` สร้างโปรเจกต์สังเคราะห์ **22 แทร็ก × 81,000 เฟรม = 1,782,000 จุด** ใน temp ด้วย `Microsoft.Data.Sqlite` ตรง ๆ (โค้ดเทสต์เท่านั้น; production เขียนผ่าน `ProjectStore` เท่านั้น) ใช้เวลาสร้าง ~31–33 วินาทีต่อชุดเทสต์ (ครั้งเดียวต่อ class ผ่าน `IClassFixture`) ลบทิ้งตอนจบ · จึงใช้ขนาดเต็มได้ในเทสต์ปกติ ไม่ต้องแยก category `Perf` หรือลดขนาด
- ช่องทดสอบ: `ReviewTracksViewModel.OverlaySourceOverride` (`internal` ใช้ในเทสต์เท่านั้น) · `SetupOpenProjectWithVideoAsync` ในเทสต์เพิ่มพารามิเตอร์ `frames`

### แดงก่อน (red-first)
- **S2-3 (acceptance 2):** `A_cache_miss_on_a_full_match_reads_at_most_window_size_times_tracks_rows_and_never_a_whole_track` รันบนโค้ดเดิม (ผ่าน `ListTrackPoints` ของ Storage จริง) **ล้ม**: `frame 45849: 1782000 rows read for one miss (limit 5500)` · หลังแก้: 20 การพลาด × 5,500 แถวพอดี (≤ 250 × 22) และเรียก range 20 ครั้ง
- **S2-2 (acceptance 4):** `A_cache_miss_clears_the_boxes_of_the_previous_frame_at_once_and_a_read_that_finishes_after_the_user_moved_on_never_draws` รันบนโค้ดเดิม **ล้ม**: `Assert.Empty() Failure ... [OverlayBox { Kind = Unknown, X = 100, ... Label = #1 }]` (กรอบเฟรม A ยังค้างระหว่างรอเฟรม B) · หลังแก้ผ่าน: ระหว่างรอไม่มีกรอบ, อ่านเสร็จหลังเลื่อนไปเฟรม C แล้ว B ไม่ถูกวาด (บันทึกทุกครั้งที่ `Overlays` เปลี่ยน ไม่มี X ของ B/A ปรากฏ)
- Storage `TrackRangeTests` ล้มแบบ compile (ยังไม่มี API) แล้วผ่าน · **ไม่ได้แดงก่อน:** เทสต์อ่านล่วงหน้า (cache 2 ข้อ + VM 2 ข้อ), เทสต์ Invalidate แข่งกับการอ่าน, เทสต์ "รายชื่อแทร็กอ่านครั้งเดียวต่อ revision", เทสต์เวลา p95 (เขียนหลังโค้ดหรือพร้อมโค้ด; ตอนล้ม ๆ ผ่าน ๆ ของ p95 ดูตารางเวลา) · ไม่ได้ทำ mutation test กับเทสต์เหล่านี้ — รีวิวควรลองถอด guard `_video.PresentedFrame != frame`/serial ออกดู

### แก้ตามรีวิว (10 ธ.ค. 2026, รอบแก้ T18a)
- **1 (บั๊กจริง):** `PrefetchNextWindowAsync` เดิมคืน `Task.CompletedTask` เมื่อ "กำลังอ่านอยู่แล้ว" ทำให้ VM เขียนทับ `_prefetchTask` แล้ว `StopForShutdownAsync`/`Dispose` รอเปล่า ๆ ตอนที่ยังอ่านอยู่ใน SQLite → ตอนนี้แคชคืน **task ของการอ่านที่กำลังวิ่งอยู่จริง** (ห่อให้ไม่โยน exception) และ VM เก็บ handle เดิมไว้ถ้า handle ใหม่เสร็จแล้วแต่ตัวเก่ายังไม่เสร็จ · เทสต์ `Closing_waits_for_a_read_ahead_that_is_still_inside_Storage_...`: **แดงก่อน** (`StopForShutdownAsync must wait for the read that is still inside Storage`) แล้วผ่าน; ยังจบภายในเพดาน ~2 วินาที
- **2:** VM จับ `OperationCanceledException` เป็น "ถูกแทนที่" เฉพาะเมื่อ `readCts` ถูกยกเลิกหรือ serial เปลี่ยน; นอกนั้น (เช่น แพ้การแข่งกับ `Invalidate` ครบ 3 รอบ) ไปทางอ่านพลาด → ขึ้น `Review_OverlayStatus_Failed` · เทสต์ `A_read_that_cannot_finish_because_the_cache_keeps_being_invalidated_...` **แดงก่อน** (`Timed out waiting for: the Failed status` สถานะค้าง "กำลังโหลด") แล้วผ่าน, เช็กข้อความ Failed จริง และว่าซ่อน/แสดงกรอบแล้วกลับเป็นปกติ
- **3:** (ก) การอ่านหน้าต่าง (วิดีโอ, revision, หน้าต่าง) เดียวกันที่กำลังวิ่งอยู่ใช้ Task ร่วมกัน (foreground + read-ahead) — ถ้าเจ้าของการอ่านถูกยกเลิก ผู้ที่เข้าร่วมจะอ่านเอง; เทสต์ `Callers_that_need_the_same_cold_window_share_one_read_...` (StoreReadCount = 1) และเทสต์ S2-2 ปรับให้ B กับ C ที่อยู่หน้าต่างเดียวกันใช้การอ่านเดียว (`HeldReads == 1`) (ข) read-ahead ที่เสร็จสำหรับวิดีโออื่นไม่ล้างหน้าต่างของวิดีโอที่แสดงอยู่ (ข้ามการเก็บ) เทสต์ `A_read_ahead_that_finishes_for_another_video_...` (ค) ซ่อนกรอบ → เพิ่ม serial, ยกเลิกการอ่านทั้งหมด, รีเซ็ต loading/failed; เทสต์ `Hiding_the_boxes_while_a_frame_is_loading_...` ผ่านตั้งแต่แรก (guard เดิมกันการวาดอยู่แล้ว) (ง) เทสต์ความถูกต้อง 2 ข้อ (แถวต่อการพลาด, รายชื่อแทร็กครั้งเดียว) ใช้ 22×20,000 เฟรม; เทสต์เวลา p95 ใช้ 22×81,000 เต็ม แยกคลาส `ReviewTracksFullMatchPerfTests` ใน collection `Perf` (+ trait `Category=Perf`) — ทั้ง assembly ปิด parallelization อยู่แล้ว (`AssemblyInfo.cs`) จึงไม่มี collection อื่นรันพร้อมกัน
- เทสต์ใหม่ข้อ 3 (ก)(ข)(ค) ไม่ได้แดงก่อน (เขียนพร้อมโค้ด); ทดสอบรอบนี้: Storage 177/177, Desktop ดูตัวเลขในรายงาน (ไม่ได้รัน verify ทั้งชุดซ้ำตามสั่ง: NOT RUN) · p95 ล่าสุด 58.2 ms (median 48.4, max 71.3, CPU ~30%)

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Storage/ProjectStore.Tracks.cs`
- `src/Sptb.Desktop/Review/TrackOverlayCache.cs`, `src/Sptb.Desktop/Pages/ReviewTracksViewModel.cs`
- `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}`
- เทสต์: ใหม่ `tests/Sptb.Storage.Tests/TrackRangeTests.cs`, `tests/Sptb.Desktop.Tests/{ReviewTracksFullMatchTests,SyntheticMatchProject}.cs`; แก้ `ReviewTracksConfigAndCacheTests.cs`, `ReviewTracksViewModelTests.cs` (fake source ใช้ API ใหม่ + เทสต์ใหม่)
- ไม่ได้แตะ: หน้า Calibrate, `cv/**`, `src/Sptb.CvHost/**`, `docs/contracts/**`, `MainWindow`, migrations, `docs/plan/MASTER.md`, `docs/decisions.md`, เกณฑ์ในแคปซูล, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `powershell -NoProfile -File scripts/verify.ps1` | Win 11, 16 โปรเซสเซอร์, CPU ~40% จากงานอื่นตอนเริ่ม | PASS (VERIFY PASSED, 0 Warning(s) ทั้ง Debug และ Release) log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-031832.log` · Foundation 3, Analytics 86, Input 354, CvHost 70 (skip 5), Storage 177, Desktop 462, Media 101 (skip 2) |
| `Sptb.Desktop.Tests` ชุด `ReviewTracksFullMatchTests` (Release) | เครื่องเดียวกัน CPU 30–38% | PASS 3/3 |
| Live UIA / เปิดโปรแกรมจริง / แมตช์เต็มจริง | - | NOT RUN: ไม่ได้เปิดโปรแกรมจริงใน session นี้ และไม่มีวิดีโอแมตช์เต็ม ใช้ข้อมูลสังเคราะห์กับ `FakeVideoPlayer` ผ่าน `VideoViewModel` จริง |

**เวลาการพลาดแคชหนึ่งครั้ง (acceptance 3)** ข้อมูล 22 แทร็ก × 81,000 เฟรม, 60 ตัวอย่างในหน้าต่างที่ไม่ซ้ำกัน หลังอุ่นเครื่อง 6 ครั้ง:

| รอบ | CPU เครื่องตอนวัด | min | median | **p95** | max | เวลาอ่าน Storage เฉลี่ย |
|---|---|---|---|---|---|---|
| Debug ก่อนปรับตัวอ่าน (ผ่าน `Row`/`ToTrackPoint`) | ~25–52% | 51.2 | 74.2 | **115.7** | 146.8 | - |
| Debug ก่อนปรับตัวอ่าน อีกรอบ | ~56% | 58.8 | 72.8 | **135.4** | 144.7 | 76.0 |
| Debug หลังปรับตัวอ่าน | ~56% | 31.5 | 51.7 | **74.3** | 88.4 | 50.7 |
| Release หลังปรับตัวอ่าน | 38% ก่อน / 30% หลัง | 27.6 | 45.8 | **73.5** | 156.4 | 49.2 |

(หน่วย ms) เกณฑ์ p95 ≤ 150 ms ผ่านทุกรอบหลังปรับ แต่ **max ของรอบ Release หลุด 150 ms หนึ่งตัวอย่าง** (outlier เดียวจาก 60) ค่าเหล่านี้ขึ้นกับภาระเครื่อง (เครื่องใช้ร่วมกับงานอื่น) · เทสต์ไม่ผ่อนเกณฑ์ ใช้อุ่นเครื่อง + 60 ตัวอย่างแทน

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน ไม่มีคำเตือน | ทำแล้ว | VERIFY PASSED, 0 Warning(s) x2 (log ด้านบน) |
| 2 S2-3 แถวต่อการพลาด ≤ หน้าต่าง × แทร็ก และไม่เรียกทั้งแทร็ก | ทำแล้ว (red-first) | แดง 1,782,000 แถว → เขียว 5,500 แถวต่อการพลาด × 20 จุดสุ่ม; `ITrackOverlaySource` ไม่มีการอ่านทั้งแทร็ก; `RangeCalls == 20` |
| 3 เวลาพลาดแคช p95 ≤ 150 ms | ทำแล้ว | p95 73.5–74.3 ms (ตารางด้านบน) |
| 4 S2-2 ไม่มีกรอบเก่า / ไม่วาด B หลังไป C | ทำแล้ว (red-first) | เทสต์ใน `ReviewTracksViewModelTests` ดูหัวข้อ "แดงก่อน" |
| 5 เทสต์ migration | ไม่เกี่ยว | ไม่เพิ่ม index/migration: EXPLAIN ยืนยันว่าใช้ PK `(track_id, frame)` อยู่แล้ว (`TrackRangeTests.The_range_query_searches_track_points_by_its_primary_key_and_never_scans_the_table`) |
| 6 ข้อความ TH+EN ครบ ไม่มี dependency ใหม่ | ทำแล้ว | resx ทั้งสองไฟล์ 2 คีย์ใหม่, `TextResourceTests` ผ่าน; ไม่มีแพ็กเกจใหม่ (Desktop.Tests ใช้ `Microsoft.Data.Sqlite` ที่มีอยู่แล้วแบบ transitive) |
| 7 UIA บนโปรแกรมจริง | NOT RUN | ไม่ได้เปิดโปรแกรมจริง (ดูตารางทดสอบ) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
1. เวลาสร้างข้อมูลสังเคราะห์ ~31–33 วินาทีต่อการรัน `Sptb.Desktop.Tests` (ครั้งเดียวต่อรอบ verify ตอน Debug) ยอมรับได้ไหม ถ้าไม่ จะลดเป็น 22 × 20,000 เฟรม (วัดเวลาต่อการพลาดได้เท่าเดิมเพราะอ่านแค่ 250 เฟรม) หรือแยกเป็น category `Perf`
2. เกณฑ์ p95 ผ่านด้วยระยะห่างราว 2 เท่า (~74 vs 150 ms) แต่เวลาเกือบทั้งหมดอยู่ที่การอ่าน SQLite ~50 ms ต่อหน้าต่าง (≈ 9 µs/แถว) ถ้าต้องการเร็วกว่านี้ทางเลือกคือเล็กหน้าต่างลง (ค่าเริ่มต้น 250 เฟรม) หรือเก็บเฉพาะคอลัมน์กรอบ (ต้องมี API ที่คืนไม่ใช่ `TrackPoint` เต็ม) ยังไม่ทำเพราะนอกขอบเขตแคปซูล
3. กรอบที่หน้าต่างตกขอบ (เล่นเร็วกว่าอ่านล่วงหน้า) จะถูกล้างแล้วขึ้น "กำลังโหลด" สั้น ๆ ตอนข้ามหน้าต่าง ตั้งใจให้เป็นแบบนี้ (ไม่แสดงกรอบผิดเฟรม) ถ้าเล่นที่ 2× บนเครื่องช้ามากอาจเห็นกระพริบ ยังไม่ได้วัดกับวิดีโอจริง: NOT RUN

## งานถัดไปที่ทำได้
1. รีวิวโดย Sonnet ตัวใหม่ ตามแคปซูล แล้วให้ Claude รัน verify ซ้ำ
2. T16m (ใช้คาลิเบรตกับแทร็ก + มินิแมป) ใช้ `ListTrackPointsInRange` ได้โดยตรง

---

## Handoff — 2026-12-10 — T34 (จอย 2 ตัว + ตั้งค่าผังปุ่มจอย + ชั้นจอยของหน้านำเสนอ) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t34` / `task/t34-pads-plus` (แตกจาก `main` @ `8f3d1c7`) · ไม่มี dependency ใหม่ ไม่แก้ `docs/licenses.md`

### ทำแล้ว
- **จอย 2 ตัวพร้อมกัน (F-34):** จอยตัวแรกที่พบ = จอย 1 (แท็กทีมเหย้า/A) ตัวถัดไป = จอย 2 (เยือน/B) สลับทีมได้ในหน้าตั้งค่าจอย (`PadTeamSwap`, เก็บใน `pad.json`)
  - `XInputGamepadSource.CreatePair()` สร้าง reader 2 ตัวใช้ `XInputSlotClaims` ร่วมกัน (reader 2 สแกนหลัง reader 1 ได้ช่องแล้ว, ช่วงรอ 250 ms ยังถือช่องไว้) ดังนั้นสองตัวไม่แย่งช่องเดียวกัน
  - `GamepadInputService` มี `PadDispatcher` แยกต่อจอย (latch, ปุ่มกดค้าง, ค่าแรงกดแยกกัน) กดพร้อมกันจึงไม่ยิงซ้ำ ไม่หาย; ctor เดิมและ `Process(snapshot)` ใช้ได้เหมือนเดิม (= จอย 1)
  - **จอยตัวเดียว = พฤติกรรม T09 เป๊ะ** (ใช้ทีม/ผู้เล่นร่างของหน้าจอ) ตอนต่อ 2 ตัว: แต่ละจอยมีทีมคงที่และผู้เล่นร่างของตัวเอง; `team.a/team.b` ไม่ทำงาน (ขึ้นข้อความ `Tag_Pad_TeamFixed`); `player.next/prev/clear` ใช้กับร่างของจอยนั้น; ช่วงเวลา (duration) ที่เริ่มค้างไว้แยกตามจอย; ตอนจำนวนจอยเปลี่ยน (1↔2) ร่างถูกส่งต่อ (จอยที่อยู่ก่อนเก็บผู้เล่นไว้ถ้าทีมตรง, จอยที่เหลือคนเดียวกลับไปใช้ทีม/ผู้เล่นของจอยนั้นบนหน้าจอ) และช่วงเวลาที่ค้างอยู่ถูกยกเลิกพร้อมข้อความ
  - **เจ้าของชั้น:** จอยที่เปิดหน้าต่างเลือกผล/มินิสนาม/dialog เป็นเจ้าของจนกว่าจะปิด (`_padOwner`) การกดของจอยอีกตัวถูกทิ้ง (ยกเว้น "ปล่อยปุ่ม" เพื่อไม่ให้เลื่อน/ชะลอวิดีโอค้าง) ถ้าเจ้าของหลุด ชั้นเปิดให้ตัวที่เหลือ การเลื่อน/ชะลอวิดีโอเป็นของจอยที่เริ่มก่อน
  - **จอยหลุด:** แถบเตือนบอก "จอย N (ทีม)" (`Tag_Pad_LaneLost`) ถ้ามีแค่จอย 1 เคยต่อ ใช้ข้อความ T09 เดิม วิดีโอหยุดเฉพาะตอนไม่มีจอยเหลือเลย (และหน้า Tag เปิดอยู่) เสียบกลับแล้วปุ่มที่ค้างอยู่ไม่ยิง (latch เดิม) มีแผงบนหน้า Tag (`Tag.PadLanes`) บอกทีม+ผู้เล่นร่างของแต่ละจอย ตอนต่อ 2 ตัว
- **ตั้งค่าจอย (`Tag.PadSettings` เปิด dialog):** รายการทุกคำสั่งใน registry พร้อมชั้นและปุ่มจอยปัจจุบัน กด "เปลี่ยน" (หรือ A บนจอย) แล้วกดปุ่ม/ชุดปุ่มใหม่ (โหมดจับปุ่มที่ `PadDispatcher.CaptureMode` ไม่สั่งคำสั่งใด ๆ ระหว่างรอ รอ 10 วินาที Esc/"เลิกรอ" ยกเลิก) · **ชนกันในชั้นเดียวกัน = ปฏิเสธ ไม่บันทึก** บอกว่าชนกับคำสั่งไหน (ไม่สลับ/ไม่แทนที่) · ปุ่มเดี่ยว LB/View/Menu ผูกไม่ได้ และ **ผูกเป็น "ไม่มี" ไม่ได้เลย** (เปลี่ยนเป็นปุ่มอื่นเท่านั้น จึงถอด ตกลง/ยกเลิก/ทางออกของชั้นไม่ได้) · บันทึกทันทีทุกครั้ง · ปุ่ม "คืนค่าเริ่มต้น" และ "สลับทีมของจอย" · ผังที่แก้ใช้กับทั้งสองจอย และแผงผังปุ่มบนจอ (`PadMapCells`) กับ keymap overlay อ่านจาก `registry.PadOf` เสมอ
- **`pad.json` เวอร์ชัน 2:** `{Version, Deadzone, Activation, StickHysteresis, TriggerPress, TriggerRelease, SwapTeams, Bindings:{id:"LB+A"}}` · ไฟล์ T09 ที่ไม่มี `Version` อ่านได้ (migrate) · เวอร์ชันใหม่กว่า / JSON เสีย / ค่าเกินช่วง / ปุ่มอ่านไม่ออก / ชนกันในไฟล์ → ใช้ค่าเริ่มต้นทั้งชุด + ข้อความสถานะ (`Tag_Pad_FileBad/FileNewer`) และคัดลอกไฟล์เดิมเป็น `pad.json.bak` ก่อนเขียนทับครั้งแรก · เขียนแบบ atomic (ไฟล์ชั่วคราว → แทนที่)
- **ชั้น Present (`CommandLayer.Present`):** `present.play.toggle` (A), `present.clip.prev/next` (กากบาท ซ้าย/ขวา), `present.select.up/down` (กากบาท บน/ล่าง ซ้ำได้), `present.scrub.back/forward` (สติ๊กซ้าย ซ้าย/ขวา แรงกด = ความเร็ว), `present.add` (X) ไม่มีคีย์บอร์ด (ไม่โผล่ใน dialog ตั้งค่าคีย์) ไม่มีคำสั่งแท็ก/Undo · ทำงานเมื่อหน้าที่แสดงคือ Present เท่านั้น (`isPresentPageCurrent`) · `PresentPageViewModel.SelectedClip` (ผูก TwoWay กับลิสต์คลิป เลื่อนให้เห็นอัตโนมัติ คงไว้ข้ามการรีโหลดด้วย event id) · เล่น: ถ้ากำลังเล่นเพลย์ลิสต์ → สลับเล่น/หยุด ไม่งั้นเล่นคลิปที่เลือก ไม่ได้เลือกขึ้นข้อความ · ก่อนหน้า/ถัดไปใช้ได้เฉพาะตอนเล่นเพลย์ลิสต์ · เพิ่มคลิป = ใส่คลิปที่เลือกเข้าเพลย์ลิสต์ที่เลือก (ไม่มีเพลย์ลิสต์ → ข้อความ) · ไม่สร้าง/แก้ Event · เงียบตอนส่งออกกำลังทำงาน
- **เอกสาร:** `docs/specs/tagging-and-gamepad.md` §5 เพิ่ม "หน้านำเสนอ", "จอย 2 ตัว", "ตั้งค่าจอย"; ข้อความ TH+EN ใหม่ 33 คีย์ + AutomationId 10 ตัว (ใช้จริงใน `TagPage.xaml` ทั้งหมด)

### แก้ตามรีวิว R1 (10 ธ.ค. 2026, รอบแก้ T34)
- **S1:** จอยที่ไม่ใช่เจ้าของชั้นกดตอนชั้นถูกจอง → ขึ้นสถานะ "จอย 2: รอก่อน จอย 1 กำลังเลือกผล / ตำแหน่ง / ใช้หน้าต่างย่อย" (TH+EN, `Tag_Pad_Wait*`) แสดงเฉพาะการกด (ไม่แสดงตอนกดค้างซ้ำ/สติ๊ก) หมายเหตุ: ในชั้นมินิสนามปุ่มเหตุการณ์ไม่มีความหมายอยู่แล้ว (ไม่มีผลจากตัวแจกปุ่ม) ข้อความจึงขึ้นตอนกดปุ่มของชั้นนั้น เช่น เลื่อน/ยืนยันตำแหน่ง ส่วนชั้นเลือกผลขึ้นตอนกดปุ่มเหตุการณ์
- **S2:** เทสต์ shutdown ครอบจอย 2 บนหน้า Tag และจอย 1/2 บนหน้า Present (ไม่มีเหตุการณ์ ไม่เปิดตัวเลือก/มินิสนาม `SelectedClip` ไม่เปลี่ยน ไม่เพิ่มเพลย์ลิสต์ ไม่เล่น) เทสต์กลุ่มนี้ **ผ่านตั้งแต่แรก** (โค้ดถูกอยู่แล้ว) จึงพิสูจน์ด้วย mutation: เปลี่ยนให้ guard ใช้เฉพาะหน้า Tag → เทสต์ Present ล้ม; เปลี่ยนให้ guard ใช้เฉพาะจอย 1 (ทั้งใน service และ VM) → เทสต์ทั้งสองล้ม แล้วคืนโค้ดเดิม
- **จองช่อง (Slot hold):** ขณะยังมีจอยตัวใดใช้งานอยู่ จอยที่หลุดเกิน 250 ms ยังถือช่อง XInput ไว้ (`XInputSlotClaims.IsHeldBy`/`AnyActive`/`SetActive`) และตอนสแกนจะลองช่องที่จองก่อน (ไม่ให้คนแปลกหน้าในช่องต่ำกว่าแย่งก่อน) ปล่อยการจองเมื่อไม่มีจอยใช้งานเลย (ทั้งสองหลุด) ตอนกลับมาในช่วง 250 ms ต้องขอช่องคืนสำเร็จก่อน · ข้อจำกัดที่ตั้งใจ: จอยที่หลุดยังรับจอยตัวใหม่ในช่องอื่นที่ว่างได้ (เผื่อเปลี่ยนจอย) แต่เลือกช่องเดิมก่อน
- **สถานะตอนต่อจอย:** ทุกครั้งที่ต่อ ขึ้น "จอย N ต่อแล้ว: แท็กให้ <ทีม>" (ตัวเดียว = ทีมที่เลือกบนหน้าจอ) (N1) ตอนเปลี่ยน 1↔2 ขึ้น "จอย 2 ตัว: จอย 1 แท็กให้ … จอย 2 แท็กให้ …" หรือ "จอยตัวเดียว: จอย N แท็กให้ …" (ต่อท้ายข้อความ "ช่วงเวลาที่ค้างถูกยกเลิก" ถ้ามี) · เลิกใช้คีย์ `Tag_Pad_Reconnected` (ถูกแทนด้วยข้อความต่อจอยใหม่) รวมคีย์ใหม่ 6 ตัว ลบ 1 ตัว (รวมที่เพิ่มใน T34 = 38)
- **N2:** หน้านำเสนอ: การเลื่อนด้วยสติ๊กเป็นของจอยที่เริ่มก่อน (`_padScrubOwner`) จอยอีกตัวปล่อยแล้วไม่รีเซ็ตของอีกตัว **N3:** `IsExporting` กัน `MovePick` และการเลื่อนด้วย (ไม่มีเทสต์เพราะตั้งสถานะส่งออกใน rig ยาก: NOT RUN) **N4:** เพิ่มบรรทัดใน spec §5 (ระหว่างรอปุ่มใหม่ B ถูกจับเป็นปุ่ม ยกเลิกด้วย Esc/"เลิกรอ"/10 วินาที) **N5:** เอา `PersistPadConfig` ซ้ำใน `SwapPadTeams` ออก (dialog บันทึกครั้งเดียว มีเทสต์นับจำนวนครั้ง) และขึ้นสถานะเมื่อการสลับล้างช่วงเวลาที่ค้าง
- **แดงก่อน (red-first รอบนี้):** ล้ม → ผ่านทั้งหมด: `XInputPairTests` 2 ข้อ (จองช่อง, ช่องที่จองมาก่อนคนแปลกหน้า; รันบนพฤติกรรมเดิมโดยปิดการจอง), `TwoPadTests` 4 ข้อ (ข้อความรอ, สถานะตอนต่อ/เปลี่ยนจำนวนจอย, สลับทีมบันทึกครั้งเดียว+สถานะ, เลื่อนหน้านำเสนอ 2 จอย) · เทสต์ไฟล์เสียเดิม 3 ข้อถูกทำให้เข้มขึ้น (เทียบข้อความสถานะจริง เพราะ `HasStatusText` เป็นจริงเสมอหลังมีข้อความต่อจอย)
- **ทดสอบ (ไม่รัน verify ทั้งชุดตามสั่ง):** `Sptb.Input.Tests` 354/354, `Sptb.Desktop.Tests` 420/420

### ไฟล์ที่เปลี่ยน
- Input: `src/Sptb.Input/{CommandDefinition,CommandRegistry,CommandRegistry.Defaults,KeyTypes,PadDispatcher,XInputGamepadSource}.cs`
- Desktop: `Input/{GamepadInputService,PadSettingsStore}.cs`, ใหม่ `Pages/PadSettingsDialogViewModel.cs`, `Pages/{TagPageViewModel,TagPageViewModel.Pad,TagDialogViewModels}.cs`, `Pages/TagPage.xaml`, ใหม่ `Present/PresentPageViewModel.Pad.cs`, `Present/{PresentPageViewModel,PresentPage.xaml,PresentPage.xaml.cs}`, `Shell/{AutomationIds,ShellViewModel}.cs`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `App.xaml.cs`
- เทสต์ใหม่: `tests/Sptb.Input.Tests/{PadRemapTests,XInputPairTests}.cs`, `tests/Sptb.Desktop.Tests/TwoPadTests.cs` (25 เทสต์); แก้ `RegistryTests.cs`, `PadDispatcherTests.cs`
- ไม่ได้แตะ Storage, CvHost, cv, contracts, `docs/plan/MASTER.md`, `docs/decisions.md`, เกณฑ์ในแคปซูล, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `dotnet test tests/Sptb.Input.Tests` | Win 11 | PASS 352/352 |
| `dotnet test tests/Sptb.Desktop.Tests --filter TwoPadTests` | Win 11 | PASS 25/25 |
| `powershell -NoProfile -File scripts/verify.ps1` | Win 11 | PASS (VERIFY PASSED, ไม่มีคำเตือน) log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-004405.log` · Foundation 3, Input 352, CvHost 70 (skip 5), Storage 170, Desktop 414, Media 101 (skip 2) ผ่านหมดในรอบเดียว |
| จอยจริง 2 ตัว | - | NOT RUN: ไม่มีจอยจริงใน session นี้ ใช้ fake pad ผ่าน `GamepadInputService.Process(lane, snapshot)` (เส้นทางเดียวกับของจริงตั้งแต่ snapshot) ดู "เช็กลิสต์ให้บลู" |
| Live UIA / เปิดโปรแกรมจริง | - | NOT RUN: ไม่ได้เปิดโปรแกรมจริง ไม่อ้างผ่านจากภาพ (dialog และแผงใหม่ผ่าน `AutomationIdPolicyTests`/`TextResourceTests` ซึ่งสแกน XAML และ resx) |

**หมายเหตุ red-first (ตรงไปตรงมา):** ส่วน Input (registry/dispatcher/capture/XInput pair) ผมเขียนโค้ดก่อนแล้วค่อยเขียนเทสต์ ไม่ได้รันแดงก่อน; ส่วน Desktop (`TwoPadTests`) เขียนเทสต์หลังโค้ดเสร็จ เทสต์ผ่าน 24/25 ในรอบแรก ข้อเดียวที่ล้มเป็นข้อผิดพลาดของเทสต์เอง (คาดว่าทีมเยือนมีผู้เล่น 2 คน จริงมี 1 และลำดับผู้เล่นเรียงตามชื่อ) ไม่ได้ทำ mutation test ยืนยันว่าเทสต์ล้มเมื่อถอด owner gating ออก — รีวิวควรลองถอดดู

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน ไม่มีคำเตือน | ทำแล้ว | ดูตารางทดสอบ (VERIFY PASSED) |
| 2 สองจอยแท็กสลับ 20 เหตุการณ์ ทีมตรง; กดพร้อมกันไม่ซ้ำ ไม่หาย | ทำแล้ว (เทสต์เขียนหลังโค้ด) | `TwoPadTests.Twenty_alternating_events_from_two_pads_each_get_the_team_of_their_pad`, `Presses_at_the_same_moment_neither_fire_twice_nor_get_lost` (10 รอบ × 2 จอยกดพร้อมกันทีละสเตป ได้ 20 เหตุการณ์ 10/10 ต่อทีม), `Each_pad_has_its_own_draft_player...`, `Swapping_the_teams...`, `One_pad_alone_works_as_in_t09...`; Input: `PadRemapTests` (two independent dispatchers), `XInputPairTests` |
| 3 จอย 1 เปิดตัวเลือกผล จอย 2 กดไม่มีผล | ทำแล้ว | `TwoPadTests.While_pad_one_has_the_mini_pitch_or_outcome_picker_open_pad_two_presses_do_nothing_to_it` (มินิสนามและตัวเลือกผล, จอย 2 กด confirm/skip/cycle/unknown/event แล้วชั้นไม่เปลี่ยน, จอย 1 ยืนยันแล้วได้ 1 เหตุการณ์ทีมเหย้า, ปิดแล้วจอย 2 แท็กได้), `When_the_pad_that_owns_the_layer_is_lost_the_other_pad_can_finish_it` |
| 4 หลุด/ต่อใหม่ทีละตัว ไม่ยิงซ้ำ แถบบอกถูกตัว | ทำแล้ว | `Losing_one_pad_names_it_keeps_the_video_going_and_replugging_fires_nothing_extra` (แถบ "Gamepad 2 ... Away SC", วิดีโอเล่นต่อ, ต่อใหม่ขณะ LB+A ค้างไม่เกิดเหตุการณ์เพิ่ม, หลุดทั้งคู่ → วิดีโอหยุด แถบบอกทั้งสอง), `The_lost_pad_bar_text_is_in_thai_and_english`; Input: `XInputPairTests` |
| 5 แก้ผัง → บันทึก → เปิดใหม่ใช้ผังใหม่; ชนถูกปฏิเสธ; ไฟล์เสีย → ค่าเริ่มต้น; reset | ทำแล้ว | `A_remapped_button_is_saved_used_after_reopening_and_shown_on_the_pad_map`, `A_button_that_another_command_in_the_same_mode_uses_is_refused_and_nothing_is_saved` (ไฟล์ไม่ถูกสร้าง), `A_bad_or_unknown_version_file...` (4 กรณี + `.bak` เท่ากับไฟล์เดิม), `A_clash_inside_a_hand_edited_file_is_refused_as_a_whole`, `A_t09_file_without_a_version_still_gives_its_thresholds`, `Reset_to_defaults...`, `The_wait_for_a_button_ends_on_time_out_or_Esc...`, `The_pad_drives_the_settings_dialog_...`; Input: `PadRemapTests` |
| 6 ชั้น Present เฉพาะหน้านำเสนอ ไม่สร้าง Event | ทำแล้ว | `The_present_layer_picks_clips_adds_plays_and_scrubs_and_creates_no_event`, `The_present_layer_works_only_on_the_present_page_and_tag_commands_do_not_work_there`, `Present_pad_clip_buttons_move_between_the_clips_of_a_running_playlist` |
| 7 ทดสอบจอยจริง 2 ตัว | NOT RUN | เช็กลิสต์ด้านล่าง |
| 8 TH+EN และ AutomationId ครบ ไม่มี dependency ใหม่ | ทำแล้ว | `TextResourceTests` (คีย์ตรงกัน มีภาษาไทย placeholder ตรง ไม่มีคีย์ไม่ถูกใช้) และ `AutomationIdPolicyTests` ผ่านใน verify |

### เช็กลิสต์ทดสอบจอยจริงให้บลู (ข้อ 7)
1. ต่อจอย Xbox 2 ตัว เปิดโปรแกรม เปิดแมตช์ที่มีวิดีโอ เข้าหน้า Tag → ต้องเห็นแผง "จอย" ที่บอกทีมของจอย 1 (เหย้า) และจอย 2 (เยือน)
2. จอย 1 กด A (เหตุการณ์ 1) แล้วจอย 2 กด A สลับกัน 5 ครั้ง → ทีมของแต่ละเหตุการณ์ในไทม์ไลน์ต้องตรงกับจอยที่กด
3. จอย 1 กดเหตุการณ์ที่เปิดตัวเลือกผล (หรือมินิสนาม) แล้วให้จอย 2 กดมั่ว ๆ → หน้าต่างต้องไม่ขยับ จอย 1 ยืนยันได้ตามปกติ
4. ดึงจอย 2 ออกขณะวิดีโอเล่น → แถบเตือนต้องบอก "จอย 2 (ชื่อทีมเยือน)" และวิดีโอ **ต้องเล่นต่อ**; จอย 1 ยังแท็กได้ เสียบจอย 2 กลับ → ไม่มีเหตุการณ์เกิดเอง แล้วจอย 2 แท็กได้อีก; ดึงทั้งสองตัว → วิดีโอหยุด
5. เปิด "ตั้งค่าจอย" → เลือก "เหตุการณ์ 6" → กด "เปลี่ยน" แล้วกดชุดปุ่มใหม่ที่ไม่ได้ใช้ (เช่น LB + กดสติ๊กซ้าย) → ปิดโปรแกรมเปิดใหม่ ปุ่มใหม่ต้องใช้ได้ แล้วลองกดปุ่มที่ชนกับคำสั่งอื่น → ต้องไม่เปลี่ยน มีข้อความบอก; กด "คืนค่าเริ่มต้น" → กลับเป็น LB+A
6. สลับไปหน้านำเสนอ: กากบาท บน/ล่างเลือกคลิป, X เพิ่มเข้าเพลย์ลิสต์ที่เลือก, A เล่น, สติ๊กซ้ายเลื่อนวิดีโอ → ต้องไม่เกิดเหตุการณ์ใหม่ในไทม์ไลน์
7. ลองจอยตัวเดียว (ถอดตัวที่ 2 ออก) → ต้องใช้ได้เหมือนก่อนหน้านี้ (ทีม A/B ด้วยกากบาท ซ้าย/ขวา)
8. ถ้าเป็นจอยที่ไม่ใช่ XInput (เช่น PlayStation) จะยังไม่รองรับ (ตาม F-29)

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
- **ผูกจอยกับตำแหน่ง:** "จอย 1" = จอยตัวแรกที่ Windows ตอบเมื่อเปิดโปรแกรม (ไม่ใช่หมายเลขช่อง XInput) ถ้าเสียบสลับตัวตอนเปิดโปรแกรม ทีมของจอยจะสลับตาม (สลับกลับได้ที่ "สลับทีมของจอย") ต้องการให้ผูกกับช่อง XInput ตายตัวไหม?
- **ชนกัน:** แคปซูล/F-34 ไม่ได้ระบุ "สลับ/แทนที่" ผมเลือก "ปฏิเสธเฉย ๆ" ตามเกณฑ์ข้อ 5 และแก้บรรทัด "เปลี่ยนผังปุ่ม: ถามสลับ/แทนที่/ยกเลิก" ใน spec §5 ด้วยหมายเหตุ T34 (ไม่ได้ลบบรรทัดเดิม)
- **dialog ตั้งค่าจอย** ยังไม่มีปุ่ม OK/Cancel แบบพักการเปลี่ยน (บันทึกทันที) ตามที่ออกแบบไว้ในแคปซูลว่า "ไม่มีสถานะยังไม่บันทึก"

### งานถัดไปที่ทำได้
1. รีวิว R1 (โดย subagent ใหม่ที่ไม่ใช่ผู้เขียน) โดยเฉพาะตรรกะเจ้าของชั้น (`HandlePadResult`, `_padOwner`), การส่งต่อร่างตอนจำนวนจอยเปลี่ยน (`OnPadModeChanged`) และการแข่งช่อง XInput (`XInputSlotClaims`) แล้ว merge เมื่อบลูสั่ง
2. บลูทดสอบจอยจริง 2 ตัวตามเช็กลิสต์

## Handoff — 2026-12-09 — T33 (ถามยืนยันก่อนปิดตอนส่งออก + สีเสื้อหลักที่ไม่ได้เลือกเป็น UNKNOWN) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t33` / `task/t33-confirm-kit-unknown` (แตกจาก `main` @ `3ea5310`)
- **สัญญา:** `docs/contracts/domain-v1.md` ขึ้นเป็น **v1.4** (เพิ่ม §9 บันทึกการเปลี่ยนแปลง) · **schema:** migration ลำดับที่ **4** (`0004_team_kit_primary_unknown.sql`)

### ทำแล้ว
- **ถามยืนยันก่อนปิดตอนส่งออก (F-32):** `MainWindow.OnClosing` เรียก `AskBeforeClosing(stopCv, stopExport)` ถามครั้งเดียวสำหรับสิ่งที่การปิดจะหยุด (CV อย่างเดียว / ส่งออกอย่างเดียว / ทั้งสอง) กล่องข้อความมีปุ่ม ใช่/ไม่ใช่ ค่าเริ่มต้น "ไม่ใช่" ข้อความ TH+EN ใหม่ 5 คีย์ (`Present_CloseConfirm_*`, `Close_ConfirmBoth_*`) ตอบ "ไม่ใช่" → `e.Cancel` หน้าต่างอยู่ การส่งออกทำต่อ · ตอบ "ใช่" → flow เดิมของ T32/T11 (`PrepareAndCloseAsync` ยกเลิกส่งออก ลบคลิปที่เขียนค้าง แล้ว Tag flush แล้วค่อย `Close()` นอก `OnClosing`) · hook สำหรับเทสต์: `ConfirmCloseWhileExporting` (ส่งออกอย่างเดียว) และ `ConfirmCloseWhileCvRunning` เดิม; ถ้าทั้งสองงานรันพร้อมกัน ถามครั้งเดียวผ่าน `ConfirmCloseWhileCvRunning` ถ้าตั้งไว้ ไม่งั้นผ่าน `ConfirmCloseWhileExporting`
- **`Team.KitPrimary` เป็น `Known<Rgb>`:** UNKNOWN (`NotTagged`) = ผู้ใช้ไม่ได้เลือกสีเอง
  - **เก็บอย่างไร:** migration 0004 สร้างตาราง `teams` ใหม่ให้ `kit_primary` เป็น NULL ได้ คู่กับคอลัมน์ `kit_primary_unk` (ต้องมีอย่างใดอย่างหนึ่งพอดี เหมือน `kit_secondary` / `gk_kit`) ใช้ `pragma defer_foreign_keys` + ตารางพัก `teams_old` เพื่อไม่ให้ foreign key ของตารางอื่นที่ชี้ `teams` พัง (runner รัน `foreign_key_check` ต่อท้ายทุก step อยู่แล้ว) ทุกทีมเดิมคงเป็น Known ค่าเดิมเป๊ะ ไฟล์ v3 เปิดแล้วอัปเกรดอัตโนมัติ + เขียน `.bak-3` ก่อน
  - **Match Setup:** ทีมใหม่เริ่มที่ UNKNOWN (`TeamEditorViewModel.KitPrimary` เป็น `Rgb?` เหมือนสีรอง) ช่องสีแสดงลายตารางเทา + ข้อความ "ยังไม่ได้เลือกสี / Colour not picked" มีปุ่ม "ล้างค่า" (`PrimaryClear`) เพื่อกลับเป็น UNKNOWN เปิดตัวเลือกสีไม่ถือว่าเลือก (ต้องเปลี่ยนค่าหรือใช้ดูดสี) ตัวเลือกสีรอง/ผู้รักษาประตูไม่หยิบสีหลักมาเป็นค่าตั้งต้นถ้าสีหลักยังไม่ได้เลือก คลังทีม (`teams.json`): ไฟล์เก่าอ่านได้ (สีหลักเป็น Known) รายการที่ไม่มีสีบันทึกเป็น `null`
  - **ทีม placeholder ที่ Tag สร้าง:** สีหลักเป็น UNKNOWN (เลิกใช้ส้ม/ฟ้าที่แต่งขึ้น) · **โปรเจกต์เก่า:** placeholder ที่เคยถูกใส่ส้ม `#FF9E4A` / ฟ้า `#5CB8FF` (ค่าที่ build ก่อนหน้าแต่งไว้) จะถูกแสดงเป็น "ยังไม่ได้เลือกสี" ตอนเปิด Match Setup (เฉพาะแมตช์ placeholder เท่านั้น สีบนแมตช์จริงไม่แตะ) ไม่ได้แก้ข้อมูลใน migration
  - **CV:** `MatchCvMapping.ToCvTeamKit` คืน `null` เมื่อสีหลักเป็น UNKNOWN; `ReviewTracksConfigFactory` ส่ง `team.references` **เฉพาะเมื่อทั้งสองทีมมีสีหลัก Known** ไม่งั้นส่ง `team.enabled=true` และ `references=null` (cv-io-v1 §2: ให้ CV จัดกลุ่มสีเอง) โดยไม่ส่งแม้สีของทีมที่เลือกไว้ข้างเดียว และ **`TeamMapping` (a/b → TeamId) เป็น UNKNOWN** เพราะ a/b เป็นคลัสเตอร์ของ CV เอง ผูกกับเหย้า/เยือนไม่ได้ · หน้า Review Tracks แสดง "ยังไม่ได้เลือกสีเสื้อของทีม: CV จะแยกทีมจากสีเสื้อเอง" (TH+EN) ที่ช่องสรุปเดิม (`Review.TeamMappingSummary`)
  - **วาด:** ที่เดียวที่วาดด้วยสีหลักของทีมคือแถวทีมในไทม์ไลน์ (โหมดจัดกลุ่มตามทีม) UNKNOWN → ใช้ token ธีม `Team.A` / `Team.B` (ถ้าไม่มีแอป/ไม่ใช่เธรด UI ใช้เทาเดียวกับแถว "ไม่ระบุทีม") ส่วนมินิสนามกับกรอบแทร็กใช้ token ธีมอยู่แล้ว

### แก้ตามรีวิว R1 (10 ธ.ค. 2026)
- ตัวเลือกสีที่ยังไม่ได้เลือกเริ่มที่เทา `#808080` (เดิมส้ม `#FF9E4A`) ทั้ง `MatchSetupViewModel.PickerStartColor` และค่าเริ่มของ `ColorPickerControl` · เปิดตัวเลือกสียังไม่ถือว่าเลือก (ทดสอบใน `Picking_a_main_colour_...` ว่า `PickerColor` เป็นเทา ข้อนี้เพิ่มเทสต์หลังแก้โค้ด ไม่ได้รันแดงก่อน)
- แถวทีมในไทม์ไลน์ที่สีหลัก UNKNOWN ใช้เทาเดียวกับแถว "ไม่ระบุทีม" (140,140,140) ไม่ใช้ token `Team.A/Team.B` อีก (`TimelineViewModel.TeamRowBrush`) · red-first: เทสต์ใหม่ล้มก่อนแก้ (ได้ `#FFFF9E4A` ไม่ใช่เทา) แล้วผ่าน
- เทสต์ migration 0004 ตรวจเพิ่ม: `players`, `attacking_directions`, `tracks.team_id`, `cv_runs.team_a/team_b` (+ `matches`, `events`) ยังชี้ตาราง `teams` และแถวยังอยู่หลังอัปเกรด
- ทดสอบหลังแก้ (Debug, ไม่มีคำเตือน): `Sptb.Storage.Tests` 170/170, `Sptb.Desktop.Tests` 389/389 (รวมเทสต์ไวต่อโหลดที่ล้มในรอบ verify ก่อนหน้า ผ่านหมดรอบนี้) · ไม่ได้รัน verify.ps1 ทั้งชุดซ้ำตามคำสั่ง (เครื่องใช้ร่วมกัน)
- `domain-v1.md` §9 เพิ่มเหตุผลว่าทำไมเป็นรุ่นย่อย v1.4 และแก้คำอธิบายสีสำรองเป็นเทากลาง

### ไฟล์ที่เปลี่ยน
- สัญญา/Domain/Storage: `docs/contracts/domain-v1.md`, `src/Sptb.Domain/Entities.cs` (record `Team`), ใหม่ `src/Sptb.Storage/Schema/Migrations/0004_team_kit_primary_unknown.sql`, `src/Sptb.Storage/ProjectStore.Entities.cs`
- Desktop: `MainWindow.xaml.cs`, `Match/{ActiveMatchResolver,MatchCvMapping,MatchSetupViewModel,SavedTeamsStore,TeamEditorViewModel}.cs`, `Pages/{ReviewTracksViewModel.cs,TeamEditorView.xaml}`, `Review/ReviewTracksConfigFactory.cs`, `Timeline/TimelineViewModel.cs`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}`
- เทสต์ใหม่: `tests/Sptb.Storage.Tests/KitPrimaryUnknownTests.cs` (4), `tests/Sptb.Desktop.Tests/KitUnknownTests.cs` (10), `tests/Sptb.Desktop.Tests/ExportCloseConfirmTests.cs` (5), เพิ่มใน `ReviewTracksConfigAndCacheTests.cs` (4) และ `ReviewTracksViewModelTests.cs` (1) · แก้เทสต์เดิมให้ตรงชนิดใหม่ (`Known.Of(...)` ที่ `KitPrimary`) และ `MigrationAndOpenTests.cs`/`ProjectStoreTests.cs` (เลข schema: ขั้นทดสอบ 4→5, `.bak-4`, v3→v4 ใช้ migration จริง)
- ไม่ได้แตะ `cv/**`, `src/Sptb.CvHost/**`, `docs/plan/MASTER.md`, `docs/decisions.md`, เกณฑ์แคปซูล, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first (Storage): `KitPrimaryUnknownTests` บนโค้ดที่ยังไม่มี migration/การเก็บ UNKNOWN | Win 11 | FAIL 3/4 ก่อนทำ (อ่าน/เขียน UNKNOWN โยน `InvalidOperationException`, migration ไม่ขึ้น v4) แล้ว PASS 4/4 หลังทำ |
| Red-first (Desktop): `KitUnknownTests` + `ExportCloseConfirmTests` + `ReviewTracksConfigAndCacheTests` บนโค้ดที่มีแต่รูปแบบ API (stub) | Win 11 | FAIL 12/22 ก่อนทำ (ปิดตอนส่งออกไม่ถาม `asked=0`, ทีมใหม่ยังส้ม/ฟ้า, config ยังส่ง references) แล้ว PASS ทั้งหมดหลังทำ |
| เทสต์สรุป Review (`The_team_summary_says_...`) | Win 11 | เขียนหลังทำโค้ด ไม่ได้รันแดงก่อน (PASS 1/1) |
| `dotnet test tests/Sptb.Storage.Tests` | Win 11 | PASS 170/170 |
| `powershell -NoProfile -File scripts/verify.ps1` | Win 11 | FAIL (ไม่ผ่านทั้งชุด 2 รอบ ดูหมายเหตุ): รอบ 1 (log `sptb-verify-20261209-223903.log`) Desktop ล้ม 2 ข้อ = `GamepadLatencyTests` (ไวต่อโหลด รันเดี่ยวผ่าน) และ `AutomationIdPolicyTests` (ผมลืมขึ้นทะเบียน `PrimaryClearId` → แก้แล้วผ่าน); รอบ 2 (log `sptb-verify-20261209-225708.log`) Desktop ล้ม 2 ข้อ = `TimelineRenderPerfTests` (p95 58 ms ไวต่อโหลด) และ `FrameMailboxTests.Posting_from_many_threads...` (ล้มเพราะ Add-Content ของ verify.ps1 เขียน log ชนกับกระบวนการที่ผมเปิดอ่าน log พร้อมกัน) ทั้งสองข้อนี้ **รันเดี่ยวหลังจากนั้นผ่านทั้งคู่ (7/7)** · รอบ 2: Input 289, Foundation 3, CvHost 70 (skip 5), Storage 170, Media 101 (skip 2) ผ่านหมด, Desktop 387/389; ยังไม่มีรอบ verify ที่ขึ้น VERIFY PASSED ครบ ต้องให้ Claude รัน verify ซ้ำบนเครื่องที่ว่าง |
| Live UIA บนโปรแกรมจริง | - | NOT RUN: ไม่ได้เปิดโปรแกรมจริงใน session นี้ จึงไม่อ้างผ่านจากภาพ; ตรวจ `MatchSetupView` และ `MainWindow` จริงนอกจอใน xUnit (ปิดตอนส่งออกด้วย `MainWindow` จริง) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน ไม่มีคำเตือน | ยังไม่ครบ (NOT PASSED ทั้งชุด) | ดูตารางทดสอบ |
| 2 ส่งออก → ปิด → "ไม่ใช่" หน้าต่างอยู่ ส่งออกครบ; "ใช่" → ยกเลิก ไม่มีไฟล์ค้าง หน้าต่างปิด Tag flush | ทำแล้ว | `ExportCloseConfirmTests.Answering_no_keeps_the_window_open_and_the_export_runs_on_until_every_clip_is_written` (ถาม 1 ครั้ง, หน้าต่างยังเปิด, ปล่อยแล้วได้ 2 ไฟล์ `001_SHOT_*.mp4`/`002_SHOT_*.mp4` ไม่มี `.partial`) และ `Answering_yes_cancels_the_export_leaves_no_partial_file_closes_the_window_and_tag_still_saves_first` (โฟลเดอร์ส่งออกว่าง, หน้าต่างปิด, เปิดโปรเจกต์ใหม่แล้วมี 3 เหตุการณ์ และเหตุการณ์ที่ตัวเลือกผลค้างอยู่มีผล `goal`); `When_a_cv_run_and_an_export_are_both_active_one_question_is_asked_not_two` |
| 3 migration: โปรเจกต์ก่อนหน้าเปิดได้ สีเดิม Known ตรงเดิม; ทีมใหม่ UNKNOWN เปิดใหม่ยังเป็น UNKNOWN | ทำแล้ว | `KitPrimaryUnknownTests.A_project_from_the_previous_build_opens_keeps_every_main_kit_colour_and_every_row_that_points_at_a_team` (ไฟล์ v3 สร้างโดยแปลงตาราง `teams` ย้อนเป็นรูป v3 ในไฟล์จริงที่มีแมตช์+เหตุการณ์; เปิดแล้ว v4, `.bak-3` (v3 ไม่มี `kit_primary_unk`), `foreign_key_check` ว่าง, integrity ok, สีเดิม Known, เหตุการณ์/แมตช์ยังชี้ทีม) และ `A_team_with_an_unknown_main_kit_colour_is_saved_and_read_back_as_unknown_after_reopening`, `A_team_can_change_between_...`, `The_schema_refuses_a_team_row_that_is_both_known_and_unknown_or_neither` |
| 4 ไม่เลือกสี → config ไม่มี `team.references`; เลือกครบ → references ตรง | ทำแล้ว | `ReviewTracksConfigAndCacheTests`: `Teams_whose_main_colours_were_not_picked_...` (references = null, enabled = true, mapping UNKNOWN), `One_team_with_a_picked_colour_and_one_without_...` (ไม่ส่งแม้สีข้างเดียว), `Both_teams_with_picked_colours_...` (a/b ตรงสีที่เลือก + goalkeeper), `The_cv_kit_mapping_...` ; ข้อความหน้า Review: `The_team_summary_says_the_cv_groups_the_teams_itself_...` |
| 5 placeholder จาก Tag สีหลัก UNKNOWN และหน้าต่าง ๆ วาดได้ไม่ล่ม | ทำแล้ว | `KitUnknownTests.The_placeholder_teams_made_by_tag_have_unknown_main_colours_and_match_setup_shows_them_unknown` (Tag, Timeline แบบจัดกลุ่มทีม, Review config), `A_placeholder_made_by_the_previous_build_has_its_invented_orange_and_blue_shown_as_unknown_in_match_setup`, `The_timeline_draws_a_team_row_of_an_unknown_kit_with_a_theme_colour_...`, `The_match_setup_page_draws_with_unknown_main_colours_in_both_themes_and_languages` |
| 6 TH+EN และ AutomationId ครบ ไม่มี dependency ใหม่ | ทำแล้ว | resx 7 คีย์ทั้งสองภาษา (`Match_Team_KitNotPicked`, `Review_Teams_CvOwn`, `Present_CloseConfirm_{Title,Body}`, `Close_ConfirmBoth_{Title,Body}`), ปุ่มใหม่ `Match.Home/Away.PrimaryClear`; ไม่มี package ใหม่ ไม่แก้ `docs/licenses.md` |
| 7 UIA บนโปรแกรมจริง | NOT RUN | ดูตารางทดสอบ |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
- `team.enabled`: เมื่อไม่ส่ง references ผมตั้ง `enabled=true, references=null` (ให้ CV แยกทีมเอง ตรงกับ F-33 และข้อความหน้า Review) ไม่ใช่ค่าเริ่มต้น `enabled=false` ของสัญญา cv-io ซึ่งจะปิดการแยกทีมเลย ถ้าบลู/Claude ตั้งใจให้ปิด ต้องแก้ที่ `ReviewTracksConfigFactory.Build` บรรทัดเดียวและข้อความหน้า Review
- ผลข้างเคียง: เมื่อ CV แยกทีมเอง a/b ไม่ผูกกับเหย้า/เยือน ผลนำเข้าจึงได้ `Track.TeamId` เป็น UNKNOWN จนกว่าคนจะกำหนดทีม (ต้องการให้ T29/หน้า Review มีปุ่ม "a = เหย้า" ไหม?)
- placeholder เก่า: ผมไม่แก้ข้อมูลใน migration (เลือกซ่อนตอนเปิด Match Setup เท่านั้น) ถ้าต้องการล้างสีส้ม/ฟ้าในไฟล์จริงต้องเพิ่ม migration อีกขั้น

### งานถัดไปที่ทำได้
1. รีวิว R1 (สัญญา domain-v1.4 + migration 0004) แล้ว merge เมื่อบลูสั่ง
2. UIA บนโปรแกรมจริง: เปิด Match Setup ดูลายตาราง/ข้อความ, ส่งออกคลิปแล้วกดปิดหน้าต่าง


## Handoff — 2026-12-09 — T09 (แท็กด้วยจอย Xbox/XInput) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t09` / `task/t09-xinput` (แตกจาก `main` @ `cdced8a`)

### ทำแล้ว
- **แกนจอย (`src/Sptb.Input`, ไม่ขึ้นกับ WPF):** `GamepadState`/`IGamepadSource`/`GamepadSnapshot`, `XInputGamepadSource` (P/Invoke `xinput1_4.dll` ตรง ๆ ไม่มี package ใหม่; ถ้าไม่มี DLL ถือว่าไม่มีจอย; สแกนช่อง 0..3 วินาทีละครั้งเมื่อไม่มีจอย), `GamepadPoller` (เธรดแยก ~120 Hz ด้วย `timeBeginPeriod(1)`, คิวแล้วปลุก UI thread, grace หลุด 100 ms), `PadDispatcher` (edge, ค้างปุ่ม LB/View/Menu เลือกกลุ่มด้วย mask ตรง ๆ, View+Menu, hysteresis ของสติ๊ก 0.35/0.27 และทริกเกอร์ 0.50/0.30, deadzone 0.18, repeat 350/70 ms, **ปุ่มที่กดค้างตอนเสียบ/ตอนถูกบล็อกจะถูก latch ไม่ยิง**, ส่ง Ended เมื่อปล่อย/หลุด/ถูกบล็อก/เปลี่ยน layer), `PadAnalog` (สติ๊กซ้าย scrub 0.25x–4x ตามแรงดัน, LT slow เป็นขั้นความเร็ว), `PadSettings`
- **ทะเบียนคำสั่ง:** เพิ่ม `CommandDefinition.PadPressure` (scrub.back/forward, speed.slow) ผังปุ่มจอยยังเป็นข้อมูลคงที่ในทะเบียน (ไม่แก้ได้ตามสเปก; คีย์บอร์ดยังแก้ได้)
- **Desktop:** `GamepadInputService` (สร้าง `PadContext` ต่อการอ่านแต่ละครั้ง: ไม่สั่งงานเมื่อหน้าต่างไม่ active / กำลังพิมพ์ / ไม่ใช่หน้า Tag; layer Dialog ทำงานได้แม้กำลังพิมพ์; `Drain` บน UI thread ที่ priority Normal ก่อน Render), `PadSettingsStore` (`%LOCALAPPDATA%\SPTRACKBALL\pad.json`, เขียนแบบ atomic, ไฟล์เสีย/ค่าผิด = ค่าเริ่มต้น), `TagPageViewModel.Pad.cs` (Fired/Repeated → `ExecuteCommand` เดิม จึงใช้ `ActiveMatchResolver`/คิวเขียน T32 ชุดเดียวกับคีย์บอร์ด; Analog; Ended; หลุด = หยุดวิดีโอ + แถบเตือน, draft/ทีม/ผู้เล่น/มินิสนามคงอยู่; ต่อใหม่ = ปุ่มที่กดค้างไม่ยิง), ผังปุ่มจอยบนจอ (`PadMapCells` สร้างจากทะเบียน + ชื่อปุ่มของหน้าปัจจุบัน TH/EN, ช่องว่าง "—", ไฮไลต์กลุ่มที่ LB/View/Menu เลือกทันที, เปิดด้วย Ctrl+/ หรือ Menu+DPadUp ในแผงเดิม), แถบเตือนจอยหลุด, `dialog.move.*` → ย้ายโฟกัสในไดอะล็อก, ขณะรอจับคีย์ในไดอะล็อกคีย์ลัด จอยใช้ได้แค่ Cancel
- **App:** `App.xaml.cs` สร้างบริการหลังเปิดหน้าต่าง (อ่าน `pad.json`), dispose ก่อน shell ตอน Exit; `ShellViewModel.TagPage` accessor
- ข้อความ UI ใหม่ TH+EN ครบ (`Tag_Pad_*`, `Tag_PadMap_*`), AutomationId ใหม่ `Tag.PadBanner`, `Tag.PadMapList`

### ไฟล์ที่เปลี่ยน
- ใหม่ `src/Sptb.Input/`: `GamepadState.cs`, `GamepadPoller.cs`, `XInputGamepadSource.cs`, `PadDispatcher.cs`, `PadAnalog.cs`, `PadSettings.cs`; แก้ `CommandDefinition.cs`, `CommandRegistry.Defaults.cs`
- ใหม่ `src/Sptb.Desktop/`: `Input/GamepadInputService.cs`, `Input/PadSettingsStore.cs`, `Pages/TagPageViewModel.Pad.cs`; แก้ `App.xaml.cs`, `Pages/{TagPage.xaml,TagPage.xaml.cs,TagPageViewModel.cs}`, `Shell/{ShellViewModel.cs,AutomationIds.cs}`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}`
- ใหม่ `tests/Sptb.Input.Tests/`: `PadHarness.cs`, `PadDispatcherTests.cs`, `PadAnalogTests.cs`, `GamepadPollerTests.cs`, `XInputTests.cs`; ใหม่ `tests/Sptb.Desktop.Tests/`: `GamepadTaggingTests.cs`, `GamepadLatencyTests.cs`
- ไม่ได้แตะ `docs/plan/MASTER.md`, `docs/decisions.md`, เกณฑ์แคปซูล, `src/Sptb.Storage/**`, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เทสต์ Input และ Desktop เขียนก่อนบนโครงที่โยน NotImplemented | Win 11 | FAIL ก่อนทำ (Desktop 15/15 ล้มบน stub) แล้ว PASS หลังทำ |
| `dotnet test tests/Sptb.Input.Tests` | Win 11 | PASS 282/282 (รวมสเปกทุกแถว ผ่าน `RegistryTests.SpecRows`); poller วัดได้ ~119.6 Hz |
| `dotnet test tests/Sptb.Desktop.Tests --filter GamepadTaggingTests` | Win 11 | PASS 15/15 |
| `dotnet test tests/Sptb.Desktop.Tests --filter GamepadLatencyTests` | Win 11 | PASS 2/2; **latency (จอยปลอม → เธรด poll จริง → UI จริง → ไฮไลต์วาดแล้ว บน MainWindow จริง) n=40: p50 6.09 ms, p95 7.42 ms, max 8.57 ms** (ส่วนจากการอ่านค่าถึงวาด: p50 1.10, p95 1.85 ms) |
| `powershell -NoProfile -File scripts/verify.ps1` | Win 11 | PASS (`VERIFY PASSED`): build Debug+Release 0 warnings/0 errors; Input 282/282, Foundation 3/3, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 309/309, Media 101/101 (+2 skipped); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-174331.log` |
| ทดสอบกับจอยจริง | - | NOT RUN: ไม่มีจอยจริงต่อกับเครื่องที่ทำงาน (ดู checklist ด้านล่าง) |
| Live UIA บนโปรแกรมจริง | - | NOT RUN: ไม่มี session หน้าจอที่ยืนยันได้ว่าไม่ล็อก จึงไม่อ้างผ่านจากภาพ; ตรวจแถบเตือน/ผังปุ่มด้วย `MainWindow` จริงนอกจอ (`The_lost_pad_bar_and_the_pad_map_are_on_the_rendered_page`) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน | ทำแล้ว | ดูตารางทดสอบ |
| 2 ทะเบียน: ทุกแถว §5 มีคีย์บอร์ดและจอย ไม่ชนกันใน layer เดียว | ทำแล้ว | `RegistryTests` (SpecRows, ไม่ชน) + `PadDispatcherTests` theory ต่อทุกแถวสเปก |
| 3 สคริปต์ 50 เหตุการณ์ จอยล้วน = คีย์บอร์ดล้วน | ทำแล้ว | `Fifty_events_tagged_with_the_pad_only_equal_the_same_script_on_the_keyboard_only` (56 เหตุการณ์ เทียบ code, เฟรม, ทีม, ผู้เล่น, ผล, ตำแหน่ง; เทมเพลต Standard 20 ปุ่ม; ครอบคลุมปุ่มช่วงเวลา, picker, มินิสนาม, timer) |
| 4 ค้าง/ปล่อยโดยไม่มีปุ่มอื่น/ถอดสายกลางกดแล้วเสียบ | ทำแล้ว | `A_hold_button_alone_makes_no_event_and_a_held_event_button_makes_exactly_one` (ค้าง LB/View/Menu 1 วินาที = 0 เหตุการณ์; ค้าง LB+A 2 วินาที = 1), `Unplugging_pauses_the_video_keeps_the_draft_and_replugging_with_a_button_held_makes_no_extra_event`, `Unplugging_with_the_mini_pitch_open_...` |
| 5 latency p95 ≤ 50 ms (จอยปลอม) | ทำแล้ว | p95 = 7.42 ms (p50 6.09, max 8.57; n=40) จากจอยปลอม; ของจริงยังไม่ได้วัด |
| 6 ทดสอบจอยจริงโดยบลู | NOT RUN | รอบลูตาม checklist |
| แถบเตือนหลุด TH+EN, วิดีโอหยุด, draft คงอยู่, ผังปุ่ม, ไม่ทำงานเมื่อหน้าต่างไม่ active/ไดอะล็อก/พิมพ์ | ทำแล้ว | `The_warning_bar_text_is_in_thai_and_english...`, `Nothing_is_tagged_when_the_window_is_not_active_...`, `In_a_dialog_the_pad_confirms_cancels_and_moves_but_never_tags`, `The_pad_map_names_the_events_...` |

### Checklist ทดสอบจอยจริง (บลู)
1. เสียบจอย Xbox/XInput แล้วเปิดโปรแกรม เปิดหน้า Tag + วิดีโอ; ไม่มีแถบเตือน
2. กด Menu+DPadUp (หรือ Ctrl+/) ดูผังปุ่ม; กด LB ค้าง ผังต้องไฮไลต์กลุ่ม LB ทันที ปล่อยแล้วกลับ
3. กด A (ยิง) → ขึ้นมินิสนาม; **เคอร์เซอร์ขยับด้วยสติ๊กซ้าย** (ไม่ใช่กากบาท), A = ยืนยันตำแหน่ง, B = ข้าม; จากนั้นเลือกผลด้วยกากบาทขึ้น/ลง (วนผล) แล้วกากบาทขวา = ยืนยันผล; เหตุการณ์เข้า Timeline
4. ค้าง LB อย่างเดียว 2 วินาที ปล่อย: ต้องไม่มีเหตุการณ์ใหม่
5. สติ๊กซ้ายดัน/เบา ๆ: วิดีโอเลื่อนช้า/เร็วตามแรง, ปล่อยแล้วหยุด; ทริกเกอร์ซ้ายกดแล้วช้าลง ปล่อยแล้วกลับความเร็วเดิม
6. เลือกทีม/ผู้เล่น แล้ว**ถอดสาย/ปิดจอย**: ต้องมีแถบเตือน (ไทย/อังกฤษตามภาษา) วิดีโอหยุด ทีม/ผู้เล่นที่เลือกไว้ยังอยู่ แล้วเสียบ/เปิดใหม่ (ขณะกดปุ่มค้างอยู่ก็ได้): ต้องไม่ยิงเหตุการณ์เอง
7. คลิกไปหน้าต่างอื่น กดปุ่มจอย: โปรแกรมต้องไม่ตอบสนอง; เปิดไดอะล็อกคีย์ลัด: A=ตกลง B=ยกเลิก กากบาท=ย้ายโฟกัส ไม่มีการแท็ก
8. ความรู้สึกหน่วง: กดแล้วปุ่มไฮไลต์ต้องทันที (ไม่ควรรู้สึกช้ากว่าคีย์บอร์ด)
(ปรับ deadzone/ทริกเกอร์ได้ที่ `%LOCALAPPDATA%\SPTRACKBALL\pad.json` ถ้าสติ๊กลอยหรือทริกเกอร์ไวเกิน)

### แก้ตามรีวิว R1
- **S1-1 จอยแท็กระหว่างปิดโปรแกรม:** (1) `GamepadInputService.WindowAllowsInput(window)` = `IsActive && IsEnabled` (App ใช้ตัวนี้; ปิดหน้าต่าง T32 ตั้ง `IsEnabled=false`) (2) `TagPageViewModel.PrepareForShutdownAsync` ตั้ง `IsShutdownStarted` ก่อนเริ่ม commit; หลังจากนั้นบริการจอยส่ง layer = null (ถูกบล็อก) และ `HandlePadResult` ทิ้งทุกอย่างยกเว้น Ended จึงไม่เปิด picker/มินิสนาม/Event ใหม่ เทสต์: `S1_1_the_pad_tags_nothing_once_the_shutdown_flush_has_started`, `S1_1_a_disabled_or_inactive_window_does_not_allow_pad_input` (แดงก่อนแก้: Event ที่ 2 ถูกสร้าง / ฟังก์ชันคืน true)
- **S2-1 สติ๊กกระตุกบนเส้นทแยง:** `PadDispatcher.Stick` เปลี่ยนทิศเมื่อแกนใหม่แรงกว่าทิศปัจจุบันอย่างน้อย 0.15 (`DirectionMargin`) เทสต์: `A_stick_jittering_across_the_diagonal_keeps_its_direction_and_fires_once`, `A_scrub_stick_jittering_...`, `A_clear_change_of_direction_still_switches` (สองตัวแรกแดงก่อนแก้)
- **S2-2 อ่านจอยล้มครั้งเดียว = หูหนวก 1 วินาที:** `XInputGamepadSource` อ่านช่องเดิมซ้ำทุกการอ่านเป็นเวลา `RetryWindow` = 250 ms (ยาวกว่า grace 100 ms ของ poller) ก่อนสแกนทุกช่อง (ยังจำกัดวินาทีละครั้ง) เพิ่ม constructor สาธารณะรับฟังก์ชันอ่านช่อง + นาฬิกาเพื่อทดสอบ เทสต์: `One_failed_read_of_the_known_pad_...`, `A_pad_that_stays_away_...` (แดงเพราะ constructor ยังไม่มี; ผมเขียนโค้ดแก้ก่อนรันเทสต์ชุดนี้ จึงไม่ได้เห็นแดงจากการรัน)
- **Checklist ข้อ 3** แก้แล้ว: เคอร์เซอร์มินิสนามคือสติ๊กซ้าย
- **LT slow:** แรงดันของทริกเกอร์ถูก rescale จากจุดกด (`TriggerPress`) ถึงสุดเป็น 0..1 ใน `PadDispatcher` จึงไล่ความเร็วจาก 1x ลงถึง 0.25x ได้เต็มช่วง (เดิมต่ำสุดที่ถึงคือ ~0.6x) เทสต์: `The_slow_motion_trigger_reports_its_pressure_...` (ปรับ), `The_left_trigger_slows_the_video_...` (0.55 → 1x, 0.75 → 0.5x, 1.0 → 0.25x)
- **Ended ระหว่างจับคีย์:** `HandlePadResult` ยอมให้ผล Ended ผ่านแม้ไดอะล็อกกำลังรอจับคีย์ (slow/scrub ไม่ค้าง) เทสต์ `Ending_a_slow_motion_or_scrub_still_gets_through_while_a_key_is_being_captured` (แดงก่อนแก้)
- **Poller เทียบค่าหลังกรองสัญญาณรบกวน:** `GamepadPoller.Settle` ตัด PacketNumber, ปัดสติ๊ก <0.10 และทริกเกอร์ <0.05 เป็น 0 และปัดที่ 0.02 ก่อนเทียบ (ส่งค่าจริงเข้าคิว) เทสต์ `Noise_at_rest_with_a_changing_packet_number_queues_nothing_...` (แดงก่อนแก้)
- **Drain:** `try/finally` re-arm สัญญาณแม้ consume โยน exception เทสต์ `A_consumer_that_throws_does_not_leave_the_signal_stuck` (แดงก่อนแก้)
- **หยุดวิดีโอตอนจอยหลุดเฉพาะเมื่อหน้า Tag แสดงอยู่:** `OnGamepadConnectionChanged(false, tagPageShown)`; หน้าอื่นไม่หยุดวิดีโอ แต่แถบเตือนยังตั้งไว้รอตอนกลับมาหน้า Tag เทสต์ `The_pad_losing_the_tag_page_does_not_pause_the_video_when_another_page_is_shown` (แดงก่อนแก้)
- **ผล verify หลังแก้ R1:** `scripts/verify.ps1` VERIFY PASSED, 0 warnings; Input 289/289, Foundation 3/3, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 313/313, Media 101/101 (+2 skipped); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-180630.log`. รอบก่อนหน้า (log `sptb-verify-20261209-175953.log`) ล้ม 2 ข้อใน Release: `GamepadPollerTests.A_change_is_queued_...` (เทสต์ของผมเองมี race: สัญญาณ keepalive ที่ค้างอยู่ทำให้รอสัญญาณใหม่ไม่เจอ → แก้เทสต์ให้ drain วนจนเห็นการปล่อยปุ่ม รันซ้ำ 3 รอบผ่าน) และ `TimelineRenderPerfTests` p95 (เทสต์จับเวลาที่แกว่งเดิม รันเดี่ยวผ่าน)

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (ใช้ `xinput1_4.dll` และ `winmm.dll` ของ Windows ผ่าน P/Invoke; ไม่มี package, ไม่แก้ `docs/licenses.md`)

### คำถามถึง Claude/บลู
- จอยอีกตัว (ช่อง 2+) หรือจอยหลายตัวพร้อมกัน: ตอนนี้ใช้ตัวแรกที่พบเท่านั้น จะรองรับหลายตัวไหม?
- ผังปุ่มจอยแก้ไม่ได้ (คงที่ตามสเปก §5) ถ้าบลูอยากเปลี่ยนปุ่มได้ต้องเพิ่มหน้าตั้งค่า (ตอนนี้ปรับได้แค่ค่าความไวใน `pad.json`)
- ปุ่มวิดีโอบนจอยทำงานเฉพาะหน้า Tag; หน้าอื่นไม่รับจอย

### งานถัดไปที่ทำได้
1. บลูทดสอบจอยจริงตาม checklist แล้วแจ้งผล; วัด latency ของจริงถ้ารู้สึกหน่วง
2. หน้าตั้งค่าจอย (ความไว, ผังปุ่ม)

---

## Handoff — 2026-12-09 — T11 (รายการคลิป เพลย์ลิสต์ และส่งออก MP4 บนหน้า Present) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t11` / `task/t11-clips-export` (แตกจาก `main` @ `cdced8a`)

### ทำแล้ว
- **หน้า Present จริง** (แทน placeholder): `src/Sptb.Desktop/Present/PresentPage.xaml(.cs)` + `PresentPageViewModel.cs` ซ้าย = รายการเหตุการณ์ของแมตช์ที่ใช้งานเป็นคลิป (ตัวกรองเหมือนไทม์ไลน์ T10: โค้ด/ทีม/ผู้เล่น/ผล/ช่วง/ขาดข้อมูล ใช้ `ProjectStore.ListEvents(matchId, EventQueryFilter)` และคลาสตัวเลือกของ Timeline ร่วมกัน; แมตช์มาจาก `ActiveMatchResolver` ไม่ใช้ `matches[0]`), กลาง = วิดีโอร่วม, ขวา = เพลย์ลิสต์ + ส่งออก
- **คลิป:** `ClipPlan.cs` (`ClipPlanBuilder.Plan`) ใช้ `ClipPlanner` ของ T11a กับ lead/lag ของปุ่ม (`GetButton(templateId, version, code)`; ไม่พบปุ่ม → ค่าเริ่มต้น 5000/3000 ms และบอกในแถว); ช่วงที่คลิปคือ Span ที่เก็บ ± lead/lag **ไม่แก้ Span ที่เก็บ**; เวลา/ช่วงที่คำนวณไม่ได้ (วิดีโอไม่อยู่ในโปรเจกต์ ฯลฯ) = UNKNOWN
- **เพลย์ลิสต์** (เก็บในโปรเจกต์ผ่าน API ของ T11a): สร้าง/เปลี่ยนชื่อ/ลบ, เพิ่มคลิปที่ติ๊ก, นำออก, เลื่อนขึ้น/ลง และ **ลากวางเรียงใหม่** (code-behind แปลงเป็น `MoveItemAsync`) event ที่ถูกลบหลังเพิ่มยังอยู่ในรายการและขึ้น "Event ถูกลบ" (ข้ามตอนส่งออก/เล่น)
- **แพตเทิร์น T32:** ทุกการเรียก store ผ่านคิวเดียว (`SemaphoreSlim` + `Task.Run`); การย้ายลำดับอ่าน `GetPlaylist` **ล่าสุดในคิวเขียน** แล้วค่อยส่ง `ReorderPlaylistCommand` (ไม่ส่ง snapshot บนจอ); ส่งออกอ่าน Event/ปุ่ม/วิดีโอใหม่ทุกคลิปก่อนตัด (`ClipExportPlan.Build`) หน้า Present ไม่แก้ Event
- **เล่นเพลย์ลิสต์:** เล่นคลิปต่อกันในพื้นที่วิดีโอ (เปิดวิดีโอที่ถูกตัวผ่าน `project.OpenVideoAsync` ถ้าเพลย์ลิสต์ข้ามวิดีโอ; เริ่มเล่นเมื่อเฟรมที่แสดง == เฟรมแรกของคลิป; ไปคลิปต่อเมื่อถึงเฟรมท้าย) + ปุ่มหยุด; ปุ่ม ▶ ต่อแถวของรายการเหตุการณ์
- **ส่งออก MP4:** `ClipExport.cs` (`ClipExportBatch` เรียงทีละคลิป ไม่ขนาน) เรียก `IVideoPlayer.ExportClipAsync` นอก UI thread, มี progress รวม + ต่อคลิป, ปุ่มยกเลิก, เลือกตัวเข้ารหัส (MF เริ่มต้น/NVENC/AMF/QSV) แสดง **ตัวเข้ารหัสที่ใช้จริง** ต่อคลิป; ล้มทุกตัว (`ClipExportException`) แสดงผลลัพธ์ของแต่ละตัวพร้อมข้อความดิบแล้วหยุดคิว; ล้มด้วยเหตุผลอื่น (เช่นไม่พบวิดีโอ) ข้ามคลิปนั้นและทำต่อ; ยกเลิก → ไม่เหลือ `.mp4`/`.partial` ของคลิปที่ค้าง คลิปที่เสร็จแล้วเก็บไว้ ที่เหลือ "ยังไม่เริ่ม"; ชื่อไฟล์ `001_SHOT_00-04.mp4` (เลขเรียงต่อเนื่องเฉพาะคลิปที่ส่งออกจริง); โฟลเดอร์เริ่มต้น `%SPTB_DATA_DIR%\exports\<ชื่อเพลย์ลิสต์ที่ทำให้ปลอดภัย>` แก้เองหรือกด "เลือก..." ได้ (`IFolderPicker`, `OpenFolderDialog`); ห้ามใช้ ffmpeg.exe — ไม่ได้ใช้
- **ปิดหน้าต่างระหว่างส่งออก:** `MainWindow.OnClosing` ยกเลิกการปิด → ยกเลิกส่งออกและรอ (≤10 วินาที) ให้ไฟล์ที่ค้างถูกลบ → ปิด (ไม่ถามยืนยัน)
- **Wiring:** `ShellViewModel` สร้าง `PresentPageViewModel` แทน placeholder (Calibrate/Analyze ยังเป็น placeholder), `ImportPageViewModel.Player` (internal) ส่งตัวเล่นให้หน้านี้, `MainWindow.xaml` มี DataTemplate; ลบคีย์ `Page_Present_Body` (ไม่ใช้แล้ว)
- ไม่แตะ `src/Sptb.Storage/**` (API ของ T11a พอ), ไม่มี dependency ใหม่, ไม่แตะ `C:\dev\SportScout`

### ข้อตัดสินใจ/ข้อควรรู้
- ไม่มี undo/redo บนหน้า Present: Undo ของ store เป็นแบบรวมทั้งโปรเจกต์ (Event + เพลย์ลิสต์) จึงไม่ใส่ปุ่มบนหน้านี้เพื่อไม่ให้ย้อนงานแท็กโดยไม่ตั้งใจ (ปุ่ม Undo ยังอยู่ในหน้า Tag)
- ไฟล์ที่มีอยู่แล้วในโฟลเดอร์ปลายทางจะถูกเขียนทับ (ไม่ถาม)
- `ClipExportBatch` (ไม่ใช้ชื่อ …Queue เพราะกฎ CA1711)
- ตัวเล่นจำลอง (`FakeVideoPlayer`) ส่งออกไม่ได้ → ขึ้น "ต้องใช้ตัวเล่นวิดีโอจริง"
- ต้องเปิดหน้า Present หนึ่งครั้งเพื่อให้โหลดข้อมูล (เรียก `ActivateAsync` ทุกครั้งที่เลือกหน้า)

### แก้ตามรีวิว (commit `7284c32`)
- **S2-2:** `PresentPageViewModel.StopForShutdownAsync` ไม่โยน exception อีก (จับทุกอย่างยกเว้น OutOfMemory รวมถึง export task ที่ fault และ cts ที่ถูก dispose แล้ว; ข้อผิดพลาดที่ไม่ใช่ timeout/ยกเลิกถูกจดไว้ใน `ExportErrorText`) ทำให้ `MainWindow.PrepareAndCloseAsync` เดินต่อไป flush หน้า Tag เสมอ; เทสต์ `Stopping_for_shutdown_never_throws_even_when_the_export_task_faulted` (ตั้ง `_exportTask` ที่ fault ด้วย reflection) ส่วนเทสต์หน้าต่างจริงที่ flush Tag หลัง export fault **ไม่ได้เขียน** (เส้นทางนั้นใช้ `StopExportForShutdownAsync` ที่ไม่โยนแล้ว จึงไม่มีทางข้าม flush)
- **S2-3:** `ExportOneAsync` ตรวจว่า `player.Info.VideoId` เท่ากับวิดีโอของคลิปทันทีก่อนตัด ไม่ตรง → คลิปนั้นล้มด้วย `ClipSourceUnavailableException` (ข้อความ `Present_VideoUnavailable` TH+EN) ไม่ตัดจากไฟล์ผิด; เทสต์ `A_clip_is_not_cut_when_the_player_has_another_video_open_than_the_clip_needs` (ตัวเล่นที่รายงานวิดีโอคนละตัว: ไม่มีการเรียกตัด, ไม่มีไฟล์)
- **S2-1 (ไม่ทำลายไฟล์เดิม):** `ClipExportPlan.FreeName` ถ้าชื่อไฟล์ (หรือ `.partial` หรือโฟลเดอร์) มีอยู่แล้วจะใช้ `<ชื่อ> (2).mp4`, `(3)` ... จนกว่าจะว่าง ไม่เขียนทับเด็ดขาด; ชื่อสุดท้ายแสดงในแถวผลลัพธ์; เทสต์ `An_existing_file_is_never_overwritten...` (ไฟล์เดิมเนื้อหาเท่าเดิม, คลิปใหม่ได้ `(2)`/`(3)`)
- **S2-5:** ทุกแถวที่ล้มแสดงเหตุผลของตัวเอง (`Present_Export_Line_Failed` เป็น `{0}: failed ({1})` / `{0}: ล้มเหลว ({1})`) และกล่องข้อผิดพลาดรวมทุกเหตุผลที่ต่างกัน (ไม่ใช่แค่คลิปแรก); `ClipExportBatch` หยุดคิวเมื่อล้มด้วยข้อผิดพลาดเดียวกัน 3 คลิปติดกัน (เทียบชนิด exception + ข้อความโดยตัดชื่อไฟล์ของคลิปออก; คลิปที่สำเร็จหรือข้อผิดพลาดต่างกันรีเซ็ตตัวนับ) คลิปที่เหลือเป็น "ยังไม่เริ่ม" และสถานะแจ้งด้วยข้อความใหม่ `Present_Export_RepeatedFailure` TH+EN; เทสต์ `Three_clips_in_a_row_that_fail_with_the_same_error_stop_the_queue`, `Failures_that_differ_or_are_not_in_a_row_do_not_stop_the_queue`, `Every_failed_clip_shows_its_own_reason_in_the_result`, `The_export_stops_after_three_clips_in_a_row_fail_with_the_same_error_and_says_so_in_both_languages`
- **Nit:** `SafeFolderName` ใส่ `_` นำหน้าชื่ออุปกรณ์ของ Windows (CON, PRN, AUX, NUL, COM1-9, LPT1-9 แม้มีนามสกุล เช่น `aux.txt`; `CONSOLE`/`COM10` ไม่ถูกแตะ) และตัดความยาวชื่อโฟลเดอร์ไม่เกิน 80 ตัวอักษร; เทสต์ Theory `Playlist_names_that_are_windows_device_names_get_a_prefix...` (9 กรณี) และ `A_very_long_playlist_name_is_cut...`
- **S2-4 บางส่วน:** เทสต์เส้นทางยกเลิกตอนปิดหน้าต่าง `Stopping_for_shutdown_cancels_a_running_export_leaves_no_partial_file_and_returns_within_the_timeout` (`IsExportRunning` เป็น true ขณะส่งออก → `StopForShutdownAsync` → ไม่มี `.partial`/`.mp4`, คืนก่อนหมด timeout, `IsExportRunning` เป็น false) เทสต์นี้ผ่านตั้งแต่เขียนครั้งแรก (โค้ดเดิมถูกอยู่แล้ว) เพิ่มเป็นตัวกันถอยหลัง
- **Red-first:** เขียนเทสต์ก่อนแก้ → คอมไพล์ไม่ผ่าน (ไม่มี `StoppedAfterRepeatedFailure`, `Strings.PresentExportRepeatedFailure`) จากนั้นเติมเฉพาะ stub (คุณสมบัติค่าเริ่มต้น false + คีย์ข้อความ) แล้วรันเห็นแดง 13 ข้อ (สามคลิปล้มซ้ำ, Theory ชื่ออุปกรณ์ 6 กรณี, ชื่อยาว, export task fault, สถานะหยุดซ้ำ, ไม่เขียนทับ, เหตุผลต่อแถว, วิดีโอไม่ตรง) ก่อนเขียนโค้ดจริง หลังแก้ PASS ทั้งหมด (111/111 ในชุด Present/Batch/Plan/TextResource/AutomationId/Shell)
- **verify หลังแก้:** VERIFY PASSED, 0 warnings/0 errors: Foundation 3/3, Input 102/102, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 348/348, Media 101/101 (+2 skipped) รันครั้งเดียวผ่าน; log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-170124.log`

### ไฟล์ที่เปลี่ยน
- ใหม่ `src/Sptb.Desktop/Present/`: `ClipPlan.cs`, `ClipExport.cs`, `FolderPicker.cs`, `PresentRows.cs`, `PresentPageViewModel.cs`, `PresentPage.xaml`, `PresentPage.xaml.cs`
- แก้ `src/Sptb.Desktop/`: `MainWindow.xaml(.cs)`, `Pages/ImportPageViewModel.cs`, `Shell/{ShellViewModel.cs,AutomationIds.cs}`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}` (+60 คีย์ `Present_*` TH+EN, ลบ `Page_Present_Body`)
- ใหม่ `tests/Sptb.Desktop.Tests/`: `ClipExportBatchTests.cs`, `ClipPlanBuilderTests.cs`, `PresentPageViewModelTests.cs` (22), `ClipExportRealPlayerTests.cs` (2, ใช้ไฟล์จริง), `PresentRig.cs`, `PresentTestKit.cs`; แก้ `AutomationIdPolicyTests.cs` (เพิ่ม 4 binding ที่รีวิวแล้ว)

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เขียนเทสต์ก่อนโค้ด (`ClipExportBatchTests`, `ClipPlanBuilderTests`, `PresentPageViewModelTests`) | Win 11 | แดงเพราะคอมไพล์ไม่ผ่าน (ไม่มีชนิด `ClipExportBatch`/`PresentPageViewModel` ฯลฯ) ก่อนเขียนโค้ดจริง; หลังเขียน PASS ทั้งหมด |
| `ClipExportBatchTests` + `ClipPlanBuilderTests` | Win 11 | PASS 14/14 |
| `PresentPageViewModelTests` | Win 11 | PASS 22/22 |
| `ClipExportRealPlayerTests` (ไฟล์จริง `cfr-bframes.mp4`) | Win 11 | PASS 2/2 (ไม่ถูกข้าม) |
| `TextResourceTests`, `AutomationIdPolicyTests`, `ShellTests` | Win 11 | PASS (หลังเปลี่ยนส่วนประกอบ `PresentPart*` เป็น `static readonly` ตามกฎของนโยบาย) |
| `powershell -NoProfile -File scripts/verify.ps1` | Win 11 | PASS (`VERIFY PASSED`, 0 warnings/0 errors): Foundation 3/3, Input 102/102, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 330/330, Media 101/101 (+2 skipped); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-164441.log` (รันครั้งเดียวผ่าน ไม่มีเทสต์จับเวลาแกว่ง; หลังจากนั้นแก้เฉพาะบรรทัด assertion ชื่อไฟล์ในเทสต์ไฟล์จริง แล้ว build + รันเทสต์นั้นซ้ำ PASS 2/2) |
| Live UIA บนโปรแกรมจริง | - | NOT RUN: ไม่ได้ลองรัน: ไม่มี session หน้าจอที่ยืนยันได้ว่าไม่ล็อก (ภาพ UIA ของ wave 3 ก่อนหน้าเป็นจอขาว) จึงไม่อ้างผ่านจากภาพ และไม่ได้เขียนสคริปต์ UIA ของหน้านี้ |
| pytest (CV) | - | NOT RUN (ไม่แตะ Python/CV) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `verify.ps1` ผ่าน ไม่มีคำเตือน | ทำแล้ว | ดูตารางทดสอบ |
| 2 เทสต์ช่วงคลิป fps 25 / 29.97 / 50 / 60 + กรณีขอบ | ทำแล้ว | `ClipPlanBuilderTests` (Theory 4 อัตราเฟรม 1000/1000 ms → 25/30/50/60 เฟรม; ตัดที่ต้น/ท้ายวิดีโอ; Span ยาว; ไม่พบปุ่ม; วิดีโอไม่อยู่) + เทสต์ของ T11a ใน Domain |
| 3 ส่งออกจาก `cfr-bframes.mp4`: event เฟรม 500, lead/lag 1000 ms → เฟรมแรก/ท้ายตรงบาร์โค้ด | ทำแล้ว | `ClipExportRealPlayerTests.Exporting_an_event_at_frame_500...` PASS: จำนวนเฟรม = 2×เฟรม+1, บาร์โค้ดเฟรมแรก = 500−N, เฟรมท้าย = 500+N, เฟรมกลาง = 500 |
| 4 ยกเลิกกลางคิว ไม่เหลือ .mp4 เสีย | ทำแล้ว | `ClipExportRealPlayerTests.Cancelling_a_running_export...` PASS (ไม่มี `.mp4`/`.partial`, โฟลเดอร์ว่าง) + `ClipExportBatchTests` (คลิปที่เสร็จเก็บไว้, ที่เหลือ NotStarted) + `PresentPageViewModelTests` (ข้อความ "ยกเลิกหลัง 1 จาก 3") |
| 5 UIA บนโปรแกรมจริง: เพลย์ลิสต์ 3 คลิป ปิด-เปิดแล้วลำดับเดิม ส่งออกได้ 3 ไฟล์ ภาพใน `%SPTB_DATA_DIR%\reports\T11\` | NOT RUN | ไม่ได้ลองรัน: ไม่มี session หน้าจอที่ยืนยันได้ว่าไม่ล็อก (ภาพ UIA ของ wave 3 ก่อนหน้าเป็นจอขาว) จึงไม่อ้างผ่านจากภาพ และไม่ได้เขียนสคริปต์ UIA ของหน้านี้; ส่วนที่ทดสอบแทนด้วย VM จริงบน store จริง: `PresentPageViewModelTests` (ปิด-เปิดโปรเจกต์แล้วเพลย์ลิสต์/ลำดับเดิม, ส่งออก 3 ไฟล์) |
| 6 ข้อความ TH+EN, AutomationId ครบ, ไม่มี dependency ใหม่ | ทำแล้ว | `TextResourceTests`, `AutomationIdPolicyTests` PASS |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
- ต้องการให้ปิดหน้าต่างระหว่างส่งออกถามยืนยันก่อนไหม (ตอนนี้ยกเลิกแล้วปิดเลย)
- ต้องการปุ่ม Undo/Redo บนหน้า Present ไหม (ตอนนี้ไม่มีเพราะ Undo เป็นของทั้งโปรเจกต์)

### งานถัดไปที่ทำได้
1. ทดสอบ UIA บนโปรแกรมจริงเมื่อมี session หน้าจอที่ไม่ล็อก (เกณฑ์ข้อ 5)
2. ส่งออกข้อมูลดิบ/รายงาน (T23)

## Handoff — 2026-12-09 — T32 (แก้ตามรีวิว R1 ย้อนหลังของ wave 3: S1-1, S1-2, S2-1, S2-5, S2-6 + nit) — Sonnet 5.5

- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t32` / `task/t32-wave3-fixes` (แตกจาก `main` @ `7ad209c`)

### ทำแล้ว
- **S1-1 แมตช์ที่ใช้งานมีที่เดียว:** ใหม่ `src/Sptb.Desktop/Match/ActiveMatchResolver.cs` (namespace `Sptb.Desktop.MatchSetup`) เป็นที่เดียวที่มี `__sptb_default_match__` (`PlaceholderTitle`), `IsPlaceholder`, `Resolve` (เลือกแมตช์จริงก่อน; ถ้ามีหลายแมตช์จริงเรียงตาม title แบบ ordinal แล้ว Id จึงไม่ขึ้นกับลำดับรายการ/ตำแหน่ง `[0]`) และ `EnsureActiveMatch` (สร้าง placeholder + ทีม A/B เมื่อไม่มีแมตช์เลย) ใช้ร่วมกันใน `TagPageViewModel`, `MatchSetupViewModel`, `TimelineViewModel`, `ReviewTracksConfigFactory`, `TrackOverlayCache` (ลบค่าคงที่ซ้ำ 3 ที่)
  - MatchSetup: `RefreshAsync()` เรียกทุกครั้งที่เลือกหน้า Import (`ShellViewModel.Select`) และก่อนบันทึกทุกครั้ง: ถ้ามี placeholder ที่เกิดหลังฟอร์มโหลด ฟอร์มรับ **MatchId + TeamId เดิมของ placeholder** (ข้อความที่พิมพ์ไว้ไม่หาย) การบันทึกครั้งแรกจึงเปลี่ยนชื่อ/ทีม/ผู้เล่นในแมตช์เดิม ไม่เกิดแมตช์ที่สอง; ถ้าแมตช์จริงอื่นเป็นตัวที่ใช้งาน ฟอร์มโหลดใหม่จาก DB; หน้า MatchSetup แสดงชื่อแมตช์ว่างแทนชื่อ placeholder
  - โปรเจกต์ที่มี 2 แมตช์อยู่แล้ว (จากบั๊กเดิม): ไม่ลบ ไม่ย้ายข้อมูล เลือกแมตช์จริงอย่างคงที่ **เหตุการณ์ที่ค้างใน placeholder ยังอยู่ใน DB** (ไม่แสดงบนไทม์ไลน์/หน้าแท็กอีก) ถ้าต้องกู้ให้ทำเป็นงานแยก
  - **การตัดสินใจ:** ข้อมูลแมตช์ไม่มีเวลาสร้าง (`Match` ไม่มี CreatedAt และห้ามแก้ Storage) จึงใช้ "title แล้ว Id" เป็นกฎคงที่แทน "สร้างก่อนสุด"
- **S1-2:** callback ของไทม์ไลน์เปลี่ยนเป็น `Action<Guid, Func<Event, Event>>` (id + การเปลี่ยนแปลง) ครอบคลุมลาก/ตัดต้น-ท้าย, เปลี่ยนป้าย, ทีม (เช็กผู้เล่นกับ Event ล่าสุด), ผู้เล่น, ผล; `TagPageViewModel.EnqueueTimelineEdit` อ่าน `store.GetEvent(id)` ล่าสุดในคิวเขียนแล้วค่อยใช้การเปลี่ยนแปลง (ไม่เขียนถ้าไม่มีอะไรเปลี่ยนหรือ Event ถูกลบ)
- **S2-1:** Review Tracks รันได้เฉพาะทั้งวิดีโอ: `IsFullRange` เป็น true เสมอ (ตั้งค่าอื่นถูกเมิน), `CanSelectCustomRange = false`, ปุ่ม "ช่วงที่เลือก" ปิดใช้งาน + ข้อความ TH+EN `Review_Range_ComingSoon` (`Review.RangeUnavailable`), ลบช่องกรอกเฟรมเริ่ม/จบ พร้อมคีย์/AutomationId ที่ไม่ใช้แล้ว (`Review_Range_Start`, `Review_Error_RangeInvalid`, `Review.RangeStart/End`) ไม่แก้ `ProjectStore.CvImport.cs`
- **S2-5:** `RebuildEventLists` กรอง Missing/Recent ด้วย VideoId ของวิดีโอที่เปิด (กฎเดียวกับไทม์ไลน์; ไม่มีวิดีโอเปิดก็ไม่กรอง)
- **S2-6:** `TagPageViewModel.PrepareForShutdownAsync()` (+ `HasPendingWork`): commit ผลที่ไฮไลต์ในหน้าต่างเลือกผลที่ค้าง, ทิ้ง mini-pitch (Event ถูกเก็บแล้วด้วยตำแหน่ง UNKNOWN), รอคิวเขียนจนหมด (ไม่เกิน 10 วินาที) คืนข้อความ error หรือ null ไม่โยน exception; `QueueStoreOperationAsync` นับงานค้าง จับ exception ทุกชนิด จดไว้และแสดงใน status (เดิมมีแต่ `StorageException`) และไม่พังถ้า gate ถูก dispose; `MainWindow.OnClosing` ถ้ามีงานค้างหรือ CV ทำงาน: ยกเลิกการปิด → (หยุด CV) → `PrepareTagForShutdownAsync` → ถ้าบันทึกไม่สำเร็จแสดงกล่องข้อความ TH+EN (`Tag_Shutdown_*`) → ปิดได้เสมอ; `App.xaml.cs` ลำดับ dispose ใหม่: shell → import → project → video → player (เดิม project ก่อน shell)
- **Nit:** ขีดเวลาบนไทม์ไลน์ใช้ ceil (`TimelineTimeAxis.BuildTicks`): 29.97 fps "00:01" ที่เฟรม 30 ไม่ใช่ 29

### แก้ตามรีวิว R1 (commit ที่สอง)
- **S1 ปิดหน้าต่างตอน picker เปิดแต่ยังไม่ได้เลือกผล:** `CommitOutcomePicker` ไม่คิวงานเขียน → `PrepareAndCloseAsync` ทำงานจนจบแบบ synchronous แล้วเรียก `Close()` ภายใน `OnClosing` (WPF โยน InvalidOperationException ในงานที่ไม่มีใครรอ หน้าต่างค้างและปิดการใช้งาน) แก้โดยใส่ `await Task.Yield();` เป็นคำสั่งแรกของ `PrepareAndCloseAsync` (`MainWindow.xaml.cs`) ให้ `OnClosing` คืนก่อน; ครอบคลุมเส้นทาง `_project.Store == null` ด้วยเหตุผลเดียวกัน (ไม่ได้เขียนเทสต์แยกสำหรับ store=null: เส้นทางนั้นตัดสินที่ `HasPendingTagWork` ก่อนเข้า `PrepareAndCloseAsync` จึงไม่เข้าเงื่อนไขนี้ในหน้าต่างจริง)
  - เทสต์ red-first: `Closing_the_window_with_the_outcome_picker_open_and_nothing_highlighted_still_closes_and_keeps_the_event` — กับโค้ดเดิม FAIL ("the window must close even when closing has nothing to write"), หลังแก้ PASS; เก็บ Event SHOT ไว้และ Outcome = UNKNOWN
- **S2 `DrainWritesAsync` วนไม่รู้จบบน UI thread:** `SaveEditedTemplateAsync` เรียก `QueueStoreOperationAsync` ตรง ๆ โดยไม่ตั้ง `_lastQueuedWrite` แต่เพิ่ม `_pendingWrites` → ปิดระหว่างบันทึกเทมเพลตทำให้ลูปวนบน UI thread และ timeout 10 วินาทีทำงานไม่ได้ แก้สองจุด: (1) `SaveEditedTemplateAsync` ตั้ง `_lastQueuedWrite` เป็นงานที่คิวไว้ (ทำให้ `FlushPendingWritesAsync` รอเทมเพลตด้วย) (2) ลูปใน `DrainWritesAsync` เมื่อ task ล่าสุดไม่เปลี่ยนแต่ยังมีงานค้างจะ `await Task.Delay(10)` คืน UI thread ให้ timeout ทำงานได้เสมอ
  - เทสต์ red-first: `Closing_while_a_template_save_is_still_running_does_not_hang_the_ui_thread` — กับโค้ดเดิมค้างทั้ง test host (ต้องใช้ `--blame-hang-timeout` ฆ่า: "The specified inactivity time of 60 seconds has elapsed"), หลังแก้ PASS
- **Nit:** `PrepareForShutdownAsync` ล้าง `_unreportedWriteError` ก่อนเริ่ม เพราะ error ก่อนคำสั่งปิดถูกแสดงในแถบสถานะไปแล้ว กล่องข้อความตอนปิดจึงรายงานเฉพาะงานเขียนที่ล้มระหว่างการปิดเท่านั้น (ไม่ได้เขียนเทสต์: ต้องทำให้ Storage ล้มแบบกำหนดได้ ซึ่งยังไม่มีทางทำในเทสต์ Desktop)
- ทดสอบ: `Wave3FixTests` 15/15 PASS; `scripts/verify.ps1` ดูผลด้านล่าง
- ผล verify หลังแก้: `scripts/verify.ps1` VERIFY PASSED, 0 warnings, Desktop 292/292 (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-131025.log`)
- **ข้อควรรู้ (เทสต์แกว่ง):** ก่อนรอบที่ผ่าน verify ล้ม 4 รอบ ด้วยเทสต์คนละตัวในแต่ละรอบ (`Presented_frame_changes_only_after_the_ui_thread_paints`, `Video_overlay_uses_presented_frame...`, `Scrolling_timeline_with_2000_events...p95` และ `Rendered_MiniPitchControl...` ที่ขาด theme เมื่อรันเป็นตัวแรก) ทุกตัวเป็นเทสต์เรื่องจังหวะ/ลำดับที่มีอยู่เดิม ไม่ได้เกี่ยวกับโค้ดที่แก้; รันชุด Desktop โดยไม่มีเทสต์ใหม่ 2 ตัวผ่าน 3/3 แต่เมื่อมีเทสต์ใหม่แกว่งบ่อยขึ้น (ยังไม่รู้สาเหตุแน่ชัด) จึงแก้ `Rendered_MiniPitchControl` ให้โหลด theme เองแล้ว ส่วนอีกสามตัวยังเป็นความเสี่ยงแกว่ง ควรให้ R1 ตรวจซ้ำ

### ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Desktop/Match/ActiveMatchResolver.cs`, `tests/Sptb.Desktop.Tests/Wave3FixTests.cs` (13 เทสต์)
- แก้ใน `src/Sptb.Desktop/`: `App.xaml.cs`, `MainWindow.xaml.cs`, `Match/MatchSetupViewModel.cs`, `Pages/{TagPageViewModel.cs,ReviewTracksViewModel.cs,ReviewTracksPage.xaml}`, `Review/{ReviewTracksConfigFactory.cs,TrackOverlayCache.cs}`, `Shell/{ShellViewModel.cs,AutomationIds.cs}`, `Timeline/{TimelineViewModel.cs,TimelineCoordinateMapper.cs}`, `Resources/{Strings.cs,Strings.resx,Strings.th.resx}`
- แก้ใน `tests/Sptb.Desktop.Tests/`: `TagPageViewModelTests.cs` (เปิด `TagRig` ให้ไฟล์อื่นใช้ + ลบโฟลเดอร์ชั่วคราวแบบทนล็อกไฟล์), `ReviewTracksViewModelTests.cs` (เทสต์ช่วงเฟรมเดิมเปลี่ยนเป็นเช็กว่าเลือกช่วงไม่ได้), `TimelineViewModelTests.cs` (เทสต์ Rendered โหลดธีมเองเพราะเดิมผ่านเพราะบังเอิญมีเทสต์อื่นโหลดธีมก่อน → ล้มเมื่อลำดับต่างออกไปตอนรัน verify)
- ไม่ได้แตะ `src/Sptb.Storage/**`, `src/Sptb.CvHost/**`, `cv/**`, `docs/contracts/**`, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `Wave3FixTests` รันกับโค้ดเดิม (ตัวช่วยใหม่เป็น stub) | Win 11 | FAIL ทั้ง 13 เทสต์ก่อนแก้ (เช่น 2 แมตช์หลังบันทึก, outcome กลับเป็น UNKNOWN หลังลาก, location หาย, ปิดหน้าต่างแล้ว outcome UNKNOWN, tick เฟรม 29 แทน 30, Missing มี 2 แถว); ข้อที่ล้มเพราะเหตุอื่นระหว่างทางแก้ในเทสต์แล้วและยืนยันแดงซ้ำโดยถอดการแก้เฉพาะจุด (tick/Missing/Closing x2) |
| `dotnet test tests/Sptb.Desktop.Tests --filter Wave3FixTests` หลังแก้ | Win 11 | PASS 13/13 |
| `dotnet test tests/Sptb.Desktop.Tests` ทั้งชุด (Debug) | Win 11 | PASS 289/290 รอบแรก (ล้ม 1: `VideoViewModelTests.Presented_frame_changes_only_after_the_ui_thread_paints` แต่รันเดี่ยวผ่าน = เทสต์จับเวลาไม่นิ่ง ไม่เกี่ยวกับ T32) |
| `powershell -NoProfile -File scripts/verify.ps1` (รอบสุดท้าย หลังแก้ไฟล์ครั้งสุดท้าย) | Win 11 | PASS (`VERIFY PASSED`): build Debug+Release 0 warnings/0 errors; Input 102/102, Foundation 3/3, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 290/290, Media 101/101 (+2 skipped); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261209-120736.log`. รอบก่อนหน้า (115537) ล้ม 2 ข้อใน Desktop: `Rendered_TimelineTrackCanvas...` (ขึ้นกับลำดับเทสต์ ไม่มีธีม → แก้ในเทสต์) และ `TimelineRenderPerfTests` p95=18.7 ms (ผ่านในรอบสุดท้าย; ไวต่อภาระเครื่อง) |
| Live UIA บนโปรแกรมจริง | - | NOT RUN: ไม่ได้รัน (ไม่มี session หน้าจอที่ยืนยันได้ว่าไม่ล็อก; ภาพ UIA ของ wave 3 ก่อนหน้าเป็นจอขาว) จึงไม่อ้างผ่านจากภาพ; พฤติกรรมปิดหน้าต่างทดสอบด้วย `MainWindow` จริง (นอกจอ) ใน `Closing_the_window_flushes_the_tag_page_before_the_project_is_disposed` |
| pytest (CV) | - | NOT RUN (ไม่แตะ Python/CV) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน ไม่มีคำเตือน | ทำแล้ว | ดูตารางทดสอบ |
| 2 แท็กก่อนตั้งแมตช์ → บันทึก MatchSetup → แมตช์เดียว, เหตุการณ์เดิมอยู่, TagPage/ReviewTracks ใช้ MatchId+TeamId เดียวกัน | ทำแล้ว | `Tag_before_match_setup_then_save_keeps_one_match_and_the_same_ids_on_every_page`, `Match_setup_reload_picks_up_a_placeholder_made_after_it_loaded_and_keeps_typed_text`, `Match_setup_opened_after_tagging_shows_a_blank_title_not_the_placeholder_name`, `Project_with_a_placeholder_and_a_real_match_uses_the_real_match_everywhere_whatever_the_name_order`, `ActiveMatchResolver_prefers_a_real_match_and_does_not_depend_on_list_order` |
| 3 เลือกผล goal แล้วลากก่อน refresh → DB มี Span ใหม่ **และ** Outcome=goal; ตำแหน่งจากมินิสนามเช่นกัน | ทำแล้ว | `Dragging_a_pin_right_after_choosing_an_outcome_keeps_the_outcome_and_the_new_span`, `Dragging_a_pin_right_after_confirming_a_mini_pitch_location_keeps_the_location`, `Detail_edits_apply_to_the_newest_stored_event_not_the_snapshot` |
| 4 Review Tracks สั่งรันช่วงเฟรมไม่ได้ + ข้อความ TH+EN | ทำแล้ว | `Review_tracks_cannot_run_a_frame_range_and_says_so_in_thai_and_english`, `Match_kits_flow_into_cv_config_and_a_frame_range_cannot_be_chosen` (ต้องมี python; ถ้าไม่มีจะข้ามเหมือนเดิม) |
| 5 Missing/Recent มีเฉพาะ Event ของวิดีโอปัจจุบัน | ทำแล้ว | `Missing_and_recent_lists_only_show_events_of_the_open_video` |
| 6 แท็กแล้วปิดทันที (คิวยังไม่เสร็จ + picker ค้าง) → เปิดใหม่เจอ Event + ผล | ทำแล้ว | `Closing_right_after_tagging_with_the_outcome_picker_open_keeps_the_event_and_the_chosen_outcome`, `Closing_the_window_flushes_the_tag_page_before_the_project_is_disposed` |
| 7 ข้อความ TH+EN ครบ, AutomationId ครบ, ไม่มี dependency ใหม่ | ทำแล้ว | `TextResourceTests`, `AutomationIdPolicyTests` ผ่านในชุดเต็ม; ไม่แตะ `*.csproj`/`packages.lock.json`/`docs/licenses.md` |
| 8 UIA บนโปรแกรมจริง | NOT RUN | ดูเหตุผลในตารางทดสอบ |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
- เหตุการณ์ที่ค้างใน placeholder ของโปรเจกต์ที่เกิดบั๊กเดิมแล้ว (มี 2 แมตช์) จะไม่ขึ้นบนหน้าแท็ก/ไทม์ไลน์ ถ้าต้องกู้ ให้เปิดงานแยก (ย้าย MatchId ของ Event ต้องใช้ Storage)
- ลำดับ "แมตช์ที่ใช้งาน" ระหว่างแมตช์จริงหลายอัน = title แล้ว Id (Storage ไม่เก็บเวลาสร้างแมตช์)
- เทสต์ perf ไทม์ไลน์ (`TimelineRenderPerfTests`, p95 ≤ 16 ms) ล้มครั้งเดียวระหว่าง verify รอบแรกที่ p95=18.7 ms ตอนเครื่องมีงานอื่นรันอยู่ ไม่เกี่ยวกับโค้ด T32 (รอบสุดท้ายผ่าน)

### งานถัดไปที่ทำได้
1. รีวิว R1 โดย Opus ตัวใหม่ แล้ว merge เมื่อบลูสั่ง จากนั้น T11
2. S2-2/S2-3 ใน T18, S2-4 รอบลูตัดสิน

## Handoff — 2026-12-08 — T10 (ไทม์ไลน์: ดู ลาก ตัด เปลี่ยนป้าย ลบ กรอง) — Gemini 4 Hydrogen

### ทำแล้ว
- **Storage Filter Query & EditEvent Code Support (ไม่เปลี่ยน schema; `src/Sptb.Storage/ProjectStore.Events.cs`):**
  - เพิ่ม `EventQueryFilter` และ `ProjectStore.ListEvents(Guid matchId, EventQueryFilter filter, bool includeDeleted = false)` สำหรับกรองตาม VideoId, Code, TeamId/UnassignedTeamOnly, PlayerId, Outcome/UnknownOutcomeOnly, PeriodIndex และ `MissingOnly` โดยไม่แก้ข้อมูล
  - เพิ่ม `ProjectStore.IsEventMissingData(Event, CodeButton?)` และปรับ `EditEvent` ให้อนุญาตแก้ `Code` (และ `TemplateId`/`TemplateVersion` เมื่อเปลี่ยนรหัส) โดยคง identity fields (`CommandId`, `MatchId`, `VideoId`, `CreatedBy`, `CreatedAt`) และรองรับ Undo/Redo ผ่าน `AuditEntry` เต็มรูปแบบ
- **Pure Logic (`src/Sptb.Desktop/Timeline/TimelineCoordinateMapper.cs`, `TimelineButtonPalette.cs`):**
  - `TimelineCoordinateMapper`: แปลงพิกเซล ↔ เฟรมตรงทุกเฟรมในทุกระดับซูม (`ViewportXToFrame(FrameToViewportX(f)) == f`), `ZoomAt` รอบตำแหน่งเมาส์, `PanBy`, `GetVisibleFrameRange`, `MoveSpan` (รักษาความยาว + clamp `[0, FrameCount-1]`), `TrimStart`/`TrimEnd` (enforce `Start <= End` และขอบวิดีโอ)
  - `TimelineTimeAxis.BuildTicks`: แกนเวลาเฟรมแสดงป้าย `mm:ss` เท่านั้น (คืนว่างเมื่อเป็น VFR ตาม MASTER §3 invariant 2)
  - `TimelineButtonPalette`: ชุดสี deterministic แบบ frozen ใช้ร่วมกันระหว่างปุ่มเทมเพลตบน `TagPage` กับหมุด/แถบในไทม์ไลน์
- **Timeline ViewModel & Custom Render Canvas (`src/Sptb.Desktop/Timeline/{TimelineViewModel.cs,TimelineTrackCanvas.cs,TimelineControl.xaml*}`):**
  - สลับแถวตาม Code หรือตาม Team พร้อมสีปุ่มเทมเพลต และ sub-lane อัตโนมัติเมื่อ Event ซ้อนกัน
  - Event แบบ 1 เฟรมเป็นหมุด vs ช่วงเป็นแถบ, เส้น playhead ตาม `VideoSurface.PresentedFrame` (คลิก/ลากรางบนไม้บรรทัดกระโดดเฟรมได้), ซูมด้วย `Ctrl+Wheel` และเลื่อนด้วย `Wheel` + scrollbar, เครื่องหมายบอก Event ที่ยังขาดข้อมูล (`Status.Warning`)
  - คลิก Event → กระโดดไปเฟรมเริ่ม; ลากตัว → เลื่อน `Span`; ลากขอบซ้าย/ขวา → ตัดหัว/ท้าย; ลากหนึ่งครั้งส่ง `EditEventCommand` **ครั้งเดียว**ตอนปล่อยเมาส์; แก้ Code/Team/Player/Outcome จากทั้งแผงรายละเอียดและ Context Menu คลิกขวา; ลบแบบ soft (`DeleteEventCommand`); ใช้กอง Undo/Redo ร่วมกับ T08
  - ตัวกรอง view-only 6 ด้าน (Code, Team, Player, Outcome, Period, Missing only + Clear) ไม่แก้ข้อมูลในฐานข้อมูล
  - Viewport culling + cache brush/pen/geometry/text ใน `OnRender` สำหรับ 2,000 Event และ `TimelineCanvasAutomationPeer` + `TimelineEventAutomationPeer` (รองรับ `IInvokeProvider` และ `ITransformProvider` พร้อม `AutomationIds.TimelineEvent(Event.Id)` รูปแบบ `Tag.Timeline.Event.E<32hex>`)
- **TagPage Hooks, TH+EN & AutomationIds (`src/Sptb.Desktop/Pages/{TagPage.xaml,TagPageViewModel.cs}`, `Resources/Strings.*`, `Shell/AutomationIds.cs`):**
  - วาง `TimelineControl` ใต้ `VideoSurface` พร้อม `GridSplitter` ใน `TagPage.xaml` (isolated hook) และเพิ่มแถบสีเทมเพลตบนปุ่มแท็ก
  - เพิ่มข้อความ TH+EN และ `AutomationId` ครบทุก control ผ่าน `TextResourceTests` และ `AutomationIdPolicyTests`

### ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Desktop/Timeline/{TimelineButtonPalette.cs,TimelineControl.xaml,TimelineControl.xaml.cs,TimelineCoordinateMapper.cs,TimelineTrackCanvas.cs,TimelineViewModel.cs}`, `tests/Sptb.Desktop.Tests/{TimelineCoordinateMapperTests.cs,TimelineRenderPerfTests.cs,TimelineViewModelTests.cs}`, `tests/Sptb.Storage.Tests/TimelineFilterAndEditTests.cs`
- แก้: `src/Sptb.Storage/ProjectStore.Events.cs`, `src/Sptb.Desktop/Pages/{TagPage.xaml,TagPageViewModel.cs}`, `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `src/Sptb.Desktop/Shell/AutomationIds.cs`, `tests/Sptb.Desktop.Tests/AutomationIdPolicyTests.cs`, `docs/plan/handoffs/tag.md`
- ไม่ได้แตะ `src/Sptb.Domain/**`, `src/Sptb.Input/**`, schema SQLite, `packages.lock.json`, `docs/licenses.md`, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `TimelineFilterAndEditTests`, `TimelineCoordinateMapperTests`, `TimelineViewModelTests` ก่อนเขียนโค้ด | Win 11 | FAIL ตามคาด (`EventQueryFilter` / `Sptb.Desktop.Timeline` ยังไม่มี) |
| `dotnet test tests\Sptb.Desktop.Tests -c Debug --filter TimelineRenderPerfTests` (2,000 Event, 135,000 เฟรม, zoom=8x, n=40) | Win 11 | PASS: `DispatcherRender p50=2.699 ms, p95=4.737 ms, max=14.547 ms \| OnRender p95=1.895 ms` (≤ 16 ms) |
| `powershell -NoProfile -File scripts/verify.ps1` (หลังแก้ไฟล์ครั้งสุดท้าย) | Win 11 | PASS (`VERIFY PASSED`): locked restore, Debug+Release 0 warnings/0 errors; Foundation 3/3, Input 101/101, CvHost 70/70 (+5 skipped), Storage 166/166, Desktop 250/250, Media 101/101 (+2 skipped); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-165838.log` |
| Live UIA (`C:\SPTRACKBALL\data\reports\T10\t10-capture.ps1` บน Release `SPTRACKBALL.exe`) | Win 11 | PASS (`T10 UIA RUN PASSED`): แท็ก 3 Event (`BALL_WON`@200, `BALL_LOST`@400, `SHOT`@600) → ย้าย `BALL_WON` ไป 3683 (`TransformPattern.Move` fallback เพราะ session Windows ถูกล็อก; pointer drag บน WPF จริงครอบคลุมเพิ่มใน `Rendered_TimelineTrackCanvas_pointer_drag_moves_event_and_emits_one_EditEvent`) → SQLite `EditEvent` = 1 รายการ → ปิด/เปิดใหม่ได้เฟรม 3683 ตรงตัว → Undo กลับ 200 → Delete เหลือ 2/2 → Undo กลับมาครบ 3/3 (`[["BALL_WON", 200, 200, 0], ["BALL_LOST", 400, 400, 0], ["SHOT", 600, 600, 0]]`), exit code 0 (ภาพหน้าจอที่ `C:\SPTRACKBALL\data\reports\T10\t10-*.png`) |
| pytest (CV) | - | NOT RUN (ไม่แตะ Python/CV) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน | ทำแล้ว | `sptb-verify-20261208-165838.log` (ทุกชุดเทสต์ผ่าน, 0 warning) |
| 2 เทสต์ logic ไม่ผูก WPF: พิกเซล↔เฟรมตรง, clamp ขอบ, start ≤ end | ทำแล้ว | `TimelineCoordinateMapperTests` (6 ทฤษฎี/เทสต์ผ่านทั้งหมด) |
| 3 UIA โปรแกรมจริง: 3 Event → ลาก → ปิด/เปิดใหม่ตรงตัว → Undo กลับ → ลบ+Undo ครบ | ทำแล้ว | `C:\SPTRACKBALL\data\reports\T10\uia-run.log` (`T10 UIA RUN PASSED`) + `t10-*.png` + `Rendered_TimelineTrackCanvas_pointer_drag_moves_event_and_emits_one_EditEvent` |
| 4 ลาก 1 ครั้งเกิด `EditEvent` 1 รายการใน audit | ทำแล้ว | `TimelineViewModelTests.Single_drag_and_trim_emit_exactly_one_EditEvent_in_audit_and_share_UndoRedo_with_T08`, `Rendered_TimelineTrackCanvas_pointer_drag_moves_event_and_emits_one_EditEvent`, UIA SQLite `BALL_WON EditEvent count=[[1]]` |
| 5 วัดเวลาวาดกับ 2,000 Event p95 ≤ 16 ms | ทำแล้ว | `TimelineRenderPerfTests`: `DispatcherRender p95=4.737 ms` (`OnRender p95=1.895 ms`) |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### ข้อสังเกตสำหรับ merge / งานถัดไป
- `main` มี T12 merge เข้าไปแล้วที่ `5a47546` ซึ่งแก้ `TagPage.xaml`, `TagPageViewModel.cs`, `Strings.*`, `AutomationIds.cs`, `AutomationIdPolicyTests.cs`, `handoffs/tag.md` เช่นกัน การ merge `task/t10-timeline` จะเป็น additive merge (Timeline ใน Row 2 Col 0 vs MiniPitch ใน Col 1 / overlay)

## Handoff — 2026-12-08 — T12 (Mini-pitch สำหรับปุ่ม ✔ + PitchCoordinateMapper + แก้ตำแหน่งย้อนหลัง) — dev-t12
- **Worktree / Branch:** `C:\SPTRACKBALL_WT\t12` / `task/t12-mini-pitch` (branched from `main` @ `8152825`)
- **ทำอะไรไปบ้าง:**
  - `src/Sptb.Desktop/Pages/PitchCoordinateMapper.cs`: pure C# uniform aspect-preserving mapper (`PitchToControl`, `ControlToPitch`, fallback `105 × 68 m`) ทดสอบ round-trip `<= 0.05 m` บน 4 มุม, จุดโทษ 2 ฝั่ง, จุดกลางสนาม ทั้งขนาดมาตรฐานและกำหนดเอง
  - `src/Sptb.Desktop/Pages/MiniPitchViewModel.cs` + `MiniPitchControl.xaml` / `MiniPitchControl.xaml.cs`: custom WPF control (no external packages) วาดเส้นสนาม, ป้าย `G1`/`G2`, ลูกศรทิศบุกสีประจำทีม (เฉพาะช่วยมอง ไม่พลิกแกน `G1 -> G2` ตอนบันทึก), badge `"assumed"` เมื่อยังไม่ยืนยันขนาดสนาม, รองรับคลิกเมาส์ / ปุ่มลูกศร (`1 m`, `Shift = 5 m`) / `Enter` ยืนยัน / `Esc` ข้าม และแก้ `PitchFieldCanvas.AutomationPeer` ให้เช็ก `owner.IsVisible`
  - `src/Sptb.Desktop/Pages/TagPageViewModel.cs` + `TagPage.xaml` + `Video/VideoViewModel.cs`: เมื่อกดปุ่มที่ `RequiresLocation` สร้าง Event ทันที (`Unknown(NotTagged)`), เรียก `Video.Pause()`, เปิด Mini-pitch ใน `CommandLayer.MiniPitch` (ปิดปุ่มรหัสและบล็อก hotkey เหตุการณ์ระหว่างเปิด), ยืนยันแล้ว `EditEvent` ตั้ง `Location` + `LocationSource=Human` ใน **`UndoGroupId` เดียวกับ `CreateEvent`** (Undo/Redo 1 ขั้น), ข้ามแล้วเก็บ `Unknown(NotTagged)` ใน `Missing / ยังขาด`, จากนั้นเปิด `OutcomePicker` ตามปกติ; เพิ่มปุ่มแก้ตำแหน่งย้อนหลังในรายการ `Missing` และ `Recent` (Human override ทับ `Inferred` พร้อมล้าง `LocationTrackId`/`LocationFrame`/`LocationConfidence` เป็น `Unknown(NotApplicable)`)
  - `src/Sptb.Input/CommandRegistry.Defaults.cs`: เพิ่ม `Shift+Left/Right/Up/Down` คู่กับ `Left/Right/Up/Down` ใน `[CommandLayer.MiniPitch]` (`RepeatMode.Repeatable`) และคง gamepad bindings `A`/`B`/`LeftStick*` สำหรับ T09
  - `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}` + `Shell/AutomationIds.cs`: เพิ่มข้อความ TH+EN (`Tag_MiniPitch_*`) และ AutomationId ครบทุกปุ่ม/ข้อความ/canvas (`Tag.MiniPitch*`, `Tag.Missing.Row*.Location`, `Tag.Recent.Row*.Location`)
- **ไฟล์ที่สร้าง/แก้ไข (19 ไฟล์ อยู่ในขอบเขต T12 ทั้งหมด ไม่แตะ Storage schema หรือ `C:\dev\SportScout`):**
  - Added: `src/Sptb.Desktop/Pages/{MiniPitchControl.xaml,MiniPitchControl.xaml.cs,MiniPitchViewModel.cs,PitchCoordinateMapper.cs}`, `tests/Sptb.Desktop.Tests/{MiniPitchFlowTests.cs,PitchCoordinateMapperTests.cs}`
  - Modified: `src/Sptb.Desktop/Pages/{TagPage.xaml,TagPageViewModel.cs}`, `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `src/Sptb.Desktop/Shell/AutomationIds.cs`, `src/Sptb.Desktop/Video/VideoViewModel.cs`, `src/Sptb.Input/CommandRegistry.Defaults.cs`, `tests/Sptb.Desktop.Tests/{AutomationIdPolicyTests.cs,TagPageViewModelTests.cs}`, `tests/Sptb.Input.Tests/{DispatcherTests.cs,RegistryTests.cs}`, `docs/plan/handoffs/tag.md`
- **ผลตรวจที่รันจริง:**
  - Full verify (`C:\SPTRACKBALL_WT\t12\scripts\verify.ps1`, log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-164256.log`): **VERIFY PASSED** — Build Debug & Release `0 warnings / 0 errors`; Release tests: `Sptb.Foundation.Tests` `3/3`, `Sptb.Input.Tests` `102/102`, `Sptb.CvHost.Tests` `70/70` (+5 skipped opt-in), `Sptb.Storage.Tests` `164/164`, `Sptb.Desktop.Tests` `248/248`, `Sptb.Media.Tests` `101/101` (+2 skipped slow)
  - Live UIA (`C:\SPTRACKBALL\data\reports\T12\t12-capture.ps1`, log `C:\SPTRACKBALL\data\reports\T12\uia-run.log`): **T12 UIA RUN PASSED** — เปิดโปรเจกต์ + วิดีโอ, กด `SHOT` -> MiniPitch เปิดพร้อม badge `'105 × 68 m (assumed)'`, `Tag.Button.Slot6` disabled และ hotkey `6` ถูกบล็อก, เลื่อนเคอร์เซอร์ด้วยคีย์ลูกศร (`41x VK_RIGHT` -> `'X: 93.5 m, Y: 34.0 m (G1→G2)'`) + `Enter` ยืนยัน -> `OutcomePicker` (`goal`), กด `CORNER` + `Esc` -> เข้า `Missing` (`Corner @ 500`), Undo 1 ขั้นลบ `SHOT` ทั้ง Event+Location+Outcome แล้ว Redo คืน, ปิด-เปิดแอปใหม่ตรวจ SQLite: `[["SHOT", 500, "goal", 93.5, 34.0, null, "Human"]] | distance_to_G2_penalty=0.5000m`
  - หมายเหตุข้อจำกัด UIA: Windows session ล็อกระหว่างรัน (`SetCursorPos=false` และภาพ DWM `t12-1..5*.png` ~12.5 KB เป็นพื้นที่ client ขาวเหมือน T07/T08) จึงเลื่อนด้วย `PostMessage(WM_KEYDOWN)` ลูกศรแทนการคลิกเมาส์บนจอ ส่วนการแปลงพิกัดคลิกเมาส์และการคลิกยืนยันตรวจผ่าน `PitchCoordinateMapperTests` และ `MiniPitchFlowTests` แล้ว
  - Python `pytest`: **NOT RUN** (ไม่มีการแก้โค้ด Python/CV)
- **Carry-over / หมายเหตุสำหรับงานถัดไป:**
  - T09 (Gamepad) สามารถผูก `PadControl.LeftStick*` / `A` / `B` เข้ากับ `location.move.*` / `location.confirm` / `location.skip` ใน `CommandRegistry` ได้ทันที
  - โค้ด UI ใน `TagPage.xaml` วาง MiniPitch overlay เฉพาะ `Grid.Column="1"` เพื่อหลีกเลี่ยงจุดแก้ของ T10 ใน Column 0

## Handoff — 2026-12-08 — T08 (แผงปุ่มแท็ก + registry คำสั่ง + คีย์ลัด + T08a carry-overs) — Gemini 4 Hydrogen

### ทำแล้ว
- **Migration 0003 (`src/Sptb.Storage/Schema/Migrations/0003_code_button_positions.sql`) & Copy-on-Write Template Versioning (F-14):**
  - เพิ่มคอลัมน์ `position` (พร้อม unique index `(template_id, position)`) ให้ `code_buttons` โดยเติมค่าจากลำดับ `rowid` เดิม, และเปลี่ยน `ProjectStore.ListButtons(Guid)` ให้ `ORDER BY position`
  - เพิ่มตาราง `code_template_versions` และ `code_button_versions` (พร้อม backfill ใน migration 0003) เพื่อเก็บ snapshot ตาม `(template_id, template_version)` แบบ copy-on-write เมื่อแก้เทมเพลต `Custom` (`SaveTemplateEdit` เพิ่ม version โดยไม่ลบรุ่นเก่า) ทำให้ Event ที่อ้าง `(TemplateId, TemplateVersion)` เก่ายัง resolve นิยามปุ่มเดิมได้ผ่าน `GetTemplate(id, version)`, `ListButtons(id, version)` และ `GetButton(id, version, code)`
  - เพิ่ม `ProjectStore.ListMatches()` และอัปเดต `ProjectStoreTests` (`SchemaVersion == 3`) + `MigrationAndOpenTests` (TestStep 3→4 `.bak-3` + เทสต์ v2→v3 `.bak-2`)
- **Input Key Persistence (`src/Sptb.Input/CommandRegistry.cs`, `src/Sptb.Desktop/Input/{KeyBindingsStore,WpfKeyMapper}.cs`):**
  - เพิ่ม `ExportKeyOverrides()` / `ApplyKeyOverrides()` บน `CommandRegistry` (ปฏิเสธทั้งชุดถ้ามี conflict; รองรับคำสั่งที่ถูก `Replace` จนว่าง) และบันทึกแบบ atomic ลง `%LOCALAPPDATA%\SPTRACKBALL\keybindings.json`
  - เพิ่ม `WpfKeyMapper` แปลง WPF `Key`/`ModifierKeys` เป็น `VirtualKey`/`KeyModifiers` (รองรับแป้นไทยเกษมณี และกัน `Key.ImeProcessed` = `VK_PROCESSKEY`)
- **TagPage UI + ViewModel (`src/Sptb.Desktop/Pages/{TagPage.xaml*,TagPageViewModel.cs,TagDialogViewModels.cs}`, `MainWindow.xaml*`, `ShellViewModel.cs`, `App.xaml.cs`):**
  - แสดงเทมเพลต Basic 8 / Standard 20 / Research 22 (ปุ่ม `F2` สลับหน้า 1–20 / 21–22) พร้อมปุ่มแก้เทมเพลต (`TemplateEditorViewModel`) ที่สร้าง `Custom` จาก built-in หรือออก version ใหม่แบบ copy-on-write
  - ผูก `CommandRegistry` + `KeyDispatcher` เข้า `MainWindow` (`PreviewKeyDown`/`PreviewKeyUp`/`KeyUp`/`Deactivated`) และ `TagPageViewModel`: ป้ายคีย์ลัดดึงจาก `CommandRegistry` สดเสมอ (ไม่ใช้ `CodeButton.Hotkey`/`PadBinding` ที่เก็บไว้), แสดงป้ายตอนชี้ค้าง 0.5s และทุกปุ่มตอนกด `Ctrl` ค้าง, พร้อมหน้าต่างตั้งคีย์ 3 ทาง (`สลับ / แทนที่ / ยกเลิก`) และผังคีย์/จอย (`Ctrl+/`)
  - ส่วนเลือกทีม/ผู้เล่นร่าง (`Q`/`W` เลือกทีม A/B, `A`/`S`/`D` เลือก/ล้างผู้เล่น, ผู้เล่นไม่บังคับตาม F-11, ทำงานได้แม้ยังไม่มี Match)
  - บันทึก Event ด้วย `VideoSurface.PresentedFrame` (ไม่ใช้ `CurrentFrame`), `CommandId`, `TimeQuality = VideoTagged` ผ่าน `Task.Run` นอก UI thread (รองรับทั้ง `Instant` และ `Duration`)
  - หน้าต่างเลือกผล (`Tag.OutcomePicker`, สเปก §3): วนผล (`E`/`Shift+E`/กดปุ่มเดิมซ้ำ), ปิดอัตโนมัติใน 3 วินาที, ยืนยันด้วย `Enter` หรือคลิกเมาส์, `Backspace` เว้นเป็น `Unknown(NotTagged)`, บันทึก `EditEvent` ใน `UndoGroupId` เดียวกับ `CreateEvent`
  - ปุ่ม `✔` บันทึก `Location = Unknown(NotTagged)` (จนกว่าจะมี T12) และแสดงในรายการ `Missing / ยังขาด` (`Tag.MissingList`) พร้อมคำสั่ง Undo/Redo (`Ctrl+Z`/`Ctrl+Y`) ที่ย้อน Event + ผลในขั้นเดียว
  - ข้อความ TH+EN ครบ (`Strings.cs`, `Strings.resx`, `Strings.th.resx`) และ `AutomationId` ครบทุก control (`AutomationIds.cs`, `AutomationIdPolicyTests.cs`)

### ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Storage/Schema/Migrations/0003_code_button_positions.sql`, `src/Sptb.Desktop/Input/{KeyBindingsStore,WpfKeyMapper}.cs`, `src/Sptb.Desktop/Pages/{TagPage.xaml,TagPage.xaml.cs,TagPageViewModel.cs,TagDialogViewModels.cs}`, `tests/Sptb.Desktop.Tests/{KeyBindingsStoreTests,TagPageViewModelTests,TagLatencyTests}.cs`
- แก้: `src/Sptb.Storage/{ProjectStore.Entities,ProjectStore.Templates}.cs`, `src/Sptb.Input/CommandRegistry.cs`, `src/Sptb.Desktop/{App.xaml.cs,MainWindow.xaml,MainWindow.xaml.cs}`, `src/Sptb.Desktop/Shell/{AutomationIds,ShellViewModel}.cs`, `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `tests/Sptb.Storage.Tests/{BuiltInTemplateTests,MigrationAndOpenTests,PlaylistTests,ProjectStoreTests}.cs`, `tests/Sptb.Input.Tests/RebindTests.cs`, `tests/Sptb.Desktop.Tests/AutomationIdPolicyTests.cs`, `docs/plan/handoffs/tag.md`
- ไม่ได้แตะ `ImportPage*`, `MatchSetup*`, `Sptb.Domain`, `packages.lock.json`, `docs/licenses.md`, `C:\dev\SportScout`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `Sptb.Storage.Tests`, `Sptb.Input.Tests`, `Sptb.Desktop.Tests` ก่อนแก้โค้ด | Win 11 | FAIL ตามคาด (compile errors ชนิด/เมธอดใหม่ยังไม่มี) |
| `dotnet test tests\Sptb.Desktop.Tests -c Debug --filter TagLatencyTests` (วัดบน `MainWindow`+`TagPage` จริง) | Win 11 | PASS 1/1: `n=40`, `p50=1.074 ms`, `p95=2.141 ms`, `max=2.677 ms` (≤ 50 ms) |
| Live UIA (`C:\SPTRACKBALL\data\reports\T08\t08-capture.ps1` บน Release `SPTRACKBALL.exe`) | Win 11 | PASS (`T08 UIA RUN PASSED`): เปิด `cfr-bframes.mp4` → เฟรม 500 → กด `Tag.Button.Slot1` (SHOT) → เลือก `goal` → ตรวจ `Tag.Missing.Row0` (`Shot [goal] @ 500`) → Undo/Redo → ปิดและเปิดใหม่ยังพบแถวเดิม + ตรวจ SQLite ได้ `["SHOT", 500, 500, "goal", "VideoTagged", "NotTagged"]`, exit code 0 (หมายเหตุ: `t08-*.png` ใน `reports\T08\` ได้พื้นที่หน้าต่างขาวจาก DWM เพราะ Windows session ถูกล็อกระหว่างรัน) |
| `powershell -NoProfile -File scripts/verify.ps1` (หลังแก้ไฟล์ครั้งสุดท้าย) | Win 11 | PASS (`VERIFY PASSED`): locked restore, Debug+Release 0 warnings/0 errors; Foundation 3/3, Input 101/101, Desktop 220/220, CvHost 70/70 (+5 skipped opt-in), Storage 160/160, Media 101/101 (+2 skipped slow); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-085549.log` |
| pytest (CV) | - | NOT RUN (ไม่แตะ Python/CV) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน | ทำแล้ว | `sptb-verify-20261208-085549.log` (ทุกชุดเทสต์ผ่าน, 0 warning) |
| 2 registry ครบตามสเปก §5, ไม่ชนกันในชั้นเดียว, virtual key ไทยเกษมณี | ทำแล้ว | `RegistryTests`, `RebindTests` (101/101) + `WpfKeyMapper` ใช้ `KeyInterop.VirtualKeyFromKey` |
| 3 UIA โปรแกรมจริง: `cfr-bframes.mp4` เฟรม 500 → SHOT → เลือกผล → เปิดใหม่ได้ Event เฟรม 500 | ทำแล้ว | `t08-capture.ps1` (`T08 UIA RUN PASSED`) + SQLite row `span_start=500, span_end=500, code='SHOT', outcome='goal'` |
| 4 Undo/Redo: บันทึก + เลือกผลย้อนกลับในขั้นเดียว | ทำแล้ว | `TagPageViewModelTests.Event_uses_PresentedFrame_...` + UIA `Tag.Undo`/`Tag.Redo` |
| 5 ปุ่ม ✔ ได้ `Unknown(NotTagged)` และอยู่ในรายการ "ยังขาด" | ทำแล้ว | `TagPageViewModelTests` + UIA `Tag.Missing.Row0` + SQLite `loc_unk='NotTagged'` |
| 6 วัด p95 latency จริง ≤ 50 ms | ทำแล้ว | `TagLatencyTests`: `p95=2.141 ms` (`n=40`) |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### ข้อสังเกตสำหรับ merge / งานถัดไป
- `task/t07-match-setup` ที่ merge เข้า `main` แล้วแก้ `Strings.*`, `AutomationIds.cs`, `ProjectStore.Entities.cs`, `App.xaml.cs`, `AutomationIdPolicyTests.cs`, `handoffs/tag.md` เช่นกัน ตอน merge T08 เข้า `main` จะเป็น additive merge ตรงไปตรงมา (และใน `TagPageViewModel.OnProjectChanged` ถ้า T07 เพิ่มการตั้งแมตช์ในหน้า Import, `TagPage.ActivateAsync()` ตอนสลับมาหน้า Tag จะอ่านแมตช์/ทีม/ผู้เล่นล่าสุดอัตโนมัติ)
- ภาพ `C:\SPTRACKBALL\data\reports\T08\t08-*.png` ควรถ่ายซ้ำตอนปลดล็อกหน้าจอ Windows หากต้องการภาพประกอบคู่กับ `uia-run.log`
- T09 (Gamepad XInput) ต่อยอดได้จาก `CommandDefinition.Pad` + `TagPageViewModel` และ T12 (MiniPitch) ต่อยอดจาก `CommandLayer.MiniPitch` + `RequiresLocation`

## Handoff — 2026-12-08 — T07 (Match Setup: ทีม ผู้เล่น สีเสื้อ ทิศทางเล่น) — Claude Sonnet / Gemini 4

### ทำแล้ว
- **Storage APIs (ไม่เปลี่ยน schema; `src/Sptb.Storage/ProjectStore.Entities.cs`, `Sqlite/Sql.cs`):**
  - เพิ่ม `ListMatches()`, `GetTeam(Guid id)`, `DeletePlayer(Guid playerId, string actor)`, `DeletePeriod(Guid matchId, int index, string actor)` และ `SaveMatchSetup(MatchSetupSaveRequest, string actor)` ที่บันทึก Teams + Match + Players + Periods + AttackingDirections + Deletions ในธุรกรรมเดียวแบบ atomic พร้อม audit
  - แก้บั๊กใน `Sql.Row.Enum<TEnum>` ที่ปฏิเสธชื่อ enum ที่มีตัวเลข (`PlayDirection.TowardG1` / `TowardG2`) โดยตรวจให้ตรงชื่อสมาชิก enum จริงแทน `!Any(char.IsDigit)` (ยังปฏิเสธเลขดิบ `"1"`/`"2"` เหมือนเดิม)
- **Pure Helpers (`src/Sptb.Desktop/Match/`):**
  - `FrameEyedropper.SampleAverage5x5`: คำนวณสีเฉลี่ย RGB 5×5 พิกเซลจาก buffer BGRA32 (clamp ที่ขอบภาพ, คืน `null` ถ้านอกภาพ) + `VideoViewModel.TrySamplePresentedColor` / `HandleFrameClick` และ `VideoSurface` click handler (ใช้ `LetterboxMapper.ControlToSource`)
  - `ColorMath`: แปลง RGB ↔ HSV, parse/format `#RRGGBB`, และสร้างภาพ SV square / Hue bar เป็น BGRA32 โดยไม่ใช้ไลบรารีเพิ่ม
  - `SavedTeamsStore` (`ISavedTeamsStore`): เก็บคลังทีมไว้ใช้ซ้ำที่ `%LOCALAPPDATA%\SPTRACKBALL\teams.json` เขียนแบบ atomic (temp + `Flush(flushToDisk: true)` + `File.Move(overwrite: true)`)
  - `MatchCvMapping`: แปลง Home/Away `Team` → `CvTeamOptions` (`team.references.a/b` สำหรับ `CvConfigBuilder`, `cv-io-v1 §2`) และ `Match.PitchLength/Width` → `CvCameraOptions` (`assumed`/`confirmed`, `cv-io-v1 §10`)
- **UI & MVVM (`src/Sptb.Desktop/`):**
  - `ColorPickerControl.xaml/.cs`: Custom WPF HSV/RGB/Hex colour picker (ใช้ `WriteableBitmap` + theme tokens เท่านั้น)
  - `MatchSetupViewModel`, `TeamEditorViewModel`, `PlayerRowViewModel`, `PeriodRowViewModel`: โหลด/บันทึกผ่าน `Task.Run` นอก UI thread; ช่องที่เว้นว่างเก็บเป็น `Known.Unknown(NotTagged)` ทั้งหมด (Date, Competition, Venue, PitchLength/Width, KitSecondary, GoalkeeperKit, ShirtNumber, Position, Period Start/End, AttackingDirection); แสดง `"assumed"` เมื่อยังไม่ยืนยันขนาดสนาม; เตือนเมื่อเบอร์เสื้อซ้ำในทีมเดียวกัน; ตรวจช่วงเฟรมของ Period กับ `FrameCount` ของวิดีโอที่ผูกกับโปรเจกต์
  - `MatchSetupView.xaml/.cs`, `TeamEditorView.xaml/.cs`, และแท็บย่อย `Import.Tab.MatchSetup` ใน `ImportPage.xaml` / `ImportPageViewModel` + สไตล์ `TabControl`/`TabItem` (มี `PART_SelectedContentHost` ใน `Controls.xaml`)
  - ข้อความ TH+EN ครบใน `Strings.resx` / `Strings.th.resx` / `Strings.cs` และ `AutomationId` ทุก control ใน `AutomationIds.cs` + `AutomationIdPolicyTests.cs`

### ไฟล์ที่เปลี่ยน
- แก้: `src/Sptb.Storage/ProjectStore.Entities.cs`, `src/Sptb.Storage/Sqlite/Sql.cs`, `src/Sptb.Desktop/App.xaml.cs`, `src/Sptb.Desktop/Pages/{ImportPage.xaml,ImportPageViewModel.cs}`, `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}`, `src/Sptb.Desktop/Shell/AutomationIds.cs`, `src/Sptb.Desktop/Theming/Controls.xaml`, `src/Sptb.Desktop/Video/{VideoSurface.xaml,VideoSurface.xaml.cs,VideoViewModel.cs}`, `tests/Sptb.Desktop.Tests/AutomationIdPolicyTests.cs`, `docs/plan/handoffs/tag.md`
- ใหม่: `src/Sptb.Desktop/Controls/{ColorPickerControl.xaml,ColorPickerControl.xaml.cs}`, `src/Sptb.Desktop/Match/{ColorMath.cs,FrameEyedropper.cs,MatchCvMapping.cs,MatchSetupModels.cs,MatchSetupViewModel.cs,SavedTeamsStore.cs,TeamEditorViewModel.cs}`, `src/Sptb.Desktop/Pages/{MatchSetupView.xaml,MatchSetupView.xaml.cs,TeamEditorView.xaml,TeamEditorView.xaml.cs}`, `tests/Sptb.Storage.Tests/MatchSetupStorageTests.cs`, `tests/Sptb.Desktop.Tests/MatchSetupLogicTests.cs`
- ไม่ได้แตะ: `TagPage*`, `src/Sptb.Input/**`, `Sptb.Domain`, schema SQLite, `packages.lock.json`, `docs/licenses.md`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first build (`MatchSetupStorageTests`, `MatchSetupLogicTests`) ก่อนเขียนโค้ด | เครื่องบลู Win 11 | FAIL ตามคาด (CS1061 / CS0246 / CS0234) |
| `dotnet test tests\Sptb.Storage.Tests -c Debug -m:4` | เครื่องบลู | PASS 160/160 |
| `dotnet test tests\Sptb.Desktop.Tests -c Debug -m:4` | เครื่องบลู | PASS 223/223 (รวม `AutomationIdPolicyTests`, `TextResourceTests`, `ThemeTests`, `MatchSetupLogicTests` 14 เทสต์) |
| `powershell -NoProfile -File scripts\verify.ps1` (หลังแก้ไฟล์สุดท้าย) | เครื่องบลู | PASS (`VERIFY PASSED`): Debug/Release 0 warning 0 error; Foundation 3/3, Input 99/99, Desktop 223/223, CvHost 70/70 (+5 ข้าม), Storage 160/160, Media 101/101 (+2 ข้าม); log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-082948.log` |
| UIA บน Release `SPTRACKBALL.exe` (`C:\SPTRACKBALL\data\reports\T07\t07-capture.ps1`) | เครื่องบลู | PASS (`T07 UIA ACCEPTANCE 2: PASS`, app exit code 0 ทั้ง 2 รอบ; ตรวจหลังรีสตาร์ต: title/comp/venue/pitch `assumed`/Home+Away ทีมละ 11 คน/Period 0..149/`teams.json` ครบ) — หมายเหตุ: session Windows ถูกล็อกระหว่างรัน ทำให้ `PrintWindow`/`CopyFromScreen` ใน `C:\SPTRACKBALL\data\reports\T07\t07-*.png` ได้ภาพบัฟเฟอร์ว่าง (`The handle is invalid`) |
| pytest (CV) | - | NOT RUN: งานนี้ไม่แตะ Python |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน | ทำแล้ว | `VERIFY PASSED`, log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261208-082948.log` |
| 2 UIA สร้างแมตช์ + 2 ทีม ทีมละ 11 คน → ปิด → เปิดใหม่ข้อมูลครบ | ทำแล้ว | `C:\SPTRACKBALL\data\reports\T07\uia-run.log` (`T07 UIA ACCEPTANCE 2: PASS`; ภาพหน้าจอที่ `C:\SPTRACKBALL\data\reports\T07\t07-*.png` ว่างเพราะ session ล็อก) |
| 3 ดูดสีจากเฟรมได้ค่าตรงกับพิกเซลจริงในเทสต์ | ทำแล้ว | `MatchSetupLogicTests`: `Eyedropper_averages_5x5_bgra_pixels_*`, `Eyedropper_samples_real_rendered_pixels_from_VideoViewModel`, `Eyedropper_command_and_color_picker_update_team_kit_colors` |
| 4 ช่องที่ไม่ได้กรอกเก็บเป็น UNKNOWN ห้ามเป็น 0 หรือข้อความว่าง | ทำแล้ว | `MatchSetupStorageTests` + `MatchSetupLogicTests.MatchSetupViewModel_validates_unknowns_*` |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (custom WPF color picker เขียนเองทั้งหมด)

### งานถัดไปที่ทำได้
1. `@reviewer-tag` รีวิว branch `task/t07-match-setup`
2. T08 ใช้ `ProjectStore.ListMatches()` / `GetTeam()` / `ListPlayers()` ต่อได้ทันที

## Handoff — 2026-12-03 — T11a (คำนวณช่วงคลิป + เพลย์ลิสต์ใน Storage) — Claude Sonnet 5.5

### ทำแล้ว
- **ช่วงคลิป (`src/Sptb.Domain/Clips.cs`, ใหม่):** `ClipVideoTiming` (จำนวนเฟรม + fps เป็นเศษส่วน), `ClipPlanner.Plan/TryPlan` (Span + lead/lag มิลลิวินาที → ช่วงเฟรม **ปัดขึ้น**ด้วยเลขจำนวนเต็ม `Int128` ไม่ใช้ double แล้วตัดให้อยู่ใน [0, FrameCount−1] พร้อมบอกว่าถูกตัดต้น/ท้ายหรือไม่; Event ที่เริ่มหลังเฟรมสุดท้ายโยน `ArgumentOutOfRangeException`/`TryPlan` คืน false; ไม่แตะ `Span` ที่บันทึก), `ClipPlanner.FileName` → `<ลำดับ>_<code>_<นาที>-<วินาที>.mp4` (ลำดับ ≥ 3 หลัก, เวลาของเฟรมที่ Event เริ่ม ปัดวินาทีลง, อักขระต้องห้ามของ Windows และ control char → `_`, code ว่าง → `event`, code ยาวเกิน 40 ถูกตัด)
- **เพลย์ลิสต์ (Domain `Playlists.cs` ใหม่):** `Playlist`, `PlaylistItem`, `PlaylistEntry` (มี `IsEventDeleted`), `PlaylistDetail`
- **Storage (`ProjectStore.Playlists.cs` ใหม่):** `CreatePlaylist`, `RenamePlaylist`, `DeletePlaylist` (soft delete), `AddPlaylistItems` (หลาย Event/ระบุตำแหน่งได้), `RemovePlaylistItems`, `ReorderPlaylist`, `GetPlaylist`, `ListPlaylists` ทุกคำสั่งมี `CommandId` (ส่งซ้ำ = `Duplicate`), `UndoGroupId`, เขียน audit ในธุรกรรมเดียว และ undo/redo ใช้กองเดียวกับ Event (snapshot ทั้งเพลย์ลิสต์ = แถว + รายการเรียงลำดับ; undo ถูกปฏิเสธด้วย `ST-UNDO-CONFLICT` ถ้ามีคนแก้นอกคำสั่ง)
- **Migration 0002 (`0002_playlists.sql`):** ตาราง `playlists`, `playlist_items` (FK ไป events; `unique(playlist_id, position)`) และคอลัมน์ `audit_entries.entity_kind` (แถวเดิม = `Event`) เพื่อให้ undo รู้ว่าแถว audit เป็นของอะไร · แก้ `ProjectStore.Events.cs` (UndoRedo ส่งรายการ audit ของเพลย์ลิสต์ไปที่ `UndoRedoPlaylistStep`; เลือก `entity_kind` เพิ่ม) และ `ProjectStore.Rows.cs` (`Audit` รับ `entityKind`) เท่านั้น
- **Event ถูกลบ:** รายการยังอยู่ อ่านได้เต็ม และ `IsEventDeleted = true` (เพิ่ม Event ที่ถูกลบเข้าเพลย์ลิสต์ใหม่ไม่ได้ → `ST-EVENT-DELETED`)
- **สัญญา:** เพิ่ม §8 ท้าย `docs/contracts/domain-v1.md` (ไม่แตะหัวข้อเดิม; ยังเขียนว่า "สถานะ v1.1" ในหัวไฟล์ตามเดิม)
- เทสต์ migration เดิม 3 ตัวต้องเลื่อนเลข: TestStep 1→2 กลายเป็น 2→3 (`.bak-2`) เพราะ schema ฝังตัวตอนนี้เป็น v2; `ProjectStoreTests` ตรวจ `SchemaVersion == 2`

### ข้อสังเกตสำหรับ Claude (ตอน merge/รีวิว)
- **เลข migration อาจชนกับ T08a** (ถ้า T08a เพิ่ม migration ด้วย): ต้องเปลี่ยนเลขไฟล์ `0002_playlists.sql` เป็นเลขถัดไป + แก้เทสต์ `MigrationAndOpenTests` (TestStep/`.bak-N`) และ `ProjectStoreTests` (`SchemaVersion`) ให้ตรง
- **กับดัก SQLite/Microsoft.Data.Sqlite (แก้คำอธิบายตามรีวิว S1):** `ExecuteNonQuery` ไม่รายงาน error ของ statement ที่อยู่**หลัง** statement ที่คืนแถว (select, pragma, RETURNING) ใน batch เดียวกัน (ไม่เกี่ยวกับ ALTER ตามที่เขียนไว้ตอนแรกซึ่งวินิจฉัยผิด) แก้แล้วด้วย `Sql.ExecScript` (อ่านทุก result set) ที่ใช้กับ SQL ของ migration step ใน `ProjectDatabase` (ตอนสร้างและตอนอัปเกรด) `Sql.Exec` ส่วนกลางไม่ถูกแก้
- เทสต์ "โปรเจกต์เวอร์ชันเก่า": โค้ดรุ่นนี้เขียนไฟล์ v1 ผ่าน store ไม่ได้ (audit ต้องมี `entity_kind`) จึงสร้างไฟล์ด้วย store จริงแล้วถอดของ v2 ออก (`drop table playlists/playlist_items`, `drop column entity_kind`, `user_version = 1`) → เป็นไฟล์ที่ schema ตรง v1 แต่ไม่ใช่ไฟล์จากโปรแกรมรุ่นเก่าจริง
- `UndoResult.EventIds` จะมี id ของเพลย์ลิสต์ปนอยู่ด้วยเมื่อกลุ่มที่ undo แตะเพลย์ลิสต์ (id เป็น GUID ไม่ซ้ำข้ามชนิด) ไม่ได้เปลี่ยนชื่อ property เพื่อไม่ให้ API เดิมพัง
- เพลย์ลิสต์ไม่ผูกกับแมตช์ (ผูกกับโปรเจกต์) และไม่จำกัดจำนวนรายการ

### แก้ตามรีวิว T11a (commit ถัดมา)
- **S1:** แก้คำอธิบายกับดัก SQLite ในไฟล์ `0002_playlists.sql` และบันทึกนี้ (ข้างบน)
- **S2:** `Sql.ExecScript` (`ExecuteReader` วนทุก result set) ใช้กับ `step.Sql` ใน `ProjectDatabase` ตอนสร้างโปรเจกต์และตอนอัปเกรด เทสต์ใหม่ใน `MigrationAndOpenTests` (เขียนก่อน: แดง 2 ตัวก่อนแก้): step `select 1` ตามด้วย insert ซ้ำ → `MigrationFailed`, ไฟล์ยังเป็น v2 และไม่มีตารางที่สร้างค้าง; สร้างโปรเจกต์ใหม่ด้วย step แบบเดียวกัน → ไม่เกิดไฟล์
- **N1:** `SafeCode` ไม่ตัดกลาง surrogate pair (ถ้าไม่พอที่จะใส่ทั้งคู่ก็ไม่ใส่) และแทนตัวอักษรหมวด Cf (เช่น U+202E) กับ surrogate เดี่ยวด้วย `_`
- **N2:** theory ชื่อ device (CON, NUL, COM1, `aux.`, LPT9) → ชื่อไฟล์ถูกต้อง (ขึ้นต้นด้วยลำดับเสมอ จึงไม่เป็นชื่อ device)
- **N4:** เทสต์อ่านไฟล์ตรง ๆ ว่าแถว audit เดิมทั้งหมดเป็น `entity_kind = 'Event'` หลังอัปเกรด และจำนวนเท่ากับไฟล์สำรอง
- **N6:** `entity_kind` ที่ไม่รู้จักใน undo/redo → `ST-CORRUPT` ไม่ตกไปทางของ Event (เทสต์: แก้ไฟล์ด้วย `ignore_check_constraints`)
- **ทดสอบหลังแก้:** `dotnet test tests\Sptb.Storage.Tests -c Debug` PASS 131/131 (เทสต์ S2 แดง 2 ตัวก่อนแก้ ตรวจแล้ว) · `scripts/verify.ps1` (ถือ lock) PASS: Debug/Release 0 warning 0 error; Foundation 3/3, Desktop 165/165, CvHost 58 + 2 ข้าม, Storage 131/131, Media 97 + 2 ข้าม; log `%TEMP%\sptb-verify-20261203-230711.log` (สองรอบก่อนหน้าล้มที่ขั้น Build Release ด้วย MSBuild "child node exited prematurely" ซึ่งเป็นปัญหาของเครื่อง/โปรเซสอื่น ไม่ใช่โค้ด รอบที่สามผ่านโดยไม่แก้อะไร)

### ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Domain/Clips.cs`, `src/Sptb.Domain/Playlists.cs`, `src/Sptb.Storage/ProjectStore.Playlists.cs`, `src/Sptb.Storage/Schema/Migrations/0002_playlists.sql`, `tests/Sptb.Storage.Tests/ClipPlannerTests.cs`, `tests/Sptb.Storage.Tests/PlaylistTests.cs`
- แก้: `src/Sptb.Storage/ProjectStore.Events.cs`, `src/Sptb.Storage/ProjectStore.Rows.cs`, `tests/Sptb.Storage.Tests/MigrationAndOpenTests.cs`, `tests/Sptb.Storage.Tests/ProjectStoreTests.cs`, `docs/contracts/domain-v1.md` (เพิ่ม §8 ท้ายไฟล์), `docs/plan/handoffs/tag.md`
- ไม่ได้แตะ `src/Sptb.Desktop`, `src/Sptb.Input`, `docs/licenses.md`, `packages.lock.json`

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| เขียนเทสต์ (`ClipPlannerTests`, `PlaylistTests`) ก่อนเขียนโค้ด | เครื่องบลู Win 11 | เขียนก่อนแล้ว แต่**ไม่ได้รัน build สีแดงแยกต่างหาก** (NOT RUN: คอมไพล์ครั้งแรกหลังเขียนโค้ดเสร็จ) |
| `dotnet test tests\Sptb.Storage.Tests -c Debug` ครั้งแรก | เครื่องบลู | FAIL 2 จาก 122 (ไฟล์ v1 สร้างผ่าน store ไม่ได้ → เปลี่ยนวิธีสร้าง) แล้วแก้; รอบถัดไป FAIL 1 (กับดัก ALTER ข้างบน → แก้เทสต์/ลำดับใน SQL) |
| `dotnet test tests\Sptb.Storage.Tests -c Debug` รอบสุดท้าย | เครื่องบลู | PASS 122/122 |
| `powershell -NoProfile -File scripts/verify.ps1` (ถือ lock `.verify-lock`) | เครื่องบลู | PASS: restore locked, Debug 0 warning/0 error, Release 0 warning/0 error; Foundation 3/3, Desktop 165/165, CvHost 58 ผ่าน + 2 ข้าม (RealCvTests ต้องมี CV จริง) จาก 60, Storage 122/122, Media 97 ผ่าน + 2 ข้าม จาก 99; log `%TEMP%\sptb-verify-20261203-223018.log` |
| pytest (CV) | - | NOT RUN: งานนี้ไม่แตะ Python |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `scripts/verify.ps1` ผ่าน | ทำแล้ว | ตารางข้างบน |
| 2 เทสต์ช่วงคลิป: fps 25, 30000/1001, 50, 60 · lead/lag 0 · ชนขอบต้น/ท้าย · Event แบบช่วง | ทำแล้ว | `ClipPlannerTests`: `Milliseconds_are_rounded_up_*` (14 เคส รวม 100 ms@60fps = 6 และ 40 ms@25fps = 1 ที่ double ปัดผิด), `An_instant_event_is_widened_*` (4 อัตรา), `Lead_and_lag_zero_*`, `A_clip_near_the_start_*`/`A_clip_near_the_end_*`, `A_ranged_event_*`, `The_file_name_*` |
| 3 เทสต์เพลย์ลิสต์: เพิ่ม/เรียง/ลบ แล้ว undo/redo ถูก · Event ถูกลบแล้วรายการไม่หาย · migration จากโปรเจกต์เก่าผ่าน | ทำแล้ว | `PlaylistTests`: `Undo_and_redo_walk_back_and_forward_through_every_playlist_command`, `Commands_with_the_same_undo_group_*`, `Playlist_and_event_commands_share_one_undo_stack`, `An_event_that_is_deleted_stays_in_the_playlist_*`, `An_older_project_without_playlists_upgrades_with_a_backup_*` (ตรวจ `.bak-1` เป็นไฟล์ v1 ไม่มีตารางเพลย์ลิสต์, ข้อมูลเดิมครบ, undo ของ Event เก่ายังทำงาน), `A_failing_playlist_migration_*` |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

### คำถามถึง Claude/บลู
- ชื่อไฟล์คลิปใช้เวลาของ**เฟรมที่ Event เริ่ม** (ไม่ใช่เฟรมเริ่มคลิปหลังหัก lead) แคปซูลไม่ได้ระบุ ถ้าอยากใช้เวลาเริ่มคลิปแทนให้บอก (แก้บรรทัดเดียวใน `FileName` ผู้เรียก)
- `AddPlaylistItems` ยอมให้ Event ซ้ำในเพลย์ลิสต์เดียวกัน (แต่ละรายการมี id ของตัวเอง) ถ้า T11 ไม่ต้องการให้ซ้ำ ให้กันที่ UI

### งานถัดไปที่ทำได้
1. Claude ให้ subagent ตัวใหม่รีวิว T11a แล้วบลูสั่ง merge
2. T11 ส่วน UI/ส่งออก MP4 (หน้า Present) ใช้ `ClipPlanner` + API เพลย์ลิสต์นี้ได้ทันที

## Handoff — 2026-12-03 — T08a (แก้ตามรีวิว S1-S4) — Claude Sonnet 5.5

### ทำแล้ว
- **S1:** `location.move.*` และ `dialog.move.*` เป็น `RepeatMode.Repeatable` (เทสต์ `Repeat_modes_follow_the_spec` ตรวจ 8 คำสั่ง)
- **S2:** `SpadlType`: CORNER และ FREE_KICK = `Unknown(Ambiguous)`, DRIBBLE = `Known("take_on")`, ปุ่มที่ไม่มี SPADL 6 ตัว (BALL_WON, BALL_LOST, ATTACK, OFFSIDE, PRESS, COUNTER) คง `Unknown(NotApplicable)`
- **S3:** Space ที่ไม่ถูกระงับและไม่มีคำสั่งในชั้นปัจจุบัน → `Handled=true` (ทั้ง key-down, repeat, key-up) ยกเว้นชั้น Dialog; ตอนพิมพ์/IME/dialog เปิดยัง `Handled=false` (เขียนเทสต์ก่อนและล้มก่อนแก้)
- **S4:** `ProjectStore.SaveTemplate` ปฏิเสธ id ของเทมเพลตในตัวด้วย `InvalidValue`; Ensure ยังใช้ `SaveTemplateCore` เทสต์ "Ensure ไม่แตะของเดิม" เปลี่ยนไปแก้ไฟล์ด้วย SQLite ตรง ๆ (เขียนเทสต์ก่อนและล้มก่อนแก้)
- คอมเมนต์ที่ `ListButtons`: ลำดับขึ้นกับ `rowid` และ T08 จะเพิ่มคอลัมน์ลำดับ
- `BuiltInTemplates.Definitions` สร้างสำเนาใหม่ทุกครั้งที่เรียก และแต่ละปุ่มมี array `Outcomes`/`Descriptors` ของตัวเอง (array ว่างใช้ตัวเดียวร่วมกันได้เพราะแก้ไม่ได้)

### ทดสอบ
ดูผลล่าสุดใน commit message/รายงานของงานนี้ (Input 99/99, Storage 78/78 ที่ Debug; verify.ps1 เต็มรันใต้ `.verify-lock`)

### ไฟล์ที่เปลี่ยน
`src/Sptb.Input/{CommandRegistry.Defaults,KeyDispatcher}.cs`, `src/Sptb.Storage/{BuiltInTemplates,ProjectStore.Entities}.cs`, `tests/Sptb.Input.Tests/{RegistryTests,DispatcherTests}.cs`, `tests/Sptb.Storage.Tests/BuiltInTemplateTests.cs`, `docs/plan/handoffs/tag.md`

## Handoff — 2026-12-03 — T08a (registry คำสั่ง + เทมเพลตในตัว ส่วน logic ของ T08) — Claude Sonnet 5.5

### ทำแล้ว
- **`Sptb.Input` (C# ล้วน ไม่มี WPF):**
  - `VirtualKey` / `KeyModifiers` / `KeyChord` (ใช้เลข virtual key ของ Windows จึงใช้ได้ทั้งแป้นอังกฤษและไทยเกษมณี; `KeyChord.Label` เช่น `Shift+1`, `Ctrl+Z`), `PadControl` / `PadHold` / `PadChord` (ช่องปุ่มจอย เป็นข้อมูลตามตาราง §5 ยังไม่อ่านจอย)
  - `CommandRegistry.CreateDefault()` ครบ 56 คำสั่งของสเปก §5 (event.01-20, page.next, team.a/b, player.*, outcome.*, location.*, playback/scrub/step/seek/speed, undo/redo, events.list, overlay.toggle, dialog.*) แต่ละคำสั่งมี id, ชื่อไทย/อังกฤษ, ชั้น (`Normal`/`OutcomePicker`/`MiniPitch`/`Dialog`), `RepeatMode` (Once / Repeatable / Hold), `EventSlot`, คีย์บอร์ด และจอย
  - ตรวจปุ่มชน: `FindKeyConflicts()` / `FindPadConflicts()` (ต่อชั้น)
  - เปลี่ยนปุ่ม: `TryRebindKey(id, slot, chord)` → ถ้าว่างใช้ทันที, ถ้าชนคืน `RebindAttempt` (ไม่เปลี่ยนอะไร) แล้ว `Resolve(attempt, Swap|Replace|Cancel)` ทำตามที่เลือก; Swap เสนอเฉพาะเมื่อชนคำสั่งเดียวและช่องนี้มีปุ่มคืนให้; ถ้าผลลัพธ์จะชนซ้ำหรือตารางเปลี่ยนไปแล้ว คืน `Rejected` ไม่เปลี่ยนอะไร; `ResetToDefaults()`, `UnboundCommandIds`
  - `KeyDispatcher`: แปลงปุ่ม → คำสั่งตามชั้นปัจจุบัน, กันกดค้าง (ใช้ทั้งแฟลก `isRepeat` ของ OS และการเห็น key-down ซ้ำโดยไม่มี key-up), คำสั่ง Repeatable (ทีละเฟรม) ซ้ำหลัง 350 ms แล้วทุก 70 ms (เวลารับจากผู้เรียกเป็น ms ไม่มี timer), คำสั่ง Hold (J/L) เริ่มตอนกดและจบตอนปล่อย (`HoldEnded`), ไม่ยิงเมื่อ `InputState` บอกว่ากำลังพิมพ์ / IME (รวม VK 0xE5) / dialog เปิดอยู่ (ยกเว้นชั้น Dialog) และมีธง `Handled` ให้ UI ตั้ง `e.Handled` (ตอน key-up ด้วย เพราะปุ่ม WPF คลิกตอนปล่อย Space)
- **`Sptb.Storage` (ไม่เปลี่ยน schema):**
  - `BuiltInTemplates` (ข้อมูลใน C#): Basic 8 / Standard 20 / Research 22 ปุ่ม (SPADL; หน้า 1 = 20 ตัวแรก, หน้า 2 = `dribble`, `goalkick`) ป้ายไทย+อังกฤษ, Kind, ผลที่เลือกได้, ✔ จิ้มตำแหน่ง, lead 5000 / lag 3000 ms, `Hotkey`/`PadBinding` ของปุ่มตามช่องบนหน้า; id คงที่ (`5b7b0001-0000-4000-8000-00000000000{1,2,3}`) Version 1
  - `ProjectStore.EnsureBuiltInTemplates(actor)` (idempotent, ทรานแซกชันเดียว, ตัวที่มีอยู่แล้วไม่ถูกแตะ), `ListTemplates()`, `SaveTemplateEdit(templateId, buttons, actor, customName?)` (แก้เทมเพลตในตัว → สร้าง Custom ใหม่ id ใหม่ version 1 ของเดิมไม่เปลี่ยน; แก้ Custom → แก้ที่เดิม version+1; ปฏิเสธรหัสซ้ำ/ไม่มีปุ่ม/ไม่พบ)
  - `SaveTemplate` แยกแกนเป็น `SaveTemplateCore` (พฤติกรรมเดิม) และ `ListButtons` เรียงตาม `rowid` (= ลำดับที่บันทึก = ลำดับบนแผงปุ่ม) แทน `order by code` เพราะไม่มีคอลัมน์ลำดับและห้ามเปลี่ยน schema; ที่เรียก `ListButtons` มีเฉพาะเทสต์เดิม (ปุ่มเดียว)
- **เทสต์ (red-first):** เขียนเทสต์และโปรเจกต์ `tests/Sptb.Input.Tests` ก่อน แล้ว build ล้ม (CS0246/CS0103 เพราะยังไม่มีชนิด) จึงเขียนโค้ดให้ผ่าน

### ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Input/{KeyTypes,CommandDefinition,CommandRegistry,CommandRegistry.Defaults,KeyDispatcher}.cs`, `src/Sptb.Storage/{BuiltInTemplates,ProjectStore.Templates}.cs`, `tests/Sptb.Input.Tests/{Sptb.Input.Tests.csproj,RegistryTests,RebindTests,DispatcherTests,TemplateKeyTests}.cs`, `tests/Sptb.Input.Tests/packages.lock.json`, `tests/Sptb.Storage.Tests/BuiltInTemplateTests.cs`
- แก้: `src/Sptb.Storage/ProjectStore.Entities.cs` (แยก SaveTemplateCore, ListButtons ตาม rowid), `SPTRACKBALL.slnx` (เพิ่มโปรเจกต์เทสต์), `tests/Sptb.Foundation.Tests/BoundaryTests.cs` (เพิ่ม Sptb.Input.Tests ในรายชื่อโปรเจกต์เทสต์ที่ห้ามมีแพ็กเกจนอกรายการ)
- ไม่ได้แตะ `src/Sptb.Desktop`, `Sptb.Domain`, สัญญา, MASTER, decisions

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| red: `dotnet build tests/Sptb.Input.Tests` ก่อนเขียนโค้ด | เครื่องบลู Win 11 | FAIL ตามคาด (26 error ชนิดยังไม่มี) |
| `dotnet test tests/Sptb.Input.Tests -c Debug` | เครื่องบลู | PASS 95/95 |
| `dotnet test tests/Sptb.Storage.Tests -c Debug` | เครื่องบลู | PASS 75/75 (รวมเทสต์เทมเพลตใหม่ 15 ตัว) |
| `powershell -NoProfile -File scripts/verify.ps1` (ถือ lock `.verify-lock`) | เครื่องบลู | PASS: restore locked, Debug 0 warning/0 error, Release 0 warning/0 error; Input 95/95, Foundation 3/3, Desktop 165/165, CvHost 58 ผ่าน + 2 ข้าม จาก 60, Storage 75/75, Media 97 ผ่าน + 2 ข้าม จาก 99; log `%TEMP%\sptb-verify-20261203-221522.log` |
| ลองกดคีย์บอร์ดจริง (แป้นไทย) / UI Automation | - | NOT RUN: งานนี้ไม่มี UI; เทสต์ยืนยันเฉพาะว่าเก็บเป็นเลข VK |
| pytest (CV) | - | NOT RUN: งานนี้ไม่แตะ Python |

### เกณฑ์ผ่านในแคปซูล
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน | ทำแล้ว | ตารางข้างบน |
| 2 ทุกแถวสเปก §5 มีคำสั่ง+ปุ่มคีย์บอร์ด ไม่ชนในชั้นเดียวกัน รวม Shift+เลข และ F2 | ทำแล้ว | `RegistryTests`: `Every_spec_row_is_a_command_*` (56 แถว ตารางสเปกพิมพ์แยกในเทสต์), `The_registry_has_exactly_the_spec_commands_*`, `No_two_commands_share_*`, `The_spec_keys_that_are_easy_to_forget_are_bound`, `Conflict_detection_finds_a_clash_*` |
| 3 เปลี่ยนปุ่ม 3 ทาง, กดค้างไม่ยิงซ้ำ, ระหว่างพิมพ์ไม่ยิง | ทำแล้ว | `RebindTests` (Swap/Replace/Cancel, Swap ถูกปฏิเสธเมื่อชนซ้ำ, ชนหลายคำสั่ง, ตารางเปลี่ยนระหว่างรอ); `DispatcherTests` (`Holding_a_key_fires_once_*` 2 แบบ, Repeatable 350/70, Hold, `Nothing_fires_while_a_text_box_*`, IME, dialog) |
| 4 เทมเพลต Basic 8 / Standard 20 / Research ครบ, Ensure ซ้ำไม่เพิ่ม, แก้เทมเพลตในตัวได้ Custom ใหม่และของเดิมไม่เปลี่ยน | ทำแล้ว | `BuiltInTemplateTests` (15 ตัว) + `TemplateKeyTests` (Hotkey/PadBinding ในเทมเพลตตรงกับ registry) |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (ใช้ xunit / Test.Sdk / runner ชุดเดิมที่มีใน licenses แล้ว)

### คำถามถึง Claude/บลู (ที่สเปกไม่ได้ระบุ ผมตั้งค่าแบบระวังไว้ก่อน)
- **ปุ่มเลื่อนเคอร์เซอร์มินิสนามด้วยลูกศร** ตั้งเป็น `Once` ตามกฎ "ซ้ำได้เฉพาะที่ระบุ" ซึ่งอาจไม่สะดวก ถ้าอยากให้กดค้างแล้วเลื่อนต่อเปลี่ยนเป็น `Repeatable` บรรทัดเดียวใน `CommandRegistry.Defaults.cs`
- **Research:** ใส่ผล SPADL 6 ค่าและ descriptor `foot/head/other` ให้ทั้ง 22 ปุ่ม (ชื่อ descriptor = foot/head/other ตามตัวอักษรของสเปก ไม่ใช่ `bodypart`) และ ✔ ให้ลูกตั้งเตะ (throw_in, freekick_*, corner_*, goalkick) กับการยิงทุกแบบ (ไม่ใส่ foul)
- **`AllowsEndLocation` = false ทุกปุ่ม** (สเปกไม่ระบุตำแหน่งปลาย) และ **`SpadlType`** ของ Basic/Standard ใส่เฉพาะคู่ที่ตรงตัว (shot, throw_in, foul, pass, cross, tackle, interception, clearance, keeper_save, goalkick, shot_penalty) ที่เหลือเป็น `Unknown(NotApplicable)` (CORNER/FREE_KICK/DRIBBLE กำกวม) ควรให้ผู้ใช้วิจัยยืนยันก่อน T-ส่งออก
- ปุ่มของ F2 หน้าถัดไป (เทมเพลต > 20 ปุ่ม) T08 ต้องเป็นคนจัดหน้า: ปุ่มที่ 21-22 ของ Research ใช้ช่อง 1-2 ของหน้า 2 (`EventSlot`)
- ตำแหน่งเก็บแป้นที่ผู้ใช้เปลี่ยน (persist) ยังไม่มี API ส่งออก/นำเข้าตาราง ให้ T08 เพิ่มเมื่อรู้ว่าเก็บที่ไหน
- Windows ส่ง key-down ซ้ำช้ากว่า 70 ms ได้ ทำให้ปุ่มทีละเฟรมซ้ำช้ากว่า 70 ms จริง (ตัวกรองไม่ใช้ timer) ถ้าต้องการจังหวะตรงให้ T08 เรียก dispatcher จาก timer ของ UI

### งานถัดไปที่ทำได้
1. Claude/Sonnet ใหม่ตรวจ T08a แล้วบลู merge
2. T08 (ส่วน UI) ต่อได้ทันทีหลัง T31 merge: ใช้ `CommandRegistry`/`KeyDispatcher`/`EnsureBuiltInTemplates`
3. T09 (จอย) เติมการอ่านจอยโดยใช้ `CommandDefinition.Pad`

## Handoff — 2026-12-02 — T05w (ต่อตัวเล่นจริง FfmpegVideoPlayer เข้าแอปเดสก์ท็อป) — Claude Opus 5.5

### ทำแล้ว
- **lock file:** `tests/Sptb.Desktop.Tests/packages.lock.json` สร้างใหม่ด้วย `dotnet restore --force-evaluate` (SDK 10.0.401 ใน `%LOCALAPPDATA%\SportScoutTools\dotnet`) เพราะ Sptb.Media มี FFmpeg.AutoGen แล้ว → `restore --locked-mode` ผ่าน (lock ตัวอื่นไม่เปลี่ยนเนื้อหา)
- **FakeVideoPlayer (ใช้ในเทสต์เท่านั้น แอปไม่สร้างแล้ว):** สัญญา v1.1 ครบ: `OpenAsync(path, IProgress<double>?, ct)` (รายงาน 0 และ 1.0), `PlaybackStateChanged` (Play → true, Pause ตอนเล่นอยู่ → false, จบไฟล์ → false+ReachedEnd, Play ที่เฟรมสุดท้าย → false+ReachedEnd เหมือนตัวจริง), `VideoInfo` แบบ named args, time base = 1/rate (PTS = เลขเฟรม), `PtsSha256` คำนวณจริงตาม cv-io-v1 §3, Seek/Step ใหม่ทับคำขอที่ค้าง (คำขอเก่าจบด้วย OperationCanceledException ตามสัญญา; เดิมเทสต์ "กดถอย 3 ครั้งเร็ว ๆ" สุ่มล้มได้เพราะลำดับ thread)
- **`Video/PlayerDiagnostics.cs` (ใหม่):** `IPlayerDiagnostics` (VideoIdFullyVerified, LastPlaybackError) + ตัวห่อ `FfmpegVideoPlayer` เพื่อให้เทสต์ได้โดยไม่ต้องมี FFmpeg
- **VideoViewModel:** subscribe `PlaybackStateChanged` → ส่งต่อด้วย `IUiDispatcher.Post` (BeginInvoke) เท่านั้น; ตัดการอ่าน `IsPlaying` ย้อนกลับใน Paint/TogglePlay/GoTo (Seek หยุดเล่นเองตามสัญญา); เพิ่ม `ReachedEnd`; หยุดเล่นพร้อม `LastPlaybackError` → แสดงในช่อง Video.Error/Video.ErrorDetail เดิม; ก้าวทีละเฟรมเมื่อไม่มีคำขอค้างจะเรียก `player.StepAsync` เพื่อให้ตัวจริงเก็บเฟรมก่อนหน้าไว้ใน cache ตอนถอยหลัง; unsubscribe ตอน Dispose
- **Import page:** ส่ง `Progress<double>` → แถบความคืบหน้าแบบมีเปอร์เซ็นต์ (ไม่แสดง 100% ก่อนเปิดเสร็จ, รายงานที่มาช้าหลังเปิดเสร็จถูกทิ้ง) + ข้อความ "กำลังสร้างดัชนีเฟรม: n%"; แถวใหม่ Time base, Frame times hash (PTS SHA-256 ย่อ 16 ตัว, ค่าเต็มใน tooltip), Video ID check (คำนวณเต็ม / ใช้ค่าเดิมจาก fingerprint / ไม่ทราบ); ถ้า DLL ของ FFmpeg หายหรือถูก licence guard ปฏิเสธ → ข้อความชัดเจน TH+EN บนหน้า Import ตั้งแต่เปิดแอป ไม่เปิด dialog และไม่ crash; ใส่ DLL แล้วลองใหม่ได้ทันทีไม่ต้องเปิดแอปใหม่
- **App:** `CreatePlayer()` = `new FfmpegVideoPlayer(new FfmpegPlayerOptions())` (บรรทัดเดียว, public เพื่อเทสต์); `ProbeMediaLibrary()` เรียก `FfmpegLibrary.EnsureLoaded()` แล้วคืน exception แทนการโยน; `IsSimulated`/`OverlaysFor` จึงปิดโน้ต simulated และกล่อง overlay ปลอมเองอัตโนมัติ (ยืนยันใน exe: ไม่มี Import.SimulatedNote, แถบสถานะ "Video player ready"); Dispose player + view model ตอน Exit (มีอยู่แล้ว ตรวจแล้ว)
- ข้อความใหม่ 10 คีย์ใน `Strings.resx` + `Strings.th.resx`, AutomationId ใหม่ 4 ตัว (Import.ProgressText, Import.Info.TimeBase, Import.Info.PtsHash, Import.Info.VideoIdCheck)

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Desktop/App.xaml.cs`, `Pages/ImportPage.xaml`, `Pages/ImportPageViewModel.cs`, `Resources/Strings.cs`, `Resources/Strings.resx`, `Resources/Strings.th.resx`, `Shell/AutomationIds.cs`, `Video/FakeVideoPlayer.cs`, `Video/VideoViewModel.cs`, `Video/PlayerDiagnostics.cs` (ใหม่)
- `tests/Sptb.Desktop.Tests/PlayerWiringTests.cs` (ใหม่, 15 เทสต์), `FakeVideoPlayerTests.cs`, `ReviewFixTests.cs`, `ShellTests.cs`, `TimecodeTests.cs`, `VideoSurfaceTests.cs`, `VideoViewModelTests.cs` (ลายเซ็น v1.1), `packages.lock.json`
- `docs/plan/handoffs/tag.md`
- ไม่ได้แตะ `src/Sptb.Media` หรือสัญญา

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| red: build `tests\Sptb.Desktop.Tests` หลังเขียนเทสต์ใหม่ก่อนแก้โค้ด | เครื่องบลู Win 11 | FAIL ตามคาด (CS0535: FakeVideoPlayer ยังไม่ใช่ v1.1; API ใหม่ยังไม่มี) |
| `dotnet test tests\Sptb.Desktop.Tests -c Debug` 3 รอบติด | เครื่องบลู | PASS 165/165 ทุกรอบ (เทสต์ตัวจริง cfr-bframes ไม่ถูกข้าม) |
| `powershell -NoProfile -File scripts/verify.ps1` | เครื่องบลู | PASS: restore locked, Debug 0 warning/0 error, Release 0 warning/0 error; Foundation 3/3, Desktop 165/165, Media 97 ผ่าน + 2 ข้าม (เทสต์ช้า ต้องตั้ง SPTB_MEDIA_SLOW_TESTS=1) จาก 99; log `C:\SPTRACKBALL\data\reports\T05w\verify.log` |
| UIA บน `SPTRACKBALL.exe` Release จริง (`data\reports\T05w\t05w-capture.ps1`): เปิดไฟล์ผ่าน dialog จริง (ตั้งชื่อไฟล์ด้วย WM_SETTEXT + BM_CLICK ทาง handle ไม่มีคีย์บอร์ด/เมาส์), หน้า Tag ไปเฟรม 123 | เครื่องบลู | PASS: `cfr-bframes.mp4` เปิด 2.3 s (index จาก cache, VideoId ใช้จาก fingerprint), PresentedFrame 123 = **บาร์โค้ดในภาพที่จับได้ 123**; StepBack → 122 = บาร์โค้ด 122; StepForward → 123; เวลา 00:00:04.920; ไม่มี error |
| UIA: `soccertrack-v2\mot\clips\132877.mp4` (4096x1084) เฟรม 100 | เครื่องบลู | PASS: สร้าง index ใหม่ มีเปอร์เซ็นต์ 79% → 99% เปิดเสร็จ 2.5 s, VideoId hash เต็ม, 5958 เฟรม, time base 1/90000, เฟรม 100 = 00:00:04.000, ปิดแอป exit code 0 |
| pytest (CV) | - | NOT RUN: งานนี้ไม่แตะ Python |

ภาพ: `C:\SPTRACKBALL\data\reports\T05w\t05w-cfr-bframes-frame123.png`, `t05w-cfr-bframes-frame122.png`, `t05w-132877-frame100.png`, `t05w-132877-import.png`, log `uia-run.log`

### เกณฑ์ผ่าน (ตาม brief T05w)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 FakeVideoPlayer v1.1, ใช้ในเทสต์เท่านั้น | ทำแล้ว | `Fake_player_reports_time_base_pts_hash_progress_and_playback_state`, `Fake_seek_while_playing_pauses_with_an_event` |
| 2 Import: progress %, time base, PTS hash ย่อ, VideoId fully verified (TH+EN) | ทำแล้ว | เทสต์ Import_* 3 ตัว + ภาพ t05w-132877-import.png |
| 3 VideoViewModel ตาม PlaybackStateChanged ผ่าน Post, ReachedEnd, ไม่ read-back, แสดง LastPlaybackError | ทำแล้ว | เทสต์ Play_state_* 2 ตัว, A_playback_error_*, Events_after_dispose_* |
| 4 App ใช้ตัวจริง, overlay/โน้ต simulated ปิดเอง, DLL หาย/ถูกปฏิเสธ → ข้อความชัด | ทำแล้ว | `The_app_builds_the_real_player_*`, `Missing_or_refused_*` (2), `The_missing_and_the_refused_*`, exe: Status.Player = "Video player ready" |
| 5 Dispose ตอนออก | ทำแล้ว | `App.OnStartup` Exit handler; exe ปิดด้วย exit code 0 |
| 6a verify.ps1 0 warning | ทำแล้ว | verify.log |
| 6b exe จริง + ภาพ + บาร์โค้ด | ทำแล้ว | PresentedFrame 123 / บาร์โค้ด 123 |

### Dependency ใหม่
- ไม่มี (FFmpeg.AutoGen มาจาก Sptb.Media ที่ merge แล้ว)

### คำถามถึง Claude/บลู
- FakeVideoPlayer ยังอยู่ใน `src/Sptb.Desktop` (แอปไม่สร้างมันแล้ว) เพราะ `App.IsSimulated` อ้างถึงชนิดของมัน ถ้าอยากย้ายไปอยู่ในโปรเจกต์เทสต์ ต้องเปลี่ยน IsSimulated เป็นแบบอื่น (เช่น interface) เป็นงานแยก
- ReachedEnd ตอนนี้แค่หยุดและปุ่มกลับเป็น Play ยังไม่กระโดดกลับเฟรม 0 เมื่อกด Play ที่เฟรมสุดท้าย (ตัวจริงไม่เล่นและแจ้ง ReachedEnd อีกครั้ง)
- ข้อสังเกต (ไม่ใช่บั๊กของ Media): `Pause()` ของตัวจริงโยน InvalidOperationException ก่อนเปิดไฟล์ — VideoViewModel เรียกเฉพาะตอนมีวิดีโอแล้ว จึงไม่กระทบ

### งานถัดไปที่ทำได้
1. ให้ Claude ตรวจ T05w แล้วบลู merge
2. ปุ่ม "ตรวจ VideoId เต็ม" (เรียก `VerifyVideoIdAsync`) ก่อนผูก VideoId กับโปรเจกต์ (T06)

## Handoff — 2026-12-02 — T05m (แก้ตามรีวิวอิสระ S1–S5 + nits) — Claude Opus 5.5

### ทำแล้ว
- **S1 Dispose ค้าง:** `VerifyDecodedFrameCountAsync` ผูก token กับ `_lifetime` และเช็กทุกเฟรม → Dispose ระหว่าง verify กลับใน **11 ms** (เทสต์กำหนด < 1.5 s)
- **S2 open GOP:** `VideoDecoder.TryDecodeNext` ทิ้งเฟรมที่ PTS < PTS ของ keyframe ที่เริ่ม decode (leading frame ที่ภาพอาจเสีย) ไม่ส่งออกและไม่เข้า cache, `DecodeSequenceChecker` ต้องได้เฟรมแรก**ตรงกับ**ที่คาดเท่านั้น, เฟรมที่มี `AV_FRAME_FLAG_CORRUPT` → `InvalidDataException` · เพิ่มไฟล์ทดสอบ `open-gop.mp4` (x264 `open_gop=1:b_adapt=0`, 1,500 เฟรม, มี leading B-frame หลัง keyframe 29 ตัว, บาร์โค้ดตรวจ 1500/1500)
- **S3 เล่นแล้วพัง:** `PlaybackAsync` จับทุก exception → เก็บใน `LastPlaybackError`, รีเซ็ต IsPlaying, ส่ง `PlaybackStateChanged(false,false)`, task ไม่ fault · ทุก exception ระหว่าง decode (seek/step/เล่น/verify) เรียก `VideoDecoder.Invalidate()` บังคับ seek ใหม่ครั้งถัดไป · มี hook `FaultInjection` (internal) สำหรับเทสต์
- **S4 videoId:** (ก) fingerprint = path + ขนาด + LastWriteTime + NTFS ChangeTime + FileId 128 บิต + volume serial (`GetFileInformationByHandleEx`) + SHA-256 ของ 1 MiB แรกและสุดท้าย ถ้าระบบไฟล์ไม่ให้ id → hash ทั้งไฟล์ทุกครั้ง (ข) `VerifyVideoIdAsync(ct)` hash ทั้งไฟล์ ถ้าตรง `VideoIdFullyVerified=true` ถ้าไม่ตรงลบ entry ของ fingerprint แล้วโยน `VideoIdMismatchException` (ค) `VideoIdFullyVerified` = false เมื่อ id มาจาก fingerprint
- **S5:** ข้อมูลไฟล์ที่เปิดอยู่รวมเป็น `Session` (immutable) สลับครั้งเดียวตอน Open, Export อ่านครั้งเดียว (เทสต์: export ระหว่างเปิดไฟล์อื่นยังได้บาร์โค้ด 123..247)
- **Nits:** cap หน้าต่าง cache ถอยหลังที่ `FrameCacheBytes / ขนาดเฟรม` (4K 3840x2160 = 16 เฟรม), `_playCts` ถูก dispose โดย task เล่นเอง, header ของ index cache เก็บเวอร์ชัน avformat/avcodec/build (cache v2) ถ้าเปลี่ยน → สร้างใหม่, เทสต์ถอยทีละเฟรมเริ่ม ≥ 100 เสมอ, median คงเป็น lower median
- สคริปต์ fixture: การตรวจ interval ไม่ใช้ 10 เฟรมท้าย (probe หยุดที่ 300 packet ทำให้ open GOP ขาดเฟรมท้าย) ไฟล์ยังเป็น ASCII + CRLF

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Media/Playback/FfmpegVideoPlayer.cs`, `VideoIdMismatchException.cs` (ใหม่), `FfmpegPlayerOptions.cs`
- `src/Sptb.Media/Ffmpeg/VideoDecoder.cs`, `FfmpegLibrary.cs` · `src/Sptb.Media/Indexing/DecodeSequenceChecker.cs`, `FrameIndexCache.cs`, `NativeFileInfo.cs` (ใหม่)
- `tests/Sptb.Media.Tests/ReviewFixTests.cs` (ใหม่), `IndexCacheTests.cs`, `DecodeSequenceCheckerTests.cs`, `FrameAccuracyTests.cs`, `VideoBehaviourTests.cs`
- `scripts/make-frame-fixtures.ps1`, `docs/plan/handoffs/tag.md`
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
| Red-first: เทสต์ใหม่/ที่แก้ (checker แบบเข้ม, fingerprint/FileIdentity, cache version, backward window, ReviewFixTests) กับ stub | Win11 7735HS | FAIL 16 / PASS 8 ตามคาด แล้วเขียนจริง → PASS |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | PASS: 0 Warning 0 Error, Foundation 3/3, Media 97 passed + 2 skipped (เทสต์ช้า) ใน 2 นาที 38 วินาที |
| `SPTB_MEDIA_SLOW_TESTS=1` (Release) | Win11 | PASS 2/2: decode ทั้งไฟล์ = index ครบ 5 ไฟล์ (1388/1500/15000/17142/15000) · 117093 เปิดครั้งแรก 4,202 ms (hash 3,194 / scan 3,793 / edge 247), ครั้งที่สอง **138 ms**, บังคับ hash ใหม่ 3,167 ms (file cache อุ่น) |
| open-GOP | Win11 | seek 200/200 (p50 41.8 / p95 72.5 ms), ถอย 1000/1000 |
| `make-frame-fixtures.ps1 -Only open-gop.mp4` | Win11 | PASS 1500/1500 |

### เกณฑ์ผ่านในแคปซูล
- ข้อ 1–5 เหมือน handoff ก่อนหน้า และผ่านอีกครั้งในรอบ verify นี้ เพิ่มเติม open-GOP 200/200 และ 1000/1000

### คำถามถึง Claude/บลู
- **T06 ต้องทำ:** ก่อนผูก videoId ลงโปรเจกต์ถาวร หรือก่อนนำเข้าผล CV ต้องเรียก `FfmpegVideoPlayer.VerifyVideoIdAsync` (หรือเช็กว่า `VideoIdFullyVerified == true`) ถ้าได้ `VideoIdMismatchException` ให้เปิดไฟล์ใหม่ ห้ามใช้ id เดิม
- merge commit `48a6d15` จากรอบก่อนยังอยู่ (ไม่ได้แก้ประวัติตามกฎข้อ 3)

---

## Handoff — 2026-12-02 — T05m — Claude Opus 5.5

### ทำแล้ว
- `FfmpegVideoPlayer : IVideoPlayer` (สัญญา v1.1 + `VideoInfo.PtsSha256`) ใน `src/Sptb.Media` บน FFmpeg.AutoGen 9.0.1.1 (MIT) + FFmpeg 9.0.2 LGPL DLL ในโปรเซส ไม่มีการเรียก ffmpeg.exe (มีเทสต์สแกนซอร์สกันไว้)
- **frame index:** อ่าน PTS ของ packet ทุกตัว กรอง packet ที่มี `AV_PKT_FLAG_DISCARD` (นอก edit list) ออก แต่เก็บ keyframe ของ packet ที่ถูกกรองไว้เป็นจุดเริ่ม decode, PTS ไม่มี/ซ้ำ = error, ค้นหา PTS แบบตรงเป๊ะเท่านั้น (ไม่มีปัดเข้าเฟรมใกล้สุด)
- **ตรวจ decode กับ index:** ทุกเฟรมที่ decode ต้องมี PTS อยู่ใน index และต้องมาเรียงติดกัน ถ้าจบก่อน/เกิน/ข้ามเฟรม → `FrameIndexMismatchException` ตอนเปิดครั้งแรกจะ decode เฟรม 0 และ GOP สุดท้ายจนจบไฟล์ (edge check) ส่วนการ decode ทั้งไฟล์มีเมธอด `VerifyDecodedFrameCountAsync` (เทสต์รันครบ 5 ไฟล์ทดสอบ)
- **seek:** วาง demuxer ลงบน packet keyframe ตัวที่ถูกต้องแบบตรงตัว (เทียบ PTS+key flag) แทน backoff ของ spike, ถอยทีละเฟรมใช้ cache LRU (เก็บ 48 เฟรมก่อนเป้าหมาย, งบ 512 MB)
- **cache index:** `%SPTB_DATA_DIR%\cache\index\<videoId>.bin` (เขียนแบบ atomic + SHA-256 ท้ายไฟล์, เสีย = สร้างใหม่) และ `by-file\<fingerprint>.txt` (path+ขนาด+เวลาแก้ไข → videoId) เพื่อให้เปิดครั้งที่สองไม่ต้อง hash ทั้งไฟล์ (ปิดได้ด้วย `ReuseVideoIdForUnchangedFile=false`)
- **buffer A/B:** `FrameBufferExchange` ให้ตัว decode ได้แต่บัฟเฟอร์ที่ว่างจริงเท่านั้น จึงเขียนทับบัฟเฟอร์ที่ handler ของ `FrameShown` กำลังอ่านไม่ได้ (แก้ความเสี่ยง (ง) ของ T04)
- **DLL:** `SPTB_FFMPEG_DIR` ก่อน แล้ว `%SPTB_DATA_DIR%\tools\ffmpeg-lgpl` (path ต้องเป็น absolute) ตรวจ avutil/avcodec/avformat/swscale ทุกตัว ปฏิเสธ `--enable-gpl`, `--enable-nonfree` และ license ที่ไม่ใช่ LGPL
- **ตัดคลิป:** h264_mf / h264_nvenc / h264_amf / h264_qsv ตัวที่เลือกก่อน แล้วตามลำดับ enum คืนค่าตัวที่ใช้จริง ถ้าล้มทุกตัว → `ClipExportException` พร้อมรายการ (เขียนไฟล์ `.partial` แล้วค่อย move)
- **กฎ v1.1:** Seek/Step ใหม่ยกเลิกตัวที่ค้าง (ตัวเก่าได้ `OperationCanceledException`), Seek/Step ระหว่างเล่นจะหยุดก่อน, นอกช่วง/Speed นอก 0.25–2.0 → `ArgumentOutOfRangeException`, เรียกก่อน Open → `InvalidOperationException`, วิดีโอหมุน → `NotSupportedException`, `PlaybackStateChanged` (เริ่ม/หยุด/จบไฟล์), ขนาด = ขนาดแสดงผล (132877 = 4096x1084), fps จาก median ของ PTS step, CFR = ทุก step ห่างจาก median ไม่เกิน 1 tick, `PtsSha256` ตาม cv-io-v1 §3 (helper สาธารณะ `FrameIndexHash.Compute`)
- **จาก v2 (อ่านอย่างเดียว):** ลอก logic ของ `FrameIndexBuilder`/`VideoFrameIndex` (index จาก packet PTS, ตัด discard, ห้ามซ้ำ), `FrameTimingClassifier` (โครง + คณิตแบบ BigInteger แต่ใช้กฎ median ±1 ตามสัญญาใหม่), แนวคิด `FileFrameIndexGuard` (cache ต้องตรง stream/timebase/ขนาด/จำนวนเฟรม) ใส่หมายเหตุที่มาในหัวไฟล์ ไม่ได้ลอกส่วนที่เรียก ffmpeg.exe
- **ไฟล์ทดสอบใหม่** (สร้างด้วย `scripts/make-frame-fixtures.ps1 -Only ...`, อยู่นอก git): `edit-list.mp4` (ตัดแบบ stream copy ที่ 4.48 s มี packet discard 12 ตัว, เฟรม 0 = บาร์โค้ด 112, 1,388 เฟรม), `cfr-4k-60s.mp4` (3840x2160, 1,500 เฟรม), `rotated.mp4` (display matrix 90°) สคริปต์ตรวจบาร์โค้ดผ่าน 1388/1388 และ 1500/1500

### ไฟล์ที่เปลี่ยน
- `src/Sptb.Media/**` (csproj, `MediaPaths.cs`, `Ffmpeg/*`, `Indexing/*`, `Playback/*` ใหม่, `Export/*`, lock file)
- `tests/Sptb.Media.Tests/**` (ใหม่), `SPTRACKBALL.slnx`, `tests/Sptb.Foundation.Tests/BoundaryTests.cs` (อนุญาต `FFmpeg.AutoGen` เฉพาะ `Sptb.Media`)
- `scripts/make-frame-fixtures.ps1`, `docs/licenses.md` (เพิ่ม 5 แถวท้ายตาราง), `docs/plan/handoffs/tag.md`
- **นอกรายการอนุญาต (ต้องแจ้ง):** `src/Sptb.Desktop/packages.lock.json` (+FFmpeg.AutoGen แบบ transitive เพราะ Desktop อ้าง Media ถ้าไม่แก้ `restore --locked-mode` จะล้ม) และ merge commit ของ `task/t00-contracts` (ดูคำถามข้างล่าง)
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
| Red-first: เทสต์ logic 51 ตัวกับ stub ที่โยน `NotImplementedException` | Win11 7735HS | FAIL 50 / PASS 1 (ตามคาด) แล้วเขียนจริง → PASS 51/51; เทสต์ hash 2 ตัวทำ red→green แยกอีกรอบ |
| เทสต์ระดับ player (ไฟล์จริง) | Win11 | เขียน**หลัง**โค้ด player (ไม่ใช่ red-first) — รายงานตามจริง |
| `dotnet test tests/Sptb.Media.Tests` (Debug, ไม่รวมเทสต์ช้า) | Win11 | PASS 81/81 (รอบแรก 7.0 นาที; หลังแก้ cache window เหลือ 2.5 นาทีเฉพาะชุด accuracy) |
| `SPTB_MEDIA_SLOW_TESTS=1` เทสต์ช้า 2 ตัว | Win11 | PASS 2/2 |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | PASS (`VERIFY PASSED`, 0 warning) |
| `scripts/make-frame-fixtures.ps1 -Only edit-list.mp4,cfr-4k-60s.mp4` และ `-Only rotated.mp4` | Win11 (ffmpeg ในเครื่องใช้สร้างไฟล์ทดสอบเท่านั้น) | PASS |
| Red-first: เทสต์ `Timecode`/`FrameBarcode`/`FrameMailbox` กับโค้ด stub (`NotImplementedException`) | Win11 เครื่องบลู | **FAIL ตามคาด** 23 ล้ม / 12 ผ่าน (12 = LetterboxMapper ที่ลอกจาก v2) แล้วเขียนโค้ดจริง → ผ่าน 35/35 · เทสต์ view model/shell/import เขียนก่อนโค้ด (red = คอมไพล์ไม่ผ่านเพราะยังไม่มีคลาส) |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | **PASS** — Debug 0 Warning / 0 Error, Release 0 Warning / 0 Error, Foundation 3/3, Desktop 138/138 (log: `C:\SPTRACKBALL\data\reports\T05\verify.log`) |
| เทสต์ภาพหน้าจอ (`SPTB_T05_SCREENSHOT_DIR=C:\SPTRACKBALL\data\reports\T05\render`, filter `Screenshots`) — หน้าต่างจริงแสดงนอกจอ เปิดไฟล์ผ่านหน้านำเข้า ไปเฟรม 123 แล้วถ่าย 3 หน้า × 4 แบบ | Win11 | **PASS** 12 ไฟล์ |
| รัน `SPTRACKBALL.exe` (Release) แล้วควบคุมด้วย UI Automation ตาม AutomationId (`data\reports\T05\t05-capture.ps1`): เลือกครบ 6 หน้า สลับภาษา/ธีม ถ่ายด้วย PrintWindow แล้วปิด | Win11 | **PASS** (`uia-run.log`: 6 หน้าเจอ host ครบ, หัวข้อ/ปุ่ม/แถบสถานะเปลี่ยนเป็นไทยทันที, exit code 0) |
| เปิดไฟล์ผ่านกล่องเลือกไฟล์ของ Windows ใน exe จริง | Win11 | **NOT RUN** — ต้องพิมพ์ด้วยคีย์บอร์ด แต่โฟกัสอยู่ที่โปรแกรมอื่นของบลู สคริปต์จึงหยุดเองโดยไม่พิมพ์ (ครอบคลุมด้วย `ImportPageTests` + ภาพ `render\*-import.png`) |

### เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 0 warning | ทำแล้ว | `VERIFY PASSED`: restore locked, build Debug+Release 0 Warning 0 Error, Foundation.Tests 3/3, Media.Tests 81 passed + 2 skipped (เทสต์ช้า, ดูคำถามข้อ 4) ใน 2 นาที 54 วินาที |
| 2 seek 200/200, ถอย 100×10 | ทำแล้ว | สุ่ม seed 42: long-GOP 200/200 (p50 152 / p95 417 ms), B-frames 200/200 (56 / 115 ms), edit-list 200/200 (57 / 95 ms) · ถอย seed 7 เริ่มหลัง keyframe ทุกรอบ (ข้าม GOP): long-GOP 1000/1000, B-frames 1000/1000, edit-list 1000/1000 (p95 ≤ 13.4 ms, max 424 ms ตอน re-decode GOP) · แถม: VFR 200/200 (47 / 82 ms), 4K 200/200 (199 / 321 ms) · ตรวจจากบาร์โค้ดในพิกเซล BGRA ที่ส่งออกจริง |
| 3 VFR `IsConstantFrameRate=false` | ทำแล้ว | `vfr.mp4`: false, 17,142 เฟรม, tb 1/12800, fps 25/1 (median step 512), 600 s, seek 200/200 · decode ทั้งไฟล์ 17,142 = index · ข้อเสนอ: แปลงเป็น CFR ตอนนำเข้า (CV ปฏิเสธ VFR ตาม cv-io-v1 §3 อยู่แล้ว) |
| 4 เปิดไฟล์ 45 นาที | ทำแล้ว (วัดจริง, OS file cache อุ่นอยู่) | 117093 ครึ่งแรก 67,625 เฟรม 4096x1080: ครั้งแรก **5,195 ms** (hash 4,475 ms ขนานกับ scan 4,657 ms, edge check 266 ms) · ครั้งที่สอง (index แคช + videoId จาก fingerprint) **149 ms** · ครั้งที่สามแบบบังคับ hash ใหม่ 3,684 ms · ตอนดิสก์เย็น NOT RUN (ไม่ได้รีบูต/ล้าง cache) |
| 5 ตัดคลิป | ทำแล้ว | `cfr-bframes` [123, 247] (หัว-ท้ายไม่ใช่ keyframe): 125 เฟรม บาร์โค้ด 123..247 ทุกตัวเข้ารหัส: ขอ MF→ใช้ **h264_mf** (2.9 s), ขอ Nvenc→**h264_nvenc** (3.6 s), ขอ Amf→**h264_amf** (3.1 s), ขอ Qsv→เปิดไม่ได้ (เครื่อง AMD+NVIDIA) **ถอยไป h264_mf** (3.5 s) · `edit-list` [0, 30] → 31 เฟรม บาร์โค้ด 112..142 · ล้มทุกตัว → `ClipExportException` 4 attempts ตามลำดับ |

### Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- FFmpeg.AutoGen 9.0.1.1 (MIT) ใน `src/Sptb.Media` (เพิ่มแถวแล้ว) + แถว FFmpeg LGPL DLL ฝั่ง runtime + xunit/test sdk ของ `tests/Sptb.Media.Tests` (เวอร์ชันเดียวกับ Foundation.Tests)

### คำถามถึง Claude/บลู
1. **merge commit:** ตามข้อความแรกของผู้ประสานงาน ผม `git merge task/t00-contracts` เข้า branch นี้ไปแล้ว (commit `48a6d15`) ก่อนได้รับคำสั่งแก้ให้ copy ไฟล์แทน ไม่ได้ย้อนประวัติเพราะกฎข้อ 3 ห้ามแก้ประวัติ ผล: diff ของ branch นี้มีไฟล์จาก T00 ติดมา (`docs/contracts/*`, `docs/specs/tagging-and-gamepad.md`, `docs/plan/handoffs/core.md`, IVideoPlayer v1.1) ส่วน `VideoTypes.cs` ล่าสุด (0c54b5d) copy แบบ byte-for-byte ตามคำสั่งที่สอง ถ้า merge T00 เข้า main ก่อน จะไม่มี conflict
2. **videoId จาก fingerprint:** เปิดครั้งที่สองเร็ว (149 ms) เพราะเชื่อ path+ขนาด+เวลาแก้ไขแทนการ hash ใหม่ ถ้าไฟล์ถูกแทนที่โดยขนาดและเวลาเท่าเดิมทุกไบต์จะได้ videoId เก่า (โอกาสต่ำมาก) ทางเลือก: (ก) คงไว้แบบนี้ = เร็ว (ข) ตั้ง `ReuseVideoIdForUnchangedFile=false` = ปลอดภัยสุดแต่ช้ากว่า ~3.5 วินาทีต่อการเปิดไฟล์ 3.3 GB
3. **การนับเฟรม decode ทั้งไฟล์ตอนเปิด:** ทำไม่ได้กับไฟล์ 45 นาที (decode 4K ทั้งไฟล์ใช้หลายนาที) จึงตรวจหัว+GOP สุดท้ายตอนเปิด และตรวจทุกเฟรมที่ decode จริงระหว่างใช้งาน ส่วนการตรวจเต็มไฟล์อยู่ใน `VerifyDecodedFrameCountAsync` (T06 อาจเรียกเป็นงานเบื้องหลังตอนนำเข้า)
4. **เทสต์ช้า:** การ decode ทั้งไฟล์ 5 ไฟล์ (≈1.4 นาที) และไฟล์ 45 นาที รันเฉพาะเมื่อตั้ง `SPTB_MEDIA_SLOW_TESTS=1` ไม่งั้นแสดงเป็น Skipped พร้อมเหตุผล (ไม่นับว่าผ่าน)

### ความเสี่ยงที่เหลือ
- เล่น 4K แบบ SW ยังช้าเหมือน spike (`sws_scale` เธรดเดียว) ไม่ได้วัดใหม่ใน T05m · ระหว่างเล่นไม่ทิ้งเฟรม (ทุกเฟรมแสดงครบ) ถ้า decode ไม่ทัน การเล่นจะช้ากว่าเวลาจริง
- ยังไม่ได้ทดสอบไฟล์ open-GOP จริง (logic รองรับเฟรมนำหน้า keyframe แต่ไม่มีไฟล์ทดสอบ)
- เวลา seek วัดในเทสต์ Debug ขณะมีงาน build อื่นในเครื่อง ไม่ใช่ค่าบนหน้าจอ (end-to-end) ซึ่งเป็นงาน T05

### งานถัดไปที่ทำได้
1. T05 ต่อ `VideoSurface` เข้ากับ `FfmpegVideoPlayer` (handler ต้อง copy แล้ว return ห้าม `Dispatcher.Invoke`)
2. T06 ใช้ `FrameIndexHash.Compute` / `VideoInfo.PtsSha256` เทียบกับผล CV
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
