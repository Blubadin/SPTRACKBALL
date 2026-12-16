# สัญญา domain-v1: โมเดลข้อมูลหลักของ SPTRACKBALL

- **สถานะ:** v1.9 (T28, 15 ธ.ค. 2026; ดู §9) · v1.8 (T16p, 10 ธ.ค. 2026) · v1.7 (T18b) · v1.6 (T16m/T20a, 10 ธ.ค. 2026) · v1.5 (T16, 10 ธ.ค. 2026) · v1.4 (T33, 9 ธ.ค. 2026) · v1.1 (T00, 2 ธ.ค. 2026; แก้ตามรีวิวแยกแล้ว) · ผู้เขียน: Claude · ผู้ใช้: T06 (Storage), T08–T12 (แท็ก), T15 (CvHost), T18–T23 (ตรวจแทร็ก/วิเคราะห์), T28 (หน้ากากสนาม)
- **การเปลี่ยนแปลง:** เพิ่มฟิลด์ที่ไม่บังคับได้ใน v1.x ส่วนการเปลี่ยนความหมาย, ลบฟิลด์ หรือเปลี่ยนชนิด ต้องออกเป็น v2 พร้อม migration (T06)
- ชื่อในโค้ดเป็นภาษาอังกฤษตามตารางนี้ ส่วนคำอธิบายเป็นภาษาไทย

## 1. หลักที่สัญญานี้บังคับ (มาจาก MASTER §3)
1. **ไม่รู้ = UNKNOWN:** ทุกค่าที่อาจไม่รู้ใช้ชนิด `Known<T>` ซึ่งมีได้ 2 แบบ: มีค่า หรือ `Unknown(reason)` ห้ามใช้ 0, ค่าว่าง หรือค่าเริ่มต้นแทนความไม่รู้
2. **เวลาอ้างอิงเดียว:** ทุกอย่างที่เกี่ยวกับเวลาเก็บเป็น `(VideoId, FrameIndex)` ส่วนวินาทีหรือ timecode คำนวณตอนแสดงผลเท่านั้น
3. **ผู้เขียนคนเดียว:** มีแค่ `Sptb.Storage` ที่เขียนข้อมูลชุดนี้
4. **คนชนะ CV:** แถวที่ `Source = Human` ห้ามถูกเขียนทับหรือลบด้วยการนำเข้า CV (§6)
5. **ทุกค่าที่ไม่ได้มาจากคนต้องบอกที่มา:** มี `Source` และ `Confidence` (0–1 หรือ UNKNOWN)

## 2. ชนิดพื้นฐาน
| ชนิด | ความหมาย |
|---|---|
| `VideoId` | SHA-256 ของไฟล์วิดีโอ เป็น hex ตัวเล็ก 64 ตัว คิดจากไบต์ของไฟล์ทั้งไฟล์ |
| `FrameIndex` (`long`) | ลำดับเฟรมที่ decode ได้ เริ่มที่ 0 เรียงตาม PTS ของสตรีมวิดีโอหลัก **ต้องตรงกับ `IVideoPlayer` (T05m) และ `cv-io-v1` §3** |
| `FrameSpan` | `(Start, End)` เป็น FrameIndex ทั้งคู่ และรวมปลายทั้งสองข้าง |
| `Known<T>` | `Value(T)` หรือ `Unknown(UnknownReason)` |
| `UnknownReason` | `NotObserved` (ไม่เห็นในภาพ), `NotTagged` (คนยังไม่ใส่), `LowConfidence`, `NoCalibration`, `Ambiguous`, `NotApplicable`, `MissingData` (ข้อมูลเก่าที่ไม่มีฟิลด์นี้) |
| `Source` | `Human`, `Cv`, `Interpolated` (CV เติมช่วงหาย), `Inferred` (อนุมานจากข้อมูลอื่น เช่น ตำแหน่งเหตุการณ์จากแทร็ก), `Imported` |
| `PitchPoint` | `(X, Y)` เป็นเมตรบนแบบสนาม ดู §3 |
| `ImagePoint` | `(X, Y)` เป็นพิกเซลของภาพต้นฉบับ จุดเริ่มอยู่มุมซ้ายบน ใช้ค่าทศนิยม |
| `Rgb` | สี 8 บิตต่อช่อง |

## 3. พิกัดสนาม
- **หน่วยเป็นเมตร:** ขนาดสนามเก็บต่อแมตช์ (`PitchLength`, `PitchWidth`) เป็น `Known`
  - UI เสนอ 105 × 68 เป็นค่าตั้งต้นได้ แต่**ค่าจะเป็น UNKNOWN จนกว่าคนกดยืนยัน** ห้ามบันทึกค่าเสนอเป็นค่าจริง
