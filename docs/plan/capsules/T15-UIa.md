# Capsule T15-UIa: ตัวสร้างค่าตั้ง CV แบบมีชนิด (ส่วน library ของ T15-UI)

- **Lane / Phase:** CORE · wave 3 (แยกจาก T15-UI เพื่อทำขนานกับ T31)
- **ผู้ลงมือ:** Sonnet · **ผู้รีวิว:** Sonnet
- **Branch:** `task/t15uia-config` จาก `main` (มี T15 แล้ว) · worktree `C:\SPTRACKBALL_WT\t15uia`
- **Depends on:** T15 · สัญญา `docs/contracts/cv-io-v1.md` (§2 ค่าตั้ง, §3, §10, §10.1) · แคปซูลแม่ `docs/plan/capsules/T15-UI.md` (ข้อ 1)

## ทำอะไร
1. ใน `src/Sptb.CvHost` เพิ่มตัวสร้างค่าตั้งแบบมีชนิด: รับ `VerifiedVideo`, สีเสื้อของทีม (เป็นพารามิเตอร์ เพราะหน้าตั้งแมตช์ T07 ยังไม่เสร็จ), อุปกรณ์, ช่วงเฟรม, ค่าเลือกอื่นตามสัญญา แล้วเขียนไฟล์ค่าตั้งที่ `sptb_cv run` รับได้
   - ค่าที่ผู้ใช้ไม่ได้ตั้ง = ค่าเริ่มต้นตามสัญญา ห้ามแต่งค่าเอง · ค่าที่ไม่รู้ต้องไม่ถูกเติมเป็น 0
   - วิดีโอ VFR ต้องถูกปฏิเสธก่อนเขียนค่าตั้ง (cv-io-v1 §3) พร้อมรหัสและข้อความไทย+อังกฤษ
   - ใช้ร่วมกับ `CvRunner` ที่มีอยู่ (ถ้าต้องแก้ CvRunner ให้แก้น้อยที่สุดและแจ้งในรายงาน)
2. **เทสต์:** ครบทุกช่องตามสัญญา, ค่าเริ่มต้น, สีเสื้อไปอยู่ใน `team.references`, VFR ถูกปฏิเสธ
   - ตรวจกับฝั่ง Python จริง: ใช้ dev venv `C:\SPTRACKBALL_WT\t03\cv\.venv\Scripts\python.exe` (PYTHONPATH = `C:\SPTRACKBALL\cv\src`) โหลด/ตรวจไฟล์ค่าตั้งที่สร้าง ด้วยฟังก์ชันอ่านค่าตั้งของ `sptb_cv` เอง ตั้งเป็นเทสต์ opt-in ผ่าน env `SPTB_CVHOST_REAL_TESTS=1` และรายงานผลที่รันจริง

## Allowed changes
- `src/Sptb.CvHost/**`, `tests/Sptb.CvHost.Tests/**`, `docs/plan/handoffs/core.md`

**ห้ามแตะ:** `cv/**`, `src/Sptb.Desktop/**`

## Acceptance
1. `scripts/verify.ps1` ผ่าน
2. เทสต์ข้างบนผ่าน และเทสต์ opt-in กับ Python จริงผ่าน (ถ้าไม่ได้รันให้เขียน NOT RUN)
