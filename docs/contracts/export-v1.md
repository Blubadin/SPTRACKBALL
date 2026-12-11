# สัญญา export-v1: ส่งออกข้อมูลดิบ (CSV, Parquet, พจนานุกรมข้อมูล, Sportscode XML)

- **สถานะ:** v1.1 (T21b, 11 ธ.ค. 2026: เพิ่ม 3 ตารางสถิติจากแทร็กต่อท้าย ส่งออกเมื่อผู้ใช้เลือก ตาราง 12 ตารางเดิมและไฟล์ที่ไม่เลือกสถิติไม่เปลี่ยนแม้แต่ไบต์เดียว) ต่อจาก v1.0 (T23, 10 ธ.ค. 2026) · ผู้เขียน: Claude Sonnet 5.5 (ร่าง, รอ Opus รีวิว) · ผู้ใช้: นักวิจัย/อาจารย์ที่ต้องเอาข้อมูลไปวิเคราะห์ต่อใน R, Python, SPSS, Excel (F-14, F-36) และโปรแกรม Hudl Sportscode
- **ชื่อรูปแบบ (`export_format` ใน manifest):** `sptb-export-v1`
- **การเปลี่ยนแปลง:** เพิ่มตารางใหม่หรือเพิ่มคอลัมน์ **ต่อท้าย** ตารางได้โดยไม่เปลี่ยนชื่อรูปแบบ (ผู้อ่านต้องอ่านคอลัมน์ตาม**ชื่อ** ไม่ใช่ตามตำแหน่ง) ส่วนการเปลี่ยนความหมาย ลบ เปลี่ยนชนิด เปลี่ยนหน่วย หรือเปลี่ยนลำดับแถวของคอลัมน์ที่มีอยู่ ต้องออกเป็น `sptb-export-v2`
- ชื่อไฟล์ ชื่อคอลัมน์ และค่าในไฟล์เป็นภาษาอังกฤษ ส่วนคำอธิบายอยู่ใน `data_dictionary` เป็นไทยและอังกฤษ
- โค้ดที่เขียน: `src/Sptb.Storage/Export/**` (รายการคอลัมน์อยู่ที่ `ExportSchema.cs` ที่เดียว ไฟล์ข้อมูล พจนานุกรม และตารางใน §7 ของเอกสารนี้สร้างจากรายการเดียวกัน และเทสต์ `ExportContractTests` เทียบ §7 กับโค้ดทุกครั้ง)

## 1. หลักที่สัญญานี้บังคับ (มาจาก MASTER §3)
1. **ไม่รู้ = ว่าง + เหตุผล:** ค่าที่ไม่รู้ **ว่าง** (CSV: ไม่มีอักขระ, Parquet: null) และมีคอลัมน์ `<ชื่อ>_unknown_reason` บอกเหตุผล ห้ามใช้ 0, −1, `NaN`, `"null"`, `"UNKNOWN"` หรือข้อความอื่นแทนความไม่รู้ (§4)
2. **เวลาอ้างอิงเดียวคือเฟรม:** ทุกแถวที่มีเวลาเก็บ `frame` (และ `video_id`) เป็นหลัก คอลัมน์ `*_time_s` เป็นค่าที่คำนวณจากเฟรมกับเฟรมเรตของวิดีโอเพื่ออ่านง่ายเท่านั้น (§5)
3. **ทำซ้ำได้:** ส่งออกข้อมูลชุดเดียวกันซ้ำ จะได้ไฟล์ข้อมูล **ไบต์ต่อไบต์เท่าเดิม** (ลำดับแถวคงที่, ตัวเลขไม่ขึ้นกับภาษาของเครื่อง, ไม่มีเวลาหรือสุ่มปนในไฟล์ข้อมูล) ค่าเดียวที่เปลี่ยนคือ `created_at_utc` ใน `manifest.json` (§8)
4. **ไม่เดา:** คอลัมน์ที่โปรแกรมคำนวณเอง (ตำแหน่งสนามของจุดแทร็ก ตำแหน่งที่หมุนให้ทีมบุกซ้ายไปขวา เวลาจากเฟรม ครึ่ง) เป็น UNKNOWN เมื่อวัตถุดิบที่ต้องใช้ไม่ครบ ไม่ใช้ค่าประมาณ
5. **ส่งออกอย่างเดียว ไม่แก้โปรเจกต์:** การส่งออกอ่านโปรเจกต์ใน transaction อ่านอย่างเดียวหนึ่งรอบ (ทุกไฟล์เห็นข้อมูล ณ จุดเวลาเดียวกัน) และไม่เขียนอะไรกลับ ไม่มี migration

## 2. ไฟล์ที่ได้
โฟลเดอร์ปลายทางหนึ่งโฟลเดอร์ต่อการส่งออกหนึ่งครั้ง (หน้า Analyze สร้างโฟลเดอร์ย่อยชื่อ `sptb-export_<ชื่อแมตช์>_<yyyyMMdd-HHmmss>` ในโฟลเดอร์ที่ผู้ใช้เลือก):

| ไฟล์ | เมื่อไหร่ | เนื้อหา |
|---|---|---|
| `match.csv`, `teams.csv`, `players.csv`, `videos.csv`, `halves.csv`, `events.csv`, `tracks.csv`, `track_points.csv`, `ball_points.csv`, `calibrations.csv`, `calibration_pairs.csv`, `cv_runs.csv` | เลือก CSV | ตาราง 12 ตาราง (§7) |
| `<ตารางเดียวกัน>.parquet` | เลือก Parquet | **แถวและคอลัมน์เดียวกับ CSV ทุกค่า** (§3) |
| `data_dictionary.csv`, `data_dictionary.md` | เสมอ | พจนานุกรมข้อมูลไทย+อังกฤษ: หนึ่งแถวต่อหนึ่งคอลัมน์ของทุกไฟล์ (รวมของ `data_dictionary` เอง) |
| `sportscode.xml` หรือ `sportscode_<12 ตัวแรกของ video_id>.xml` | เลือก Sportscode และมีเหตุการณ์ที่หาเวลาได้ | §9 |
| `manifest.json` | เสมอ | §8 |

- **ขอบเขตของข้อมูล:** `events`, `players`, `teams`, `halves` เป็นของแมตช์ที่เลือก ส่วน `videos`, `tracks`, `track_points`, `ball_points`, `calibrations`, `calibration_pairs`, `cv_runs` เป็นของ**ทุกวิดีโอที่ผูกกับโปรเจกต์** (โมเดลข้อมูลปัจจุบันไม่มีการผูกแทร็กกับแมตช์ ถ้าโปรเจกต์มีหลายแมตช์ต้องกรองตาม `video_id` ที่อยู่ใน `halves`)
- **สิ่งที่ไม่ส่งออก:** เหตุการณ์ที่ถูกลบ (นับไว้ใน `manifest.left_out.deleted_events`) · แทร็กที่ถูกลบ (นับไว้ใน `left_out.deleted_tracks`; ส่งออกเมื่อเลือก "รวมแทร็กที่ลบ" โดยมี `is_deleted = true`) · พาธไฟล์วิดีโอ (`original_path`: อาจมีชื่อคนหรือเครื่อง; ใช้ `video_id` ซึ่งเป็น SHA-256 ของไฟล์ระบุวิดีโอแทน) · audit log, playlist (ยกเว้นชื่อ playlist ที่ไปอยู่ในป้ายของ Sportscode)
- **พาธของเครื่องผู้ใช้ใน manifest ของ CV:** `cv_runs.manifest_json` และ `config_effective_json` มาจาก manifest ที่ CV เขียนซึ่งมีพาธวิดีโอและอาจมีพาธอื่นใน config จึง**ตัดออกก่อนส่งออก**: `video.path` เป็น `null` และข้อความใด ๆ ที่เป็นพาธเต็ม (`C:\...`, `\\server\...`, `/home/...`) เหลือเฉพาะชื่อไฟล์ (ส่วนอื่นเหมือนเดิมทุกตัวอักษร) · `cv_runs.manifest_sha256` คือ SHA-256 ของข้อความ manifest **ต้นฉบับที่เก็บในโปรเจกต์** (ก่อนตัดพาธ) เพื่อให้คนที่มีโปรเจกต์ตรวจที่มาของสำเนาที่ตัดแล้วได้ · manifest ที่ไม่ใช่ JSON object อ่านไม่ได้จึงปฏิเสธการส่งออกทั้งหมด (`Corrupt`) ไม่ส่งออกดิบ
- **ชื่อแมตช์ตั้งต้น:** แมตช์ที่เกิดจากการแท็กก่อนตั้งแมตช์ในหน้า Match Setup มี `title = __sptb_default_match__` ส่งออกตามที่เก็บ ไม่แปลง

## 3. รูปแบบไฟล์
**CSV:** UTF-8 **มี BOM** (Excel บน Windows เปิดภาษาไทยถูก) · ตัวคั่น `,` · ขึ้นบรรทัดใหม่ `\r\n` ทุกบรรทัดรวมบรรทัดสุดท้าย · RFC 4180: ช่องที่มี `,` `"` `\r` หรือ `\n` ครอบด้วย `"` และ `"` ซ้อนเป็น `""` · บรรทัดแรกคือชื่อคอลัมน์ · **ช่องว่างคือ null เสมอ** (ไม่มีค่าที่เป็นสตริงว่างในรูปแบบนี้ ตัวเขียนปฏิเสธ `""` ด้วยข้อผิดพลาด `Corrupt` · คอลัมน์ `unit`, `reason_column`, `values` ของ `data_dictionary` เป็น `structural` ว่าง = ไม่มี)
- ตัวเลข: ไม่ขึ้นกับภาษาของเครื่อง (`InvariantCulture`) · จำนวนเต็มไม่มีตัวคั่นหลักพัน · ทศนิยมใช้จุด ใช้ตัวอักษรสั้นที่สุดที่อ่านกลับได้ค่าเดิมทุกบิต (round-trip) เช่น `0.1`, `1E-05` ไม่มี `NaN`/`Infinity` (ตัวเขียนปฏิเสธด้วยข้อผิดพลาด `Corrupt` แทนที่จะเขียนเป็นค่าอื่น)
- บูลีน: `true` / `false` เท่านั้น · เวลาแบบ ISO-8601 UTC (`2026-12-10T08:30:00.0000000+00:00`; ตามที่ Storage เก็บ)

**Parquet:** ชนิด INT64, DOUBLE, BOOLEAN, UTF-8 string (ตรงกับ `int64`, `float64`, `bool`, `string` ใน `data_dictionary`) · คอลัมน์ที่เป็น `never` เป็น required ที่เหลือ optional (ว่าง = null) · row group ละไม่เกิน 50,000 แถว · ไม่มี dictionary ภายนอกหรือ metadata พิเศษ · อ่านกลับด้วย pandas, pyarrow, R arrow, Parquet.Net ได้

**CSV กับ Parquet ต้องตรงกัน:** ทุกแถว ทุกคอลัมน์ ทุกค่า ลำดับแถวและคอลัมน์เหมือนกัน (เทสต์ตรวจ)

**ข้อควรระวังของผู้ใช้ไฟล์:** ช่องข้อความที่ผู้ใช้พิมพ์เอง (ชื่อผู้เล่น ผลของเหตุการณ์ คำบรรยาย) ส่งออกตามที่เก็บ ไม่ได้กรองอักขระที่ขึ้นต้นด้วย `=`, `+`, `-`, `@` ซึ่ง Excel อาจตีเป็นสูตร (CSV formula injection) เพื่อไม่ให้ข้อมูลดิบเพี้ยน ถ้าจะเปิดไฟล์ที่มาจากคนอื่นใน Excel ให้นำเข้าเป็นข้อความ

**อ่านไฟล์ให้ถูก (ช่องว่าง = null ไม่ใช่ข้อความ "NA"):**
```python
# pandas: อย่าให้ "NA", "None", "null" ที่เป็นข้อความจริง (เช่น ชื่อผู้เล่น) กลายเป็น NaN; ช่องว่างเท่านั้นคือ null
import pandas as pd
events = pd.read_csv("events.csv", encoding="utf-8-sig", keep_default_na=False, na_values=[""])
events_parquet = pd.read_parquet("events.parquet")   # null อยู่แล้ว
```
```r
# R (readr): ช่องว่างเท่านั้นคือ NA
library(readr)
events <- read_csv("events.csv", na = "", locale = locale(encoding = "UTF-8"))
# R (arrow): arrow::read_parquet("events.parquet")
```
ค่าเดียวกันในคอลัมน์ `<ชื่อ>_unknown_reason` บอกว่าทำไมจึงว่าง ใช้กรองหรือแยกประเภท UNKNOWN ได้

## 4. UNKNOWN: ว่าง + เหตุผล (กฎสำคัญที่สุดของสัญญานี้)
คอลัมน์แต่ละตัวมี `nullability` ใน `data_dictionary` เป็นอย่างใดอย่างหนึ่ง:

| `nullability` | ความหมาย |
|---|---|
| `never` | ไม่เคยว่าง (CSV: ไม่ว่าง; Parquet: required) |
| `unknown` | ว่าง = **UNKNOWN** และ**ต้อง**มีเหตุผลในคอลัมน์ที่ระบุใน `reason_column` (ค่าตรงกับเหตุผลเสมอ: ค่าว่าง ⇔ เหตุผลไม่ว่าง) |
| `structural` | ว่างเพราะโครงสร้างข้อมูล ไม่ใช่ "ไม่รู้" (เช่น `cv_run_id` ของแทร็กที่คนวาดเอง, `first_frame` ของแทร็กที่ไม่มีจุด) ไม่มีคอลัมน์เหตุผล |
| `reason` | เป็นคอลัมน์เหตุผลเอง: ว่างเมื่อรู้ค่า, ไม่เช่นนั้นเป็นชื่อเหตุผลหนึ่งใน 7 ชื่อด้านล่าง |

**ชื่อเหตุผล** (ตรงกับ `UnknownReason` ใน domain-v1 §2): `NotObserved` (ไม่เห็นในภาพ) · `NotTagged` (ยังไม่มีใครกรอก) · `LowConfidence` (ผู้ผลิตข้อมูลไม่มั่นใจพอ) · `NoCalibration` (ไม่มีคาลิเบรตที่ valid จึงไม่มีพิกัดสนาม) · `Ambiguous` (เป็นได้มากกว่าหนึ่งอย่าง) · `NotApplicable` (ฟิลด์นี้ไม่มีความหมายในกรณีนี้) · `MissingData` (ข้อมูลเก่าหรือผู้ผลิตไม่ได้ให้)

