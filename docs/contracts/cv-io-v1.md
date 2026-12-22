# สัญญา cv-io-v1: แอป ↔ โปรเซส CV (`sptb-cv`)

- **สถานะ:** v1.3 (T17b, 15 ธ.ค. 2026; เพิ่ม optional `config.ball` และ `manifest.ball`) · ผู้เขียน: Claude · ผู้ใช้: T13, T14, T17 (Python), T15 (CvHost), T06 (นำเข้า)
- **ที่มา:** โมเดลข้อมูลอยู่ใน `domain-v1.md` แนวคิด protocol ลอกจาก v2 `docs/contracts/worker-protocol.md`
- **Risk:** R1 ถ้าแอปกับ CV นับเฟรมต่างกันแม้แค่ 1 เฟรม ทุกอย่างจะผิด
- **การเปลี่ยนแปลง:**
  - เพิ่มคอลัมน์หรือข้อความแบบไม่บังคับได้ใน `cv-io-v1.x` ผู้อ่านต้องไม่สนคอลัมน์ที่ไม่รู้จัก
  - เปลี่ยนความหมายต้องออกเป็น v2 ผู้อ่านต้องปฏิเสธไฟล์ที่ major version ไม่ตรง
  - **v1.3 (15 ธ.ค. 2026, T17b):** เพิ่ม optional `config.ball` และ `manifest.ball` (§11); `ball/` ใช้ schema เดิมใน §6 โดยไม่เปลี่ยนความหมาย (ผู้อ่านเก่าที่ไม่รู้จักคีย์ `ball` ยังอ่านไฟล์ได้) · R1 fixes (16 ธ.ค. 2026): ระบุการติดป้ายแถวเมื่อ `detect_stride > 1` และค่า `null` ของ `coverage_pct`/`mean_confidence` ใน §11
  - **v1.3.1 (22 ธ.ค. 2026, T38):** ค่าตั้งต้นของ `tracker` ขึ้นกับตัวตรวจจับได้: ตัวที่มี tracker profile (ตอนนี้มีแค่ `person-rfdetr-s-t38`: op 0.90 / low 0.10) ใช้ profile เมื่อ `config.tracker` **ไม่ส่งคีย์นั้น** ส่วนค่าที่ส่งมาชนะเสมอ · ตัวเดิมทุกตัวได้ค่าใน §2 เท่าเดิม · ค่าที่ใช้จริงอยู่ใน manifest · ผู้เรียกควรส่งเฉพาะคีย์ที่ผู้ใช้ตั้งเอง (CvHost ยังส่งทุกคีย์ ต้องแก้ก่อนเปิดให้เลือก T38 ในโปรแกรม)

## 1. คำสั่ง
```
<python> -m sptb_cv run --video <abs path> --out <abs dir> --config <abs json> [--device auto|dml|cuda|cpu] [--resume]
<python> -m sptb_cv doctor
```
- **path:** ต้องเป็นแบบเต็มทั้งหมด
- **`--out`:**
  - ถ้ายังไม่มี ให้สร้าง
  - ถ้ามีผลเก่าอยู่โดยไม่ได้สั่ง `--resume` ให้ปฏิเสธด้วย exit 64
  - ตอนเริ่ม ให้ลบไฟล์ `<out>\cancel` ที่ค้างจากรอบก่อน
- **`--device auto`:** ลอง DirectML ก่อน แล้วค่อย CPU (F-20) ส่วน `cuda` ใช้เฉพาะเครื่องวัดผล
- **ถ้า provider ที่ได้จริงไม่ตรงกับที่ขอ:** ส่งข้อความ `warning` (`code="provider_fallback"`)
- **`doctor`:** พิมพ์ JSON ก้อนเดียวลง stdout (รูปแบบเดียวกับ T02) แล้วออกด้วย 0 ถ้าใช้งานได้, 1 ถ้าใช้ไม่ได้ หรือถ้ามี provider fallback

