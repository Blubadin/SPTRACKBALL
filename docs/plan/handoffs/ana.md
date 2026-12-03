# Handoffs — lane ana (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-12-03 — T30b (ตัวดู 3D ออฟไลน์ + วิดีโอรีเพลย์) — Claude Sonnet 5.5 (subagent)

## ทำแล้ว
- `tools/viewer3d/` ตัวดู 3D ออฟไลน์ (three.js r159 vendored, เปิด `index.html` ได้ตรง ๆ): สนามพร้อมเส้น/ประตู, ผู้เล่นแคปซูลสี+ป้าย ID, play/pause/0.25-4x/สไลเดอร์/timecode, orbit + 3 มุมสำเร็จรูป, trails, heatmap KDE 1 ม. ต่อทีม, hull+centroid, แผงสถิติ (ตำแหน่งเฉลี่ย, กว้าง/ยาว, ระยะวิ่ง "ประมาณการ"), ไทย/อังกฤษสลับได้
- บอล/ลูกจ่าย/การครองบอล วาดเฉพาะเมื่อมี `ball`/`events` ไม่เช่นนั้นแสดง "ต้องมีข้อมูลบอล / needs ball data" (ตัวนี้ยังไม่เคยทดสอบกับข้อมูลบอลจริง ทดสอบด้วยข้อมูลสังเคราะห์เท่านั้น)
- `cv/benchmarks/T30b/export_gsr.py` แปลง GSR 117093_1st (streaming) เป็นรูปแบบตัวดู: 5 นาที, 12.5 fps, 3750 เฟรม, 22 คน/เฟรม; แมป x=X+L/2, y=Y+W/2, left->a, right->b (ยืนยันทิศจากไฟล์: corr ภาพ-x กับ X = 0.97, ภาพ-y กับ Y = 0.93)
- `cv/benchmarks/T30b/render_replay_video.py` สร้าง MP4 90 วินาที 1920x1080 25 fps H.264 yuv420p (7 ช่วง: top-down, broadcast, หลังประตู G1/G2, orbit+heatmap, 2x2 สี่มุม, ตำแหน่งเฉลี่ย/รูปทรงทีม; badge เครื่องมือ + แคปชันไทย/อังกฤษ + สถิติสด + leaderboard ระยะวิ่ง) และ PNG heatmap ทีม a/b + team_shape
- ผลลัพธ์อยู่นอก git: `C:\SPTRACKBALL\data\reports\T30b\` (`gsr_117093_5min.json`, `replay_3d.mp4`, `heatmap_team_a.png`, `heatmap_team_b.png`, `team_shape.png`, `preview/`)

## ไฟล์ที่เปลี่ยน
- tools/viewer3d/{index.html,viewer.js,viewer.css,README.md,validate_data.py,vendor/three.min.js,vendor/three.LICENSE.txt}
- cv/benchmarks/T30b/{export_gsr.py,render_replay_video.py}
- cv/tests/test_viewer3d_export.py
- docs/licenses.md (เพิ่มท้ายตาราง 3 แถว: three.js, matplotlib, Pillow)

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `cv\.venv python -m pytest cv/tests/test_viewer3d_export.py -q` (ใช้ python ของ t03 venv) | เครื่องบลู | PASS (4 passed; รวมเช็กไฟล์เดโม: schema ถูกต้อง, ตำแหน่งในสนาม +-5 ม. >= 99%) |
| export GSR 5 นาที | เครื่องบลู | PASS (3750 เฟรม, 5.8 MB) |
| เปิดตัวดูใน Browser pane ผ่าน http local: โหลดข้อมูล, เล่น 4x (49 sample/วินาที ตรงที่คาด), heatmap, hull, trails, สลับภาษา, preset, error file, file picker (จำลองด้วย DataTransfer) | เครื่องบลู | PASS (ไม่มี console error นอกจาก warning three.min.js deprecated) |
| เปิดผ่าน `file://` ตรง ๆ | – | NOT RUN (ใช้ classic script ไม่มี fetch/module จึงควรทำงาน แต่ยังไม่ได้เปิดจริงด้วย file://; ให้บลูลองดับเบิลคลิก) |
| ถอดรหัส replay_3d.mp4 ทั้งไฟล์ด้วย PyAV | เครื่องบลู | PASS (h264 yuv420p 1920x1080 25 fps 90.0 วินาที 2250 เฟรมถอดได้ครบ); ดูภาพนิ่งตัวอย่างหลายช่วงด้วยตา ไม่ได้เปิดเล่นจริงด้วยโปรแกรมเล่นวิดีโอ |
| วิดีโอ: ไม่ได้ตรวจทุกเฟรมด้วยตา (ดูเฉพาะภาพนิ่ง ~12 ภาพ) | – | NOT RUN บางส่วน |
| เทสต์แบบ red-first | – | ไม่ได้ทำ red-first เคร่งครัด (เขียนเทสต์ทีหลังโค้ด) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
ไม่มีแคปซูล T30b เป็นไฟล์ (สั่งโดยตรงจาก coordinator) จึงเทียบกับรายการงานที่ได้รับ:
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 ตัวดู 3D + three.js vendored + แถวไลเซนส์ | ทำแล้ว | tools/viewer3d, docs/licenses.md |
| 2 เอกสารรูปแบบข้อมูล | ทำแล้ว | tools/viewer3d/README.md |
| 3 export_gsr.py + ไฟล์ 5 นาที | ทำแล้ว | cv/benchmarks/T30b/export_gsr.py |
| 4 เทสต์อัตโนมัติ | ทำแล้ว | cv/tests/test_viewer3d_export.py |
| 5 ไม่ commit ข้อมูล/ภาพ | ทำแล้ว | ผลลัพธ์อยู่ใน data/reports |
| เพิ่ม: MP4 + PNG | ทำแล้ว | render_replay_video.py, ไฟล์ใน data/reports/T30b |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- three.js r159 (MIT) vendored; matplotlib 3.11.2, Pillow 13.0.0 (เฉพาะสคริปต์รายงานภายใน ไม่อยู่ใน pyproject ไม่แจกจ่าย)
- libx264 ใน wheel PyAV เป็น GPL: ใช้เข้ารหัส MP4 รายงานในเครื่องเท่านั้น ห้ามแจกจ่าย

## คำถามถึง Claude/บลู
- ข้อมูลตัวอย่างคือ SoccerTrack GSR: ตำแหน่งถูกปัดเป็นกริด ~1.05 x 0.68 ม. (เส้นทางเลยเป็นขั้นบันได) และมีค่านอกสนาม (x -2..113, y -5..72) ขนาดสนาม 105x68 ยังเป็น "สมมติ" ควรยืนยันก่อนใช้ตัวเลขเมตรเป็นผลวิจัย
- three.min.js r159 เป็นเวอร์ชันสุดท้ายที่มี build แบบ classic (เปิดจาก file:// ได้) ถ้าจะย้ายไป ES modules ต้องมีเซิร์ฟเวอร์ภายในหรือ bundler
- ตัวดูยังไม่ได้เชื่อมกับ tracks_pitch.json ของ T30 (ต้องเขียนตัวแปลงเมื่อ T30 เสร็จ)

## งานถัดไปที่ทำได้
1. ตัวแปลง tracks_pitch (T30) -> รูปแบบตัวดู
2. ทดสอบตัวดูกับข้อมูลที่มีบอล/events และเปิดผ่าน file:// ใน Chrome/Edge จริง
3. ฝังตัวดูเป็นหน้างาน "นำเสนอ" ใน WPF (WebView2) ถ้าบลูต้องการ

