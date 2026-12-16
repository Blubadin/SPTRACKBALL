# T35c: คำสั่งสำหรับ Antigravity (Hydrogen) ติดป้ายภาพ

วิธีใช้ (บลู):
1. เปิด Antigravity ที่โฟลเดอร์ `C:\SPTRACKBALL` แล้วเลือกโมเดล Hydrogen
2. คัดลอกข้อความทั้งหมดในกรอบ "คำสั่ง" ด้านล่าง แล้วแก้บรรทัด `BATCH FOLDER` เป็นโฟลเดอร์ของชุดที่จะทำ (ดูตารางชุดงาน)
3. ทำ **ชุด 0 ก่อน** แล้วบอก Claude ให้ตรวจคะแนน (ชุดนี้มีเฉลยของคน จึงวัดความแม่นของ Hydrogen ได้) ถ้าผ่านค่อยทำชุดถัดไป
4. ทำทีละชุด หนึ่งชุดต่อหนึ่งแชตใหม่ (กันหน่วยความจำของแชตเต็ม)

## ชุดงาน

| ชุด | BATCH FOLDER | จำนวน | ไว้ทำอะไร |
|---|---|---|---|
| 0 (ทดสอบ) | `C:\SPTRACKBALL\data\labels\ai\117093\t35c_check_s38` | 10 เฟรม | วัดความแม่นของ Hydrogen เทียบเฉลยของคน (MOT) |
| 1 | `C:\SPTRACKBALL\data\labels\ai\fra-usa_005\t35c_s37` | 20 เฟรม | กล้องมุมสูงที่แพนตาม (France–USA) |
| 2 | `C:\SPTRACKBALL\data\labels\ai\fra-usa_010\t35c_s37` | 20 เฟรม | กล้องมุมสูงที่แพนตาม (France–USA) |
| 3+ | `C:\SPTRACKBALL\data\labels\ai\<คลิป>\t35b_s36` ของ 7 คลิป train | 20 เฟรม/คลิป | Claude จะบอกเมื่อใบงานพร้อม |

## คำสั่ง (คัดลอกตั้งแต่บรรทัดถัดไป)

```text
You are an image labelling agent for the SPTRACKBALL football project on this Windows machine.

BATCH FOLDER = C:\SPTRACKBALL\data\labels\ai\117093\t35c_check_s38
OUTPUT FILE NAME = answer.json
LABELER = AI (Antigravity Hydrogen)

Rules you must follow:
- First read these two files completely and follow them exactly:
  C:\SPTRACKBALL\cv\tools\ailabel_prompt.md   (the labelling instructions, version ailabel-prompt-v2, arm = adjudicate)
  C:\SPTRACKBALL\docs\contracts\ailabel-v1.md  (the answer JSON format)
- In every answer set "prompt_version": "ailabel-prompt-v2" and "labeler": "AI (Antigravity Hydrogen)".
- The BATCH FOLDER contains one sub-folder per frame (f000149, f000888, ...). Process them one at a time, in name order. Skip a frame folder that already has OUTPUT FILE NAME.
- For each frame folder:
  1. Read packet.json in full.
  2. Open and LOOK AT every image that packet.json lists (overview, every zoom_*, every props_*). You must actually see the pixels. If you cannot view images, STOP immediately and report "cannot view images". Never guess labels from packet.json numbers alone.
  3. Write OUTPUT FILE NAME in that frame folder.
  4. Validate it from the folder C:\SPTRACKBALL\cv\src with:
     C:\SPTRACKBALL\cv\.venv\Scripts\python -m sptb_cv ailabel validate --answer "<absolute path of the answer file>"
     Fix every error and validate again until it prints ok.
- If unsure about anything, answer "unknown" with confidence "low". Never invent a value.
- A proposal box that covers two or more people is "wrong", and each person goes into "missed" with their own box.
- Read pitch landmarks from this frame's own images only. The camera may pan or zoom between frames, so never copy landmark values from another frame.
- Judge each frame only from its own images. Do not change answers of frames you already finished.
- Stewards, ball boys, photographers, coaches, substitutes and spectators are role "other" (see the prompt file). Match officials are role "referee".

Forbidden:
- Do not open any other answer file (answer*.json written by someone else), anything under C:\SPTRACKBALL\data\soccertrack-v2\ or C:\SPTRACKBALL\data\reports\, or frame folders outside the BATCH FOLDER.
- Do not edit code, docs or git. Do not run evaluate, compare or export. Do not install anything.
- Put any helper scripts only in C:\SPTRACKBALL\data\labels\ai\_scratch_hydrogen\ (create it).

When the whole batch is done, report briefly: the validator result per frame, how many images you opened per frame, and the cases you found hard (referee vs staff, two people in one box, ball not visible, landmarks you skipped).
```