## 2. ไฟล์ค่าตั้ง (`config.json`)
```json
{
  "contract": "cv-io-v1",
  "detector": {"model": "yolox-m", "strategy": "tiled", "tiles": "auto", "min_score": 0.1, "batch": "auto", "detect_stride": 1},
  "tracker": {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60, "min_consec": 2},
  "pitch_polygon": [[x, y], ...],
  "team": {"enabled": false,
           "references": {"a": {"kit": [r,g,b], "goalkeeper": [r,g,b]},
                          "b": {"kit": [r,g,b], "goalkeeper": [r,g,b]},
                          "referee": [[r,g,b], ...]}},
  "frames": {"start": 0, "end": null},
  "checkpoint_every": 500
}
```
- **`pitch_polygon`:** เป็น `null` ได้ ถ้าเป็น null คอลัมน์ `in_pitch` ทั้งหมดจะเป็น null
- **`references`:**
  - เป็น `null` ได้ แปลว่าให้ CV จัดกลุ่มสีเอง
  - ค่าในนี้เป็น**สีอ้างอิงที่คนเลือก** แต่ผลที่ CV จัดกลุ่มออกมายังเป็นผลของ CV (`team_source="cv"`)
  - การกำหนดทีมโดยคนเก็บในโดเมน (domain-v1 `Track.TeamId` ที่ `Source=Human`) ไม่อยู่ในไฟล์นี้
- **`a`/`b`:** แอปเป็นคนจำว่า `a`/`b` คือ `TeamId` ไหนตอนสร้างค่าตั้ง แล้วบันทึกไว้ใน `CvRun`
- **ห้ามใช้ค่าเริ่มต้นแบบซ่อน:** ทุกค่าที่ใช้จริง รวมค่าที่ได้จาก `auto` ต้องเขียนลง `manifest.json`
- **ชื่อโมเดล:** ต้องมีอยู่ใน `models/registry.json` และ hash ต้องตรง ถ้าไม่ตรงให้ล้มด้วย exit 1

## 3. หมายเลขเฟรมและขนาดภาพ (สำคัญที่สุด)
**นิยาม:**
- `frame` คือลำดับเฟรมที่ decode ได้ เริ่มที่ 0 ตาม PTS ของสตรีมวิดีโอหลัก เหมือน `IVideoPlayer`
- ขนาดภาพคือขนาด**แสดงผล (crop แล้ว) ไม่หมุน** ทั้งสองฝั่งต้องใช้ค่านี้ เช่น คลิป 132877 คือ 4096×1084 ไม่ใช่ 1088
- **วิดีโอที่มีการหมุนภาพ:** ทั้งสองฝั่งต้องปฏิเสธ (`code="rotated_video_not_supported"`)

**ตัว decode ฝั่ง Python ต้อง:**
- อ่าน PTS ของทุกเฟรมได้จริง (PyAV หรือ OpenCV ที่ตั้ง `CAP_PROP_ORIENTATION_AUTO=0`)
- ไม่หมุนภาพเอง
- **ห้ามใช้ `CAP_PROP_FRAME_COUNT` เป็นจำนวนเฟรม** และห้าม `break` เงียบ ๆ เมื่ออ่านเฟรมไม่ได้ ให้ล้มด้วย `code="decode_error"` พร้อมหมายเลขเฟรม

**ตัวตรวจว่าตรงกัน:**
1. **`video.index_frame_count`:** นับจากดัชนี packet ตอน demux (ไม่ decode) ด้วยวิธีเดียวกับ T05m ใช้เป็น `total_frames` ตั้งแต่เริ่ม
2. **`video.pts_sha256`:**
   - คือ SHA-256 ของข้อความที่เรียง PTS ทุกเฟรมตามลำดับ (ตัวเลขฐานสิบคั่นด้วย `\n`)
   - คิดจากดัชนีเดียวกัน คู่กับ `video.time_base` (`[num, den]`)
   - ฝั่งแอปคิดจาก frame index ของ T05m ด้วยวิธีเดียวกัน แล้ว**ต้องเท่ากันทุกตัวอักษร**
