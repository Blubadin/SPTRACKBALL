# สัญญา domain-v1: โมเดลข้อมูลหลักของ SPTRACKBALL

- **สถานะ:** v1 (T00, 2 ธ.ค. 2026) · ผู้เขียน: Claude · ผู้ใช้: T06 (Storage), T08–T12 (แท็ก), T15 (CvHost), T18–T23 (ตรวจแทร็ก/วิเคราะห์)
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
- หน่วยเป็นเมตร ขนาดสนามเก็บต่อแมตช์ (`PitchLength`, `PitchWidth`) ค่าเริ่มต้น 105 × 68 แต่ห้ามเดาขนาดสนามจริง ถ้าไม่รู้ให้เป็น UNKNOWN แล้วให้หน้าคาลิเบรตถาม
- **จุดเริ่ม (0,0):** มุมสนามที่อยู่ซ้ายสุดของภาพบนเส้นข้างฝั่งใกล้กล้อง
  - แกน **X** ไปตามเส้นข้างจากซ้ายไปขวาของภาพ (0…L)
  - แกน **Y** ไปจากเส้นข้างฝั่งใกล้กล้องไปฝั่งไกล (0…W)
- **ทิศทางเล่น** เก็บแยกต่อทีมต่อช่วงเวลา: `AttackingDirection` = `PositiveX` / `NegativeX` / UNKNOWN
  - การวิเคราะห์ที่ต้องการ "บุกจากซ้ายไปขวาเสมอ" ให้ใช้ฟังก์ชันปรับทิศ ห้ามเก็บค่าที่ปรับแล้วทับข้อมูลดิบ
- พิกัดที่อยู่นอกสนามเก็บได้ (ค่าติดลบ หรือมากกว่า L/W) เพราะเป็นข้อมูลจริง