- **ค่าหลายคอลัมน์ที่รู้หรือไม่รู้พร้อมกัน** (เช่น `location_x_m`+`location_y_m`, `h00`..`h22`, `kit_lab_l/a/b`) ใช้คอลัมน์เหตุผลเดียวต่อกลุ่ม ชื่อ `<กลุ่ม>_unknown_reason` อยู่ท้ายกลุ่ม · ค่าเดี่ยวมีคอลัมน์เหตุผลของตัวเองอยู่**ถัดจากค่านั้น**
- **เฟรมที่ไม่มีแถว:** ใน `track_points` และ `ball_points` เฟรมที่ไม่มีแถวคือ "ไม่รู้" ไม่ใช่ "ไม่เจอ" (สำหรับบอล "ไม่เจอที่ตัวตรวจยืนยัน" คือแถวที่ `state = NotVisible`; ตัวตรวจไม่เจอและไม่รู้เป็น `state` ว่างพร้อมเหตุผล) เฟรมนอกช่วง `frames_start..frames_end` ของรอบ CV (`cv_runs`) ยิ่งไม่รู้
- **ข้อความที่ผู้ใช้ปล่อยว่างหรือมีแต่ช่องว่าง = "ไม่ได้กรอก" ไม่ทำให้การส่งออกล้ม:** ก่อนเขียน ตัวส่งออกแปลงข้อความว่าง/ช่องว่างล้วนเป็น null: คอลัมน์ที่มี `_unknown_reason` (`competition`, `venue`, `position`, `outcome`, `confirmed_by`, ป้ายปุ่ม `label_th`/`label_en`) ได้เหตุผล `NotTagged` ส่วนคอลัมน์ข้อความที่ปกติต้องมีค่าแต่ฐานข้อมูลเก็บเป็นว่างได้ (`match.title`, `teams.name`, `teams.short_name`, `players.display_name`) เป็น `structural` ว่าง = ไม่ได้กรอก · ข้อความที่มีตัวอักษรจริงส่งออกตามที่เก็บทุกตัวอักษร (ไม่ตัดช่องว่างหัวท้าย) · ป้าย Sportscode ที่ไม่มีข้อความจะไม่ถูกเขียน · ค่าในรายการโมเดล/อุปกรณ์/provider ของ manifest CV ที่ว่างนับเป็น "ไม่มีข้อมูล" (`MissingData`) · `TableOutput.Text("")` ยังปฏิเสธด้วย `Corrupt` เป็นด่านสุดท้ายเท่านั้น (ไม่ควรเกิดแล้ว)
- **ผลที่คำนวณจากค่าที่ไม่รู้ก็ไม่รู้:** เช่น `location_attack_*` เป็น UNKNOWN เมื่อไม่รู้ตำแหน่ง ไม่รู้ทิศบุก หรือ (ถ้าต้องกลับด้าน) ไม่รู้ขนาดสนาม โดยใช้เหตุผลเดียวกับ `AttackNormalizer` ของหน้า Analyze (ตำแหน่งไม่รู้ = เหตุผลของตำแหน่ง, ไม่รู้ทิศ = `NotTagged`, ไม่รู้ขนาดสนาม = เหตุผลของขนาดสนาม)
- **`events.location_track_id` อาจชี้ไปยังแทร็กที่ไม่อยู่ในไฟล์:** ตำแหน่งที่ CV เติม (`location_source = Inferred`) อ้างแทร็กที่ใช้เติม ถ้าแทร็กนั้นถูกลบภายหลังและเลือกไม่รวมแทร็กที่ลบ จะไม่มีแถวใน `tracks.csv` ที่มี `track_id` นั้น (ตำแหน่งที่เติมแล้วยังอยู่ตามเดิม) · ส่งออกแบบรวมแทร็กที่ลบจะมีแถวนั้น (`is_deleted = true`)
- **ค่าที่ทำให้ห้ามเดา:** `half_index` ใช้กฎเดียวกับหน้า Analyze (ครึ่งเดียวของวิดีโอนั้นที่ช่วงเฟรมที่รู้ครบทั้งสองปลายครอบ `start_frame`; ไม่มี = `NotApplicable`; มีหลายครึ่ง หรือมีครึ่งที่รู้ปลายไม่ครบซึ่งอาจครอบ = `Ambiguous`)

## 5. หน่วยและระบบพิกัด
- **พิกัดสนาม (`*_x_m`, `*_y_m`)** หน่วยเมตร ตามแบบสนาม domain-v1 §3: แกน X วิ่งตามความยาวสนามจากเส้นประตู G1 ไป G2 (`0..L`) แกน Y วิ่งตามความกว้างจากเส้นข้าง T1 ไป T2 (`0..W`) G1 คือประตูที่ทีมเหย้าป้องกันในครึ่งแรก ค่าที่เก็บไว้ (`location_*`, `end_location_*`, `pitch_*`) เป็น**ค่าดิบ ไม่หมุน**
- **พิกัดที่ปรับให้ทีมบุกซ้ายไปขวา (`*_attack_*`)**: `TowardG2` = ค่าเดิม, `TowardG1` = `(L − X, W − Y)` เมื่อ L, W คือ `pitch_length_m`, `pitch_width_m` ของ `match` (ต้องรู้ทั้งคู่ ไม่เช่นนั้น UNKNOWN) ทิศมาจาก `halves` ของทีมที่ทำเหตุการณ์ในครึ่งนั้น
- **พิกัดภาพ (`*_px`)** หน่วยพิกเซลของภาพที่แสดง (ไม่หมุน) จุดเริ่ม (0, 0) อยู่มุมซ้ายบน X ไปขวา Y ลงล่าง ตรงกับ cv-io-v1
- **เวลา:** `frame` คือลำดับเฟรมที่ decode ได้ เริ่มที่ 0 ตามดัชนีเฟรมของวิดีโอ (ตรงกับ cv-io-v1 §3) `*_time_s` = `frame × frame_rate_den ÷ frame_rate_num` วินาทีนับจากต้นไฟล์วิดีโอ (ไม่ใช่จากต้นครึ่ง; เวลาจากต้นครึ่งคือ `time_in_half_s` = `frame_in_half × den ÷ num`) **ใช้เฉพาะเมื่อ `is_constant_frame_rate = true`** วิดีโอที่เฟรมเรตไม่คงที่ได้ `*_time_s` เป็น UNKNOWN (`NotApplicable`) ให้ใช้ `frame` กับ `video_id` แทน
- **ออฟเซ็ตของครึ่ง:** ครึ่งเริ่มที่ `halves.start_frame` ของวิดีโอนั้น (ครึ่งสองมักไม่เริ่มที่เฟรม 0) `events.frame_in_half` = `start_frame − halves.start_frame`
- **ความมั่นใจ (`confidence`, `*_confidence`)** 0–1 ของผู้ผลิตข้อมูล (คน/CV); คนกรอกเองไม่มีความมั่นใจ (UNKNOWN `NotApplicable`)
- **สีเสื้อ:** `#RRGGBB` (sRGB) ในตาราง `teams` · ค่า CIELAB (L*, a*, b*) ของสีเสื้อที่ CV ตรวจพบในตาราง `tracks`

## 6. ลำดับแถว (เพื่อให้ผลเหมือนเดิมทุกครั้ง)
| ตาราง | ลำดับ |
|---|---|
| `match` | แถวเดียว |
| `teams` | เหย้า แล้วเยือน |
| `players` | ทีมเหย้าก่อน แล้ว เบอร์เสื้อ (ไม่รู้ไว้ท้าย), ชื่อที่แสดง (ลำดับตัวอักษรแบบ ordinal), `player_id` |
| `videos` | `video_id` |
| `halves` | `half_index`, `video_id` |
| `events` | `video_id`, `start_frame`, `end_frame`, `event_id` (เหมือนตาราง event ของหน้า Analyze ที่เรียงตามวิดีโอ เฟรม เฟรมจบ รหัส) |
| `tracks` | `video_id`, `cv_run_id` (ไม่มีก่อน), `cv_track_id`, `track_id` |
| `track_points` | ตามลำดับแทร็กใน `tracks` แล้วตาม `frame` |
| `ball_points` | `video_id`, `frame` |
| `calibrations` | `video_id`, `valid_start_frame`, `calibration_id` |
| `calibration_pairs` | ตามลำดับของ `calibrations` แล้ว `pair_index` |
| `cv_runs` | `video_id`, `imported_at`, `cv_run_id` |

## 7. ตารางและคอลัมน์ (สร้างจากโค้ด; เทสต์ตรวจว่าตรงกับ `ExportSchema`)
คอลัมน์ `null`: `never` / `unknown` / `structural` / `reason` ตาม §4 · `type` ตรงกับ Parquet (INT64, DOUBLE, BOOLEAN, UTF-8)

<!-- BEGIN GENERATED: data-dictionary -->
# SPTRACKBALL data dictionary / พจนานุกรมข้อมูล

Format / รูปแบบ: sptb-export-v1

## match

- TH: แมตช์ที่ส่งออก (1 แถว)
- EN: The exported match (1 row)
- Order / ลำดับแถว: single row

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | match_id | string | guid | never |  | รหัสแมตช์ | Match id |  |
| 2 | title | string |  | structural |  | ชื่อแมตช์ (แมตช์ที่เกิดจากการแท็กก่อนตั้งแมตช์ในหน้า Match Setup ชื่อ __sptb_default_match__; ว่าง = ไม่ได้กรอก) | Match title (a match made by tagging before Match Setup is titled __sptb_default_match__; empty = not entered) |  |
| 3 | match_date | string | yyyy-MM-dd | unknown | match_date_unknown_reason | วันที่แข่ง | Match date |  |
| 4 | match_date_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ match_date (ว่างเมื่อรู้ค่า) | Why match_date is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 5 | competition | string |  | unknown | competition_unknown_reason | รายการแข่งขัน | Competition |  |
| 6 | competition_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ competition (ว่างเมื่อรู้ค่า) | Why competition is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 7 | venue | string |  | unknown | venue_unknown_reason | สนามแข่ง | Venue |  |
| 8 | venue_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ venue (ว่างเมื่อรู้ค่า) | Why venue is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 9 | pitch_length_m | float64 | m | unknown | pitch_length_m_unknown_reason | ความยาวสนาม (UNKNOWN จนกว่าผู้ใช้กดยืนยัน ค่าเสนอ 105 ไม่นับ) | Pitch length (UNKNOWN until a person confirms it; the suggested 105 does not count) |  |
| 10 | pitch_length_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ pitch_length_m (ว่างเมื่อรู้ค่า) | Why pitch_length_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 11 | pitch_width_m | float64 | m | unknown | pitch_width_m_unknown_reason | ความกว้างสนาม (UNKNOWN จนกว่าผู้ใช้กดยืนยัน ค่าเสนอ 68 ไม่นับ) | Pitch width (UNKNOWN until a person confirms it; the suggested 68 does not count) |  |
| 12 | pitch_width_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ pitch_width_m (ว่างเมื่อรู้ค่า) | Why pitch_width_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | home_team_id | string | guid | never |  | รหัสทีมเหย้า | Home team id |  |
| 14 | away_team_id | string | guid | never |  | รหัสทีมเยือน | Away team id |  |

## teams

- TH: ทีมของแมตช์ (เหย้า แล้วเยือน)
- EN: The two teams of the match (home, then away)
- Order / ลำดับแถว: home, away

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | team_id | string | guid | never |  | รหัสทีม | Team id |  |
| 2 | side | string |  | never |  | ฝั่งในแมตช์ | Side in the match | home \| away |
| 3 | name | string |  | structural |  | ชื่อทีม (ว่าง = ไม่ได้กรอก) | Team name (empty = not entered) |  |
| 4 | short_name | string |  | structural |  | ชื่อย่อทีม (ว่าง = ไม่ได้กรอก) | Short name (empty = not entered) |  |
| 5 | kit_primary_hex | string | #RRGGBB | unknown | kit_primary_hex_unknown_reason | สีเสื้อหลัก (UNKNOWN = ผู้ใช้ไม่ได้เลือก) | Main kit colour (UNKNOWN = the user did not pick one) |  |
| 6 | kit_primary_hex_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ kit_primary_hex (ว่างเมื่อรู้ค่า) | Why kit_primary_hex is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 7 | kit_secondary_hex | string | #RRGGBB | unknown | kit_secondary_hex_unknown_reason | สีเสื้อรอง | Second kit colour |  |
| 8 | kit_secondary_hex_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ kit_secondary_hex (ว่างเมื่อรู้ค่า) | Why kit_secondary_hex is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 9 | goalkeeper_kit_hex | string | #RRGGBB | unknown | goalkeeper_kit_hex_unknown_reason | สีเสื้อผู้รักษาประตู | Goalkeeper kit colour |  |
| 10 | goalkeeper_kit_hex_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ goalkeeper_kit_hex (ว่างเมื่อรู้ค่า) | Why goalkeeper_kit_hex is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |

## players

- TH: ผู้เล่นของสองทีม
- EN: Players of the two teams
- Order / ลำดับแถว: team side (home first), shirt number (unknown last), display name, player id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | player_id | string | guid | never |  | รหัสผู้เล่น | Player id |  |
| 2 | team_id | string | guid | never |  | รหัสทีม | Team id |  |
| 3 | team_side | string |  | never |  | ฝั่งของทีม | Side of the team | home \| away |
| 4 | display_name | string |  | structural |  | ชื่อที่แสดง (ว่าง = ไม่ได้กรอก) | Display name (empty = not entered) |  |
| 5 | shirt_number | int64 |  | unknown | shirt_number_unknown_reason | เบอร์เสื้อ | Shirt number |  |
| 6 | shirt_number_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ shirt_number (ว่างเมื่อรู้ค่า) | Why shirt_number is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 7 | position | string |  | unknown | position_unknown_reason | ตำแหน่ง | Position |  |
| 8 | position_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ position (ว่างเมื่อรู้ค่า) | Why position is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |

## videos