3. **`video.decoded_frame_count`:** เป็น `null` จนกว่าจะ decode ครบทั้งไฟล์ ถ้า decode ครบแล้วไม่เท่ากับ `index_frame_count` ให้ล้มด้วย `code="frame_count_mismatch"`

**ตอนนำเข้า:** แอปตรวจ (1) และ (2) กับ `VideoInfo` ถ้าไม่ตรงให้**ปฏิเสธทั้งชุด** ห้ามเลื่อนหรือปัดเฟรม

**ไฟล์ทดสอบร่วม:** T13 ต้องรันชุดทดสอบกับไฟล์ทดสอบแถบรหัสเฟรมของ T05m (CFR ทั้งสองแบบและไฟล์ที่มี edit list) แล้วยืนยันว่าเฟรม N ของ CV คือภาพเฟรม N ที่อ่านจากแถบรหัส

**VFR:**
- CV ปฏิเสธด้วย `code="vfr_not_supported"` โดยใช้กฎ CFR เดียวกับ `VideoInfo.IsConstantFrameRate`: ทุกช่วง PTS เท่ากับค่ามัธยฐานล่าง (lower median = ค่าที่ตำแหน่ง ⌊(n−1)/2⌋ ของช่วง PTS ที่เรียงแล้ว)ภายใน ±1 tick
- การแปลงเป็น CFR ยังไม่มีเจ้าของงาน (บันทึกเป็นงานค้างใน MASTER)

## 4. ข้อความ (stdout, JSON Lines, UTF-8)
| `type` | ฟิลด์ | เมื่อไหร่ |
|---|---|---|
| `progress` | `stage` = `hash` หรือ `index`, `done`, `total` (หน่วยเป็นไบต์หรือ packet) | **ก่อน `started` ได้**: ใช้ตอนคิด SHA-256 และดัชนี ไฟล์ใหญ่อาจใช้หลายนาที |
| `started` | `contract`, `video_id`, `total_frames` (= `index_frame_count`), `device`, `providers`, `resume_from` | ครั้งเดียว |
| `progress` | `stage` = `detect`/`track`/`team`/`write`, `frame`, `total`, `fps`, `eta_s` | หลัง `started` |
| `warning` | `code`, `message` | ทุกครั้งที่มี |
| `completed` | `out_dir`, `frames_done`, `elapsed_s` | จบสำเร็จ |
| `cancelled` | `frames_done`, `resumable` | ถูกยกเลิก |
| `failed` | `code`, `message`, `resumable` | ล้ม (รวมกรณีคำสั่งผิด เมื่อยังพิมพ์ข้อความได้) |

- **heartbeat:** ทุกช่วงต้องส่ง `progress` อย่างน้อยทุก 2 วินาที ถ้าแอปไม่ได้รับข้อความเกิน 30 วินาที ถือว่าโปรเซสค้าง
- **stdout มีแค่ JSON Lines:** log อื่นส่งไป stderr
- **`code` ที่กำหนดแล้ว:** `usage`, `model_hash_mismatch`, `decode_error`, `frame_count_mismatch`, `vfr_not_supported`, `rotated_video_not_supported`, `resume_mismatch`, `provider_fallback`, `internal`

## 5. ยกเลิก และรหัสออก
- **วิธียกเลิกหลัก:** ส่งบรรทัด `cancel` ทาง stdin (CvHost อาจไม่มี console ทำให้ Ctrl+Break ใช้ไม่ได้)
- **วิธีสำรอง:** สร้างไฟล์ `<out>\cancel`
- **พอยกเลิก:** ต้องเขียน checkpoint และไฟล์ผลของช่วงที่ทำแล้วให้อ่านได้ภายใน 10 วินาที
- **รหัสออก:** `0` สำเร็จ · `1` ล้ม · `2` ยกเลิก · `64` คำสั่งหรือค่าตั้งผิด (ส่ง `failed` ด้วย `code="usage"` ก่อนออก ถ้าทำได้)
- **ฝั่งแอป (T15):** รัน CV ใน Windows Job Object แบบ kill-on-close (แนวคิดจาก v2 `ChildProcessJob.cs`)

