# Handoffs — lane tag (ใหม่สุดอยู่บนสุด)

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

### ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: เทสต์ logic 51 ตัวกับ stub ที่โยน `NotImplementedException` | Win11 7735HS | FAIL 50 / PASS 1 (ตามคาด) แล้วเขียนจริง → PASS 51/51; เทสต์ hash 2 ตัวทำ red→green แยกอีกรอบ |
| เทสต์ระดับ player (ไฟล์จริง) | Win11 | เขียน**หลัง**โค้ด player (ไม่ใช่ red-first) — รายงานตามจริง |
| `dotnet test tests/Sptb.Media.Tests` (Debug, ไม่รวมเทสต์ช้า) | Win11 | PASS 81/81 (รอบแรก 7.0 นาที; หลังแก้ cache window เหลือ 2.5 นาทีเฉพาะชุด accuracy) |
| `SPTB_MEDIA_SLOW_TESTS=1` เทสต์ช้า 2 ตัว | Win11 | PASS 2/2 |
| `powershell -NoProfile -File scripts/verify.ps1` | Win11 | PASS (`VERIFY PASSED`, 0 warning) |
| `scripts/make-frame-fixtures.ps1 -Only edit-list.mp4,cfr-4k-60s.mp4` และ `-Only rotated.mp4` | Win11 (ffmpeg ในเครื่องใช้สร้างไฟล์ทดสอบเท่านั้น) | PASS |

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