- TH: วิดีโอที่ผูกกับโปรเจกต์ (ไม่มีพาธไฟล์: video_id คือ SHA-256 ของไฟล์)
- EN: Videos bound to the project (no file path: video_id is the SHA-256 of the file)
- Order / ลำดับแถว: video id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | video_id | string | sha256 hex | never |  | SHA-256 ของไฟล์วิดีโอทั้งไฟล์ (ใช้อ้างอิงวิดีโอทุกที่) | SHA-256 of the whole video file (how every other file refers to the video) |  |
| 2 | width_px | int64 | px | never |  | ความกว้างภาพที่แสดง (ไม่หมุน) | Display width (not rotated) |  |
| 3 | height_px | int64 | px | never |  | ความสูงภาพที่แสดง (ไม่หมุน) | Display height (not rotated) |  |
| 4 | frame_count | int64 | frame | never |  | จำนวนเฟรมตามดัชนีเฟรม (เฟรมสุดท้ายคือ frame_count - 1) | Frames in the frame index (the last frame is frame_count - 1) |  |
| 5 | frame_rate_num | int64 |  | never |  | เฟรมเรต ตัวตั้ง (เฟรมต่อวินาที = num / den) | Frame rate numerator (frames per second = num / den) |  |
| 6 | frame_rate_den | int64 |  | never |  | เฟรมเรต ตัวหาร | Frame rate denominator |  |
| 7 | frame_rate_fps | float64 | frame/s | never |  | เฟรมเรตเป็นทศนิยม (num / den) เพื่ออ่านง่าย ค่าที่แม่นคือ num และ den | Frame rate as a decimal (num / den) for reading; num and den are the exact values |  |
| 8 | is_constant_frame_rate | bool |  | never |  | true = เฟรมเรตคงที่ (เวลาจากเฟรมคำนวณได้) false = เฟรมเรตไม่คงที่ (คอลัมน์เวลาเป็น UNKNOWN) | true = constant frame rate (time can be worked out from the frame); false = variable (time columns are UNKNOWN) | true \| false |
| 9 | duration_ticks | int64 | 100 ns | never |  | ความยาววิดีโอ (ใช้แสดงผลเท่านั้น เวลาอ้างอิงคือเฟรม) | Length of the video (display only; frames are the time reference) |  |
| 10 | time_base_num | int64 |  | never |  | time base ของสตรีม ตัวตั้ง | Stream time base numerator |  |
| 11 | time_base_den | int64 |  | never |  | time base ของสตรีม ตัวหาร | Stream time base denominator |  |
| 12 | pts_sha256 | string | sha256 hex | never |  | SHA-256 ของรายการ PTS ทุกเฟรม (พิสูจน์ว่านับเฟรมตรงกับ CV) | SHA-256 of the list of every frame's PTS (proves the frame count agrees with the CV process) |  |
| 13 | bound_at | string | UTC ISO-8601 | never |  | เวลาที่ผูกวิดีโอกับโปรเจกต์ | When the video was bound to the project |  |

## halves

- TH: ครึ่งของแมตช์ (period) และทิศบุกของแต่ละทีม ออฟเซ็ตของครึ่งในวิดีโอคือ start_frame
- EN: Halves (periods) of the match and the direction each team attacks; the offset of a half inside its video is start_frame
- Order / ลำดับแถว: half index, video id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | match_id | string | guid | never |  | รหัสแมตช์ | Match id |  |
| 2 | half_index | int64 |  | never |  | ลำดับครึ่ง (1, 2, ต่อเวลา ...) | Half number (1, 2, extra time ...) |  |
| 3 | video_id | string | sha256 hex | never |  | วิดีโอของครึ่งนี้ | Video of this half |  |
| 4 | start_frame | int64 | frame | unknown | start_frame_unknown_reason | เฟรมแรกของครึ่งในวิดีโอ (ออฟเซ็ตของครึ่ง) | First frame of the half in the video (the offset of the half) |  |
| 5 | start_frame_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ start_frame (ว่างเมื่อรู้ค่า) | Why start_frame is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 6 | end_frame | int64 | frame | unknown | end_frame_unknown_reason | เฟรมสุดท้ายของครึ่งในวิดีโอ (รวมเฟรมนี้) | Last frame of the half in the video (included) |  |
| 7 | end_frame_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ end_frame (ว่างเมื่อรู้ค่า) | Why end_frame is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 8 | start_time_s | float64 | s | unknown | start_time_s_unknown_reason | เวลาเริ่มครึ่งจากต้นวิดีโอ = start_frame x den / num | Time the half starts, from the start of the video = start_frame x den / num |  |
| 9 | start_time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ start_time_s (ว่างเมื่อรู้ค่า) | Why start_time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 10 | end_time_s | float64 | s | unknown | end_time_s_unknown_reason | เวลาของเฟรมสุดท้ายของครึ่งจากต้นวิดีโอ | Time of the last frame of the half, from the start of the video |  |
| 11 | end_time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ end_time_s (ว่างเมื่อรู้ค่า) | Why end_time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 12 | home_attacking_direction | string |  | unknown | home_attacking_direction_unknown_reason | ทิศที่ทีมเหย้าบุกในครึ่งนี้ (G1 = ประตูที่เหย้าป้องกันตอนครึ่งแรก ดู domain-v1 §3) | Direction the home team attacks in this half (G1 = the goal home defends in the first half, see domain-v1 section 3) | TowardG2 \| TowardG1 |
| 13 | home_attacking_direction_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ home_attacking_direction (ว่างเมื่อรู้ค่า) | Why home_attacking_direction is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 14 | away_attacking_direction | string |  | unknown | away_attacking_direction_unknown_reason | ทิศที่ทีมเยือนบุกในครึ่งนี้ | Direction the away team attacks in this half | TowardG2 \| TowardG1 |
| 15 | away_attacking_direction_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ away_attacking_direction (ว่างเมื่อรู้ค่า) | Why away_attacking_direction is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |

## events

- TH: เหตุการณ์ที่แท็ก (ไม่รวมที่ถูกลบ) พร้อมพิกัดดิบและพิกัดที่ปรับให้ทีมบุกซ้ายไปขวา
- EN: Tagged events (deleted ones left out) with the raw coordinates and the coordinates turned so the team attacks left to right
- Order / ลำดับแถว: video id, start frame, end frame, event id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | event_id | string | guid | never |  | รหัสเหตุการณ์ | Event id |  |
| 2 | command_id | string | guid | never |  | รหัสคำสั่งที่สร้างเหตุการณ์ | Id of the command that made the event |  |
| 3 | match_id | string | guid | never |  | รหัสแมตช์ | Match id |  |
| 4 | video_id | string | sha256 hex | never |  | วิดีโอที่ start_frame อ้างถึง | Video the frames refer to |  |
| 5 | template_id | string | guid | never |  | รหัสแม่แบบแผงปุ่มที่ใช้แท็ก | Id of the button template used to tag |  |
| 6 | template_version | int64 |  | never |  | เวอร์ชันของแม่แบบที่ใช้แท็ก | Version of the template used to tag |  |
| 7 | code | string |  | never |  | รหัสปุ่ม (เช่น SHOT) | Button code (for example SHOT) |  |
| 8 | label_th | string |  | unknown | label_unknown_reason | ชื่อปุ่มภาษาไทย · ชื่อปุ่ม (จากแม่แบบเวอร์ชันที่ใช้แท็ก) UNKNOWN MissingData = ปุ่มไม่อยู่ในแม่แบบ, NotTagged = ผู้ใช้ปล่อยชื่อว่าง (อีกภาษาหนึ่งที่กรอกไว้ยังอยู่) | Thai label - Button label (from the template version used to tag). UNKNOWN: MissingData = the button is not in the template, NotTagged = the user left the label empty (the other language, if filled in, is still there) |  |
| 9 | label_en | string |  | unknown | label_unknown_reason | ชื่อปุ่มภาษาอังกฤษ · ชื่อปุ่ม (จากแม่แบบเวอร์ชันที่ใช้แท็ก) UNKNOWN MissingData = ปุ่มไม่อยู่ในแม่แบบ, NotTagged = ผู้ใช้ปล่อยชื่อว่าง (อีกภาษาหนึ่งที่กรอกไว้ยังอยู่) | English label - Button label (from the template version used to tag). UNKNOWN: MissingData = the button is not in the template, NotTagged = the user left the label empty (the other language, if filled in, is still there) |  |
| 10 | label_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ label_th, label_en (ว่างเมื่อรู้ค่า) | Why label_th, label_en is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 11 | spadl_type | string |  | unknown | spadl_type_unknown_reason | ชนิด SPADL ของปุ่ม (ไม่ผูกกับชื่อ code) UNKNOWN: Ambiguous = ปุ่มบอกไม่ได้ (เช่น เตะมุมที่ไม่ได้แท็กว่าเปิดโด่งหรือสั้น), NotApplicable = ปุ่มไม่ใช่การกระทำ SPADL | SPADL type of the button (not tied to the code name). UNKNOWN: Ambiguous = the button cannot say (for example a corner whose kind was not tagged), NotApplicable = the button is not a SPADL action |  |
| 12 | spadl_type_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ spadl_type (ว่างเมื่อรู้ค่า) | Why spadl_type is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | spadl_category | string |  | unknown | spadl_category_unknown_reason | กลุ่มของชนิด SPADL ตามตารางของหน้า Analyze (T20a) | Group of the SPADL type, from the table of the Analyze page (T20a) | Shot \| Pass \| SetPiece \| Foul \| Tackle \| Interception \| Clearance \| Keeper \| Dribble \| BadTouch |
| 14 | spadl_category_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ spadl_category (ว่างเมื่อรู้ค่า) | Why spadl_category is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 15 | start_frame | int64 | frame | never |  | เฟรมที่เหตุการณ์เริ่ม (เวลาอ้างอิงจริง) | Frame the event starts (the real time reference) |  |
| 16 | end_frame | int64 | frame | never |  | เฟรมที่เหตุการณ์จบ (เหตุการณ์ชั่วขณะ = start_frame) | Frame the event ends (an instant event: same as start_frame) |  |
| 17 | start_time_s | float64 | s | unknown | start_time_s_unknown_reason | เวลาของ start_frame จากต้นวิดีโอ = start_frame x den / num (UNKNOWN NotApplicable เมื่อเฟรมเรตไม่คงที่) | Time of start_frame from the start of the video = start_frame x den / num (UNKNOWN NotApplicable when the frame rate is variable) |  |
| 18 | start_time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ start_time_s (ว่างเมื่อรู้ค่า) | Why start_time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 19 | end_time_s | float64 | s | unknown | end_time_s_unknown_reason | เวลาของ end_frame จากต้นวิดีโอ | Time of end_frame from the start of the video |  |
| 20 | end_time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ end_time_s (ว่างเมื่อรู้ค่า) | Why end_time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 21 | half_index | int64 |  | unknown | half_index_unknown_reason | ครึ่งที่ครอบ start_frame (ครึ่งเดียวของวิดีโอนั้นที่ช่วงเฟรมรู้ครบทั้งสองปลาย) UNKNOWN: NotApplicable = ไม่มีครึ่งครอบ, Ambiguous = มีหลายครึ่งหรือครึ่งที่ปลายไม่รู้ครอบได้ | Half that holds start_frame (the one half of that video whose span is fully known and holds it). UNKNOWN: NotApplicable = no half holds it, Ambiguous = several do or a half with an unknown end could |  |
| 22 | half_index_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ half_index (ว่างเมื่อรู้ค่า) | Why half_index is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 23 | frame_in_half | int64 | frame | unknown | frame_in_half_unknown_reason | start_frame - start_frame ของครึ่ง (ออฟเซ็ตในครึ่ง) | start_frame minus the start frame of the half (offset inside the half) |  |
| 24 | frame_in_half_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ frame_in_half (ว่างเมื่อรู้ค่า) | Why frame_in_half is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 25 | time_in_half_s | float64 | s | unknown | time_in_half_s_unknown_reason | เวลาจากต้นครึ่ง = frame_in_half x den / num | Time from the start of the half = frame_in_half x den / num |  |
| 26 | time_in_half_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ time_in_half_s (ว่างเมื่อรู้ค่า) | Why time_in_half_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 27 | team_id | string | guid | unknown | team_id_unknown_reason | ทีมที่ทำเหตุการณ์ | Team that made the event |  |
| 28 | team_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_id (ว่างเมื่อรู้ค่า) | Why team_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 29 | team_side | string |  | unknown | team_side_unknown_reason | ฝั่งของทีม (other = ทีมที่ไม่ใช่เหย้าหรือเยือนของแมตช์นี้) | Side of the team (other = a team that is neither home nor away of this match) | home \| away \| other |
| 30 | team_side_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_side (ว่างเมื่อรู้ค่า) | Why team_side is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 31 | player_id | string | guid | unknown | player_id_unknown_reason | ผู้เล่นที่ทำเหตุการณ์ (ไม่บังคับ ใส่ทีหลังได้) | Player who made the event (optional, may be added later) |  |
| 32 | player_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ player_id (ว่างเมื่อรู้ค่า) | Why player_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 33 | outcome | string |  | unknown | outcome_unknown_reason | ผลของเหตุการณ์ (ค่าตามปุ่ม เช่น goal, saved) | Outcome (values come from the button, for example goal, saved) |  |
| 34 | outcome_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ outcome (ว่างเมื่อรู้ค่า) | Why outcome is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 35 | descriptors_json | string | JSON | never |  | คำบรรยายเพิ่ม เป็น JSON object คีย์เรียงตามตัวอักษร ({} เมื่อไม่มี) | Extra descriptors as a JSON object with keys in ordinal order ({} when none) |  |
| 36 | time_quality | string |  | unknown | time_quality_unknown_reason | คุณภาพของเวลา: แท็กจากวิดีโอ หรือคนยืนยันเฟรมแล้ว | Quality of the time: tagged from video, or the frame confirmed by a person | VideoTagged \| FrameVerified |
| 37 | time_quality_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ time_quality (ว่างเมื่อรู้ค่า) | Why time_quality is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 38 | location_x_m | float64 | m | unknown | location_unknown_reason | ตำแหน่ง X · ตำแหน่งเหตุการณ์ตามพิกัดสนาม domain-v1 §3 (X จากเส้นประตู G1 ไป G2, Y จากเส้นข้าง T1) ค่าดิบที่เก็บไว้ ไม่ปรับทิศ | X - Event position on the pitch model of domain-v1 section 3 (X from the G1 goal line to G2, Y from touchline T1); the stored raw value, not turned |  |
| 39 | location_y_m | float64 | m | unknown | location_unknown_reason | ตำแหน่ง Y · ตำแหน่งเหตุการณ์ตามพิกัดสนาม domain-v1 §3 (X จากเส้นประตู G1 ไป G2, Y จากเส้นข้าง T1) ค่าดิบที่เก็บไว้ ไม่ปรับทิศ | Y - Event position on the pitch model of domain-v1 section 3 (X from the G1 goal line to G2, Y from touchline T1); the stored raw value, not turned |  |
| 40 | location_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_x_m, location_y_m (ว่างเมื่อรู้ค่า) | Why location_x_m, location_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 41 | end_location_x_m | float64 | m | unknown | end_location_unknown_reason | X ตำแหน่งจบ · ตำแหน่งจบของเหตุการณ์ (เช่น ปลายทางการส่ง) ค่าดิบ | End X - End position of the event (for example where a pass ended), raw |  |
| 42 | end_location_y_m | float64 | m | unknown | end_location_unknown_reason | Y ตำแหน่งจบ · ตำแหน่งจบของเหตุการณ์ (เช่น ปลายทางการส่ง) ค่าดิบ | End Y - End position of the event (for example where a pass ended), raw |  |
| 43 | end_location_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ end_location_x_m, end_location_y_m (ว่างเมื่อรู้ค่า) | Why end_location_x_m, end_location_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 44 | attack_direction | string |  | unknown | attack_direction_unknown_reason | ทิศที่ทีมของเหตุการณ์บุกในครึ่งนั้น (ใช้ปรับพิกัด) UNKNOWN NotTagged เมื่อไม่รู้ครึ่ง ทีม หรือทิศ | Direction the team of the event attacks in that half (used to turn the coordinates). UNKNOWN NotTagged when the half, the team or the direction is not known | TowardG2 \| TowardG1 |
| 45 | attack_direction_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ attack_direction (ว่างเมื่อรู้ค่า) | Why attack_direction is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 46 | location_attack_x_m | float64 | m | unknown | location_attack_unknown_reason | X ที่ปรับทิศ · ตำแหน่งที่ปรับให้ทีมบุกซ้ายไปขวา (TowardG2 = เดิม, TowardG1 = (L - X, W - Y)) ค่า UNKNOWN เมื่อไม่รู้ตำแหน่ง ทิศ หรือขนาดสนามที่ต้องใช้ | Turned X - Position turned so the team attacks left to right (TowardG2 = unchanged, TowardG1 = (L - X, W - Y)); UNKNOWN when the position, the direction or the pitch size it needs is unknown |  |
| 47 | location_attack_y_m | float64 | m | unknown | location_attack_unknown_reason | Y ที่ปรับทิศ · ตำแหน่งที่ปรับให้ทีมบุกซ้ายไปขวา (TowardG2 = เดิม, TowardG1 = (L - X, W - Y)) ค่า UNKNOWN เมื่อไม่รู้ตำแหน่ง ทิศ หรือขนาดสนามที่ต้องใช้ | Turned Y - Position turned so the team attacks left to right (TowardG2 = unchanged, TowardG1 = (L - X, W - Y)); UNKNOWN when the position, the direction or the pitch size it needs is unknown |  |
| 48 | location_attack_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_attack_x_m, location_attack_y_m (ว่างเมื่อรู้ค่า) | Why location_attack_x_m, location_attack_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 49 | end_location_attack_x_m | float64 | m | unknown | end_location_attack_unknown_reason | X ตำแหน่งจบที่ปรับทิศ · ตำแหน่งจบที่ปรับให้ทีมบุกซ้ายไปขวา | Turned end X - End position turned so the team attacks left to right |  |
| 50 | end_location_attack_y_m | float64 | m | unknown | end_location_attack_unknown_reason | Y ตำแหน่งจบที่ปรับทิศ · ตำแหน่งจบที่ปรับให้ทีมบุกซ้ายไปขวา | Turned end Y - End position turned so the team attacks left to right |  |
| 51 | end_location_attack_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ end_location_attack_x_m, end_location_attack_y_m (ว่างเมื่อรู้ค่า) | Why end_location_attack_x_m, end_location_attack_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 52 | location_source | string |  | unknown | location_source_unknown_reason | ที่มาของตำแหน่ง: คนจิ้ม หรือ CV เติมให้ (อนุมานจากแทร็ก) | Where the position came from: tapped by a person, or filled in by CV (inferred from a track) | Human \| Inferred |
| 53 | location_source_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_source (ว่างเมื่อรู้ค่า) | Why location_source is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 54 | location_track_id | string | guid | unknown | location_track_id_unknown_reason | แทร็กที่ใช้เติมตำแหน่ง (เมื่อ location_source = Inferred) | Track the position was taken from (when location_source = Inferred) |  |
| 55 | location_track_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_track_id (ว่างเมื่อรู้ค่า) | Why location_track_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 56 | location_frame | int64 | frame | unknown | location_frame_unknown_reason | เฟรมที่ใช้เติมตำแหน่ง (เมื่อ location_source = Inferred) | Frame the position was taken from (when location_source = Inferred) |  |
| 57 | location_frame_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_frame (ว่างเมื่อรู้ค่า) | Why location_frame is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 58 | location_confidence | float64 | 0-1 | unknown | location_confidence_unknown_reason | ความมั่นใจของตำแหน่ง (แยกจากความมั่นใจของเหตุการณ์) | Confidence of the position (separate from the confidence of the event) |  |
| 59 | location_confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ location_confidence (ว่างเมื่อรู้ค่า) | Why location_confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 60 | source | string |  | never |  | ที่มาของเหตุการณ์ | Where the event came from | Human \| Cv \| Interpolated \| Inferred \| Imported |
| 61 | confidence | float64 | 0-1 | unknown | confidence_unknown_reason | ความมั่นใจของเหตุการณ์ | Confidence of the event |  |
| 62 | confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ confidence (ว่างเมื่อรู้ค่า) | Why confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 63 | created_by | string |  | never |  | ผู้สร้าง | Who made it |  |
| 64 | created_at | string | UTC ISO-8601 | never |  | เวลาสร้าง | When it was made |  |