## 6. ไฟล์ผลลัพธ์ใน `--out`
ไฟล์ Parquet เขียนเป็นชิ้น (part) เพราะ Parquet ต่อท้ายไม่ได้: `<ชื่อ>/part-00000.parquet`, `part-00001.parquet`, … ผู้อ่านต้องอ่านทุกชิ้นที่ manifest ระบุไว้เท่านั้น
| โฟลเดอร์/ไฟล์ | เนื้อหา | เรียงแถว |
|---|---|---|
| `manifest.json` | §7 | – |
| `detections/` | ผลตรวจจับหลัง NMS 1 แถวต่อกล่อง | `frame`, `x1` |
| `tracks/` | ผลแทร็ก 1 แถวต่อ (track, frame) | `frame`, `track_id` |
| `teams/` | (เมื่อเปิด team) 1 แถวต่อ track | `track_id` |
| `ball/` | (เมื่อเปิด `config.ball`, §11) **1 แถวต่อเฟรม** ทุกเฟรมในช่วง `frames` ไม่ซ้ำ ไม่ข้าม | `frame` |
| `checkpoint/` | สถานะสำหรับ `--resume` | – |

**คอลัมน์ (ชื่อตรงตัว ชนิด Arrow ไม่มีชนิด list เพื่อให้ Parquet.Net อ่านง่าย):**
- **`detections`:** `frame` int64 · `x1, y1, x2, y2` float32 (พิกเซลของภาพขนาดแสดงผล จุดเริ่มซ้ายบน) · `score` float32 · `class` string (`person`) · `in_pitch` bool (null ได้) · `source` string (`cv`)
- **`tracks`:** `track_id` int64 (≥ 0 ไม่ซ้ำภายใน run) · `frame` int64 · `x1, y1, x2, y2` float32 · `foot_x, foot_y` float32 (กึ่งกลางขอบล่าง) · `confidence` float32 · `source` string (`cv` / `interpolated`) · `in_pitch` bool (null ได้)
  - แถว `interpolated`: `confidence` ≤ ค่าที่ต่ำกว่าของเฟรมจริงสองข้าง คูณ 0.9^(ระยะห่างเป็นเฟรมจากเฟรมจริงที่ใกล้ที่สุด)
- **`teams`:**
  - `track_id` int64
  - `role` string (`player` / `goalkeeper` / `referee` / `other` / `unknown`)
  - `team` string (`a` / `b` / `none` / `unknown`): กรรมการและ `other` ใช้ `none`
  - `team_confidence` float32
  - `team_source` string (`cv` เท่านั้น)
  - `colour_l`, `colour_a`, `colour_b` float32 (CIELAB)
- **`ball`:** `frame` int64 · `state` string (`visible` = เจอ / `not_visible` = มั่นใจว่ามองไม่เห็น / `unknown` = ตัวตรวจไม่เจอและไม่รู้) · `x, y` float32 (null เมื่อไม่ใช่ `visible`) · `confidence` float32 · `source` string (`cv` / `interpolated`)

**ความหมายของ "ไม่มีแถว":**
- **เฟรมใน `frames_done`:** "ตรวจแล้วไม่เจอ"
- **เฟรมนอก `frames_done`:** "ยังไม่ได้ประมวลผล" = UNKNOWN

**พิกัดสนาม:** CV ไม่เขียน แอปแปลงเองด้วย `Calibration` เพื่อให้คนแก้คาลิเบรตได้โดยไม่ต้องรัน CV ใหม่

