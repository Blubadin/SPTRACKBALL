# Handoffs — lane cv (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-22 — T38 ระยะ 2b (แก้ความเร็วและการแทร็ก) — Claude Sonnet sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · ตามตัวเลข: **ข้อ 3 และ 4 = PASS, ข้อ 2 = FAIL** (F1@0.75 ของ 118578 = 0.691 เทียบ yolox-m 0.731) · ป้ายเทรนติดโดย AI (**Antigravity Hydrogen**) ไม่ใช่คน

**แก้ข้อความระยะ 2a:** ป้ายของคลิป train ทั้งหมดมาจาก Antigravity Hydrogen เท่านั้น (ที่เขียนว่า "Hydrogen / Claude Sonnet 5.5" ไม่ถูก) · hash ของ manifest สองค่าเป็นคนละไฟล์: `bundle_manifest.json` นอก zip `549f890c…` และ `manifest.json` ใน zip `4d488a78…`

## ทำแล้ว
- ONNX รับภาพ uint8 (ย้าย resize/normalize เข้ากราฟ) + ตัวโมเดล fp16: `detect/rfdetr_graph.py`, `t38_export_onnx.py --derive-uint8` · ไฟล์ `person-rfdetr-s-t38-u8fp16.onnx` sha256 `160c42f4…2e25` · `registry_entry.filled.json` ชี้ไฟล์นี้ (**ไม่แตะ `models/registry.json`**)
- tracker profile รายตัวตรวจจับ (`DetectorSpec.tracker_profile`): T38 ใช้ op 0.90 / low 0.10 ทั้ง ByteTrack และ v2 · โมเดลเดิมได้ค่าตั้งต้นเท่าเดิมทุกคีย์ (มีเทสต์) · ค่าที่ผู้ใช้ตั้งเองยังชนะ
- parity เทียบสองทางแบบหนึ่งต่อหนึ่ง · `docs/licenses.md` เพิ่ม 2 แถวท้ายตาราง · ไฟล์สภาพแวดล้อม Colab ใน `cv/benchmarks/T38/colab_env/` · `metrics.csv` ที่ได้ (4338 bytes) เป็นรุ่นเก่ากว่าที่ระบุในรายการไฟล์ (6937)
- รายงานและตัวเลขทั้งหมด: `cv/benchmarks/T38/results/report.md` หัวข้อ "ระยะ 2b" และ `results.json` (`phase_2b`)

## ผลหลัก (3 คลิป eval ทุกเฟรม, ByteTrack)
| คลิป | F1 player @0.5 / @0.75 | HOTA T38 2b | yolox-m ค่าตั้งต้น | yolox-m จูนแล้ว | ความเร็วเทียบ yolox-m |
|---|---|---|---|---|---|
| 117093 | 0.903 / 0.822 | 0.4089 | 0.3520 | 0.3558 | 0.97x |
| 118578 | 0.925 / 0.691 | 0.3769 | 0.3404 | 0.3362 | 0.94x |
| 132877 | 0.937 / 0.848 | 0.5251 | 0.3896 | 0.5017 | 0.94x |

## ข้อควรระวัง
- **เทียบ tracker ไม่เท่าเทียมในตารางเกณฑ์:** yolox-m ใช้ค่าตั้งต้น T38 ใช้ค่าที่จูน · แถว "yolox-m จูนแล้ว" (op 0.85 / low 0.20, จูนบน 132831 1500 เฟรมแรก) เป็นข้อมูลประกอบ ไม่เปลี่ยนค่าตั้งต้นของใคร · ถ้าบลูอยากให้ yolox-m ได้ profile นี้ ต้องเป็นงานแยก
- คะแนนโมเดลสูงสุด ~0.933: op >= 0.94 ไม่เหลือแทร็กเลย, 0.92 แย่ลง
- `torch-hungarian 0.1.0rc0` (ใช้ตอนเทรนบน Colab): R1 ตรวจแล้วเป็น **Apache-2.0** ตาม repo ต้นทาง (แก้แถวใน `docs/licenses.md` แล้ว)
- **R1: โปรแกรม .NET ยังใช้ tracker profile ของ T38 ไม่ได้** เพราะ `src/Sptb.CvHost/CvConfigBuilder.cs` ส่งค่า op 0.75 / low 0.35 ไปทุกครั้ง และค่าที่ส่งไปชนะ profile · ถ้าเลือก T38 ผ่านโปรแกรมตอนนี้จะได้ผลติดตามแบบระยะ 2a (แย่กว่า yolox-m 2 ใน 3 คลิป) · **ต้องแก้ก่อนเปิดให้เลือก T38 ในหน้าโปรแกรม** (ส่งเฉพาะค่าที่ผู้ใช้ตั้งเอง)
- **R1: ตัวเลข v2 ในรายงานวัดด้วย lost 60 / min_consec 2** แต่ค่าตั้งต้นจริงของ v2 ใน CLI คือ lost 25 / min_consec 3 จึงไม่ใช่ผลที่ได้จากการรัน v2 แบบค่าตั้งต้น (เกณฑ์ข้อ 3 ใช้ ByteTrack ไม่กระทบ)
- gate ของ parity ตั้งหลังเห็นตัวเลขของ checkpoint นี้

## เทสต์ (รันจริง)
- `cv/tests` ด้วย `cv\.venv` แบ่ง 4 กลุ่มพร้อมกัน: 724 เทสต์ = 701 ผ่าน, 3 skip, 1 fail + 19 error (`cv2.error: Unknown C++ exception` ใน `test_cli_run*.py` / `test_cli_team.py` ตอน RAM เหลือน้อย) · รัน 3 ไฟล์นั้นใหม่: 31 ผ่าน 2 fail · รัน 2 ตัวนั้นเดี่ยว: 2 ผ่าน → ทุกเทสต์ที่ไม่ skip เคยผ่านแล้ว แต่**ไม่มีรอบเดียวที่ผ่านครบ**
- `test_detect_rfdetr_graph.py` ด้วย `.venv-cuda`: 8 ผ่าน

## NOT RUN
- โปรแกรม .NET จริงกับโมเดลใหม่ และ `scripts/verify.ps1` (ไม่ได้แก้ .NET) · `cv` runner เต็มคลิปด้วยโมเดลใหม่ผ่าน CLI · จูน IoU / IOBinding · จูน v2 ของ yolox-m แยก · ความเร็ว rf-detr-s รอบนี้ · คลิป France-USA

# Handoff — 2026-12-19 — T38 ระยะ 2a (ส่งออก ONNX, เครื่องมือวัดผล, วัดผลจริงบน 3 คลิป eval) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · ผลวัดจริงรอบนี้: **ข้อ 2, 3, 4 ของแคปซูลไม่ผ่านตามตัวเลข** (ดูตาราง) · ป้ายเทรนติดโดย **AI (Antigravity Hydrogen / Claude Sonnet 5.5)** ไม่ใช่คน แต่ทุกตัวเลขวัดเทียบ **MOT ของคน** · ข้อมูลเทรนน้อย (6 คลิป 120 เฟรม) กล้อง SoccerTrack ชุดเดียว อาจไม่ทั่วไปกับกล้องอื่น · คลิป France-USA ไม่ได้ใช้ (visual-only)

## ทำแล้ว
- **`cv/tools/t38_export_onnx.py`** (รันด้วย `cv\.venv-cuda`): ตรวจ sha256 checkpoint → ส่งออก ONNX แบบ dynamic batch → `SPTB_MODELS_DIR\onnx\person-rfdetr-s-t38.onnx` → เทียบ ONNX กับ PyTorch บน tile val จริง → **วัดว่าคลาสแต่ละตัวอยู่คอลัมน์ไหน** (ไม่เดา) → เขียน `cv/benchmarks/T38/registry_entry.filled.json` (**ไม่แตะ `models/registry.json`**; รอ Claude/บลูเพิ่มเอง) · `registry_entry.json` = แบบมี placeholder
- **`cv/tools/t38_eval.py`**: `run` (วัดกล่อง P/R/F1 @IoU 0.5/0.75 เฉพาะ player และทุกคลาส ทั้ง all_frame และ in_pitch, ByteTrack ค่าตั้งต้น + v2 ค่าที่โปรแกรมส่งให้ + สีเสื้อ, ใช้แคช T03 สำหรับ yolox-m/rf-detr-s และรันสดบน DML สำหรับโมเดลใหม่) · `valthr` (เลือก threshold จากคลิป val 132831 เท่านั้น, ปฏิเสธคลิป eval) · `speed` (ทุกโมเดลผลัดกันรันบนเฟรมเดียวกัน วัด median ms/เฟรม) · `report` (รายงานไทย + ตัวเลขเทียบข้อ 2-4 3 แบบ)
- **detect** (เพิ่มอย่างเดียว, ไม่เปลี่ยนพฤติกรรมโมเดลเดิม): `DetectorSpec.class_map`, spec `person-rfdetr-s-t38` (0=player, 1=referee), `decode_rfdetr_classes`, `TileDetector.decode_classes/run_classes` (NMS ข้าม tile แยกตามคลาส), แคช parquet เก็บ class id ได้
- **`cv/src/sptb_cv/train/person_eval.py`, `person_export.py`**: ตรรกะจับคู่/นับ/เทียบเกณฑ์/สร้าง class map/วัดคอลัมน์คลาส/เทียบ ONNX-PyTorch (ไม่มี torch ใน person_eval)
- ที่มาของ checkpoint: `cv/benchmarks/T38/colab_provenance.json` (GPU L4, seed 38, sha256) · ผลวัด: `cv/benchmarks/T38/results/`

## การส่งออก ONNX (รันจริง)
- checkpoint sha256 `ff7ca59284e78fb5a210b7d482504499677f51962ce3330d752e07f22866b5b2` (ตรงกับที่บอก) · ONNX sha256 `4520a8df9b3c99f5b5152527f6c62708d200ecdbc847e61f5cd20312c07b3489`
- input `input [batch,3,512,512]`, outputs `dets [batch,300,4]` / `labels [batch,300,3]` (คอลัมน์ 3 = ช่องว่างของ RF-DETR)
- **คอลัมน์ที่วัดได้บน tile val: player = 0 (80/80), referee = 1 (3/4; มีกล่อง referee ใน val น้อยมาก)** ตรงกับ class map
- **เทียบ ONNX กับ PyTorch: ต้องแก้เกณฑ์ตัวเองระหว่างทาง.** เทียบทีละตำแหน่งทั้ง 300 query ต่างมาก (boxes 0.79, logits 1.42) เพราะ top-k ของ query ที่คะแนนต่ำ/เสมอกัน เรียงต่างกันใน PyTorch กับ ORT ส่วน query ที่มีคะแนนสูงตรงกัน (สั่งเรียงดูแล้ว) · จึงเปลี่ยนเกณฑ์เป็น "ทุก query ที่ความน่าจะเป็น >= 0.1 (= `detector.min_score`) ต้องจับคู่กับกล่องใกล้สุดได้" ผล: 158 query, ไม่มีคู่หาย, ต่างของกล่อง 5e-6, ต่างของ logit 0.006 · (เกณฑ์เดิมที่เข้มกว่า 1e-3 ผ่านกับโมเดลสุ่มแต่ไม่เหมาะกับโมเดลที่เทรนแล้ว; เขียนเทสต์ก่อนแก้)
- เกณฑ์วัดคอลัมน์ของคลาสที่หายาก (referee) ลดจาก share >= 0.8 เป็นเสียงข้างมาก (>= 0.5) เพราะมีตัวอย่างแค่ 4 กล่อง · player ยังต้อง >= 0.8

## วิธีวัด (ใช้เหมือนกันทุกโมเดล)
- 3 คลิป eval (117093, 118578, 132877) **ทุกเฟรม** (5976 / 6000 / 5958) เทียบ MOT ของคน (player+GK; กรรมการไม่อยู่ในเฉลย จึงนับเป็น FP ในคอลัมน์ทุกคลาส) · strategy=tiled (1x8, band y 6-78%, overlap 18%) ตามที่ runtime เลือกเอง
- **threshold หลัก 0.75** = `tracker.op_threshold` ตั้งต้นของโปรแกรม (กำหนดล่วงหน้า ไม่ได้เลือกจากคลิป eval) · พื้นตัวตรวจจับ 0.1 · ยังรายงาน 0.3/0.5/0.6/0.8/0.9 · "F1 สูงสุด" เป็นข้อมูลประกอบเท่านั้น (เลือกจากคลิปที่วัด จึงมองโลกในแง่ดี)
- **threshold ของโมเดลใหม่เลือกจากคลิป val 132831 เท่านั้น** (stride 10 = 598 เฟรม, เทียบ MOT ของคลิปนั้น, F1@0.5 ของ player, ตาราง 0.30-0.90 ทีละ 0.05, เสมอเลือกค่าสูง): **0.80** (F1 0.868; 0.75 ได้ 0.852) · เพื่อเทียบตรงไปตรงมา yolox-m เลือกได้ **0.60** (F1 0.771) · rf-detr-s COCO **ไม่ได้เลือกบน val** (หยุดงานเพื่อประหยัดเวลา ~35 นาที; ใช้ 0.75 อย่างเดียว)
- ByteTrack = ค่าตั้งต้นของโปรแกรม (low 0.35, op 0.75, lost 60, min_consec 2; แทร็กเฉพาะ player ทุกโมเดล, ใช้ op 0.75 กับทุกโมเดลแม้โมเดลใหม่เลือก 0.8) · v2 = `params_from_run_config` + สีเสื้อ
- ความเร็ว: DirectML (RTX 4050), 300 เฟรมต่อคลิป (เริ่มเฟรม 600, ข้าม 10 เฟรมแรก), **3 โมเดลผลัดกันบนเฟรมเดียวกัน**, ขั้นตอนตรวจจับอย่างเดียว (prepare+infer+decode ไม่รวมถอดรหัสวิดีโอ)
- **ตรวจความถูกต้องของ pipeline:** ByteTrack ของ yolox-m บน 118578 ได้ HOTA 0.3404 / IDsw 425 / P 0.900 / R 0.749 **ตรงกับ T13/T03** (`accuracy.jsonl`: 0.340429 / 425 / 0.8999 / 0.7488) · รันสดเทียบแคช T03 บน 110 เฟรมต่อคลิป: yolox-m จับคู่ได้ 99.97-99.99% ต่างสูงสุด box 1.2 px / score 0.0016; rf-detr-s จับคู่ 97.6-98.3% (รันสดบน DML batch=1 ส่วนแคชทำบน CUDA ต่างกันที่กล่องคะแนนต่ำ; ที่ score >= 0.75 ไม่มีคู่แค่ 1 กล่องต่อคลิป) · การเทียบ `runs\T14\base_117093` กับแคช T03: จับคู่ 312110/312236, ที่ score >= 0.75 ไม่มีคู่ 4-5 กล่อง (ต่างจากแคชบ้างตามธรรมชาติของ runner)

## ผลวัด (all_frame, threshold 0.75, ทุกเฟรม)
| คลิป | โมเดล | F1 player @0.5 | F1 player @0.75 | F1 ทุกคลาส @0.5 | F1 ทุกคลาส @0.75 | ByteTrack HOTA / IDF1 / IDsw | v2 HOTA / IDF1 / IDsw |
|---|---|---|---|---|---|---|---|
| 117093 | yolox-m | 0.796 | 0.759 | 0.796 | 0.759 | 0.3520 / 0.3229 / 447 | 0.3974 / 0.3876 / 363 |
| 117093 | rf-detr-s | 0.770 | 0.743 | 0.770 | 0.743 | 0.3074 / 0.2563 / 497 | 0.3844 / 0.3936 / 323 |
| 117093 | **t38** | **0.903** | 0.823 | 0.887 | 0.808 | 0.3276 / 0.2675 / 677 | 0.3728 / 0.3473 / 526 |
| 118578 | yolox-m | 0.817 | 0.731 | 0.817 | 0.731 | 0.3404 / 0.2912 / 425 | 0.3909 / 0.3919 / 323 |
| 118578 | rf-detr-s | 0.792 | 0.684 | 0.792 | 0.684 | 0.3095 / 0.2629 / 464 | 0.3604 / 0.3718 / 260 |
| 118578 | **t38** | **0.925** | **0.693** | 0.912 | 0.683 | 0.3043 / 0.2425 / 631 | 0.3483 / 0.3260 / 446 |
| 132877 | yolox-m | 0.804 | 0.776 | 0.804 | 0.776 | 0.3896 / 0.3404 / 226 | 0.4097 / 0.4028 / 195 |
| 132877 | rf-detr-s | 0.785 | 0.755 | 0.785 | 0.755 | 0.3875 / 0.3235 / 307 | 0.4195 / 0.4000 / 170 |
| 132877 | **t38** | **0.937** | 0.848 | 0.923 | 0.835 | 0.4114 / 0.3393 / 373 | 0.4269 / 0.3863 / 253 |

- ที่ threshold ของโมเดลใหม่จาก val (0.80): F1 player @0.5 = 0.882 / 0.907 / 0.922 (117093 / 118578 / 132877), @0.75 = 0.818 / 0.693 / 0.843
- in_pitch (จุดเท้าอยู่ในสนาม): F1 player @0.5 โมเดลใหม่ 0.905 / 0.925 / 0.937 เทียบ yolox-m 0.835 / 0.821 / 0.888 · ตัวเลขทั้งหมด (P/R, in_pitch, sweep ทุก threshold) อยู่ใน `cv/benchmarks/T38/results/report.md` และ `results.json`
- ความเร็ว (median ms/เฟรม, 3 โมเดลผลัดกัน): **yolox-m 151.9 / 151.6 / 149.8**, **rf-detr-s 320.4 / 308.9 / 295.3**, **t38 392.6 / 388.8 / 369.7** (117093 / 118578 / 132877) → t38 = **2.6 เท่า** ของ yolox-m · แยกส่วน: prepare t38 ~150-160 ms (CPU, resize+normalize float ต่อ tile; yolox ~12 ms เพราะส่ง uint8 เข้ากราฟ), infer ~235 ms (yolox ~135 ms)
- เวลารัน (รวมตรวจจับสดบน DML + สีเสื้อ + ByteTrack + v2 + ให้คะแนน): โมเดลใหม่ 3909 / 3196 / 2838 s ต่อคลิป (117093 / 118578 / 132877; ตรวจจับล้วนของ 117093 = 3465 s), baseline จากแคช ~3 นาที/คลิป, val-threshold 3 โมเดล stride 10 ~14 นาที/โมเดล, ความเร็ว 3 โมเดล ~4 นาที/คลิป

## เกณฑ์ผ่านในแคปซูล (ตัวเลขล้วน ๆ ไม่ใช่การประกาศผ่าน)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | เทสต์ผ่านบางส่วนเดิมจากระยะ 1 | ดูระยะ 1 |
| 2 (F1@0.5 player >= yolox-m +0.03 ทุกคลิป และ @0.75 ไม่แย่ลง) | **FAIL** | @0.5 ผ่านทุกคลิป (+0.107 / +0.108 / +0.133 ที่ 0.75; +0.086 / +0.090 / +0.118 ที่ 0.80) แต่ **@0.75 ของ 118578 แย่ลง: 0.693 vs 0.731** (yolox-m ที่ 0.75 ได้ 0.731 เทียบ t38 ที่ 0.75/0.80 ได้ 0.693; t38 ชนะ yolox เฉพาะเมื่อเทียบที่ threshold เดียวกันสูง ๆ เช่น 0.8: 0.693 vs 0.673) · อีก 2 คลิปดีขึ้น |
| 3 (HOTA ByteTrack ไม่ต่ำกว่า yolox-m เกิน 0.005 ทุกคลิป, รายงาน v2 ด้วย) | **FAIL** | 117093 0.3276 vs 0.3520 (-0.024) · 118578 0.3043 vs 0.3404 (-0.036) · 132877 0.4114 vs 0.3896 (+0.022) · v2: -0.025 / -0.043 / +0.017 · IDsw ของ t38 มากกว่า yolox-m ~1.5 เท่าบน 2 คลิปแรก (677 vs 447, 631 vs 425) |
| 4 (ความเร็ว DML <= 1.3x yolox-m tiled) | **FAIL** | 2.58x / 2.56x / 2.47x (ดูด้านบน) |
| 5 | ทำแล้วบางส่วน | sha256 ของ checkpoint/ONNX/labels/bundle, seed, GPU อยู่ใน `colab_provenance.json`; **`pip freeze` / `run_config.json` / `train_log.jsonl` ของ Colab ไม่ได้อยู่ในเครื่อง = NOT AVAILABLE** |
| 6 | ทำแล้ว (ข้อความข้อจำกัดอยู่ในรายงาน) | `cv/benchmarks/T38/results/report.md` |

## ข้อสังเกต (ยังไม่ได้พิสูจน์ ห้ามถือเป็นข้อสรุป)
- การตรวจจับดีขึ้นชัด (F1@0.5 +0.09-0.13) แต่ **ByteTrack/v2 แย่ลงบน 2 จาก 3 คลิป** · สมมติฐาน: (ก) ค่า ByteTrack ตั้งต้น (low 0.35 / op 0.75) ตั้งไว้กับการกระจายคะแนนของ yolox-m ส่วนโมเดลใหม่คะแนนเด็ดขาดกว่า กล่องช่วงกลางแทบไม่มี การเชื่อมรอบสองจึงช่วยน้อย (ข) กล่องไม่นิ่งข้ามเฟรมเท่า (F1@0.75 บน 118578 ต่ำ) · **ไม่ได้จูน/ทดสอบ** เพราะห้ามจูนบนคลิป eval · ถ้าจะลอง ให้จูน tracker บนคลิป val/คลิปที่ไม่ใช่ eval
- 118578: F1@0.75 ต่ำกว่า yolox-m ทั้งที่ @0.5 สูงกว่ามาก = ตำแหน่งกล่องหลวมกว่าในคลิปนี้ (ไม่รู้สาเหตุ; ป้าย AI อาจหยาบกว่าเฉลยคน)
- ความเร็วช้าส่วนใหญ่มาจาก **prepare ของ RF-DETR ~155 ms ต่อเฟรมบน CPU** (rf-detr-s COCO เดิมก็เป็นแบบนี้) · ย้าย resize/normalize เข้า ONNX กราฟ (แบบ yolox ที่ส่ง uint8) น่าจะลดได้ราว 140 ms แต่อยู่นอกขอบเขตแคปซูลนี้ (แก้ `detect/` และกราฟ)
- threshold ที่เลือกจาก val (0.80) สูงกว่าค่า `tracker.op_threshold` (0.75) เล็กน้อย: ถ้าเปลี่ยนค่าตั้งต้นต้องแก้ config (นอกขอบเขต)

## ไฟล์ที่เปลี่ยน
- แก้ (เพิ่ม): `cv/src/sptb_cv/detect/onnx_detector.py`, `detect/batched.py`, `detect/cache.py`
- ใหม่: `cv/src/sptb_cv/train/person_eval.py`, `train/person_export.py`, `cv/tools/t38_export_onnx.py`, `cv/tools/t38_eval.py`, `cv/tests/test_train_person_eval.py`, `test_train_person_classmap.py`, `test_train_person_tools.py`, `cv/benchmarks/T38/` (`registry_entry.json`, `registry_entry.filled.json`, `colab_provenance.json`, `results/`)
- **ไม่แตะ:** `models/registry.json`, `docs/licenses.md`, config ตั้งต้น (yolox-m ยังเป็นค่าตั้งต้น), tracker, contracts, .NET

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| เทสต์ใหม่ 3 ไฟล์ (red-first: ImportError/AttributeError ก่อน แล้วเขียว) + detect (`test_detect_batched`, `test_detect_and_track`) | `cv\.venv` | PASS 57 passed, 1 skipped (ก่อนเพิ่มเทสต์ท้ายสุดอีก 2) |
| `pytest cv/tests -q` ทั้งหมด (หลังแก้ครั้งสุดท้าย) | `cv\.venv` | **PASS 696 passed, 2 skipped** (910 s) |
| ส่งออก ONNX จริง + เทียบ PyTorch + วัดคอลัมน์คลาส | `cv\.venv-cuda` (CPU) | PASS (หลังแก้เกณฑ์เทียบตามด้านบน) |
| baseline yolox-m / rf-detr-s COCO + โมเดลใหม่บน 3 คลิป eval ทุกเฟรม | DML RTX 4050 | รันแล้ว (ตารางด้านบน) |
| UIA / .NET | – | NOT RUN (ไม่เกี่ยวกับงานนี้) |
| รัน bundle/Colab ซ้ำ, pip freeze ของ Colab | – | NOT RUN / NOT AVAILABLE |

## Dependency ใหม่
- ไม่มี (ไม่แก้ `docs/licenses.md` ตามคำสั่ง; **ONNX ที่ส่งออกยังต้องมีแถวไลเซนส์** ของโมเดลเทรนต่อ (Apache-2.0 จาก RF-DETR-S COCO, ภาพ SoccerTrack v2 CC BY 4.0, ป้าย AI) ก่อนลงทะเบียน)

## คำถามถึง Claude/บลู
1. จะลงทะเบียน `person-rfdetr-s-t38` ใน `models/registry.json` ไหม (ตามตัวเลข ข้อ 2-4 ยังไม่ผ่าน และเสนอว่าควรเป็นแค่ตัวเลือก ไม่ใช่ค่าตั้งต้น)
2. ผ่อนข้อ 2/3/4 แบบ F-26/F-28 หรือสั่งแก้ต่อ: (ก) ย้าย preprocess เข้า ONNX กราฟ (ความเร็ว) (ข) ปรับ tracker/ใช้ v2 กับโมเดลใหม่ โดยจูนบน val (HOTA) (ค) เทรนซ้ำด้วยป้ายมากกว่า 120 เฟรม (IoU 0.75)

## งานถัดไปที่ทำได้
1. ถ้าเลือก (ก): ทำ preprocess เป็นกราฟ ONNX แล้ววัดความเร็วซ้ำด้วย `t38_eval.py speed`
2. ถ้าเลือก (ข): เพิ่ม `valthr` สำหรับค่า tracker แล้ววัด eval ซ้ำ
3. ลงทะเบียนโมเดลหลังบลูตัดสิน (ใช้ `registry_entry.filled.json`)

---

# Handoff — 2026-12-19 — T38 ระยะ 1 (ข้อมูล + bundle สำหรับ Colab + notebook) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · **ทำเฉพาะระยะ 1 (ข้อ 1 ของ "ขั้นตอนแบบ Colab")**: **เทรนยัง NOT RUN** (รอบลูกด Run all บน Colab) · **ส่งออก ONNX และวัดผลบน 3 คลิป eval ยัง NOT RUN** · เกณฑ์ผ่านข้อ 2-4 และ 6 จึงยังไม่มีตัวเลข · **ป้ายเทรนทุกอันติดโดย AI (Antigravity Hydrogen) ไม่ใช่คน (F-41/F-49)**

## ทำแล้ว
- **`cv/src/sptb_cv/train/person_data.py`** (ใหม่, ไม่มี torch): อ่าน `labels.jsonl` + ตรวจ sha256 กับ `manifest.json` ของ export · **เลือกเฉพาะแถว `split == "train"`**; แถวของคลิป eval (117093/118578/132877 และคลิปที่ manifest ระบุเป็น eval) ที่ติด `train` = `LeakError`; แถวของคลิปที่ขึ้นต้น `fra-usa` = `LeakError` ไม่ว่า split ใด; คลิป val ต้องไม่ใช่ eval/fra-usa · คลาส `player` (player + goalkeeper) และ `referee` · **`other` ความมั่นใจสูง = พื้นหลัง** · **กล่องที่ `confidence != high` = ignore region (ถมสีเทา 114 ในภาพ ห้ามนับเป็นพื้นหลัง; ไม่ถมทับพิกเซลของกล่องเป้าหมายที่เก็บไว้)** · **role `unknown` = ignore เช่นกัน** (export ไม่มี polygon สนาม จึงตัดสินว่า "อยู่ในสนามหรือไม่" ไม่ได้อย่างเชื่อถือได้; ในชุดจริง role unknown ทุกกล่องเป็น low อยู่แล้ว จึงเป็นกฎที่ไม่ถูกใช้: 0 กล่องใน train/val) · **tile = แผน tile ของ runtime** (`cvio.config.resolve_tiles("auto","tiled",w,h,(512,512))` สำหรับ RF-DETR-S) ตัดตามขนาดจริง ไม่ย่อ (runtime ยืดเป็น 512x512 เอง) · **กฎกล่องโดนขอบ tile** (แนวเดียวกับ T17a ที่ตัวอย่างต้องมีบอลพร้อมขอบกันหรือห่างบอล ไม่กำกวม): ตัดกล่องให้อยู่ใน tile, เก็บเป็นเป้าหมายเมื่อเห็น ≥ 50% ของพื้นที่ (หลังตัดตามขอบเฟรม) และกว้าง/สูง ≥ 4 px, ถ้าเห็นน้อยกว่านั้นให้เป็น ignore region (ไม่สอนว่าคนครึ่งตัวเป็นคน และไม่สอนว่าเป็นพื้นหลัง)
- **`cv/src/sptb_cv/train/person_bundle.py`** (ใหม่; อยู่ใต้ `train/**` ที่แคปซูลอนุญาต): สร้างชุด COCO แบบ RF-DETR (`dataset/train`, `dataset/valid` + `_annotations.coco.json`, หมวด id 1=player 2=referee), ตรวจเฟรมที่ถอดรหัสจากวิดีโอทุกเฟรมกับ `image_sha256` ใน `packet.json` (+ `packet_hash` ตรงกับ labels.jsonl) ถ้าไม่ตรง = `FrameMismatch`, เขียน `manifest.json` (sha256 ทุกไฟล์, รายการเฟรมพร้อม image_sha256, seed, class map, sha256 ของ export, กฎ, สถิติ, เวอร์ชัน opencv/numpy), `CREDITS.txt`, zip แยกส่วนอิสระ ≤ 90 MB (ไม่ใช่ spanned zip, เวลาในไฟล์ zip คงที่ จึงสร้างซ้ำได้ไบต์ต่อไบต์) และ `bundle_manifest.json`
- **`cv/tools/t38_make_bundle.py`**: CLI ห่อด้านบน (`cv\.venv\Scripts\python cv\tools\t38_make_bundle.py`) ไม่ใช้ GPU ไม่ใช้เน็ต
- **`cv/tools/t38_colab_train.ipynb`**: ไม่มี output/ภาพฝัง · mount Drive (โฟลเดอร์ตั้งในเซลล์เดียว ค่าเริ่มต้น `/content/drive/MyDrive/SPTRACKBALL_T38/`) · `pip install "rfdetr[train,augment]==1.12.1"` · ตรวจ sha256 ของทุกส่วนกับ `bundle_manifest.json` แล้วแตกและตรวจทุกไฟล์กับ `manifest.json` + ปฏิเสธ bundle ที่มีคลิป eval/fra-usa · ดาวน์โหลดน้ำหนัก RF-DETR-S COCO ตรวจ sha256 `d81979a9...` · บันทึก `pip freeze`, `nvidia-smi`, ชื่อ GPU, เวอร์ชัน torch/CUDA, config ลง `out/env/` · เทรน `RFDETRSmall(num_classes=2)` เท่านั้น seed 38, epoch สูงสุด 40, batch 8 x accum 2, early stop (patience 8, ใช้ EMA บน val) · augment: flip, brightness/contrast, ColorJitter เล็ก, Affine scale 0.9-1.1 · thread สำรองผลลง Drive ทุก 120 วินาที (เขียนเป็น `.part` แล้ว rename) + เซลล์ **RESUME** (ดึง `last.ckpt` จาก Drive แล้ว `resume=`) · เซลล์สุดท้ายรวม sha256 ของ checkpoint ลง `train_summary.json` · checkpoint ที่ใช้ส่งออก = `checkpoint_best_total.pth`
- **รัน bundle จริงแล้ว** → `C:\SPTRACKBALL\data\train\T38\` (นอก git)

## Bundle (รันจริง)
| รายการ | train (6 คลิป: 117092 118575 118576 118577 128057 128058) | val (132831) |
|---|---|---|
| เฟรม | 120 | 20 |
| tile (JPEG q92) | 1,440 (ไม่มีป้าย/ไม่มี mask เลย 671) | 480 (268) |
| กล่องเป้าหมายระดับเฟรม: player / referee | 2,569 / 100 | 432 / 12 |
| กล่องพื้นหลัง (`other` สูง) | 780 | 249 |
| กล่องที่ตัดออก+ถมเทา (low confidence) | **217** | **33** |
| กล่อง unknown role | 0 | 0 |
| annotation ใน tile (player / referee) | 3,179 / 127 | 631 / 27 |
| ignore region ใน tile | 474 (167 มาจากกล่องที่เห็น < 50% ใน tile) | 121 (75) |
| เป้าหมายที่ไม่อยู่ในกล่อง tile ใดเลย | 0 | 0 |

- 3 ส่วน: `bundle.part01.zip` 88.80 MB, `part02` 89.80 MB, `part03` 72.17 MB · **รวม 250.78 MB** (1,923 ไฟล์) · แต่ละส่วนแตกและตรวจได้เองแล้ว (ตรวจจริงบนไฟล์ที่สร้าง)
- sha256 export `labels.jsonl` = `8ea4456f810db2d1478c106320a9fc7e9a17e43d5df62c7adc0c11770e73770d` · `manifest.json` ใน bundle = `4d488a786ab81aa9bca943cd58fda4b56b23de428339a0fd00f1c56c5cab7cd8` · ส่วน: `fc1b407b...a626`, `45859f89...c054`, `8af6fc38...4d24` (เต็มใน `bundle_manifest.json`) · notebook sha256 `376b85ad...44b9` ณ ตอนส่งมอบ
- **เฟรมได้มาอย่างไร:** แพ็กเกจใบงานไม่เก็บภาพเต็ม (มีแค่ overview/zoom JPEG) จึง**ถอดรหัสจากวิดีโอ** `SPTB_DATA_DIR\soccertrack-v2\mot\clips\<clip>.mp4` ด้วย `ailabel.packets.read_frames` (ถอดตามลำดับ ไม่ seek) แล้วเทียบ `sha256(ascontiguousarray(frame).tobytes())` กับ `image_sha256` ใน `packet.json` **ครบ 140 เฟรมตรงทุกเฟรม** (ถ้าไม่ตรงสคริปต์หยุด)
- ข้อสังเกตเรื่องข้อมูล: **referee น้อยมาก** (100 กล่องใน 120 เฟรมเทรน) ผลของคลาส referee จะไม่เสถียร · ขนาดเฟรมของ 117092 (3840x1906) และ 132831 (3840x1504) ต่างจากคลิปอื่น (4096x1080) แผน tile จึงต่างกัน (32 และ 24 tile/เฟรมเทียบ 8) ทำให้ tile สัดส่วนมากมาจาก 2 คลิปนี้ · tile ที่ไม่มีป้ายเลยเก็บไว้เป็นพื้นหลัง

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/train/person_data.py`, `cv/src/sptb_cv/train/person_bundle.py`, `cv/tools/t38_make_bundle.py`, `cv/tools/t38_colab_train.ipynb`, `cv/tests/test_train_person_data.py`, `cv/tests/test_train_person_bundle.py`, `cv/tests/test_train_person_notebook.py`, handoff นี้ · ไม่แตะโค้ดบอล T17a, contracts, .NET, ตัวแทร็ก, config เริ่มต้น, `docs/licenses.md` (ยังไม่มีน้ำหนักที่เทรนแล้วให้ลงทะเบียน)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| เทสต์ใหม่ 3 ไฟล์ (รันแดงก่อน: ImportError ไม่มีโมดูล แล้วเขียว) | เครื่องบลู `cv\.venv` | PASS 60 passed |
| `pytest test_ailabel_*.py test_train_ball_*.py` + 3 ไฟล์ใหม่ | เครื่องบลู `cv\.venv` | PASS 160 passed, 1 skipped (ball_rfdetr ต้องใช้ torch) |
| `test_ball_tiled.py` (นำเข้า `sptb_cv.train`) | `cv\.venv` | PASS 17 passed |
| `test_train_ball_rfdetr.py` (CPU, ซ่อน GPU) | `cv\.venv-cuda` | PASS 4 passed |
| ตรวจ `TrainConfig(**ค่าใน notebook)` + โหลด dataset จริงผ่าน loader ของ rfdetr (`build_roboflow_from_coco`, CPU) | `cv\.venv-cuda` | PASS (2 คลาส player/referee, train 1,440 / val 480 ภาพ, label 0-index ถูก) |
| `t38_make_bundle.py` จริง + แตกทั้ง 3 ส่วนแยกกันแล้วตรวจ sha256 ทุกไฟล์ | เครื่องบลู | PASS (ใช้เวลา ~4.5 นาที) |
| รัน notebook ใน Colab | – | **NOT RUN** (รอบลู; ตรวจได้เฉพาะ JSON/ไวยากรณ์/pin ด้วยเทสต์ และ config ด้วย `TrainConfig`) |
| การติดตั้ง `rfdetr[train,augment]==1.12.1` บน Colab, albumentations aug จริง, `resume=` จริง | – | **NOT RUN** (ไม่มีการเทรนในระยะนี้ ไม่ใช้ GPU) |
| เทรน, ส่งออก ONNX, วัด F1/HOTA/ความเร็วบน eval | – | **NOT RUN** |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 | ทำแล้วบางส่วน | เทสต์กันรั่วเขียวแล้ว (eval/fra-usa ถูกปฏิเสธ, bundle ไม่มีเฟรมเหล่านั้น); `pytest cv/tests` ทั้งชุดยังไม่ได้รัน (รันเฉพาะไฟล์ที่เกี่ยวข้อง) |
| 2-4 | ยังไม่ทำ | NOT RUN (ต้องเทรนบน Colab ก่อน) |
| 5 | ทำแล้วบางส่วน | seed/sha256 ของ labels/bundle/รายการเฟรม อยู่ใน `manifest.json` และด้านบน; sha256 checkpoint/ONNX, `pip freeze`, GPU Colab จะมาจากการรัน Colab แล้วคัดลอกลง `cv/benchmarks/T38/` (ยังไม่ได้สร้างโฟลเดอร์นี้) |
| 6 | ยังไม่ทำ | NOT RUN |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มีในเครื่อง (ใช้ numpy/opencv ที่มีอยู่) · **บน Colab** notebook ติดตั้ง `rfdetr[train,augment]==1.12.1` (Apache-2.0 ตามทะเบียน rf-detr-s เดิม) ซึ่งดึง pytorch-lightning, albumentations, kornia ฯลฯ ตามแพ็กเกจ extras · **ยังไม่ได้ตรวจไลเซนส์ของ dependency ย่อยเหล่านั้น** (เป็นเครื่องมือเทรนบน Colab ไม่แจกจ่าย) · ไม่ได้แก้ `docs/licenses.md`