## 4. Entity
| Entity | ฟิลด์หลัก | หมายเหตุ |
|---|---|---|
| `Project` | `Id`, `SchemaVersion`, `CreatedAt`, `AppVersion` | ไฟล์ `.sptb` ไฟล์เดียว |
| `Video` | `VideoId`, `OriginalPath`, `Width`, `Height`, `FrameCount`, `FrameRateNum/Den`, `IsConstantFrameRate`, `DurationTicks` | ค่าทั้งหมดได้จาก `IVideoPlayer.OpenAsync` ถ้าเป็น VFR ต้องแปลงเป็น CFR ตอนนำเข้า (ข้อเสนอจาก T04) หรือห้ามใช้กับ CV |
| `Match` | `Id`, `Title`, `Date` (Known), `Competition` (Known), `Venue` (Known), `PitchLength/Width` (Known), `HomeTeamId`, `AwayTeamId` | |
| `Period` | `MatchId`, `Index` (1,2,ต่อเวลา…), `VideoId`, `Span` (FrameSpan, Known ทั้งสองปลาย) | แมตช์หนึ่งมีหลายวิดีโอได้ |
| `Team` | `Id`, `Name`, `ShortName`, `KitPrimary` (Rgb), `KitSecondary` (Known Rgb), `GoalkeeperKit` (Known Rgb), `IsSavedForReuse` | สีชุดตอนตั้งแมตช์ คนใส่ (T07) และ T14 ใช้เป็นค่าตั้งต้น |
| `Player` | `Id`, `TeamId`, `DisplayName`, `ShirtNumber` (Known int), `Position` (Known) | ผู้เล่นไม่บังคับตอนแท็ก (F-11) |
| `AttackingDirection` | `MatchId`, `PeriodIndex`, `TeamId`, `Direction` (Known) | |
| `CodeTemplate` | `Id`, `Name`, `Level` (`Basic`/`Standard`/`Research`/`Custom`), `Version` | สเปกอยู่ใน `docs/specs/tagging-and-gamepad.md` |
| `CodeButton` | `TemplateId`, `Code` (ASCII ไม่มีช่องว่าง), `LabelTh`, `LabelEn`, `Kind` (`Instant`/`Duration`), `LeadFrames`, `LagFrames`, `RequiresLocation`, `AllowsEndLocation`, `Outcomes[]`, `Descriptors[]`, `SpadlType` (Known), `Hotkey`, `PadBinding` | |
| `Event` | `Id` (GUID), `MatchId`, `VideoId`, `Code`, `Span` (Instant: Start=End), `TeamId` (Known), `PlayerId` (Known), `Location` (Known PitchPoint), `EndLocation` (Known), `Outcome` (Known), `Descriptors` (map), `TimeQuality`, `LocationSource` (`Human`/`Inferred`/UNKNOWN), `Source`, `Confidence`, `CreatedBy`, `CreatedAt` | ส่วนตำแหน่งที่ CV เติม: `LocationSource=Inferred` และต้องอ้าง `TrackId` กับเฟรมที่ใช้ |
| `TimeQuality` | `VideoTagged` (แท็กจากวิดีโอ แต่ยังไม่ได้ยืนยันระดับเฟรม), `FrameVerified` (คนยืนยันเฟรมแล้ว), หรือ UNKNOWN | ลอกแนวคิดมาจาก v2 `docs/contracts/time-quality.md` |
| `CvRun` | `Id`, `VideoId`, `ManifestJson` (ทั้งก้อน), `ContractVersion`, `ImportedAt`, `Status` | หนึ่งแถวต่อการนำเข้าผล CV หนึ่งครั้ง |
| `Track` | `Id`, `CvRunId` (null ถ้าคนสร้าง), `Role` (Known: `Player`/`Goalkeeper`/`Referee`/`Other`), `TeamId` (Known), `PlayerId` (Known), `Source`, `Confidence` | `TrackId ≠ PlayerId` ตัวตนของแทร็กต้องให้คนยืนยันก่อนใช้ในสถิติรายคน |
| `TrackPoint` | `TrackId`, `Frame`, `BBox` (ImagePoint × 2), `Foot` (ImagePoint), `Pitch` (Known PitchPoint), `InPitch` (Known bool), `Source`, `Confidence` | |
| `BallPoint` | `VideoId`, `Frame`, `Image` (Known), `Pitch` (Known), `Visible` (Known bool), `Source`, `Confidence` | จาก T17 หรือคนแก้ |
| `Calibration` | `Id`, `VideoId`, `ValidSpan` (FrameSpan), `Pairs[]` (ImagePoint ↔ PitchPoint, ≥ 4 คู่), `Homography` (3×3), `ReprojectionErrorPx`, `CheckErrorM` (Known), `IsValid` | ถ้า `IsValid=false` ห้ามแปลงพิกัดเป็นสนาม (ต้องได้ UNKNOWN(`NoCalibration`)) |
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
- **ลบ Event เป็น soft delete** (เก็บไว้ใน AuditEntry) เพื่อให้ undo ได้

## 6. การนำเข้าผล CV ซ้ำ (คนชนะ CV)
1. การนำเข้าแต่ละครั้งสร้าง `CvRun` ใหม่ แล้วแถวจาก CV ของรอบเก่าที่คนยังไม่ได้แตะจะถูกแทนที่ทั้งชุด
2. แถวที่ `Source = Human` ห้ามลบหรือแก้ทุกกรณี ได้แก่ TrackPoint ที่คนลากแก้, BallPoint ที่คนวาง, การจับคู่ Track ↔ Player, Role หรือ Team ที่คนกำหนด
3. **ตัวตนที่คนยืนยันแล้วต้องย้ายไปแทร็กรอบใหม่:**
   - จับคู่ด้วยค่า IoU เฉลี่ยของกรอบในเฟรมที่ซ้อนทับกัน ≥ 0.5 และช่วงเฟรมซ้อนกัน ≥ 50%
   - ถ้าหาคู่ไม่เจอหรือได้หลายคู่ ห้ามเดา ให้ติดธง "ต้องตรวจ" ในหน้า T18
4. ทุกการนำเข้าต้องเขียน AuditEntry

## 7. ไม่อยู่ในสัญญานี้
รูปแบบไฟล์ผลลัพธ์ของ CV (อยู่ใน `cv-io-v1.md`), ผังปุ่มและเทมเพลต (อยู่ใน `docs/specs/tagging-and-gamepad.md`), schema SQLite จริง (T06 ออกแบบจากตารางนี้)