## 7. `manifest.json`
```json
{
  "contract": "cv-io-v1",
  "status": "running|completed|cancelled|failed",
  "video": {"path": "...", "video_id": "<sha256>", "width": 4096, "height": 1084, "time_base": [1, 12800],
            "index_frame_count": 5958, "decoded_frame_count": 5958, "pts_sha256": "<sha256>",
            "fps_num": 25, "fps_den": 1},
  "frames_done": {"start": 0, "end": 5957},
  "parts": {"detections": ["part-00000.parquet"], "tracks": ["..."], "teams": [], "ball": []},
  "config_effective": {"...": "ค่าที่ใช้จริงทั้งหมด"},
  "models": [{"name": "yolox-m", "onnx_sha256": "...", "source_sha256": "...", "weights_license": "Apache-2.0"}],
  "runtime": {"python": "3.12.10", "packages": {"onnxruntime-directml": "1.24.4", "trackers": "2.7.0"},
              "device": "dml", "providers": ["DmlExecutionProvider", "CPUExecutionProvider"]},
  "timing": {"elapsed_s": 0, "fps": 0},
  "created_at": "ISO-8601 UTC"
}
```
เขียนแบบ atomic (เขียนไฟล์ชั่วคราวแล้วแทนที่) ทุกครั้งที่บันทึก checkpoint

## 8. ทำต่อ (`--resume`)
- **checkpoint ต้องเก็บ:**
  - **สถานะเต็มของตัวแทร็ก:** แทร็กที่ยังเปิดอยู่, Kalman state, ตัวนับ lost และ `track_id` ถัดไป
  - เฟรมสุดท้ายที่ commit แล้ว
  - รายชื่อ part ที่เขียนแล้ว
- **เขียนเฉพาะเฟรมที่ปิดแล้ว:** แถวของเฟรม f จะถูกเขียนลง part ก็ต่อเมื่อไม่มีอะไรย้อนกลับมาแก้เฟรม f ได้อีก คือเลยหน้าต่าง `lost_buffer` และ `min_consec` แล้ว รวมถึงแถว `interpolated` ที่เติมย้อนหลัง
  - ดังนั้นทุก part จึงเรียงตาม (`frame`, `track_id`) และไม่ซ้อนกัน
  - checkpoint เก็บแถวที่ยังไม่ปิดไว้ในสถานะตัวแทร็ก
- **เมื่อทำต่อ:**
  - โหลดสถานะตัวแทร็ก แล้วทำต่อจากเฟรมถัดไป **ไม่มีการอุ่นเครื่องใหม่**
  - เขียนเฉพาะ part ใหม่
  - part ที่มีอยู่ในโฟลเดอร์แต่ไม่อยู่ใน manifest (เศษจากรอบที่ถูกฆ่า) ให้ลบทิ้งก่อนเริ่ม
  - **ผลรวมทุก part ต้องเท่ากับรันรวดเดียวทุกค่า** (T13 เกณฑ์ข้อ 1)
- **ถ้าค่าต่อไปนี้ไม่ตรงกับรอบเดิม ให้ปฏิเสธด้วย exit 64 (`code="resume_mismatch"`):** `video_id`, `pts_sha256`, `config_effective` หรือ `--device`

## 9. การนำเข้าฝั่งแอป (T06/T15)
1. อ่าน manifest แล้วตรวจ:
   - `contract` major = 1
   - `video_id` ตรงกับวิดีโอในโปรเจกต์
   - `width`/`height` ตรงกับ `VideoInfo.Width/Height`
   - `index_frame_count` และ `pts_sha256` ตรงกับ `VideoInfo` และ frame index ของแอป
   - ถ้าไม่ผ่าน ให้ปฏิเสธทั้งชุด
2. `status = completed`: นำเข้าได้
3. `status = cancelled`: **นำเข้าได้เฉพาะช่วง `frames_done`** และเฟรมนอกช่วงยังเป็น UNKNOWN
4. `status = failed` หรือ `running`: ห้ามนำเข้า
5. นำเข้าตามกติกา "คนชนะ CV" (domain-v1 §6) และเก็บ manifest ทั้งก้อนไว้ใน `CvRun.ManifestJson`

