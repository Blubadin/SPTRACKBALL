# สัญญา ailabel-v1: ใบงานและคำตอบสำหรับติดป้ายด้วย AI

- **สถานะ:** v1 (T35a, 16 ธ.ค. 2026) · ผู้เขียน: Claude (Sonnet) · ที่มา: `docs/plan/AI-LABELING.md`, F-41, F-46
- **ขอบเขต:** เครื่องมือใน `cv/src/sptb_cv/ailabel/` ไม่เรียก API ของ AI เอง agent ติดป้าย (Claude subagent ที่ session หลักส่งไป) อ่านภาพในใบงานแล้วเขียน `answer.json`
- **กฎเหล็ก:** ป้ายทุกอันเป็นป้ายที่ AI ติด ไม่ใช่คน (F-41) · ไม่แน่ใจ = `unknown` · เฟรมที่ไม่มีคำตอบหรือคำตอบไม่ผ่าน validate = UNKNOWN (ไม่นับถูกหรือผิด) · ภาพ/ใบงาน/คำตอบเก็บใน `%SPTB_DATA_DIR%\labels\ai\` ไม่เข้า git
- **การ์ดผิดตัว:** `make-packets` ปฏิเสธผล run ที่ `manifest.video.video_id` ไม่ตรง sha256 ของวิดีโอ
- **คำสั่ง:** `python -m sptb_cv ailabel make-packets | validate | evaluate | compare` (รันจาก `cv\src` หรือตั้ง `PYTHONPATH`)

## 1. โครงโฟลเดอร์
```
%SPTB_DATA_DIR%\labels\ai\<clip>\<run_id>\
  index.json                 ผลสุ่มเฟรม (seed, ช่วง, เฟรม, hash วิดีโอ, config, arm)
  f<frame 6 หลัก>\
    packet.json              ใบงาน (§2)
    overview.jpg             ภาพรวมย่อ (กว้าง <= 1560) + ตารางพิกัด
    zoom_<k>.jpg             แถบซูมเต็มความสูง ซ้อนกัน 64 px + ตารางพิกัดเป็นพิกเซลภาพเต็ม
    props_<k>.jpg            แผ่นรวมครอปรายกล่อง (เฉพาะ arm adjudicate): กล่องขยาย ~2 เท่า + หมายเลข
    answer.json              คำตอบของผู้ติดคนที่ 1 (agent เขียน)
    answer.second.json       คำตอบของผู้ติดคนที่ 2 (ติดแบบไม่เห็นคำตอบแรก)
