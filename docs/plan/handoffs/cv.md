# Handoffs — lane cv (ใหม่สุดอยู่บนสุด)

# WIP — paused — T16b (ข้อมูลบอล + ค่าฐานการหาบอล) — Claude (sub-agent) 2026-12-02

**หยุดชั่วคราวตามคำสั่งบลู ยังไม่เสร็จ ยังไม่พร้อมให้ตรวจ**

## พบอะไรในไฟล์ GSR (`117093_1st.json`, 2,712,752,520 bytes, อ่านแบบ streaming รอบเดียว ~41 วินาที)
- **ไม่มีป้ายบอลเลย:** หมวด `ball` (id 4), `referee` (3), `camera` (6), `other` (7) ถูกประกาศไว้ใน `categories` แต่มี annotation 0 รายการ ส่วนที่มีจริง: `pitch` 67,625 / `player` 1,352,459 / `goalkeeper` 135,250 (รวม 1,555,334)
- ผู้เล่น/ผู้รักษาประตู: กรอบภาพ `bbox_image` (x, y, x_center, y_center, w, h เป็นพิกเซลของภาพ 4096x1080) และพิกัดสนามเป็นเมตร `bbox_pitch` / `bbox_pitch_raw` พร้อม `track_id`, `attributes` (role, jersey, team, player_id)
- `pitch`: เส้นสนาม 26 เส้น เป็นจุด (x, y) ที่ normalise 0..1 ต่อเฟรม (น่าจะใช้กับ T16 ได้)
- เฟรม: `images` 67,625 รายการ = `seq_length` = จำนวนเฟรมวิดีโอครึ่งแรก, `file_name` 000001.jpg..067625.jpg ต่อเนื่อง **เริ่มที่ 1** (เฟรมวิดีโอ 0-based = เลขไฟล์ - 1, ตามสมมติฐานที่ยัง**ไม่ได้ตรวจกับภาพ**), `clip_start` 0, `frame_rate` 25, ทุกภาพ `is_labeled=true`
- ผลสรุป: คำตอบข้อ 1 ของแคปซูล = **GSR ไฟล์นี้ไม่มีข้อมูลบอล** → ต้องทำตามแคปซูลข้อ 2 (เครื่องมือติดป้าย; **ห้ามเดา/ติดเอง** ให้บลูหรือ Claude ติด) ยังไม่ได้เช็กว่า GSR ไฟล์อื่น (ครึ่งหลัง/แมตช์อื่น) มีบอลไหม (ต้องโหลดเพิ่ม ต้องได้รับอนุญาต)

## ทำแล้ว
- `cv/src/sptb_cv/ball/gsr.py` (ตัวอ่าน JSON array แบบ streaming ไม่ใช้ ijson), `ball/metrics.py` (recall@d, FP/เฟรม)
- `cv/tests/test_ball_gsr_and_metrics.py`: 13 เทสต์ผ่านบน venv DirectML ของ T03 (Red ก่อนแล้วจึงเขียนโค้ด; ทดสอบ chunk 1 ไบต์ถึง 1 MiB และกรณีคำนวณ recall ด้วยมือ)
- `cv/benchmarks/T16b/summarize_gsr.py` (สรุปโครงสร้าง) รันแล้ว เก็บผลไว้นอก git ที่ `C:\SPTRACKBALL\data\cache\T16bO093_1st_{summary.json,boxes.npz}`