## 10. (v1.2, 3 ธ.ค. 2026) กล้องที่เคลื่อนที่ และพิกัดสนามจาก CV
ข้อนี้ใช้เฉพาะเมื่อ `config.camera.mode = "moving"` เช่น tactical cam หรือโดรน ส่วนกล้องตั้งนิ่ง (`"static"` เป็นค่าเริ่มต้น) ใช้กติกาเดิม ซึ่ง CV ไม่เขียนพิกัดสนาม
- **ค่าตั้ง:**
  - `camera`: `{"mode": "static"|"moving", "anchors": <abs path json>|null, "pitch": {"length_m": 105, "width_m": 68, "status": "assumed"|"confirmed"}}`
- **`camera/` part:** 1 แถวต่อเฟรมที่อยู่ใน `frames_done` เรียงตาม `frame`
  - `frame` int64
  - `h00..h22` float64: homography **ภาพ → สนาม** เป็นเมตรตาม domain-v1 §3 ช่องนี้เป็น null เมื่อสถานะเป็น `lost` หรือ `not_pitch_view`
  - `state` string: `ok` / `uncertain` / `lost` / `not_pitch_view`
  - `residual_px` float32: null ได้
  - `source` string: `human_anchor` / `propagated` / `refined`
  - `anchor_frame` int64: null ได้
- **`tracks/` คอลัมน์เพิ่ม:**
  - `pitch_x`, `pitch_y` float32: เมตร คิดจาก `foot_x, foot_y` และ H ของเฟรมนั้น **เป็น null เมื่อ `state` ไม่ใช่ `ok`/`uncertain`**
  - `pitch_conf` float32: null ได้
  - ห้ามเติมค่าแทน null
- **พิกัดที่คนแก้ชนะ:** แอปเก็บ homography ต่อเฟรมเป็น `CameraPose` (domain-v1) ถ้าคนเพิ่มหรือแก้ anchor แล้วคิดใหม่ เฟรมที่คนยืนยันไว้ห้ามถูกทับ
- **manifest:** เพิ่ม `camera` ที่บอกโหมด, จำนวน anchor, % ของแต่ละสถานะ, residual median/p90 และขนาดสนามพร้อมสถานะ `assumed`/`confirmed`
- **detect_stride:** เฟรมที่ไม่ได้รันตัวตรวจจับ ถ้าไม่มีแถวตรวจจับ ถือว่าเป็น UNKNOWN ไม่ใช่ "ตรวจแล้วไม่เจอ" ช่วงเฟรมที่รันตัวตรวจจับจริงระบุไว้ใน `manifest.detection_frames = {start, end, stride}`

### 10.1 (v1.2.1, 3 ธ.ค. 2026) รายละเอียดเพิ่มหลังรีวิว T30
- **ค่าตั้งเพิ่ม:** `camera.far_goal` (`G2` เป็นค่าเริ่มต้น หรือ `G1`), `camera.orientation` (path ไฟล์ยืนยันฝั่งประตูรายแมตช์), `camera.tracking` (`pitch` เป็นค่าเริ่มต้น หรือ `botsort_cmc`), `camera.pitch_box_m`, `camera.params`
- **`source` ของ `camera/` เพิ่มค่า:** `auto_init` (หาสนามอัตโนมัติได้) และ `relocalised` (กลับมาหาตำแหน่งได้อีกครั้งหลังตัดภาพ)
- **ฝั่งประตู:**
  - **กฎตั้งต้น:** ประตูที่อยู่ด้านบนของภาพ (ไกลกล้อง) คือ G2 กฎนี้ใช้ได้เฉพาะกล้องที่มองตามความยาวสนาม
  - **คนต้องยืนยันต่อแมตช์:** เพราะ domain-v1 กำหนดว่า G1 คือประตูของทีมเหย้า
  - **ถ้าทิศของภาพต่างจากกฎเกิน 80°:** ฝั่งประตูเป็น UNKNOWN (`state=lost`, `reason=orientation_unknown`) แม้คำนวณรูปทรงสนามได้แล้ว
  - **กล้องที่มองจากข้างสนาม:** ฝั่งประตูยังเป็น UNKNOWN จนกว่าคนจะยืนยัน
