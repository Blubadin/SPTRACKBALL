# Handoff — 2026-12-22 — T27a — Sonnet (ลงมือ) / Opus (รีวิว: ยังรอ)

## ทำแล้ว
- ไลบรารีคำนวณการครองบอลใน `src/Sptb.Analytics/Possession/` (.NET ล้วน ไม่มี UI ไม่อ่านหรือเขียนฐานข้อมูล) มี `PossessionCalculator` และ `PossessionComparer` (เทียบกับป้ายที่แท็กไว้)
- ผลทุกค่าเป็นการอนุมาน (`IsEstimate = true`, `Source = Inferred`) ข้อมูลที่ไม่รู้เป็น UNKNOWN พร้อมเหตุผล และมีสาเหตุละเอียด (`PossessionUnknownCause`) ไม่มีตัวเลขความมั่นใจ
- **% ครองบอลในโปรแกรมยังเป็น UNKNOWN จนกว่า T27b จะมีวิธีบอกช่วงบอลอยู่ในการเล่น**
- ค่าเกณฑ์ทุกตัวเป็น **PROPOSED ยังไม่ได้วัดกับแมตช์จริง**

## ไฟล์ที่เปลี่ยน
- `src/Sptb.Analytics/Possession/**` (ใหม่)
- `tests/Sptb.Analytics.Tests/Possession/**` (ใหม่)
- `docs/plan/handoffs/ana-t27a.md` (ใหม่)

## ทดสอบ
เครื่อง: Linux บนคลาวด์, Intel Xeon 2.10GHz 4 vCPU, RAM 15 GB, .NET SDK 10.0.401

| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Analytics tests Debug (ทั้งโปรเจกต์) | คลาวด์ | PASS 552/552, Skipped 0, build 0 warning (ค่าฐาน main 472/472) |
| Analytics tests Release (ทั้งโปรเจกต์) | คลาวด์ | PASS 552/552, Skipped 0, build 0 warning (ค่าฐาน 472/472) |
| Foundation tests Release | คลาวด์ | PASS 3/3 (ค่าฐาน 3/3) |
| ความเร็ว 22 แทร็ก × 81,000 จุด + บอล 81,000 แถว (3 รอบหลังอุ่นเครื่อง) | คลาวด์ | Release รันเฉพาะชุด Possession: 111, 117, 115 ms · Debug: 239, 244, 270 ms (เป้า ≤ 1,000 ms; เพดานในเทสต์ 5,000 ms) |
| `scripts/verify.ps1`, เทสต์ WPF | - | NOT RUN (ต้องใช้ Windows ไม่มี Windows CI) |
| ความเร็วบนเครื่องบลู | - | NOT RUN |
| ความแม่นกับแมตช์จริง | - | NOT RUN (ไม่มีวิดีโอบนคลาวด์ ข้อมูลในเทสต์เป็นของสังเคราะห์ทั้งหมด) |
| เป้า 85% ใน MASTER §7 | - | NOT RUN (ต้องมีป้ายอ้างอิงจากแมตช์จริง) |

### Red-first
เขียนชนิดข้อมูลกับตัวคำนวณเปล่า (คืนผลว่าง) ก่อน แล้วเขียนเทสต์เกณฑ์ข้อ 2, 3, 6 · ผลก่อนเขียนจริง: **Failed 16, Passed 0, Total 16** ตัวอย่าง:
```
Failed PossessionRulesTests.The_new_team_owns_from_the_first_frame_of_its_run
  Assert.Equal() Failure: Strings differ   Expected: "A[0..124] B[125..249]"   Actual: ""
Failed PossessionRulesTests.A_touch_of_13_frames_changes_the_holder_twice
  Expected: "A[0..99] B[100..112] A[113..199]"   Actual: ""
Failed PossessionUnknownTests.Unknown_for_26_frames_forgets_the_holder_and_the_change_time_is_unknown
  Expected: "A[0..99] unknown:NotObserved[100..125] un"...   Actual: ""
Failed PossessionCompareTests.A_machine_change_10_frames_late_gives_a_median_error_of_plus_10_frames
  Assert.Equal() Failure: Values differ   Expected: 1   Actual: 0
```
เทสต์ที่เหลือ (เกณฑ์ข้อ 4, 5, 7, 8 และเหตุผล UNKNOWN ทุกแบบ) เขียน**หลัง**โค้ด จึงไม่มีผลล้มก่อน

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 คำสั่งผ่าน 0 warning ไม่แก้เทสต์เดิม | ทำแล้วบนคลาวด์ · `verify.ps1` NOT RUN | ตารางทดสอบ |
| 2 ตัวเลขตัวอย่าง | ทำแล้ว | `PossessionRulesTests` |
| 3 UNKNOWN ทุกเหตุผล | ทำแล้ว | `PossessionUnknownTests`, `PossessionCauseTests` |
| 4 ความครอบคลุม | ทำแล้ว | `PossessionRandomTests` (600 ชุด seed เทียบกับตัวคำนวณแบบตรงไปตรงมาในเทสต์), `PossessionScopeTests` |
| 5 ขอบเขตครึ่ง/บอลตาย/วิดีโอ/ตัวกรอง/29.97 fps | ทำแล้ว | `PossessionScopeTests` |
| 6 เทียบแท็กมือ | ทำแล้ว | `PossessionCompareTests`, `PossessionComparerRuleTests` |
| 7 ทำซ้ำได้, ส่งออกพารามิเตอร์, Validate | ทำแล้ว | `PossessionRandomTests`, `PossessionOptionsTests` |
| 8 ความเร็ว | ทำแล้วบนคลาวด์ · เครื่องบลู NOT RUN | ตารางทดสอบ |
| 9 handoff | ทำแล้ว | ไฟล์นี้ |