## ยังไม่ได้ทำ (NOT RUN)
- ตรวจแนวเฟรมโดยวาดกรอบ GSR บนเฟรมวิดีโอ + PNG ลง `C:\SPTRACKBALL\dataeports\T16b\`
- เครื่องมือติดป้ายบอล `cv/tools/label_ball.py` (**ข้อควรรู้:** venv ใช้ opencv-python-headless ที่ไม่มี `cv2.imshow` → ให้ทำ UI ด้วย tkinter (stdlib, มี 8.6 ในตัว) + cv2 เข้ารหัส PNG ไม่ต้องเพิ่ม dependency; ตัวเก็บ CSV `frame,x,y,visible` แยกเป็นลอจิกที่เทสต์ได้)
- ค่าฐาน 5 โมเดล x 2 วิธีป้อนภาพ: recall@10/20 px, FP/เฟรม (**ต้องมีป้ายบอลก่อน**), fps (วัดได้โดยไม่ต้องมีป้าย) — ตัวตรวจบอลจะใช้ `decode_rfdetr`/`decode_yolox` เดิมโดยส่ง class id 37 (RF-DETR) / 32 (YOLOX) และ `num_select` = จำนวนทั้งหมด เพื่อไม่ให้บอลหลุดจาก top-K
- `cv/benchmarks/T16b/report.md`, แถวใน `docs/licenses.md` (ถ้าจำเป็น; แถว SoccerTrack v2 CC BY 4.0 มีอยู่แล้ว), คำแนะนำ T17

## ขั้นถัดไปที่แน่นอน
1. ให้บลูตัดสิน: ยืนยันว่า GSR ไม่มีบอล → ให้ติดป้ายเอง (ตามข้อ 2 ~1,000 เฟรมใน 117093 ฯลฯ) หรืออนุญาตโหลด GSR ไฟล์อื่นเพื่อตรวจว่ามีบอลไหม
2. เขียน `label_ball.py` (tkinter) + เทสต์ตัวเก็บ CSV, สุ่มเฟรม 1,000 เฟรมด้วย seed คงที่
3. วัด fps ทั้ง 10 แบบได้ทันที (DirectML device_id=1 = RTX 4050) แล้วเขียน report/handoff ฉบับเต็ม

# Handoff — 2026-12-02 — T03 — Carbon (high) ทำส่วนใหญ่ แล้ว Claude Opus 5.5 ปิดงานตามที่บลูสั่ง

## ทำแล้ว
- **Anti-Gravity (Carbon):**
  - แคชผลตรวจจับครบ 30 ไฟล์ (โมเดล 5 × วิธีป้อนภาพ 2 × คลิป 3) ไว้ที่ `%SPTB_DATA_DIR%\cache\T03`
  - ตรวจ offset ของเฟรม: ได้ 0 ทั้ง 3 คลิป
  - จูนค่าตัวแทร็กบนคลิป 117093 เท่านั้น
  - ประเมิน 120 แถวลง `results.csv`
  - วัดความเร็วบน CUDA / DML (RTX 4050) / DML (680M) / CPU
  - เขียน `report.md`
- **Claude (ปิดงาน):**
  - รันเทสต์ซ้ำทั้งสอง venv
  - รันตัวแทร็กซ้ำจากแคชเองเพื่อยืนยันว่าได้ผลเดิมทุกหลัก
  - รันความเร็ว CPU แบบแบ่งช่องที่ยังขาด 3 ตัว
  - แก้คำสั่งรันซ้ำใน `report.md` ที่ผิด: `license_report.py` ไม่มีอาร์กิวเมนต์ `--venv` และ `speed_cpu.json` เป็นไฟล์ที่รวมมือ
  - อธิบายข้อความเตือน `tabulate` ของ TrackEval ใน `report.md`
  - เขียน handoff นี้
  - commit แล้ว rebase ลง `main` ตามแคปซูล เพราะ T02 merge ไปแล้ว

## ผลหลัก (ชุดวัด 118578 / 132877 เฉพาะในสนาม)
- **ต้องตัดภาพเป็นแผ่น 1×8 เสมอ** ถ้าย่อทั้งภาพ: RF-DETR ได้ AP50 แค่ 0.41–0.71 และ YOLOX ได้ต่ำกว่า 0.10
- **ตรวจจับ (AP50):**
  - ดีสุดคือ RF-DETR M แบบแบ่งช่อง ได้ 0.888 / 0.950
  - YOLOX-M ได้ 0.875 / 0.937
- **แทร็ก (HOTA):**
  - 118578 ดีสุดคือ YOLOX-M + ByteTrack ได้ 0.354
  - 132877 ดีสุดคือ RF-DETR S + BoT-SORT ได้ 0.453
- **AssA ต่ำ (0.13–0.27): แทร็ก ID ยังอ่อน** ต้องเพิ่มการแทร็กบนพิกัดสนามและ ReID (สีเสื้อ) ใน T07/T15
- **Recall ≥ 0.90 ที่ threshold ใช้งานจริง:** มีแค่ YOLOX-S + BoT-SORT ที่ 132877 (0.939) ที่ 118578 ได้ 0.882 ยังไม่ถึง ต้องเทรนเพิ่มตามข้อเสนอใน report §7 แต่ T03 ห้ามเทรน
- **ความเร็ว:** เร็วสุดคือ DirectML บน RTX 4050 ใช้ YOLOX-S แบบแบ่งช่อง ได้ 8.8 fps (คลิป 4 นาทีใช้ราว 11 นาที) ส่วน 680M ได้ 1.5 fps

## ไฟล์ที่เปลี่ยน
- `cv/src/sptb_cv/detect/{__init__,cache,onnx_detector,tiling,yolox_export}.py`
- `cv/src/sptb_cv/eval/{__init__,detection,mot_io,pitch,tracking}.py`
- `cv/src/sptb_cv/track/{__init__,runners}.py`
- `cv/tests/test_eval.py`, `cv/tests/test_detect_and_track.py`
- `cv/benchmarks/T03/`:
  - สคริปต์: `cache_detections.py`, `eval_benchmark.py`, `tune_tracker.py`, `speed_benchmark.py`
  - ผลลัพธ์: `pitch_masks.json`, `tuning_*.json`, `tuned_config_117093.json`, `results.csv`, `speed_*.json`
  - รายงาน: `report.md`
- `cv/pyproject.toml`, `cv/requirements-runtime.lock`, `cv/requirements-cuda.lock` (เพิ่ม trackeval 1.3.0, pycocotools 2.0.11)
- `models/registry.json` (ใส่ `onnx_sha256_local` ครบ 5 โมเดล)
- `docs/licenses.md` (เพิ่ม 3 แถว), `docs/plan/handoffs/cv.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `cv\.venv\Scripts\python -m pytest cv\tests -q` | เครื่องบลู | PASS 23 passed (Claude รัน) |
| `cv\.venv-cuda\Scripts\python -m pytest cv\tests -q` | เครื่องบลู | PASS 23 passed (Claude รัน) |
| รัน `eval_benchmark.py` ซ้ำจากแคช (118578 + 132877 × rf-detr-s/yolox-m tiled × 2 tracker × 2 scope) แล้วเทียบกับ `results.csv` เดิม | เครื่องบลู | PASS 16/16 แถวตรงทุกหลัก (AP50, P, R, HOTA, DetA, AssA, IDF1, IDsw, MOTA) (Claude รัน) |
| `eval_benchmark.py` เต็ม 120 แถว พร้อม `repeat_exact` | เครื่องบลู | PASS 120/120 `repeat_exact=True` (Anti-Gravity รัน ตามไฟล์ `results.csv`) |
| `speed_benchmark.py` cuda / dml_dev1 / dml_dev0 / cpu | เครื่องบลู | PASS ดูตารางใน report §5 |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 เทสต์ eval (GT=ผลทำนาย → AP=1, HOTA=1 / ไม่มีผลทำนาย → recall=0 / กรณีมือ 3 เฟรม 2 วัตถุ) | ทำแล้ว | `cv/tests/test_eval.py` บรรทัด 68, 81, 94, 126, 143, 160 · ผ่านทั้งสอง venv |
| 2 รายงาน offset ของเฟรมทุกคลิป | ทำแล้ว | report §2: offset 0 ดีสุดทั้ง 117093, 118578, 132877 |
| 3 report มีตัวเลขครบ หรือ NOT RUN พร้อมเหตุผล | ทำแล้ว | report §4 (120 แถว) และ §5 (40 แถวความเร็ว) |
| 4 แทร็กซ้ำจากแคชได้ HOTA/IDF1 เท่าเดิมทุกหลัก | ทำแล้ว | `repeat_exact=True` 120/120 และ Claude รันซ้ำแยกได้ตรง 16/16 แถว |
| 5 ทุกโมเดลและแพ็กเกจอยู่ใน `docs/licenses.md` พร้อมไลเซนส์น้ำหนัก | ทำแล้ว | RF-DETR และ YOLOX weights (Apache-2.0) อยู่ตั้งแต่ T02, เพิ่ม trackeval (MIT), pycocotools (BSD-2), YOLOX exporter (Apache-2.0) |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- trackeval 1.3.0 (MIT), pycocotools 2.0.11 (BSD-2-Clause): ใช้วัดผลเท่านั้น ไม่ต้องแจกจ่าย