- **`pitch_x`/`pitch_y` เป็น null เมื่อ:**
  - ค่า w ของการฉาย ≤ 0
  - หรือจุดอยู่นอกสนามเกิน 15 ม.
- **`pitch_conf`:** 0.25 เมื่อไม่มีค่า residual ส่วนกรณีอื่นเขียนสูตรไว้ใน handoff ของ T30
- **manifest `camera` อาจมีฟิลด์เพิ่ม:** `auto_inits`, `auto_init_attempts`, `geometry_*`, `orientation`, `sources`, `needs_anchor_spans`, `anchor_jump_m` (ผู้อ่านต้องข้ามฟิลด์ที่ไม่รู้จัก)

## 11. (v1.3, 15 ธ.ค. 2026) เส้นทางบอล (`config.ball` และ `manifest.ball`, T17b)
- **ค่าตั้งไม่บังคับ (`config.ball`):**
  - `enabled` (`false` เป็นค่าเริ่มต้น): เมื่อเป็น `false` หรือไม่ระบุ คีย์ `ball` จะไม่ถูกเขียนลง `config_effective` / `manifest.json` และไม่เขียน `ball/` part เพื่อให้ผลลัพธ์เดิมเหมือนเดิมทุกบิต
  - เมื่อ `enabled: true`: `{ "enabled": true, "model": "ball-rfdetr-n", "op_threshold": 0.55, "low_conf_threshold": 0.35, "max_speed_px_s": 2500.0, "max_interp_gap": 6, "min_consec": 2, "roi_lost_frames": 3, "blob_assist": true, "batch": "auto" }`
- **`ball/` part:** เขียนตาม §6 (`frame:int64, state:string, x:float32?, y:float32?, confidence:float32, source:string`) เรียงตาม `frame`; ช่วงหายยาว (`> max_interp_gap`) หรือ blip ที่ไม่ยืนยันออกเป็น `state="unknown", x=null, y=null, confidence=0.0, source="cv"`; ช่วงหายสั้น (`<= max_interp_gap`) ออกเป็น `state="visible", source="interpolated"` โดยลดความมั่นใจ `<= min(end_confs) * 0.9^dist`
- **`manifest.ball` (เฉพาะเมื่อ `ball.enabled = true`):** สรุปคุณภาพ `visible_frames`, `interpolated_frames`, `unknown_frames`, `not_visible_frames`, `coverage_pct`, `static_spots_suppressed`, `mean_confidence`, `label_caveat` (ระบุข้อจำกัดป้าย AI ตาม F-41)
  - `coverage_pct` เป็น `null` (ไม่ใช่ `0.0`) เมื่อไม่มีแถวเลย หรือทุกแถวเป็น `unknown` (= ไม่มีข้อมูล ไม่ใช่ "ครอบคลุม 0%") · `mean_confidence` เป็น `null` เมื่อไม่มีแถว `visible` เลย (ค่าเฉลี่ยนับ**รวมแถว `interpolated`** ด้วย) · `static_spots_suppressed` นับ**ครั้งที่จุดนิ่งถูกกด** (จุดเดียวอาจถูกกดซ้ำหลังหมดอายุ)