- **แกนผูกกับสนาม ไม่ผูกกับกล้อง** (กันพิกัดกลับด้านเมื่อเปลี่ยนกล้องหรือวิดีโอ):
  - **G1** = ประตูที่ทีมเหย้าป้องกันตอนเริ่มครึ่งแรก และ **G2** = ประตูอีกฝั่ง
  - แกน **X** วิ่งจากเส้นประตู G1 (X=0) ไปเส้นประตู G2 (X=L)
  - **T1** = เส้นข้างที่อยู่ทางซ้ายมือเมื่อยืนที่ G1 แล้วหันหน้าไปทาง G2 แกน **Y** วิ่งจาก T1 (Y=0) ไปเส้นข้างอีกฝั่ง (Y=W)
  - หน้าคาลิเบรต (T16) ให้คนระบุว่าประตูไหนในภาพคือ G1 ถ้ายังไม่ระบุ คาลิเบรตจะ `IsValid=false`
- **ทิศทางเล่น:** เก็บแยกต่อทีมต่อช่วงเวลา `AttackingDirection` = `TowardG2` / `TowardG1` / UNKNOWN
  - การวิเคราะห์ที่ต้องการ "บุกจากซ้ายไปขวา" ให้ใช้ฟังก์ชันปรับทิศ ห้ามเขียนค่าที่ปรับแล้วทับข้อมูลดิบ
- **พิกัดนอกสนาม:** เก็บได้ (ค่าติดลบหรือมากกว่า L/W) เพราะเป็นข้อมูลจริง