## คำถามถึง Claude/บลู
- Claude ต้องตั้งเป้าหมายใน MASTER §7 จากตัวเลขชุดนี้ (HOTA, recall)
- ควรเพิ่ม `*.egg-info/` ใน `.gitignore` เพราะการติดตั้งแบบ editable สร้าง `cv/src/sptb_cv.egg-info/` ขึ้นมาใหม่ทุกครั้ง (ไม่ได้ commit)

## งานถัดไปที่ทำได้
1. T07/T15 ตัวแทร็กบนพิกัดสนาม + ReID สีเสื้อ (AssA ต่ำคือจุดอ่อนหลัก)
2. งานเทรนเพิ่มบนชุด Training ของ SoccerTrack (YOLOX-M หรือ RF-DETR S, คลาสเดียว player, กรรมการเป็น negative) ใช้ RTX 4050 ราว 4–8 ชั่วโมงต่อโมเดล (ค่าประมาณ ยังไม่ได้รัน)

# Handoff — 2026-11-27 — T02 (fix wave 1) — Gemini 4 Neon (High)

## ทำแล้ว
- **(Red-first) แก้ regex ใน `cv/scripts/license_report.py`:**
  - เพิ่มเทสต์ `@pytest.mark.parametrize` ใน `cv/tests/test_env_and_models.py` (`test_rejects_gpl_and_agpl_variants` สำหรับ `"GPLv3"`, `"GPLv2+"`, `"GNU General Public License v3 (GPLv3)"`, `"GNU General Public License"`, `"AGPLv3"`, `"GNU Affero General Public License v3"` และ `test_allows_lgpl_and_permissive_variants` สำหรับ `"LGPL-3.0-or-later"`, `"GNU Lesser General Public License v2 or later (LGPLv2+)"`, `"LGPLv3"`, `"MIT"`, `"Apache-2.0"`, `"BSD-3-Clause"`) พร้อมเทสต์ `av` warning และ `doctor` provider fallback
  - รัน Red-first เห็นล้มจริง `9 failed, 16 passed in 15.02s` (ล้มครบทั้ง 6 เคส GPL/AGPL, เคส `av` warning และเคส `provider_fallback` ทั้ง 2 เคส)
  - ปรับ `_FORBIDDEN_PATTERNS` ให้จับ `AGPL*` / `Affero General Public License` และ `GPL*` / `General Public License` (ยกเว้น `LGPL` / `Lesser General Public License` / `Library General Public License`) จนเทสต์ผ่านทั้งหมด