## tracks

- TH: แทร็กของผู้เล่น/กรรมการ (ที่ถูกลบรวมเมื่อเลือก ดูคอลัมน์ is_deleted)
- EN: Tracks of players and referees (deleted ones are included only when asked for; see is_deleted)
- Order / ลำดับแถว: video id, CV run id (none first), CV track id, track id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | track_id | string | guid | never |  | รหัสแทร็ก (ไม่ใช่รหัสผู้เล่น) | Track id (not a player id) |  |
| 2 | video_id | string | sha256 hex | never |  | วิดีโอของแทร็ก | Video of the track |  |
| 3 | cv_run_id | string | guid | structural |  | รอบ CV ที่สร้างแทร็ก (ว่าง = คนสร้างเอง) | CV run that made the track (empty = made by a person) |  |
| 4 | cv_track_id | int64 |  | structural |  | track_id ภายในรอบ CV (ว่าง = คนสร้างเอง) | track_id inside that CV run (empty = made by a person) |  |
| 5 | is_pinned | bool |  | never |  | true = คนแตะแทร็กนี้แล้ว นำเข้า CV รอบใหม่จะไม่ทับ | true = a person touched the track, so a new CV import keeps it | true \| false |
| 6 | needs_review | bool |  | never |  | true = ระบบติดธงให้คนตรวจ | true = flagged for a person to check | true \| false |
| 7 | is_deleted | bool |  | never |  | true = คนลบแทร็กนี้ใน Review Tracks (T18b) · แทร็กที่ลบจะอยู่ในไฟล์เฉพาะเมื่อเลือกรวมแทร็กที่ลบ (ไม่เช่นนั้นไม่มีแถวนี้เลย จึงไม่มีแถวที่เป็น true) | true = a person deleted the track in Review Tracks (T18b) · a deleted track is in the file only when 'include deleted tracks' was chosen (otherwise its row is not there at all, so no row is true) | true \| false |
| 8 | role | string |  | unknown | role_unknown_reason | บทบาท | Role | Player \| Goalkeeper \| Referee \| Other |
| 9 | role_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ role (ว่างเมื่อรู้ค่า) | Why role is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 10 | team_id | string | guid | unknown | team_id_unknown_reason | ทีมของแทร็ก | Team of the track |  |
| 11 | team_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_id (ว่างเมื่อรู้ค่า) | Why team_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 12 | team_side | string |  | unknown | team_side_unknown_reason | ฝั่งของทีม | Side of the team | home \| away \| other |
| 13 | team_side_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_side (ว่างเมื่อรู้ค่า) | Why team_side is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 14 | team_confidence | float64 | 0-1 | unknown | team_confidence_unknown_reason | ความมั่นใจของทีม | Confidence of the team |  |
| 15 | team_confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_confidence (ว่างเมื่อรู้ค่า) | Why team_confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 16 | kit_lab_l | float64 |  | unknown | kit_lab_unknown_reason | L* · สีเสื้อที่ตรวจพบในปริภูมิสี CIELAB (L, a, b) | L* - Kit colour found, in CIELAB (L, a, b) |  |
| 17 | kit_lab_a | float64 |  | unknown | kit_lab_unknown_reason | a* · สีเสื้อที่ตรวจพบในปริภูมิสี CIELAB (L, a, b) | a* - Kit colour found, in CIELAB (L, a, b) |  |
| 18 | kit_lab_b | float64 |  | unknown | kit_lab_unknown_reason | b* · สีเสื้อที่ตรวจพบในปริภูมิสี CIELAB (L, a, b) | b* - Kit colour found, in CIELAB (L, a, b) |  |
| 19 | kit_lab_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ kit_lab_l, kit_lab_a, kit_lab_b (ว่างเมื่อรู้ค่า) | Why kit_lab_l, kit_lab_a, kit_lab_b is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 20 | player_id | string | guid | unknown | player_id_unknown_reason | ผู้เล่นที่คนยืนยันว่าเป็นแทร็กนี้ (ต้องยืนยันก่อนใช้ในสถิติรายคน) | Player a person confirmed this track to be (needed before per-player statistics) |  |
| 21 | player_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ player_id (ว่างเมื่อรู้ค่า) | Why player_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 22 | identity_source | string |  | never |  | ที่มาของบทบาท ทีม และผู้เล่น (Human เมื่อคนตั้งแล้ว) | Where role, team and player came from (Human once a person set them) | Human \| Cv \| Interpolated \| Inferred \| Imported |
| 23 | source | string |  | never |  | ที่มาของแทร็ก | Where the track came from | Human \| Cv \| Interpolated \| Inferred \| Imported |
| 24 | confidence | float64 | 0-1 | unknown | confidence_unknown_reason | ความมั่นใจของแทร็ก | Confidence of the track |  |
| 25 | confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ confidence (ว่างเมื่อรู้ค่า) | Why confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 26 | cv_team_label | string |  | unknown | cv_team_label_unknown_reason | กลุ่มสีเสื้อที่ CV ให้ (a, b, none = ไม่ใช่ทั้งสองทีม เช่น กรรมการ, unknown = CV ตอบว่าแยกไม่ได้ ซึ่งเป็นคำตอบของ CV ไม่ใช่ค่าที่ขาด จึงเป็นข้อความ unknown ในคอลัมน์นี้ ไม่ใช่ UNKNOWN ว่าง) ว่าง + MissingData = ข้อมูลเก่าหรือคนสร้างแทร็ก | Colour group the CV gave (a, b, none = neither team, for example a referee, unknown = the CV answered that it could not tell: that is an answer of the CV, not a missing value, so it is the text unknown in this column and not an empty UNKNOWN). Empty + MissingData = older data or a track made by a person | a \| b \| none \| unknown |
| 27 | cv_team_label_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ cv_team_label (ว่างเมื่อรู้ค่า) | Why cv_team_label is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 28 | point_count | int64 |  | never |  | จำนวนจุดของแทร็กใน track_points | Number of points of the track in track_points |  |
| 29 | first_frame | int64 | frame | structural |  | เฟรมแรกที่มีจุด (ว่าง = แทร็กไม่มีจุด) | First frame with a point (empty = the track has no points) |  |
| 30 | last_frame | int64 | frame | structural |  | เฟรมสุดท้ายที่มีจุด (ว่าง = แทร็กไม่มีจุด) | Last frame with a point (empty = the track has no points) |  |

## track_points

- TH: จุดของแทร็กทีละเฟรม (กล่อง เท้า พิกัดสนาม) เรียงตามแทร็กในตาราง tracks แล้วตามเฟรม
- EN: Points of the tracks, one per frame (box, foot, pitch position), in the order of the tracks table and then by frame
- Order / ลำดับแถว: order of the tracks table, then frame

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | track_id | string | guid | never |  | แทร็กของจุด | Track of the point |  |
| 2 | frame | int64 | frame | never |  | เฟรม (เฟรมที่ไม่มีแถว = ไม่รู้ ไม่ใช่ "ไม่เจอ" สำหรับเฟรมนอกช่วงที่ CV ประมวลผล) | Frame (a frame without a row is unknown, and for frames outside what the CV run processed it does not mean "not found") |  |
| 3 | time_s | float64 | s | unknown | time_s_unknown_reason | เวลาของเฟรมจากต้นวิดีโอ (NotApplicable เมื่อเฟรมเรตไม่คงที่) | Time of the frame from the start of the video (NotApplicable when the frame rate is variable) |  |
| 4 | time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ time_s (ว่างเมื่อรู้ค่า) | Why time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 5 | bbox_x1_px | float64 | px | never |  | กล่อง: ซ้าย (จุดเริ่มซ้ายบนของภาพ) | Box: left (origin top-left of the picture) |  |
| 6 | bbox_y1_px | float64 | px | never |  | กล่อง: บน | Box: top |  |
| 7 | bbox_x2_px | float64 | px | never |  | กล่อง: ขวา | Box: right |  |
| 8 | bbox_y2_px | float64 | px | never |  | กล่อง: ล่าง | Box: bottom |  |
| 9 | foot_x_px | float64 | px | never |  | จุดเท้า X (กึ่งกลางขอบล่างของกล่อง) | Foot point X (middle of the bottom edge of the box) |  |
| 10 | foot_y_px | float64 | px | never |  | จุดเท้า Y | Foot point Y |  |
| 11 | pitch_x_m | float64 | m | unknown | pitch_unknown_reason | X · ตำแหน่งบนสนามที่โปรแกรมคำนวณจากจุดเท้าด้วยคาลิเบรตที่ valid (domain-v1 v1.6) UNKNOWN NoCalibration เมื่อไม่มีคาลิเบรตที่ valid ในเฟรมนั้นหรือไม่รู้ขนาดสนาม | X - Position on the pitch worked out by the program from the foot point with a valid calibration (domain-v1 v1.6). UNKNOWN NoCalibration when no valid calibration covers the frame or the pitch size is unknown |  |
| 12 | pitch_y_m | float64 | m | unknown | pitch_unknown_reason | Y · ตำแหน่งบนสนามที่โปรแกรมคำนวณจากจุดเท้าด้วยคาลิเบรตที่ valid (domain-v1 v1.6) UNKNOWN NoCalibration เมื่อไม่มีคาลิเบรตที่ valid ในเฟรมนั้นหรือไม่รู้ขนาดสนาม | Y - Position on the pitch worked out by the program from the foot point with a valid calibration (domain-v1 v1.6). UNKNOWN NoCalibration when no valid calibration covers the frame or the pitch size is unknown |  |
| 13 | pitch_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ pitch_x_m, pitch_y_m (ว่างเมื่อรู้ค่า) | Why pitch_x_m, pitch_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 14 | in_pitch | bool |  | unknown | in_pitch_unknown_reason | จุดเท้าอยู่ในสนาม (บนเส้นนับว่าอยู่) | Foot point is inside the pitch (on a line counts as inside) | true \| false |
| 15 | in_pitch_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ in_pitch (ว่างเมื่อรู้ค่า) | Why in_pitch is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 16 | source | string |  | never |  | ที่มาของจุด | Where the point came from | Human \| Cv \| Interpolated \| Inferred \| Imported |
| 17 | confidence | float64 | 0-1 | unknown | confidence_unknown_reason | ความมั่นใจของจุด | Confidence of the point |  |
| 18 | confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ confidence (ว่างเมื่อรู้ค่า) | Why confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |

