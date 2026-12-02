# สัญญา cv-io-v1: แอป ↔ โปรเซส CV (`sptb-cv`)

- **สถานะ:** v1 (T00, 2 ธ.ค. 2026) · ผู้เขียน: Claude · ผู้ใช้: T13 (ฝั่ง Python), T14, T17, T15 (CvHost ฝั่ง .NET), T06 (นำเข้า)
- **ความเกี่ยวข้อง:** โมเดลข้อมูลอยู่ใน `domain-v1.md` แนวคิด protocol ลอกจาก v2 `docs/contracts/worker-protocol.md`
- **Risk:** R1 ถ้าแอปกับ CV นับเฟรมต่างกันแม้แค่ 1 เฟรม ทุกอย่างจะผิด
- **การเปลี่ยนแปลง:** เพิ่มคอลัมน์หรือข้อความแบบไม่บังคับได้ใน `cv-io-v1.x` ส่วนการเปลี่ยนความหมายต้องออกเป็น v2 ผู้อ่านต้องไม่สนคอลัมน์ที่ไม่รู้จัก แต่ต้องปฏิเสธไฟล์ที่ major version ไม่ตรง

## 1. คำสั่ง
```
<python> -m sptb_cv run --video <abs path> --out <abs dir> --config <abs json> [--device auto|dml|cuda|cpu] [--resume]
<python> -m sptb_cv doctor
```
- **path ต้องเป็นแบบเต็มทั้งหมด** ถ้า `--out` ยังไม่มีให้สร้าง และถ้ามีผลเก่าอยู่โดยไม่ได้สั่ง `--resume` ให้ปฏิเสธด้วย exit 64
- **`--device auto`:** ลอง DirectML ก่อน แล้วค่อย CPU (F-20) ส่วน `cuda` ใช้เฉพาะในเครื่องที่ใช้วัดผล
- **ถ้า provider ที่ได้จริงไม่ตรงกับที่ขอ:** ต้องแจ้งเป็นข้อความ `warning` ห้ามเงียบ

## 2. ไฟล์ค่าตั้ง (`config.json`)
```json
{
  "contract": "cv-io-v1",
  "detector": {"model": "yolox-m", "strategy": "tiled", "tiles": "auto", "min_score": 0.1, "batch": "auto", "detect_stride": 1},
  "tracker": {"name": "bytetrack", "op_threshold": 0.75, "low_conf_threshold": 0.35, "lost_buffer": 60, "min_consec": 2},
  "pitch_polygon": [[x, y], ...] | null,
  "team": {"enabled": false, "human_colours": {"team_a": [r,g,b], "team_b": [r,g,b], "referee": [r,g,b]} | null},
  "frames": {"start": 0, "end": null},
  "checkpoint_every": 500
}
```
- **ห้ามใช้ค่าเริ่มต้นแบบซ่อน:** ทุกค่าที่ใช้จริง (รวมค่าที่ได้จาก `auto`) ต้องเขียนลง `manifest.json`
- **ชื่อโมเดล:** ต้องมีอยู่ใน `models/registry.json` และ hash ต้องตรง ถ้าไม่ตรงให้ล้มด้วย exit 1

## 3. หมายเลขเฟรม (สำคัญที่สุด)
- **นิยาม:** `frame` คือลำดับเฟรมที่ decode ได้ เริ่มที่ 0 ตาม PTS เหมือน `IVideoPlayer` (domain-v1 §2)
- **ตอนเริ่ม:** CV ต้องนับเฟรมจริงที่ decode ได้ แล้วเขียน `video.decoded_frame_count` และ `video.first_pts` ลง manifest
- **ตอนนำเข้า:** แอปต้องเทียบ `decoded_frame_count` กับ `VideoInfo.FrameCount` ถ้าไม่เท่ากันให้**ปฏิเสธการนำเข้า** พร้อมข้อความชัดเจน ห้ามเลื่อนหรือปัดเฟรมให้ตรง
- **วิดีโอ VFR:** CV ต้องปฏิเสธด้วย exit 1 และข้อความ `error.code="vfr_not_supported"` จนกว่าจะมีการแปลงเป็น CFR ตอนนำเข้า

## 4. ข้อความความคืบหน้า (stdout, JSON Lines, UTF-8, ทุกบรรทัดคือ JSON ก้อนเดียว)
| `type` | ฟิลด์ | เมื่อไหร่ |
|---|---|---|
| `started` | `contract`, `video_id`, `total_frames`, `device`, `providers`, `resume_from` | ครั้งเดียวตอนเริ่ม |
| `progress` | `frame`, `total`, `fps`, `eta_s`, `stage` (`detect`/`track`/`team`/`write`) | อย่างน้อยทุก 2 วินาที (ใช้เป็น heartbeat ด้วย) |
| `warning` | `code`, `message` | ทุกครั้งที่มี เช่น `provider_fallback` |
| `completed` | `out_dir`, `frames_done`, `elapsed_s` | จบสำเร็จ |
| `cancelled` | `frames_done`, `resumable: true` | ถูกยกเลิก |
| `failed` | `code`, `message`, `resumable` | ล้ม |

- **stdout มีแค่ JSON Lines:** log อื่นทั้งหมดส่งไป stderr
- **ถ้าแอปไม่ได้รับ `progress` เกิน 30 วินาที:** ถือว่าโปรเซสค้าง (T15 จัดการ)