## 4. Entity
| Entity | ฟิลด์หลัก | หมายเหตุ |
|---|---|---|
| `Project` | `Id`, `SchemaVersion`, `CreatedAt`, `AppVersion` | ไฟล์ `.sptb` ไฟล์เดียว |
| `Video` | `VideoId`, `OriginalPath`, `Width`, `Height`, `FrameCount`, `FrameRateNum/Den`, `IsConstantFrameRate`, `DurationTicks` | ค่าทั้งหมดได้จาก `IVideoPlayer.OpenAsync` ถ้าเป็น VFR ต้องแปลงเป็น CFR ตอนนำเข้า (ข้อเสนอจาก T04) หรือห้ามใช้กับ CV |
| `Match` | `Id`, `Title`, `Date` (Known), `Competition` (Known), `Venue` (Known), `PitchLength/Width` (Known), `HomeTeamId`, `AwayTeamId` | |
| `Period` | `MatchId`, `Index` (1,2,ต่อเวลา…), `VideoId`, `Span` (FrameSpan, Known ทั้งสองปลาย) | แมตช์หนึ่งมีหลายวิดีโอได้ |
| `Team` | `Id`, `Name`, `ShortName`, `KitPrimary` (Known Rgb; v1.4), `KitSecondary` (Known Rgb), `GoalkeeperKit` (Known Rgb), `IsSavedForReuse` | สีชุดตอนตั้งแมตช์ คนใส่ (T07) และ T14 ใช้เป็นค่าตั้งต้น |
| `Player` | `Id`, `TeamId`, `DisplayName`, `ShirtNumber` (Known int), `Position` (Known) | ผู้เล่นไม่บังคับตอนแท็ก (F-11) |
| `AttackingDirection` | `MatchId`, `PeriodIndex`, `TeamId`, `Direction` (Known) | |
| `CodeTemplate` | `Id`, `Name`, `Level` (`Basic`/`Standard`/`Research`/`Custom`), `Version` | สเปกอยู่ใน `docs/specs/tagging-and-gamepad.md` |
| `CodeButton` | `TemplateId`, `Code` (ASCII ไม่มีช่องว่าง), `LabelTh`, `LabelEn`, `Kind` (`Instant`/`Duration`), `LeadMs`, `LagMs` (แปลงเป็นเฟรมต่อวิดีโอตอนใช้), `RequiresLocation`, `AllowsEndLocation`, `Outcomes[]`, `Descriptors[]`, `SpadlType` (Known), `Hotkey`, `PadBinding` | |
| `Event` | `Id` (GUID), `CommandId` (GUID ไม่ซ้ำ กันบันทึกซ้ำ), `MatchId`, `VideoId`, `TemplateId`, `TemplateVersion`, `Code`, `Span` (Instant: Start=End), `TeamId` (Known), `PlayerId` (Known), `Location` (Known PitchPoint), `EndLocation` (Known), `Outcome` (Known), `Descriptors` (map), `TimeQuality`, `LocationSource` (`Human`/`Inferred`/UNKNOWN), `LocationTrackId` (Known), `LocationFrame` (Known), `LocationConfidence` (Known 0–1), `Source`, `Confidence` (ของตัว Event เอง), `CreatedBy`, `CreatedAt` | ตำแหน่งที่ CV เติมต้องมี 3 ฟิลด์ `Location*` ครบ และค่าความมั่นใจของตำแหน่งแยกจากของ Event |
| `TimeQuality` | `VideoTagged` (แท็กจากวิดีโอ แต่ยังไม่ได้ยืนยันระดับเฟรม), `FrameVerified` (คนยืนยันเฟรมแล้ว), หรือ UNKNOWN | ลอกแนวคิดมาจาก v2 `docs/contracts/time-quality.md` |
| `CvRun` | `Id`, `VideoId`, `ManifestJson` (ทั้งก้อน), `ContractVersion`, `ImportedAt`, `Status`, `TeamMapping` (`a`→TeamId, `b`→TeamId; แอปกำหนดตอนสร้างค่าตั้ง) | หนึ่งแถวต่อการนำเข้าผล CV หนึ่งครั้ง |
| `Track` | `Id`, `CvRunId` (null ถ้าคนสร้าง), `IsPinned`, `Role` (Known: `Player`/`Goalkeeper`/`Referee`/`Other`), `TeamId` (Known), `TeamConfidence` (Known), `KitColourLab` (Known L,a,b), `PlayerId` (Known), `Source`, `Confidence` | `TrackId ≠ PlayerId` ตัวตนของแทร็กต้องให้คนยืนยันก่อนใช้ในสถิติรายคน |
| `TrackPoint` | `TrackId`, `Frame`, `BBox` (ImagePoint × 2), `Foot` (ImagePoint), `Pitch` (Known PitchPoint), `InPitch` (Known bool), `Source`, `Confidence` | |
| `BallPoint` | `VideoId`, `Frame`, `State` (`Visible`/`NotVisible`/UNKNOWN), `Image` (Known), `Pitch` (Known), `Source`, `Confidence` | จาก T17 (`ball/` ของ cv-io-v1) หรือคนแก้ "ตรวจไม่เจอ" ต้องเป็น UNKNOWN ไม่ใช่ `NotVisible` |
| `BallInPlay` | `MatchId`, `VideoId`, `Span`, `Source`, `Confidence` | ช่วงที่บอลอยู่ในการเล่น ได้จากการแท็ก (หยุด/เริ่มเล่น) หรือคนกำหนด ใช้คิดครองบอล (T27) ถ้าไม่มี การครองบอลจะเป็น UNKNOWN |
| `Calibration` | `Id`, `VideoId`, `ValidSpan` (FrameSpan), `G1Side` (Known), `Pairs[]` (ImagePoint ↔ PitchPoint + `IsCheck`, ≥ 4 คู่ที่ใช้คำนวณ), `Homography` (3×3, **แปลงจากภาพไปสนาม**), `ReprojectionErrorPx` (Known: มี 4 คู่พอดีจะเป็น `Unknown(NotApplicable)`), `CheckErrorM` (Known: คลาดเฉลี่ยของจุดตรวจที่ไม่ได้ใช้คาลิเบรต), `IsValid`, `ConfirmedBy` | **`IsValid=true` ต้องครบทุกข้อ (v1.5, T16):** คู่ที่ใช้คำนวณ (ไม่ใช่จุดตรวจ) ≥ 4 โดยมี 4 จุดที่ไม่มี 3 จุดใดอยู่บนเส้นตรงเดียวกันทั้งฝั่งภาพและฝั่งสนาม · homography กลับด้านได้และไม่มีจุดอยู่หลังกล้อง · ระบุ `G1Side` แล้ว · **ขนาดสนามของแมตช์เป็น Known (ผู้ใช้กดยืนยัน; ค่า 105 × 68 เสนอได้แต่ยังเป็น UNKNOWN)** · ทุกคู่ตรงกับจุดสำเร็จรูปของแบบสนามขนาดนั้น · `ReprojectionErrorPx` ≤ 0.5% ของเส้นทแยงภาพ (PROPOSED; มี 4 คู่พอดีเป็น `Unknown(NotApplicable)` และข้อนี้ไม่นับ) · `CheckErrorM` ≤ 1.0 ม. (PROPOSED ตาม MASTER §7; ไม่มีจุดตรวจเป็น `Unknown(NotObserved)` และข้อนี้ไม่นับ) ถ้าไม่ valid ห้ามแปลงพิกัด (ต้องได้ UNKNOWN(`NoCalibration`)) และเก็บ `IsValid=false` พร้อมเมทริกซ์ศูนย์ 9 ตัว (คู่จุดยังเก็บไว้แก้ต่อ) · ช่วง `ValidSpan` ของคาลิเบรตในวิดีโอเดียวกันห้ามซ้อนกัน · คู่แต่ละคู่มี `IsCheck` (จุดตรวจ ไม่ใช้คำนวณ) · **ภาพกลับด้าน (R1):** แผนที่ภาพ→สนามต้องรักษาทิศ (ภาพ y ลง: G1 ซ้าย = T1 อยู่บน, G1 ขวา = หมุน 180° ก็รักษาทิศ) คือ det ของ H ที่จุดที่คลิก (เมื่อ w > 0) ต้องเป็นบวก การสลับป้าย T1/T2 หรือ G1/G2 ฝั่งเดียวให้ det < 0 ทั้งที่ fit ตรงเป๊ะ จึงเป็น `MirroredPairs` ไม่ valid · **ผู้ใช้คาลิเบรต (T16m ฯลฯ):** แปลงพิกัดได้ก็ต่อเมื่อ `IsValid=true` และสร้างเมทริกซ์ด้วย `Homography.FromValues(Calibration.Homography)` เท่านั้น (ได้ null = ห้ามแปลง) และต้องประเมินกฎซ้ำกับขนาดสนามที่ยืนยันอยู่ตอนนั้น · **เมทริกซ์ศูนย์ 9 ตัว = ไม่มีเมทริกซ์** (ไม่ใช่ homography ใด ๆ; `IsValid=false` เสมอ ห้ามนำไปคูณ) · เปลี่ยนขนาดสนามที่ยืนยันของแมตช์ → คาลิเบรตเดิมที่ valid ถูกบันทึกใหม่เป็น `IsValid=false`, เมทริกซ์ศูนย์, `ConfirmedBy = UNKNOWN(NotObserved)` (ถอนการยืนยัน คู่จุดยังอยู่) หน้า Calibrate แสดงเหตุผล "ขนาดสนามเปลี่ยน ต้องเปิดคาลิเบรตแล้วยืนยันใหม่" · ไม่มีจุดตรวจ (รวมมี 4 คู่พอดี) ยัง valid ได้แต่หน้า Calibrate เตือนว่ายังไม่ได้วัดความแม่น |
| `CameraPose` | `VideoId`, `Frame`, `ImageToPitch` (3×3, Known), `State` (`Ok`/`Uncertain`/`Lost`/`NotPitchView`), `ResidualPx` (Known), `Source` (`Human`/`Cv`), `AnchorFrame` (Known) | (v1.2) ใช้เมื่อกล้องเคลื่อนที่ เพราะ homography เปลี่ยนทุกเฟรม (cv-io-v1 §10) เฟรมที่ `Lost`/`NotPitchView` ต้องแปลงพิกัดได้ UNKNOWN(`NoCalibration`) |
| `PitchMask` | `VideoId`, `Vertices` (`ImagePoint[]`, ≥ 3 จุดที่เป็นตัวเลขจำกัด), `Source` (`Human`/`Cv`), `UpdatedBy`, `UpdatedAt` | (v1.9, T28) โพลีกอนขอบสนามในพิกเซลภาพต้นฉบับต่อวิดีโอ ไม่มีแถว = UNKNOWN (ส่ง `pitch_polygon: null` ให้ CV) ตาราง `video_pitch_masks` |
| `AuditEntry` | `Seq`, `At`, `Actor`, `Command`, `EntityId`, `Before` (JSON), `After` (JSON) | ใช้ทำ undo/redo และย้อนดูว่าใครแก้อะไร |

