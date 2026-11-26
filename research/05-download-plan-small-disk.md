# แผนโหลด SoccerTrack v2 สำหรับดิสก์ที่เหลือว่างราว 70 GB (27 พ.ย. 2026)

ข้อมูลชุดเต็มมีขนาดราว 145 GB แต่ไม่จำเป็นต้องโหลดทั้งหมด เพราะเลือกโหลดทีละไฟล์ได้ ขนาดไฟล์ด้านล่างเช็กจาก Hugging Face API

| ลำดับ | สิ่งที่โหลด | ขนาด | ใช้ทำอะไร |
|---|---|---|---|
| 1 | `mot/*.txt` (กรอบผู้เล่นที่ติดป้ายแล้ว 10 ไฟล์) | ~60 MB | เป็นคำตอบสำหรับวัดความแม่นและใช้เทรน |
| 1 | `mot/clips/*.mp4` (คลิป 4 นาที × 10 แมตช์) | ~3.5 GB | ทดสอบตรวจจับ/แทร็ก, เทรนโมเดล |
| 2 | วิดีโอครึ่งเกม 1 ไฟล์ เช่น `videos/117093/117093_panorama_1st_half.mp4` | ~3.4 GB | ทดสอบทั้งครึ่งเกม เช่น ความเร็ว และการแท็ก |
| ไม่ต้องโหลด | `gsr/*.json` (ไฟล์ละ 2.7 GB × 20) และ `raw/*.xml` | ~60 GB | ยังไม่ต้องใช้ |

**รวมที่ต้องโหลด: ราว 7 GB**

## วิธีโหลด
1. ล็อกอิน huggingface.co → เปิดหน้า https://huggingface.co/datasets/atomscott/soccertrack-v2 → กดยอมรับเงื่อนไข (ต้องทำเองด้วยมือ)
2. เลือกวิธีใดวิธีหนึ่ง
   - **ผ่านเบราว์เซอร์:** แท็บ "Files and versions" → เปิดโฟลเดอร์ `mot` → กดไอคอนดาวน์โหลดทีละไฟล์
   - **ผ่านคำสั่ง:** ต้องมี Python และต้องสร้าง token แบบ Read ที่ huggingface.co/settings/tokens แล้วใส่เองตอนรัน `hf auth login`
     ```powershell
     pip install -U huggingface_hub
     hf auth login
     hf download atomscott/soccertrack-v2 --repo-type dataset --include "mot/*" --local-dir C:\SPTRACKBALL\data\soccertrack-v2
     ```
3. เก็บไว้ที่ `C:\SPTRACKBALL\data\` ห้ามเก็บใน OneDrive (ไฟล์ใหญ่จะซิงก์เต็มเน็ต) และห้ามเข้า git

**ไลเซนส์:** CC BY 4.0 ต้องให้เครดิต SoccerTrack v2 (Scott et al.) ทุกครั้งที่ใช้หรือเผยแพร่