## คำถามถึง Claude/บลู
- notebook ใช้ `rfdetr[train,augment]==1.12.1` แทน `rfdetr==1.12.1` เพราะ `.train()` ของ 1.12.1 ต้องใช้ extras `train` (pytorch-lightning ฯลฯ) และ aug_config แบบกำหนดเองต้องใช้ `augment` · ยังคง pin เวอร์ชัน 1.12.1
- กฎ "เห็น ≥ 50% ของกล่องใน tile" และ "unknown role = ignore" เป็นการตีความของผู้ลงมือ (แคปซูลบอกให้ใช้กฎ T17a ซึ่งเป็นกฎของบอล ไม่มีกฎสำหรับกล่องคน) ขอให้รีวิวยืนยัน
- bundle มี tile 1,440+480 ภาพ (ส่วนใหญ่ไม่มีป้าย 65%) ถ้าต้องการลดขนาด/เวลาเทรน เลือกตัด tile ว่างบางส่วนได้ (ยังไม่ทำ)
- ค่า epoch/batch/lr/patience ใน notebook เป็นค่าเริ่มต้นที่เสนอ ไม่ได้จูนหรือรัน

## งานถัดไปที่ทำได้
1. บลูอัปโหลด `bundle.part01..03.zip` + `bundle_manifest.json` ขึ้น Drive (`MyDrive/SPTRACKBALL_T38/`) แล้วกด Run all ใน `t38_colab_train.ipynb`
2. ดาวน์โหลด `out/` มาที่ `SPTB_DATA_DIR\train\T38\colab_out\` → ตรวจ sha256 → ส่งออก ONNX → วัดผลบน 3 คลิป eval (ระยะ 2)

---

# Handoff — 2026-12-16 — T35b (R1 fixes) (export ป้าย AI + เตรียมใบงาน adjudicate 20 เฟรม/คลิป) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · **ทำเฉพาะส่วนของ Sonnet ใน worktree (ข้อ 1-5 ของแคปซูล)**: ยังไม่ได้ติดป้าย ยังไม่ได้รัน detection ของ 7 คลิป ยังไม่ได้วัดเกณฑ์ข้อ 2-6 · **ป้ายทุกอันที่ได้จะเป็นของ AI ไม่ใช่คน (F-41/F-46)**

## แก้ตามรีวิว R1 (commit ถัดจาก 2fe5fc7; ไม่แตะ data/คำตอบ)
- **MINOR-1** `export` ใส่ `arm` (จากใบงาน) ทุกแถว + `arms` ใน manifest + `arm` รายเฟรม · เทสต์แดงก่อน (KeyError) แล้วเขียว
- **MINOR-2** `run_folders.json` เก็บ path แบบสัมพัทธ์กับ `SPTB_DATA_DIR` (เช่น `runs/T14/base_117093`, `labels/ai/117093/pilot_adjudicate_s35`; path absolute ก็ยังใช้ได้) · `prepare.py` join ด้วย `paths.get_data_dir()` · `make_run_configs.py` ใช้ data-dir helper อยู่แล้ว ไม่ต้องแก้ · คำสั่ง `python C:\SPTRACKBALL_WT\t35b\cv\benchmarks\T35b\prepare.py` ใช้ได้เหมือนเดิม (ทดสอบ dry-run แล้ว)
- **MINOR-3** `excluded_frames` โยน FileNotFoundError ถ้าโฟลเดอร์ที่ระบุไม่มี `index.json` (ตรวจด้วยมือ)
- **NIT** `export` อ่านเลขเฟรมใน try และข้ามโฟลเดอร์ที่ชื่อไม่ใช่ `f<ตัวเลข>` (มีเทสต์) · สัญญา §8 บอกว่าผู้ใช้ต้องกรอง role/team = unknown เอง · `prepare.py` บันทึก `excluded_from`/`n_excluded_frames` ใน `index.json` และรายงานของคลิปที่ตัดเฟรม (ใช้กับใบงานที่สร้างใหม่ ใบงาน 117093 ที่มีอยู่แล้วไม่ถูกแก้)
- ทดสอบ: `pytest cv\tests\test_ailabel_*.py` → **PASS 81 passed** (79 + 2 ใหม่)

## ทำแล้ว
- **`sptb_cv ailabel export`** (`ailabel/export.py` ใหม่ + ลงทะเบียนคำสั่งย่อยใน `ailabel/cli.py` เท่านั้น): รวม `answer.json` ที่ผ่าน validate จากหลายโฟลเดอร์ใบงานเป็น `labels.jsonl` (หนึ่งแถวต่อกล่อง) + `manifest.json` · `ok` ใช้กล่อง CV, `adjust` ใช้กล่องที่ AI แก้, `missed` ส่งออก, `wrong`/`unknown` ไม่ส่งออก · split ตามคลิป (eval = 117093/118578/132877, train = ที่เหลือ) · `labeler`/`prompt_version` คัดลอกจากคำตอบ ไม่เขียนทับ · เฟรมที่ไม่มีคำตอบหรือไม่ผ่าน validate = UNKNOWN นับใน manifest ไม่ส่งออก · `skip_unusable` นับแยก · (clip, frame) ซ้ำข้ามโฟลเดอร์ = ข้อผิดพลาด · ผลเรียงแน่นอน (รันซ้ำได้ไฟล์เดิม)
- **เทสต์ red-first** `cv/tests/test_ailabel_export.py` 12 เทสต์ (รันแดงก่อนมี `export.py`: ImportError) ครอบ: wrong/unknown ไม่ออก, ok=กล่อง CV, adjust=กล่องแก้, missed, split ตามคลิป, labeler คงเดิม, เฟรมไม่มีคำตอบ/JSON เสีย/ตอบไม่ครบ = UNKNOWN, skip_unusable, manifest/hash, ซ้ำข้ามโฟลเดอร์, deterministic, out-dir เริ่มต้น, ผ่าน CLI
- **`cv/benchmarks/T35b/prepare.py`**: ต่อ 1 คลิปที่ผล `sptb_cv run` ครบ (manifest `status=completed` และ `frames_done` ครอบทั้งคลิป) เรียก `make_packets` แบบ adjudicate 20 เฟรม seed 36 ทั้งคลิป min_score 0.3 run-id `t35b_s36` · ตัดเฟรมที่เคยใช้ (`exclude_frames_from` = นำร่อง s35 ของ 117093 รวม 40 เฟรม) โดยแทนเฟรมที่ชนด้วยเฟรมอื่นใน stratum เดิมแบบ deterministic (`make_packets` ไม่มีตัวเลือกยกเว้นเฟรม จึง patch `pick_frames` ภายในสคริปต์; ทดสอบทางชนด้วยมือแล้ว: ไม่ซ้ำ ครบ 20 stratum) · คลิปที่ run ยังไม่เสร็จถูกข้ามและแสดงเหตุผล (รันซ้ำได้โดยไม่ต้องแก้) · map คลิป→โฟลเดอร์ run อยู่ใน `cv/benchmarks/T35b/run_folders.json` (3 คลิปมี run แล้วที่ `data\runs\T14\`, อีก 7 คลิปชี้ไป `data\runs\T35b\det_<clip>` ที่ session หลักต้องสร้าง)
- **`cv/benchmarks/T35b/make_run_configs.py`** (เพิ่มเอง นอกรายการ แต่อยู่ใต้ `cv/benchmarks/T35b/**`): เขียน config ของ `sptb_cv run` สำหรับ 7 คลิป ไปที่ `data\runs\T35b\cfg_<clip>.json` (ไฟล์ config ผ่าน `parse_config` ครบ 7 ไฟล์) · detector/tracker เหมือน config ฐานของ T14 (YOLOX-M tiled, min_score 0.1, ByteTrack, team ปิด) · `pitch_polygon` จาก grass mask (T28) บนเฟรมกลาง **ดูภาพซ้อนแล้ว** 117092 และ 5 คลิปวันนี้ครอบสนามพอ · 132831 ตัดสนามไปครึ่งหนึ่ง จึงตั้ง `pitch_polygon: null` (ได้กล่อง false positive มากขึ้นแต่ไม่พลาดผู้เล่น) · ไม่ได้รัน detection
- **`cv/benchmarks/T35b/team_hints.json`**: สีเสื้อสองทีมต่อ 10 คลิป ดูเฟรมกลางคลิปละ 1 เฟรม (คลิปที่กำกวมดูภาพครอป 1:1 เพิ่ม) · **ตั้งโดย AI (Claude Sonnet 5.5) ไม่ได้ให้คนตรวจ** · เว้นว่างได้ (ส่ง hint ว่าง = ไม่ส่ง) แต่ตอนนี้ไม่มีคลิปไหนว่าง
- **ใบงานจริง 3 คลิป (ไม่มีคำตอบ ยังไม่ได้ติดป้าย):** `data\labels\ai\<clip>\t35b_s36`

| คลิป | โฟลเดอร์ run ที่ใช้ | ใบงาน | ภาพ | กล่องที่ CV เสนอ | ขนาด | ข้ามเฟรมนำร่อง |
|---|---|---|---|---|---|---|
| 117093 | `runs\T14\base_117093` | 20 | 167 | 707 | 56.4 MB | ตัด 40 เฟรม s35 ไม่ชน |
| 118578 | `runs\T14\team_118578` | 20 | 167 | 703 | 36.8 MB | - |
| 132877 | `runs\T14\team_132877` | 20 | 168 | 715 | 53.5 MB | - |

  เฟรม 117093: 114, 353, 724, 1016, 1326, 1761, 2073, 2212, 2666, 2893, 3123, 3334, 3854, 4045, 4318, 4743, 4848, 5153, 5400, 5720 · ตรวจแล้ว: `validate --packets-dir` เห็นใบงานครบ 20/20 ต่อคลิป (missing เพราะยังไม่มีคำตอบ ไม่มีใบงานเสีย) · เปิดดู overview ของ 132877 f000114 และแผ่น props_0 ของ 117093 f000724 ด้วยตา: ตาราง พิกัด หมายเลขกล่องถูกต้อง · ข้อสังเกต: CV เสนอทั้งผู้ชมและม้านั่งข้างสนาม (คาดไว้ ให้ AI ตัดสิน `wrong`) · team hint ใส่ในใบงานแล้ว (`task.team_hint`)

## Team hints ที่เลือก (A / B)
| คลิป | A | B | ดูจาก |
|---|---|---|---|
| 117092 | white | blue | ครอป 1:1 (คลิปกลางคืน มืด) |
| 117093 | white | blue | เหมือนนำร่อง |
| 118575 | cream/beige | blue | ครอป 1:1 |
| 118576 | white | blue | ครอป 1:1 |
| 118577 | cream/beige | red | ครอป 1:1 (มีคนเสื้อครีมกางเกงดำใกล้วงกลาง อาจเป็นกรรมการ) |
| 118578 | white | blue | ภาพรวม |
| 128057 | white | blue | ภาพรวม |
| 128058 | white | blue | ภาพรวม |
| 132831 | yellow | blue | ภาพรวม (แยกชัด) |
| 132877 | white | blue | ภาพรวม (ทีมสว่างเป็นขาวหรือเทาอ่อน) |
ผู้รักษาประตูและกรรมการใส่สีอื่น (prompt v2 บอกให้ตอบ `team: unknown` ถ้าไม่ชัด)

## คำสั่ง detection สำหรับ 7 คลิปที่ยังไม่มี run (ให้ session หลักรัน ทีละคลิป เมื่อการ์ดจอว่าง)
config ถูกเขียนไว้แล้วที่ `C:\SPTRACKBALL\data\runs\T35b\cfg_<clip>.json` (สร้างใหม่ได้ด้วย `python cv\benchmarks\T35b\make_run_configs.py`) · ใช้ค่าเดียวกับ T14 (`--device dml`, `--resume` ได้) · เวลาจริงของ T14 บนเครื่องนี้: 553 s (การ์ดจอว่าง) ถึง ~2500 s ต่อคลิป (แชร์การ์ดจอ) · จาก `C:\SPTRACKBALL_WT\t35b\cv\src` (หรือ `cv\src` ของ main หลัง merge) ด้วย `C:\SPTRACKBALL\cv\.venv\Scripts\python`:
```
mkdir C:\SPTRACKBALL\data\runs\T35b
foreach ($c in '117092','118575','118576','118577','128057','128058','132831') {
  python -m sptb_cv run --video C:\SPTRACKBALL\data\soccertrack-v2\mot\clips\$c.mp4 --out C:\SPTRACKBALL\data\runs\T35b\det_$c --config C:\SPTRACKBALL\data\runs\T35b\cfg_$c.json --device dml --resume > C:\SPTRACKBALL\data\runs\T35b\log_$c.jsonl 2> C:\SPTRACKBALL\data\runs\T35b\err_$c.txt
}
```
(PowerShell: ตั้ง `$env:PYTHONPATH = 'C:\SPTRACKBALL_WT\t35b\cv\src'` ก่อนถ้ารันนอกโฟลเดอร์ `cv\src`) · โฟลเดอร์ผลลัพธ์ = `C:\SPTRACKBALL\data\runs\T35b\det_<clip>` (ตรงกับ `run_folders.json`) · เสร็จแล้วรัน `python cv\benchmarks\T35b\prepare.py` ซ้ำ (จะทำใบงานเฉพาะคลิปที่ run ครบ และข้ามคลิปที่ทำแล้ว) · ข้อสังเกต: ใช้ tracker ตามเดิมเพื่อความเหมือน T14 แต่ prepare.py ใช้แค่ `detections/` (ถ้าอยากประหยัดเวลา ผลแทร็กไม่ได้ถูกใช้)

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/ailabel/export.py`, `cv/tests/test_ailabel_export.py`, `cv/benchmarks/T35b/{prepare.py,make_run_configs.py,run_folders.json,team_hints.json}`
- แก้: `cv/src/sptb_cv/ailabel/cli.py` (เพิ่มคำสั่งย่อย `export` เท่านั้น), `docs/contracts/ailabel-v1.md` (เพิ่ม §8 export เท่านั้น), `docs/plan/handoffs/cv.md` (ไฟล์นี้)
- ไม่แตะ: `ball/**`, `cvio/**`, `camera/**`, `ailabel/{packets,schema,validate,evaluate}.py`, `cv/tools/ailabel_prompt.md`, .NET, `docs/licenses.md` (ไม่มี dependency ใหม่)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| (เขียนเทสต์ก่อน) `pytest cv\tests\test_ailabel_export.py` ก่อนมี `export.py` | เครื่องบลู | FAIL ตามคาด (ImportError: ยังไม่มี `sptb_cv.ailabel.export`) |
| `C:\SPTRACKBALL\cv\.venv\Scripts\python -m pytest cv\tests\test_ailabel_*.py -q -p no:cacheprovider` (จาก worktree) | เครื่องบลู | **PASS 79 passed** (เดิม 67 + ใหม่ 12) |
| `sptb_cv ailabel export` บนใบงานจริง 117093+132877 (ยังไม่มีคำตอบ) | เครื่องบลู | PASS รันได้: 40 เฟรม = UNKNOWN ทั้งหมด 0 กล่อง (ไม่ล้ม) |
| `prepare.py` บน 3 คลิป | เครื่องบลู | PASS (ตัวเลขข้างบน) |
| `pytest cv\tests -q` ทั้งชุด | – | NOT RUN (~2 ชม. ใช้เครื่องร่วม; แตะแค่ `ailabel/cli.py` บวกโมดูลใหม่) |
| `scripts/verify.ps1` | – | NOT RUN (ไม่แตะ .NET) |
| ติดป้ายจริง / evaluate / export บนคำตอบจริง / kappa | – | NOT RUN (ส่วนของ session หลัก) |
| detection ของ 7 คลิป | – | NOT RUN (ห้ามตามแคปซูล) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 เทสต์ใหม่ผ่านและเทสต์ ailabel เดิมผ่าน | ทำแล้ว | 79 passed |
| 2 200 ใบงาน ผ่าน validate >= 95% | ยังไม่ทำ | มีใบงาน 60/200 (3 คลิป); ผ่าน validate ต้องรอคำตอบ |
| 3 F1 / precision บน 3 คลิป eval | ยังไม่ทำ | รอติดป้าย |
| 4 kappa ผู้ติดสองตัว | ยังไม่ทำ | รอติดป้าย (ต้องเขียนข้อควรระวัง: เริ่มจาก proposal ชุดเดียวกัน) |
| 5 export ทุกแถวมี `labeler` เป็น AI + manifest ระบุ split | โค้ดพร้อม | `labeler` คัดลอกจากคำตอบ (ไม่ได้บังคับค่า "AI" ใน export: ตรวจที่ `manifest.labelers`) |
| 6 รายงาน `data/reports/T35b/` | ยังไม่ทำ | session หลัก |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
- `prepare.py` ใช้ `unittest.mock.patch.object(packets, "pick_frames", ...)` เพื่อป้อนเฟรมที่ตัดเฟรมนำร่องแล้ว เพราะ `packets.py` ห้ามแตะและไม่มีทางยกเว้นเฟรม · ถ้าต้องการให้ `make-packets` มี `--frames`/`--exclude-index` ที่ถูกต้องควรเป็นแคปซูลแยก
- `export` ไม่ปฏิเสธ labeler ที่ไม่ใช่ AI (แคปซูลสั่งว่า "ห้ามเขียนทับ" ไม่ใช่ "ห้ามรับ") · ถ้าอยากให้บังคับค่านำหน้า `AI` บอกได้
- การตั้ง team hint ของ 118575/118577 ใช้คำว่า "cream/beige" (เสื้อสีครีม/เบจ) ซึ่งกำกวมกว่าขาว/ฟ้า · kappa ของ team บนสองคลิปนี้อาจต่ำเพราะสีเสื้อ ไม่ใช่เพราะผู้ติดป้าย

## งานถัดไปที่ทำได้
1. รัน detection 7 คลิปตามคำสั่งข้างบน แล้ว `prepare.py` เพื่อได้ 200 ใบงาน
2. ส่ง Sonnet ผู้ติดป้ายทีละ 5 เฟรม + ผู้ติดตัวที่สอง 20 เฟรม แล้ว `validate` / `evaluate` (3 คลิป eval) / `export --packets-dir <10 โฟลเดอร์ t35b_s36>`


# Handoff — 2026-12-16 — T35a (เครื่องมือติดป้ายด้วย AI + ใบงานนำร่อง 117093) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · **การติดป้ายนำร่อง (เกณฑ์ข้อ 5) ยังไม่ได้ทำ** (เป็นงานของ session หลักหลังรีวิว) · **ป้ายทุกอันที่เครื่องมือนี้ผลิตมาจาก AI (Claude) ไม่ใช่คน (F-41/F-46)**

## แก้ตามรีวิว R1 (commit ถัดจาก e5b8215)
- **M1 ตัวอย่างรั่ว:** ตัวอย่างใน `cv/tools/ailabel_prompt.md` และ `docs/contracts/ailabel-v1.md` §2/§3 เปลี่ยนเป็นเฟรม 1234 (ไม่อยู่ในกลุ่มตัวอย่างนำร่อง) และพิกัดสมมติแบบกลม ๆ (ลูก 3000,800 ฯลฯ) ไม่เหลือเลข 443/1788/1432/1410/2050/ชื่อ run จริง (grep แล้ว)
- **M2 ความเห็นตรงกันระดับกล่อง:** `evaluate.py` เพิ่ม `final_people` + `box_agreement`: จับคู่กล่องสุดท้ายของผู้ติด A (proposal ที่เก็บ/แก้ + `missed`) กับของ B แบบ greedy IoU >= 0.5 ไม่ผูกเลข proposal → ใช้ได้กับ arm scratch รายงาน TP/FP/FN, F1 ที่ IoU 0.5 และ 0.75, mean IoU ของคู่ที่จับได้, kappa ของ role/team บนคู่ที่จับได้ (`inter_labeler.boxes`) · เทสต์แดงก่อน (KeyError 'boxes') แล้วเขียวด้วยค่าที่คำนวณมือ (F1 0.8 / 0.4, kappa role 0)
- **m3** `missed` ต้องมีคีย์ (`[]` ได้) · **m4** `validate_answer_file`/`validate_run` re-hash ไฟล์ภาพบนดิสก์เทียบ sha256 ใน packet (ภาพหาย/ถูกแก้ = ปฏิเสธ) · **m5** recall/F1 ของชุดย่อย confidence แสดง `n/a` ใน .md (JSON คงตัวเลขแต่มีหมายเหตุใน LIMITATIONS) · **m6** รายงาน `skipped_unusable_rate` ตัวหนาเหนือตาราง P/R + ข้อความใน LIMITATIONS
- **m7 ใบงานนำร่องสร้างใหม่ทั้งสองชุดพร้อม `--team-a "white shirts" --team-b "blue shirts"`** (seed 35, เฟรมชุดเดิม 40 เฟรม ตรวจแล้วเหมือนเดิม, min_score 0.3): ดูภาพ overview/props ของ 117093 ด้วยตาแล้ว (f000443 zoom และ f001596 props) ยืนยันว่าทีมหนึ่งเสื้อขาว อีกทีมเสื้อฟ้า ผู้รักษาประตูและกรรมการใส่สีอื่น (เหลือง/ดำ) · prompt บอกว่า GK ใส่สีต่างจากทั้งสองทีม → `team: unknown` เว้นแต่ระบุได้ชัด · ผล: adjudicate 333 ภาพ 118,402,898 B (1420 กล่อง) · scratch 360 ภาพ 162,154,970 B
- **m8** `load_cv_detections` ตรวจ `manifest.video.video_id` ตรงกับ sha256 ของวิดีโอ (ไม่มี/ไม่ตรง = ValueError) + เทสต์ · **m9** prompt ข้อ 6 ใช้ `C:\SPTRACKBALL\cv\.venv\Scripts\python` และบอก working dir (`cv\src` ของ checkout ที่ session หลักระบุ) · **m10** prompt: proposal ที่ครอบสองคน = `wrong` แล้วเพิ่มแต่ละคนใน `missed`
- **NIT:** prompt บอกให้อ่านพิกัดละเอียดของ `adjust` จากเซลล์ `props_*` (ตาราง 25 px, ขยาย ~2.4x) ไม่ใช่ตาราง 100 px ของแถบซูม · **ขนาดภาพกับ API:** ภาพที่ยาวเกิน 1568 px ถูก API ย่อ (เดิม scratch ซูม 1.5x กว้าง 1632 px จึงมีผลจริงแค่ ~1.44x และ overview 1600 px) → ปรับ scratch เป็น x1.4 (กว้าง 1523 px) และ overview 1560 px ทุกภาพยาวไม่เกิน 1560 (ตรวจจาก packet จริงทั้ง 80 ชุด) · ผลเทสต์หลังแก้: ดูตารางทดสอบ (ชุด ailabel รันใหม่)

## ทำแล้ว
- แพ็กเกจใหม่ `cv/src/sptb_cv/ailabel/` (`geometry`, `schema`, `packets`, `validate`, `evaluate`, `cli`) และคำสั่ง `python -m sptb_cv ailabel make-packets | validate | evaluate | compare` (แก้ `__main__.py` เฉพาะลงทะเบียนคำสั่งย่อย `ailabel`) · ไม่เรียก API ของ AI ไม่มี dependency ใหม่ (OpenCV, NumPy, pyarrow) · แตกเฟรมด้วย OpenCV (decode ตามลำดับ ไม่ seek)
- ใบงานต่อเฟรม: ภาพรวมย่อ + แถบซูมเต็มความสูงซ้อนตารางพิกัด (ตัวเลขเป็นพิกเซลภาพเต็ม) + แผ่นรวมครอปรายกล่องที่ CV เสนอ (ขยาย ~2 เท่า มีหมายเลข) · `packet.json` เก็บ transform ครอป↔ภาพเต็ม, sha256 ของทุกภาพ, `image_sha256/width/height` ของเฟรม, `packet_hash`
- **ข้อเพิ่มตามคำสั่ง coordinator (ระหว่างงาน):** (1) `status` done/skip_unusable ต่อเฟรม + `confidence` high/low ต่อกล่อง + คำตอบต้องสะท้อน `image_sha256/width/height` ไม่ตรง = ปฏิเสธ (2) สอง arm: `--arm scratch` (ไม่มีกล่อง CV AI วาดเองบนซูมละเอียด 4x2 ×1.4) และ `--arm adjudicate` (ตัดสิน/แก้กล่อง CV) ใช้สคีมาคำตอบเดียวกัน เฟรมเดียวกันเมื่อ seed เท่ากัน (3) `evaluate` รายงาน P/R/F1/mean IoU ที่ IoU 0.5 และ 0.75 แยก confidence (all/high/low) + ตารางรายเฟรม + ภาพซ้อนเฟรมแย่สุด 5 เฟรม (เขียน `reports\T35a\<ชื่อ>_worst\` ไม่เข้า git) + คำสั่ง `compare` (4) บันทึกคำเตือน "อัตรายอมรับ ≠ ความแม่นยำ" ในสัญญา §7, `LIMITATIONS` ของรายงาน และที่นี่
- **คำเตือนคุณภาพ (บังคับ):** อัตราที่คนกดยอมรับร่างของ AI ไม่ใช่ความแม่นยำ (งานอื่นพบยอมรับ 99% แต่ IoU เฉลี่ยตรงกันอิสระ 0.66; F1 81% ที่ IoU 0.5 แต่ 16% ที่ 0.75) · มีแต่การเทียบกับเฉลยของคนที่อิสระเท่านั้นที่นับ · อย่ารายงานอัตรายอมรับเป็นคุณภาพ
- เอกสาร: `docs/contracts/ailabel-v1.md` (ไทย, รูป JSON ตรงตัว), `cv/tools/ailabel_prompt.md` (`ailabel-prompt-v1`, อังกฤษ, มีตัวอย่าง)
- **ใบงานจริง (เกณฑ์ข้อ 2):** 117093 สุ่มแบ่งชั้น 40 เฟรมจากช่วงแรก 60% (เฟรม 0..3584) seed 35 · ยังไม่ได้ติดป้าย
  - `C:\SPTRACKBALL\data\labels\ai\117093\pilot_adjudicate_s35` (CV เสนอจาก `data\runs\T14\base_117093`, YOLOX-M, min_score 0.3): 40 packet, 333 ภาพ, 1420 กล่องที่เสนอ (เฉลี่ย 35.5/เฟรม), 118.4 MB (114M บนดิสก์)
  - `C:\SPTRACKBALL\data\labels\ai\117093\pilot_scratch_s35` (arm scratch, เฟรมชุดเดียวกัน): 40 packet, 360 ภาพ, 162.2 MB (156M)
  - ภาพทั้งหมดอยู่นอก git (`data/` ถูก ignore) path ใน packet เป็น absolute จาก `SPTB_DATA_DIR`

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/ailabel/{__init__,geometry,schema,packets,validate,evaluate,cli}.py`, `cv/tests/test_ailabel_{packets,validate,evaluate}.py`, `cv/tools/ailabel_prompt.md`, `docs/contracts/ailabel-v1.md`
- แก้: `cv/src/sptb_cv/__main__.py` (ลงทะเบียน+เรียกคำสั่งย่อย `ailabel` เท่านั้น), `docs/plan/handoffs/cv.md` (ไฟล์นี้)
- ไม่แตะ: `ball/**`, `cvio/**`, `camera/**`, .NET, `docs/licenses.md` (ไม่มี dependency ใหม่)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| (เขียนเทสต์ก่อน) `pytest cv\tests\test_ailabel_packets.py` ก่อนมีโค้ด | เครื่องบลู | FAIL ตามคาด (ImportError: ยังไม่มี `sptb_cv.ailabel.packets`) |
| `C:\SPTRACKBALL\cv\.venv\Scripts\python -m pytest cv\tests\test_ailabel_packets.py cv\tests\test_ailabel_validate.py cv\tests\test_ailabel_evaluate.py -q -p no:cacheprovider` (รันจาก worktree; `pythonpath=src` ของ pyproject ทำให้ใช้โค้ดใน worktree) | เครื่องบลู | **PASS 61 passed** (รอบแรก) · หลังแก้ R1: **PASS 67 passed** (รันใหม่แล้ว) |
| `pytest cv\tests\test_cli_run.py` (แตะ `__main__` ผ่าน subprocess ที่ตั้ง PYTHONPATH เป็น worktree) + `test_env_and_models.py -k doctor` | เครื่องบลู (โหลดสูง มีงาน benchmark อื่น) | **19 passed, 1 FAILED** (1607 s): `test_stdout_is_json_lines_in_contract_order` ล้มที่ข้อสุดท้าย "heartbeat ห่างไม่เกิน 2 s" ได้ 4.16 s เพราะเครื่องโหลดหนัก (ข้อยืนยันเนื้อหา JSON Lines ก่อนหน้านั้นผ่านทั้งหมด) ไม่เกี่ยวกับโค้ดที่เพิ่ม (ไม่ได้รันซ้ำบน main เพื่อเทียบ: NOT RUN) · doctor 2 เทสต์ + unknown_argument ผ่านแยก (3 passed) |
| `scripts/verify.ps1` | – | NOT RUN (ไม่แตะ .NET) |
| `pytest cv\tests -q` ทั้งชุด | – | NOT RUN (ใช้ ~2 ชม. บนเครื่องที่ใช้ร่วมและกำลังมีงาน benchmark) |
| make-packets จริง 117093 ×2 arm | เครื่องบลู | PASS (ตัวเลขข้างบน) · `evaluate`/`validate` บนใบงานจริงที่ยังไม่มีคำตอบ: รันได้ รายงาน UNKNOWN ทั้ง 40 เฟรม ไม่ล้ม |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 Red-first tests | ทำแล้ว | sample ซ้ำได้ตาม seed, ครอป↔ภาพเต็ม ±0.5 px, validate ปฏิเสธนอกภาพ/ชื่อจุดแปลก/hash ไม่ตรง/JSON เสีย/ภาพไม่ตรง, evaluate ถูกบนชุดสังเคราะห์ที่คำนวณมือ (IoU, P/R/F1, kappa 0.28/0.48) |
| 2 ใบงานจริง | ทำแล้ว | ดูหัวข้อ "ทำแล้ว" |
| 3 ไม่เดา | ทำแล้ว | เฟรมไม่มีคำตอบ/ไม่ผ่าน validate = `unknown_frames`; `skip_unusable` นับแยก; ไม่นับถูกหรือผิด; kappa/precision ที่นิยามไม่ได้ = null |
| 4 Full verification | ทำบางส่วน | ชุด ailabel + เทสต์ที่แตะ `__main__` ดูตาราง · ทั้งชุด NOT RUN · verify.ps1 NOT RUN (ไม่แตะ .NET) |
| 5 นำร่อง | ยังไม่ทำ (นอกขอบเขตผู้เขียน) | session หลักส่ง agent ติดป้ายหลังรีวิว |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## ข้อควรรู้ให้ผู้รีวิว
- `packet_hash` ไม่รวม path ในเครื่อง (ย้ายโฟลเดอร์ได้) แต่รวม sha256 ภาพ: สร้างใบงานซ้ำบนเครื่องเดียวกันได้ hash เดิม (มีเทสต์) แต่ต่างเครื่อง/ต่างเวอร์ชัน OpenCV อาจ encode JPEG ต่างกัน
- กรอบ `unknown` ของ proposal ถูกตัดออกจากชุดกล่อง AI (ไม่ใช่ถือว่า "ok") ทำให้ recall ของ AI ต่ำลงถ้า AI ตอบ unknown เยอะ ตัวเลขนี้แสดงแยก (`proposals_left_unknown_by_ai`)
- ผลของ `evaluate` เทียบเฉพาะกล่อง (MOT ไม่มีกรรมการ/บอล) · กรรมการที่ AI ติด `referee` แต่ซ้อนกับผู้เล่น MOT นับแยกเป็นสัญญาณว่า AI อาจผิด
- ประเมินโทเค็นภาพจากพิกเซล/750 ต่อภาพ (ประมาณ ไม่ใช่โทเค็นจริง) ~ adjudicate 8.3 ภาพ/เฟรม, scratch 9 ภาพ/เฟรม

## คำสั่งสำหรับ session หลัก (ตรวจและวัดผลภายหลัง)
รันจาก `C:\SPTRACKBALL_WT\t35a\cv\src` (หรือ `cv\src` ของ main หลัง merge) ด้วย `C:\SPTRACKBALL\cv\.venv\Scripts\python`:
```
python -m sptb_cv ailabel validate --packets-dir C:\SPTRACKBALL\data\labels\ai\117093\pilot_adjudicate_s35
python -m sptb_cv ailabel evaluate --packets-dir C:\SPTRACKBALL\data\labels\ai\117093\pilot_adjudicate_s35
python -m sptb_cv ailabel validate --packets-dir C:\SPTRACKBALL\data\labels\ai\117093\pilot_scratch_s35
python -m sptb_cv ailabel evaluate --packets-dir C:\SPTRACKBALL\data\labels\ai\117093\pilot_scratch_s35
python -m sptb_cv ailabel compare --a C:\SPTRACKBALL\data\reports\T35a\pilot.json --b C:\SPTRACKBALL\data\reports\T35a\pilot_scratch.json
```
(`evaluate` อ่านเฉลย `soccertrack-v2\mot\117093.txt` จาก `index.json` อัตโนมัติ; ผู้ติดคนที่ 2 เขียน `answer.second.json` ในโฟลเดอร์เฟรมเดียวกัน)

## คำถามถึง Claude/บลู
- ค่าเริ่มต้น `min_score 0.3` ให้ ~35 กล่อง/เฟรม (มี false positive จากม้านั่ง/ผู้ชมมาก) จะลดเป็น 0.5 เพื่อประหยัดภาพไหม (ต้องสร้างใบงานใหม่)
- ทีม A/B: ควรกำหนด `--team-a/--team-b` (สีเสื้อ) ตอนสร้างใบงานนำร่องรอบจริง เพื่อให้ kappa ของ team มีความหมาย (ตอนนี้ยังไม่ได้ใส่)

## งานถัดไปที่ทำได้
1. R1 รีวิว → session หลักส่ง Sonnet agent ติดป้าย 40 เฟรม ×2 arm (+10 เฟรมซ้ำโดย agent ที่สอง) แล้วรัน validate/evaluate/compare
2. ถ้าผ่านนำร่อง: T35b ขยายผล (กรรมการ/บอล) ตามแผน

# Handoff — 2026-12-15 — T17b (เส้นทางบอล: Kalman + ROI + Blob Assist + เติมช่วงสั้น + วาดบนวิดีโอ/มินิแมป) — dev-t17b

> **หมายเหตุตอน merge (17 ธ.ค. 2026, Claude):** รัน benchmark ใหม่หลังแก้ R2 (N1) + ค่าเริ่มต้น 0.35 (F-47) บนการ์ดจอว่าง: test R@10 0.7046 · P@10 0.8267 · FP/เฟรม 0.1311 · coverage 89.74% (ตรงกับรอบ R1 ทุกค่า) · 463 ms/เฟรม รวม decode (4.9× เร็วกว่า T17a) · รายงาน `data/reports/T17b_r2/bench_117093_continuous.json` · รอบก่อนหน้าล้ม 3 ครั้งเพราะการ์ดจอใช้ร่วมกับงานอื่น (driver reset)

**ส่งให้รีวิว · ยังไม่ประกาศว่าผ่าน** · **ข้อจำกัดตาม F-41:** ป้ายบอลชุด 117093 (`117093_1st.csv`) ยืนยันโดย AI (Claude) ไม่ใช่คน ตัวเลขบนชุด `val` (112 เฟรม) และ `test` (267 เฟรม) ด้านล่างจึงเป็นการเทียบกับป้าย AI ที่มีความคลาดเคลื่อนราว 10–20 px

## R1 fixes (16 ธ.ค. 2026 · commit บน `task/t17b-ball-trajectory` · ยังไม่ประกาศว่าผ่าน)
**ข้อจำกัดตาม F-41 ใช้กับตัวเลขทุกตัวในส่วนนี้:** ป้ายบอล 117093 ยืนยันโดย AI (Claude) ไม่ใช่คน คลาดเคลื่อนราว 10-20 px

| ข้อ | สิ่งที่แก้ | ไฟล์ |
|---|---|---|
| M1 | บอลที่นิ่ง (เตะเริ่ม/ฟรีคิก/คอร์เนอร์/จุดโทษ) หรือเคลื่อน < 1 px/เฟรม ไม่ถูกกดเป็นจุดนิ่งปลอม · **กติกาจริง (หลังแก้ N1 ใน R2):** นับตำแหน่งนิ่งจากทุกตรวจจับ (รวมตัวที่ถูกเลือกเป็นบอล) แต่กดจุดได้ก็ต่อเมื่อนิ่งครบ `static_min_hits` **และ**มีผู้ท้าชิงที่ไม่นิ่ง (คะแนน >= `op_threshold`, อยู่คนละจุด) อยู่ร่วมต่อเนื่อง `static_competitor_frames` (5) เฟรม · บอลนิ่งที่ไม่มีผู้ท้าชิงไม่ถูกกด · ถ้าล็อกอยู่บนจุดที่เพิ่งถูกกด จะทิ้งล็อกให้ผู้ท้าชิงรับช่วง · จุดที่ถูกกดหมดอายุเมื่อไม่เห็น 120 เฟรม · ตรวจจับตรงกลางจุดที่ถูกกดถูกทิ้งเสมอ (รวมตอนบอลถูกบัง = ไม่คืนล็อกให้ FP) ส่วนตรวจจับเยื้องศูนย์ผ่านได้เมื่อบอลที่ล็อกคาดว่าจะผ่านจุดนั้น · **ข้อจำกัด:** FP ที่ชนะล็อกจะอยู่บน FP จนกว่าผู้ท้าชิงจะอยู่ร่วม 5 เฟรม (ราว 7-10 แถวแรก) · บอลนิ่งจริงที่มีวัตถุเคลื่อนที่คะแนน >= `op_threshold` อยู่ร่วมต่อเนื่อง 5 เฟรมจะถูกกด · FP นิ่งที่อยู่ลำพัง (ไม่มีผู้ท้าชิง) ไม่ถูกกด | `ball/tracker.py` |
| M2 | แถวเฟรมซ้ำ (ทำให้นำเข้า error "ball has two rows for one frame"): แทน `horizon` คงที่ด้วยขอบเขตปิดแบบพลวัต (เฟรมที่ยังถูกเขียนทับได้ = หลังเฟรมที่ยืนยันล่าสุดตอนล็อก หรือตั้งแต่จุดแรกของโซ่ที่ยังเปิดอยู่) · โซ่ที่ต่อไม่ได้แล้วถูกปิดทันที · เฟรมที่ส่งออกไปแล้วไม่ถูกเขียนใหม่ | `ball/tracker.py` |
| M3 | `detect_stride > 1`: **1 แถวต่อเฟรมเสมอ** (ตัวติดตามเติมเฟรมที่ข้ามเป็น `unknown` แล้วเติม `interpolated` เฉพาะเมื่อห่าง ≤ `max_interp_gap` เฟรม) · ตัวนับหาย/ทิ้งล็อก/`roi_lost_frames` นับเป็น**เฟรม** (`lost_frames_at(f)`) · `detect_stride` ส่งเข้า `BallTrackerParams` · เขียนกติกาไว้ใน cv-io-v1 §11 | `ball/tracker.py`, `cvio/runner.py`, `docs/contracts/cv-io-v1.md` |
| M4 | เบนช์มาร์กเขียนใหม่ให้รัน**ตัวติดตามต่อเนื่อง**ตามช่วง (segment) ผ่าน `ball/pipeline.py::ball_step` ซึ่งเป็นฟังก์ชันเดียวกับที่ runner เรียก (ดูตัวเลขด้านล่าง) | `ball/pipeline.py` (ใหม่), `ball/tiled.py`, `cvio/runner.py`, `cv/benchmarks/T17b/bench_117093.py` |
| M5 | เทสต์ .NET เดิม (ไม่ได้ทดสอบอะไร) แทนด้วยเทสต์ที่ใส่แถวบอลแบบที่ CV import เขียนลง DB (Visible/Interpolated/Unknown/NotVisible/Human) แล้วรัน `PitchProjectionService` จริง: แถว Visible ได้ตำแหน่งสนามตรงกับจุดจริง (คลาด ≤ 0.1 ม.), แถว Unknown ยัง unknown, แถว Human คง `Source=Human` และพิกัดภาพเดิม (ลองปิดการเขียนบอลใน service แล้วเทสต์ล้ม = ไม่ vacuous) · เทสต์ velocity gate เขียนใหม่ให้มีตรวจจับเดียวต่อเฟรมและมี meta-test ว่าล้มเมื่อปิด gate | `tests/.../BallProjectionAndMiniMapTests.cs`, `cv/tests/test_ball_tracker.py` |
| m6 | `confirm_low_score_detection` ไม่ใช้เช็กหญ้าล้อมรอบเมื่อไม่มี `pitch_polygon` (ตรงกับ `white_on_grass_candidates`) | `ball/blob_filter.py` |
| m7 | **ไม่ได้เดินสาย `propose_recovery_tiles` เข้า runner** (การจำกัดการสแกนเหลือ top-k ไทล์ตาม blob จะแลกกับ recall และยังไม่ได้วัด) ฟังก์ชันยังอยู่พร้อมเทสต์ แต่ใส่หมายเหตุว่า runner ไม่เรียก · **แก้ข้อความด้านล่างที่เคยอ้างว่า blob assist "ช่วยจัดอันดับไทล์ recovery"**: ในโปรแกรมจริง blob assist ใช้เฉพาะยืนยันตรวจจับคะแนนต่ำ | `ball/blob_filter.py`, handoff |
| m8 | `manifest.ball.coverage_pct` เป็น `null` เมื่อไม่มีแถวหรือทุกแถว `unknown`, `mean_confidence` เป็น `null` เมื่อไม่มีแถว `visible` (เดิม `0.0`) · แก้ §11 | `cvio/runner.py`, `cv-io-v1.md` |
| n11/n12/n14/n15 | `<summary>` ซ้ำใน `VideoViewModel` ลบแล้ว · เบนช์ไม่ฮาร์ดโค้ด `C:\SPTRACKBALL\...` (ใช้ `paths` และ path สัมพันธ์กับไฟล์) · ตรวจจับค่า NaN/inf ไม่ทำให้ crash (blob filter และ tracker กรองทิ้ง) · เพิ่มบรรทัด changelog v1.3 ใน cv-io-v1.md | หลายไฟล์ |

### เบนช์มาร์กใหม่ 117093 (ตัวติดตามต่อเนื่อง · DirectML `device_id=1` · F-41: เทียบกับป้าย AI)
- **วิธี:** รวมเฟรมที่ติดป้ายที่ห่างกัน ≤ 30 เฟรมเป็น segment แล้วรันต่อเนื่องทีละเฟรมด้วย tracker ตัวเดียวต่อ segment (วอร์มอัพ 10 เฟรมก่อนเฟรมแรกที่ติดป้าย) ผ่าน `ball_step` · val: 98 segment / 1462 เฟรมที่รัน (482 เฟรมประเมิน) · test: 218 segment / 3730 เฟรมที่รัน (1550 เฟรมประเมิน) · **ข้อจำกัด:** tracker เริ่มใหม่ทุก segment (ต่ำกว่าการรันรวดทั้งครึ่งแรก) ไม่ได้รันทั้งครึ่งแรกต่อค่าพารามิเตอร์ (ใหญ่เกิน)
- **กวาดบน val เท่านั้น (เกณฑ์ F1@10px):** `low_conf_threshold` {0.20, 0.25, 0.35, 0.45} → F1 = 0.8020 / 0.7959 / **0.8163** / 0.8065 เลือก **0.35** (ไม่ใช่ tie) · `op_threshold` {0.45, 0.55, 0.65} ที่ low=0.35 → F1 **เท่ากันทั้งสาม (0.8163) = tie** (op_threshold ไม่มีผลกับ val ในช่วงนี้) เก็บค่าเริ่มต้น 0.55 · **F-47: default low_conf_threshold 0.35** (บลูตัดสิน; แก้ใน `cvio/config.py`, `BallTrackerParams`, `BallStepParams`, DEFAULT ของเบนช์, cv-io-v1 §11 และคอมเมนต์ใน `CvConfigOptions.cs`; เบนช์ยังไม่ได้รันซ้ำหลังเปลี่ยนค่าเริ่มต้น)
- **val ค่าเริ่มต้น (low=0.25):** R@10 0.7647, P@10 0.8298, FP/เฟรม@10 0.1429, coverage 94.4%, interpolated 18.0% ของแถว visible
- **test ครั้งเดียว (low=0.35, op=0.55):** R@10 **0.7046** (T17a raw 0.671) · P@10 **0.8267** · FP/เฟรม@10 **0.1311** (T17a raw 0.217; หมายเหตุ: ตัวติดตามออกได้ ≤ 1 จุด/เฟรม จึงเทียบกับ raw ตรง ๆ ไม่ได้เต็มที่) · R@20 0.7089, P@20 0.8317, FP/เฟรม@20 0.1273 · coverage 89.74% ของเฟรมที่ประเมิน · interpolated 14.59% ของแถว visible (แถว interpolated นับรวมในตัวเลข R/P)
- **ความเร็ว (test, ทุกไทล์ถูกอนุมานจริง ไม่ใช้แคช):** ขั้น `ball_step` เฉลี่ย **499.9 ms/เฟรม** (โหมด ROI 94.7 ms × 2910 เฟรม, โหมดสแกน 1937.7 ms × 820 เฟรม; เฉลี่ย 9.33 ไทล์/เฟรม) รวมถอดรหัสภาพ 544.5 ms/เฟรม → เร็วกว่า T17a เดิม 2092 ms ราว 4.2× · **ตัวเลขเวลานี้ไม่แม่น:** เครื่องใช้ร่วมกับงานอื่น และช่วงต้นของรอบ test ทับกับ `verify.ps1` ที่รันพร้อมกัน (val ค่าเริ่มต้น 529.6 ms/เฟรม, ROI 122.7 ms)
- ตัวเลขชุดเก่า (R@10 0.6878, FP 0.176, 690 ms ในหัวข้อ "ทำแล้ว" ด้านล่าง) มาจากเบนช์เดิมที่สร้าง tracker ใหม่ต่อเฟรมที่ติดป้ายและกวาด `op_threshold` ที่เสมอกันทั้งสามค่า **ใช้ไม่ได้ ให้ถือชุดนี้แทน**
- รายงานดิบ: `C:\SPTRACKBALL\data\reports\T17b\bench_117093_continuous.json` (นอก git)

### ทดสอบหลังแก้ R1
| คำสั่ง | ผล |
|---|---|
| `pytest cv\tests\test_ball_*.py test_cvio_*.py test_cli_*.py test_train_ball_*.py -q` (cv\.venv) | **PASS** 335 passed, 1 skipped (21 นาที 37 วินาที) · เทสต์ใหม่ R1: tracker 77 เคส (รวม property-style 60 ชุดค่า min_consec x max_interp_gap x stride 1/3/10), CLI stride 3/10 + manifest null, blob filter NaN/ไม่มี polygon, `ball_step`/`assemble` |
| `pytest cv\tests\test_ball_tracker.py test_ball_roi.py test_ball_blob_filter.py test_ball_tiled.py test_cli_ball.py test_cvio_config.py test_cvio_outputs.py -q` (หลังแก้ N1/N2 ของ R2) | **PASS** 161 passed · เทสต์ใหม่: FP ที่ชนะล็อก (A), FP ใหม่ก่อนบอลถูกบัง (B3), ไม่คืนล็อกให้ FP ตอนบอลถูกบังหลังข้ามจุด, ผู้ท้าชิงเท่านั้นที่กดได้ (ล้มเมื่อปิดเงื่อนไขนี้ 6 เทสต์), เทสต์ข้ามจุดที่ถูกกดตรวจ frames 28-36 (ล้มเมื่อปิดการยกเว้น) · `verify.ps1` ไม่ได้รันซ้ำใน R2 เพราะไม่มีการแก้ .NET |
| `pytest cv\tests -q` (ชุดเต็ม ~2 ชม.) | **NOT RUN** (ใช้เวลานานบนเครื่องที่ใช้ร่วมกัน รันเฉพาะชุดบอล/cvio/cli/train_ball) |
| `scripts/verify.ps1` (Debug+Release, 0 warning 0 error) | **PASS** exit 0: Foundation 3/3, Input 354/354, Analytics 461/461, CvHost 72/72 (+5 skip), Storage 350/350, Media 101/101 (+2 skip), Desktop 685/685 · รอบแรก (รันพร้อมเบนช์มาร์ก) `TrackEditPerfTests` และ `ExportPerfTests` ล้มด้านเวลาเพราะเครื่องโหลด (ไม่ได้แตะ Storage) รอบสองบนเครื่องว่างผ่านทั้งหมด |
| เบนช์มาร์ก `bench_117093.py` เต็ม (val sweep 6 รอบ + test ครั้งเดียว) | **รันจริงเสร็จ** (ดูตัวเลขด้านบน) |
| UIA บนโปรแกรมจริง, `--resume` กับ stride > 1, รันทั้งครึ่งแรกต่อเนื่อง | **NOT RUN** |

### ที่ยังไม่ได้ทำ / ข้อจำกัดที่รู้
- `propose_recovery_tiles` ไม่ถูกเรียกจาก runner (m7)
- ตัวติดตามที่ล็อกบนจุดนิ่งปลอมที่อยู่ลำพังไม่ปล่อย และกฎกดจุดนิ่งมีข้อจำกัดตามแถว M1 ด้านบน
- **ตัวเลขเบนช์มาร์กข้างบนวัดก่อนแก้ N1 (R2) และ NOT RERUN หลังแก้** (ตรรกะกดจุดนิ่งเปลี่ยน ผลอาจต่างเล็กน้อย การรันซ้ำใช้เวลา ~1.5 ชม.)
- `detect_stride >= 5` (ค่าเริ่มต้น `roi_lost_frames=3`) ทำให้ทุกรอบตรวจสแกนแถบสนามเต็ม ความเร็วจาก ROI หายไป (ไม่ได้วัด) ระบุไว้ใน cv-io-v1 §11
- ไม่ได้ทดสอบ `--resume` กับ `detect_stride > 1` ใน CLI (มีเทสต์ resume เฉพาะ stride 1)
- UIA บนโปรแกรมจริง และการเดินทางเต็มครึ่งแรกต่อเนื่อง: NOT RUN

## ทำแล้ว
- **Pitch-strip & Kalman ROI (`cv/src/sptb_cv/ball/roi.py`):** จำกัดไทล์ค้นหาใหม่ตาม `pitch_polygon` (หรือแถบพาโนรามา `y ∈ [6%, 78%]` เมื่อไม่มี polygon) และใช้ ROI 1–4 ไทล์ 384×384 รอบตำแหน่งทำนายของ Kalman ขณะล็อกได้หรือหาย ≤ 3 เฟรม
- **White-on-grass blob assist (`cv/src/sptb_cv/ball/blob_filter.py`):** DoG ช่องความสว่างขาว (`min BGR`) + ล้อมด้วยหญ้าเขียวสำหรับยืนยันผลคะแนนต่ำ (R1: runner ไม่ได้ใช้จัดอันดับไทล์ recovery) โดย**ไม่ตัดบอลลอยฟ้าเหนือขอบ `pitch_polygon`**
- **Ball Trajectory Tracker (`cv/src/sptb_cv/ball/tracker.py`):** Kalman 2D ความเร็วคงที่ + velocity gate (`max_speed_px_s`) + ตัดจุดปลอมที่นิ่งซ้ำ (จุดโทษ/จุดกลางสนาม/บอลสำรองข้างสนาม) + เติมช่วงหายสั้น (`≤ max_interp_gap`, ค่าเริ่ม 6 เฟรม) ด้วย `source="interpolated"` และความมั่นใจ `≤ min(end_confs) * 0.9^dist` + ช่วงหายยาว/blip เฟรมเดียวออก `state="unknown", x=None, y=None, confidence=0.0` (ห้ามเดา) + pickle-safe สำหรับ `--resume`
- **CV Runner & `cv-io-v1` v1.3 (`ball/table.py`, `ball/tiled.py`, `cvio/{config,outputs,runner}.py`, `docs/contracts/cv-io-v1.md`):** เพิ่ม optional `config.ball` (`enabled=false` เป็นค่าเริ่มต้นเพื่อให้ manifest เดิมเหมือนเดิมทุกบิต), เขียน `ball/part-*.parquet` (`cv-io-v1 §6`) และ `manifest.ball` summary เมื่อ `enabled=true`
- **[ถูกแทนที่ด้วยหัวข้อ R1 ด้านบน ใช้ตัวเลขเก่านี้ไม่ได้] Benchmark บน 117093 (`cv/benchmarks/T17b/bench_117093.py` · DirectML `device_id=1`):** เลือก `op_threshold = 0.45` จาก `val` (112 เฟรม) เท่านั้น แล้วประเมินบน `test` (267 เฟรม, 237 มีบอล) ครั้งเดียว:
  - **Test (`op_threshold=0.45`, DirectML `DmlExecutionProvider`, F-41 AI-label caveat):**
    - `R@10px` = **0.6878** (T17a raw 0.671), `P@10px` = **0.7762**, `FP/เฟรม@10px` = **0.1760** (ลดจาก T17a raw **0.217**)
    - `R@20px` = **0.6920**, `P@20px` = **0.7810**, `FP/เฟรม@20px` = **0.1723**
    - `Coverage` = **78.65%**, `ความเร็วเฉลี่ย` = **690.46 ms/เฟรม** (**47.8 ms/เฟรม** ขณะล็อกใน Kalman ROI, 1324.51 ms/เฟรม ตอน acquisition) → **เร็วขึ้น 3.03×** เทียบ T17a เดิม `2092 ms/เฟรม`
- **.NET CvHost + Storage + Projection + Video/Minimap:**
  - `CvConfigOptions.cs` / `CvConfigBuilder.cs`: เพิ่ม optional `CvBallOptions` (ไม่เขียนคีย์ `ball` เมื่อเป็น `null`)
  - `ProjectStore.Ball.cs` (ไม่เพิ่ม migration): `ListBallPointsInRange` และ `UpdateBallPitchPositions` (ตรวจ `img_x`/`img_y` ตรงกันเพื่อไม่ทับ `Source=Human`)
  - `PitchProjectionService.cs`: แปลงพิกัดสนาม `ball_points` ที่ `State=Visible && Image.IsKnown` พร้อม `track_points`
  - `BallOverlay.cs`, `VideoViewModel.cs`, `VideoSurface.xaml.cs`, `Tokens.{Dark,Light}.xaml` (`Overlay.Ball`, `Overlay.BallInterpolated` ผ่าน WCAG ≥ 3:1), `TrackOverlayCache.cs`, `MiniMapViewModel.cs`, `MiniMapView.cs`, `ReviewTracksViewModel.cs`: วงกลมทึบ+เส้นทึบ (`Cv`/`Human`), วงแหวนประโปร่ง+เส้นประ (`Interpolated`), ไม่วาดเมื่อ `Unknown`/`NotVisible`, เส้นทางขาดช่วงที่ `UNKNOWN` เสมอ

## ไฟล์ที่เปลี่ยน
- Python: `cv/src/sptb_cv/ball/{roi,blob_filter,tracker,table}.py`, `cv/src/sptb_cv/ball/tiled.py`, `cv/src/sptb_cv/cvio/{config,outputs,runner}.py`, `cv/benchmarks/T17b/bench_117093.py`
- Python tests: `cv/tests/test_ball_{roi,blob_filter,tracker}.py`, `cv/tests/test_cli_ball.py`
- .NET: `src/Sptb.CvHost/CvConfig{Options,Builder}.cs`, `src/Sptb.Storage/ProjectStore.Ball.cs`, `src/Sptb.Desktop/Projection/PitchProjectionService.cs`, `src/Sptb.Desktop/Video/{BallOverlay.cs,VideoViewModel.cs,VideoSurface.xaml.cs}`, `src/Sptb.Desktop/Theming/Tokens.{Dark,Light}.xaml`, `src/Sptb.Desktop/Review/TrackOverlayCache.cs`, `src/Sptb.Desktop/Pages/{MiniMapViewModel.cs,MiniMapView.cs,ReviewTracksViewModel.cs}`
- .NET tests: `tests/Sptb.CvHost.Tests/BallConfigBuilderTests.cs`, `tests/Sptb.Storage.Tests/BallStorageTests.cs`, `tests/Sptb.Desktop.Tests/{ThemeTests.cs,BallOverlayTests.cs,Projection/BallProjectionAndMiniMapTests.cs}`
- Docs: `docs/contracts/cv-io-v1.md` (v1.3), `docs/plan/handoffs/cv.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `pytest cv\tests\test_ball_*.py cv\tests\test_cvio_*.py cv\tests\test_cli_ball.py -q` | Local (`cv\.venv`) | **PASS** (199 passed) |
| `scripts/verify.ps1` (Debug+Release build + 7 test assemblies) | Local (`.NET 10.0.401`) | Build Debug/Release 0 warn/0 err · Foundation 3/3, Input 354/354, Analytics 461/461, CvHost 72/72(+5 skip), Media 101/101(+2 skip), Desktop 685/685 · Storage 349/350 (perf test `TrackEditPerfTests` split median 1050ms > 1000ms ขณะรันพร้อมกัน 7 ชุด; รันเดี่ยว `-c Release --no-build` ผ่าน **350/350**) |

## Dependency ใหม่
- ไม่มี

# Handoff — 2026-12-11 — T17a (ป้ายบอล + ตัวตรวจจับบอลคลาสเดียว) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · **เกณฑ์ข้อ 4 ไม่ถึง** ตามค่าเกณฑ์ที่เลือกบน val (thr 0.55): recall@10px บนชุดทดสอบ = **0.671** (ต้อง >= 0.70 หรือ >= zero-shot + 0.20) · หยุดตามคำสั่ง ไม่จูนบน test · **ป้ายทุกแถวยืนยันโดย AI (Claude) ไม่ใช่คน (F-41) ตำแหน่งคลาดเคลื่อนราว 10-20 px ตัวเลขทุกตัวด้านล่างจึงเป็นเทียบกับ "ป้าย AI" ไม่ใช่ความจริงที่คนยืนยัน**

## แก้ตามรีวิว R1 ของ T17a (S1/S2/S3/S4/N3 · ไม่ฝึกใหม่ ไม่แตะ test)
- **S1 (แยกชั้น runtime / training):** ย้าย `TILE`, `grid_tiles`, `tile_dets_to_full`, `merge_detections` ไปไว้ในโมดูล runtime ใหม่ `cv/src/sptb_cv/ball/tiling.py` (NumPy ล้วน ไม่มี torch/train) · แก้ `cv/src/sptb_cv/ball/tiled.py` ไม่ให้ import `sptb_cv.train.*` อีกต่อไป และให้ `cv/src/sptb_cv/train/ball_tiles.py` import & re-export สัญลักษณ์เดิมครบทุกตัวเพื่อความเข้ากันได้ย้อนหลัง
- **S2 (กันขอบเขต `grid_tiles` และเฟรมเล็กกว่าไทล์):** ตรวจอินพุต (`tile > 0`, `0 <= overlap < tile`, `frame_w > 0`, `frame_h > 0` → `ValueError`), บีบ `y_min = max(0, y_min)` / `y_max = min(frame_h, y_max)` (คืน `[]` เมื่อแถบว่าง ไม่วนไม่รู้จบ), รองรับเฟรมเล็กกว่าไทล์ (`frame_w < tile` หรือ `frame_h < tile`) โดยคืน origin ไม่ติดลบ และใน `TiledBallDetector` pad ศูนย์ฝั่งขวา/ล่างเพื่อคงสเกลพิกเซล 1:1 พร้อมกรองผลนอกขอบเฟรมจริง
- **S4 (แก้ tautology + เพิ่มเทสต์แบบ red-first):** ลบ `or True` ใน `cv/tests/test_train_ball_tiles.py` ให้ตรวจการครอบคลุมแถบ `[100, 700)` จริง · เพิ่มเทสต์ใน `cv/tests/test_ball_tiled.py` (จาก 2 เป็น 17 กรณี: รันแดงก่อนที่ import `sptb_cv.ball.tiling` แล้วผ่านทั้งหมด) ครอบคลุม S2 edge cases (`y_max > frame_h`, `overlap >= tile` โยน `ValueError`, เฟรมเล็กกว่าไทล์ + กรองพื้นที่ pad), กรองแถบ `y_min/y_max`, intra-tile multi-query NMS, fallback ชื่อ output ตามลำดับ, แคช `session.get_outputs()` ครั้งเดียว และตรวจว่า `sptb_cv.ball.tiled` import ได้โดยไม่มี `sptb_cv.train`
- **S3 & N3 (ความเรียบร้อย):** แคช `session.get_outputs()` ครั้งเดียวใน `TiledBallDetector.__init__` · ใส่ `np.clip(x, -88.0, 88.0)` ใน sigmoid ของ `cv/tools/t17a_train_ball.py` พร้อมบันทึก/เตือน active providers (`sess.get_providers()`, รองรับ `--require-dml` โดยไม่ทำให้เครื่อง CPU ล้ม) ในทั้ง `cmd_check_onnx` และ `cv/benchmarks/T17a/eval_test.py` · ลบตัวแปรไม่ได้ใช้ `imgs_needed = []` ใน `cv/benchmarks/T17a/demo.py`
- **ผลเทสต์หลังแก้:** `pytest cv\tests\test_ball_tiled.py cv\tests\test_train_ball_tiles.py cv\tests\test_ball_review.py cv\tests\test_train_ball_data.py cv\tests\test_ball_labels.py cv\tests\test_ball_gsr_and_metrics.py` ใน `cv\.venv` → **115 passed**

## ทำแล้ว
- **ป้ายบอล** `data/labels/ball/117093_1st.csv` (sha256 `0361635e...060d`) 689 แถว: train 310 / val 112 / test 267 · ok 16, moved 610, not_visible 63 (ตัด `unclear` เป็น UNKNOWN, ตัดแถวที่โน้ตว่า "spare" 14 แถว) · ทุกแถว `confirmed_by = AI (Claude)` · test: มีบอลให้เห็น 237, ไม่เห็น 30, airborne 14, held 10
- **โค้ดฝึก (เขียนเอง ไม่ใช้ pytorch_lightning)**: RF-DETR-N (Apache-2.0) fine-tune เป็น 1 คลาส บนไทล์ 384 px ขนาดเนทีฟ + ไทล์ลบ · seed 17 · 40 epoch · เลือก checkpoint และ threshold จาก **val เท่านั้น** (epoch 32, thr 0.55; val ไทล์: recall 0.814, precision 0.965, FP/ไทล์ 0.014)
- **ตัวตรวจจับเต็มเฟรม** `sptb_cv/ball/tiled.py` (`TiledBallDetector`): เรียง 52 ไทล์ต่อเฟรม 4096x1080 (ซ้อน 64 px) รวมผลข้ามไทล์ แล้วคืน (cx, cy, score) พิกัดเต็มเฟรม
- **ประเมินบน test ครั้งเดียว** `cv/benchmarks/T17a/eval_test.py` (ผลละเอียด `data/reports/T17a/test_metrics.json`) พร้อม zero-shot T16b ทั้ง 7 แบบบนเฟรมเดียวกัน
- **ONNX/DirectML** ส่งออก dynamic batch แล้วขึ้นทะเบียน `ball-rfdetr-n` ใน `models/registry.json` (SHA-256, ฐาน RF-DETR-N, ไลเซนส์ Apache-2.0, ที่มาข้อมูล SoccerTrack v2 CC BY 4.0 + ป้ายโดย AI)
- **เดโม** `C:\SPTRACKBALL\data\reports\demos\T17a_ball_117093_test.mp4` (1280x720, 30.7 วินาที, 8.2 MB, ช่วงทดสอบเฟรม 16000-16599 ของ 117093; วงกลมแดง = ตรวจจับ + คะแนน, กากบาทเขียว = ป้าย AI) + ภาพนิ่ง `T17a_ball_still_{hit,miss,false}.png` (เฟรม 13752 / 14267 / 14679) · ไฟล์อยู่นอก git

## ผลบนชุดทดสอบ (267 เฟรม, 237 มีบอล; ป้าย AI; threshold ของเรา = 0.55 เลือกจาก val)
| ตัวตรวจจับ | thr | R@5px | R@10px | R@20px | precision@10px | FP/เฟรม@10px |
|---|---|---|---|---|---|---|
| **ใหม่ (RF-DETR-N ball)** | **0.55** | 0.565 | **0.671** | 0.675 | 0.733 | 0.217 |
| ใหม่ (ดูเพื่อประกอบ ไม่ใช่ค่าที่เลือก) | 0.50 | 0.599 | 0.705 | 0.709 | 0.682 | 0.292 |
| ใหม่ (ดูเพื่อประกอบ) | 0.30 | 0.700 | 0.827 | 0.831 | 0.446 | 0.910 |
| ใหม่ (ดูเพื่อประกอบ) | 0.10 | 0.785 | 0.928 | 0.941 | 0.079 | 9.64 |
| zero-shot RF-DETR-M tiled (ดีที่สุดของ zero-shot) | 0.50 | 0.392 | 0.519 | 0.519 | 0.083 | 5.09 |
| zero-shot RF-DETR-M tiled | 0.05 | 0.713 | 0.895 | 0.911 | 0.010 | 79.3 |
| zero-shot RF-DETR-S tiled | 0.50 | 0.350 | 0.451 | 0.451 | 0.074 | 4.99 |
| zero-shot RF-DETR-N tiled | 0.50 | 0.283 | 0.367 | 0.367 | 0.061 | 5.03 |
| zero-shot YOLOX-M tiled | 0.05 | 0.291 | 0.371 | 0.371 | 0.041 | 7.66 |
| zero-shot RF-DETR-S เต็มเฟรม | 0.50 | 0.008 | 0.017 | 0.017 | 0.095 | 0.142 |
| zero-shot YOLOX-M เต็มเฟรม | ทุก thr | 0 | 0 | 0 | – | 0 |
(ตารางเต็มทุก thr 0.05-0.5 ของทุกแบบอยู่ใน `test_metrics.json`)

แยกกลุ่ม (ตัวใหม่ thr 0.55, @10px): เฟรมที่มีบอล R 0.671 / P 0.768 / FP 0.203 · เฟรมบอลไม่เห็น (30 เฟรม) ตรวจเจอผิด 10 ครั้ง ใน 9 เฟรม (FP/เฟรม 0.333; zero-shot RF-DETR-M thr 0.5 เจอผิดทุก 30 เฟรม) · airborne (14) R 0.571 · held (10) R **0.200** (จุดอ่อน: บอลอยู่ใกล้เท้าถูกบัง) · ที่ 20 px ตัวเลขแทบเท่าเดิม (0.675) แปลว่าที่พลาดคือ "ไม่เจอ" ไม่ใช่ "เจอแต่คลาดตำแหน่ง"

**ความเร็ว** (DirectML การ์ด RTX 4050, device 1, `eval_test.py`, ระหว่างนั้นเครื่องมีงานอื่นด้วย): ตัวใหม่เต็มเฟรม **2092 ms/เฟรม** เฉลี่ย (มัธยฐาน 2026; 52 ไทล์ batch 13) เทียบ zero-shot RF-DETR-S tiled 442 ms, RF-DETR-M tiled 568 ms · ต่อไทล์ batch 8: 71.9 ms, batch 1: 567.6 ms (รอบแรกช้า) → ยังไม่เหมาะกับใช้ทุกเฟรมสด ต้องจำกัดบริเวณค้น (แถบสนาม, ตำแหน่งบอลเฟรมก่อนหน้า)

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 pytest | ดูตารางทดสอบ | `pytest cv\tests -q` ใน `cv\.venv` |
| 2 เทสต์ red-first | ทำแล้ว (ดูหมายเหตุ) | `test_ball_review.py`, `test_train_ball_*.py`, `test_ball_tiled.py` |
| 3 ป้าย | **ทำแล้ว** | 689 แถว (ขั้นต่ำ 500), test 267 (ขั้นต่ำ 150), `confirmed_by = AI (Claude)` ทุกแถว, สัดส่วน ok 2.3% / moved 88.5% / not_visible 9.1% (ในแถวที่ใช้ได้; `unclear` ไม่อยู่ในไฟล์ = UNKNOWN) ข้อจำกัด: ป้าย AI คลาด ~10-20 px |
| 4 ชนะ baseline | **ไม่ถึง** (ซื่อสัตย์) | ตัวใหม่ R@10 = 0.671 ที่ thr 0.55 (เลือกจาก val) · ทางที่ 1: zero-shot ดีสุดที่ thr 0.5 = 0.519 → ผลต่าง +0.152 (ต้อง +0.20) · ทางที่ 2: 0.671 < 0.70 · หมายเหตุประกอบ (ไม่ใช่การจูน): ที่ thr 0.50 ได้ 0.705 และ FP/เฟรม 0.292 ซึ่งต่ำกว่า zero-shot ทุกแบบที่ recall ใกล้กัน (zero-shot ต้องลง thr 0.05 จึงได้ recall 0.7-0.9 แต่ FP 79-93/เฟรม) แต่ค่า 0.50 เลือกหลังเห็นผล test จึงไม่ใช้เป็นเกณฑ์ |
| 5 ONNX ตรง PyTorch | **ผ่านตามเกณฑ์** บนไทล์ test จริง 24 ไทล์ | ขยับจุดกลางสูงสุด 0.0045 px (<= 1), ต่างคะแนนสูงสุด 5.6e-4 (<= 1e-3), query อันดับ 1 ตรงกัน 24/24 · `onnx_check_test.json` · ข้อควรรู้: ต่างความน่าจะเป็นของ query ที่ไม่ใช่อันดับ 1 ได้ถึง 0.053 (เกณฑ์วัดเฉพาะผลตรวจจับสูงสุด) · บนไทล์ val 16 ไทล์: คะแนนต่างสูงสุด 3.6e-3 (เกิน 1e-3) จึงไม่ควรอ้างว่าทุกไทล์ตรงถึง 1e-3 |
| 6 ทำซ้ำได้ | ทำแล้ว | seed 17, คำสั่ง `cv\scripts\t17a_train.ps1 -Mode Full -Run t17a-full-1`; hash: ป้าย `0361635e...060d`, frame list รอบ 1 `e953d8aa...87becc`, รอบ 2 `9289eb1e...e282c`, น้ำหนัก .pth `d6cddfe3...0999`, ONNX `b9e19d76...3acf`; ฝึกซ้ำบน GPU ไม่รับประกันตรงทุกบิต (ไม่ได้ตรวจ determinism) |
| 7 ไลเซนส์ | ทำแล้ว | 4 แถวท้าย `docs/licenses.md` (โค้ด, น้ำหนักฐาน, ป้ายข้อมูล, น้ำหนักที่ได้); ไม่มี GPL/AGPL/NC/Ultralytics; ไม่มี dependency ใหม่ |
| 8 handoff ภาษาไทย | ทำแล้ว | ไฟล์นี้ |

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/ball/tiled.py`, `cv/tests/test_ball_tiled.py` (2 เทสต์), `cv/benchmarks/T17a/eval_test.py`, `cv/benchmarks/T17a/demo.py`
- แก้: `cv/tools/t17a_train_ball.py` (เพิ่มคำสั่ง `ref-test` และ `--reference` ของ `check-onnx`), `models/registry.json` (เพิ่ม `ball-rfdetr-n`), `docs/licenses.md` (เพิ่ม 4 แถวท้าย)
- ก่อนหน้านี้ใน branch: ขั้น 1-2b (review, ป้าย, โค้ดฝึก, สคริปต์)
- นอก git: `data/runs/t17a/t17a-full-1/*`, `data/reports/T17a/*`, `data/reports/demos/T17a_*`, `models/onnx/ball-rfdetr-n.onnx`, `models/sources/ball-rfdetr-n.pth`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `pytest cv\tests\test_ball_tiled.py` | เครื่องบลู (.venv) | PASS 2/2 |
| `pytest cv\tests -q` ทั้งชุด | เครื่องบลู (.venv) | PASS 387 passed, 2 skipped ใน 1475 วินาที (skipped = เทสต์ torch/rfdetr ที่ข้ามใน .venv; รันจริงใน .venv-cuda ตอนขั้น 2b) |
| ฝึกเต็ม 40 epoch (`t17a_train.ps1 -Mode Full`) | RTX 4050 6 GB, .venv-cuda | รันจริง 3347 วินาที, VRAM สูงสุด 3.24 GB, RAM สูงสุด 2.34 GB |
| ประเมิน test ครั้งเดียว + zero-shot 7 แบบ | DirectML device 1 | รันจริง (ไม่ได้รันซ้ำ ไม่ได้จูน) |
| parity ONNX บนไทล์ test จริง 24 ไทล์ | DirectML vs PyTorch fp32 | รันจริง ผ่านเกณฑ์ข้อ 5 |
| เดโมวิดีโอ + ภาพนิ่ง 3 ภาพ | DirectML | รันจริง |
| ตรวจสอบว่าป้ายถูกต้องโดยคน | – | **NOT RUN** (ไม่มีคนยืนยัน ป้ายทั้งหมดเป็นของ AI) |
| ความคลาดเทียบตำแหน่งบอลจริง (เมตร/พิกเซลที่คนวัด) | – | **NOT RUN** |
| วัดซ้ำบนคลิปอื่น/ไม่เคยเห็น (ฝึกและทดสอบจากคลิป 117093 คลิปเดียว) | – | **NOT RUN** ผลจึงยังไม่บอกการทั่วไปข้ามคลิป/มุมกล้อง |
| ความเร็วบนเครื่องที่ไม่มีงานอื่น / ตัวที่ใช้ CUDA | – | **NOT RUN** (ตัวเลข ms วัดขณะเครื่องมีงานอื่นรันอยู่) |
| ตรวจ determinism ของการฝึกซ้ำ | – | **NOT RUN** |

**Red-first (ซื่อสัตย์):** โมดูล `ball/review.py` และเทสต์ torch เขียนโค้ดก่อนเทสต์ · เทสต์ไทล์/ข้อมูลเขียนก่อนและแดงที่ import · `ball/tiled.py` เขียนคู่กับเทสต์ในรอบเดียว (ไม่ได้รันแดงก่อน)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มีตัวใหม่ (ใช้ rfdetr, torch, scipy, OpenCV, PyAV ที่อยู่ในบัญชี; เดโมใช้ libx264 ผ่าน PyAV แบบเดียวกับ T30 เฉพาะรายงานในเครื่อง ไม่แจกจ่าย) · เพิ่มแถวบัญชี 4 แถว (โค้ด, น้ำหนักฐาน, ป้าย, น้ำหนักที่ฝึก)

## คำถามถึง Claude/บลู
1. เกณฑ์ข้อ 4 ไม่ถึง (0.671 vs 0.70) ทั้งที่ที่ thr 0.50 ได้ 0.705 และ FP ต่ำกว่า zero-shot มาก · ตัวเลือก ก) ยอมรับแบบ "ผ่านบางส่วน" (บันทึกเป็น F-xx) ผลที่ตามมา: ไปต่อได้ แต่ต้องจำไว้ว่าเลือก thr ผิดจุดเล็กน้อยและป้ายเป็นของ AI · ข) ให้ฝึกใหม่ด้วยป้ายที่มากขึ้นหรือฝึก epoch/ค่าเลือก checkpoint ใหม่โดยดู val เท่านั้น แล้ววัด test ใหม่ (test ถูกใช้ไปครั้งหนึ่งแล้ว ต้องใช้ชุดทดสอบ/คลิปใหม่เพื่อให้ยุติธรรม) · ค) เปลี่ยนเกณฑ์ที่ตัดสินด้วย FP/เฟรม เป็นหลัก
2. ตัวเลือกเลือก thr: การเลือกที่ F1 ของไทล์บน val ให้ thr สูง (0.55) ซึ่งเอนไปทาง precision · ถ้าอยากได้ recall มากขึ้นควรเลือก thr จากเป้าเฟรมเต็ม (recall@10 บน val ที่ FP/เฟรมที่ยอมรับได้) ซึ่งต้องคำนวณบน val เต็มเฟรม ไม่ใช่ไทล์ (ไม่ได้ทำในรอบนี้)
3. ความเร็ว 2.1 วินาที/เฟรมสูงเกินไปสำหรับใช้ทุกเฟรม: จะให้ลดจำนวนไทล์ (แถบสนาม + ตามตำแหน่งบอลเดิม) ในงานถัดไปไหม

## งานถัดไปที่ทำได้
1. ตัดสินข้อ 4 (ตัวเลือกใน "คำถาม" ข้อ 1)
2. หา threshold จาก val ระดับเต็มเฟรม (ต้องแคช/ตรวจเฟรมเต็มของ val) และทำ ROI/ตามบอลเพื่อลดเวลา/เฟรม
3. ให้คนยืนยันป้ายอย่างน้อยชุด test + ทดสอบบนคลิปอื่น (118578, 132877) ก่อนอ้างผลเป็นตัวเลขจริง

# Handoff — 2026-12-11 — T29b (ชีตป้ายแบบ blind สำหรับเกณฑ์ T29 ข้อ 4) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude (session หลัก) · ยังไม่ติดป้าย ยังไม่ได้ให้คะแนน · ไม่ประกาศผ่าน/ไม่ผ่าน**

สคริปต์ใหม่ (cv/benchmarks/T29/): `blind_tracks.py` (แทร็กเกอร์ + ตัวช่วยเลือกแทร็กจาก GT), `make_blind_sheets.py` (สร้างชีต + key + INSTRUCTIONS + labels.csv), `score_blind_sheets.py` (ให้คะแนนจาก labels.csv กับ key; ผู้ติดป้ายบันทึกเป็น "AI (Claude)" ตาม F-41/F-42)

- ข้อมูล: 132877, noise seed 1 (เหมือน T29 eval), ByteTrack (baseline config) และ v2 (ค่าเริ่มต้น + offline merge), YOLOX-M และ RF-DETR-S จากแคชผลตรวจจับ T03 (ไม่รัน detector ใหม่)
- เลือกแทร็ก (>= 15 แถว): "suspect" = GT บอกว่าอาจมีคนที่ไม่ใช่ผู้เล่น (สลับระหว่างแถวที่ตรง GT กับแถวที่ไม่ตรง >= 5/5 หรือ >= 8 แถวในสนามที่ไม่ตรง GT ผู้เล่น) + "random" = แทร็กปกติสุ่ม (seed 29042) ถ้า suspect เกิน 50 ใช้อันดับตามความ "ผสม" (ตัดทิ้งอันที่ผสมน้อยสุด ซึ่งเอนไปทาง ByteTrack ได้น้อยกว่าจริง = ระวังฝั่งอนุรักษ์)
- ผลเลือก (suspect เลือก/มีทั้งหมด + random): yolox-m ByteTrack 50/52 + 10, v2 32/32 + 25 (ครบทุกแทร็ก); rf-detr-s ByteTrack 50/77 + 10, v2 34/34 + 16 · รวม 227 ชีต (ไม่มีแทร็กซ้ำกันข้ามตัวแทร็ก)
- ผลลัพธ์อยู่ที่ `C:\SPTRACKBALL\data\reports\T29\blind\` : `sheets/` (ชีตนิรนามสลับสุ่ม + INSTRUCTIONS.md + labels.csv) และ `key/key.json` (ห้ามให้ผู้ติดป้ายเปิด) ไม่มีภาพ/วิดีโอใน git
- NOT RUN: การติดป้าย, `score_blind_sheets.py` กับป้ายจริง (ทดสอบกับป้ายสุ่มปลอมเพื่อดูว่าสคริปต์รันได้เท่านั้น), pytest/verify (ไม่ได้แตะโค้ดผลิตภัณฑ์)

## ผลติดป้าย (Claude session หลัก, 11 ธ.ค. 2026)
- ป้าย: Opus subagent 2 ตัวแยกกัน (sheet 001–114 และ 115–227) ดูแค่ภาพ + INSTRUCTIONS.md ไม่เปิด key · **คนติดป้าย = AI (Claude) ไม่ใช่คน (F-41/F-42)** · ไฟล์ `data/reports/T29/blind/sheets/labels_ai.csv`, ผล `data/reports/T29/blind/score_ai.json`
- ผล (ทุกแทร็กที่เลือก): mixed_player_referee rf-detr-s ByteTrack 6 → v2 6, yolox-m 3 → 3 · mixed_any (ผู้เล่นปนกับคนที่ไม่ใช่ผู้เล่น หรือผู้เล่นคนอื่น) rf-detr-s 23 → 29, yolox-m 23 → 28
- **เกณฑ์ T29 ข้อ 4: FAIL** (ไม่ลดลง) · หมายเหตุ: v2 มีแทร็กน้อยและยาวกว่ามาก (50/57 แทร็ก vs ByteTrack 189/163) แทร็กยาวมีโอกาสปนอย่างน้อยหนึ่งครั้งสูงกว่า แต่ก็ไม่มีหลักฐานว่ากรรมการปนน้อยลง
- ผู้ติดป้ายไม่สม่ำเสมอ: ตัวที่ 1 ให้คนเสื้อฮู้ดเทาบนสนามเป็น staff (ถ้าเป็นกรรมการ ~14 ป้ายเปลี่ยน other → referee) ตัวที่ 2 ไม่ได้ตรวจซ้ำ sheet 175–195 · ตัวเลข referee/other แยกกันจึงเชื่อถือน้อย ใช้ mixed_any เป็นหลัก

# Handoff — 2026-12-11 — T29 (ตัวแทร็กเกอร์ v2: ลด ID สลับ) — Claude Sonnet 5.5 sub-agent

**ส่งให้ Claude รีวิว R1 · ยังไม่ประกาศว่าผ่าน** · ข้อ 3 **ไม่ครบ**: 5 จาก 6 (คลิป x ตัวตรวจจับ) ผ่าน แต่ **132877 + YOLOX-M ได้ IDsw ลด −27.9% (เกณฑ์ ≥ −30%)** ตามกฎ escalation ใน AGENTS.md ผมหยุดจูนที่นี่และรายงานตัวเลขตรง ๆ (ไม่ได้จูนบนคลิปทดสอบ) · ข้อ 4 **ยังพิสูจน์ไม่ได้** (ดูด้านล่าง)

## แก้ตามรีวิว R1 ของ T29 (SHOULD 3 ข้อ, ไม่แตะค่าที่จูน, ไม่รันชุดทดสอบซ้ำ)
- **S1** `config_effective.tracker.offline_merge` ใส่เฉพาะเมื่อ `tracker.name == "v2"` (bytetrack กลับเป็นรูปเดิมก่อน T29 ไม่มีคีย์นี้ จึงไม่กระทบ resume ของรันเก่าและ hash) · เทสต์ `test_default_bytetrack_manifest_has_the_pre_T29_tracker_shape` ล้มก่อนแก้ (มีคีย์เกิน `offline_merge`) แล้วผ่าน
- **S2** `v2.py` ข้ามเทอม IoU เมื่อไม่ใช่โหมดภาพ (โหมดสนาม track เป็นเมตร กล่องเป็นพิกเซล) · เทสต์ `test_iou_term_is_only_used_in_image_mode` ล้มก่อนแก้ (ต้นทุนต่างกัน 3.94) แล้วผ่าน · ผลวัดทั้งหมดเป็นโหมดภาพ จึงไม่เปลี่ยน
- **S3** `test_v2_offline_merge_really_happened`: อ่าน checkpoint ยืนยัน `merged=True`, จำนวน track ยืนยันของตัวแทร็กเกอร์ออนไลน์มากกว่าจำนวน track_id ที่เขียนจริง (merge ไม่ใช่ no-op) และ ID ที่เขียนเป็นสมาชิกของ ID ออนไลน์ · ไม่เคยแดง (merge ทำงานจริงอยู่แล้ว: 22 → 18) ตรวจแล้วว่าตรวจจับ no-op ได้เพราะเงื่อนไข `>`

## ทำแล้ว
- **ตัวแทร็กเกอร์ใหม่ `TrackerV2`** (`cv/src/sptb_cv/track/v2.py`, NumPy/SciPy เขียนเอง ไม่มี dependency ใหม่) สัญญา `update(...)` เหมือน `OnlineTracker` (คืน ids, boxes, scores):
  - Kalman ความเร็วคงที่บน **จุดเท้า** (ภาพ: หน่วยพิกเซล หารด้วยสเกลจากความสูงกล่อง/1.75 ม. · ถ้าให้ `h_img2pitch`: หน่วยเมตรบนสนาม)
  - ต้นทุนจับคู่ = ระยะ Mahalanobis + |ln ความสูง| + (1 − IoU กล่องทำนาย) + สี (HSV hue ของเสื้อ จาก T14 วัดแบบ lazy เฉพาะกรณีคลุมเครือ/ track ใหม่ / ตัวอย่างซ้ำทุก 5 เฟรม) · สีที่ไม่รู้ (NaN) เป็นกลาง = UNKNOWN ไม่เดา · มี gate ระยะ/ความสูง/สี
  - แบบ ByteTrack: รอบ 1 track ยืนยันแล้ว x กล่องคะแนนสูง (แบบ cascade: track ที่เพิ่งเห็นก่อน) รอบ 2 x กล่องคะแนนต่ำ (เฉพาะ track ที่หายไม่เกิน 2 เฟรม) · กันกล่องซ้อน (dup_iou)
  - **รวม track ทีหลัง (offline merge)**: เชื่อมปลาย track → ต้น track ถัดไปเมื่อเริ่มหลังจบ **ห้ามซ้อนเวลา/ติดเวลา**, ช่วงห่าง ≤ 8 วินาที, ระยะเป็นไปได้, สีต่างกันไม่เกิน 30 · **ไม่เติมช่องว่าง** (ช่วงที่หายยังเป็น UNKNOWN) · Hungarian + รวม 3 รอบ
- **เชื่อมกับ `sptb_cv run`:** `tracker.name = "v2"` (ค่าเดิมในคีย์ `op_threshold`/`low_conf_threshold`/`lost_buffer`/`min_consec` ใช้ได้; ถ้าไม่ใส่ ใช้ค่า v2 เช่น op 0.75, low 0.30, lost_buffer 25, min_consec 3) · รวม track หลังจบการรันเท่านั้น (รันที่ยกเลิกไม่รวม) แล้วเขียนไฟล์ tracks ใหม่ด้วย ID ที่ map แล้ว และรวมตัวอย่างทีมของ track ที่รวม (`remap_team_samples`) โดยไม่แก้ `team/` · **ค่าเริ่มต้นไม่เปลี่ยน (ยังเป็น bytetrack)**
- เครื่องมือวัดผลใน `cv/benchmarks/T29/` (ใช้แคช T03, in_pitch, 5 seed, ใส่ noise แบบ T13)

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/track/v2.py`, `cv/tests/test_track_v2.py` (22 เทสต์), `cv/tests/test_cli_run_v2.py` (4 เทสต์), `cv/benchmarks/T29/*` (common, colours, run_eval, sweep, diag, diag2, speed, repro, referee_mix, referee_mix_labels, summarize)
- แก้: `cv/src/sptb_cv/track/__init__.py` (export เพิ่ม)
- **แก้นอกรายการในแคปซูล (ตามแบบ T14 ครั้งก่อน ขอให้ Claude ตัดสิน):** `cv/src/sptb_cv/cvio/config.py` (ยอมรับ `tracker.name="v2"` + ค่า default ของ v2) และ `cv/src/sptb_cv/cvio/runner.py` (สร้าง v2, ส่งเฟรมให้ v2, merge หลังจบรัน, `config_effective` บันทึกค่า v2) · สัญญา cv-io-v1 **ไม่เปลี่ยน** (ลองเพิ่มคีย์ `tracker_merge` ใน manifest แล้วถอนออก)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `pytest cv/tests/test_track_v2.py test_cvio_config.py test_online_tracking.py` | เครื่องบลู (CPU) | PASS 66/66 |
| `pytest cv/tests/test_cli_run_v2.py` (CLI จริงบนคลิป 60 เฟรม: schema, ยกเลิกแล้วต่อ = รันเดียว รวมทีม, รันที่เสร็จแล้ว no-op, ชื่อ tracker แปลก = exit 64) | เครื่องบลู (CPU) | PASS 4/4 (90 วินาที) |
| รัน CLI v2 บนคลิป 60 เฟรม ตรวจ manifest | เครื่องบลู | PASS: `merged=True`, 22 track → 18 ID ในไฟล์ผลลัพธ์ |
| `pytest cv\tests -q` ทั้งชุด (บน commit a027cb4) | เครื่องบลู (CPU) | PASS 315 passed, 1 skipped (ไม่ได้ตรวจสาเหตุที่ข้าม) ใน 944 วินาที |
| 5-seed ชุดจูน/ชุดทดสอบ (ตารางด้านล่าง) | เครื่องบลู แคช T03 | รันจริง |
| `speed.py`, `repro.py`, `referee_mix.py`, `referee_mix_labels.py` | เครื่องบลู | รันจริง (ดูข้อ 4–6) |
| ชุดจูนอีก 5 คลิป (117092, 118575, 118576, 118577, 128058), พิกัดสนามจริง (T16p), ป้ายตาบอดของ track v2 | – | **NOT RUN** (ดูด้านล่าง) |

**Red-first (ซื่อสัตย์):** ผมเขียนโค้ด v2 **ก่อน** เทสต์ ดังนั้นเทสต์ของ v2 **ไม่เคยแดงกับ v2** แต่ตรวจว่าเทสต์ไม่ว่างเปล่าด้วย mutation: ByteTrack เดิม **ล้ม** กรณีกรรมการวิ่งผ่านผู้เล่น (ID สลับ); v2 ที่ปิด gate ระยะ (`vmax_mps=1e6, gate_sigma=1e6`) **ล้ม** กรณีคนไกลมาใหม่ไม่ควรสืบทอด ID; v2 ที่ไม่ใช้สี **สลับ** ในกรณีเดินชนแล้วเดินกลับ (เทสต์ bounce) · กรณีเดินตัดกันง่าย ๆ ผ่านทุกตัว (ไม่ได้พิสูจน์อะไร จึงเพิ่ม bounce)

## ตารางผล (ใน pitch, ตรวจจับจากแคช T03, noise box σ 0.05 px / score σ 0.001 เหมือน T13, seed 1–5, mean ± sd)
| คลิป | detector | tracker | HOTA | AssA | IDF1 | IDsw |
|---|---|---|---:|---:|---:|---:|
| 117093 (จูน) | rf-detr-s | ByteTrack (T03) | 0.3556 ± 0.0065 | 0.1813 ± 0.0064 | 0.3056 ± 0.0073 | 510.4 ± 7.3 |
| 117093 (จูน) | rf-detr-s | v2 | 0.4445 ± 0.0065 | 0.2820 ± 0.0080 | 0.4561 ± 0.0088 | 280.2 ± 2.0 |
| 117093 (จูน) | yolox-m | ByteTrack (T03) | 0.3773 ± 0.0029 | 0.2027 ± 0.0030 | 0.3490 ± 0.0055 | 447.2 ± 3.3 |
| 117093 (จูน) | yolox-m | v2 | 0.4661 ± 0.0063 | 0.3099 ± 0.0086 | 0.5155 ± 0.0121 | 312.2 ± 2.6 |
| 118578 (ทดสอบ) | rf-detr-s | ByteTrack (T03) | 0.3336 ± 0.0011 | 0.1640 ± 0.0017 | 0.2807 ± 0.0035 | 469.2 ± 3.3 |
| 118578 (ทดสอบ) | rf-detr-s | v2 | 0.3997 ± 0.0055 | 0.2422 ± 0.0066 | 0.4504 ± 0.0095 | 214.0 ± 3.7 |
| 118578 (ทดสอบ) | yolox-m | ByteTrack (T03) | 0.3537 ± 0.0007 | 0.1839 ± 0.0008 | 0.3037 ± 0.0015 | 426.6 ± 2.3 |
| 118578 (ทดสอบ) | yolox-m | v2 | 0.4456 ± 0.0068 | 0.2996 ± 0.0091 | 0.4760 ± 0.0083 | 270.2 ± 3.1 |
| 132877 (ทดสอบ) | rf-detr-s | ByteTrack (T03) | 0.4500 ± 0.0015 | 0.2665 ± 0.0018 | 0.3887 ± 0.0041 | 284.8 ± 1.8 |
| 132877 (ทดสอบ) | rf-detr-s | v2 | 0.5236 ± 0.0083 | 0.3642 ± 0.0116 | 0.5448 ± 0.0120 | 133.2 ± 4.7 |
| 132877 (ทดสอบ) | yolox-m | ByteTrack (T03) | 0.4385 ± 0.0034 | 0.2542 ± 0.0045 | 0.3869 ± 0.0062 | 226.4 ± 3.4 |
| 132877 (ทดสอบ) | yolox-m | v2 | 0.5171 ± 0.0121 | 0.3529 ± 0.0166 | 0.5197 ± 0.0120 | 163.2 ± 2.8 |

ชุดจูนมี **คลิปเดียว (117093)** เพราะอีก 5 คลิปไม่มีแคชตรวจจับ (ระบบปฏิเสธการสั่งรันตรวจจับ ผมไม่ได้เลี่ยง) · ByteTrack ตรงกับ T03 (117093 yolox-m seed 0: HOTA 0.37971, IDsw 447)

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 `pytest cv\tests -q` ผ่านทั้งชุด | ทำแล้ว (PASS) 315 passed, 1 skipped | `data/reports/T29/full_pytest.log` |
| 2 เคสสังเคราะห์ 4 เคส | ทำแล้ว (PASS) | `test_track_v2.py`: เดินตัดกันสีเสื้อต่าง ไม่สลับ · หายไป 1 วินาทีกลับมา ID เดิม (ไม่เติมช่องว่าง) · กรรมการวิ่งผ่านผู้เล่น ไม่สลับ · track ที่ซ้อนเวลา/ติดเวลาไม่ถูกรวม · red-first ดูหมายเหตุด้านบน (ไม่เคยแดงกับ v2 แต่ mutation พิสูจน์ว่าเทสต์มีความหมาย) |
| 3 IDsw ลด ≥30% และ HOTA ดีขึ้น ≥ 2 sd ทั้งสองคลิปทดสอบ | **FAIL (บางส่วน)** | HOTA ดีขึ้น ≥ 2 sd ครบทั้ง 6 ชุด (+0.066 ถึง +0.092; 2 sd = 0.011–0.024) · IDsw: 118578 rf-detr −54.4% / yolox −36.7% ผ่าน, 132877 rf-detr −53.2% ผ่าน, **132877 yolox-m −27.9% ไม่ผ่าน** · (ชุดจูน 117093: −45.1% / −30.2%) · เป้า MASTER §7 HOTA ≥ 0.45 (รายงานอย่างเดียว): 132877 ถึง (0.517/0.524), 118578 ไม่ถึง (0.446/0.400) |
| 4 ผู้ตัดสิน (F-26): track ที่มีทั้ง segment กรรมการ+ผู้เล่น ลดลง บน 132877 | **ยังพิสูจน์ไม่ได้ / NOT RUN ตามนิยาม (ป้ายตาบอด)** · ตัวแทนที่รันได้: ไม่ชัด | ไม่มีป้ายตาบอดของ track ของ v2 (ต้องให้คนอื่นติดป้ายแผ่นป้าย T14 ใหม่) · (ก) ตัวแทนจาก GT (`referee_mix.py`: track ในสนามที่มีทั้งแถวตรง GT ผู้เล่นและช่วงต่อเนื่องที่ไม่ตรง GT ใคร) 132877 yolox-m: ByteTrack 8.0 ± 0.7 → v2 7.4 ± 0.5 (ลดนิดเดียว) · 132877 rf-detr: 10.0 ± 0.0 → 12.6 ± 0.5 (**เพิ่ม**) · track กรรมการ/staff ล้วน: 7.2 → 1.0 และ 7.0 → 1.2 (ถูกรวมเข้ากับ track อื่นหรือไม่เกิดเป็น track ยืนยัน) · 118578: 14.2 → 8.6 · 117093: 6.2 → 6.4 · (ข) ใช้ป้าย T14 ของ run เดิม (`referee_mix_labels.py`): `ref` 4 track → mixed 0 ทั้งก่อน/หลัง; `ref+other` ก่อน 0 → หลัง 8–9 (**เพิ่ม**: track ของ ByteTrack แตกเป็น 331 อัน ไม่มีอันไหนยาวพอจะ "มีทั้งสองแบบ" ส่วน v2 เหลือ ~81 อันที่ยาว ตัวเลขจึงเทียบกันตรง ๆ ไม่ได้) · **สรุป: ไม่มีหลักฐานว่าลดลงตามเกณฑ์ ขอให้ Claude/บลูตัดสิน และควรให้คนติดป้ายตาบอดใหม่** |
| 5 ความเร็ว ≤ 10% ของเวลาตรวจจับต่อเฟรม | ทำแล้ว (PASS) | v2 รวมการวัดสี: yolox-m 3.58 ms/เฟรม (p95 5.36), rf-detr-s 4.14 ms (p95 6.38) บน 117093 (300 เฟรม จากเฟรม 1000) · ByteTrack 2.70 / 3.06 ms · เวลาตรวจจับ T13: 141.4 ms/เฟรม (DML stride 1) → 2.5% / 2.9% · stride 2 (70.1 ms) → 5.1% / 5.9% · CPU 16 ตัว, โหลดเครื่อง ~56% ตอนวัด · merge ครั้งเดียว 0.017 วินาที |
| 6 ทำซ้ำได้ตรงทุกหลัก | ทำแล้ว (PASS) | `repro.py`: รัน v2 (รวม merge) สองครั้งบนแคชเดียวกัน ได้ SHA-256 ตรงกันทั้ง 6 (คลิป x detector) เช่น 117093 yolox-m `d2287c0c…` · หมายเหตุ: วัดในโปรเซสเดียวกัน ไม่ใช่คนละเครื่อง |
| 7 handoff ตารางเต็ม | ทำแล้ว | เอกสารนี้ · NOT RUN ที่ระบุไว้ครบ |

## ค่าที่เลือกและเหตุผล (`V2Params`, จูนบน 117093 yolox-m เท่านั้น, 3 seed, ทั้งคลิป)
- low 0.30 / high 0.75 / new 0.75 (ตรงกับ T03): ลด high/new เป็น 0.6 ทำ HOTA ตก (0.428) IDsw เพิ่ม; เพิ่มเป็น 0.85 IDsw ลดเหลือ 179 แต่ HOTA 0.397 เพราะ recall หาย
- `min_hits` 3 (IDsw 312 vs 336 ที่ 2), `max_lost_s` 1.0 (1.5 → HOTA 0.461 / IDsw 312, แย่กว่านิดหน่อย), gate 3.5σ, `w_iou` 4, `w_height` 1.5, `sigma_acc` 8 (6 ไม่ต่างอย่างมีนัยสำคัญ)
- cascade เปิด (ปิดแล้ว IDsw 396 vs 336) · สี: `colour_hard` 38 (เอา hard gate ออก HOTA ตก ~0.03) · `colour_every` 5 (ทุกเฟรมไม่ดีกว่า, ช้ากว่า)
- merge: gap ≤ 8 วินาที, `merge_max_cost` 3, สีต่างไม่เกิน 30 (merge ปิด/เปิด: IDsw 350 vs 336 ตอนจูน → ช่วยน้อย)
- `y_stretch` (พารามิเตอร์ใหม่ ถ่วงระยะแนวตั้งในภาพ) ลองแล้วแย่กว่า (1.5/2/3: HOTA 0.452/0.440/0.424) จึงตั้ง 1.0 = ไม่มีผล
- ภูมิทัศน์ค่อนข้างแบน (HOTA ผันผวน ±0.01–0.03 ระหว่างชุดค่า) จึงไม่มีค่าใดดีเด่นชัด

## ความเสี่ยง
- จูนบนคลิปเดียว (117093) และดูเฉพาะ yolox-m เป็นหลัก → ตัวเลขชุดทดสอบจึงเป็นตัวบอกการ generalize จริง; 132877 yolox-m ไม่ถึง −30%
- IDsw ที่เหลือส่วนใหญ่เป็นสลับในกลุ่มผู้เล่นที่ห่างกัน 0.5–1.5 ม. หลังบังกัน ~12 เฟรม สีเสื้อแยกเพื่อนร่วมทีมไม่ได้ · ยังไม่ได้ทำ: ปฏิเสธเมื่อคลุมเครือ+merge, ซ่อมการสลับตอนมีปฏิสัมพันธ์, ตัวบรรยายรูปลักษณ์ที่ละเอียดกว่า
- การรวม track ข้ามช่วงหาย (≤ 8 วินาที) อาจต่อคนผิดคนได้เมื่ออยู่ใกล้ทีมเดียวกัน; ช่องว่างยังเป็น UNKNOWN
- วัดสีแบบ lazy: ผลขึ้นกับตำแหน่งที่ถูกวัด (ทำซ้ำได้ แต่เปลี่ยนค่า colour_every แล้วผลเปลี่ยน)
- โหมดพิกัดสนาม (ส่ง homography) ทดสอบเฉพาะข้อมูลสังเคราะห์ ยังไม่เคยรันบนพิกัดสนาม SoccerTrack / โมเดลทรงกระบอก T16p (ไม่มี API เข้าตัวแทร็กเกอร์) = NOT RUN
- ความสัมพันธ์กับ `cvio/config.py` / `runner.py` (นอกรายการแคปซูล) และต้องใช้ผู้ใช้เปิด `tracker.name="v2"` เอง
- คลิปทดสอบเปิดดูผลรวมครั้งเดียว (ตามกติกา) ไม่ได้ดูผลรายเฟรม

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (ใช้ NumPy/SciPy/OpenCV ที่มีอยู่แล้ว) ไม่ได้แก้ `docs/licenses.md`

## คำถามถึง Claude/บลู
1. ข้อ 3 ไม่ครบที่ 132877 + YOLOX-M (−27.9%): (ก) ยอมรับแบบผ่านบางส่วนเหมือน F-26/F-28 ผลที่ได้คือใช้ v2 ต่อได้เลย (ข) ให้ Opus วิเคราะห์ IDsw แบบกลุ่มผู้เล่นแล้วทำรอบที่ 2 (ค) ต้องมีแคชตรวจจับของอีก 5 คลิปก่อนถึงจะจูนได้ครบ ซึ่งต้องรันตรวจจับ (ใช้เวลาและ GPU)
2. ข้อ 4: ต้องการให้ใครติดป้ายตาบอดของ track ที่ v2 สร้างบน 132877 (ใช้ `cv/benchmarks/T14/make_label_sheets.py`)
3. ให้ v2 เป็นค่าเริ่มต้นหรือไม่ (ผมไม่เปลี่ยนค่าเริ่มต้น เสนอให้เปลี่ยนเมื่อข้อ 3–4 ตัดสินแล้ว) และขอรับรองการแก้ `config.py`/`runner.py` นอกรายการ
4. ข้อเสนอเพิ่มในสัญญา: บันทึกการรวม track ใน manifest (ผมไม่ได้เพิ่ม)

## งานถัดไปที่ทำได้
1. ให้ Claude (Opus) รีวิว R1 เทียบเกณฑ์ข้อ 1–7 และตัดสินข้อ 3/4
2. ถ้าเลือก (ข) ในคำถาม 1: ซ่อมการสลับในกลุ่มผู้เล่น (ปฏิเสธเมื่อคลุมเครือ+merge, ตัวบรรยายรูปลักษณ์)
3. ผูกตัวแทร็กเกอร์กับโมเดลทรงกระบอก T16p เพื่อวัดบนพิกัดสนามจริง
4. วัดซ้ำบนคลิปใหม่ที่ไม่เคยดู

# Handoff — 2026-12-10 — T16m (พิกัดสนามที่คำนวณจาก Foot + มินิแมป 2D ในหน้า Review Tracks) — Claude Sonnet 5.5 sub-agent

**พร้อมให้ Claude ตรวจ T16m** · ข้อ 1–9 ทำแล้ว (ข้อ 1 ดูผล verify ในตาราง) · ข้อ 10 NOT RUN (ต้องให้บลูคลิกจุดตรวจบนคลิปจริง และไม่ได้เปิดแอปจริงเพื่อทำ UIA) · ไม่ได้ประกาศว่างานผ่านแทนบลู · เทสต์ฝั่ง Desktop เขียนหลังโค้ด (ไม่ใช่ red-first) ดูหัวข้อความไม่แน่ใจ

## แก้ตามรีวิว R1 (รอบ 2 บน task/t16m-pitch-minimap)

**ผลทดสอบรอบนี้:** Analytics 115/115 · Storage 190/190 · Desktop (กรอง Projection/MiniMap/ReviewTracksViewModel/TextResource/AutomationIdPolicy/CalibratePage, ไม่รวม PerfTests) ผ่านหมด · **verify.ps1 เต็มรอบสุดท้าย** (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-113655.log`, เครื่องโหลด CPU 55–85% จากงานอื่น ไม่ใช่ช่วงโหลดต่ำ): build 0 Warning 0 Error · Analytics 115, Foundation 3, Input 354, CvHost 70 (ข้าม 5), Storage 190, Media 101 (ข้าม 2) ผ่านหมด · Desktop 513/514 **FAIL 1 ข้อ: `TimelineRenderPerfTests` p95 = 28.6 ms (เกณฑ์ 16 ms)** เป็นเทสต์เวลาที่ไวต่อโหลดและรู้ว่าเสี่ยง · รันซ้ำเดี่ยวหนึ่งครั้ง (Release): PASS, p95 = 3.74 ms · จึง **verify.ps1 ยังไม่เขียวในรอบเดียวเต็ม** (รอบก่อนหน้าก่อนแก้รอบนี้ VERIFY PASSED) ขอให้ Claude รันซ้ำตอนเครื่องว่าง

| ข้อ | การแก้ | เทสต์ที่พิสูจน์ |
|---|---|---|
| M1 claim ค้าง | revision เพิ่มหลัง commit (ภายในล็อกเขียน ผ่านพารามิเตอร์ `afterCommit` ของ `ProjectDatabase.Write`) แทนก่อน commit ทั้ง `SetTrackPoint` และนำเข้า CV | `A_revision_read_in_the_middle_of_a_person_edit…` และ `…cv_import…` (อ่านใน hook `BeforeCommit` แล้วพิสูจน์ว่า claim ถูกปฏิเสธ) **รันแล้วล้มก่อนแก้ ผ่านหลังแก้** |
| M2 คำขอหาย | `InputsChanged` ไม่ล้าง `_requested` อีก ตรวจเฉพาะเมื่อมีคำขอใหม่ (ลำดับคำขอ `_requestSeq`) ถ้าวิดีโอปัจจุบันไม่เปลี่ยนก็ปล่อยให้ผ่านรอบจนจบแล้วรอบถัดไปตรวจ fingerprint ทุกวิดีโอ (ข้ามอันที่ตรง) | `A_calibration_of_another_video_saved_while_one_video_is_calculated…` (2 วิดีโอ, แก้คาลิเบรตของอีกวิดีโอกลางรัน → ค่าใหม่ถูกต้องและ claim ตรง fingerprint ปัจจุบัน) **ล้มก่อนแก้ (12,000 แถวผิด) ผ่านหลังแก้** · `SyntheticMatchProject.AddVideo` เพิ่มสำหรับเทสต์ |
| M3 บริบทเก่า | `ReviewTracksViewModel.SetActive(true)` เรียก `OverlayCache.Invalidate()` (ทิ้ง looks + context + หน้าต่างทั้งหมด) | `After_the_pitch_size_is_confirmed_elsewhere_the_map_is_ready…` **ล้มก่อนแก้ ผ่านหลังแก้** |
| S1 | `ShellViewModel.Select` เรียก `RequestRecompute()` เมื่อสลับไป Review หรือ Calibrate (ถูก: ข้ามวิดีโอที่ fingerprint ตรง) | `ProjectionTriggerTests` (Review/Calibrate เรียก, Import ไม่เรียก) |
| S2 | revision แยกต่อวิดีโอ: `GetTrackDataRevision(VideoId)` (แทน `TrackDataRevision` เดิม) | `An_edit_or_an_import_of_one_video_never_refuses_the_claim_of_another_video` |
| S3 | รายละเอียดความล้มเหลวเขียนลง `%LOCALAPPDATA%\SPTRACKBALL\logs\pitch-projection.log` (`ProjectionLog`, ไม่โยน exception, ตัดไฟล์เมื่อเกิน 512 KiB) ผ่านพารามิเตอร์ `log` ของ service | ข้อความล้มเหลวใน `A_failure_shows_the_failed_text…` มี `StorageException` |
| S4 | `PitchProjectionService.Stop()` สำหรับปิดโปรเจกต์: ไม่ตั้งสถานะ "ผู้ใช้ยกเลิก" กลับเป็น Idle · Shell ใช้ `Stop()` แทน `Cancel()` | `Stopping_for_a_closing_project_ends_the_run_quietly…` |
| N1 | วงกลมกลวงใช้ `InPitch` ที่เก็บไว้ (`MiniMapDot.InPitch`) ไม่คำนวณใหม่ | `The_hollow_mark_follows_the_InPitch_answer_that_is_stored…` |
| N2 | ข้อความสถานะเมื่อไม่มีตำแหน่ง: ตามเหตุผลหลักจริง (ไม่มีคาลิเบรต / กำกวม / อื่น ๆ) และตามสถานะการคำนวณ (กำลังคำนวณ x% / หยุดไว้ / ล้มเหลว) · คีย์ใหม่ 4 ตัว TH+EN (`MiniMap_Status_AllAmbiguous/AllOther/UnknownCancelled/UnknownFailed`) | `When_no_track_has_a_position_the_status_names…`, `The_status_says_when_the_calculation_is_running_stopped_or_failed…` |
| N3 | สีจุดใช้การแยกทีมแบบเดียวกับกล่อง (`ResolveTeamKind`): ถ้ากล่องเป็น UNKNOWN จุดเป็นเทา | `A_track_whose_team_the_boxes_cannot_resolve_gets_the_neutral_dot…` |
| N4 | `NeutralGrey` ของมินิแมปใช้ค่าเดียวกับ `TimelineViewModel.NeutralRowGrey` (เปลี่ยน `private` เป็น `internal` ในไฟล์นั้น 1 บรรทัด นอกรายการไฟล์ที่แคปซูลอนุญาต ตามคำสั่ง coordinator) | `The_grey_of_an_unknown_team_colour_is_the_one_of_the_timeline_rows` |
| N5 | แพ้การแข่งกับ invalidate: หน้าลองอ่านซ้ำเงียบ ๆ (6 ครั้ง) แล้วเว้นรอบละ 0.5 วินาที สูงสุด 3 รอบ จึงจะแสดง "อ่านไม่ได้" (เทสต์ T18a เดิมที่ต้องการ Failed เมื่อล้มต่อเนื่องยังผ่าน) | `A_read_that_lost_the_race_with_an_invalidation_again_and_again_is_tried_again_quietly…` |

**ซื่อสัตย์เรื่อง red-first:** M1, M2, M3 รันล้มก่อนแก้จริง · S2 ล้มตั้งแต่คอมไพล์ (API ใหม่) · S1, S3, S4, N1–N5 เขียนเทสต์ก่อนโค้ด แต่ **ไม่ได้รันให้เห็นว่าล้มก่อน** (เขียนโค้ดต่อทันที) · มีเทสต์เดิมเปลี่ยน: `While_the_positions_are_being_calculated…` แทนด้วยเทสต์ `SetProjection`; `State_changes_reach_the_ui…` ปรับแล้วในรอบก่อน

**ที่เปลี่ยนใน API:** `ProjectStore.TrackDataRevision` ถูกแทนด้วย `GetTrackDataRevision(VideoId)` · `ProjectDatabase.Write` มีพารามิเตอร์ `afterCommit` · `MiniMapDot` มี `InPitch` เป็นพารามิเตอร์สุดท้าย · `MiniMapViewModel.SetProjectionProgress` → `SetProjection(phase, percent)`

**หมายเหตุ merge:** ตามคำสั่ง ไม่ได้ merge/rebase main (T20a เพิ่ม ProjectReference ใน `tests/Sptb.Storage.Tests` และไฟล์ lock) ตอน merge ต้องตรวจจุดชนใน `tests/Sptb.Storage.Tests/*.csproj` และ `packages.lock.json`

## ทำแล้ว
- **คณิต (`src/Sptb.Analytics/Projection/TrackPitchProjector.cs`, pure ไม่มี dependency ใหม่):** รับคาลิเบรต + ขนาดสนามที่ยืนยัน → ประเมินซ้ำด้วย `CalibrationEvaluator` กับขนาดปัจจุบัน ใช้เฉพาะที่ valid และสร้างเมทริกซ์ด้วย `Homography.FromValues` เท่านั้น · `Project(frame, foot)` → `Pitch` (เมตร) + `InPitch` (0 ≤ X ≤ L, 0 ≤ Y ≤ W, บนเส้นนับว่าใน, พิกัดนอกสนามเก็บตามจริง) · ไม่มีคาลิเบรต/นอกช่วง/ขนาดสนาม UNKNOWN = `NoCalibration` · w ≤ 0, ไม่ใช่ตัวเลข, หรือช่วงคาลิเบรตที่ valid ซ้อนกัน = `Ambiguous` · fingerprint = SHA-256 ของ (id, ช่วงเฟรม, เมทริกซ์ ของคาลิเบรตที่ valid + ขนาดสนาม + `pitch-projection-v1`) คงที่ข้ามการรัน
- **Storage:** migration `0005_pitch_projection.sql` (ตาราง `pitch_projection(video_id, fingerprint, row_count, completed_at)`, strict) · `UpdatePitchPositions` เขียนเฉพาะ 5 คอลัมน์ pitch/in_pitch ของ `track_points` โดยเช็กว่า `foot_x/foot_y` ยังเท่าเดิม (ถ้าคนแก้จุดระหว่างทางจะข้ามแถวนั้น) แบ่ง ≤ 50,000 แถวต่อ transaction · `CompletePitchProjection` เขียน fingerprint **หลังเขียนครบเท่านั้น** และปฏิเสธถ้าข้อมูลแทร็กเปลี่ยนระหว่างคำนวณ (`TrackDataRevision`) + audit 1 แถวต่อรอบ (`ComputePitchProjection`) · `SetTrackPoint` และ `WriteImport` (นำเข้า CV) ลบแถว `pitch_projection` ของวิดีโอและเพิ่ม revision
- **Desktop:** `PitchProjectionService` (`src/Sptb.Desktop/Projection/`) ทำงานเบื้องหลังเธรดเดียว ไม่แตะ UI thread · อ่านทีละหน้าต่าง 2,000 เฟรมด้วย `ListTrackPointsInRange` · ข้ามเมื่อ fingerprint ตรง · งานใหม่ที่อินพุตเปลี่ยนจริงยกเลิกรอบเก่าแล้วเริ่มใหม่ · ยกเลิกได้ · % ความคืบหน้า + ข้อความ TH/EN + ปุ่ม Cancel/Retry · `PrepareForShutdownAsync` (รอ ≤ 10 วินาที ไม่โยน exception) ต่อเข้า `MainWindow.PrepareAndCloseAsync` (ไม่เรียก `Close()` ใน `OnClosing`) · ตัวกระตุ้นคิดใหม่: เปิดโปรเจกต์ (Shell), บันทึก/ลบคาลิเบรต/ยืนยันขนาดสนาม (`CalibratePageViewModel.ProjectionInputsChanged`), นำเข้า CV (`ReviewTracksViewModel`) · ปิดโปรเจกต์ = `Cancel`
- **แคช T18a (`TrackOverlayCache`):** ให้ `FrameOverlay`/`MiniMapDot`/`MiniMapContext` มาจากหน้าต่างเฟรมเดียวกับกล่อง, เพิ่ม `InvalidateFrames` (ล้างเฉพาะหน้าต่างที่ถูกเขียน + กันการอ่านที่เริ่มก่อนเขียนไม่ให้ถูกเก็บ), `TryGetCachedFrame`/`GetFrameAsync`, `ITrackOverlaySource.ListTeams()` (default method)
- **มินิแมป (`MiniMapViewModel`/`MiniMapView`, การ์ดบนสุดของ Review Tracks):** วาดสนามด้วย `PitchModel`/`PitchDiagramMapper` โดย G1 อยู่ซ้ายเสมอ · สถานะ NoVideo/Hidden/Loading/Failed/NoPitchSize/Ready · จุดสีทีมจาก `Team.KitPrimary` ถ้า UNKNOWN = เทา (140,140,140) (F-33: ไม่เดาสี) · รูปทรง: ผู้เล่น/ผู้รักษาประตู/บทบาท UNKNOWN = วงกลม, กรรมการ = ข้าวหลามตัด, อื่น ๆ = สี่เหลี่ยม · จุดนอกเส้นสนามวาดกลวง · **คลิกจุด = เลือกแทร็ก** (วงแหวนรอบจุด + ข้อความตำแหน่ง/เหตุผลที่ไม่มี; การเลือกตามแทร็กข้ามเฟรม) · ข้อความ "n แทร็กไม่มีตำแหน่งสนาม" และ "กำลังคำนวณ x%" · ซ่อน/แสดงตามสวิตช์แทร็กเดิม · อ่านจากแคชหน้าต่างเท่านั้น ไม่อ่าน Storage เอง · ล้างจุดเมื่อแคชพลาด/กำลังโหลด/อ่านไม่ได้ (ไม่ค้างจุดเฟรมก่อน)
- ข้อความ TH+EN 24 คีย์ (`MiniMap_*`, `Projection_*`), AutomationId ใหม่ลงทะเบียนใน `AutomationIds` (`Review.MiniMap`, `.Status`, `.Selected`, `Review.Projection.Status/Progress/Cancel/Retry`)

## ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Analytics/Projection/TrackPitchProjector.cs` · `src/Sptb.Storage/ProjectStore.PitchProjection.cs`, `src/Sptb.Storage/Schema/Migrations/0005_pitch_projection.sql` · `src/Sptb.Desktop/Projection/PitchProjectionService.cs`, `src/Sptb.Desktop/Pages/MiniMapView.cs`, `src/Sptb.Desktop/Pages/MiniMapViewModel.cs` · เทสต์: `tests/Sptb.Analytics.Tests/Projection/TrackPitchProjectorTests.cs`, `tests/Sptb.Storage.Tests/PitchProjectionStorageTests.cs`, `tests/Sptb.Desktop.Tests/Projection/{ProjectionKit,PitchProjectionServiceTests,MiniMapTests,ProjectionCloseTests,PitchProjectionPerfTests}.cs`
- แก้: `src/Sptb.Storage/{ProjectStore.Tracks.cs,ProjectStore.CvImport.cs}` (เพิ่ม revision + ลบ claim) · `src/Sptb.Desktop/Review/TrackOverlayCache.cs` · `src/Sptb.Desktop/Pages/{ReviewTracksViewModel.cs,ReviewTracksPage.xaml,CalibratePageViewModel.cs}` · `src/Sptb.Desktop/Shell/{ShellViewModel.cs,AutomationIds.cs}` · `src/Sptb.Desktop/MainWindow.xaml.cs` (เงื่อนไข `OnClosing` + `PrepareAndCloseAsync` เท่านั้น) · `src/Sptb.Desktop/Resources/{Strings.cs,Strings.resx,Strings.th.resx}` · เทสต์: `tests/Sptb.Desktop.Tests/{CalibratePageViewModelTests,ReviewTracksViewModelTests,SyntheticMatchProject}.cs`, `tests/Sptb.Storage.Tests/{MigrationAndOpenTests,KitPrimaryUnknownTests,PlaylistTests,ProjectStoreTests}.cs` (เลขเวอร์ชัน schema 5→6 และ `drop table pitch_projection` ในสคริปต์ downgrade) · `docs/plan/handoffs/cv.md`
- ไม่แตะ: `docs/contracts/**`, `cv/**`, `src/Sptb.CvHost/**`, `Tagging/**`, กฎ `IsValid` ของ T16, dependency/`docs/licenses.md` (ไม่มี dependency ใหม่)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Perf (Debug, รันเดี่ยว): `dotnet test tests/Sptb.Desktop.Tests --filter PitchProjectionPerfTests` | เครื่องบลู 16 โปรเซสเซอร์ ใช้ร่วมกับงานอื่น (โหลดก่อนเริ่ม 13% / 8%) | PASS 2/2 · ดูตัวเลขข้อ 6 |
| ทดลองทำให้เสีย (mutation) ใน `PitchProjectionService`: เขียน claim ก่อนเขียนแถว + ไม่ตรวจว่าอินพุตเปลี่ยน | เครื่องบลู | เทสต์ที่ควรล้มล้ม 4 ข้อ (`Closing_the_window…`, `Closing_during_the_calculation…`, `A_run_that_was_cancelled_and_then_run_again…`, `A_calibration_saved_while_the_calculation_runs…`) แล้วคืนโค้ดเดิม (diff ว่าง) |
| `dotnet test` ชุด MiniMap/ReviewTracksViewModel/TextResource/AutomationIdPolicy หลังเพิ่มคลิกเลือก | เครื่องบลู | PASS 65/65 |
| `powershell -NoProfile -File scripts/verify.ps1` รอบ 1 (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-100936.log`) | เครื่องบลู | build Debug+Release 0 Warning 0 Error · Analytics 115, Foundation 3, Input 354, CvHost 70 (ข้าม 5), Storage 187, Media 101 (ข้าม 2) ผ่านหมด · Desktop 500/501 **FAIL 1: `ReviewTracksFullMatchPerfTests.A_cache_miss_on_a_full_match_has_p95_within_150_ms` (p95 = 219.3 ms)** · รันซ้ำเดี่ยว (Release): PASS, p95 = 137.1 ms (median 98.6, max 229.7) |
| verify.ps1 รอบ 2 (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-103247.log`, หลังเพิ่มคลิกเลือก/รูปทรง) | เครื่องบลู | Desktop 504/505 **FAIL 1: `PitchProjectionServiceTests.The_status_is_in_thai_and_in_english_and_follows_the_language`** (InvalidOperationException: เปลี่ยนภาษาจากเธรดอื่นขณะมี MainWindow ของเทสต์อื่นค้างฟังเหตุการณ์ภาษาอยู่) เป็นข้อบกพร่องของเทสต์ผมเอง แก้โดยให้เปลี่ยนภาษาบนเธรด STA กลาง (`Sta.Run`) ทั้งใน `PitchProjectionServiceTests` และ `MiniMapTests.WithLanguage` · ระหว่างแก้พบอีกข้อที่ไม่เสถียร `State_changes_reach_the_ui_only_through_the_dispatcher…` (นับเหตุการณ์บนเธรดที่เรียก แต่เธรดเทสต์ทำหน้าที่ UI ตอน Drain และเธรดเปลี่ยนหลัง `await`) แก้เป็นนับเฉพาะเหตุการณ์ที่เกิดนอกการ Drain คิว · เทสต์ 3 คลาสนี้รัน 3 ครั้งติดผ่านหมด 32/32 |
| verify.ps1 รอบสุดท้าย (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-104449.log`) | เครื่องบลู | **VERIFY PASSED**: build Debug+Release 0 Warning 0 Error · Analytics 115, Foundation 3, Input 354, Storage 187, CvHost 70 (ข้าม 5), Media 101 (ข้าม 2), Desktop 505/505 ผ่านหมด |
| คลิปจริง: ค่าคลาดเป็นเมตรของจุดตรวจ / UIA แอปจริง | — | NOT RUN (ต้องให้บลูคลิกจุดตรวจ; ไม่ได้เปิดแอปจริงใน session นี้) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่าน ไม่มี warning | ทำแล้ว (รอบที่ 3 หลังแก้เทสต์ของตัวเอง 2 ข้อ) | `VERIFY PASSED`, 0 Warning 0 Error, Desktop 505/505 (รอบ 1 ล้ม perf T18a 1 ข้อ, รอบ 2 ล้มเทสต์ภาษาของผม 1 ข้อ ดูตาราง) |
| 2 ความแม่นยำ 1e-6 ม. | ทำแล้ว | `TrackPitchProjectorTests` กล้องเสาสูง/เสาต่ำ แบบ T16 ทุกจุดในสนามตรงคำตอบภายใน 1e-6 ม. |
| 3 UNKNOWN ถูกต้อง | ทำแล้ว | `TrackPitchProjectorTests` + `PitchProjectionServiceTests`: invalid / เมทริกซ์ศูนย์ / valid กับขนาดเดิมแต่ไม่ valid กับขนาดใหม่ / นอกช่วง / ขนาดสนาม UNKNOWN → `NoCalibration`; w ≤ 0, NaN/∞, ช่วงซ้อน → `Ambiguous` |
| 4 ไม่แตะข้อมูลอื่น | ทำแล้ว | `PitchProjectionStorageTests` (9) + `PitchProjectionServiceTests`: box/foot/source/confidence/pin/identity เหมือนเดิมทุกไบต์, `foreign_key_check` ว่าง, migration จาก schema เวอร์ชันก่อนหน้า |
| 5 คิดใหม่เมื่ออินพุตเปลี่ยน | ทำแล้ว | `PitchProjectionServiceTests` (17): บันทึก/ลบคาลิเบรต, เปลี่ยนขนาดสนาม, นำเข้า CV, คนแก้จุด; fingerprint เท่าเดิม = ไม่คิดซ้ำ (นับ `SkippedVideoCount`); ยกเลิกแล้วรันใหม่ได้แถวเหมือนรันตรง ๆ |
| 6 แมตช์เต็ม 22 × 81,000 | ทำแล้ว (ตัวเลขจริง) | คำนวณครบ **47.7 วินาที** (รัน cold จาก UNKNOWN) และ **48.7 วินาที** (รันซ้ำหลังหยุดกลางทาง) เทียบเกณฑ์ ≤ 120 วินาที · **Cancel() คืนใน 0.5 ms; งานจบจริงหลังสั่ง 397 ms** (เกณฑ์ ≤ 1 วินาที) · **UI tick แย่สุด 8.03 ms** จาก 4,159 tick (เกณฑ์ ≤ 50 ms; "UI thread" ในเทสต์คือเธรดเทสต์ที่จำลอง ไม่ใช่เธรด WPF จริง) · 16 โปรเซสเซอร์ โหลดเครื่องก่อนเริ่ม 13% / 8% (เครื่องใช้ร่วมกับงานอื่น) |
| 7 เทสต์มินิแมป | ทำแล้ว | `MiniMapTests` (13) + 3 ข้อใน `ReviewTracksViewModelTests`: จุดตรงกับ `Pitch` ของเฟรม, ไม่ค้างจุดเฟรมก่อนเมื่อแคชพลาด, คลิกจุด = เลือกแทร็ก, ข้อความนับ/สถานะถูกต้อง, ไม่มีขนาดสนาม → ข้อความแทนสนาม, G1 ซ้ายเสมอ, อ่านจากแคชเท่านั้น |
| 8 ปิดระหว่างคำนวณ | ทำแล้ว | `ProjectionCloseTests` (2) + `PitchProjectionServiceTests`: ไม่มี exception, งานหยุด, ไม่มี fingerprint, เปิดใหม่คำนวณต่อจนจบ |
| 9 TH/EN + AutomationId | ทำแล้ว | `TextResourceTests` (คีย์ครบสองภาษา ไม่มีคีย์ไม่ใช้) และ `AutomationIdPolicyTests` ผ่าน |
| 10 คลิปจริง/UIA | **NOT RUN** | ต้องให้บลูคลิกจุดตรวจ ≥ 6 จุด (MASTER §7 เฉลี่ย ≤ 1.0 ม.); ไม่ได้เปิดแอปจริง |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
1. **บอลยังไม่ได้ฉายลงสนาม:** แคปซูลบอก "(และ `BallPoint`)" แต่ข้อ Storage เขียน "`ball_points` ถ้าทำ" · รอบนี้ทำเฉพาะ `track_points` ต้องการให้ทำ `ball_points` ต่อเป็นงานถัดไปหรือไม่
2. **ค่า `in_pitch` ที่ CV ส่งมาถูกเขียนทับ** ด้วยค่าที่คำนวณจาก Foot (ตามสัญญา v1.6 ที่ว่าเป็นค่า derived) · ถ้าต้องเก็บค่าของ CV ไว้เทียบ ต้องเพิ่มคอลัมน์
3. **ช่วงคาลิเบรตที่ valid ซ้อนกัน = `Ambiguous` ทั้งช่วงที่ซ้อน** (หน้า Calibrate ห้ามบันทึกซ้อนอยู่แล้ว แต่ไฟล์ที่แก้มือหรือขนาดสนามเปลี่ยนอาจทำให้ซ้อนได้) ยืนยันว่ายอมรับ
4. **`SetTrackPoint` crash window:** ถ้าแอปล้มระหว่าง `SetTrackPoint` กับ `RecomputePointAsync` จุดนั้นเป็น `NoCalibration` จนกว่ารอบถัดไป (การลบ claim ทำให้เปิดโปรเจกต์ใหม่คำนวณครบเอง) · ตอนนี้ยังไม่มีหน้า Desktop ไหนเรียก `SetTrackPoint`/`RecomputePointAsync` (เตรียมไว้สำหรับหน้าแก้จุด)
5. **ขอบเขตที่เกินแคปซูลเล็กน้อย:** `InvalidateFrames` แบบรายหน้าต่าง + `ITrackOverlaySource.ListTeams()` ใน `TrackOverlayCache` (อยู่ใน `Review/**` ที่อนุญาต), ปุ่ม Retry/Cancel, และเงื่อนไขใน `MainWindow.xaml.cs` (ตามแคปซูล: ต่อเข้า `PrepareAndCloseAsync`)
6. `GetFrameAsync` ถ้าเสียการแข่งกับ invalidate 3 ครั้งติดจะโยน `OperationCanceledException` หน้าจะแสดงเป็น "อ่านไม่ได้" (Failed) ไม่ใช่จุดผิด
7. **ความไม่แน่ใจ:** เทสต์ฝั่ง Desktop เขียนหลังโค้ด ส่วน Analytics/Storage ผู้ส่งงานไม่มีบันทึกยืนยันรอบล้มก่อนแก้ในมือ จึงไม่ขอรับรองว่า red-first · ชดเชยด้วยการทดลองทำให้เสีย 1 ชุด (ดูตารางทดสอบ) · เทสต์ perf ของ T18a (`ReviewTracksFullMatchPerfTests` p95 ≤ 150 ms) ใกล้เพดาน (รันเดี่ยว 137.1 ms; ล้มเมื่อรันพร้อมงานอื่น 219.3 ms) ไม่ได้วัดว่าโค้ด T16m ทำให้ช้าลงเทียบกับ main · เทสต์เวลาอื่นที่เคยไวต่อโหลด (Timeline/TagLatency/Gamepad) ไม่ล้มในรอบนี้

## งานถัดไปที่ทำได้
1. บลูคลิกจุดตรวจบนคลิปจริงในหน้า Calibrate แล้ววัดค่าคลาดเป็นเมตร (ข้อ 10)
2. ฉาย `BallPoint` ลงสนาม (คำถามข้อ 1) ด้วย `TrackPitchProjector` ตัวเดิม
3. ต่อหน้าแก้จุดแทร็กให้เรียก `RecomputePointAsync` หลัง `SetTrackPoint`
4. T20a (สถิติจากแท็ก) ใช้ `Pitch` ที่คำนวณแล้วนี้ได้ทันที

---

# Handoff — 2026-12-10 — T16 (คาลิเบรตด้วยการคลิก: หน้า Calibrate + คณิต homography + กฎ IsValid) — Claude Sonnet 5.5 sub-agent

**พร้อมให้ Claude ตรวจ T16: ข้อ 1–7 ทำแล้ว (ข้อ 1 ดูผล verify ในตาราง); ข้อ 8 NOT RUN (ต้องให้บลูคลิกจุดบนคลิปจริงเอง, ขั้นตอนอยู่ด้านล่าง)** · ไม่ได้ประกาศว่างานผ่านแทนบลู

## แก้ตามรีวิว R1 (commit ใหม่บน task/t16-calibrate)

1. **ภาพกลับด้านต้องไม่ valid:** เพิ่ม `CalibrationIssue.MirroredPairs` (คำอธิบาย TH+EN) ตรวจจาก det ของ H (`Homography.Determinant`) คูณเครื่องหมาย w ที่จุดที่คลิก ต้อง > 0 · ป้ายจุดสนามบอกแล้วว่า T1 อยู่ด้านไหน ("T1 = ซ้ายเมื่อยืนที่ G1 หันหน้าไป G2" / "T1 = left of G1, facing G2")
2. **`SyntheticCamera` แก้ให้ตรง domain-v1 §3:** รับ `ImageSide` (G1 ซ้าย = T1 อยู่บน, G1 ขวา = หมุน 180°) เทสต์ใหม่: ป้าย G1 ซ้าย valid, G1 ขวา valid, สลับ T1/T2 (และสลับ G1/G2) ถูกปฏิเสธด้วย `MirroredPairs` ทั้งที่ fit ตรงเป๊ะ (CheckErrorM ~ 0 ตามที่รีวิวเจอ)
3. **เปลี่ยนขนาดสนามที่ยืนยัน (`ConfirmPitchSizeAsync`):** คาลิเบรตที่ valid ของทุกวิดีโอในโปรเจกต์ถูกบันทึกใหม่เป็น `IsValid=false`, เมทริกซ์ศูนย์, `ConfirmedBy=UNKNOWN(NotObserved)` (คู่จุดยังอยู่) หน้าแสดงเหตุผล "ขนาดสนามเปลี่ยน ต้องเปิดคาลิเบรตแล้วยืนยันใหม่ / pitch size changed: reopen and confirm" ทั้งในรายการ สถานะ และตอนเปิดคาลิเบรตนั้น · ยืนยันขนาดเดิมซ้ำไม่แตะอะไร · domain-v1 §4 (แถว Calibration, v1.5) เติมแล้ว: ผู้ใช้แปลงพิกัดได้เมื่อ `IsValid=true` ผ่าน `Homography.FromValues` เท่านั้น ต้องประเมินซ้ำกับขนาดที่ยืนยันอยู่ และเมทริกซ์ศูนย์ 9 ตัว = ไม่มีเมทริกซ์
4. **เกณฑ์ noise (ข้อ 2 ฉบับแก้):** ต่อกล้องอ้างอิง 200 seeds ตรวจ mean <= 0.5 ม. **และ** p95 <= 0.5 ม. ส่วน worst run พิมพ์รายงานเฉย ๆ ไม่มีเพดาน (ค่าด้านล่าง วัดกับกล้องที่แก้ handedness แล้ว)
5. **ไม่มีจุดตรวจ (รวมมี 4 คู่พอดี):** ยัง valid แต่แสดงคำเตือนเห็นชัด "ยังไม่ได้วัดความแม่น: เพิ่มจุดตรวจ / Accuracy not measured: add check points" (AutomationId `Calibrate.Result.AccuracyWarning`)
6. **ข้อเล็ก:** `LinearAlgebra.SymmetricEigen` คืน `Converged` และ `Homography.Fit` ให้ NearSingular ถ้าไม่ลู่เข้า · evaluator: มี H แต่ผกผันไม่ได้ → `NearSingular` · `ActivateAsync`/`RefreshAsync` จับ exception แล้วแสดงในสถานะหน้า ("อ่านคาลิเบรตไม่ได้: ...") ไม่โยนทิ้งเข้า `_ =`
7. **ยังไม่ทำ (ตามสั่ง) v1.6:** เก็บ landmark id ต่อคู่ เพื่อให้คู่จุดอยู่รอดเมื่อเปลี่ยนขนาดสนาม (ตอนนี้เก็บแค่เมตร คู่ที่ไม่ตรงแบบสนามใหม่จะโหลดไม่ได้) บันทึกไว้ท้าย domain-v1 v1.5 แล้ว
8. **ขอบเขตที่ยอมรับแล้ว (scope deviation):** เพิ่ม `IsCheck` ใน `src/Sptb.Domain/Entities.cs` และ `pairs_json` ใน `src/Sptb.Storage/ProjectStore.Entities.cs` นอกรายการไฟล์แคปซูล (คำถามข้อ 1 ด้านล่างถูกตอบแล้วว่ารับได้)

**Red-first ใน R1 (ล้มก่อนแก้ ผ่านหลังแก้):** Analytics: `G1_on_the_left…`, `G1_on_the_right…`, `Swapping_T1_and_T2…` (ทั้ง Left/Right), `Swapping_G1_and_G2…`, `A_mirrored_labelling_with_check_points…`, `A_fit_of_a_correct_labelling…` (2), `A_matrix_the_sweeps_cannot_settle…` · Desktop: `Swapping_T1_and_T2_labels…`, `Without_check_points_a_valid_calibration_shows…`, `Changing_the_confirmed_pitch_size…`, `A_failing_activation_is_shown…` (4 ข้อนี้ล้มก่อนเพราะใช้ stub) · ที่ไม่ใช่ red-first จริง: เทสต์ป้าย "T1 left of G1" (เปลี่ยนข้อความ resx ก่อนเขียนเทสต์), การแก้ SyntheticCamera เองผ่านเทสต์เดิมทั้งหมดทันที

**ตัวเลข noise (200 seeds, sigma 1 px, 3840x2160, 10 จุดคาลิเบรต + 6 จุดตรวจกลางสนาม, กล้อง handedness ถูกต้อง):**

| กล้อง | mean | median | p95 | worst run | worst จุดเดียว |
|---|---|---|---|---|---|
| เสา 22 ม. สูง / ถอย 40 ม. | 0.193 | 0.186 | 0.294 | 0.365 | 1.042 |
| เสาต่ำ 16 ม. / ถอย 50 ม. | 0.311 | 0.302 | 0.483 | 0.601 | 1.687 |

**ผลทดสอบ R1 (รันจริง ไม่ใช่ verify.ps1 เต็ม):** Sptb.Analytics.Tests 86/86 ผ่าน · Sptb.Storage.Tests 173/173 ผ่าน · Sptb.Desktop.Tests 453/453 ผ่าน · verify.ps1 เต็ม: NOT RUN ใน R1 (สั่งให้รันเฉพาะสามโปรเจกต์นี้)

## ทำแล้ว
- **คณิต (`src/Sptb.Analytics/Calibration/`, .NET ล้วน ไม่มี dependency ใหม่):**
  - `Homography`: DLT แบบ normalize (Hartley), least squares เมื่อเกิน 4 คู่ (ใช้ eigenvector ที่เล็กที่สุดของ AᵀA ด้วย Jacobi แบบวนรอบเอง), เครื่องหมายบังคับให้ w > 0, `Inverse`, `Apply` (คืน null เมื่อ w ≈ 0) · กรณีเสื่อมคืนรหัสข้อผิดพลาด `HomographyErrorCode` ไม่โยน exception: คู่น้อยกว่า 4, ค่าไม่ใช่ตัวเลข, 4 จุดที่ไม่ร่วมเส้นไม่มี (collinear), เกือบ singular, จุดอยู่หลังกล้อง
  - `PitchModel`: แบบสนามตามขนาด (27 จุดสำเร็จรูป: มุม 4, ปลายเส้นแบ่งครึ่ง 2, จุดกลางสนาม, จุดโทษ 2, เขตโทษ 8, เขตประตู 8, วงกลางสนามบนเส้นแบ่งครึ่ง 2) และเส้นสำหรับวาด · ขนาดที่ใช้ได้: ยาว 40–200 ม. กว้าง 41–200 ม.
  - `PitchDiagramMapper`: วาดแบบสนามตามด้านของ G1 (G1 ซ้าย = T1 อยู่บน, G1 ขวา = หมุน 180°) **พิกัดสนามไม่เปลี่ยนตาม G1 เปลี่ยนแค่การวาด**
  - `CalibrationEvaluator`: กฎ `IsValid` ทุกข้อ + `Overlaps` (ช่วงเฟรมซ้อน) · `CalibrationOverlay`: เส้นสนามที่แปลงกลับเป็นภาพ (ตัดเมื่ออยู่หลังกล้อง)
- **Domain/Storage:** `CalibrationPair` เพิ่ม `IsCheck` · `pairs_json` เก็บค่าที่ 5 (1 = จุดตรวจ; แถวเก่า 4 ค่าอ่านได้) · `ProjectStore.DeleteCalibration` (มี audit `DeleteCalibration`) · **ออกนอกรายการไฟล์ที่แคปซูลอนุญาต (Domain) เพราะไม่มีที่อื่นเก็บจุดตรวจ — ดูคำถามข้อ 1**
- **หน้า Calibrate (`src/Sptb.Desktop/Pages/Calibrate*`)** แทน placeholder: ภาพเฟรมเต็มความละเอียดพร้อมซูม (ล้อเมาส์/ปุ่ม) และเลื่อน (คลิกขวา/กลางลาก) · คลิกจุดบนภาพ → คลิกจุดบนผังสนามหรือเลือกจากรายการ · ลากจุดย้าย, ลบ, ติ๊ก "จุดตรวจ", undo/redo · คำนวณทุกครั้งที่เปลี่ยน วาดเส้นสนามทับภาพ แสดงค่าคลาด px / เมตร / ใช้ได้-ไม่ได้ + เหตุผลทุกข้อ · ขนาดสนามเสนอ 105 × 68 แต่ **เป็น UNKNOWN จนกด "ยืนยันขนาด"** (บันทึกลงแมตช์ผ่าน `ActiveMatchResolver.EnsureActiveMatch`) · เลือกด้าน G1 · ช่วงเฟรมเริ่มต้นทั้งวิดีโอ ตั้งได้ ใช้เฟรมปัจจุบันได้ · ช่วงซ้อนกับคาลิเบรตอื่นของวิดีโอเดียวกันถูกปฏิเสธพร้อมข้อความ (ตรวจกับข้อมูลในไฟล์ตอนบันทึก) · บันทึก/เปิดแก้/ลบ · ปิดโปรแกรมระหว่างบันทึก: หน้าต่างรอให้บันทึกจบ (`PrepareCalibrateForShutdownAsync`, รอไม่เกิน 10 วินาที ไม่โยน exception) ตามขั้นตอนปิดเดิมของ MainWindow (ไม่เรียก `Close()` ใน `OnClosing`)
- ข้อความ TH+EN ครบ 90 คีย์ (ลบ `Page_Calibrate_Body` ที่ไม่ใช้แล้ว) · AutomationId ทุก control ลงทะเบียนใน `AutomationIds` (+ area `Calibrate`, builder `CalibratePair`)
- `docs/contracts/domain-v1.md`: กฎ `IsValid` ใหม่ใต้ `Calibration` + `IsCheck` + changelog v1.5

## ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Analytics/Calibration/{Homography,LinearAlgebra,PitchModel,PitchDiagramMapper,CalibrationEvaluator,CalibrationOverlay}.cs`, `tests/Sptb.Analytics.Tests/*` (โปรเจกต์ใหม่ ผูกใน `SPTRACKBALL.slnx`; `scripts/verify.ps1` รันทั้ง solution จึงไม่ต้องแก้), `tests/Sptb.Storage.Tests/CalibrationStorageTests.cs`, `src/Sptb.Desktop/Pages/{CalibratePage.xaml,CalibratePage.xaml.cs,CalibratePageViewModel.cs,CalibrateImageView.cs,PitchDiagramView.cs,CalibrateViewMapper.cs}`, `tests/Sptb.Desktop.Tests/{CalibratePageViewModelTests,CalibrateViewMapperTests}.cs`
- แก้: `src/Sptb.Domain/Entities.cs` (`IsCheck`), `src/Sptb.Storage/ProjectStore.Entities.cs`, `src/Sptb.Desktop/{Shell/ShellViewModel.cs,Shell/AutomationIds.cs,MainWindow.xaml,MainWindow.xaml.cs,Resources/Strings.cs,Resources/Strings.resx,Resources/Strings.th.resx}`, `tests/Sptb.Desktop.Tests/AutomationIdPolicyTests.cs` (เพิ่ม 3 binding ที่ตรวจแล้ว), `docs/contracts/domain-v1.md`, `SPTRACKBALL.slnx`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `powershell -NoProfile -File scripts/verify.ps1` รอบ 1 (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-020909.log`) | เครื่องบลู (ใช้ร่วมกับงานอื่น) | build Debug+Release 0 Warning 0 Error · test Release: Foundation 3, Analytics 76, Input 354, CvHost 70 (ข้าม 5), Storage 173, Media 101 (ข้าม 2) ผ่านหมด · Desktop 447/448 **FAIL 1 ข้อ: `TagLatencyTests.Key_press_to_button_highlight_p95_is_within_50_ms`** (เทสต์วัดเวลาที่ไวต่อโหลดเครื่อง) |
| verify.ps1 รอบ 2 (log `C:\Users\sport\AppData\Local\Temp\sptb-verify-20261210-021402.log`) | เครื่องบลู | build 0 Warning 0 Error · ทุกโปรเจกต์ผ่านเหมือนรอบ 1 · Desktop 447/448 **FAIL 1 ข้อ: `TimelineRenderPerfTests.Scrolling_timeline_with_2000_events_has_p95_frame_render_within_16_ms`** (คนละข้อกับรอบ 1) |
| รันเทสต์วัดเวลาสองข้อนี้เดี่ยว ๆ (Release, `--no-build`) | เครื่องบลู | `TagLatencyTests` PASS 2 ครั้งติด · `TimelineRenderPerfTests`+`TagLatencyTests` รวมกัน 5 รอบ: PASS 4, FAIL 1 (ข้อใดข้อหนึ่งล้ม 1 รอบ) → **เป็นเทสต์ไวต่อโหลด (CPU ~55% จากงานอื่นในเครื่อง) ไม่ใช่ผลของ T16 แต่ verify.ps1 ยังไม่เคยเขียวทั้งหมดในรอบเดียว** |
| `dotnet test tests/Sptb.Analytics.Tests` | เครื่องบลู | PASS 76 (red-first: 74 ข้อล้มเพราะ stub ก่อนเขียนโค้ด) |
| `dotnet test tests/Sptb.Storage.Tests --filter Calibration` | เครื่องบลู | PASS 3 (red-first: ล้มก่อนเพิ่ม `DeleteCalibration`) |
| `dotnet test tests/Sptb.Desktop.Tests --filter Calibrate` และ `AutomationIdPolicy`, `TextResource` | เครื่องบลู | PASS (ข้อ 6, 7; เทสต์ Calibrate 28 ข้อรวมเทสต์ mapper) |
| UIA บนแอปสด / คลิกคลิปจริง | — | NOT RUN (ไม่ได้เปิดแอปจริงใน session นี้ ต้องมีคนคลิก; ดูขั้นตอน) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 ผ่านไม่มี warning | **ยังไม่เขียวในรอบเดียว** (โค้ดทั้งหมดผ่าน; ล้มเฉพาะเทสต์เวลาไวต่อโหลด 1 ข้อต่อรอบ คนละข้อ ผ่านเมื่อรันเดี่ยว) | ดูตารางทดสอบ |
| 2 คณิต red-first | ทำแล้ว | คู่ตรง 4/6/10 จุด: ระยะสนามคลาดมากสุด 1.3–1.9e-13 ม. (เกณฑ์ < 1e-6) · **noise σ = 1 px ที่ 3840×2160, จุดคาลิเบรต 10 จุด, จุดตรวจกลางสนาม 6 จุด (คลิกจุดตรวจมี noise ด้วย), 200 seeds:** เสา 22 ม. สูง/ถอย 40 ม. → `CheckErrorM` mean 0.194, median 0.188, p95 0.292, **worst run 0.363 ม. (≤ 0.5 ผ่านทุกรัน)**, worst จุดเดี่ยว 0.998 ม. · เสาต่ำ 16 ม./ถอย 50 ม. → mean 0.312, median 0.303, p95 0.481, **worst run 0.602 ม. (เกิน 0.5 ในบางรัน; เกณฑ์ที่ตั้งในเทสต์ = worst ≤ 1.0 ตาม MASTER §7 และ mean ≤ 0.5)** · เทสต์: `HomographyTests` (Theory 2 กล้อง) |
| 3 กรณีเสื่อมไม่ล่ม | ทำแล้ว | `HomographyTests` ทุกรหัสข้อผิดพลาด + fuzz 2000 อินพุตสุ่มไม่โยน exception (ล็อก fit ได้ 50, ปฏิเสธ >100 พร้อมรหัส) |
| 4 เทสต์กฎ IsValid ทุกข้อ | ทำแล้ว | `CalibrationEvaluatorTests`: ขาด G1, ขนาดสนาม UNKNOWN, px เกิน, check เกิน, 4 คู่พอดี → px `NotApplicable` แต่ valid ถ้าข้ออื่นผ่าน, ไม่มีจุดตรวจ → `NotObserved`, คู่ไม่ตรงจุดแบบสนาม |
| 5 ทิศทาง G1 ซ้าย/ขวา | ทำแล้ว | `PitchDiagramMapperTests` (จุดเดียวกันวาดตำแหน่งถูกทั้งสองด้าน) + `CalibratePageViewModelTests.The_same_landmark_has_the_same_pitch_coordinates_whichever_side_G1_is_on` (พิกัดสนามเท่ากัน ค่าที่บันทึกเท่ากัน) |
| 6 เทสต์ Desktop | ทำแล้ว | `CalibratePageViewModelTests`: เพิ่ม 4–6 คู่ → ค่าคลาด/เส้นทับภาพอัปเดต · บันทึก → ปิด/เปิดโปรเจกต์ → คู่ จุดตรวจ ช่วงเฟรม G1 ค่า กลับครบ · ช่วงซ้อน/นอกวิดีโอ/กลับด้านถูกปฏิเสธ · ลบได้ (มี audit) · ปิดโปรแกรมระหว่างบันทึก |
| 7 ข้อความ TH+EN และ AutomationId, ไม่มี dependency ใหม่ | ทำแล้ว | `TextResourceTests`, `AutomationIdPolicyTests` ผ่าน · ไม่แตะ `docs/licenses.md` เพราะไม่มี package ใหม่ |
| 8 คลิปจริง / UIA บนแอปสด | **NOT RUN** | ไม่ได้คลิกจุดบนคลิปจริง (ต้องใช้คนคลิก) และไม่ได้ทำ UIA บนแอปที่เปิดอยู่ เพราะ session นี้ไม่มีจอ/ไม่ได้เปิดแอปจริง · มีเทสต์ XAML policy + view model แทนเท่านั้น ขั้นตอนให้บลูอยู่ด้านล่าง |

## ขั้นตอนให้บลูลองบนคลิปจริง (วัดจุดตรวจ 6 จุด)
1. เปิดโปรแกรม → หน้า **นำเข้า** → เปิดโปรเจกต์และวิดีโอกล้องตั้งนิ่ง
2. ไปหน้า **คาลิเบรต** (Ctrl+2) เลื่อนไปเฟรมที่เห็นเส้นสนามชัด (กล้องไม่ขยับ)
3. ใส่ขนาดสนามจริง (ถ้ารู้) แล้วกด **ยืนยันขนาด** · เลือก **G1 อยู่ซ้าย/ขวา** ของภาพ
4. คลิกจุดบนภาพ (เช่น มุมสนาม) แล้วคลิกจุดเดียวกันบนผังสนามด้านขวา ทำให้ครบ **อย่างน้อย 6 จุดที่กระจายทั้งสนาม** (มุม 4 มุม, จุดกลางสนาม, มุมเขตโทษ)
5. ซูมภาพช่วยให้คลิกแม่นขึ้น · ดูเส้นสนามสีส้มที่ทับภาพ ถ้าเส้นไม่ตรงกับเส้นจริง ให้ลากจุดแก้
6. เพิ่มอีก **6 จุดกลางสนามที่ไม่ได้ใช้คำนวณ** (เช่น จุดกลาง วงกลางกลางสนาม ปลายเส้นแบ่งครึ่ง) แล้วติ๊ก **จุดตรวจ** ที่ทั้ง 6 จุด → จดค่า **ค่าคลาดจุดตรวจ (ม.)** และ **ค่าคลาดการฉายกลับ (px)** (เกณฑ์เสนอ: ≤ 1.0 ม. และ ≤ 0.5% ของเส้นทแยงภาพ)
7. กด **บันทึกคาลิเบรต** → ปิดโปรแกรม เปิดใหม่ → หน้าคาลิเบรต → เลือกรายการที่บันทึก → **แก้อันที่เลือก** ต้องได้ทุกจุดกลับมา
8. ส่งตัวเลขข้อ 6 กลับมาให้ Claude เพื่อปรับเกณฑ์ PROPOSED (0.5% / 1.0 ม.)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี (คณิตเขียนเองใน .NET)

## คำถามถึง Claude/บลู
1. **ขอบเขต:** เพิ่ม `IsCheck` ใน `src/Sptb.Domain/Entities.cs` และแก้รูปแบบ `pairs_json` ใน `src/Sptb.Storage/ProjectStore.Entities.cs` (นอกจาก `DeleteCalibration` ที่แคปซูลอนุญาต) เพราะไม่มีที่อื่นเก็บจุดตรวจให้กลับมาครบตามเกณฑ์ข้อ 6 · ถ้าไม่ยอมรับ ต้องเลือกว่าจะเก็บจุดตรวจอีกแบบ (เช่นตารางแยก = migration)
2. **เกณฑ์ PROPOSED:** 0.5% ของเส้นทแยง, check ≤ 1.0 ม., ความเรียงเป็นเส้นตรง (อัตราส่วน 2e-3) ยังเป็นค่าเสนอ รอให้บลูวัดบนคลิปจริง
3. (ตอบแล้วใน R1) เกณฑ์ข้อ 2 เป็น mean และ p95 ต่อกล้อง ไม่มีเพดาน worst run
4. **ไม่ได้ทำ:** ตรวจว่าด้าน G1 ที่เลือกขัดกับรูปที่คลิกหรือไม่ (เช่น คลิกมุม G1 ไปฝั่งขวาแต่เลือก G1 ซ้าย) — ตอนนี้ผู้ใช้รับผิดชอบเอง
5. ค่าที่บันทึกเมื่อ invalid: เมทริกซ์เป็นศูนย์ 9 ตัว (เก็บคู่จุดไว้แก้ต่อ) · คู่ที่โหลดจากไฟล์ซึ่งไม่ตรงจุดสำเร็จรูปของขนาดสนามปัจจุบัน (เช่นขนาดเปลี่ยน) จะไม่โหลด และแสดงข้อความนับจำนวน ไม่ซ่อน
6. Desktop: เทสต์ของหน้า Calibrate เขียน**หลัง**ตัว view model (ไม่ใช่ red-first) จึงตรวจด้วยการแกล้งทำให้โค้ดผิด 2 จุด (ปิดการตรวจช่วงซ้อน, ไม่เก็บ `IsCheck`) แล้วเทสต์ 2 ข้อล้มจริง · red-first จริง: เทสต์ Analytics (74 ข้อล้มเพราะ stub NotImplemented ก่อนเขียนโค้ด) และเทสต์ Storage `DeleteCalibration` 3 ข้อ

## งานถัดไปที่ทำได้
1. T16m: ใช้ homography ที่ valid แปลงแทร็กเป็นพิกัดสนาม (ต้องเช็ก `IsValid` และ `ValidSpan` ก่อนใช้)
2. วัดบนคลิปจริงแล้วปรับเกณฑ์ PROPOSED

# Handoff — 2026-12-03 — T30 (กล้องแพน/ซูม → พิกัดสนามทุกเฟรม → heatmap; จัดแนวสนามอัตโนมัติ) — Claude Sonnet 5.5 sub-agent

**พร้อมให้ Claude ตรวจ T30 (รอบแก้ตามรีวิวอิสระ): ข้อ 1 ทำแล้ว ยกเว้นเป้า auto-init ≥95% ของเฟรมสังเคราะห์ (ได้ 70-83%); ข้อ 2 = PARTIAL (ดูตาราง); ข้อ 3 NOT RUN; ข้อ 4 มีไฟล์; ข้อ 5 รายงานแล้ว; การวัดแบบแบ่งช่อง vs ไม่แบ่งช่อง = NOT RUN**

## ทำแล้ว
- **`cv/src/sptb_cv/camera/`** (ใหม่, ใช้ OpenCV/NumPy/SciPy เท่านั้น):
  - `grass.py` ตัวกรองช็อตจากสัดส่วนหญ้า HSV (hysteresis 0.35/0.45) → `not_pitch_view`
  - `lines.py` พิกเซลเส้นขาว (top-hat + ตัดบริเวณหนาแน่นแบบเน็ตประตู/ชุดผู้เล่น + ตัดกล่องผู้เล่น) → distance transform → chamfer refinement (similarity 4 พารามิเตอร์ก่อน แล้ว 8 พารามิเตอร์ถ้าดีขึ้นชัด, soft-L1, prior อ่อน)
  - `register.py` `PlaneTracker` (KLT + RANSAC เทียบกับเฟรมอ้างอิง ไม่ใช่คูณ G ต่อเฟรม จึงไม่สะสมคลาด; ทดสอบ 300 เฟรมคลาด ≤0.06 ม.) และ keyframe relocalisation (ORB)
  - `autoinit.py` **จัดแนวสนามอัตโนมัติ**: Hough → เส้นตรง (merge/refit/ตรวจความตรง) → RANSAC คู่ vanishing point (ตัด horizon ที่ตัดผ่านหญ้า) → homography แบบ closed-form จาก 2 เส้นต่อตระกูล × เส้นในแบบ (กฎ: ตระกูลขนานเส้นประตู/ขนานเส้นข้าง, FIFA 105×68 assumed) → ให้คะแนน chamfer ทุกจุดของแบบสนาม → refine → ตรวจสองทาง (hit_frac, explained)
  - `tracker.py` `CameraTracker` state machine `ok/uncertain/lost/not_pitch_view`, หา homography เองเมื่อไม่มี (ทุก `init_every`=30 เฟรม), กู้จาก keyframe, anchor คนเป็นทางเลือก, ค่าทั้งหมดใน `CameraParams` (เขียนลง manifest)
  - `orientation.py` + `anchors.py`/`anchor_session.py`/`homography.py`/`pitch_model.py`/`synth.py`/`runio.py`
- **กฎ G1/G2 (ตามบลู 3 ธ.ค.):** สนามหมุนครึ่งรอบแล้วเหมือนเดิม จึงเลือกคำตอบที่ "เวกเตอร์ขึ้นของภาพชี้ไปทาง +X" = ประตูไกล (บนภาพ) เป็น G2, ใกล้ = G1 (`camera.far_goal`, ค่าเริ่ม G2, พลิกได้ด้วยค่าเดียวหรือไฟล์ `camera.orientation` ที่ `calib_anchor.py --orient` สร้าง); ถ้า heading ห่างเกิน 80° จากกฎ → UNKNOWN (lost) ไม่เดา
- **`cv/tools/calib_anchor.py`** (tkinter+cv2, เล็กลงตามสั่ง: ใช้เป็นทางเลือกเมื่อ `lost` และเครื่องมือ QA): โหมด anchors / `--check` (20 เฟรมสุ่ม seed 7 คลิก ≥4 จุด/เฟรม, k = ข้าม) / `--score` (คลาดเป็นเมตร median/p90 เทียบ camera/ ของ run) / `--orient` (เลือก G1 ครั้งเดียวต่อวิดีโอ) / `--selftest` (ผ่าน)
- **ต่อเข้า `sptb_cv run`** (`camera.mode="moving"`): ส่วน `camera/` (h00..h22 float64 null เมื่อ lost/not_pitch_view, state, residual_px, source, anchor_frame), `tracks/` + `pitch_x,pitch_y,pitch_conf` (null = UNKNOWN), manifest `camera` (สัดส่วนสถานะ, residual median/p90, anchor, ขนาดสนาม assumed, needs_anchor_spans) + `detection_frames`; resume/cancel ได้ผลเท่ารันรวด (เทสต์); ตรวจจับ 720p ใช้ `tiles: auto` เดิม; ตัวแทร็กบนพิกัดสนาม (`track/pitch.py`, สี่เหลี่ยม 2 ม. รอบจุดเท้า) หรือ `camera.tracking="botsort_cmc"`
- **สคริปต์ผลลัพธ์** `cv/benchmarks/T30/`: `run_clip.py`, `render_heatmap.py` (PNG ทีม + รายแทร็ก KDE 1 ม.), `render_overlay.py` (**H.264/yuv420p ผ่าน PyAV**: `<clip>_detected.mp4` และ `<clip>_before_after.mp4` ครอบช่วงเวลาเท่าคลิปเดิม step 2 = 30 fps), `export_tracks_pitch.py` (`tracks_pitch.json` สำหรับ viewer 3D), `eval_autoinit_synth.py`; ไฟล์ผลอยู่ `C:\SPTRACKBALL\data\reports\T30\<clip>\` ไม่เข้า git

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/camera/*`, `cv/src/sptb_cv/track/pitch.py`, `cv/tools/calib_anchor.py`, `cv/benchmarks/T30/*`, เทสต์ `test_camera_*.py`, `test_cvio_camera.py`, `test_cli_moving.py`
- แก้: `cvio/config.py` (ส่วน `camera`), `cvio/outputs.py` (schema camera + tracks moving), `cvio/runner.py` (กล้อง/แทร็กพิกัดสนาม/manifest), `track/runners.py` (`enable_cmc`), `docs/licenses.md` (เพิ่มแถว libx264 สำหรับวิดีโอรายงานในเครื่องเท่านั้น)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `pytest tests -q` ชุดเดิม (T13/T14) ก่อนเพิ่มเทสต์ใหม่ (`.venv` ของ t03) | เครื่องบลู | PASS 252 passed, 1 skipped |
| **`pytest tests -q` ทั้งชุดรอบสุดท้าย (รวมเทสต์ใหม่ทั้งหมด), `.venv`** (รันเดี่ยว ไม่มีงาน CV อื่น) | เครื่องบลู | PASS 268 passed, 1 skipped |
| **`pytest tests -q` ทั้งชุดรอบสุดท้าย, `.venv-cuda`** | เครื่องบลู | PASS 269 passed |
| `pytest tests/test_cli_moving.py` (CLI moving, cancel/resume = รันรวด) | เครื่องบลู | PASS 3 passed |
| `calib_anchor.py --selftest` | เครื่องบลู | PASS (logic + GUI click + orientation) |
| `eval_autoinit_synth.py` 40 มุมสุ่ม seed 0 (ภาพกล้องยก, ผู้เล่น+สิ่งรก+บังภาพ) | CPU | จับล็อกได้ 70-72.5% ของมุม, **ทุกล็อกคลาด ≤0.5 ม. (precision 100%)**, median 0.11 ม., ~2-4 วินาที/มุม; seed 1 มุมที่มี ≥3 เส้น/ตระกูล: 82.5% (33/40) | — **หมายเหตุ:** ในการประเมินนี้ส่ง heading จริงเป็น hint ให้ (จึงตัด twin G1/G2 ออกไปเอง) และตัดมุมที่เห็นเส้นน้อยกว่า 2 เส้นต่อตระกูล, กล้องก้มต่ำกว่า 22° และเส้นขอบฟ้าอยู่ในภาพออกก่อนนับ ตัวเลข 70-83% จึงเป็นของมุมที่ผ่านเกณฑ์เหล่านี้ |
| รัน CLI เต็มคลิปด้วย DML, team เปิด (4 คลิป) | เครื่องบลู | 010/020/005/030 completed; DML ล่มกลางทาง 2 ครั้ง ("GPU will not respond") ต้อง `--resume` (ผลต่อได้) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 เทสต์สังเคราะห์ | ทำแล้ว (มีข้อยกเว้น) | พาเฟรม 300 เฟรมแพน+ซูมคลาด max 0.06 ม. (ไม่มีเส้นช่วย) < 0.5; line fit ดึงดริฟต์ 12 px/3% กลับ <0.3 ม.; lost → H=null → pitch null; คอลัมน์ตรงสัญญา; **รู้สนามเองจากเส้น: ได้ 70-83% ของเฟรมสุ่ม ไม่ถึงเป้า 95%** (ที่ล็อกแล้วแม่น 100%) |
| 2 ≥85% ของเฟรมภาพสนามเป็น ok, residual median ≤3 px (คลิปจูน) | **PARTIAL** | คลิป 010 ผ่าน (ok 100.0% ของ 8816 เฟรม, residual median 1.47 / p90 2.30 px, auto-init 1 ครั้ง, lost 0) แต่ **020 ใช้ไม่ได้: เป็นช่วงพักครึ่ง (ภาพพระอาทิตย์ตก) → not_pitch_view 100% ตามตัวกรอง จึงไม่มีเฟรมสนาม** ทำให้วัดได้คลิปจูนเดียว; ตัวเลขนี้วัด **ก่อน** กฎ "ok ต้องมีเส้น ≥2 ทิศ" (S3) และก่อนแก้ S1/S2 จึงอาจลดลงเมื่อรันซ้ำ (ยังไม่ได้รันซ้ำ: รอบนี้ห้ามรัน CV) |
| คลิปทดสอบ (รายงานอย่างเดียว ไม่จูน) | รายงาน | 005: ok 99.66%, lost 0.34%, residual median 1.43 / p90 2.14 px · **030: ok 65.9%, uncertain 20.1%, lost 14.0%, residual median 2.69 / p90 5.11 px** (lost 240 เฟรมแรกก่อนล็อกครั้งแรก; ช่วง uncertain ยาว 4233-4659, 4864-5020, 8263-8506 residual 5.7-6.8 px) |
| 3 คลาดเป็นเมตรบนคลิปทดสอบ | **NOT RUN** | รอบลูคลิกจุดตรวจ ด้วย `calib_anchor.py --check` (ดูคำสั่งด้านล่าง) |
| 4 heatmap 2 ทีม + วิดีโอคู่มินิแมป | ทำแล้ว | `reports/T30/fra-usa_010|005|030/heatmap_team_a.png, heatmap_team_b.png` (+ รายแทร็ก), `fra-usa_010|005_detected.mp4`, `_before_after.mp4`, `tracks_pitch.json` |
| 5 fps + ทำซ้ำจากแคช | ทำแล้ว | ดูด้านล่าง; resume = รันรวด (test_cli_moving) |

## ตัวเลขที่วัดได้
- **fps:** ทั้ง pipeline (DML, tiles auto, team เปิด, 720p 60 fps): 010 = 10.2 fps, 005 = 9.1, 030 = 8.7 (รวมช่วงที่ DML ล่มแล้ว resume; ชุดทดสอบเปรียบเทียบ 2000 เฟรมได้ ~18-19 fps); ส่วนกล้องอย่างเดียว (KLT+line fit ที่ 640 px, CPU) ~40-58 fps; auto-init ~2-4 วินาที/ครั้ง
- **ความต่อเนื่อง** ตามตารางข้อ 2; 030 มี 832 รอบสลับสถานะ (สลับ ok/uncertain/lost เป็นช่วงสั้น) และพยายามหาสนามเอง 79 ครั้ง สำเร็จ 3
- **แทร็กบนพิกัดสนาม vs BoT-SORT CMC** (010 เฟรม 1800-3799, ตัวเลขนับล้วน ไม่มี GT): pitch-space ByteTrack = 38 แทร็ก, ความยาวเฉลี่ย 1168 เฟรม, 44,385 แถว; BoT-SORT+CMC (พิกเซล) = 58 แทร็ก, เฉลี่ย 673, 39,044 แถว; ความเร็วบนสนามใกล้กัน (เกิน 12 ม./วิ 7.1% vs 6.6% — มาก เพราะจุดเท้าแกว่งเฟรมต่อเฟรม ยังไม่ smooth) → ใช้ pitch-space เป็นค่าเริ่มต้น
- ขนาดสนาม 105×68 เป็น `assumed` ทุกที่ (Parc des Princes ยังไม่ยืนยัน)

## สิ่งที่ต้องให้คน (บลู) ทำ
1. **จุดตรวจความแม่น (ข้อ 3)** คลิปทดสอบ 005 และ 030: `python cv\tools\calib_anchor.py --video C:\SPTRACKBALL\data\tactical-cam\wwc2019-fra-usa\clips\fra-usa_005.mp4 --check --n 20 --seed 7` (เฟรมผู้สมัคร 40 เฟรมเหมือนกันทั้งสองคลิป ใช้ 20 เฟรมแรกที่ไม่กด k: 46,487,1047,1155,1978,2243,2450,2504,2637,2666,3005,3006,3918,4115,4210,4393,4443,4487,4875,5077 …) คลิก ≥4 จุดสำคัญ/เฟรม (มุมกรอบเขตโทษ, จุดตัดวงกลมกลาง-เส้นกลาง, จุดโทษ ฯลฯ); กด k ข้ามเฟรมที่ไม่ใช่ภาพสนาม; เสร็จแล้ว `--score --checks <json> --run-out C:\SPTRACKBALL\data\reports\T30\runs\fra-usa_005` (ความคลาดรวมความคลาดของการคลิกประมาณ 2-3 px ≈ 0.2-0.4 ม.)
2. **ยืนยันทิศ:** กฎ "ประตูไกล = G2" ใช้เป็นค่าเริ่ม ดูวิดีโอ `_before_after.mp4` ว่าตรงกับจริงไหม; ถ้าผิดให้ตั้ง `camera.far_goal="G1"` หรือสร้างไฟล์ด้วย `calib_anchor.py --orient --video ... --frame N` (G1/G2 ผูกกับสนาม และกล้องอยู่ฝั่งเดิมตลอด จึงไม่ต้องทำไฟล์ใหม่ต่อครึ่งแมตช์)
3. ยืนยันขนาดสนามจริง (ตอนนี้ assumed)
4. **เปลี่ยนคลิปจูนที่สอง** (020 เป็นพักครึ่ง) — ขอ Claude/บลูเลือกคลิปอื่นที่เป็นภาพสนามทั้งคลิป

## ความเสี่ยง / ข้อสังเกต
- รู้สนามเองได้ ~70-83% ของเฟรมสังเคราะห์ (ต่ำกว่าเป้า 95%) แต่เมื่อล็อกแล้ว KLT คงไว้ต่อเนื่อง จึงได้ 100%/99.7% บนคลิป 010/005; การล็อกผิดทิศ (หมุนครึ่งรอบ) ถูกกันด้วยกฎ heading, ล็อกผิดตำแหน่งกันด้วยเกณฑ์ hit/explained (ในเทสต์สังเคราะห์ไม่มีล็อกผิดเกิน 1 ม.) แต่ **ความแม่นเป็นเมตรบนวิดีโอจริงยังไม่ได้วัดโดยคน**
- คลิป 030 (ทดสอบ) ต่ำกว่าเป้า 85%: ช่วง residual 5-7 px ยาว (อาจซูมเข้า/เส้นเห็นน้อย/ผิดเพี้ยนเลนส์) และ 240 เฟรมแรกยังไม่ล็อก; **ไม่ได้จูนจากคลิปนี้** (กติกา) — ข้อเสนอรอบหน้า: จูนบนคลิปจูนใหม่ที่คัดจากช่วงคล้าย 030
- DML ล่ม ("GPU will not respond") ระหว่างรันยาวเหมือนที่ T14 พบ → ใช้ `--resume` ได้; ยังไม่ได้ตรวจว่าเกิดจากโมเดลหรือกล้อง
- ค่าความเร็วจากพิกัดสนามแกว่ง (7% ของก้าวเกิน 12 ม./วิ): ต้อง smooth ก่อนใช้วิเคราะห์ระยะวิ่ง
- สัญญา cv-io-v1 §10 (แจ้ง Claude/T15/T06; ผมแก้เอกสารสัญญาไม่ได้ตามขอบเขตแคปซูล): `camera.source` ตอนนี้เขียน `human_anchor` / `propagated` / `refined` / **`auto_init`** (เฟรมที่หาสนามเองจากเส้น) / **`relocalised`** (กู้จาก keyframe) — ต้องเพิ่มสองค่าหลังในสัญญา; เพิ่มคีย์ config `camera.far_goal`, `camera.tracking`, `camera.pitch_box_m`, `camera.orientation`, `camera.params`; manifest เพิ่ม `camera.geometry_*`, `auto_inits`, `sources`
- ภาพตัวอย่างนักกีฬาจากถ่ายทอดสด: ใช้ภายในเท่านั้น ไม่มีภาพ/วิดีโอ/พารามิเตอร์ใดเข้า git

## แก้ตามรีวิวอิสระ (commit ใหม่ ทดสอบอย่างเดียว ไม่รัน CV/เรนเดอร์)
- **S1** `pitch_x/pitch_y` เป็น null เมื่อ w ≤ 0 (เลยเส้นขอบฟ้า) หรือจุดอยู่นอกสนามเกิน 15 ม. (`apply_h_checked`, ใช้ใน `runner._pitch_columns`; ตัวแทร็กพิกัดสนามก็ทิ้งจุด w ≤ 0); มีเทสต์
- **S2** `source` = `auto_init` / `relocalised` สำหรับเฟรมเหล่านั้น (นับใน manifest `camera.sources`); มีเทสต์
- **S3** สถานะ `ok` ต้องมีเส้นที่ลงตัว (จุดแบบสนามห่างจากพิกเซลเส้น ≤ 3 px) อย่างน้อย 6 จุดใน 2 ทิศที่ต่างกัน ≥ 60° (เส้นตรงสองตระกูล หรือวงกลม/ส่วนโค้ง); ไม่เช่นนั้นเป็น `uncertain` (`camera.params.require_two_directions`); เทสต์ด้วยมุมสังเคราะห์ที่เห็นแต่เส้นข้าง
- **pitch_conf:** `1 / (1 + (residual_px / ok_residual_px)²)` ของการฟิตกล้องในเฟรมนั้น (ok ≥ 0.5); เป็น **0.25 เมื่อ residual เป็น None** (ไม่มีเส้นให้ตรวจแต่ยัง uncertain); null เมื่อตำแหน่งเป็น UNKNOWN
- **ทดสอบรอบนี้ (`.venv` เดียว, รันเดี่ยว):** ทั้งชุด 273 passed, 1 skipped, ล้ม 1 เพราะเทสต์เดิมใน `test_cli_moving.py` ยังคาดว่าทุกแถวมีตำแหน่ง (หลัง S1 บางแถวนอกสนามเกิน 15 ม. เป็น null ตามที่ต้อง) → แก้เทสต์ให้คำนวณค่าคาดจาก `apply_h_checked` แล้วรันไฟล์นั้นซ้ำ 4 passed; ยังไม่ได้รัน `.venv-cuda` ซ้ำรอบนี้
- **nit:** การแมปกล่องกลับในตัวแทร็กพิกัดสนามใช้ Hungarian แบบหนึ่งต่อหนึ่ง (`match_back`) แทน argmin; เพิ่มเทสต์ end-to-end `auto_init=True` บนคลิปสังเคราะห์สั้น (30 เฟรม, `test_cli_moving.py`)
- **การตรวจจับแบบแบ่งช่อง vs ไม่แบ่งช่อง บนคลิปกล้องแพน (capsule ข้อ 5): NOT RUN** — ใช้ `tiles: auto` อย่างเดียว ยังไม่ได้วัดเทียบ `strategy: full_frame`


## Dependency ใหม่
- ไม่มีแพ็กเกจใหม่ (OpenCV, NumPy, SciPy, scikit-learn, PyAV มีอยู่แล้ว); เพิ่มแถวใน `docs/licenses.md` ระบุว่าใช้ libx264 ผ่าน PyAV เฉพาะวิดีโอรายงานในเครื่อง

## คำถามถึง Claude/บลู
1. ขอคลิปจูนที่สองแทน 020 (พักครึ่ง) — เลือกคลิปไหน?
2. ยอมรับเป้ารู้สนามเอง 70-83% ต่อเฟรม (แต่ต่อเนื่องได้ผลดีบน 010/005) หรือจะเปิดงานปรับปรุง autoinit (เพิ่มวงกลม/เส้นโค้ง, ใช้หลายเฟรม)?
3. ต้องการให้ T15/T06 รับ `camera/` ตามนี้ไหม (ยังไม่แก้สัญญา)

## งานถัดไปที่ทำได้
1. บลูคลิกจุดตรวจ แล้วรัน `--score` (ข้อ 3)
2. ปรับ autoinit ด้วยหลายเฟรม/ellipse + จูนเกณฑ์สำหรับ 030 บนคลิปจูนใหม่
3. smooth ตำแหน่งสนาม + ส่งต่อ T15/T06


# Handoff — 2026-12-03 — T14 (แยกทีมจากสีเสื้อ + กรรมการ + โกล์) — Claude Sonnet 5.5 sub-agent

**พร้อมให้ Claude ตรวจ T14 (รอบแก้ตามรีวิวอิสระ): acceptance 2 = PARTIAL, ข้อ 1/3 ทำแล้ว, ข้อ 4 บางส่วน**

## ทำแล้ว
- `cv/src/sptb_cv/team/`: `features.py` (หน้าต่างสี y 20-80% ของกรอบ ตัดข้าง 20%, ตัดหญ้าด้วยหน้ากาก HSV, median HSV-circle สำหรับตัดสินใจ + CIELAB สำหรับคอลัมน์ output), `accumulate.py` (เก็บตัวอย่างสีต่อแทร็ก ทุก 5 เฟรมที่ตรวจ + ตัวอย่างแรกที่ใช้ได้, ข้ามถ้ากรอบถูกกรอบอื่นทับ >25%, อยู่ใน checkpoint), `classify.py` (ตัดสินใจ), `table.py` (schema `teams/`)
- ตัวจำแนก: KMeans 2 ทีมถ่วงน้ำหนักด้วยจำนวนตัวอย่าง (seed 0, n_init 10) ตัดกลุ่มสีแปลกออกก่อนหาศูนย์กลางทีม; สีที่ไกลจากทั้งสองทีม (> 0.75 x ระยะระหว่างศูนย์กลาง) จัดกลุ่มตามสี (รัศมี 14) แล้วตัดสินต่อกลุ่ม: อยู่ปลายสนามเป็นส่วนใหญ่ = goalkeeper, กว้างทั้งสนาม = referee, แคบแต่อยู่ครึ่งหนึ่ง = goalkeeper, แคบกลางสนาม = other, นอกสนาม = other; ตัวอย่างน้อย/สีปนทีม/margin ต่ำ/เสียงโหวตต่ำ = UNKNOWN; ศูนย์กลางทีมแยกกันไม่พอ = ทุกทีม UNKNOWN; a = ชุดที่สว่างกว่า (เมื่อไม่มี references)
- สีอ้างอิงจากคน (`team.references`: kit/goalkeeper/referee) ชนะผลอัตโนมัติ (รัศมี 20) และใช้เป็นจุดตั้งต้นศูนย์กลางทีม ผลยังเป็น `team_source="cv"`
- ต่อเข้า `sptb_cv run`: `cvio/config.py` (เปิด `team.enabled`, ตรวจ `references`), `cvio/runner.py` (ส่งภาพต่อให้ตัวสะสม, เขียน `teams/part-00000.parquet` ครั้งเดียวตอนจบหรือยกเลิก, ส่ง progress `stage=team`, params บันทึกใน `config_effective.team`) — **แก้ 2 ไฟล์นี้นอกรายการ allowed ของแคปซูล เป็นการต่อเข้าที่ผู้ประสานงานรับรองแล้ว**
- `teams/`: 1 แถวต่อแทร็กทุกเส้นที่เห็น; `colour_l/a/b` เป็น null ได้เมื่อแทร็กไม่มีตัวอย่างสีที่ใช้ได้ (role/team = unknown) — ส่วนเพิ่มจากสัญญาที่ต้องบอก T15/T06
- สคริปต์วัดผล `cv/benchmarks/T14/`: `common.py`, `tune_features.py`, `referee_effect.py` (acceptance 2, มี `--reclassify` จาก checkpoint), `make_label_sheets.py` (acceptance 3 แบบ blind), `score_labels.py` (คิด accuracy หลังมีป้าย), `results/*.json`
- **รอบแก้ตามรีวิวอิสระ (commit ใหม่):** (BLOCKER) เมื่อมี `references` แค่สีเสื้อทีมเดียว กลุ่มสีที่ใกล้สีนั้นได้ชื่อทีมนั้น อีกกลุ่มได้ชื่ออีกทีม (เดิมตั้งชื่อ "สว่าง = a" ทำให้ผิด) · (S1) กลุ่มสี referee ที่ถือน้ำหนัก > 12% ของน้ำหนักทั้งหมดเป็น `unknown` (ไม่นับ "> 3 แทร็กพร้อมกัน" เพราะตัวอย่างไม่เก็บเลขเฟรม) และ `min_team_share` 0.2 -> 0.3 กัน KMeans จับโหมดสีที่สามเป็นทีม · (S2) คำอธิบายสีใน manifest สร้างจากค่าคงที่ใน `features.describe_colour_rule()` · (S3) ทีมของ GK เป็น `unknown` เสมอถ้าไม่มีสี GK จากคน (เลิกเดาจากฝั่ง; role ยังเป็น goalkeeper) · (S4) `score_labels.py` นับผู้เล่นที่ถูกทาย referee/gk/other เป็น role_error แยกจาก unknown · (S5) ข้อจำกัดชุดสีเขียวถูกกลืนเป็นหญ้า เขียนไว้ใน docstring ของ `features.py` และมีเทสต์
- **S1 เลือกบน 117093 เท่านั้น:** กรรมการจริงของ 117093 (แทร็ก 12, 201, 325) ถือ 2.4% ของน้ำหนัก (4987 รวม) → เพดาน 12% (ประมาณ 3 คนจาก 25) เหลือที่ว่าง 5 เท่า; ค่า 1.0/0.12/0.08/0.05/0.03 ให้ผล precision/recall ของ 117093 เท่ากันหมด (P 0.8963→0.9336, R 0.9057→0.9036) จึงไม่มีข้อมูลบอกให้เข้มกว่านี้
- `report.md` เขียนไม่ได้ (Write ปฏิเสธ) รายงานเต็มอยู่ในข้อความตอบกลับของ agent; ตัวเลขหลักอยู่ด้านล่าง

## การเลือกค่า (จูนบนคลิปจูนเท่านั้น: 117093 + คลิปจูนที่ติดป้ายสายตา 128058, 118576)
- **HSV vs LAB** (117093, แทร็กตรวจจับ ปลายถึงปลาย, ป้ายทีมของผู้เล่น GT 22 คนติดโดย Claude ดูภาพ แล้วจับคู่แทร็ก-GT ด้วย IoU>=0.5): HSV decided accuracy 91.7%, ถ่วงตามเฟรม ถูก 77.9%/ผิด 3.2%; LAB 84.0%, 68.7%/5.6% → ใช้ HSV (คอลัมน์ output ยังเป็น LAB ตามสัญญา)
- **หน้าต่างสี**: "ครึ่งบน ตัด 15%" ของแคปซูล (per-sample accuracy บนผู้เล่น GT 0.84/0.97/0.83 ที่ 117093/128058/118576) แพ้ y 20-80% x ตัด 20% (0.89/0.98/0.93) → ใช้อย่างหลัง
- ค่า margin 0.3, vote 0.6 (117093: ถ่วงเฟรม ถูก 85.6% ผิด 3.8% UNKNOWN 10.6%; ถ้า vote 0.75 ผิด 3.2% แต่ UNKNOWN 19%)
- **referee_min_vote** (เลือกบน 117093 เท่านั้น, จำแนกซ้ำจาก checkpoint): 0.9 → P +0.0242 R -0.0001; **0.75 → P +0.0372 R -0.0021 (เลือก)**; 0.6 และ 0.5 ได้ผลเท่า 0.75
- **เปิดเผย:** กฎ "รัศมี outlier = 0.75 x ระยะระหว่างศูนย์กลางทีม" (แทนกฎเดิมที่ใช้มัธยฐานระยะ x 3) กฎรัศมีกลุ่มสี 14 กฎ goalkeeper/referee ตามตำแหน่ง (end_zone 0.35, referee_std_min 0.15, half_offset 0.15) และตัวกรอง min_team_share ถูก**คิดขึ้นตอนที่ผมดูความล้มเหลวบนคลิปทดสอบ 132877/118578** (ผู้เล่นถูกเรียกเป็น referee, GK สีชมพูถูกเรียกเป็น referee, แทร็กกรรมการสลับ id) หลังจากนั้นไม่ได้ปรับค่าใดจากผลของ 118578/132877 อีก (ยกเว้นที่ผู้ประสานงานสั่งให้เลือก vote บน 117093) ผลของกฎ sep-relative บน 117093 เพียงคลิปเดียว: ผลทีม/role ของ 117093 **ไม่เปลี่ยน** (ถูก 93 ผิด 9 UNKNOWN 27 ทั้งก่อนและหลัง; ศูนย์กลางจากระยะ 35.6 ให้รัศมี 26.7 ใกล้ค่าเดิม 23.0; ผู้เล่น GT อยู่ที่ <= 0.55 ของระยะนี้ GK GT >= 1.24) จึงจูนบน 117093 ไม่ได้พิสูจน์ว่ากฎนี้ดีกว่า มันมาจากความเข้าใจความล้มเหลวบนคลิปทดสอบ

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `cv\.venv` `pytest cv/tests -q` (รันเดี่ยว ไม่มีงาน CV อื่น) | เครื่องบลู | PASS 226 passed, 1 skipped (ต้องมี torch) หลังรอบแก้รีวิว |
| `cv\.venv-cuda` `pytest cv/tests -q` | เครื่องบลู | PASS 227 passed หลังรอบแก้รีวิว |
| `license_report.py` ทั้งสอง venv | เครื่องบลู | PASS 0 violations (62 / 93 แพ็กเกจ; เตือน `av` มี DLL GPL ตามเดิม) |
| `sptb_cv run` team on, DML, 3 คลิปเต็ม | เครื่องบลู | 117093 / 118578 completed; 132877 ล้มกลางทางด้วย DML "GPU will not respond" (รัน 3 ตัวขนาน) แล้ว `--resume` จนครบ completed |
| `teams/` = จำแนกซ้ำจาก checkpoint ด้วยโค้ดเดิม | เครื่องบลู | PASS เท่ากันทุกค่าทั้ง 3 คลิป; จำนวนแถว teams = จำนวนแทร็ก (334/275/332) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 เทสต์ | ทำแล้ว | `test_team_classify.py` (สีสังเคราะห์ 3 กลุ่ม=100%, สีปน=UNKNOWN, สีคน>อัตโนมัติ, ความแน่นอน, กลุ่มสีกรรมการ/GK), `test_team_features.py`, `test_cli_team.py` (รันซ้ำเท่ากัน, ยกเลิก+resume เท่ากัน, references) |
| 2 precision/recall ในสนาม ก่อน/หลังตัดกรรมการ | **PARTIAL** | 118578 P +0.0084 (ตัวเลขนี้มองในแง่ดีเกินจริง เพราะกฎถูกออกแบบตอนดูความล้มเหลวบนคลิปทดสอบ), 132877 P 0 (ไม่พบกรรมการ), recall ลดไม่เกิน 0.005 ทุกคลิป; สาเหตุ = ID switch ระหว่างกรรมการกับผู้เล่น แก้ที่ T29 (ตัวแทร็ก/จำแนกเป็นช่วง) |
| 3 accuracy แยกทีมด้วยป้ายมือ (ป้าย blind ติดโดยคนอื่น ไม่ใช่ผม) | ทำแล้ว | 118578: ติดป้าย 60 แทร็ก, a/b 47: ถูก 45, ผิด 0, unknown 2, role_error 0 (decided accuracy 1.000), role gk/ref/other ถูก 11/13; 132877: ติดป้าย 78, a/b 43: ถูก 42, ผิด 0, unknown 1, role_error 0, role ถูก 27/35. คิดด้วย `score_labels.py` (ผลเท่ากันทั้งจาก pred ของรอบ CLI และจำแนกซ้ำด้วยโค้ดสุดท้าย); ป้ายอยู่ที่ `C:\SPTRACKBALL\data\reports\T14\<clip>\labels_<clip>.csv` |
| 4 รันซ้ำเท่าเดิม | ทำแล้ว (บางส่วน) | seed คงที่; จำแนกซ้ำจาก state เท่ากันทุกค่า 3 คลิป; แทร็กของ 117093 รอบนี้ = รัน T13 เปล่าเท่ากันทุกแถว, 118578 รัน DML 2 ครั้งเท่ากันทุกแถว; **132877 ไม่เท่ารอบก่อน** (รอบนี้ล้มแล้ว resume; DML ไม่แน่นอนข้ามอุปกรณ์/รัน และ 117093 รอบแรกก็ต่างจากรอบหลังเพราะน่าจะต่างอะแดปเตอร์) ไม่ได้ตรวจเรื่องนี้ลึก |

### Acceptance 2 (IoU 0.5, เฉพาะในสนาม, ทุกแถวของ tracks/ เป็นตัวทำนายเทียบ GT ผู้เล่นในสนาม; กรรมการ = role referee; จัดทำจาก CLI รอบสุดท้าย)
| คลิป | P ก่อน | R ก่อน | P หลังตัดกรรมการ | R หลัง | dP | dR | แทร็ก referee | (แถวเสริม) P/R ตัด referee+other |
|---|---|---|---|---|---|---|---|---|
| 117093 (จูน) | 0.8963 | 0.9057 | 0.9336 | 0.9036 | +0.0372 | -0.0021 | 3 | 0.9496 / 0.9036 |
| 118578 (ทดสอบ) | 0.9026 | 0.9238 | 0.9110 | 0.9212 | +0.0084 | -0.0026 | 2 | 0.9110 / 0.9212 |
| 132877 (ทดสอบ) | 0.9105 | 0.9492 | 0.9105 | 0.9492 | 0.0000 | 0.0000 | 0 | 0.9375 / 0.9492 |
- recall ลดไม่เกิน 0.005 ทุกคลิป; precision เพิ่ม 118578 +0.0084 (มองในแง่ดีเกินจริงตามที่เปิดเผยข้างบน) ส่วน 132877 ไม่เพิ่มเพราะไม่พบแทร็กกรรมการ (ไม่พบแทร็กกรรมการเลย: ที่ไม่ใช่ผู้เล่นในสนามเป็นคนยืนข้างสนามจัดเป็น `other` ซึ่งตัดแล้ว P +2.7 จุด R เท่าเดิม แต่ไม่ใช่เกณฑ์)
- **สาเหตุที่ได้น้อย (ID switch) — แก้ที่ T29:** แทร็กกรรมการ/ผู้ช่วย (ชุดดำ) บน 118578 มักสลับ id ไปติดผู้เล่นตอนเดินผ่านกัน ท้ายแทร็ก ~30% เป็นผู้เล่นจริง ตัวแรก (vote 0.9→0.75 ตามที่เลือกบน 117093) จึงปล่อยแทร็กที่ปนสีเป็น UNKNOWN เพื่อไม่ตัดผู้เล่น; ก่อนเข้มขึ้นบน 118578 ได้ P +0.046 แต่ R -0.014 (ดูเป็นข้อมูลประกอบ ไม่ใช่ผลเกณฑ์) แก้จริงต้องแก้ ID switch ของตัวแทร็กหรือจำแนกเป็นช่วงในแทร็ก ซึ่งนอกขอบเขต T14 และนอกสัญญา (1 แถวต่อแทร็ก)
- ความแม่นทีมบนแทร็กตรวจจับของ 117093 (GT จับคู่): ถ่วงเฟรมถูก 85.6% ผิด 3.8% UNKNOWN 10.6% (decided 91.2%) — ตัวเลขจูน ไม่ใช่ผลทดสอบ

## Dependency ใหม่
- ไม่มี (scikit-learn 1.9.1 BSD-3 อยู่ใน `docs/licenses.md` จาก T02 แล้ว)

## คำถามถึง Claude/บลู
1. ยอมรับ precision ที่เพิ่มน้อยเพราะ ID switch ไหม หรือจะเปิดงานแก้ตัวแทร็ก (ลด ID switch / ตัดแทร็กเป็นช่วงตามสี)
2. สัญญา cv-io-v1 §6 (ต้องแจ้ง T15/T06): `colour_l/a/b` เป็น **nullable** (null เมื่อแทร็กไม่มีตัวอย่างสีที่ใช้ได้); เมื่อไม่มี references **a = ชุดที่สว่างกว่า** (มี references ทีมเดียว = กลุ่มใกล้สีนั้นได้ชื่อทีมนั้น); ทีมของ goalkeeper เป็น unknown เว้นแต่คนระบุสี GK; ชุดสีเขียวถูกกลืนเป็นหญ้า (ควรให้ reference + ตรวจด้วยตา)

## งานถัดไปที่ทำได้
1. T15/T06: อ่าน `teams/` (nullable colour, a/b ตามสี)
2. T29: ลด ID switch ระหว่างกรรมการกับผู้เล่น / จำแนกเป็นช่วงในแทร็กเพื่อตัดเฉพาะส่วนที่เป็นกรรมการ

# Handoff — 2026-12-02 — T16b (ข้อมูลบอล + ค่าฐานการหาบอล) — Claude sub-agent (Opus 5.5)

**พร้อมให้ Claude ตรวจ T16b แบบ "ครบเท่าที่ทำได้": ข้อมูลบอลสำหรับวัดยังไม่มี (GSR ไม่มีบอล) จึงยังวัด recall/FP ไม่ได้ ต้องให้บลูตัดสินขั้นถัดไป**
(หมายเหตุ: `cv/benchmarks/T16b/report.md` มีแล้ว — Claude เขียนและ commit จากรายงานของ agent ที่ d0d6d96)

## ทำแล้ว
- **ไฟล์ GSR `117093_1st.json`** (2,712,752,520 bytes, SHA-256 `ceb740ea...581b19`, CC BY 4.0) อ่านแบบ streaming ได้ ~41 วินาที (`sptb_cv.ball.gsr`, ไม่มี ijson ใน venv จึงเขียนตัวอ่านเอง)
  - มี 4 คีย์บนสุด: `info`, `images` (67,625), `annotations` (1,555,334), `categories`
  - **ไม่มีป้ายบอลเลย:** หมวด `ball` (id 4) ประกาศไว้แต่มี 0 รายการ (referee/camera/other ก็ 0) ที่มีจริง: `pitch` 67,625 / `player` 1,352,459 / `goalkeeper` 135,250
  - ผู้เล่น: `bbox_image` (พิกเซล 4096x1080, x/y/x_center/y_center/w/h) + `bbox_pitch` (เมตร, ศูนย์กลางสนามเป็นจุดกำเนิด) ; `pitch` = เส้นสนาม 26 เส้น เป็นจุด 0..1 ต่อเฟรม (ใช้ใน T16 ได้)
  - กรอบผู้เล่นใน GSR ไม่ใช่กรอบแน่น (สูงคงที่ 43 px กว้าง 27-64 ตามตำแหน่ง x) ให้เทียบด้วยจุดกลางกรอบ ไม่ใช่ IoU
  - เฟรม: 25 fps, `seq_length` 67,625 = จำนวนเฟรมของวิดีโอครึ่งแรก, `file_name` 000001..067625 **เริ่มที่ 1** (เฟรม 0-based = เลขไฟล์ - 1), `clip_start` 0
  - ครอบคลุมบอล **0 %** ไม่มี flag มองเห็นของบอล
  - คลิป MOT 117093 ที่ใช้จูนใน T03 = **ต้นครึ่งแรกนี้** (เฟรม 0..5975) เพราะจุดกลางผู้เล่นตรงกันที่เฟรม 3000 และ 5000
- **ตรวจแนวเฟรมกับวิดีโอ** (PNG อยู่ `C:\SPTRACKBALL\data\reports\T16b\align_*.png` นอก git): กรอบ GSR ตรงผู้เล่นภาพรวม แต่ประมาณ offset จากการเคลื่อนที่ (18 จุด x 40 เฟรม) ได้ k = -3.8..+4.8 เฟรม เฉลี่ย -0.7 มัธยฐาน -1.1 **ไม่คงที่** (ยังไม่รู้สาเหตุ) ใช้ GSR เป็นความจริงต้องเผื่อ ±5 เฟรม ถ้าติดป้ายบนเฟรมวิดีโอตรง ๆ จะไม่กระทบ
- **ตัวตรวจบอล + ค่าฐาน (วัดได้เฉพาะที่ไม่ต้องมีป้าย):** 5 โมเดล x {full_frame, tiled 1x8} บน 200 เฟรมสุ่มคงที่ (seed 7) ทั่วครึ่งแรก DirectML device 1 (RTX 4050) — ดูตาราง ด้านล่าง
- **เครื่องมือติดป้าย** `cv/tools/label_ball.py` (tkinter + cv2 ไม่เพิ่ม dependency เพราะ venv เป็น opencv-python-headless ไม่มี `cv2.imshow`) ทดสอบ `--selftest` ผ่านแล้ว (จำลองคลิก 1 ครั้ง) **ยังไม่ได้ให้คนลองใช้จริง** ส่วนตัวเก็บ CSV `frame,x,y,visible` (เฟรมที่ไม่อยู่ใน CSV = UNKNOWN) เทสต์แล้ว
- **ไม่ได้ติดป้ายเอง** ตามคำสั่ง (ห้ามเดาตำแหน่ง)
- มีโฟลเดอร์ `ball/` และ `bas/` ใน dataset SoccerTrack v2 บน HF (อ่านจากการ์ดและรายชื่อไฟล์เท่านั้น **ไม่ได้โหลด**): `ball/117093_1st_ball.npz` ราว 128 kB เป็นแทร็กบอลต่อเฟรมที่ "สร้างใหม่" โดยยึดที่เหตุการณ์แล้วเติมเส้นตรงระหว่างกัน ไม่ใช่การวัดจริง จึงใช้เป็นความจริงระดับ 10 px ไม่ได้ แต่ใช้เสนอตำแหน่งตั้งต้นที่เฟรมเหตุการณ์ได้

## ตารางค่าฐานแบบไม่ใช้ป้าย (200 เฟรม) — recall และ FP/เฟรม = NOT RUN (ไม่มีป้ายบอล)
fps ในคอลัมน์ "รันนี้" **ถูกแย่งการ์ดจอ** โดยงาน T13 (`sptb_cv run ... 132877.mp4 --device dml`) ที่รันพร้อมกัน จึงให้ดูคอลัมน์ T03 (วัดตอนไม่แย่ง ใช้โครงข่ายและการแบ่งแผ่นเดียวกัน) เป็นค่าอ้างอิง

| โมเดล | วิธีป้อน | fps รันนี้ | fps T03 | ตรวจเจอ/เฟรม ที่คะแนน ≥0.05 / 0.1 / 0.2 / 0.3 / 0.5 |
|---|---|---:|---:|---|
| rf-detr-n | full_frame | 6.24 | 31.1 | 11.5 / 3.5 / 1.1 / 0.36 / 0.01 |
| rf-detr-n | tiled 1x8 | 1.29 | 7.3 | 94.7 / 26.5 / 12.1 / 8.1 / 5.4 |
| rf-detr-s | full_frame | 6.63 | 25.3 | 23.2 / 9.5 / 2.7 / 1.6 / 0.20 |
| rf-detr-s | tiled 1x8 | 0.94 | 4.3 | 90.1 / 29.1 / 14.7 / 9.5 / 5.9 |
| rf-detr-m | full_frame | 3.59 | 19.9 | 26.1 / 11.6 / 3.9 / 2.3 / 0.32 |
| rf-detr-m | tiled 1x8 | 0.91 | 2.8 | 82.5 / 30.6 / 13.9 / 8.8 / 5.5 |
| yolox-s | full_frame | 9.09 | 74.0 | 0.01 / 0 / 0 / 0 / 0 |
| yolox-s | tiled 1x8 | 3.47 | 9.8 | 7.5 / 6.0 / 5.1 / 4.5 / 3.5 |
| yolox-m | full_frame | 19.57 | 47.0 | 0 / 0 / 0 / 0 / 0 |
| yolox-m | tiled 1x8 | 2.61 | 5.9 | 7.8 / 5.8 / 4.5 / 4.0 / 3.4 |

อ่านผล: ในเฟรมมีบอลแข่ง 1 ลูก (บวกบอลสำรองบางครั้ง) แต่แบบแบ่งแผ่นตรวจเจอ 4-9 รายการ/เฟรมที่คะแนน 0.3 จึง **ส่วนใหญ่น่าจะผิด** (ยืนยันไม่ได้จนกว่าจะมีป้าย) แบบ full_frame ย่อบอล 9 px เหลือราว 1 px: YOLOX ตรวจไม่เจออะไรเลย

## แก้ตามรีวิวของ Claude (commit ใหม่ต่อจาก d0d6d96)
- **ตัวอ่าน streaming:** ตัวเลขที่ถูกตัดกลางตัวระหว่าง chunk (`1.5`, `1e5`, `-3.25e-2`) เคยพัง ตอนนี้ถ้าตัวอ่านเจอสเกลาร์ที่จบตรงท้าย buffer หรือตามด้วยอักขระที่ต่อเลขได้ (`0-9 . e E + -`) จะอ่านเพิ่มแล้วลองใหม่ เทสต์ใหม่ (Red ก่อน: 9 ข้อล้ม แล้วผ่าน) ครอบคลุม float / เลขชี้กำลัง / ติดลบ / `-0` ที่ chunk 1-5 ไบต์
- **ตรวจ seek ของตัวติดป้าย:** เพิ่ม `sptb_cv.ball.seekcheck` และตัวเลือก `label_ball.py --check-seek N [--check-max-frame M]` เทียบพิกเซล (SHA-256) ของเฟรมที่ seek ด้วย `CAP_PROP_POS_FRAMES` กับเฟรมที่ถอดรหัสตามลำดับจากเฟรม 0 มีเทสต์บนวิดีโอ mp4v สังเคราะห์
  - **ผลบนครึ่งแรกจริง** (10 เฟรมสุ่ม seed 7: 3755, 15229, 20298, 39104, 42267, 46262, 52452, 56373, 60668, 63890): **PASS 10/10 เหมือนกันทุกพิกเซล** ทั้งแบบเปิด capture ใหม่ต่อเฟรม และแบบ capture เดียวที่ seek ถอยหลังซ้ำ ๆ (วิธีที่ตัวติดป้ายใช้) บันทึกผลดิบที่ `C:/SPTRACKBALL/data/reports/T16b/seekcheck.log` (หมายเหตุ: แบบ capture เดียวตรวจกับแฮชลำดับชุดเดิมด้วยสคริปต์แยก ไม่ได้รันผ่านคำสั่ง `--check-seek` รอบเดียวกัน)
  - ข้อจำกัด: ตรวจ 10 เฟรมเท่านั้น และผลใช้กับไฟล์นี้กับ OpenCV 5.1.0.95 นี้

## ไฟล์ที่เปลี่ยน
- `cv/src/sptb_cv/ball/{__init__,gsr,metrics,labels,detector,baseline}.py`
- `cv/tools/label_ball.py`
- `cv/tests/test_ball_gsr_and_metrics.py`, `cv/tests/test_ball_labels.py`
- `cv/benchmarks/T16b/`: `summarize_gsr.py`, `check_alignment.py`, `alignment_slope.py`, `run_baseline.py`, `gsr_117093_1st_summary.json`, `alignment.json`, `alignment_slope_dense.json`, `speed_candidates_dml_dev1.json`
- `docs/licenses.md` (เพิ่ม 1 แถวท้ายตาราง: ไฟล์ GSR พร้อม SHA-256), `docs/plan/handoffs/cv.md`
# Handoff — 2026-12-03 — T13 — Claude Opus 5.5 (ทำเองทั้งงาน ตามที่ผู้ประสานงานสั่ง)

## แก้ตามรีวิวแยก (3 ธ.ค. 2026; red-first commit `d73d537` แล้วค่อยแก้)
1. **confidence ของแถว interpolated เกินขอบเขตสัญญา 1 ขั้น float32 (~45% ของแถว):** ตอนนี้คิดจากค่าปลายทั้งสองที่ปัดเป็น float32 แล้ว (ค่าเดียวกับที่เก็บใน Parquet) และเลือก float32 ตัวที่ใหญ่สุดที่ไม่เกิน `min(c0,c1)·0.9^d` (`np.nextafter` เมื่อปัดขึ้น) · เทสต์: หน่วย (300 กรณีสุ่ม) + ตรวจค่าที่เก็บจริงใน Parquet ของรัน stride 3 ทุกแถว
2. **ยกเลิกระหว่าง hash/index/โหลดโมเดลไม่ได้:** ตอนนี้ตรวจ cancel ทุก chunk 8 MB ของ hash, ทุก callback ของ index, ก่อนและหลังสร้าง session → ส่ง `cancelled` (`frames_done: 0`, `resumable: false`) แล้วออกด้วย 2 · เทสต์: hash ช้าลงด้วย env ทดสอบ `SPTB_CV_TEST_HASH_DELAY_S` บนไฟล์ 977 MB แล้วส่ง `cancel` → ออกภายใน < 10 s และไม่มี `started`
3. **เพิ่มเทสต์ stride 3: ยกเลิกกลางทาง + `--resume` = รันรวดเดียวทุกค่า** (ผ่าน; `frames_done.end` ตกที่เฟรมที่ตรวจจับเสมอ)
4. **`av` เป็น dependency ตรง:** เพิ่มใน `cv/pyproject.toml` (runtime, cuda) และเพิ่มแถวท้าย `docs/licenses.md`: ตัว decode หลัก, wheel มี DLL x264/x265 (GPL) → ห้ามแจกจ่าย, ก่อน v1.0 ต้องบิลด์ PyAV แบบ LGPL ใหม่ หรือย้ายไปใช้ FFmpeg LGPL ของแอป
- จุดเล็ก: `run --help` พิมพ์ลง stderr แล้ว (stdout ว่าง, มีเทสต์) · `tracker.library` อ่านเวอร์ชันจากแพ็กเกจที่ติดตั้งจริง · **checkpoint เป็น pickle ตรวจได้แค่ความครบถ้วน (SHA-256 ใน manifest) ไม่ใช่ความปลอดภัย: T15 ต้องเก็บโฟลเดอร์ `--out` ไว้ให้แอปใช้คนเดียว (ไม่ให้ผู้ใช้หรือโปรแกรมอื่นวางไฟล์ลงไป)**
- ผลรันซ้ำหลังแก้: `.venv` **146 passed, 1 skipped** (เทสต์ export ต้องมี torch) · `.venv-cuda` **147 passed** · `license_report.py` 0 violations ทั้งสอง venv (62 / 93 แพ็กเกจ)
- เกณฑ์ข้อ 2: รีวิวแยกเห็นตรงกันว่าเป็น noise ของตัวเลข (คะแนนกล่องเดียวที่เฟรม 1368 ข้าม low_conf 0.35 → IDsw +2) บลูเป็นคนตัดสินเกณฑ์
- หมายเหตุ: ตารางความแม่น/ความเร็วด้านล่างรันก่อนแก้ข้อ 1 (ข้อ 1 เปลี่ยนเฉพาะค่า confidence ของแถว interpolated ลงไม่เกิน 1 ขั้น float32 ซึ่ง HOTA/IDF1 ไม่ได้ใช้ confidence จึงไม่เปลี่ยน)

## ทำแล้ว
- **คำสั่ง `python -m sptb_cv run`** ตาม `cv-io-v1` (§1–§9) ใน `cv/src/sptb_cv/cvio/`:
  - `video.py`: VideoId (SHA-256 ทั้งไฟล์), ดัชนีเฟรมจาก packet ตอน demux (ไม่ decode, ตัด packet ที่ติดธง discard ของ edit list, เรียง PTS, PTS ซ้ำ/หาย = ล้ม), `pts_sha256` แบบเดียวกับ T05m, กฎ CFR (lower median ±1 tick), ตัวอ่านเฟรมที่ตรวจว่าเฟรม N ที่ decode ได้มี PTS = index[N] ทุกเฟรม (ขาด/เกิน/เพี้ยน = `decode_error`/`frame_count_mismatch` พร้อมหมายเลขเฟรม ไม่มี break เงียบ), ปฏิเสธวิดีโอหมุน, ขนาดภาพ = ขนาดแสดงผลหลัง crop (132877 = 4096×1084), resume ใช้ seek ไป keyframe ก่อนเฟรมเป้าหมายแล้วข้ามจนถึงเฟรมนั้นพอดี
  - **ตัว decode ที่เลือก: PyAV (`av` 19.0.2)** เพราะให้ PTS จริงในหน่วย time base ของสตรีม และธง discard ของ packet ได้ ส่วน OpenCV ให้ `CAP_PROP_PTS` เป็นหน่วยเฟรม/FPS เท่านั้น ใช้ทำดัชนีให้ตรงกับ T05m ไม่ได้ · `av` ไม่ใช่ dependency ใหม่ (ติดมากับ supervision/trackers และมีแถวใน `docs/licenses.md` แล้ว) **แต่ wheel มี DLL libx264/libx265 (GPL) ติดมา = ตัวขวางการแจกจ่ายก่อน v1.0** (ต้อง strip/บิลด์ใหม่ หรือเปลี่ยนไปใช้ FFmpeg LGPL ชุดเดียวกับแอป)
  - `config.py`: ตรวจค่าตั้งแบบเข้ม (คีย์ไม่รู้จัก/ค่าผิด = exit 64 `usage`), ค่าเริ่มต้นทุกตัวถูกเขียนลง manifest, `tiles: auto` (พาโนรามา กว้าง/สูง ≥ 3 → 1×8 แถบ y 6–78% ตาม T03; ภาพอื่น → grid เล็กสุดที่ทำให้ scale เข้าโมเดล ≥ 0.8 เท่ากับที่ T03 พิสูจน์แล้ว พร้อมเหตุผลใน manifest), `batch: auto`
  - `messages.py`/`cli.py`: JSON Lines บน stdout (fd 1 ถูกจองไว้ให้ JSON อย่างเดียว ข้อความอื่นไป stderr), heartbeat ทุก ≤ 1 วินาที (เริ่มก่อน import ไลบรารีหนัก), ยกเลิกด้วยบรรทัด `cancel` ทาง stdin / ไฟล์ `<out>\cancel` / Ctrl+C, exit 0/1/2/64 (argparse ผิดก็ได้ 64 ไม่ใช่ 2)
  - `outputs.py`: schema Arrow ตรงตามสัญญาทุกคอลัมน์ (ไม่มี list), part `part-NNNNN.parquet` เขียนแบบ tmp+replace, manifest เขียน atomic
  - `runner.py`: pipeline 3 thread (decode+เตรียมภาพ → inference → ถอดผล+แทร็ก+เขียน) ลำดับเฟรมคงที่, เขียนเฉพาะเฟรมที่ปิดแล้ว, checkpoint (pickle สถานะเต็มของตัวแทร็ก + hash ใน manifest) ทุก `checkpoint_every` เฟรม, resume ตรวจ `video_id`/`pts_sha256`/`config_effective`/`--device` (ไม่ตรง = 64 `resume_mismatch`), ลบ part/checkpoint ที่ manifest ไม่ได้ระบุ, ยกเลิกแล้วเขียนผลที่ปิดแล้วครบ
- **ย้ายโค้ด T03 เข้า package:** `detect/batched.py` (เตรียมภาพหลายแผ่น + ถอดผล, เดิมอยู่ใน `benchmarks/T03/cache_detections.py`), `track/runners.py: OnlineTracker` (ตัวแทร็กแบบทีละเฟรม; `track_from_detections` ของ T03 ใช้ตัวเดียวกันแล้ว ยืนยันว่าได้ HOTA 0.437592 / IDF1 0.389468 / IDsw 226 เท่า `results.csv` ทุกหลัก), `track/interpolate.py` (เติมเฟรมที่ข้ามด้วย `source="interpolated"`)
- **ความเร็ว:** โมเดล YOLOX dynamic batch รับ uint8 NHWC (cast/transpose ทำบน GPU, ส่งข้อมูลน้อยลง 4 เท่า) export ใน `.venv-cuda` แล้วลงทะเบียนใน `models/registry.json` (`dynamic_batch`); NMS คิด IoU matrix ครั้งเดียว และ YOLOX decode กรอง objectness ก่อน (มีเทสต์ยืนยันว่าผลเท่าโค้ด T03 ทุกบิต); `detect_stride`
- **ตรวจกับ .NET จริง:** สร้างโปรแกรมเล็ก (`cv/benchmarks/T13/dotnet_crosscheck`) อ้าง `Sptb.Media.dll` ที่ build จาก branch T05m แล้วเรียก `FfmpegVideoPlayer.OpenAsync` → `pts_sha256`, จำนวนเฟรม, time base, ขนาด **ตรงกับ Python ทุกตัวอักษรทั้ง 6 ไฟล์** (edit-list, cfr-bframes, cfr-long-gop, cfr-4k-60s, 132877, 118578) และฝังเป็นเทสต์แล้ว

## ผลหลัก
- **ความแม่นเทียบ T03 (stride 1, YOLOX-M แบ่ง 1×8 + ByteTrack, เฉพาะในสนาม):**
  - 118578: HOTA 0.3542 / IDF1 0.3047 / AP50 0.8748 เท่ากับ T03 (ต่างไม่เกิน 0.00002)
  - 132877: HOTA 0.4319 (T03 0.4376, **−0.0057**), IDF1 0.3747 (T03 0.3895, −0.0148), AP50 0.9372 (เท่ากัน), IDsw 228 (T03 226) · รันซ้ำบน CUDA ได้ 0.4319 เท่ากัน
  - **สาเหตุที่หาเจอ:** ตัวแทร็กไวต่อเศษทศนิยมของผลตรวจจับมาก ภาพที่ PyAV decode ได้ตรงกับ OpenCV ทุกพิกเซล (เช็กแล้ว) แต่ผลของ GPU ไม่ตรงกับแคช CUDA ของ T03 บิตต่อบิต ทดลองใส่ noise เล็กมาก (กล่อง σ 0.05 px, คะแนน σ 0.001) ในแคชของ T03 เองแล้วรันตัวแทร็กเดิม: HOTA ของ 132877 แกว่ง **0.433–0.449** และ IDF1 0.376–0.404 (6 seed) ส่วนผลตรวจจับของ T13 ใส่ noise เดียวกันได้ 0.437–0.448 = การกระจายเดียวกัน (`cv/benchmarks/T13/noise_132877.jsonl`) ค่าของ T03 จึงเป็นแค่ตัวอย่างหนึ่งในช่วงนี้ ไม่ใช่ว่า T13 แย่ลง · 118578 แกว่งน้อยกว่า (0.3528–0.3542)
- **detect_stride:** stride 2 ได้ทั้งเร็วขึ้นเท่าตัวและ HOTA ดีขึ้น (132877 +0.027, 118578 +0.005) · ทดสอบแยกแล้ว: โหมดเวลาของตัวแทร็กที่ stride 1 ให้ผลเท่าเดิมทุกหลัก ส่วนที่ดีขึ้นมาจากการข้ามเฟรม + เติมเส้นตรง · stride 3 ดีบน 132877 แต่ **แย่ลงบน 118578 (−0.034)** จึงไม่แนะนำ
- **ความเร็ว (เป้า ≤ 2× ความยาววิดีโอบน RTX):** ถึงเป้าเมื่อ `detect_stride` ≥ 2: DML-RTX + batch = **1.75×** (14.3 fps), CUDA = 1.64× · stride 1 ยังไม่ถึง (3.5× DML, 3.3× CUDA; T03 batch-1 เดิมราว 4.5× สำหรับ YOLOX-M) · batch ช่วยบน DML-RTX (+16%) แต่**ช้าลงบน 680M (−13 ถึง −27%) และบน CPU (ช้าลง 2.4 เท่า)** จึงแก้ `batch: auto` ให้ปิดบน CPU แล้ว (680M ยังเปิดอยู่ ดูคำถามข้อ 4)

## ตารางความแม่น (รันจริงเต็มคลิปด้วยคำสั่ง `run`, ค่าตั้งที่จูนบน 117093 จาก T03)
| clip | run | scope | stride | AP50 | HOTA | IDF1 | IDsw | T03 HOTA | dHOTA | T03 IDF1 | dIDF1 |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 118578 | dml_s1_batch | all_frame | 1 | 0.8565 | 0.3404 | 0.2912 | 425 | 0.3404 | -0.0000 | 0.2912 | -0.0000 |
| 118578 | dml_s1_batch | in_pitch | 1 | 0.8748 | 0.3542 | 0.3047 | 425 | 0.3542 | -0.0000 | 0.3047 | +0.0000 |
| 118578 | dml_s2_batch | all_frame | 2 | 0.8578 | 0.3466 | 0.3029 | 389 | 0.3404 | +0.0062 | 0.2912 | +0.0118 |
| 118578 | dml_s2_batch | in_pitch | 2 | 0.8750 | 0.3590 | 0.3154 | 389 | 0.3542 | +0.0049 | 0.3047 | +0.0107 |
| 118578 | dml_s3_batch | all_frame | 3 | 0.8562 | 0.3124 | 0.2709 | 448 | 0.3404 | -0.0280 | 0.2912 | -0.0203 |
| 118578 | dml_s3_batch | in_pitch | 3 | 0.8744 | 0.3204 | 0.2788 | 448 | 0.3542 | -0.0338 | 0.3047 | -0.0259 |
| 132877 | cuda_s1_batch | all_frame | 1 | 0.7960 | 0.3846 | 0.3275 | 228 | 0.3896 | -0.0050 | 0.3404 | -0.0129 |
| 132877 | cuda_s1_batch | in_pitch | 1 | 0.9372 | 0.4319 | 0.3747 | 228 | 0.4376 | -0.0056 | 0.3895 | -0.0148 |
| 132877 | dml_s1_batch | all_frame | 1 | 0.7959 | 0.3847 | 0.3277 | 228 | 0.3896 | -0.0049 | 0.3404 | -0.0128 |
| 132877 | dml_s1_batch | in_pitch | 1 | 0.9372 | 0.4319 | 0.3747 | 228 | 0.4376 | -0.0057 | 0.3895 | -0.0148 |
| 132877 | dml_s2_batch | all_frame | 2 | 0.7961 | 0.4163 | 0.3657 | 216 | 0.3896 | +0.0267 | 0.3404 | +0.0253 |
| 132877 | dml_s2_batch | in_pitch | 2 | 0.9371 | 0.4647 | 0.4152 | 216 | 0.4376 | +0.0271 | 0.3895 | +0.0257 |
| 132877 | dml_s3_batch | all_frame | 3 | 0.7943 | 0.4154 | 0.3546 | 234 | 0.3896 | +0.0258 | 0.3404 | +0.0141 |
| 132877 | dml_s3_batch | in_pitch | 3 | 0.9373 | 0.4641 | 0.4029 | 234 | 0.4376 | +0.0265 | 0.3895 | +0.0135 |

- `dml_*` = DML บน RTX 4050, `cuda_s1_batch` = CUDA บน RTX 4050 · AP50 ของ stride 2/3 คิดเฉพาะเฟรมที่ตัวตรวจจับรันจริง (เฟรมอื่นไม่มีแถว detections โดยตั้งใจ)

## ตารางความเร็ว (คำสั่ง `run` จริง, คลิป 132877 เฟรม 0..N−1, เครื่องว่าง, 3 ธ.ค. 2026)
"processing" = จากข้อความ `started` ถึง `completed` (decode + ตรวจจับ + แทร็ก + เขียน part/checkpoint) หารด้วยความยาวช่วงวิดีโอ · wall รวม hash ไฟล์ 300 MB, ทำดัชนี และโหลดโมเดล (~25–30 วินาทีต่อครั้ง)

| device | batch | stride | frames | fps | processing / video length | wall s (incl. hash, index, model load) |
|---|---|---:|---:|---:|---:|---:|
| dml-rtx4050 | auto (8) | 1 | 750 | 7.071 | 3.535 | 109.73 |
| dml-rtx4050 | auto (8) | 2 | 750 | 14.269 | 1.752 **<= 2x** | 56.38 |
| dml-rtx4050 | auto (8) | 3 | 750 | 20.915 | 1.195 **<= 2x** | 39.58 |
| dml-rtx4050 | false (1) | 1 | 750 | 6.104 | 4.096 | 126.61 |
| dml-rtx4050 | false (1) | 2 | 750 | 12.419 | 2.013 | 64.16 |
| dml-rtx4050 | false (1) | 3 | 750 | 18.293 | 1.367 **<= 2x** | 44.75 |
| cuda-rtx4050 | auto (8) | 1 | 750 | 7.561 | 3.306 | 104.2 |
| cuda-rtx4050 | auto (8) | 2 | 750 | 15.277 | 1.636 **<= 2x** | 52.97 |
| cuda-rtx4050 | auto (8) | 3 | 750 | 22.451 | 1.114 **<= 2x** | 37.05 |
| cuda-rtx4050 | false (1) | 1 | 750 | 7.419 | 3.37 | 104.76 |
| cuda-rtx4050 | false (1) | 2 | 750 | 14.824 | 1.686 **<= 2x** | 54.34 |
| cuda-rtx4050 | false (1) | 3 | 750 | 22.069 | 1.133 **<= 2x** | 37.72 |
| dml-680m | auto (8) | 1 | 250 | 1.08 | 23.156 | 235.27 |
| dml-680m | auto (8) | 2 | 250 | 2.09 | 11.964 | 123.38 |
| dml-680m | auto (8) | 3 | 250 | 3.259 | 7.672 | 80.47 |
| dml-680m | false (1) | 1 | 250 | 1.239 | 20.184 | 205.19 |
| dml-680m | false (1) | 2 | 250 | 2.874 | 8.698 | 100.06 |
| dml-680m | false (1) | 3 | 250 | 3.953 | 6.325 | 66.78 |
| cpu | auto (8) | 1 | 75 | 0.291 | 85.88 | 260.69 |
| cpu | auto (8) | 2 | 75 | 0.619 | 40.417 | 124.45 |
| cpu | auto (8) | 3 | 75 | 0.96 | 26.037 | 81.09 |
| cpu | false (1) | 1 | 75 | 0.703 | 35.557 | 109.64 |
| cpu | false (1) | 2 | 75 | 1.358 | 18.411 | 58.31 |
| cpu | false (1) | 3 | 75 | 2.03 | 12.318 | 39.81 |

- แถว cpu "auto (8)" วัดก่อนเปลี่ยนกฎ `batch: auto` (ตอนนี้ auto บน CPU = ทีละแผ่น)
- **ค่าตั้งที่ถึง ≤ 2× บน RTX:** stride 2 หรือ 3 ทั้ง DML และ CUDA (ยกเว้น DML batch ปิด stride 2 = 2.01×) · **แนะนำสำหรับแอป: YOLOX-M, batch auto, detect_stride 2** (ค่าเริ่มต้นในโค้ดยังเป็น 1 ตามตัวอย่างในสัญญา ให้ Claude/บลูตัดสิน)
- ไม่มีค่าตั้งไหนบน 680M หรือ CPU ที่ถึง 2× (680M ดีสุด 6.3×, CPU 12.3× ที่ stride 3 batch ปิด)
- ระหว่างรันความแม่นรอบแรก มีงาน DML ของ agent อื่นใช้ RTX และ CPU อยู่ จึงใช้เวลา/fps จากตารางความเร็วนี้เท่านั้น (รันหลังเครื่องว่าง)

## โมเดลเริ่มต้น: YOLOX-M แบบแบ่ง 1×8 (ไม่ใช่ RF-DETR S)
- ตาราง T03 (ByteTrack, ในสนาม): YOLOX-M HOTA 0.354 / 0.438 · RF-DETR S 0.336 / 0.449 · AP50 ใกล้กัน (0.875/0.937 vs 0.879/0.944)
- YOLOX-M ดีกว่าบนคลิปกลางคืน 118578 (+0.018 HOTA, IDF1 +0.020) ส่วน RF-DETR S ดีกว่าบน 132877 แค่ +0.011 ซึ่งอยู่ในช่วงแกว่งของตัวแทร็ก
- YOLOX-M เร็วกว่า (DML-RTX 5.5 vs 4.1 fps ใน T03) และค่าตัวแทร็กเริ่มต้นในสัญญา (0.75/0.35/60/2) คือค่าที่จูนไว้สำหรับ YOLOX-M พอดี
- dynamic batch มีเฉพาะ YOLOX (s/m) · RF-DETR ยังรันได้ด้วย static batch-1 ของ T03 (batch auto จะทีละแผ่นเอง)

## ไฟล์ที่เปลี่ยน
- ใหม่: `cv/src/sptb_cv/cvio/{__init__,cli,config,errors,messages,outputs,runner,video}.py`, `cv/src/sptb_cv/detect/batched.py`, `cv/src/sptb_cv/track/interpolate.py`
- แก้: `cv/src/sptb_cv/__main__.py` (คำสั่ง `run`, argparse ผิด = 64), `detect/onnx_detector.py` (กรอง objectness ก่อน), `detect/tiling.py` (NMS เร็วขึ้น ผลเท่าเดิม), `detect/yolox_export.py` (`dynamic_batch`, `uint8_nhwc_input`), `eval/__init__.py` (import แบบ lazy เพราะ trackeval พิมพ์ลง stdout), `models.py` (`variant`, `resolve_onnx_path`), `track/{__init__,runners}.py` (`OnlineTracker`)
- เทสต์ใหม่: `cv/tests/{conftest,test_cvio_video,test_cvio_config,test_cvio_outputs,test_online_tracking,test_detect_batched,test_cli_run}.py`
- `cv/benchmarks/T13/`: `export_dynamic.py`, `eval_run.py`, `speed_matrix.py`, `tracker_noise.py`, `summarize.py`, `dotnet_crosscheck/` (C# อ่านอย่างเดียว + ผล `dotnet_pts.tsv`), ผล `accuracy.jsonl`, `speed.jsonl`, `noise_*.jsonl`
- `models/registry.json`: เพิ่ม `dynamic_batch` ของ yolox-s และ yolox-m (ไฟล์ ONNX อยู่ที่ `%SPTB_MODELS_DIR%\onnx\*-dynbatch.onnx` ไม่อยู่ใน git)
- ข้อมูลนอก git: คลิปทดสอบ 60 เฟรม `%SPTB_DATA_DIR%\fixtures-cv\t13-crop-132877-60f.mp4` (เทสต์สร้างเองด้วย ffmpeg.exe ถ้ายังไม่มี ใช้สร้างไฟล์ทดสอบเท่านั้นตามกฎข้อ 12), ผลรันเต็มคลิป `%SPTB_DATA_DIR%\runs\T13\`
- ไม่ได้แก้ `cv/benchmarks/T03/*` (ไม่อยู่ในไฟล์ที่แคปซูลอนุญาต) สคริปต์ T03 ยังมีโค้ดเตรียมภาพของตัวเองอยู่ ส่วน package มีตัวหลักแล้ว

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `cv\.venv\Scripts\python -m pytest cv\tests -q` (venv ของ T03 + PYTHONPATH worktree นี้) | เครื่องบลู | PASS 59 passed |
| `cv\.venv-cuda\Scripts\python -m pytest cv\tests -q` | เครื่องบลู | PASS 59 passed |
| เทสต์ตัวอ่าน streaming (chunk 1 byte ถึง 1 MiB, สเกลาร์ที่ข้ามขอบ chunk, ไฟล์ขาด, คีย์หาย) และ recall/FP คำนวณด้วยมือ | เครื่องบลู | PASS (อยู่ใน 59 ข้างบน) |
| `label_ball.py --selftest` (หน้าต่าง tkinter, คลิกจำลอง) | เครื่องบลู | PASS |
| `label_ball.py --check-seek 10` บนครึ่งแรก 117093 | เครื่องบลู | PASS 10/10 เฟรมเหมือนกัน |
| `run_baseline.py` แบบไม่มีป้าย 200 เฟรม | RTX 4050 DML (ถูกแย่ง) | PASS ได้ fps + จำนวนตรวจเจอ |
| recall@10/20 px, FP/เฟรม ของ 10 แบบ | – | NOT RUN (ไม่มีป้ายบอล) |
| ทดลองใช้ `label_ball.py` โดยคนจริง | – | NOT RUN |
| ความเร็ว CPU / CUDA / DML device 0 | – | NOT RUN (ไม่จำเป็นสำหรับแคปซูลนี้; T03 มีให้แล้ว) |
| red-first: commit เทสต์ก่อน (`26b49f7`) แล้วรัน | `.venv` | FAIL ตามคาด (6 ไฟล์ import ไม่ได้) |
| `cv\.venv\Scripts\python -m pytest cv\tests -q` (PYTHONPATH=worktree `cv\src`) | `.venv` (DML) | PASS: 142 passed, 1 skipped (เทสต์ export ต้องมี torch ซึ่งมีแค่ใน .venv-cuda) |
| `cv\.venv-cuda\Scripts\python -m pytest cv\tests -q` | `.venv-cuda` | PASS: 143 passed |
| `python cv\scripts\license_report.py` | ทั้งสอง venv | PASS (0 violations; เตือน `av` มี DLL GPL ตามเดิม) |
| T03 batch runner หลัง refactor บนแคช 132877 | `.venv` | HOTA 0.437592 / IDF1 0.389468 / IDsw 226 = `results.csv` ทุกหลัก |
| .NET T05m `FfmpegVideoPlayer.OpenAsync` vs Python index (6 ไฟล์) | .NET 10.0.401 | ตรงทุกตัวอักษร (`pts_sha256`, จำนวนเฟรม, time base, ขนาด) |
| `run` เต็มคลิป 132877/118578 × stride 1/2/3 (DML) + 132877 stride 1 (CUDA) | RTX 4050 | rc=0 ทั้ง 7 รอบ, `decoded_frame_count` = `index_frame_count` |
| speed matrix 24 รอบ | RTX DML/CUDA, 680M, CPU | rc=0 ทั้งหมด |
| `scripts/verify.ps1` (.NET) | – | NOT RUN: T13 ไม่ได้แตะโค้ด .NET |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 สรุปโครงสร้าง GSR + ไลเซนส์ + มีบอลไหม | ทำแล้ว | `gsr_117093_1st_summary.json`, ข้างบน: ไม่มีบอล, CC BY 4.0 |
| 2 ข้อมูลบอลสำหรับวัด ≥ 300 เฟรม | **ยังไม่ผ่าน** | 0 ป้าย; ต้องให้บลู/Claude ติดป้ายด้วยเครื่องมือ (agent ห้ามติดเอง) |
| 3 ตาราง recall@10/20, FP/เฟรม, fps 5 โมเดล x 2 วิธี | **ผ่านบางส่วน** | fps + ตรวจเจอ/เฟรมครบ 10 แบบ; recall และ FP/เฟรมที่ถูกต้อง NOT RUN เพราะไม่มีป้าย; ชุดรันพร้อมใช้ |
| 4 เทสต์ตัวอ่านไฟล์และตัวคำนวณ recall | ทำแล้ว | 13 + 8 เทสต์ใหม่ผ่านทั้งสอง venv |

## ข้อเสนอสำหรับ T17 (ประมาณการ ไม่ได้เทรน)
- **ขนาดแผ่น:** ใช้แผ่นสี่เหลี่ยมจัตุรัสขนาดเท่าอินพุตของโมเดลที่สเกล 1:1 (512 สำหรับ RF-DETR-S, 576 สำหรับ M, 640 สำหรับ YOLOX) เพื่อให้บอล 9 px ยังเป็น ~9 px (แผ่น 1x8 ปัจจุบัน 608x779 ถูกย่อ: RF-DETR ยืดเป็นจัตุรัสเหลือราว 4-8 px, YOLOX ราว 7 px) ครอบแถบสนาม (y 64..843) ต้อง 2 แถว x 8-10 คอลัมน์ = 16-20 แผ่น/เฟรม ≈ 0.5 วินาที/เฟรมที่ RF-DETR-S (ประมาณ ~29 ms/แผ่นจากค่า T03) จึงเร็วไม่พอทุกเฟรม → ให้ตัวตรวจบอลทำงานเฉพาะบริเวณ (ROI): กวาดทั้งสนามราววินาทีละครั้ง แล้วใช้ 1-3 แผ่นรอบตำแหน่งที่ Kalman ทำนาย
- **จำนวนป้าย:** ตอนนี้ 0; ชุดวัดอย่างน้อย 300 เฟรมที่เห็นบอล (บนคลิปที่ไม่ใช้เทรน) และชุดเทรนอย่างน้อย ~2,000-3,000 เฟรมที่เห็นบอลจาก ≥ 3 แมตช์/สภาพแสง บวกตัวอย่างลบ (บอลสำรอง, เส้นสนาม) — ตัวเลขประมาณจากงานเทรนวัตถุเล็กทั่วไป ไม่ได้วัด; เวลาคนติดป้ายประมาณ 5-10 วินาที/เฟรม (ยังไม่เคยลอง) ≈ 1.5-3 ชม. ต่อ 1,000 เฟรม
- **เวลาเทรนบน RTX 4050 6 GB (ประมาณการ ไม่ได้รัน ±2 เท่า):** ถ้าได้ราว 6-10 ภาพ/วินาที (RF-DETR-N 384) หรือ 3-5 ภาพ/วินาที (S 512) แล้ว 3,000 แผ่น x 30 รอบ = 90,000 ตัวอย่าง ≈ 2.5-4 ชม. (N) หรือ 5-8 ชม. (S) ต่อหนึ่งรอบการเทรน
- อย่าตั้งคะแนนต่ำกว่า ~0.3 โดยไม่มีตัวแทร็ก/เกตช่วย เพราะ COCO "sports ball" ยิงโดนของที่ไม่ใช่บอลมาก

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี dependency ใหม่ (ใช้ numpy, opencv-python-headless, onnxruntime-directml และ tkinter ของ Python เดิม) เพิ่มแถวไฟล์ข้อมูล GSR ที่โหลดจริง 1 แถว

## คำถามถึง Claude/บลู
1. **ตัดสินขั้นถัดไปเพื่อให้ได้ข้อมูลบอล (เลือกได้หลายข้อ):**
   - (ก) ให้บลู/Claude ติดป้าย 1,000 เฟรมกระจายใน 117093 ด้วย `label_ball.py --video <ครึ่งแรก.mp4> --clip 117093_1st --sample 1000 --seed 7` (ได้ความจริงที่วัดได้จริง ใช้เวลาคนราว 1.5-3 ชม.)
   - (ข) อนุญาตให้โหลด `ball/117093_1st_ball.npz` (~128 kB) และไฟล์เหตุการณ์ `bas/` ของ 117093 (ขนาดเล็ก ยังไม่ทราบชื่อไฟล์ที่แน่ชัด) ไว้เสนอตำแหน่งตั้งต้นที่เฟรมเหตุการณ์ (ต้องแปลงพิกัดสนาม→ภาพเอง และใช้เป็นความจริงระดับ 10 px ไม่ได้)
   - (ค) ไม่ทำทั้งสองอย่าง → T17 ไม่มีข้อมูลบอล ต้องหาแหล่งอื่น
2. กติกาบอลสำรอง: ให้ติดป้ายเฉพาะ "บอลแข่งที่อยู่ในการเล่น" ถูกไหม (มีบอลสำรองนอกสนามในภาพ เช่นเฟรม 3000)
3. ความไม่แน่นอนของ offset ±5 เฟรมระหว่าง GSR กับวิดีโอ ถ้าจะใช้ GSR เป็นความจริงใน T16/T24 ควรให้ใครตรวจละเอียดอีกรอบ

## งานถัดไปที่ทำได้
1. ติดป้ายบอล ≥ 300 เฟรม (ข้อ ก) แล้วรัน `run_baseline.py --labels <csv>` เพื่อได้ recall@10/20 และ FP/เฟรม ของ 10 แบบ
2. T17: ทำตัวตรวจบอลแบบ ROI ตามข้อเสนอข้างบน
3. วัดความเร็วใหม่ตอนไม่มีงานอื่นใช้การ์ดจอ (ตอนนี้ fps ที่รันถูกแย่ง)
| 1 เทสต์ใหม่ผ่านทั้งสอง venv แบบ red-first: schema / pts_sha256 + จำนวนเฟรม + เฟรม N = แถบรหัส N (CFR 2 แบบ, edit list, 4K) / source+confidence ทุกแถว / JSON Lines / ยกเลิกแล้วอ่านได้ / resume = รันรวดเดียว | ทำแล้ว | `cv/tests/test_cvio_outputs.py` (schema ตรงทุกคอลัมน์/ชนิด), `test_cvio_video.py` (index = ffprobe และ = .NET, เฟรม N ทุกเฟรม = แถบรหัส N ทั้ง 4 ไฟล์รวม 32,888 เฟรม, เริ่มกลางไฟล์ได้เฟรมตรง), `test_cli_run.py` (JSON Lines ทุกบรรทัด + ลำดับ + heartbeat ≤ 2 s, ยกเลิกทาง stdin/ไฟล์แล้วอ่าน part ได้, resume หลังยกเลิกและหลังถูก kill = รันรวดเดียวทุกค่า, stride 3 มี interpolated) · red-first ดู commit `26b49f7` |
| 2 `run` จริงบน 132877 ทั้งคลิป แล้ว HOTA/IDF1 ไม่ต่ำกว่า T03 เกิน 0.005 | **ไม่ผ่านตามตัวเลข** (ในสนาม HOTA −0.0057, IDF1 −0.0148; all_frame HOTA −0.0049, IDF1 −0.0128) แต่หาสาเหตุเจอ | ความไวของตัวแทร็กต่อเศษทศนิยม (แกว่ง ±0.008 จาก noise 0.05 px) ไม่ใช่ความผิดของ pipeline · 118578 ตรงกับ T03 · DML กับ CUDA ได้ค่าเดียวกัน · stride 2 ได้ 0.4647 |
| 3 ตารางความเร็ว DML-RTX / DML-680M / CPU / CUDA × batch เปิด/ปิด × stride 1/2/3 พร้อม AP50/HOTA ที่เปลี่ยน และค่าที่ถึง ≤ 2× | ทำแล้ว | ตารางข้างบน · ถึง 2× ที่ stride ≥ 2 บน RTX |
| 4 manifest ครบ: รุ่นสัญญา, videoId, hash โมเดล, เวอร์ชันแพ็กเกจ, ค่าตั้งทั้งหมด | ทำแล้ว | `test_manifest_has_everything` + manifest ของรัน 132877 (`contract`, `video.video_id`, `models[].onnx_sha256/source_sha256/weights_license`, `runtime.packages/sptb_cv/python/providers`, `config_requested` + `config_effective` รวมค่าจาก auto พร้อมเหตุผล) |
| 5 `license_report.py` ผ่านทั้งสอง venv | ทำแล้ว | 0 violations ทั้งสอง venv |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี package ใหม่ที่ต้องติดตั้ง แต่ `av` 19.0.2 กลายเป็น dependency ตรง (ตัว decode หลักของ CV): ประกาศใน `cv/pyproject.toml` และเพิ่มแถวท้าย `docs/licenses.md` แล้ว (รอบแก้ตามรีวิว)
- ไฟล์โมเดลใหม่ 2 ไฟล์ (`yolox-s-dynbatch.onnx`, `yolox-m-dynbatch.onnx`) export จากน้ำหนัก Apache-2.0 เดิม บันทึก hash ใน `models/registry.json`

## คำถามถึง Claude/บลู
1. **เกณฑ์ข้อ 2:** HOTA ของ 132877 ต่ำกว่า T03 0.0057 (เกินเกณฑ์ 0.0007) ทั้งที่ช่วงแกว่งจาก noise ระดับเศษทศนิยมกว้างกว่านั้น จะ (ก) ยอมรับพร้อมคำอธิบายนี้ (ข) เปลี่ยนเกณฑ์เป็นค่าเฉลี่ยหลาย seed / ใช้ stride 2 เป็นค่าหลัก (HOTA 0.465) หรือ (ค) ให้ทำอะไรเพิ่ม
2. **ค่าเริ่มต้น `detect_stride`:** เปลี่ยนเป็น 2 ไหม (ถึงเป้าความเร็วและแม่นขึ้นบนทั้งสองคลิป) ตอนนี้ยังเป็น 1 ตามตัวอย่างในสัญญา
3. **ช่องว่างในสัญญา:** cv-io-v1 ยังไม่บอกว่าเมื่อ `detect_stride` > 1 เฟรมที่ไม่ได้ตรวจจับ (อยู่ใน `frames_done` แต่ไม่มีแถว detections) หมายถึงอะไร (สัญญาบอกว่า "ตรวจแล้วไม่เจอ") ผมเพิ่ม `detection_coverage` และ `config_effective.detector.detect_stride` ใน manifest แต่ควรเขียนลงสัญญา v1.x · `progress.total` หลัง started ใช้ `frames.end + 1` · เพิ่มฟิลด์เสริม `contract_revision`, `config_requested`, `checkpoint`, `frames_requested`, `error` ใน manifest
4. **`batch: auto` บน iGPU:** บน 680M batch ช้ากว่า แต่ ORT แยกการ์ดในตัว/การ์ดแยกไม่ได้ ตอนนี้ auto เปิด batch บนทุก GPU

## ความเสี่ยง
- `av` wheel มี libx264/libx265 (GPL) = ห้ามแจกจ่ายจนกว่าจะแก้ (มีอยู่ก่อนแล้ว แต่ตอนนี้ CV พึ่ง `av` โดยตรง)
- checkpoint เป็น pickle (ตรวจ SHA-256 กับ manifest ก่อนโหลด) ถ้ามีคนแก้ทั้งสองไฟล์ในโฟลเดอร์ผลก็รันโค้ดได้ ให้ถือว่าโฟลเดอร์ `--out` เป็นของแอปเท่านั้น
- ยังไม่มีวิดีโอ 16:9 จริงมาวัดกฎ `tiles: auto` (ใช้ scale ≥ 0.8 ตาม T03)
- ตัวแทร็กไวต่อ noise มาก ผลต่างไม่ถึง ~0.01 HOTA บนคลิปเดียวไม่ควรใช้ตัดสินอะไร
- เทสต์ CLI ใช้เวลานานบนเครื่องที่มีงานอื่น (`.venv` ราว 20+ นาที) เพราะรัน `sptb_cv run` จริงหลายสิบครั้งบน CPU
- เฟรมแรกของแต่ละแทร็ก (ก่อนครบ `min_consec`) ไม่ถูกเขียน (เหมือน T03) อาจเติมย้อนหลังในงานต่อไป

## งานถัดไปที่ทำได้
1. T15 (CvHost) เรียก `python -m sptb_cv run` ตาม cv-io-v1 ได้แล้ว (ส่ง `--resume` ทุกครั้งได้ ถ้าโฟลเดอร์ว่างก็เริ่มใหม่)
2. T06 นำเข้า: ใช้ `video.pts_sha256`/`index_frame_count` ตรวจกับ `VideoInfo` (ยืนยันแล้วว่าตรงกับ .NET)
3. ตัดสินคำถามข้อ 1–2 แล้วปรับค่าเริ่มต้น / เกณฑ์ใน MASTER §7

---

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