## พารามิเตอร์ (ทุกตัว PROPOSED ยังไม่ได้วัด)
| พารามิเตอร์ | ค่าเริ่ม | สถานะ |
|---|---|---|
| `AcquireRadiusMetres` | 2.0 | PROPOSED |
| `KeepRadiusMetres` | 3.0 | PROPOSED |
| `ContestMarginMetres` | 0.5 | PROPOSED |
| `MinHoldMs` | 500 | PROPOSED |
| `MaxRunGapMs` | 200 | PROPOSED |
| `MaxLooseCarryMs` | 4000 | PROPOSED |
| `ResetAfterUnknownMs` | 1000 | PROPOSED |
| `UseInterpolatedBall` | true | PROPOSED |
| `UseInterpolatedPlayers` | true | PROPOSED |
| `MinKnownFractionForShare` | 0.5 | PROPOSED |
| `BinSeconds` | 300 | PROPOSED |
| `MatchWindowMs` (ตัวเทียบ, `PossessionCompareOptions`) | 2000 | PROPOSED |

## ข้อจำกัด (แคปซูล §6)
- บอลลอยถูกแปลงเหมือนอยู่บนพื้น ตำแหน่งจึงคลาดได้มาก
- ผู้เล่นที่ไม่ถูกแทร็กเลยในเฟรมนั้น เครื่องไม่รู้ว่ามีอยู่
- แตะบอลจังหวะเดียวสั้นกว่า N เฟรมไม่ทำให้เปลี่ยนทีม
- ป้ายที่ AI ติดไม่ใช่ป้ายของคน (F-41) ผลเทียบแสดง `CreatedBy` ไว้ให้ดู

## การตีความตอนที่แคปซูลไม่ได้บอก (ผู้รีวิวควรตรวจ)
- ครึ่งหนึ่งมีได้หลายท่อน (หลายวิดีโอ) · ช่วงครึ่งที่ซ้อนกันในวิดีโอเดียว ตัดอันหลังให้เริ่มต่อจากอันแรก · ครึ่งที่ยาวเกิน 50 ล้านเฟรมถูกปฏิเสธ
- ครึ่งที่ไม่มีช่วงบอลอยู่ในการเล่นเลย ตัดสินเป็นท่อนเดียวทั้งท่อน (มีไทม์ไลน์/วินาที ไม่มี %)
- วิดีโอใช้ไม่ได้: เฟรมในการเล่นเป็น UNKNOWN, วินาทีของยอดที่รวมมันเป็น UNKNOWN, ไม่มีช่องกราฟ · แถววิดีโอซ้ำที่ขัดกัน = `MissingData` · ผู้เล่นซ้ำที่คนละทีม = ไม่รู้ทีม
- ระยะเท่ากันพอดีสองทีม ใช้รัศมีของทีมที่ยังอยู่กับบอลก่อน (ไม่เอนไปเหย้าหรือเยือน)
- หลัง UNKNOWN ยาว เฟรมก่อนมีช่วงยืนยันใหม่เป็น UNKNOWN(`Ambiguous`, `NoHolderAfterUnknown`) · การเปลี่ยนทีมยังเทียบกับเจ้าของคนสุดท้ายของท่อน
- ครึ่งของแมตช์ที่ไม่รู้ต้นหรือปลาย (หรือช่วงใช้ไม่ได้) ทำให้ % รวมเป็น `Unknown(NotTagged)` เมื่ออยู่ในตัวกรอง
- % ใช้สัดส่วนเฟรม ถ้ามีหลายเฟรมเรตใช้สัดส่วนเวลา
- ตัวกรองมีผลตอนนับเท่านั้น · การเปลี่ยนทีมนับเข้าช่องตามเฟรมแรกของทีมใหม่
- `ตัวเทียบ`: `AgreementWhereKnown` ยังคำนวณแม้ไม่มีช่วงบอลอยู่ในการเล่น (ส่วน `AgreementOverReference` และ `AnsweredFraction` เป็น `Unknown(NotTagged)`) · การเปลี่ยนทีมที่ไม่รู้เวลาไม่ถูกจับคู่

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
- ไม่มีคำถามที่ค้างการทำงาน

## งานถัดไปที่ทำได้
1. รีวิวโดย subagent Opus ตัวใหม่
2. รัน `scripts/verify.ps1` บนเครื่องบลูก่อน merge
3. T27b (หน้าจอ แถบ % กราฟ และวิธีบอกช่วงบอลอยู่ในการเล่น)
