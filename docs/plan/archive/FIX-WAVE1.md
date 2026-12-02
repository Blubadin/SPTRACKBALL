# งานแก้หลังรีวิว Wave 1 (T01, T02, T04)

Claude ตรวจเมื่อ 2026-11-27: ทั้ง 3 งาน **merge ได้หลังแก้จุดเล็ก** ส่วน T03 ยังรันอยู่ ห้ามรบกวน

## ตั้งค่า
- เปิด session ปกติ (ไม่ต้องใช้ Orchestra) โมเดล **Neon · medium**
- ทำทีละ worktree ตามลำดับ T01 → T02 → T04
- **ห้ามแตะ** `C:\SPTRACKBALL_WT\t03` และ `C:\SPTRACKBALL\data\cache` เพราะ T03 กำลังรันอยู่

```text
อ่าน AGENTS.md ก่อน แล้วแก้งานตามผลรีวิวของ Claude 3 ข้อด้านล่าง
แต่ละข้อทำใน worktree ของงานนั้นเท่านั้น และ commit ใหม่บน branch เดิม ห้าม amend, ห้าม merge, ห้าม rebase
ห้ามแตะ C:\SPTRACKBALL_WT\t03 และ C:\SPTRACKBALL\data\cache เพราะ T03 กำลังรันอยู่

[T01] worktree C:\SPTRACKBALL_WT\t01 branch task/t01-skeleton
1. scripts/verify.ps1: ตอนหา SDK 10.0.401 ไม่เจอ สคริปต์ต้อง exit 2 ตามแคปซูล
   ตอนนี้ได้ exit 1 เพราะ Write-Error ภายใต้ $ErrorActionPreference="Stop" โยน error ก่อนถึง exit 2
   ให้เปลี่ยน Write-Error ทั้ง 2 จุด (ราวบรรทัด 67 และ 81) เป็น [Console]::Error.WriteLine(...)
   ไฟล์ต้องเป็น ASCII ล้วนเหมือนเดิม
2. ทดสอบจริง: ตั้ง SPTB_DOTNET เป็น path ที่ไม่มีอยู่ และตั้ง LOCALAPPDATA ไปที่โฟลเดอร์ว่างชั่วคราว แล้วรัน verify.ps1 ต้องได้ exit 2
   จากนั้นรันแบบปกติ ต้องได้ exit 0
3. เพิ่มผลการทดสอบไว้บนสุดของ docs/plan/handoffs/core.md

[T02] worktree C:\SPTRACKBALL_WT\t02 branch task/t02-cv-env
1. (red-first) cv/scripts/license_report.py: regex ใน _FORBIDDEN_PATTERNS จับ GPL ไม่ครบ
   - ให้เพิ่มเทสต์แบบ parametrize ก่อน แล้วดูให้ล้มจริง
   - ค่าที่ต้องถูกตีว่า "ห้ามใช้": "GPLv3", "GPLv2+", "GNU General Public License v3 (GPLv3)", "GNU General Public License", "AGPLv3", "GNU Affero General Public License v3"
   - ค่าที่ต้องผ่าน: "LGPL-3.0-or-later", "GNU Lesser General Public License v2 or later (LGPLv2+)", "LGPLv3", "MIT", "Apache-2.0", "BSD-3-Clause"
   - จากนั้นแก้ regex ให้เทสต์ผ่านทั้งหมด
2. แพ็กเกจ av (PyAV ที่ติดมากับ supervision) มี libx264 และ libx265 ซึ่งเป็น GPL อยู่ข้างใน
   - ให้ license_report.py พิมพ์ WARNING ชัดเจนสำหรับ av แทนการผ่านเงียบ ๆ ด้วย ALLOWLIST โดยยังไม่ต้องทำให้ exit 1
   - ข้อความ WARNING ต้องบอกว่า "ห้ามแจกจ่าย ต้องแก้ก่อน v1.0"
3. runtime.py และคำสั่ง doctor: หลังสร้าง InferenceSession ให้เทียบ session.get_providers()[0] กับ provider ที่เลือกไว้
   - ถ้าไม่ตรง (ORT ถอยไปใช้ CPU เงียบ ๆ) ให้ doctor รายงาน "provider_fallback": true และ exit code ไม่เป็น 0
   - เพิ่มเทสต์ด้วย
4. รัน pytest ใน .venv และ .venv-cuda และรัน license_report.py ทั้งสอง venv แล้วเขียนผลไว้บนสุดของ docs/plan/handoffs/cv.md

[T04] worktree C:\SPTRACKBALL_WT\t04 branch task/t04-video-spike (แก้เอกสารอย่างเดียว ไม่ต้องแก้โค้ด)
1. docs/licenses.md แก้ได้เฉพาะแถวที่ branch นี้เพิ่มเอง
   - แถว VideoLAN.LibVLC.Windows ให้เพิ่มหมายเหตุว่าแพ็กเกจนี้มี plugins/codec/libx26410b_plugin.dll ซึ่งเป็น GPL-2.0+ ถ้าวันหนึ่งจะแจกจ่าย libvlc ต้องลบไฟล์นี้ออก
   - แถว FFmpeg ให้เพิ่มแหล่ง source ที่ LGPL ต้องมี: https://github.com/FFmpeg/FFmpeg/commit/836df4e858 และ commit หรือ tag ของ BtbN/FFmpeg-Builds ที่ใช้
   - แถว FFmpeg ให้หมายเหตุด้วยว่า BtbN ลบไฟล์ release เก่าเป็นระยะ จึงต้องสำรอง zip ไว้นอก data\
2. spikes/T04/report.md ให้แก้ 5 จุด:
   - เรื่องไม่กะพริบ: เปลี่ยนคำเป็น "พบภาพวาดทับใน 10/10 ตัวอย่างจาก RenderTargetBitmap แต่ยังไม่ได้วัดการกะพริบบนจอจริง"
   - §3.1: เขียนให้ชัดว่าคะแนนต่ำของ LibVLC และ MediaFoundation มาจากส่วนหนึ่งของตัวทดสอบเอง: seek ด้วย n*1000/fps, ไม่ชดเชย start offset และรอแค่ 180 ms ตายตัว
   - ตัวเลขที่อ้างว่ามาจาก "previous run" แต่ไม่มีไฟล์ JSON รองรับ ให้ลบออก หรือติดป้ายว่า UNVERIFIED
   - ระบุว่าเล่น 4K ที่ 1× ได้แค่ 22.3–22.5 fps ซึ่งต่ำกว่า 25
   - เพิ่มในหัวข้อความเสี่ยงสำหรับ T05: (ก) ต้องรวบรวม notice ของไลบรารีที่ link แบบ static อยู่ใน DLL ของ BtbN (ข) frame index ต้องเช็ก PTS ให้ตรงแบบเป๊ะ และรองรับไฟล์ที่มี edit list (ค) ทดสอบถอยหลังทีละเฟรมจากจุดเริ่มแบบสุ่ม (ง) buffer สองชุด (A/B) อาจถูกเขียนทับระหว่างที่ UI กำลังคัดลอก
3. เขียน handoff สั้น ๆ ไว้บนสุดของ docs/plan/handoffs/tag.md

จบแล้วให้ตรวจว่า working tree ของทั้ง 3 worktree สะอาด
จากนั้นรายงาน git diff --stat ของ commit ใหม่ในแต่ละ branch แล้วบอกฉันเป็นภาษาไทยว่า "พร้อมให้ Claude ตรวจ fix wave 1"
```

## เรื่องที่บลูต้องตัดสินใจภายหลัง (ก่อน v1.0 ไม่ต้องรีบ)
- **PyAV (`av`) มี x264/x265 แบบ GPL อยู่ในตัว** Claude จะเสนอทางเลือกตอนวางแผน wave 2/T13
