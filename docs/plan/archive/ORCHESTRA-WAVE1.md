# คำสั่งโหมด Orchestra ของ Anti-Gravity: Wave 1 (T01–T04)

## ตั้งค่าที่ Claude เลือกให้
| บทบาท | โมเดล | effort | เหตุผล |
|---|---|---|---|
| **ตัวคุมวง (Orchestra)** | **Argon Orchestra** | **high** | ต้องแบ่งงาน คุมกฎ และตรวจว่างานลูกไม่ทำเกินแคปซูล ไม่ต้องเขียนโค้ดยากเอง จึงไม่ต้องใช้ Carbon ซึ่งแพงกว่า |
| งานลูก T01 โครง .NET | Neon | medium | ทำตามแบบชัดเจน |
| งานลูก T02 Python env | Neon | medium | มีเรื่องไลเซนส์และ GPU ต้องรอบคอบ |
| งานลูก T04 ตัวเล่นวิดีโอ | Argon | high | ต้องทดลองและตัดสินใจ |
| งานลูก T03 วัดฐาน CV | **Carbon** | high | งาน CV ที่ยากที่สุดในชุด ตัวเลขจะใช้ทั้งโปรเจกต์ |

**ถ้าโหมด Orchestra เลือกโมเดลรายงานลูกไม่ได้** (ใช้โมเดลเดียวกันทั้งวง) ให้รัน Orchestra ด้วย **Argon · high** สำหรับ T01, T02, T04 แล้วเปิด session แยกด้วย **Carbon · high** สำหรับ T03 หลัง T02 ทำ env เสร็จ

## วิธีใช้
1. เปิดโฟลเดอร์ `C:\SPTRACKBALL` ใน Anti-Gravity
2. เลือก **Argon Orchestra** และ effort **high**
3. คัดลอกข้อความในกรอบด้านล่างทั้งหมดไปวาง
4. เมื่อเสร็จ ให้กลับมาบอก Claude ว่า **"ตรวจ wave 1"**

---

```text
คุณคือตัวคุมวง (orchestrator) ของโปรเจกต์ SPTRACKBALL ที่ C:\SPTRACKBALL
อ่านก่อนเริ่ม: AGENTS.md, GEMINI.md, docs/plan/MASTER.md (§3 invariants และ §8), docs/decisions.md

งานรอบนี้มี 4 แคปซูล แต่ละแคปซูลให้งานลูก (sub-agent) 1 ตัวรับผิดชอบ:
- T01 = docs/plan/capsules/T01.md (โมเดล Neon, effort medium) branch task/t01-skeleton จาก main
- T02 = docs/plan/capsules/T02.md (โมเดล Neon, effort medium) branch task/t02-cv-env จาก main
- T04 = docs/plan/capsules/T04.md (โมเดล Argon, effort high) branch task/t04-video-spike จาก main
- T03 = docs/plan/capsules/T03.md (โมเดล Carbon, effort high) branch task/t03-cv-baseline แตกจาก task/t02-cv-env
  เริ่ม T03 ได้ทันทีที่ T02 ทำข้อ 1-4 เสร็จ (venv ทั้งสองใช้งานได้) ไม่ต้องรอ T02 เสร็จทั้งหมด

ลำดับ: เริ่ม T01, T02, T04 พร้อมกัน แล้วเริ่ม T03 ตามเงื่อนไขข้างบน

กฎที่ต้องบังคับทุกงานลูก:
1. แต่ละงานลูกทำใน git worktree ของตัวเอง แยกโฟลเดอร์ ห้ามทำใน C:\SPTRACKBALL ตัวหลัก ห้ามสลับ branch ของตัวหลัก
2. ข้อมูลและโมเดลอยู่นอก git: ใช้ path เต็มจาก env SPTB_DATA_DIR (ค่าเริ่มต้น C:\SPTRACKBALL\data) และ SPTB_MODELS_DIR (ค่าเริ่มต้น C:\SPTRACKBALL\models) ห้ามใช้ path แบบ relative
3. แก้ได้เฉพาะไฟล์ใน "Allowed changes" ของแคปซูลตัวเอง docs/licenses.md ให้เพิ่มแถวท้ายตารางเท่านั้น
4. ห้าม merge, push, rebase main, force หรือแก้ MASTER.md / decisions.md ห้ามแตะ C:\Users\sport\OneDrive\Documents\SportScout (อ่านได้อย่างเดียว)
5. ห้ามใช้ ultralytics หรือแพ็กเกจ AGPL/GPL/NC และห้ามใส่วิดีโอ, DLL หรือโมเดลใน git
6. Red-first สำหรับ logic, รายงานเฉพาะสิ่งที่รันจริง, สิ่งที่ไม่ได้รันให้เขียน NOT RUN
7. ถ้าเจอ Stop condition ในแคปซูล ให้งานลูกตัวนั้นหยุด แล้วเขียนคำถามไว้ใน handoff ส่วนงานอื่นทำต่อได้
8. ถ้างานลูกล้มซ้ำ 2 ครั้งหรือวนเกิน 30 นาที ให้ยกระดับโมเดลขึ้นหนึ่งขั้นสำหรับงานนั้น

เมื่องานลูกแต่ละตัวจบ ให้ตัวคุมวงตรวจก่อนรับงาน:
- git diff --stat main...<branch> แล้วดูว่าแก้เฉพาะไฟล์ที่อนุญาต
- เกณฑ์ใน Acceptance ทุกข้อมีหลักฐานใน handoff หรือเขียน NOT RUN พร้อมเหตุผล
- handoff อยู่บนสุดของ docs/plan/handoffs/<lane>.md (core/cv/tag) ตามแม่แบบ docs/plan/templates/handoff.md
- working tree สะอาด commit อยู่บน branch งานแล้ว
ถ้าไม่ครบ ส่งกลับให้งานลูกแก้

จบรอบแล้ว ให้สรุปให้บลูเป็นภาษาไทยเป็นตาราง: งาน | branch | สถานะ | เกณฑ์ที่ผ่าน/ไม่ผ่าน/NOT RUN | คำถามค้าง
แล้วบอกว่า "พร้อมให้ Claude ตรวจ wave 1" ห้ามบอกว่างานผ่านหรือ merge เอง
คุยกับบลูเป็นภาษาไทย ถ้าต้องถามบลู ให้ถามเป็นตัวเลือกและบอกผลของแต่ละตัวเลือก
```