## ball_points

- TH: ตำแหน่งบอลทีละเฟรม (เฟรมที่ไม่มีแถว = ไม่รู้)
- EN: Ball position, one row per frame that has one (a frame without a row is unknown)
- Order / ลำดับแถว: video id, frame

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | video_id | string | sha256 hex | never |  | วิดีโอ | Video |  |
| 2 | frame | int64 | frame | never |  | เฟรม | Frame |  |
| 3 | time_s | float64 | s | unknown | time_s_unknown_reason | เวลาของเฟรมจากต้นวิดีโอ (NotApplicable เมื่อเฟรมเรตไม่คงที่) | Time of the frame from the start of the video (NotApplicable when the frame rate is variable) |  |
| 4 | time_s_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ time_s (ว่างเมื่อรู้ค่า) | Why time_s is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 5 | state | string |  | unknown | state_unknown_reason | Visible = เจอบอล, NotVisible = มั่นใจว่ามองไม่เห็น, UNKNOWN = ตัวตรวจไม่เจอและไม่รู้ (ไม่ใช่ NotVisible) | Visible = ball found, NotVisible = sure it cannot be seen, UNKNOWN = the detector found nothing and does not know (not the same as NotVisible) | Visible \| NotVisible |
| 6 | state_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ state (ว่างเมื่อรู้ค่า) | Why state is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 7 | image_x_px | float64 | px | unknown | image_unknown_reason | X ในภาพ · ตำแหน่งบอลในภาพ (จุดเริ่มซ้ายบน) | Picture X - Ball position in the picture (origin top-left) |  |
| 8 | image_y_px | float64 | px | unknown | image_unknown_reason | Y ในภาพ · ตำแหน่งบอลในภาพ (จุดเริ่มซ้ายบน) | Picture Y - Ball position in the picture (origin top-left) |  |
| 9 | image_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ image_x_px, image_y_px (ว่างเมื่อรู้ค่า) | Why image_x_px, image_y_px is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 10 | pitch_x_m | float64 | m | unknown | pitch_unknown_reason | X · ตำแหน่งบอลบนสนาม (คำนวณจากคาลิเบรตที่ valid) | X - Ball position on the pitch (worked out with a valid calibration) |  |
| 11 | pitch_y_m | float64 | m | unknown | pitch_unknown_reason | Y · ตำแหน่งบอลบนสนาม (คำนวณจากคาลิเบรตที่ valid) | Y - Ball position on the pitch (worked out with a valid calibration) |  |
| 12 | pitch_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ pitch_x_m, pitch_y_m (ว่างเมื่อรู้ค่า) | Why pitch_x_m, pitch_y_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | source | string |  | never |  | ที่มาของจุด | Where the point came from | Human \| Cv \| Interpolated \| Inferred \| Imported |
| 14 | confidence | float64 | 0-1 | unknown | confidence_unknown_reason | ความมั่นใจของจุด | Confidence of the point |  |
| 15 | confidence_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ confidence (ว่างเมื่อรู้ค่า) | Why confidence is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 16 | cv_run_id | string | guid | structural |  | รอบ CV ที่สร้างจุด (ว่าง = คนสร้างเอง) | CV run that made the point (empty = made by a person) |  |

## calibrations

- TH: คาลิเบรตสนาม (ภาพ ไป สนาม) ต่อช่วงเฟรม · คู่จุดอยู่ในตาราง calibration_pairs
- EN: Pitch calibrations (picture to pitch) per frame span; the point pairs are in calibration_pairs
- Order / ลำดับแถว: video id, valid_start_frame, calibration id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | calibration_id | string | guid | never |  | รหัสคาลิเบรต | Calibration id |  |
| 2 | video_id | string | sha256 hex | never |  | วิดีโอ | Video |  |
| 3 | model | string |  | never |  | แบบจำลองกล้องที่ใช้: homography = ภาพตรง (T16), cylinder = ภาพพาโนรามาโค้ง (T16p) ดูคอลัมน์ model_params และ matrix_maps | Camera model used: homography = straight picture (T16), cylinder = curved panorama (T16p); see the columns model_params and matrix_maps | homography \| cylinder |
| 4 | valid_start_frame | int64 | frame | never |  | เฟรมแรกที่คาลิเบรตนี้ใช้ได้ | First frame this calibration covers |  |
| 5 | valid_end_frame | int64 | frame | never |  | เฟรมสุดท้ายที่คาลิเบรตนี้ใช้ได้ (รวมเฟรมนี้) | Last frame this calibration covers (included) |  |
| 6 | is_valid | bool |  | never |  | true = ผ่านเกณฑ์ domain-v1 §4 และใช้แปลงพิกัดได้ false = ห้ามแปลงพิกัด | true = passes the rules of domain-v1 section 4 and may be used to convert coordinates; false = must not be used | true \| false |
| 7 | g1_side | string |  | unknown | g1_side_unknown_reason | ด้านของภาพที่เป็นประตู G1 | Side of the picture where the G1 goal is | Left \| Right |
| 8 | g1_side_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ g1_side (ว่างเมื่อรู้ค่า) | Why g1_side is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 9 | h00 | float64 |  | unknown | homography_unknown_reason | แถว 0 คอลัมน์ 0 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 0, column 0 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 10 | h01 | float64 |  | unknown | homography_unknown_reason | แถว 0 คอลัมน์ 1 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 0, column 1 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 11 | h02 | float64 |  | unknown | homography_unknown_reason | แถว 0 คอลัมน์ 2 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 0, column 2 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 12 | h10 | float64 |  | unknown | homography_unknown_reason | แถว 1 คอลัมน์ 0 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 1, column 0 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 13 | h11 | float64 |  | unknown | homography_unknown_reason | แถว 1 คอลัมน์ 1 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 1, column 1 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 14 | h12 | float64 |  | unknown | homography_unknown_reason | แถว 1 คอลัมน์ 2 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 1, column 2 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 15 | h20 | float64 |  | unknown | homography_unknown_reason | แถว 2 คอลัมน์ 0 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 2, column 0 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 16 | h21 | float64 |  | unknown | homography_unknown_reason | แถว 2 คอลัมน์ 1 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 2, column 1 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 17 | h22 | float64 |  | unknown | homography_unknown_reason | แถว 2 คอลัมน์ 2 · เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์) | row 2, column 2 - 3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix) |  |
| 18 | homography_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ h00, h01, h02, h10, h11, h12, h20, h21, h22 (ว่างเมื่อรู้ค่า) | Why h00, h01, h02, h10, h11, h12, h20, h21, h22 is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 19 | reprojection_error_px | float64 | px | unknown | reprojection_error_px_unknown_reason | ความคลาดของจุดที่ใช้คำนวณ (UNKNOWN NotApplicable เมื่อมี 4 คู่พอดี) | Error of the pairs used to compute it (UNKNOWN NotApplicable with exactly 4 pairs) |  |
| 20 | reprojection_error_px_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ reprojection_error_px (ว่างเมื่อรู้ค่า) | Why reprojection_error_px is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 21 | check_error_m | float64 | m | unknown | check_error_m_unknown_reason | ความคลาดเฉลี่ยของจุดตรวจที่ไม่ได้ใช้คำนวณ (UNKNOWN NotObserved เมื่อไม่มีจุดตรวจ) | Mean error of the check points that were not used to compute it (UNKNOWN NotObserved without check points) |  |
| 22 | check_error_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ check_error_m (ว่างเมื่อรู้ค่า) | Why check_error_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 23 | pair_count | int64 |  | never |  | จำนวนคู่จุดทั้งหมด (รวมจุดตรวจ) | Number of point pairs (check points included) |  |
| 24 | check_pair_count | int64 |  | never |  | จำนวนจุดตรวจ | Number of check points |  |
| 25 | confirmed_by | string |  | unknown | confirmed_by_unknown_reason | ผู้ยืนยันคาลิเบรต | Who confirmed the calibration |  |
| 26 | confirmed_by_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ confirmed_by (ว่างเมื่อรู้ค่า) | Why confirmed_by is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 27 | model_params | string | JSON | never |  | ตัวเลขเพิ่มของแบบจำลอง เป็นอาร์เรย์ JSON: homography = [] · cylinder = [f, cy] (f = ความยาวโฟกัสของทรงกระบอกเป็นพิกเซล, cy = แถวของแกนในภาพเป็นพิกเซล; แกนอยู่ที่คอลัมน์กึ่งกลางความกว้างภาพ) | Extra numbers of the model, a JSON array: homography = [] ; cylinder = [f, cy] (f = focal length of the cylinder in pixels, cy = picture row of the axis in pixels; the axis is at the middle column of the picture width) |  |
| 28 | matrix_maps | string |  | never |  | เมทริกซ์ h00..h22 แปลงจากอะไรไปสนาม: image_to_pitch = จากจุดในภาพ (px) โดยตรง (homography) · straightened_image_to_pitch = จากภาพที่ทำให้ตรงแล้ว (cylinder): x = f*tan((u - cx)/f), y = (v - cy)/cos((u - cx)/f) โดย cx = ครึ่งหนึ่งของความกว้างภาพ แล้วจึงใช้เมทริกซ์ | What the matrix h00..h22 maps to the pitch: image_to_pitch = the picture point (px) directly (homography); straightened_image_to_pitch = the straightened picture (cylinder): x = f*tan((u - cx)/f), y = (v - cy)/cos((u - cx)/f) with cx = half the picture width, then the matrix is applied | image_to_pitch \| straightened_image_to_pitch |

## calibration_pairs

- TH: คู่จุดของคาลิเบรต (จุดในภาพ กับจุดบนสนาม)
- EN: Point pairs of the calibrations (a picture point and a pitch point)
- Order / ลำดับแถว: order of the calibrations table, then pair_index

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | calibration_id | string | guid | never |  | คาลิเบรตของคู่จุด | Calibration of the pair |  |
| 2 | pair_index | int64 |  | never |  | ลำดับคู่ในคาลิเบรต เริ่มที่ 0 | Position of the pair in the calibration, from 0 |  |
| 3 | image_x_px | float64 | px | never |  | จุดในภาพ X | Picture point X |  |
| 4 | image_y_px | float64 | px | never |  | จุดในภาพ Y | Picture point Y |  |
| 5 | pitch_x_m | float64 | m | never |  | จุดบนสนาม X | Pitch point X |  |
| 6 | pitch_y_m | float64 | m | never |  | จุดบนสนาม Y | Pitch point Y |  |
| 7 | is_check | bool |  | never |  | true = จุดตรวจ ไม่ใช้คำนวณ homography | true = check point, not used to compute the homography | true \| false |

## cv_runs