## 5. กติกาของ Event
- **ปุ่มแบบ `Instant`:** `Span.Start = Span.End` = เฟรมที่กด
- **ปุ่มแบบ `Duration`:** ได้จากกดเริ่มและกดหยุด
- **lead/lag ใช้ตอนตัดคลิปเท่านั้น** ห้ามเลื่อน `Span` ที่บันทึกไว้
- **`RequiresLocation = true`** (ยิง, ฟาวล์, ลูกตั้งเตะ ตาม F-08):
  - ถ้าคนไม่ได้จิ้มตำแหน่ง ให้ `Location = Unknown(NotTagged)` แล้วแสดงในรายการ "ยังขาด"
  - **ห้ามให้ CV เติมทับ** ยกเว้นคนเลือกเอง
- **ปุ่มอื่น:** CV เติมตำแหน่งได้ (T19) โดยติด `LocationSource=Inferred`, `Confidence` และอ้างอิง track/frame ถ้าหาไม่เจอให้เป็น UNKNOWN พร้อมเหตุผล
- **ผู้เล่นไม่บังคับ (F-11):** `PlayerId = Unknown(NotTagged)` ได้เสมอ ส่วน CV "เสนอผู้เล่นใกล้บอล" ได้แค่เป็นข้อเสนอ ต้องให้คนกดยืนยันก่อนจึงจะกลายเป็น `Source=Human`
- **คำสั่งที่เปลี่ยน Event:** `CreateEvent`, `EditEvent` (แก้ทีม/ผู้เล่น/ผล/ตำแหน่ง/descriptor/เวลา), `DeleteEvent`
  - ทุกคำสั่งมี `CommandId` (GUID ไม่ซ้ำ ใช้กันบันทึกซ้ำ) และ `UndoGroupId`
  - คำสั่งที่มี `UndoGroupId` เดียวกัน undo/redo พร้อมกัน
  - ทุกคำสั่งเขียน AuditEntry