```
path ทุกอันใน `packet.json` เป็น absolute (อิงจาก `SPTB_DATA_DIR`) · ไม่ใช้ path แบบ relative

## 2. `packet.json` (ailabel-packet-v1)
(ตัวอย่างใน §2 และ §3 เป็นเฟรมและตัวเลขสมมติ ไม่ใช่ข้อมูลจริง)
```json
{
  "schema": "ailabel-packet-v1",
  "clip": "example", "run_id": "example_run", "frame": 1234,
  "frame_width": 4096, "frame_height": 1080,
  "image_sha256": "<sha256 ของพิกเซล BGR ที่ถอดรหัสแล้วของเฟรมเต็ม>",
  "image_width": 4096, "image_height": 1080,
  "arm": "adjudicate | scratch",
  "video_name": "117093.mp4", "video_sha256": "...",
  "config": {"zoom_cols": 4, "zoom_rows": 1, "zoom_overlap": 64, "zoom_scale": 1.0, "...": "..."},
  "proposal_source": {"type": "cv_run", "dir": "C:\\...\\run", "min_score": 0.3} ,
  "proposals": [{"id": 0, "x1": 10.0, "y1": 20.0, "x2": 30.0, "y2": 70.0, "score": 0.91}],
  "images": [{
    "id": "zoom_1", "kind": "overview | zoom | proposals", "file": "zoom_1.jpg", "path": "C:\\...\\zoom_1.jpg",
    "sha256": "...", "bytes": 600000, "width": 1088, "height": 1080,
    "regions": [{"proposal_id": null, "transform": {"x0": 960, "y0": 0, "sx": 1.0, "sy": 1.0,
                 "out_x": 0, "out_y": 0, "out_w": 1088, "out_h": 1080}}]
  }],
  "landmark_names": ["corner_g1_t1", "..."],
  "task": {"prompt_file": "cv/tools/ailabel_prompt.md", "prompt_version": "ailabel-prompt-v1",
           "answer_schema": "ailabel-answer-v1", "team_hint": null, "instructions": "..."},
  "answer_path": "C:\\...\\f001234\\answer.json",
  "packet_hash": "<sha256>"
}
```
- **`proposals`:** กล่องที่ CV เสนอ (พิกเซลภาพเต็ม) จาก `detections/` ของผล `sptb_cv run` (cv-io-v1 §6) เรียงตาม (x1, y1) แล้วเลขรันจาก 0 · เฟรมที่อยู่นอก `frames_done` ของ run = UNKNOWN (เครื่องมือหยุดด้วยข้อผิดพลาด ไม่ใช่ถือว่าไม่มีกล่อง) · ขนาดภาพของ run ต้องเท่าวิดีโอ · arm `scratch` ไม่มี `proposals` (รายการว่าง)
- **`transform`:** จุดเต็มเฟรม (x, y) แสดงที่ u = `out_x + (x - x0) * sx`, v = `out_y + (y - y0) * sy` ในภาพ · แปลงกลับ x = `x0 + (u - out_x) / sx` · หน่วยแบบขอบพิกเซล (0,0 = มุมซ้ายบนของพิกเซลแรก) · แผ่น `props_*` มีหลาย region (หนึ่งช่องต่อหนึ่ง proposal ตาม `proposal_id`) · คลาดกลับไปกลับมาไม่เกิน 0.5 px (มีเทสต์)
- **`packet_hash`:** sha256 ของ JSON มาตรฐาน (เรียงคีย์) ของใบงานโดยไม่รวมฟิลด์ที่เป็นที่อยู่ไฟล์ (`path`, `answer_path`, `video_path`) และตัว hash เอง · ครอบคลุม sha256 ของทุกภาพ จึงครอบคลุมเนื้อภาพด้วย
- **arm:** `adjudicate` = AI ตัดสิน/แก้กล่องที่ CV เสนอ และเพิ่มที่ขาด · `scratch` = ไม่มีกล่อง AI วาดทุกคนเองบนแถบซูม (ใช้ซูมละเอียดกว่า: 4x2, x1.4 เพื่อให้ทุกภาพยาวไม่เกิน 1568 px ซึ่ง API ภาพไม่ย่อ) · เฟรมเดียวกันได้เมื่อ seed เท่ากัน จึงเทียบสอง arm ได้

## 3. `answer.json` (ailabel-answer-v1)
```json
{
  "schema": "ailabel-answer-v1",
  "packet_hash": "<ตรงกับ packet.json>",
  "image_sha256": "<ตรงกับ packet.json>", "image_width": 4096, "image_height": 1080,
  "frame": 1234,
  "labeler": "AI (Claude Sonnet 5.5)", "prompt_version": "ailabel-prompt-v1", "labeled_at": "2026-12-16T10:30:00Z",
  "status": "done",
  "is_wide_shot": true,
  "pitch_orientation": "standard",
  "proposals": [
    {"id": 0, "verdict": "ok", "role": "player", "team": "B", "confidence": "high"},
    {"id": 1, "verdict": "adjust", "role": "player", "team": "A", "confidence": "high",
     "box": {"x1": 1000.0, "y1": 400.0, "x2": 1030.0, "y2": 470.0}},
    {"id": 2, "verdict": "wrong"}
  ],
  "missed": [{"box": {"x1": 2000.0, "y1": 500.0, "x2": 2020.0, "y2": 560.0},
              "role": "referee", "team": "unknown", "confidence": "low"}],
  "ball": {"state": "visible", "x": 3000.0, "y": 800.0},
  "landmarks": [{"name": "centre_spot", "x": 3000.0, "y": 700.0}],
  "notes": ""
}
```
| ฟิลด์ | ค่าที่ยอมรับ |
|---|---|
| `status` | `done` · `skip_unusable` (replay/ภาพใกล้/อ่านไม่ออก: ต้องมีแค่ฟิลด์ที่มา + ฟิลด์ยืนยันภาพ + `status` เฟรมนี้ไม่ถูกนำไปให้คะแนน) |
| `is_wide_shot` | `true` · `false` · `"unknown"` |
| `pitch_orientation` | `standard` (g1 = ประตูซ้ายสุดของภาพ, t1 = เส้นข้างไกล/บนสุด) · `mirrored` · `unknown` (ไม่ใส่ = `unknown`) |
| `proposals[].verdict` | `ok` · `adjust` (ต้องมี `box`) · `wrong` · `unknown` |
| `proposals[].role` / `missed[].role` | `player` · `goalkeeper` · `referee` · `other` · `unknown` |
| `...team` | `A` · `B` · `unknown` (ใช้ `task.team_hint` ถ้ามี) |
| `...confidence` | `high` · `low` (บังคับเมื่อ verdict เป็น ok/adjust และใน `missed`) |
| `box` | `{x1,y1,x2,y2}` พิกเซลภาพเต็ม `0 <= x1 < x2 <= image_width`, `0 <= y1 < y2 <= image_height` |
| `ball` | `{"state": "visible", "x", "y"}` · `{"state": "not_visible"}` · `{"state": "unknown"}` (x/y เฉพาะ `visible`) |
| `landmarks` | รายการ `{name, x, y}` (ชื่อจาก §4, ไม่ซ้ำ, อยู่ในภาพ) · `[]` = ดูแล้วไม่เห็น · `"unknown"` = บอกไม่ได้ |

**ต้องมีคีย์ `missed` เสมอ (`[]` ได้ แปลว่าดูแล้วไม่มีใครต้องเพิ่ม) · ต้องตอบทุก proposal ในใบงานครบหนึ่งครั้ง** (ถ้าไม่รู้ให้ตอบ `unknown` ห้ามข้าม) · ใน arm `scratch` `proposals` เป็น `[]` และทุกคนอยู่ใน `missed` · ฟิลด์เกินจากตารางถูกเมินได้

## 4. ชื่อจุดสนาม (รายการตายตัว 35 ชื่อ)
ตรงกับ `camera/pitch_model.py` (`landmarks()`); เทสต์ตรวจว่าตรงกัน · g1/g2 = ประตู, t1/t2 = เส้นข้าง · ใช้กติกากล้องข้างสนาม: g1 = ซ้ายของภาพ, g2 = ขวา, t1 = เส้นข้างไกล (บน), t2 = เส้นข้างใกล้ (ล่าง)

`corner_{g1,g2}_{t1,t2}` · `halfway_{t1,t2}` · `centre_spot` · `centre_circle_{t1,t2}` (วงกลมกลางตัดเส้นแบ่งแดน) · ต่อประตู g และเส้นข้าง t: `pen_{g}_{t}_goalline`, `pen_{g}_{t}_outer` (มุมกรอบเขตโทษ), `goalarea_{g}_{t}_goalline`, `goalarea_{g}_{t}_outer` (มุมกรอบประตู), `pen_arc_{g}_{t}`, `goalpost_{g}_{t}` · `penalty_spot_{g1,g2}`

## 5. กฎการตรวจ (`validate`)
เมื่อ **ข้อใดข้อหนึ่ง** ไม่ผ่าน = ปฏิเสธทั้งเฟรม (ไม่เดาแก้):
1. JSON ผิดรูปแบบ หรือไม่ใช่ object · `schema` ไม่ตรง
2. `packet_hash` ของคำตอบไม่ตรง `packet.json` · `packet.json` ถูกแก้หลังสร้าง (hash ไม่ตรงตัวเอง) · `frame` ไม่ตรง
3. `image_sha256` / `image_width` / `image_height` ที่ตอบกลับไม่ตรงกับใบงาน (ถ้าเข้าข่ายนี้ = "ไม่ได้ให้คะแนน")
4. `labeler`, `prompt_version` ว่าง · `labeled_at` ไม่ใช่ ISO-8601
5. ค่าที่ไม่อยู่ใน enum · ตัวเลขที่ไม่จำกัด (NaN/inf) · พิกัด/กล่องนอกภาพ หรือกล่องกลับด้าน/ติดลบ
6. ชื่อจุดสนามไม่อยู่ในรายการ หรือซ้ำ · บอล `visible` ไม่มีพิกัด
7. ไม่มีคีย์ `missed` · ไฟล์ภาพข้างใบงานหายหรือ sha256 ไม่ตรงกับที่ `packet.json` ระบุ (re-hash ทุกครั้งที่ validate) · proposal id ซ้ำ ไม่อยู่ในใบงาน หรือไม่ได้ตอบ · ขาด `confidence` ของกล่องที่เก็บไว้

## 6. การวัดผล (`evaluate`)
- **เฉลย:** `data\soccertrack-v2\mot\<clip>.txt` (`frame,id,x,y,w,h` 0-based, **ไม่มีกรรมการ ไม่มีบอล**) · จับคู่กล่องแบบ greedy ตาม IoU สูงสุด หนึ่งต่อหนึ่ง
- **รายงาน `pilot.json` + `pilot.md`** (`reports\T35a\`; arm `scratch` ใช้ชื่อ `pilot_scratch`): P / R / F1 / mean IoU ที่ **IoU >= 0.5 และ >= 0.75**, แยกตาม confidence (ทุกระดับ / high / low), ของ (ก) กล่อง CV ดิบ (ข) กล่องหลัง AI ตัดสิน (ทุกบทบาท และเฉพาะผู้เล่น/GK/ไม่ทราบ) · ตารางรายเฟรม · ภาพซ้อนเฟรมที่แย่สุด (เขียว = MOT, แดง = AI) ใน `<ชื่อรายงาน>_worst\` · จำนวน UNKNOWN / ข้าม (`skip_unusable`) / ไม่ผ่าน validate · ความเห็นตรงกันของ **กล่องสุดท้าย** (proposal ที่เก็บ/แก้ + `missed`, จับคู่ด้วย IoU ไม่ผูกเลข proposal จึงใช้ได้ทั้ง arm scratch): F1 ที่ IoU 0.5/0.75, mean IoU ของคู่ที่จับได้, kappa ของ role/team บนคู่ที่จับได้ · Cohen's kappa (verdict, role, team ตามเลข proposal, is_wide_shot, ball) และระยะจุดสนาม/บอลระหว่างผู้ติดสองตัวบนเฟรมที่ตอบทั้งคู่ · ต้นทุนภาพโดยประมาณต่อเฟรม
- **`compare`:** วางรายงานสอง arm เทียบข้างกัน (ตัวเลขรวมเทียบตรง ๆ ได้ต่อเมื่อชุดเฟรมเท่ากัน)
- verdict `unknown` ของ proposal ถูกตัดออกจากชุดกล่อง AI และนับแยก ไม่ถือว่าถูกหรือผิด

## 7. คำเตือนเรื่องการรายงานคุณภาพ (บังคับ)
1. ป้ายทุกอันที่ได้จากเครื่องมือนี้ติดโดย AI ต้องระบุทุกครั้งที่รายงาน (F-41/F-46)
2. **อัตราที่คนกด "ยอมรับ" ร่างของ AI ไม่ใช่ความแม่นยำ:** งานอื่นพบผู้ตรวจยอมรับ 99% แต่เมื่อวัดความเห็นตรงกันอิสระ IoU เฉลี่ยเพียง 0.66 (F1 81% ที่ IoU 0.5 แต่ 16% ที่ 0.75) · ห้ามรายงานอัตรายอมรับเป็นคุณภาพ · มีแต่การเทียบกับเฉลยของคนที่เป็นอิสระ (MOT หรือชุดที่คนติดเอง) เท่านั้นที่นับ · IoU 0.75 คือจุดที่คุณภาพของกล่องปรากฏ
3. ความเห็นตรงกันของ AI สองตัวไม่ได้แปลว่าถูก (อคติเดียวกันได้ เช่น F-43)
4. ตัวเลข P/R ไม่นับเฟรมที่ AI ข้าม (`skip_unusable`): ดูอัตรา skip ข้างตัวเลขเสมอ (ข้ามเฟรมยากมาก = ตัวเลขดูดีเกินจริง) · recall/F1 ของชุดย่อยตาม confidence เทียบกับเฉลยทั้งหมด จึงรายงานเป็น n/a
5. บอลและจุดสนามตรวจกับ MOT ไม่ได้ (MOT ไม่มี) จึงเป็นข้อมูลเชิงสำรวจจนกว่าจะมีเฉลยของคน

## 8. ส่งออกชุดข้อมูล (`export`, T35b)
`python -m sptb_cv ailabel export --packets-dir <โฟลเดอร์ใบงาน> [<โฟลเดอร์ที่ 2> ...] [--out-dir <absolute>] [--answer-name answer.json]` · ค่าเริ่มต้นของ `--out-dir` คือ `%SPTB_DATA_DIR%\labels\ai\export` · รวม `answer.json` ที่ **ผ่าน validate** จากหลายโฟลเดอร์เป็นชุดเดียว · ไม่ใส่ภาพ ไม่เข้า git

- **`labels.jsonl`** (ASCII, เรียงตาม clip, frame, proposal; หนึ่งบรรทัดต่อหนึ่งกล่อง): `clip`, `frame`, `split`, `arm` (`adjudicate` หรือ `scratch` จากใบงาน), `frame_width`, `frame_height`, `box` `{x1,y1,x2,y2}` (พิกเซลภาพเต็ม), `role`, `team`, `confidence`, `source`, `proposal_id` (null เมื่อเป็น `missed`), `cv_score` (null เมื่อเป็น `missed`), `labeler`, `prompt_version`, `packet_hash`
- **`source`:** `ok` = กล่อง CV ตามที่เสนอ · `adjust` = กล่องที่ AI แก้ · `missed` = กล่องที่ AI เพิ่ม · proposal ที่ verdict เป็น `wrong` หรือ `unknown` **ไม่ถูกส่งออก**
- **เฟรมที่ไม่ส่งออก:** ไม่มี `answer.json` (`unknown_missing_answer`) หรือไม่ผ่าน validate (`unknown_invalid`, เก็บข้อผิดพลาด 5 ข้อแรกไว้) = UNKNOWN นับใน manifest ห้ามตีความว่า "ไม่มีคนในเฟรม" · `skip_unusable` เป็นคำตอบที่ถูกต้องแต่ไม่มีกล่อง นับแยก
- **`split` ตามคลิป ไม่ใช่ตามเฟรม:** `eval` = 117093, 118578, 132877 (คลิปที่มีเฉลย MOT ของคนและใช้วัดตัวแทร็ก ห้ามเอาไปเทรน) · `train` = คลิปอื่นทั้งหมด
- **`labeler` / `prompt_version`:** คัดลอกจากคำตอบ ไม่เขียนทับ (ป้ายทุกอันเป็นของ AI ตาม F-41/F-46)
- **`manifest.json`** (`ailabel-export-v1`): `labels_sha256`, `packets_dirs`, `eval_clips`, `split_rule`, `unknown_policy`, `totals` (เฟรม, ส่งออก, skip, UNKNOWN, กล่อง, แยกตาม source/role), `splits`, `clips` (ต่อคลิป), `labelers`, `prompt_versions`, `frames` (สถานะรายเฟรม) · (clip, frame) เดียวกันอยู่ในสองโฟลเดอร์ = ข้อผิดพลาด (ไม่เดาว่าอันไหนชนะ)
- **ผู้ใช้ชุดนี้ต้องกรอง `role` / `team` = `unknown` เอง:** export ไม่ตัดแถวที่ AI ตอบ `unknown` ออก (กล่องยังถูกเก็บ แต่บทบาทหรือทีมไม่ทราบ) · ห้ามนับ `unknown` เป็นผู้เล่นหรือทีมใดทีมหนึ่ง · แถวจาก arm `scratch` เป็น `missed` ทั้งหมด ต้องแยกด้วยฟิลด์ `arm` (manifest มี `arms`)
- ข้อควรระวังเดิมใน §7 ใช้กับชุดนี้ทั้งหมด: ความเห็นตรงกันของ AI ไม่ใช่ความแม่นยำ
