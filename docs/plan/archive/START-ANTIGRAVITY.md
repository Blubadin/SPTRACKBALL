# วิธีสั่งงาน Anti-Gravity (สำหรับบลู)

## ครั้งแรก (ทำครั้งเดียว)
- เปิดโฟลเดอร์ `C:\SPTRACKBALL` ใน Anti-Gravity
- ตรวจว่า Anti-Gravity เห็นไฟล์ `GEMINI.md` และ `AGENTS.md` (เป็นกฎของโปรเจกต์)

## ทุกงาน
1. เลือกโมเดลตามช่อง **Model** ในแคปซูล (Carbon / Argon / Neon / Hydrogen)
2. พิมพ์สั่ง (คัดลอกได้เลย แล้วเปลี่ยน Txx เป็นเลขงาน):
   > อ่าน AGENTS.md แล้วทำงานตาม docs/plan/capsules/Txx.md ทำบน branch ที่แคปซูลกำหนด ห้าม merge จบแล้วเขียน handoff และบอกฉันเป็นภาษาไทย
3. เมื่อ Anti-Gravity บอกว่าเสร็จ → กลับมาที่ Claude แล้วพิมพ์ **"ตรวจ Txx"**
4. Claude สรุปผลเป็นภาษาไทยว่า merge ได้ หรือต้องให้ Anti-Gravity แก้อะไร

## งานที่สั่งได้ตอนนี้ (Wave 1)
**แนะนำให้ใช้โหมด Orchestra ตาม `docs/plan/ORCHESTRA-WAVE1.md`** (มีคำสั่งพร้อมคัดลอก)

| งาน | โมเดล | เริ่มได้เมื่อ |
|---|---|---|
| T01 โครงโปรแกรม (.NET) | Neon · medium | ทันที |
| T02 ระบบ Python สำหรับ CV | Neon · medium | ทันที |
| T04 เลือกตัวเล่นวิดีโอ | Argon · high | ทันที |
| T03 วัดฐานความแม่น CV | Carbon · high | เมื่อ env ของ T02 ใช้งานได้ |