- **ลบ Event เป็น soft delete** (เก็บไว้ใน AuditEntry) เพื่อให้ undo ได้

## 6. การนำเข้าผล CV ซ้ำ (คนชนะ CV)
1. **แทนที่ทั้งชุด:** นำเข้าแต่ละครั้งสร้าง `CvRun` ใหม่ แล้วแทร็กจาก CV ของรอบเก่าที่**ไม่ถูกปักหมุด**จะถูกแทนที่ทั้งชุด
2. **ปักหมุด (pinned):**
   - แทร็กที่คนแตะแม้แค่จุดเดียวจะถูกปักหมุดทั้งเส้น เช่น ลาก TrackPoint, กำหนด Role/Team, จับคู่กับ Player, รวม/แยก
   - แทร็กที่ปักหมุดอยู่รอดทั้งเส้น จุดที่คนไม่ได้แก้ยังเป็น `Source=Cv` แต่ไม่ถูกลบ
   - แถว `Source=Human` ห้ามลบหรือแก้ทุกกรณี
3. **ย้ายตัวตนไปแทร็กรอบใหม่:**
   - จับคู่แทร็กที่ปักหมุดกับแทร็กรอบใหม่ด้วยค่า IoU เฉลี่ยของกรอบในเฟรมที่มีทั้งคู่ ≥ 0.5 และจำนวนเฟรมที่มีทั้งคู่ ≥ 50% ของ**แทร็กที่สั้นกว่า**
   - ถ้าคู่เดียวชัดเจน: เสนอให้คนยืนยันการย้ายตัวตน
   - ถ้าไม่มีคู่หรือมีหลายคู่: ห้ามเดา ให้ติดธง "ต้องตรวจ" ในหน้า T18
4. **ตำแหน่ง Event ที่อ้างแทร็กที่ถูกแทนที่:** Event ที่ `LocationSource=Inferred` และอ้าง `LocationTrackId` ของแทร็กที่ไม่ได้ปักหมุดแล้วถูกแทนที่ ให้ตั้ง `Location = Unknown(MissingData)` และส่งเข้าคิวให้ T19 คิดใหม่ ห้ามเก็บค่าที่อ้างแทร็กที่ไม่มีอยู่แล้ว
5. **การนำเข้าบางส่วน:** ถ้านำเข้าผลที่ถูกยกเลิกกลางทาง (cv-io-v1 §9) จะแทนที่เฉพาะช่วง `frames_done`
6. **บันทึก:** ทุกการนำเข้าต้องเขียน AuditEntry

## 7. ไม่อยู่ในสัญญานี้
รูปแบบไฟล์ผลลัพธ์ของ CV (อยู่ใน `cv-io-v1.md`), ผังปุ่มและเทมเพลต (อยู่ใน `docs/specs/tagging-and-gamepad.md`), schema SQLite จริง (T06 ออกแบบจากตารางนี้)

## 8. เพลย์ลิสต์และช่วงคลิป (v1.3, T11a)
เพิ่มจาก T11 ส่วน logic (ไม่เปลี่ยนความหมายของหัวข้อเดิม) · ผู้ใช้: T11 (หน้า Present, ส่งออก MP4)

| Entity | ฟิลด์หลัก | หมายเหตุ |
|---|---|---|
| `Playlist` | `Id` (GUID ที่ผู้เรียกตั้งเอง), `Name` (ตัดช่องว่างหัวท้าย ยาว 1–200 ตัวอักษร), `CreatedAt`, `CreatedBy`, `IsDeleted` | ลบเป็น soft delete (เหมือน Event) เพื่อให้ undo ได้ |
| `PlaylistItem` | `Id` (GUID ของรายการเอง), `PlaylistId`, `EventId`, `Position` (0,1,2,… ไม่มีช่องว่าง) | Event เดียวกันอยู่ในเพลย์ลิสต์ซ้ำได้ (แต่ละรายการมี `Id` ของตัวเอง) |
| `PlaylistEntry` | `Item`, `Event`, `IsEventDeleted` | ข้อมูลสำหรับแสดงผล: Event ที่ถูกลบ (soft delete) ยังอ่านได้และรายการ**ไม่หาย** UI แสดง "Event ถูกลบ / Event deleted" |