- **หนึ่งแถวต่อเฟรมเสมอ (รวมเมื่อ `detector.detect_stride > 1`):** ตัวตรวจบอลรันเฉพาะเฟรมตรวจจับ (`start + i*detect_stride` และเฟรมสุดท้าย) แต่ `ball/` ยังต้องมีแถวทุกเฟรม โดยเฟรมที่ข้ามไปติดป้ายแบบซื่อสัตย์ดังนี้:
  - เฟรมที่อยู่ระหว่างการตรวจจับที่ยืนยันแล้วสองครั้งที่ห่างกัน **`<= max_interp_gap` เฟรม** (นับเป็นเฟรม ไม่ใช่จำนวนรอบตรวจ) และผ่าน velocity gate → `state="visible", source="interpolated"` (ความมั่นใจลดตามสูตรข้างบน) และนับเป็น `interpolated_frames`
  - ช่วงที่ห่างกัน **`> max_interp_gap` เฟรม** (เช่น `detect_stride = 10` กับ `max_interp_gap = 6`) → `state="unknown", x=null, y=null, confidence=0.0, source="cv"` ไม่เดา ดังนั้นเมื่อ `detect_stride > max_interp_gap + 1` เฟรมที่ถูกข้ามทั้งหมดเป็น `unknown`
  - ตัวนับการหาย (`lost_frames`, `roi_lost_frames`, การทิ้งล็อก) นับเป็น **เฟรม** (`frame - เฟรมที่ยืนยันล่าสุด`) ไม่ใช่จำนวนรอบตรวจ: ล็อกถูกทิ้งเมื่อรอบตรวจที่พลาดทำให้ห่างจากเฟรมที่ยืนยันล่าสุดเกิน `max_interp_gap` เฟรม (กับ `detect_stride > max_interp_gap` การพลาดรอบเดียวก็ทิ้งล็อก)
  - ตัวเชื่อมโซ่ตอนหาบอลใหม่ (`min_consec`) ยอมให้ห่างกันได้ `max(max_interp_gap, detect_stride - 1)` เฟรม
  - แต่ละเฟรมถูกเขียนออกมา**ครั้งเดียว** (ห้ามมีแถวซ้ำต่อเฟรม; ตัวนำเข้าฝั่งแอปจะ error `ball has two rows for one frame`)
  - **ความเร็วเมื่อ `detect_stride` สูง (R2):** เมื่อ `detect_stride - 1 > roi_lost_frames` (ค่าเริ่มต้น 3 คือ `detect_stride >= 5`) จำนวนเฟรมที่ผ่านไปตั้งแต่บอลที่ยืนยันล่าสุดจะเกิน `roi_lost_frames` ทุกรอบตรวจ ตัวตรวจบอลจึงสแกนแถบสนามเต็มทุกรอบ (ไม่ใช้ Kalman ROI) ผลคือความเร็วที่ได้จาก ROI หายไป และผลไม่ผิดเพี้ยนแค่ช้ากว่า (ไม่ได้วัด)
- **จุดนิ่งปลอม (static spot) กับบอลที่นิ่งจริง (R2):** ตัวติดตามนับตำแหน่งตรวจจับที่นิ่ง (รวมตัวที่ถูกเลือกเป็นบอลด้วย) แต่จะ**กดจุดนั้นเมื่อ** (1) นิ่งครบ `static_min_hits` และ (2) มีผู้ท้าชิงที่ไม่นิ่ง (คะแนน >= `op_threshold` อยู่คนละจุด และจุดของมันยังไม่นิ่ง) อยู่ร่วมต่อเนื่อง `static_competitor_frames` (5) เฟรม · บอลนิ่งจริงที่ไม่มีผู้ท้าชิงดังกล่าว (เตะเริ่ม ฟรีคิก คอร์เนอร์ จุดโทษ) จึงไม่ถูกกด · ถ้าล็อกอยู่บนจุดที่เพิ่งถูกกด ล็อกจะถูกทิ้งเพื่อให้ผู้ท้าชิงรับช่วง · ข้อจำกัด: บอลนิ่งจริงที่มีวัตถุเคลื่อนที่ถูกตรวจจับคะแนน >= `op_threshold` ต่อเนื่อง 5 เฟรมขึ้นไปจะถูกกดได้ (กดจนจุดนั้นหมดอายุ `static_expire_frames` = 120 เฟรมโดยไม่เห็น) · ตรวจจับที่อยู่ตรงกลางจุดที่ถูกกด (ใกล้กว่า `static_max_disp_px`) ถูกทิ้งเสมอ แม้ตอนบอลถูกบัง; ตรวจจับที่เยื้องศูนย์ถูกยอมเมื่อบอลที่ล็อกอยู่คาดว่าจะผ่านจุดนั้น