- TH: การนำเข้าผล CV แต่ละรอบ (โมเดล hash น้ำหนัก ค่าตั้งที่ใช้จริง) เพื่อทำซ้ำผลได้
- EN: Each CV import (models, weight hashes, the settings really used) so the results can be reproduced
- Order / ลำดับแถว: video id, imported_at, CV run id

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | cv_run_id | string | guid | never |  | รหัสรอบ CV | CV run id |  |
| 2 | video_id | string | sha256 hex | never |  | วิดีโอ | Video |  |
| 3 | contract_version | string |  | never |  | สัญญาไฟล์ผลลัพธ์ของ CV (เช่น cv-io-v1) | Contract of the CV result files (for example cv-io-v1) |  |
| 4 | status | string |  | never |  | สถานะรอบที่นำเข้า (Cancelled = นำเข้าเฉพาะช่วง frames_start..frames_end) | Status of the imported run (Cancelled = only frames_start..frames_end were imported) | Completed \| Cancelled |
| 5 | imported_at | string | UTC ISO-8601 | never |  | เวลาที่นำเข้า | When it was imported |  |
| 6 | imported_by | string |  | never |  | ผู้นำเข้า | Who imported it |  |
| 7 | frames_start | int64 | frame | never |  | เฟรมแรกที่ CV ประมวลผล | First frame the CV run processed |  |
| 8 | frames_end | int64 | frame | never |  | เฟรมสุดท้ายที่ CV ประมวลผล (เฟรมนอกช่วงนี้ไม่รู้) | Last frame the CV run processed (frames outside are unknown) |  |
| 9 | team_a_id | string | guid | unknown | team_a_id_unknown_reason | ทีมที่กลุ่มสี a หมายถึง | Team that colour group a stands for |  |
| 10 | team_a_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_a_id (ว่างเมื่อรู้ค่า) | Why team_a_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 11 | team_b_id | string | guid | unknown | team_b_id_unknown_reason | ทีมที่กลุ่มสี b หมายถึง | Team that colour group b stands for |  |
| 12 | team_b_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_b_id (ว่างเมื่อรู้ค่า) | Why team_b_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | model_names | string |  | unknown | models_unknown_reason | ชื่อโมเดล · โมเดลที่ใช้ (หลายโมเดลคั่นด้วย ; ตามลำดับเดียวกันทุกคอลัมน์) UNKNOWN MissingData เมื่อ manifest ของ CV ไม่มีข้อมูลนี้ | Model names - Models used (several models are joined with ; in the same order in every column). UNKNOWN MissingData when the CV manifest does not have this |  |
| 14 | model_onnx_sha256s | string |  | unknown | models_unknown_reason | SHA-256 ของไฟล์ ONNX · โมเดลที่ใช้ (หลายโมเดลคั่นด้วย ; ตามลำดับเดียวกันทุกคอลัมน์) UNKNOWN MissingData เมื่อ manifest ของ CV ไม่มีข้อมูลนี้ | SHA-256 of the ONNX files - Models used (several models are joined with ; in the same order in every column). UNKNOWN MissingData when the CV manifest does not have this |  |
| 15 | model_source_sha256s | string |  | unknown | models_unknown_reason | SHA-256 ของน้ำหนักต้นฉบับ · โมเดลที่ใช้ (หลายโมเดลคั่นด้วย ; ตามลำดับเดียวกันทุกคอลัมน์) UNKNOWN MissingData เมื่อ manifest ของ CV ไม่มีข้อมูลนี้ | SHA-256 of the source weights - Models used (several models are joined with ; in the same order in every column). UNKNOWN MissingData when the CV manifest does not have this |  |
| 16 | model_weights_licenses | string |  | unknown | models_unknown_reason | ไลเซนส์ของน้ำหนัก · โมเดลที่ใช้ (หลายโมเดลคั่นด้วย ; ตามลำดับเดียวกันทุกคอลัมน์) UNKNOWN MissingData เมื่อ manifest ของ CV ไม่มีข้อมูลนี้ | Licences of the weights - Models used (several models are joined with ; in the same order in every column). UNKNOWN MissingData when the CV manifest does not have this |  |
| 17 | models_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ model_names, model_onnx_sha256s, model_source_sha256s, model_weights_licenses (ว่างเมื่อรู้ค่า) | Why model_names, model_onnx_sha256s, model_source_sha256s, model_weights_licenses is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 18 | device | string |  | unknown | runtime_unknown_reason | อุปกรณ์ (dml, cuda, cpu) · เครื่องที่รัน CV: อุปกรณ์และ provider ของ ONNX Runtime (provider คั่นด้วย ;) | Device (dml, cuda, cpu) - Where the CV ran: device and ONNX Runtime providers (providers joined with ;) |  |
| 19 | providers | string |  | unknown | runtime_unknown_reason | provider · เครื่องที่รัน CV: อุปกรณ์และ provider ของ ONNX Runtime (provider คั่นด้วย ;) | Providers - Where the CV ran: device and ONNX Runtime providers (providers joined with ;) |  |
| 20 | runtime_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ device, providers (ว่างเมื่อรู้ค่า) | Why device, providers is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 21 | cv_created_at | string | UTC ISO-8601 | unknown | cv_created_at_unknown_reason | เวลาที่ CV เขียน manifest | When the CV process wrote its manifest |  |
| 22 | cv_created_at_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ cv_created_at (ว่างเมื่อรู้ค่า) | Why cv_created_at is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 23 | config_effective_json | string | JSON | unknown | config_effective_json_unknown_reason | ค่าตั้งที่ CV ใช้จริงทั้งหมด (config_effective ใน manifest; พาธเต็มเหลือเฉพาะชื่อไฟล์เหมือน manifest_json) | Every setting the CV really used (config_effective of the manifest; full paths are reduced to file names, as in manifest_json) |  |
| 24 | config_effective_json_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ config_effective_json (ว่างเมื่อรู้ค่า) | Why config_effective_json is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 25 | manifest_sha256 | string | sha256 hex | never |  | SHA-256 ของข้อความ manifest.json ของ CV ตามที่เก็บไว้ในโปรเจกต์ก่อนตัดพาธออก (ไว้ตรวจที่มา) | SHA-256 of the text of the CV manifest.json as stored in the project, before the paths were taken out (to check where manifest_json came from) |  |
| 26 | manifest_json | string | JSON | never |  | manifest.json ของ CV ทั้งก้อน แต่ตัดพาธของเครื่องผู้ใช้ออก: video.path เป็น null และข้อความที่เป็นพาธเต็มเหลือเฉพาะชื่อไฟล์ | The whole CV manifest.json with the paths of the user's machine taken out: video.path is null and every text that is a full path is reduced to its file name |  |

## track_stats_subjects

- TH: สถิติกายภาพจากแทร็ก: หนึ่งแถวต่อ (ผู้เล่นที่ยืนยันแล้ว หรือแทร็กที่ยังไม่มีผู้เล่น) ต่อครึ่ง และแถว total ของทั้งแมตช์ (ประมาณจากกล้องตัวเดียว ไม่ใช่ค่าวัดจริง; ค่าที่ไม่รู้ว่าง + เหตุผล)
- EN: Physical statistics from the tracks: one row per (confirmed player, or a track with no player) per half, and a total row for the whole match (an estimate from one camera, not a measurement; UNKNOWN is empty plus a reason)
- Order / ลำดับแถว: subject order of the statistics (team in match order, players before unnamed tracks, then id); for each subject the halves in order, the frames outside every known half if there are any, then the total row

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | scope | string |  | never |  | ขอบเขตของแถว: half = หนึ่งครึ่ง, outside_halves = เฟรมที่ไม่อยู่ในครึ่งใดที่รู้ขอบ, total = ทั้งแมตช์ | Scope of the row: half = one half, outside_halves = frames that lie in no half with known ends, total = the whole match | half \| outside_halves \| total |
| 2 | half_index | int64 |  | unknown | half_index_unknown_reason | ลำดับครึ่ง (UNKNOWN: NotTagged = เฟรมนอกครึ่งที่รู้ขอบ, NotApplicable = แถว total) | Half number (UNKNOWN: NotTagged = frames outside the known halves, NotApplicable = the total row) |  |
| 3 | half_index_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ half_index (ว่างเมื่อรู้ค่า) | Why half_index is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 4 | team_id | string | guid | unknown | team_id_unknown_reason | ทีมของผู้เล่นหรือแทร็ก (ผู้เล่นที่ยืนยันใช้ทีมตามรายชื่อ) | Team of the player or track (a confirmed player takes the roster team) |  |
| 5 | team_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_id (ว่างเมื่อรู้ค่า) | Why team_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 6 | team_side | string |  | unknown | team_side_unknown_reason | ฝั่งของทีม (other = ทีมที่ไม่ใช่เหย้าหรือเยือนของแมตช์นี้) | Side of the team (other = a team that is neither home nor away of this match) | home \| away \| other |
| 7 | team_side_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_side (ว่างเมื่อรู้ค่า) | Why team_side is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 8 | player_id | string | guid | unknown | player_id_unknown_reason | ผู้เล่นที่คนยืนยันว่าเป็นแทร็กเหล่านี้ (UNKNOWN NotTagged = ยังไม่มีใครยืนยัน แถวนี้เป็นของแทร็กเดียว) | Player a person confirmed these tracks to be (UNKNOWN NotTagged = nobody confirmed; the row is about one track) |  |
| 9 | player_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ player_id (ว่างเมื่อรู้ค่า) | Why player_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 10 | track_ids | string | guid; guid ... | never |  | แทร็กที่ใช้ เรียงตามรหัส คั่นด้วย ; | The tracks used, in id order, joined with ; |  |
| 11 | role | string |  | unknown | role_unknown_reason | บทบาท (UNKNOWN เมื่อแทร็กไม่ตรงกัน) | Role (UNKNOWN when the tracks disagree) | Player \| Goalkeeper \| Referee \| Other |
| 12 | role_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ role (ว่างเมื่อรู้ค่า) | Why role is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | observed_s | float64 | s | never |  | เวลาที่มีตำแหน่งใช้ได้ | Time that has a usable position |  |
| 14 | observed_frames | int64 | frame | never |  | จำนวนเฟรมที่มีตำแหน่งใช้ได้ | Frames that have a usable position |  |
| 15 | points_given | int64 |  | never |  | จำนวนจุดที่ได้รับ (ภายในตัวกรอง) ก่อนตัดทิ้ง | Points given (inside the filter), before any were thrown away |  |
| 16 | points_dropped | int64 |  | never |  | จำนวนจุดที่ถูกตัดทิ้ง (ไม่มีตำแหน่งสนาม ไม่ใช่ตัวเลข เฟรมซ้ำ จุดกระโดด ท่อนสั้น หรือจุดที่ CV เติม) นับแยกตามเหตุผลในโปรแกรม | Points thrown away (no pitch position, not a number, a doubled frame, a spike, a short segment or a point CV filled in), counted by reason inside the program |  |
| 17 | window_frames | int64 | frame | unknown | window_frames_unknown_reason | จำนวนเฟรมของครึ่งในตัวกรอง (UNKNOWN เมื่อไม่รู้ครึ่ง หรือเป็นแถวของทีม) | Frames of the half inside the filter (UNKNOWN without a known half, and for a team row) |  |
| 18 | window_frames_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ window_frames (ว่างเมื่อรู้ค่า) | Why window_frames is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 19 | fraction_of_window | float64 | 0-1 | unknown | fraction_of_window_unknown_reason | เฟรมที่มีตำแหน่ง ÷ window_frames (% ครอบคลุมของครึ่ง) | Observed frames divided by window_frames (coverage of the half) |  |
| 20 | fraction_of_window_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ fraction_of_window (ว่างเมื่อรู้ค่า) | Why fraction_of_window is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 21 | span_frames | int64 | frame | never |  | จำนวนเฟรมจากเฟรมแรกถึงเฟรมสุดท้ายที่มีตำแหน่ง | Frames from the first to the last observed frame |  |
| 22 | fraction_of_span | float64 | 0-1 | unknown | fraction_of_span_unknown_reason | เฟรมที่มีตำแหน่ง ÷ span_frames (% ครอบคลุมของช่วงที่แทร็กมีอยู่) | Observed frames divided by span_frames (coverage of the life of the track) |  |
| 23 | fraction_of_span_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ fraction_of_span (ว่างเมื่อรู้ค่า) | Why fraction_of_span is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 24 | total_distance_m | float64 | m | unknown | total_distance_m_unknown_reason | ระยะรวม (ประมาณจากกล้อง; ไม่รวมก้าวที่ช้ากว่า zone_deadband_kmh; UNKNOWN เมื่อวัดก้าวไม่ได้เลย) | Total distance (estimated from the camera; steps slower than zone_deadband_kmh are not counted; UNKNOWN when no step could be measured) |  |
| 25 | total_distance_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ total_distance_m (ว่างเมื่อรู้ค่า) | Why total_distance_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 26 | zone1_m | float64 | m | unknown | zone1_m_unknown_reason | ระยะในโซนความเร็วที่ 1 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 1 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 27 | zone1_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone1_m (ว่างเมื่อรู้ค่า) | Why zone1_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 28 | zone2_m | float64 | m | unknown | zone2_m_unknown_reason | ระยะในโซนความเร็วที่ 2 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 2 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 29 | zone2_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone2_m (ว่างเมื่อรู้ค่า) | Why zone2_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 30 | zone3_m | float64 | m | unknown | zone3_m_unknown_reason | ระยะในโซนความเร็วที่ 3 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 3 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 31 | zone3_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone3_m (ว่างเมื่อรู้ค่า) | Why zone3_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 32 | zone4_m | float64 | m | unknown | zone4_m_unknown_reason | ระยะในโซนความเร็วที่ 4 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 4 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 33 | zone4_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone4_m (ว่างเมื่อรู้ค่า) | Why zone4_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 34 | zone5_m | float64 | m | unknown | zone5_m_unknown_reason | ระยะในโซนความเร็วที่ 5 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 5 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 35 | zone5_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone5_m (ว่างเมื่อรู้ค่า) | Why zone5_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 36 | max_speed_kmh | float64 | km/h | unknown | max_speed_kmh_unknown_reason | ความเร็วสูงสุด (จากตัวอย่างที่มีหน้าต่างเต็มเท่านั้น; ต่ำกว่าจริงได้สำหรับช่วงที่สั้นกว่า ~1 วินาที) | Maximum speed (from samples with a full window only; it reads low for efforts shorter than about a second) |  |
| 37 | max_speed_kmh_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ max_speed_kmh (ว่างเมื่อรู้ค่า) | Why max_speed_kmh is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 38 | mean_speed_kmh | float64 | km/h | unknown | mean_speed_kmh_unknown_reason | ความเร็วเฉลี่ย = ระยะ ÷ เวลาของก้าว | Mean speed = distance / step time |  |
| 39 | mean_speed_kmh_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ mean_speed_kmh (ว่างเมื่อรู้ค่า) | Why mean_speed_kmh is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 40 | sprints | int64 |  | unknown | sprints_unknown_reason | จำนวนสปรินต์ (ช่วงต่อเนื่องที่ความเร็ว ≥ sprint_threshold_kmh นาน ≥ min_sprint_seconds) | Number of sprints (an unbroken run at or above sprint_threshold_kmh that lasts at least min_sprint_seconds) |  |
| 41 | sprints_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ sprints (ว่างเมื่อรู้ค่า) | Why sprints is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 42 | step_s | float64 | s | never |  | เวลาที่ก้าวที่วัดได้ครอบคลุม (ฐานของระยะ ไม่เท่ากับ observed_s) | Time covered by the measured steps (the basis of the distance; not the same as observed_s) |  |
| 43 | no_speed_s | float64 | s | never |  | วินาทีที่มีตำแหน่งแต่ไม่มีความเร็วใช้ได้ จึงไม่มีระยะ (ท่อนสั้นกว่าหน้าต่าง) เช่น ช่วงสั้นกว่า 1 วินาทีไม่มีความเร็ว | Observed seconds with no usable speed, so no distance (a segment shorter than the window), for example a stretch shorter than one second has no speed |  |
| 44 | held_edge_s | float64 | s | never |  | วินาทีของก้าวที่ใช้ความเร็วจากตัวอย่างที่ใกล้ที่สุดที่มีหน้าต่างเต็ม (ขอบท่อน) ไม่ใช้กับความเร็วสูงสุดและสปรินต์ | Seconds of steps whose speed was held from the nearest full window at a segment edge; not used for the maximum speed or the sprints |  |
| 45 | distance_below_stationary_m | float64 | m | never |  | ระยะของก้าวที่ช้ากว่า zone_deadband_kmh ซึ่งไม่ได้นับใน total_distance_m (ส่วนใหญ่คือสัญญาณรบกวนของตำแหน่ง) | Distance of steps slower than zone_deadband_kmh, which is not in total_distance_m (mostly position noise) |  |
| 46 | zone_deadband_kmh | float64 | km/h | never |  | ความเร็ว (กม./ชม.) ที่ต่ำกว่านี้ถือว่ายืนนิ่ง ไม่นับระยะ (0 = ปิด) ดังนั้นโซนแรกเริ่มที่ค่านี้จริง ๆ | Speed (km/h) below which a step counts as standing still and adds no distance (0 = off), so the first zone really starts here |  |

## track_stats_teams