- **คำสั่ง** (ใน `Sptb.Storage`): `CreatePlaylist`, `RenamePlaylist`, `DeletePlaylist`, `AddPlaylistItems` (หลาย Event ต่อครั้ง ระบุตำแหน่งได้), `RemovePlaylistItems`, `ReorderPlaylist` (ต้องส่งรายการเดิมครบทุกตัวตามลำดับใหม่)
  - ทุกคำสั่งมี `CommandId` (ส่งซ้ำ = ไม่ทำอะไร) และ `UndoGroupId` และเขียน AuditEntry ในธุรกรรมเดียวกัน
  - undo/redo ใช้กองเดียวกับคำสั่งของ Event: AuditEntry ของเพลย์ลิสต์เก็บภาพทั้งเพลย์ลิสต์ (แถว + รายการเรียงลำดับ) ก่อน/หลัง และ undo ถูกปฏิเสธ (`ST-UNDO-CONFLICT`) ถ้าเพลย์ลิสต์ถูกแก้นอกคำสั่งหลังจากนั้น
  - เพิ่ม Event ที่ถูกลบแล้วเข้าเพลย์ลิสต์ไม่ได้ (`ST-EVENT-DELETED`); เพลย์ลิสต์ที่ถูกลบแล้วแก้ไม่ได้จนกว่าจะ undo การลบ
- **ช่วงคลิป** (`ClipPlanner` ใน `Sptb.Domain`): ช่วงเฟรม = `Span` ของ Event ขยายด้วย lead/lag (มิลลิวินาที ตามปุ่ม) โดยแปลงเป็นเฟรมด้วยเลขจำนวนเต็มจากอัตราเฟรมแบบเศษส่วน (`FrameRateNum/Den`) แล้ว**ปัดขึ้น**ให้คลิปยาวขึ้น จากนั้นตัดให้อยู่ใน `[0, FrameCount − 1]` (รายงานว่าถูกตัดหรือไม่) **ห้ามแก้ `Span` ที่บันทึกไว้** (§5) Event ที่เริ่มหลังเฟรมสุดท้ายไม่มีคลิป
- **ชื่อไฟล์คลิป:** `<ลำดับ>_<code>_<นาที>-<วินาที>.mp4` (ลำดับเริ่มที่ 1 อย่างน้อย 3 หลัก; เวลาเป็นเวลาของเฟรมที่ Event เริ่ม ตัดเป็นวินาทีเต็ม; อักขระที่ Windows ห้ามใช้ในชื่อไฟล์ถูกแทนด้วย `_` และ code ยาวเกิน 40 ตัวอักษรถูกตัด)
- **schema:** migration ลำดับที่ 2 (`playlists`, `playlist_items`, คอลัมน์ `audit_entries.entity_kind` ซึ่งแถวเดิมทั้งหมดเป็น `Event`) เปิดโปรเจกต์ v1 แล้วอัปเกรดอัตโนมัติและเขียนไฟล์สำรอง `.bak-1` ก่อน