## 5. ยกเลิก และรหัสออก
- **วิธียกเลิก** (อย่างใดอย่างหนึ่ง):
  - ส่งบรรทัด `cancel` ทาง stdin
  - สร้างไฟล์ `<out>\cancel`
  - Ctrl+Break
- **พอยกเลิกแล้ว:** ต้องเขียน checkpoint และไฟล์ผลของช่วงที่ทำเสร็จแล้วให้อ่านได้ ภายใน 10 วินาที
- **รหัสออก:** `0` สำเร็จ · `1` ล้ม · `2` ถูกยกเลิก · `64` ใช้คำสั่งผิดหรือค่าตั้งผิด
- **ฝั่งแอป (T15):** ต้องรัน CV ใน Windows Job Object แบบ kill-on-close กันโปรเซสลูกค้าง (แนวคิดจาก v2 `ChildProcessJob.cs`)

## 6. ไฟล์ผลลัพธ์ใน `--out`
| ไฟล์ | เนื้อหา |
|---|---|
| `manifest.json` | ดู §7 |
| `detections.parquet` | ผลตรวจจับดิบหลัง NMS 1 แถวต่อกล่อง |
| `tracks.parquet` | ผลแทร็ก 1 แถวต่อ (track, frame) |
| `teams.parquet` | (เมื่อเปิด team) 1 แถวต่อ track |
| `ball.parquet` | (สงวนไว้ให้ T17) 1 แถวต่อเฟรม |
| `checkpoint/` | สถานะสำหรับ `--resume` |

**คอลัมน์ (ชื่อตรงตัว ชนิด Arrow):**

`detections.parquet`: `frame` int64 · `x1, y1, x2, y2` float32 (พิกเซลภาพต้นฉบับ, จุดเริ่มซ้ายบน) · `score` float32 · `class` string (`person`) · `in_pitch` bool (null เมื่อไม่มี polygon) · `source` string (`cv`)

`tracks.parquet`: `track_id` int64 (ไม่ซ้ำภายในรอบ) · `frame` int64 · `x1, y1, x2, y2` float32 · `foot_x, foot_y` float32 (กึ่งกลางขอบล่างของกล่อง) · `confidence` float32 · `source` string (`cv` หรือ `interpolated`) · `in_pitch` bool (null ได้)

`teams.parquet`: `track_id` int64 · `role` string (`player`/`goalkeeper`/`referee`/`other`/`unknown`) · `team` string (`a`/`b`/`unknown`) · `team_confidence` float32 · `team_source` string (`cv`/`human`) · `colour_lab` list<float32>[3]

`ball.parquet` (T17): `frame` int64 · `x, y` float32 (null เมื่อไม่เห็น) · `visible` bool · `confidence` float32 · `source` string (`cv`/`interpolated`)

- **พิกัดสนาม:** CV ไม่เขียนลงไฟล์ เพราะแอปแปลงเองด้วย `Calibration` ของ domain-v1 เพื่อให้คนแก้คาลิเบรตแล้วไม่ต้องรัน CV ใหม่
- **ค่า null:** ใช้ได้เฉพาะช่องที่ระบุว่า "null ได้" และ null หมายถึง UNKNOWN

## 7. `manifest.json`
```json
{
  "contract": "cv-io-v1",
  "status": "completed|cancelled|failed|running",
  "video": {"path": "...", "video_id": "<sha256>", "width": 4096, "height": 1080, "decoded_frame_count": 5958, "first_pts": 0, "fps_num": 25, "fps_den": 1},
  "frames_done": {"start": 0, "end": 5957},
  "config_effective": {"...": "ค่าที่ใช้จริงทั้งหมด รวมค่าที่ได้จาก auto"},
  "models": [{"name": "yolox-m", "onnx_sha256": "...", "source_sha256": "...", "weights_license": "Apache-2.0"}],
  "runtime": {"python": "3.12.10", "packages": {"onnxruntime-directml": "1.24.4", "trackers": "2.7.0"}, "device": "dml", "providers": ["DmlExecutionProvider", "CPUExecutionProvider"]},
  "timing": {"elapsed_s": 0, "fps": 0},
  "created_at": "ISO-8601 UTC"
}
```
- ต้องเขียน manifest แบบ atomic (เขียนไฟล์ชั่วคราวแล้วค่อยแทนที่) ทุกครั้งที่บันทึก checkpoint

## 8. ทำต่อ (`--resume`)
- อ่าน `checkpoint/` แล้วเริ่มต่อจากเฟรมแรกที่ยังไม่ได้ commit
- **ห้ามเขียนช่วงเฟรมซ้ำ:** เฟรมที่ใช้อุ่นเครื่องตัวแทร็กต้องไม่ถูกเขียนออก
- **ผลรวมต้องเท่ากับรันรวดเดียว** (T13 เกณฑ์ข้อ 1)
- ถ้า `video_id` หรือ `config_effective` ไม่ตรงกับรอบเดิม ให้ปฏิเสธด้วย exit 64

## 9. การนำเข้าฝั่งแอป (T06/T15)
- อ่าน manifest ก่อน แล้วตรวจ `contract` major version = 1, `video_id` ตรงกับวิดีโอในโปรเจกต์ และ `decoded_frame_count` ตรงกับ `VideoInfo.FrameCount`
- ถ้าข้อใดไม่ผ่าน ให้ปฏิเสธการนำเข้าทั้งชุด
- นำเข้าตามกติกา "คนชนะ CV" (domain-v1 §6) และเก็บ manifest ทั้งก้อนไว้ใน `CvRun.ManifestJson`