- TH: สถิติกายภาพรวมต่อทีม: หนึ่งแถวต่อ (ทีม, ครึ่ง) และแถว total (ระยะและเวลารวมกัน ความเร็วสูงสุดคือค่าสูงสุดของทุกคน)
- EN: Physical statistics added up per team: one row per (team, half) and a total row (distances and times add up; the maximum speed is the largest of all)
- Order / ลำดับแถว: teams in match order, then teams not in the match, then the group with no known team; for each the halves in order, the frames outside every known half if there are any, then the total row

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | scope | string |  | never |  | ขอบเขตของแถว | Scope of the row | half \| outside_halves \| total |
| 2 | half_index | int64 |  | unknown | half_index_unknown_reason | ลำดับครึ่ง | Half number |  |
| 3 | half_index_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ half_index (ว่างเมื่อรู้ค่า) | Why half_index is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 4 | team_id | string | guid | unknown | team_id_unknown_reason | ทีม (UNKNOWN = กลุ่มของผู้เล่นที่ไม่รู้ทีม) | Team (UNKNOWN = the group of subjects with no known team) |  |
| 5 | team_id_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_id (ว่างเมื่อรู้ค่า) | Why team_id is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 6 | team_side | string |  | unknown | team_side_unknown_reason | ฝั่งของทีม | Side of the team | home \| away \| other |
| 7 | team_side_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ team_side (ว่างเมื่อรู้ค่า) | Why team_side is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 8 | subject_count | int64 |  | never |  | จำนวนผู้เล่น/แทร็กที่รวมกัน | Number of players or tracks added together |  |
| 9 | observed_s | float64 | s | never |  | เวลาที่มีตำแหน่งใช้ได้ | Time that has a usable position |  |
| 10 | observed_frames | int64 | frame | never |  | จำนวนเฟรมที่มีตำแหน่งใช้ได้ | Frames that have a usable position |  |
| 11 | points_given | int64 |  | never |  | จำนวนจุดที่ได้รับ (ภายในตัวกรอง) ก่อนตัดทิ้ง | Points given (inside the filter), before any were thrown away |  |
| 12 | points_dropped | int64 |  | never |  | จำนวนจุดที่ถูกตัดทิ้ง (ไม่มีตำแหน่งสนาม ไม่ใช่ตัวเลข เฟรมซ้ำ จุดกระโดด ท่อนสั้น หรือจุดที่ CV เติม) นับแยกตามเหตุผลในโปรแกรม | Points thrown away (no pitch position, not a number, a doubled frame, a spike, a short segment or a point CV filled in), counted by reason inside the program |  |
| 13 | window_frames | int64 | frame | unknown | window_frames_unknown_reason | จำนวนเฟรมของครึ่งในตัวกรอง (UNKNOWN เมื่อไม่รู้ครึ่ง หรือเป็นแถวของทีม) | Frames of the half inside the filter (UNKNOWN without a known half, and for a team row) |  |
| 14 | window_frames_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ window_frames (ว่างเมื่อรู้ค่า) | Why window_frames is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 15 | fraction_of_window | float64 | 0-1 | unknown | fraction_of_window_unknown_reason | เฟรมที่มีตำแหน่ง ÷ window_frames (% ครอบคลุมของครึ่ง) | Observed frames divided by window_frames (coverage of the half) |  |
| 16 | fraction_of_window_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ fraction_of_window (ว่างเมื่อรู้ค่า) | Why fraction_of_window is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 17 | span_frames | int64 | frame | never |  | จำนวนเฟรมจากเฟรมแรกถึงเฟรมสุดท้ายที่มีตำแหน่ง | Frames from the first to the last observed frame |  |
| 18 | fraction_of_span | float64 | 0-1 | unknown | fraction_of_span_unknown_reason | เฟรมที่มีตำแหน่ง ÷ span_frames (% ครอบคลุมของช่วงที่แทร็กมีอยู่) | Observed frames divided by span_frames (coverage of the life of the track) |  |
| 19 | fraction_of_span_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ fraction_of_span (ว่างเมื่อรู้ค่า) | Why fraction_of_span is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 20 | total_distance_m | float64 | m | unknown | total_distance_m_unknown_reason | ระยะรวม (ประมาณจากกล้อง; ไม่รวมก้าวที่ช้ากว่า zone_deadband_kmh; UNKNOWN เมื่อวัดก้าวไม่ได้เลย) | Total distance (estimated from the camera; steps slower than zone_deadband_kmh are not counted; UNKNOWN when no step could be measured) |  |
| 21 | total_distance_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ total_distance_m (ว่างเมื่อรู้ค่า) | Why total_distance_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 22 | zone1_m | float64 | m | unknown | zone1_m_unknown_reason | ระยะในโซนความเร็วที่ 1 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 1 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 23 | zone1_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone1_m (ว่างเมื่อรู้ค่า) | Why zone1_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 24 | zone2_m | float64 | m | unknown | zone2_m_unknown_reason | ระยะในโซนความเร็วที่ 2 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 2 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 25 | zone2_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone2_m (ว่างเมื่อรู้ค่า) | Why zone2_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 26 | zone3_m | float64 | m | unknown | zone3_m_unknown_reason | ระยะในโซนความเร็วที่ 3 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 3 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 27 | zone3_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone3_m (ว่างเมื่อรู้ค่า) | Why zone3_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 28 | zone4_m | float64 | m | unknown | zone4_m_unknown_reason | ระยะในโซนความเร็วที่ 4 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 4 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 29 | zone4_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone4_m (ว่างเมื่อรู้ค่า) | Why zone4_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 30 | zone5_m | float64 | m | unknown | zone5_m_unknown_reason | ระยะในโซนความเร็วที่ 5 (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh) | Distance in speed zone 5 (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh) |  |
| 31 | zone5_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ zone5_m (ว่างเมื่อรู้ค่า) | Why zone5_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 32 | max_speed_kmh | float64 | km/h | unknown | max_speed_kmh_unknown_reason | ความเร็วสูงสุด (จากตัวอย่างที่มีหน้าต่างเต็มเท่านั้น; ต่ำกว่าจริงได้สำหรับช่วงที่สั้นกว่า ~1 วินาที) | Maximum speed (from samples with a full window only; it reads low for efforts shorter than about a second) |  |
| 33 | max_speed_kmh_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ max_speed_kmh (ว่างเมื่อรู้ค่า) | Why max_speed_kmh is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 34 | mean_speed_kmh | float64 | km/h | unknown | mean_speed_kmh_unknown_reason | ความเร็วเฉลี่ย = ระยะ ÷ เวลาของก้าว | Mean speed = distance / step time |  |
| 35 | mean_speed_kmh_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ mean_speed_kmh (ว่างเมื่อรู้ค่า) | Why mean_speed_kmh is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 36 | sprints | int64 |  | unknown | sprints_unknown_reason | จำนวนสปรินต์ (ช่วงต่อเนื่องที่ความเร็ว ≥ sprint_threshold_kmh นาน ≥ min_sprint_seconds) | Number of sprints (an unbroken run at or above sprint_threshold_kmh that lasts at least min_sprint_seconds) |  |
| 37 | sprints_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ sprints (ว่างเมื่อรู้ค่า) | Why sprints is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 38 | step_s | float64 | s | never |  | เวลาที่ก้าวที่วัดได้ครอบคลุม (ฐานของระยะ ไม่เท่ากับ observed_s) | Time covered by the measured steps (the basis of the distance; not the same as observed_s) |  |
| 39 | no_speed_s | float64 | s | never |  | วินาทีที่มีตำแหน่งแต่ไม่มีความเร็วใช้ได้ จึงไม่มีระยะ (ท่อนสั้นกว่าหน้าต่าง) เช่น ช่วงสั้นกว่า 1 วินาทีไม่มีความเร็ว | Observed seconds with no usable speed, so no distance (a segment shorter than the window), for example a stretch shorter than one second has no speed |  |
| 40 | held_edge_s | float64 | s | never |  | วินาทีของก้าวที่ใช้ความเร็วจากตัวอย่างที่ใกล้ที่สุดที่มีหน้าต่างเต็ม (ขอบท่อน) ไม่ใช้กับความเร็วสูงสุดและสปรินต์ | Seconds of steps whose speed was held from the nearest full window at a segment edge; not used for the maximum speed or the sprints |  |
| 41 | distance_below_stationary_m | float64 | m | never |  | ระยะของก้าวที่ช้ากว่า zone_deadband_kmh ซึ่งไม่ได้นับใน total_distance_m (ส่วนใหญ่คือสัญญาณรบกวนของตำแหน่ง) | Distance of steps slower than zone_deadband_kmh, which is not in total_distance_m (mostly position noise) |  |
| 42 | zone_deadband_kmh | float64 | km/h | never |  | ความเร็ว (กม./ชม.) ที่ต่ำกว่านี้ถือว่ายืนนิ่ง ไม่นับระยะ (0 = ปิด) ดังนั้นโซนแรกเริ่มที่ค่านี้จริง ๆ | Speed (km/h) below which a step counts as standing still and adds no distance (0 = off), so the first zone really starts here |  |

## team_shape

- TH: รูปทรงทีมตามเวลา: หนึ่งแถวต่อ (ทีม, ช่วงเวลา) ตามช่วงของ shape_interval_seconds ใน manifest (ค่าที่ไม่รู้ว่าง + เหตุผล; ไม่มีแถวสำหรับช่วงที่ทีมไม่มีใครมีตำแหน่งเลย)
- EN: Team shape over time: one row per (team, instant) at the interval of shape_interval_seconds in the manifest (UNKNOWN is empty plus a reason; there is no row for an instant at which nobody of the team has a position)
- Order / ลำดับแถว: team in match order, then video id, then frame

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | team_id | string | guid | never |  | ทีม | Team |  |
| 2 | team_side | string |  | never |  | ฝั่งของทีม | Side of the team | home \| away \| other |
| 3 | video_id | string | sha256 hex | never |  | วิดีโอของช่วงเวลานี้ | Video of this instant |  |
| 4 | frame | int64 | frame | never |  | เฟรมของช่วงเวลา (เวลาอ้างอิงจริง) | Frame of the instant (the real time reference) |  |
| 5 | time_s | float64 | s | never |  | เวลาของเฟรมจากต้นวิดีโอ | Time of the frame from the start of the video |  |
| 6 | half_index | int64 |  | unknown | half_index_unknown_reason | ครึ่งของช่วงเวลา | Half of the instant |  |
| 7 | half_index_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ half_index (ว่างเมื่อรู้ค่า) | Why half_index is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 8 | players_used | int64 |  | never |  | จำนวนผู้เล่นที่เห็นและใช้คำนวณรูปทรง | Players seen at the instant and used for the shape |  |
| 9 | width_m | float64 | m | unknown | width_m_unknown_reason | ความกว้าง = ช่วงตามแกน Y (UNKNOWN เมื่อเห็นผู้เล่นน้อยกว่าเกณฑ์ min_players_for_shape) | Width = extent along Y (UNKNOWN when fewer players than min_players_for_shape were seen) |  |
| 10 | width_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ width_m (ว่างเมื่อรู้ค่า) | Why width_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 11 | length_m | float64 | m | unknown | length_m_unknown_reason | ความยาว = ช่วงตามแกน X | Length = extent along X |  |
| 12 | length_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ length_m (ว่างเมื่อรู้ค่า) | Why length_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 13 | hull_area_m2 | float64 | m2 | unknown | hull_area_m2_unknown_reason | พื้นที่ convex hull | Area of the convex hull |  |
| 14 | hull_area_m2_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ hull_area_m2 (ว่างเมื่อรู้ค่า) | Why hull_area_m2 is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 15 | defensive_line_height_m | float64 | m | unknown | defensive_line_height_m_unknown_reason | ระยะจากเส้นประตูตัวเองถึงผู้เล่นที่ถอยลึกสุดที่ไม่ใช่ผู้รักษาประตู (ต้องรู้ทิศบุกและขนาดสนาม) | Distance from the own goal line to the rearmost player who is not a goalkeeper (needs the attacking direction and the pitch size) |  |
| 16 | defensive_line_height_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ defensive_line_height_m (ว่างเมื่อรู้ค่า) | Why defensive_line_height_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 17 | line_means_x_m | string | JSON array of m | unknown | line_means_x_m_unknown_reason | ค่าเฉลี่ย X ของแต่ละแนว จากประตูตัวเองไปประตูที่บุก (หมุนให้บุกซ้ายไปขวา) เป็นอาร์เรย์ JSON | Mean X of each line from the own goal toward the attacked goal (turned to attack left to right), a JSON array |  |
| 18 | line_means_x_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ line_means_x_m (ว่างเมื่อรู้ค่า) | Why line_means_x_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |
| 19 | line_spacings_m | string | JSON array of m | unknown | line_spacings_m_unknown_reason | ระยะห่างระหว่างแนวที่ติดกัน เป็นอาร์เรย์ JSON | Distances between neighbouring lines, a JSON array |  |
| 20 | line_spacings_m_unknown_reason | string |  | reason |  | เหตุผลที่ไม่รู้ค่าของ line_spacings_m (ว่างเมื่อรู้ค่า) | Why line_spacings_m is unknown (empty when the value is known) | NotObserved \| NotTagged \| LowConfidence \| NoCalibration \| Ambiguous \| NotApplicable \| MissingData |

## data_dictionary

- TH: พจนานุกรมข้อมูลนี้: หนึ่งแถวต่อหนึ่งคอลัมน์ของทุกไฟล์ (รวมตัวมันเอง)
- EN: This data dictionary: one row per column of every file (including itself)
- Order / ลำดับแถว: table order of the export, then column position

| # | column | type | unit | null | reason column | TH | EN | values |
|---|---|---|---|---|---|---|---|---|
| 1 | file | string |  | never |  | ชื่อตาราง (ไฟล์ <ชื่อ>.csv และ <ชื่อ>.parquet) | Table name (files <name>.csv and <name>.parquet) |  |
| 2 | position | int64 |  | never |  | ลำดับคอลัมน์ในไฟล์ เริ่มที่ 1 | Column position in the file, from 1 |  |
| 3 | column | string |  | never |  | ชื่อคอลัมน์ | Column name |  |
| 4 | type | string |  | never |  | ชนิด: int64, float64, bool หรือ string (ใน Parquet คือ INT64, DOUBLE, BOOLEAN, UTF-8) | Type: int64, float64, bool or string (in Parquet: INT64, DOUBLE, BOOLEAN, UTF-8) | int64 \| float64 \| bool \| string |
| 5 | unit | string |  | structural |  | หน่วยหรือรูปแบบ (ว่าง = ไม่มี) | Unit or format (empty = none) |  |
| 6 | nullability | string |  | never |  | ค่าว่างหมายถึงอะไร: never = ไม่เคยว่าง, unknown = ว่าง = UNKNOWN (ดูคอลัมน์ reason_column), structural = ว่างเพราะโครงสร้าง, reason = คอลัมน์เหตุผล | What empty means: never = never empty, unknown = empty = UNKNOWN (see reason_column), structural = empty by construction, reason = a reason column | never \| unknown \| structural \| reason |
| 7 | reason_column | string |  | structural |  | ชื่อคอลัมน์ที่บอกเหตุผลเมื่อค่านี้ว่าง (ว่างถ้าไม่มี) | Name of the column that says why this one is empty (empty if none) |  |
| 8 | description_th | string |  | never |  | คำอธิบายภาษาไทย | Description in Thai |  |
| 9 | description_en | string |  | never |  | คำอธิบายภาษาอังกฤษ | Description in English |  |
| 10 | values | string |  | structural |  | ค่าที่เป็นไปได้ (ว่าง = ค่าอิสระ) | Possible values (empty = free value) |  |