## 9. บันทึกการเปลี่ยนแปลง
| รุ่น | วันที่ | งาน | เปลี่ยนอะไร |
|---|---|---|---|
| v1.4 | 2026-12-09 | T33 (F-33) | `Team.KitPrimary` เปลี่ยนจาก `Rgb` เป็น `Known Rgb`: **UNKNOWN (`NotTagged`) = ผู้ใช้ไม่ได้เลือกสีหลักเอง** ทีมใหม่และทีม placeholder ที่ Tag สร้างเริ่มที่ UNKNOWN ห้ามแต่งสีขึ้นเอง · ผู้ใช้สีนี้ต้องมีสีสำรองเมื่อเป็น UNKNOWN (วาดด้วยเทาเป็นกลางเดียวกับแถว "ไม่ระบุทีม" ไม่ใช้ token Team.A/Team.B เพราะโหมดมืดเป็นสีส้มเดียวกับสีที่เคยแต่งขึ้น) และห้ามส่งเป็น `team.references` ให้ CV เว้นแต่ทั้งสองทีมมีสีหลักที่ Known (cv-io-v1 §2: `references = null` แปลว่าให้ CV จัดกลุ่มสีเอง) · schema: migration ลำดับที่ 4 (`0004_team_kit_primary_unknown`) สร้างตาราง `teams` ใหม่ให้ `kit_primary` เป็น NULL ได้คู่กับ `kit_primary_unk` (ต้องมีอย่างใดอย่างหนึ่งพอดี เหมือนคอลัมน์ Known อื่น) ทีมเดิมทุกทีมคงเป็น Known ค่าเดิม เปิดโปรเจกต์ v3 แล้วอัปเกรดอัตโนมัติและเขียนไฟล์สำรอง `.bak-3` ก่อน · **ทำไมเป็นรุ่นย่อย (v1.4 ไม่ใช่ v2):** รูปแบบ `Known<T>` ของ domain ไม่เปลี่ยน ไฟล์เก่าอ่านกลับได้ค่าเดิมทุกตัวผ่าน migration ที่มีให้ในรุ่นเดียวกัน ผู้ใช้ที่ต้องแก้มีแค่โค้ดที่เคยอ่าน `KitPrimary` เป็น `Rgb` ตรง ๆ |
| v1.5 | 2026-12-10 | T16 | `CalibrationPair` เพิ่ม `IsCheck` (bool, ค่าเริ่ม false = ใช้คำนวณ): true = จุดตรวจ ไม่เข้า homography ใช้วัด `CheckErrorM` · กฎ `IsValid` ของ `Calibration` เปลี่ยนตามตาราง §4 (เพิ่ม: ต้องมีขนาดสนาม Known, ทุกคู่ตรงจุดสำเร็จรูปของแบบสนาม, px ≤ 0.5% ของเส้นทแยง, check ≤ 1.0 ม. ถ้ามี; เอาข้อ "คนกดยืนยันเองเมื่อไม่มีจุดตรวจ" ออก) · invalid เก็บเมทริกซ์ศูนย์ 9 ตัว · Storage: `pairs_json` เขียนค่าที่ 5 ต่อคู่ (1 = จุดตรวจ; แถวเดิมที่มี 4 ค่าอ่านได้เป็น false) และเพิ่ม `DeleteCalibration` (มี audit) ไม่ต้อง migration · **ทำไมเป็นรุ่นย่อย:** เพิ่มฟิลด์ที่ไม่บังคับ ไฟล์เก่าอ่านกลับค่าเดิมทุกตัว ส่วนกฎ `IsValid` ที่เข้มขึ้น (รวม `MirroredPairs` และการถอนการยืนยันเมื่อเปลี่ยนขนาดสนาม ตามรีวิว R1) มีผลเฉพาะคาลิเบรตที่บันทึกใหม่ · **v1.6 (ยังไม่ทำ):** เก็บ id จุดสำเร็จรูปต่อคู่ เพื่อให้คู่จุดอยู่รอดเมื่อเปลี่ยนขนาดสนาม (ตอนนี้เก็บแค่เมตร จึงโหลดคู่ที่ไม่ตรงแบบสนามใหม่ไม่ได้) (ยังไม่มีใครบันทึกคาลิเบรตก่อน T16) |
| v1.6 | 2026-12-10 | T16m, T20a | **`TrackPoint.Pitch`/`InPitch` และ `BallPoint` พิกัดสนาม เป็นค่าที่โปรแกรมคำนวณ (derived)** จาก `Foot` ด้วยคาลิเบรตที่ valid กับขนาดสนามปัจจุบันเท่านั้น: นอกช่วง/ไม่มีคาลิเบรต/ขนาดสนาม UNKNOWN = `Unknown(NoCalibration)` · w ≤ 0 หรือไม่ใช่ตัวเลข = `Unknown(Ambiguous)` · `InPitch` = 0 ≤ X ≤ L และ 0 ≤ Y ≤ W (บนเส้นนับว่าใน) · คำนวณใหม่ได้ทุกเมื่อโดยไม่แตะ box/foot/source/confidence/pin · ตาราง `pitch_projection` (video_id, fingerprint, completed_at) บอกว่าคำนวณครบด้วยอินพุตชุดไหน เขียนหลังคำนวณครบเท่านั้น · **สถิติจากแท็ก (T20a):** แยกประเภทเหตุการณ์ด้วย `CodeButton.SpadlType` ของเทมเพลตเวอร์ชันที่ event ใช้ (ไม่ผูกกับชื่อ `Code`) · พิกัดที่ปรับทิศ "บุกซ้ายไปขวา" คำนวณตอนอ่าน ไม่เขียนทับข้อมูลดิบ: `TowardG2` = เดิม, `TowardG1` = (L−X, W−Y), ทิศ UNKNOWN = พิกัดที่ปรับเป็น `Unknown(NotTagged)` · ค่าที่ไม่รู้ (ทีม ผู้เล่น ผล ครึ่ง ตำแหน่ง) นับแยกเป็นกลุ่ม UNKNOWN ห้ามตัดทิ้งหรือเดา |
| v1.7 | 2026-12-10 | T18b | **แก้แทร็กโดยคน:** รวม (`Merge`) ทำได้เฉพาะแทร็กที่ไม่มีเฟรมซ้อนกันและตัวตนที่คนตั้งไม่ขัดกัน มิฉะนั้นปฏิเสธ (ไม่เลือกแทนคน) · แยก (`Split`) ที่เฟรม f ได้แทร็กใหม่ที่ตัวตนเป็น `Unknown(NotTagged)` · ลบ = soft delete + ปักหมุด (ไม่แสดง ไม่นับในสถิติ และนำเข้ารอบใหม่ไม่สร้างกลับเงียบ ๆ: แทร็กใหม่ที่ตรงกับแทร็กที่ลบตามกฎ §6 ข้อ 3 เป็น "ข้อเสนอ" ให้คนตัดสิน) · ทุกคำสั่งมี CommandId, audit ก่อน/หลัง, ปักหมุดแทร็กที่เกี่ยวข้อง และ undo/redo ได้ (ประวัติแยกจากการแท็ก) · **`Track.CvTeamLabel`** (`a`/`b`/`none`/`unknown`, ข้อมูลเก่า = `Unknown(MissingData)`) เก็บป้ายกลุ่มสีที่ CV ให้ · ตั้ง mapping a/b ของ `CvRun` ภายหลังได้ และอัปเดตทีมเฉพาะแทร็กที่ตัวตนยังเป็น `Source=Cv` |
| v1.8 | 2026-12-10 | T16p | `Calibration` เพิ่ม `model_kind` (`Homography` \| `Cylinder`, ข้อมูลเก่าและค่าเริ่มต้น = `Homography`) และ `model_params` (JSON array: `[]` สำหรับ homography; cylinder = `[f, cy]` หน่วย px, `cx` = ครึ่งความกว้างภาพคงที่ ไม่เก็บ) · `homography` ของ cylinder = homography จากภาพที่ถูกทำให้ตรงแล้ว (ระนาบอุดมคติ) -> สนาม (9 ค่า) · แปลงได้ทั้ง ภาพ->สนาม และ สนาม->ภาพ · valid เมื่อ: จุดใช้ >= 8 (`MinPairs`), ทุกค่า finite, 100 <= f <= 20000, ไม่ร่วมเส้นตรง, จุดคลิกครอบคลุม >= ครึ่งความกว้างภาพ, ลู่เข้า, ไม่เป็นภาพกลับด้าน, rms <= 0.5% ของเส้นทแยงภาพ, ค่าคลาดจุดตรวจเฉลี่ย <= 1.0 ม. · ไม่ valid = เก็บคู่จุดไว้ แต่ `homography` เป็นศูนย์ 9 ตัวและ `model_params` ว่างได้ · fingerprint ของ pitch_projection (T16m) รวมชนิดและพารามิเตอร์ของทุก calibration ที่ใช้ได้ (แถว homography ข้อความเดิม) · schema 6 -> 7 (`0007_calibration_model`) · ช่วงมุมมองที่รองรับ: |θ| < 1.4 rad (~160°) พาโนรามา ≥ 180° ใช้แบบนี้ไม่ได้ · ส่งออก (export-v1) ต้องมี `model_kind` และ `model_params` |
| v1.9 | 2026-12-15 | T28 | เพิ่ม `PitchMask(VideoId, Vertices, Source, UpdatedBy, UpdatedAt)` และตาราง `video_pitch_masks` (`strict`, `video_id PK references videos(video_id)`, `vertices_json`, `source in ('Human','Cv')`, `updated_by`, `updated_at`) ผ่าน migration `0009_pitch_polygon.sql` (schema 8 -> 9, สร้างไฟล์สำรอง `.bak-8` อัตโนมัติ) · บังคับจำนวนจุดยอด ≥ 3 จุดที่เป็นตัวเลขจำกัด (`double.IsFinite`) และทุกการบันทึก/ลบเขียน `AuditEntry` (`SavePitchMask` / `DeletePitchMask`) · เมื่อมีแถวของวิดีโอ หน้าสร้างค่าตั้ง CV (`ReviewTracksConfigFactory`) ส่ง `Vertices` ไปเป็น `pitch_polygon` ใน `config.json` (cv-io-v1 §2); เมื่อไม่มีแถวคง `pitch_polygon = null` (UNKNOWN) |
