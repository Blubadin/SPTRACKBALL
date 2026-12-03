# Handoffs — lane cv (ใหม่สุดอยู่บนสุด)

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
