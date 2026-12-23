# Handoff — 2026-12-23 — T27a — Sonnet (ลงมือ) / Opus (รีวิว)

## ทำแล้ว
- Branch: `claude/zealous-shannon-4n3kxt` (ชื่อที่ระบบคลาวด์ตั้งให้)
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
| Analytics tests Debug (ทั้งโปรเจกต์) | คลาวด์ | PASS 590/590, Skipped 0, build 0 warning (ค่าฐาน main 472/472) |
| Analytics tests Release (ทั้งโปรเจกต์) | คลาวด์ | PASS 590/590, Skipped 0, build 0 warning (ค่าฐาน 472/472) |
| Foundation tests Release | คลาวด์ | PASS 3/3 (ค่าฐาน 3/3) |
| ความเร็ว 22 แทร็ก × 81,000 จุด + บอล 81,000 แถว (3 รอบหลังอุ่นเครื่อง) | คลาวด์ | Release รันเฉพาะชุด Possession: 95, 92, 98 ms · Debug: 278, 259, 263 ms (เป้า ≤ 1,000 ms; เพดานในเทสต์ 5,000 ms) |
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

## รีวิว
ผู้รีวิว: subagent Opus ตัวใหม่ (รีวิว commit `9341514`)
- **ไม่พบผลรายเฟรมที่ผิด** เทียบกับตัวคำนวณอิสระของผู้รีวิว 4,000 ชุด seed / 441,000 เฟรม (ตัวเลขนี้ผู้รีวิวเป็นคนรัน)
- สิ่งที่พบและแก้แล้ว:

| ข้อ | ปัญหา | แก้เป็น |
|---|---|---|
| A1 | ครึ่ง/ยอดรวมที่มีเฟรมบนวิดีโอใช้ไม่ได้ ยังให้ % (เช่น 100%/0%) | % เป็น `Unknown(NotApplicable)` หรือ `Unknown(MissingData)` · ลำดับ: NotTagged, ข้อนี้, NotObserved, LowConfidence |
| A2 | ตัวเทียบนับ "เกิน" ผิดที่ขอบช่วงเวลา | "เกิน" เฉพาะเมื่อเฟรมที่เปลี่ยนและเฟรมก่อนหน้ามีป้ายและบอลอยู่ในการเล่นทั้งคู่ |
| A3 | ตัวเทียบนับ "เกิน" ผิดข้างป้ายที่ไม่แน่ใจ | การเปลี่ยนของเครื่องในท่อนและทิศเดียวกัน ภายในหน้าต่างเวลาของการเปลี่ยนที่ไม่แน่ใจ นับเป็น "นอกป้าย" |
| A4 | ครึ่งที่บางท่อนไม่รู้ต้น/ปลาย ยังให้ % ของครึ่ง | % ของครึ่งนั้นเป็น `Unknown(NotTagged)` |
| A5 | นับเฟรมบอลใช้ได้แม้ไม่รู้ขนาดสนามหรือวิดีโอใช้ไม่ได้ | เป็น 0 |
| A6 | ครึ่งที่ถูกอีกครึ่งคลุมหมดถูกนับสองตัวนับ · ข้อมูลที่ข้ามบางอย่างไม่ถูกนับ | นับใน overlapping อย่างเดียว · เพิ่ม `TracksOnVideoWithoutHalf` (ไม่นับใน `TracksUsed`) และ `PointsOutsideHalves` |
| B | กติกาที่ถูกต้องแต่ไม่มีเทสต์ชื่อชัดคุมไว้ | เพิ่ม `PossessionPinnedRuleTests` |

Red-first ของการแก้: เทสต์ A1-A5 เขียนก่อนแก้ ผล **Failed 7, Passed 1, Total 8** (ตัวที่ผ่านคือเคสควบคุมที่ต้องนับ "เกิน" จริง) เช่น A1 `Expected: UNKNOWN(NotApplicable) Actual: 1` · A2 `Expected: (1, 0, 1) Actual: (1, 1, 0)` · A3 `Expected: (1, 0, 1) Actual: (1, 1, 0)` · A4 `Expected: UNKNOWN(NotTagged) Actual: 1` · A5 `Expected: (0, 0) Actual: (30, 30)` และ `Expected: 100 Actual: 200`
เทสต์ของ A6 และ B เขียนหลังโค้ด · การทดสอบแบบจงใจทำโค้ดเสีย (mutant) ซ้ำหลังเพิ่มเทสต์ B: NOT RUN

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

- หลังช่องว่างบอลหลุดที่ยาวเกิน หลักฐานเฟรมเดียวของเจ้าของเดิมทำให้กลับมาครองได้ โดยไม่ต้องครบ N เฟรม (ตามข้อความในแคปซูล) · เป็นคำถามถึงบลู/Claude
- ในตัวเทียบ ถ้าป้ายของสองทีมมีช่วงที่ไม่มีใครติดป้ายคั่น เวลาเปลี่ยนนับที่เฟรมแรกของป้ายทีมใหม่
- คนที่ไม่รู้ทีมและตำแหน่งใช้ไม่ได้ ก็ทำให้เฟรมเป็น UNKNOWN เหมือนกัน
- เมื่อเฟรมเรตต่างกัน `KnownFraction` คิดจากจำนวนเฟรม แต่ % ครองบอลคิดจากเวลา
- หน่วยที่มีเฟรมบนวิดีโอใช้ไม่ได้ ไม่มี % (A1)
- A4 เปลี่ยนเฉพาะ % ของครึ่ง · `BallInPlayKnown`/`KnownFraction` ของครึ่งและช่องกราฟของท่อนที่รู้ครบไม่เปลี่ยน

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
- หลังบอลหลุดนานเกินกำหนด ควรให้เจ้าของเดิมกลับมาครองด้วยการแตะเฟรมเดียวหรือไม่
  - ก) คงไว้ (ตามแคปซูล): ไม่ต้องแก้อะไร แต่การแตะหลอกเฟรมเดียวจะนับเป็นครองบอลต่อ
  - ข) ต้องอยู่กับบอลครบ N เฟรมใหม่: ระวังกว่า แต่ % ของช่วงบอลหลุดยาวจะน้อยลง และต้องแก้แคปซูลกับเทสต์

## งานถัดไปที่ทำได้
1. รัน `scripts/verify.ps1` บนเครื่องบลูก่อน merge
2. T27b (หน้าจอ แถบ % กราฟ และวิธีบอกช่วงบอลอยู่ในการเล่น)