<!-- END GENERATED: data-dictionary -->

## 8. `manifest.json`
UTF-8 ไม่มี BOM, JSON จัดย่อหน้า 2 ช่อง, ขึ้นบรรทัดใหม่ `\n` · ไม่มีเวลาหรือสุ่มอื่นนอกจาก `created_at_utc` ฟิลด์:

| ฟิลด์ | ความหมาย |
|---|---|
| `export_format` | `sptb-export-v1` |
| `created_at_utc` | เวลา UTC ที่ส่งออก (**ค่าเดียวที่เปลี่ยนเมื่อส่งออกข้อมูลเดิมซ้ำ**) |
| `app.version`, `app.git_commit` | เวอร์ชันโปรแกรม; git commit (null ถ้าไม่รู้) |
| `project.project_id`, `project.schema_version`, `project.created_at`, `project.created_by_app_version` | ของไฟล์โปรเจกต์ |
| `match.match_id`, `match.title` | แมตช์ที่ส่งออก |
| `options` | `csv`, `parquet`, `sportscode`, `include_deleted_tracks` ที่ผู้ใช้เลือก |
| `track_stats_engine` | **v1.1 เฉพาะเมื่อส่งออกสถิติจากแทร็ก:** `name`, `version` ของตัวคำนวณที่ทำตัวเลขใน `track_stats_subjects`, `track_stats_teams`, `team_shape` |
| `track_stats_options` | **v1.1 เฉพาะเมื่อส่งออกสถิติจากแทร็ก:** ทุกพารามิเตอร์ที่ใช้คำนวณ (ชื่อ → ข้อความ ตามลำดับ) รวม `speed_zones_kmh` (ชื่อโซนและขอบล่าง km/h ของ `zone1_m` ถึง `zone5_m` ตามลำดับ ผู้ใช้แก้ได้) และเกณฑ์อื่น เช่น `zone_deadband_kmh`; ถ้าไม่ส่งออกสถิติ ไม่มีสองฟิลด์นี้ · ถ้าค่าที่เก็บไว้ในโปรเจกต์ (โซนความเร็ว / เกณฑ์ความครอบคลุม) อ่านไม่ได้ จึงใช้ค่าเริ่มต้น จะมีรายการ `stored_settings_unreadable_default_used` = ชื่อ key ที่ใช้ค่าเริ่มต้นแทน (คั่นด้วย `,`) · ถ้าอ่านได้ทั้งหมดไม่มีรายการนี้ |
| `left_out` | `deleted_events`, `deleted_tracks` (ที่ไม่ส่งออก), `sportscode_events_without_exact_time` (เหตุการณ์ที่ไม่มีเวลาแม่นพอสำหรับ Sportscode §9) |
| `videos[]` | `video_id`, `frame_count`, `frame_rate_num/den`, `is_constant_frame_rate`, `pts_sha256`, `pitch_projection` (`fingerprint`, `row_count`, `completed_at` ของการคำนวณตำแหน่งสนามของจุดแทร็ก หรือ null ถ้ายังไม่เคยคำนวณครบ), `pitch_projection_current` (`true` = ตำแหน่งสนามของจุดแทร็กคำนวณจากคาลิเบรตตามที่เป็นอยู่ตอนส่งออก, `false` = คาลิเบรตเปลี่ยนไปหรือยังไม่เคยคำนวณ จึงอาจเป็นค่าเก่า, `null` = ไม่ได้ตรวจ) |
| `cv_runs[]` | `cv_run_id`, `video_id`, `contract_version`, `status`, `imported_at`, `models` (รายการ `{name, onnx_sha256, source_sha256, weights_license}` ตามลำดับใน manifest ของ CV, หรือ `null` ถ้า manifest ของ CV ไม่มีข้อมูลโมเดลครบ) |
| `files[]` | ทุกไฟล์ยกเว้น manifest เอง: `name`, `kind` (`table`/`dictionary`/`sportscode`), `format` (`csv`/`parquet`/`md`/`xml`), `table`, `rows` (จำนวนแถวข้อมูล ไม่นับหัวตาราง; จำนวน instance สำหรับ Sportscode; null สำหรับ `md`), `bytes`, `sha256` (ตัวพิมพ์เล็ก), `video_id` (วิดีโอที่ไฟล์ Sportscode อ้างถึง เวลาในไฟล์นับจากต้นวิดีโอนั้น; `null` สำหรับไฟล์อื่น) |

**ไฟล์ของ v1.1 (เมื่อเลือกส่งออกสถิติจากแทร็ก):** `track_stats_subjects.csv`, `track_stats_teams.csv`, `team_shape.csv` และ `.parquet` ของแต่ละตาราง (นับใน `files[]` เหมือนตารางอื่น; `data_dictionary` ของการส่งออกนั้นอธิบาย 3 ตารางนี้ด้วย) · ตัวเลขทั้งหมดเป็น**ค่าประมาณจากกล้องตัวเดียว** (ระยะ ความเร็ว รูปทรงทีม) ค่าที่วัดไม่ได้ว่าง + เหตุผลตามกฎ §4 · ตัวกรองของการส่งออกคือ**ทั้งแมตช์** (ทุกครึ่ง ทุกทีม ไม่รวมกรรมการ)

ผู้รับตรวจไฟล์ได้ด้วย `sha256` ใน `files[]` (ต้องตรงกับไฟล์จริง) และเทียบ `project.*`, `videos[].pts_sha256` กับโปรเจกต์ต้นทาง

## 9. Sportscode XML
รูปแบบ Hudl Sportscode "XML instances": `<file><ALL_INSTANCES><instance>...` UTF-8 ไม่มี BOM

```xml
<file>
  <ALL_INSTANCES>
    <instance>
      <ID>1</ID>
      <start>0.000000</start>
      <end>7.040000</end>
      <code>SHOT</code>
      <label><group>Team</group><text>Home United</text></label>
      <label><group>Player</group><text>Alice</text></label>
      ...
    </instance>
  </ALL_INSTANCES>
</file>
```
- **หนึ่ง event = หนึ่ง `<instance>`**, `ID` นับจาก 1 ตามลำดับเดียวกับ `events` · `code` = รหัสปุ่ม (`events.code`)
- **`start` / `end` เป็นวินาทีนับจากต้นไฟล์วิดีโอ** (ไม่ใช่จากต้นครึ่ง ออฟเซ็ตของครึ่งรวมอยู่ในเฟรมแล้ว) ทศนิยม 6 หลัก คิดจากเลขเต็มและเฟรมเรตแบบเศษส่วน (ไม่ผ่าน double) ปัดเป็นไมโครวินาทีที่ใกล้ที่สุด · ช่วงเวลา = ช่วงคลิปเดียวกับตอนส่งออกคลิปวิดีโอ (หน้านำเสนอ): `ClipPlanner` ขยายเหตุการณ์ด้วย lead/lag ของปุ่ม (ถ้าปุ่มหายใช้ค่าตั้งต้น 5000/3000 ms) ปัดขอบออกเป็นเฟรมเต็ม ตัดที่ขอบวิดีโอ · `start` = เวลาต้นเฟรมแรกของคลิป `end` = เวลาสิ้นเฟรมสุดท้ายของคลิป (คือต้นเฟรมถัดไป)
- **ป้าย `<label><group>…</group><text>…</text></label>`** เรียง: `Team` (ชื่อทีม), `Player` (ชื่อที่แสดง), `Outcome`, `Half` (ลำดับครึ่ง), `SPADL` (ชนิด SPADL ของปุ่ม), `Playlist` (ชื่อ playlist ที่ยังไม่ถูกลบและมี event นี้ หนึ่งป้ายต่อ playlist), แล้วคำบรรยาย (`group` = คีย์ เรียงตามตัวอักษร) · **ค่าที่ไม่รู้ไม่มีป้าย** (ไม่ใส่ข้อความ "unknown")
- **ข้อความ:** อักขระที่ XML 1.0 เก็บไม่ได้ (ตัวควบคุมอื่นนอกจาก tab/LF/CR, surrogate ที่ไม่เป็นคู่) ถูกตัดทิ้ง อักขระอื่นไม่เปลี่ยน (CR/LF ในข้อความคงอยู่ด้วยการเข้ารหัส `&#xD;`)
- **เหตุการณ์ที่ไม่ส่งออก:** เหตุการณ์ของวิดีโอที่เฟรมเรตไม่คงที่ หรือที่เริ่มหลังเฟรมสุดท้าย ไม่มีเวลาแม่น จึงข้าม และนับไว้ใน `manifest.left_out.sportscode_events_without_exact_time`
- **หลายวิดีโอ:** ถ้ามีเหตุการณ์ในวิดีโอเดียว ใช้ชื่อ `sportscode.xml` ถ้ามีหลายวิดีโอ แยกไฟล์ละวิดีโอชื่อ `sportscode_<12 ตัวแรกของ video_id>.xml` (เวลาของแต่ละไฟล์อ้างวิดีโอของมันเอง)
- **ยังไม่ได้ทดสอบกับ Sportscode จริง (NOT RUN):** ไม่มีโปรแกรม Hudl Sportscode ในเครื่องพัฒนา โครงสร้างข้างต้นตามรูปแบบ XML ที่ Sportscode นำเข้า/ส่งออกตามที่ทราบ ยังไม่มีการยืนยันว่า Sportscode เปิดไฟล์นี้ได้ (ในเทสต์ตรวจแค่ว่าเป็น XML ที่ถูกต้อง เวลาตรงกับเฟรมและเฟรมเรต และป้ายตรงกับ event) และไม่มีส่วนสี/แถว (`ROWS`) ซึ่งไม่รู้ว่า Sportscode ต้องการหรือไม่

## 10. การผ่านเกณฑ์และความทนทาน
- **เขียนแบบ atomic:** เขียนลงโฟลเดอร์ซ่อนข้างโฟลเดอร์ปลายทาง (`.sptb-export-<guid>`) แล้วเปลี่ยนชื่อเป็นปลายทางตอนท้ายสุด · **ยกเลิกหรือล้มกลางทางไม่ทิ้งไฟล์ครึ่ง ๆ ในปลายทาง** (โฟลเดอร์ซ่อนถูกลบ) · ยกเลิกได้จนถึงก่อนขั้นเปลี่ยนชื่อสุดท้าย
- **โฟลเดอร์ปลายทาง:** ต้องไม่มีอยู่ หรือว่าง หรือเป็นการส่งออกครั้งก่อนของรูปแบบนี้ **และไม่มีอะไรอื่นอยู่ข้างใน**: `manifest.json` ที่ `export_format` ขึ้นต้น `sptb-export-` และทุกรายการในโฟลเดอร์ต้องเป็น `manifest.json` หรือไฟล์ที่ manifest นั้นลงรายการไว้ใน `files[]` (ไฟล์หรือโฟลเดอร์ของคนที่วางไว้ทำให้ไม่นับเป็นการส่งออกครั้งก่อน จึงไม่ถูกลบ) ซึ่งจะถูกแทนทั้งโฟลเดอร์ (ไม่ผสมไฟล์เก่าใหม่) ปลายทางอื่นที่ไม่ว่างถูกปฏิเสธก่อนเริ่มงาน (รหัส `ST-EXPORT-DEST`)
- **โฟลเดอร์ชั่วคราวเป็นโฟลเดอร์ซ่อน** (`FileAttributes.Hidden`) จนกว่าจะเปลี่ยนชื่อ แล้วโฟลเดอร์ที่เสร็จเป็นโฟลเดอร์ปกติ
- **หน้า Analyze:** โฟลเดอร์ย่อยชื่อ `sptb-export_<แมตช์>_<วันเวลา>` ถ้าชื่อซ้ำ (ส่งออกสองครั้งในวินาทีเดียวกัน) ต่อท้าย `_2`, `_3` ... ไม่เขียนทับ · **ปฏิเสธการส่งออกขณะโปรแกรมยังคำนวณตำแหน่งบนสนามของจุดแทร็กอยู่** (หลังแก้คาลิเบรต) เพราะ `track_points.pitch_*` จะเป็นค่าเก่า · ถ้าคาลิเบรตเปลี่ยนแล้วแต่ยังไม่ได้คำนวณใหม่ manifest บอกด้วย `videos[].pitch_projection_current = false`
- **ขนาด:** แมตช์เต็ม (แทร็ก 22 × 81,000 จุด + 3,000 event) ส่งออก CSV+Parquet ได้ภายใน 60 วินาทีและหน่วยความจำไม่เกินราว 1 GB (ตัวเลขจริงอยู่ใน handoff ของ T23)

## 11. สิ่งที่เลือกไว้และควรรู้
1. คอลัมน์ `video_id`, `frame` ของ `track_points` ลดเหลือ `track_id` + `frame` (วิดีโอดูได้จาก `tracks.video_id`) เพื่อลดขนาดไฟล์
2. `tracks` ที่ส่งออกเป็นของทุกวิดีโอในโปรเจกต์ (ดู §2)
3. `halves.start_frame` เป็นออฟเซ็ตของครึ่ง; ไม่มีตารางแยกสำหรับ "ลูกอยู่ในการเล่น" (`ball_in_play`) ใน v1 (ยังไม่มีเครื่องมือกรอกข้อมูลนี้ในโปรแกรม)
4. `calibrations.model` ตอนนี้มีค่าเดียวคือ `homography` (T16) ค่าอื่นจะเพิ่มเมื่อมีโมเดลกล้องแบบใหม่ (T16p) โดยคอลัมน์ที่ใช้ไม่ได้กับโมเดลนั้นเป็น UNKNOWN (`NotApplicable`) และคอลัมน์ใหม่ต่อท้าย
5. xG ยังไม่อยู่ในไฟล์ (F-38: ยังไม่มีโมเดล; จะเพิ่มเป็นคอลัมน์ต่อท้ายพร้อมเหตุผลเมื่อมี)
6. คอลัมน์ `cv_runs.manifest_sha256` อยู่ก่อน `manifest_json` (สัญญายังเป็นร่างแรกที่ยังไม่มีใครใช้ จึงไม่ต่อท้าย) ต่อไปคอลัมน์ใหม่ต้องต่อท้ายเสมอ