- **เปลี่ยนสถานะ `av` จาก `ALLOWLIST` เป็น `WARNING` ใน `cv/scripts/license_report.py`:**
  - ย้าย `"av"` ออกจาก `DEFAULT_ALLOWLIST` ไปอยู่ `DEFAULT_WARNINGS` เพื่อพิมพ์ `WARNING: av==19.0.2: PyAV (pulled by supervision) bundles GPL libx264/libx265 DLLs — ห้ามแจกจ่าย ต้องแก้ก่อน v1.0 (strip/rebuild or replace before commercial distribution).` แทนการผ่านเงียบ ๆ โดยยังคืน exit code `0`
- **ตรวจจับ silent provider fallback ใน `cv/src/sptb_cv/runtime.py` และ `__main__.py`:**
  - เพิ่ม `has_provider_fallback()` เทียบ `session.get_providers()[0]` กับ `selected_provider` ทั้งใน `create_inference_session()` (แจ้ง `RuntimeWarning`) และ `doctor()` (เพิ่มฟิลด์ `"provider_fallback": true|false`)
  - ให้ `python -m sptb_cv doctor` คืน exit code `1` เมื่อ `"provider_fallback"` เป็น `true` หรือ `inference_ok` เป็น `false`

## ไฟล์ที่เปลี่ยน
- `cv/scripts/license_report.py`
- `cv/src/sptb_cv/runtime.py`
- `cv/src/sptb_cv/__main__.py`
- `cv/tests/test_env_and_models.py`
- `docs/plan/handoffs/cv.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `cv\.venv\Scripts\python.exe -m pytest cv\tests -q` | Win11 (worktree `t02`) | **FAIL ตามคาดหมาย (Red)** — `9 failed, 16 passed in 15.02s` |
| `cv\.venv\Scripts\python.exe -m pytest cv\tests -q` (หลังแก้) | Win11 (worktree `t02`) | **PASS** — `25 passed in 5.89s` (exit `0`) |
| `cv\.venv-cuda\Scripts\python.exe -m pytest cv\tests -q` (หลังแก้) | Win11 (worktree `t02`) | **PASS** — `25 passed in 31.44s` (exit `0`) |
| `cv\.venv\Scripts\python.exe cv\scripts\license_report.py` | Win11 (worktree `t02`) | **PASS** — `60 packages scanned, 0 violations`, exit `0`, พิมพ์ `WARNING: av==19.0.2: ... ห้ามแจกจ่าย ต้องแก้ก่อน v1.0 ...` |
| `cv\.venv-cuda\Scripts\python.exe cv\scripts\license_report.py` | Win11 (worktree `t02`) | **PASS** — `91 packages scanned, 0 violations`, exit `0`, พิมพ์ `WARNING: av==19.0.2: ... ห้ามแจกจ่าย ต้องแก้ก่อน v1.0 ...` |
| `cv\.venv\Scripts\python.exe -m sptb_cv doctor` | Win11 (worktree `t02`) | **PASS** — `selected_provider: DmlExecutionProvider`, `provider_fallback: false`, `inference_ok: true`, exit `0` |
| `cv\.venv-cuda\Scripts\python.exe -m sptb_cv doctor` | Win11 (worktree `t02`) | **PASS** — `selected_provider: CUDAExecutionProvider`, `provider_fallback: false`, `inference_ok: true`, exit `0` |

## งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ fix wave 1 และ merge `task/t02-cv-env` เข้า `main`

---

# Handoff — 2026-11-27 — T02 — Neon (medium)

## ทำแล้ว
- สร้างแพ็กเกจ Python `sptb-cv` ใน `cv/` (`pyproject.toml` Python `>=3.12,<3.13`, `src` layout, extras `[runtime]`, `[cuda]`, `[dev]`)
- สร้างโมดูลหลัก:
  - `cv/src/sptb_cv/paths.py`: แปลง path แบบ absolute จาก `SPTB_DATA_DIR` / `SPTB_MODELS_DIR` (ค่าเริ่มต้น `C:\SPTRACKBALL\data` และ `C:\SPTRACKBALL\models`)
  - `cv/src/sptb_cv/models.py`: `ensure_source()` ดาวน์โหลดน้ำหนักต้นฉบับไปที่ `SPTB_MODELS_DIR\sources\` พร้อมตรวจ `source_sha256` (ถ้าไม่ตรงจะลบไฟล์และ raise `HashMismatchError`); `load_onnx()` ตรวจ `onnx_sha256_local` (ถ้ามีค่า) แล้วคืน `onnxruntime.InferenceSession`
  - `cv/src/sptb_cv/runtime.py` และ `__main__.py`: เลือก provider ตามลำดับ `CUDAExecutionProvider` -> `DmlExecutionProvider` -> `CPUExecutionProvider` (override ด้วย `--device cuda|dml|cpu`), ลงทะเบียน `torch/lib` และ `nvidia/*/bin` ผ่าน `os.add_dll_directory` ก่อน import `onnxruntime`, และคำสั่ง `python -m sptb_cv doctor` สร้างโมเดล ONNX จิ๋วใน memory รัน inference จริงแล้วรายงาน JSON
- สร้างสคริปต์และ lockfile:
  - `cv/scripts/setup.ps1` (ASCII ล้วน): รองรับ `-Profile runtime|cuda`, สร้าง `.venv` / `.venv-cuda` ด้วย `py -3.12`, ติดตั้งจาก lockfile แบบ `--no-deps` เพื่อป้องกัน `trackers==2.7.0` ดึง `opencv-python` (non-headless) หรือ `rfdetr` ดึง `onnxruntime` ปกติ, และตรวจหลังติดตั้งว่ามี `onnxruntime-directml` (`.venv`) หรือ `onnxruntime-gpu` (`.venv-cuda`) เพียงตัวเดียว และไม่มี `ultralytics`
  - `cv/requirements-runtime.lock` (58 packages) และ `cv/requirements-cuda.lock` (89 packages พร้อม `--extra-index-url https://download.pytorch.org/whl/cu126`, `torch==2.9.1+cu126`, `torchvision==0.24.1+cu126`, `onnxruntime-gpu==1.24.4`)
  - `cv/scripts/license_report.py`: สแกนไลเซนส์ทุกแพ็กเกจใน venv, ล้มด้วย exit code 1 เมื่อเจอ AGPL/GPL (ยกเว้น LGPL), CC-BY-NC, non-commercial, `ultralytics`, หรือ `UNKNOWN`, พร้อม allowlist ที่มีเหตุผลชัดเจน (`numpy`, `scipy`, `opencv-python-headless`, `av`)
- สร้างทะเบียนโมเดล `models/registry.json` สำหรับ `rf-detr-n`, `rf-detr-s`, `rf-detr-m`, `yolox-s`, `yolox-m` (Apache-2.0 เท่านั้น) พร้อม `source_sha256` ที่สตรีมคำนวณจริงจาก URL ต้นทาง (และตรวจ MD5 ตรงกับ `rfdetr.assets.model_weights`)
- เขียนเทสต์แบบ Red-first ใน `cv/tests/test_env_and_models.py` (เห็น Red ล้ม 9/9 ก่อนเขียนโค้ด แล้วแก้จน Green 10/10 ทั้ง 2 venv)
- เพิ่มแถวบัญชีไลเซนส์ท้ายตาราง `docs/licenses.md` (ไม่แก้แถวเดิม)

## ไฟล์ที่เปลี่ยน
- `cv/pyproject.toml`
- `cv/requirements-runtime.lock`
- `cv/requirements-cuda.lock`
- `cv/scripts/setup.ps1`
- `cv/scripts/license_report.py`
- `cv/src/sptb_cv/__init__.py`
- `cv/src/sptb_cv/__main__.py`
- `cv/src/sptb_cv/models.py`
- `cv/src/sptb_cv/paths.py`
- `cv/src/sptb_cv/runtime.py`
- `cv/tests/test_env_and_models.py`
- `models/registry.json`
- `docs/licenses.md` (เพิ่มแถวท้ายตารางเท่านั้น)
- `docs/plan/handoffs/cv.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `cv\.venv\Scripts\python -m pytest cv\tests -q` (ก่อนเขียน logic) | Windows 11 / RTX 4050 + Radeon 680M | FAIL as expected (9 failed in 1.80s) |
| Clean rebuild: ลบ `cv\.venv` และ `cv\.venv-cuda` แล้วรัน `powershell -NoProfile -File cv\scripts\setup.ps1 -Profile runtime` และ `-Profile cuda` | Windows 11 / Python 3.12.10 | PASS (`Verified 59 packages; sole ORT=onnxruntime-directml==1.24.4`, `Verified 91 packages; sole ORT=onnxruntime-gpu==1.24.4`) |
| `cv\.venv\Scripts\python -m pytest cv\tests -q` | Windows 11 | PASS (10 passed in 5.26s) |
| `cv\.venv-cuda\Scripts\python -m pytest cv\tests -q` | Windows 11 | PASS (10 passed in 8.92s) |
| `cv\.venv\Scripts\python -m sptb_cv doctor` | Windows 11 | PASS (`selected_provider: DmlExecutionProvider`, `inference_ok: true`) |
| `cv\.venv-cuda\Scripts\python -m sptb_cv doctor` | Windows 11 | PASS (`selected_provider: CUDAExecutionProvider`, `torch_cuda_available: true`, `inference_ok: true`) |
| `cv\.venv\Scripts\python cv\scripts\license_report.py` | Windows 11 | PASS (60 packages scanned, 0 violations) |
| `cv\.venv-cuda\Scripts\python cv\scripts\license_report.py` | Windows 11 | PASS (91 packages scanned, 0 violations) |
| `pipdeptree` ทั้งสอง venv | Windows 11 | PASS (ไม่พบ `ultralytics`) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1. ลบ venv ทั้งสองแล้วรัน `setup.ps1 -Profile runtime` และ `-Profile cuda` สำเร็จ | ทำแล้ว (PASS) | `setup.ps1` จบด้วย exit 0 ทั้งสองโปรไฟล์หลังลบ `cv\.venv` และ `cv\.venv-cuda` |
| 2. `cv\.venv\Scripts\python -m pytest cv\tests -q` ผ่าน | ทำแล้ว (PASS) | `10 passed in 5.26s` (และ `10 passed in 8.92s` ใน `.venv-cuda`) |
| 3. `doctor` แสดง `DmlExecutionProvider` (`.venv`) และ `CUDAExecutionProvider` (`.venv-cuda`) | ทำแล้ว (PASS) | แนบ JSON ด้านล่างทั้งสองตัว (`inference_ok: true` ทั้งคู่) |
| 4. `license_report.py` ผ่านทั้งสอง venv และทุกแพ็กเกจหลักอยู่ใน `docs/licenses.md` | ทำแล้ว (PASS) | `60 packages` (`.venv`) และ `91 packages` (`.venv-cuda`) 0 violations; เพิ่มแถวใน `docs/licenses.md` |
| 5. `pipdeptree` ยืนยันว่าไม่มี `ultralytics` | ทำแล้ว (PASS) | `Select-String -Pattern "ultralytics"` ว่างทั้งสอง venv (แนบสรุป `pipdeptree` ด้านล่าง) |

### หลักฐาน JSON จาก `doctor`

#### `cv\.venv\Scripts\python -m sptb_cv doctor`
```json
{
  "python_version": "3.12.10",
  "venv_prefix": "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv",
  "cuda_dll_dirs_added": [],
  "available_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_provider": "DmlExecutionProvider",
  "active_session_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "inference_ok": true,
  "inference_error": null,
  "torch_version": null,
  "torch_cuda_available": null,
  "gpu_names": [
    "AMD Radeon(TM) 680M",
    "NVIDIA GeForce RTX 4050 Laptop GPU"
  ],
  "sptb_data_dir": "C:\\SPTRACKBALL\\data",
  "sptb_models_dir": "C:\\SPTRACKBALL\\models"
}
```
*(ช่อง `"packages"` มี 60 แพ็กเกจ ตรงกับ `cv/requirements-runtime.lock` + `sptb-cv==0.1.0`)*

#### `cv\.venv-cuda\Scripts\python -m sptb_cv doctor`
```json
{
  "python_version": "3.12.10",
  "venv_prefix": "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv-cuda",
  "cuda_dll_dirs_added": [
    "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv-cuda\\Lib\\site-packages\\torch\\lib"
  ],
  "available_providers": [
    "TensorrtExecutionProvider",
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_providers": [
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_provider": "CUDAExecutionProvider",
  "active_session_providers": [
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "inference_ok": true,
  "inference_error": null,
  "torch_version": "2.9.1+cu126",
  "torch_cuda_available": true,
  "gpu_names": [
    "AMD Radeon(TM) 680M",
    "NVIDIA GeForce RTX 4050 Laptop GPU"
  ],
  "sptb_data_dir": "C:\\SPTRACKBALL\\data",
  "sptb_models_dir": "C:\\SPTRACKBALL\\models"
}
```
*(ช่อง `"packages"` มี 91 แพ็กเกจ ตรงกับ `cv/requirements-cuda.lock` + `sptb-cv==0.1.0`)*

### หลักฐาน `pipdeptree` (ตรวจสอบ `ultralytics` และโครง dependency หลัก)
- ค้นหาคำว่า `ultralytics` ในผล `pipdeptree` ของทั้ง `cv\.venv` และ `cv\.venv-cuda`: **ไม่พบ** (0 matches)
- ข้อสังเกตจาก `pipdeptree`: `trackers==2.7.0` ประกาศ dependency `opencv-python>=4.8.0` แต่โปรเจกต์เลือกติดตั้ง `opencv-python-headless==5.1.0.95` เพียงตัวเดียวผ่าน lockfile (`--no-deps`) เพื่อหลีกเลี่ยง `opencv-python` ตัวเต็มและรักษาสิทธิ์ใช้งานโมดูล `cv2`
- ใน `.venv`: `onnxruntime-directml==1.24.4` (ไม่พบ `onnxruntime` หรือ `onnxruntime-gpu`)
- ใน `.venv-cuda`: `onnxruntime-gpu==1.24.4`, `torch==2.9.1+cu126`, `torchvision==0.24.1+cu126`, `rfdetr==1.12.1`, `onnx==1.23.2`, `onnxscript==0.7.2` (ไม่พบ `onnxruntime` หรือ `onnxruntime-directml`)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- runtime (`cv\.venv`): `numpy==2.5.5`, `opencv-python-headless==5.1.0.95` (LGPL FFmpeg bundled), `onnxruntime-directml==1.24.4` (+ Microsoft `DirectML.dll`), `pyarrow==26.0.1`, `scipy==1.18.1`, `scikit-learn==1.9.1`, `supervision==0.32.3` (ดึง `av==19.0.2`), `trackers==2.7.0`
- cuda (`cv\.venv-cuda`, ใช้ในเครื่องเท่านั้น): เพิ่ม `onnxruntime-gpu==1.24.4`, `torch==2.9.1+cu126` (รวม CUDA/cuDNN DLLs ใน `torch/lib`), `torchvision==0.24.1+cu126`, `rfdetr==1.12.1`, `onnx==1.23.2`, `onnxscript==0.7.2`
- dev: `pytest==9.2.0`, `pipdeptree==4.2.16`
- บันทึกครบใน `docs/licenses.md` แล้ว

## ข้อสังเกต/คำถามถึง Claude/บลู
- **ข้อสังเกตเรื่อง `av` (`PyAV 19.0.2`) ที่ถูกดึงโดย `supervision==0.32.3`:** โค้ด Python ของ `av` เป็น `BSD-3-Clause` และ `avcodec_license()` รายงาน `LGPL version 3 or later` แต่ในโฟลเดอร์ `site-packages\av.libs\` ของ wheel บน PyPI มีไฟล์ `libx264-165-*.dll` และ `libx265-*.dll` ติดมาด้วย (จากการคอมไพล์ `--enable-libx264 --enable-libx265`) โดยโปรเจกต์ `sptb-cv` ไม่ได้ใช้ `av` เข้ารหัสวิดีโอ — ก่อนปล่อย/แจกจ่ายเชิงพาณิชย์ควรลบ DLL ทั้งสองหรือเปลี่ยนวิธีบิลด์ `av` เพื่อไม่ให้มีปัญหาลิขสิทธิ์ x264/x265 (ได้ใส่หมายเหตุใน allowlist ของ `license_report.py` และ `docs/licenses.md` แล้ว)

## งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ T02 และเริ่มงาน **T03** (วัดฐาน CV บน SoccerTrack v2 โดยแตกจาก `task/t02-cv-env` หรือ `main` หลัง merge)
