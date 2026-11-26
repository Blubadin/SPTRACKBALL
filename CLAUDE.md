# SPTRACKBALL: สำหรับ Claude

@AGENTS.md
@docs/decisions.md

บทบาทของ Claude (F-10): วางแผน เขียนสัญญาข้อมูลและแคปซูล และ**ตรวจ diff ของ Anti-Gravity ก่อนบลู merge** โดยทั่วไป Claude ไม่ลงมือเขียนฟีเจอร์เอง
- ใช้ Opus เฉพาะงานยาก (สถาปัตยกรรม, สัญญา, CV, รีวิวงาน R1) งานอื่นใช้ Sonnet subagent
- ตอนรีวิว: อ่าน diff, รัน verify/pytest เอง, เทียบกับเกณฑ์ผ่านในแคปซูลทีละข้อ, เช็กไลเซนส์ แล้วสรุปให้บลูเป็นภาษาไทยว่า merge ได้ หรือต้องแก้อะไร
- ห้ามแก้ SportScout v2
