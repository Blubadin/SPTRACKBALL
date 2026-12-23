# Handoff — 2026-12-23 — T39 เกณฑ์ UI ค้าง 80 ms (F-56) — Sonnet

- บลูยอมรับ (F-56) ให้ UI ค้างได้ไม่เกิน 80 ms (เดิม 50 ms) ตอนแสดงแถว Seen ของหน้าใหม่ · ค่าที่วัดบนเครื่องที่ค่อนข้างว่างก่อนตัดสิน: median ~42 ms, max 58.0 ms, ไม่เกิน 50 ms 15 จาก 20 ครั้ง
- แก้ `SeenBarControlTests.cs`: ขีดจำกัด 50 เป็น 80 และเปลี่ยนชื่อเทสต์เป็น `..._at_most_80_ms` (เกณฑ์อื่นไม่เปลี่ยน)
- รัน: build `Sptb.Desktop.Tests` แบบ Release (0 warning, 0 error) แล้ว `dotnet test` เฉพาะ `SeenBarControlTests`: PASS 14/14 · ค่าที่วัดรอบนี้: 22 แถว 37.1 ms, 22 แถว+เลือกแทร็ก 56.5 ms, 300 แถว 45.8 ms, 300 แถว+เลือกแทร็ก 62.4 ms
- NOT RUN: `scripts/verify.ps1` และเทสต์อื่น (งานนี้ให้รันเฉพาะเทสต์นี้)

# Handoff — 2026-12-23 — T39 — Sonnet (ลงมือ) · Opus (รีวิว)

## ผลรีวิวและการแก้ (เลขข้อตามรายการรีวิว)
รีวิวโดย subagent ตัวใหม่พบ 10 ข้อที่ต้องแก้ แก้ครบแล้ว · หลังแก้ session หลัก (Opus) อ่าน diff ของส่วนที่แก้และรันเทสต์ซ้ำเอง ไม่พบข้อที่ต้องแก้เพิ่ม (ไม่ได้ให้ subagent ตัวใหม่รีวิวรอบสอง)
1. การหาช่องว่างไม่ดึงผู้ใช้กลับ: คลิกแถบ คลิกแถว หรือเลื่อนเฟรมตอนวิดีโอหยุด จะยกเลิกการหา (ระหว่างเล่นวิดีโอไม่ยกเลิก)
2. ส่วนที่มีจริงแต่น้อยมาก แสดง "น้อยกว่า 0.1%" แทน 0.0% ทั้ง 4 ค่าและในรายการ
3. ระหว่างอ่านใหม่ บล็อกของแทร็กที่เลือกและการ์ดรายการอยู่ที่เดิม ไม่แสดงตัวเลขเก่า ปุ่มช่องว่างกดไม่ได้ · แทร็กที่ถูกลบหรือไม่มีจุด บอกว่าไม่มีข้อมูล
4. อ่านเพื่อหาช่องว่างครั้งละ 1 อย่าง และการปิดโปรแกรมรอตัวที่กำลังอ่านจริง
5. ระหว่างหาแสดง "กำลังหาช่องว่าง... ถึงเฟรม N"
6. คอลัมน์ชื่อและเปอร์เซ็นต์กว้างคงที่ แถบในทุกแถวจึงตรงกัน
7. ข้อผิดพลาดนอกการอ่านจบที่ข้อความ "อ่านไม่ได้" ไม่ค้างที่ "กำลังอ่าน"
8. เข็มเฟรมเป็นสามเหลี่ยมเหนือแถบ ไม่ทับช่องว่าง 1 เฟรม
9. "ตำแหน่งที่แก้โดยคน: N"
10. เพิ่มเทสต์ของ control (คลิกเมาส์จริง, แถวในรายการ, เปลี่ยนธีม, 50 ms แบบเลือกแทร็ก, เข็ม, คอลัมน์) · ยังไม่ได้รัน
- เพิ่ม: กด "ช่องว่างถัดไป" ซ้ำก่อนภาพเปลี่ยน จะหาต่อจากเฟรมที่เพิ่งสั่ง

เทสต์ใหม่ของ view model รันก่อนแก้ในโปรเจกต์ทดลอง: FAIL 11 จาก 54 (อ่านซ้อน 6 อย่าง, ดึงกลับไปเฟรม 2000, แสดง 0.0%, บล็อกหาย ฯลฯ) หลังแก้ผ่านทั้งหมด 5 รอบติด


## ทำแล้ว
- หน้าตรวจแทร็กมีแถบ "เห็นจริง / เติม / หาย/ไม่รู้ / แก้โดยคน / นอกแทร็ก" ของแทร็กที่เลือก พร้อมเปอร์เซ็นต์ จำนวนช่องว่าง ช่องว่างยาวสุด ปุ่มช่องว่างก่อนหน้า/ถัดไป และคำอธิบายสี
- มีรายการ "ทุกแทร็กในช่วงนี้" (แถบเล็กต่อแทร็ก) · คลิกแถบแล้ววิดีโอไปเฟรมนั้น · คลิกแถวคือเลือกแทร็ก
- "ช่วงที่เห็น" = หน้าละ 60 วินาที (ถ้าเฟรมเรตไม่คงที่หรือไม่รู้ = หน้าละ 1500 เฟรม) หน้าที่มีเฟรมบนจอ · ตัวเลขนับเฉพาะช่วงนี้ และมีข้อความบอกบนหน้าจอ
- ตรรกะแบ่งช่วงอยู่ใน `Sptb.Analytics` แยกจาก UI
- ยังไม่มีใครเห็นหน้าจอจริง เพราะรันบน Linux

## ไฟล์ที่เปลี่ยน
- ใหม่: `src/Sptb.Analytics/Tracking/TrackCoverage.cs`, `TrackCoverageBuilder.cs`, `TrackCoverageColumns.cs`, `TrackCoverageGaps.cs`, `TrackCoverageMap.cs`
- ใหม่: `src/Sptb.Desktop/Controls/SeenBar.cs`, `Review/SeenBarViewModel.cs`, `Review/SeenBarRow.cs`, `Review/SeenBarSource.cs`, `Shell/AutomationIds.SeenBar.cs`
- ใหม่ (เทสต์): `tests/Sptb.Analytics.Tests/Tracking/TrackCoverageTests.cs`, `TrackCoveragePerfTests.cs`, `tests/Sptb.Desktop.Tests/SeenBarViewModelTests.cs`, `SeenBarControlTests.cs`
- แก้: `Pages/ReviewTracksPage.xaml`, `Pages/ReviewTracksViewModel.cs`, `Resources/Strings.cs`, `Strings.resx`, `Strings.th.resx`, `Theming/Tokens.Dark.xaml`, `Tokens.Light.xaml`, `tests/Sptb.Desktop.Tests/ThemeTests.cs`, `AutomationIdPolicyTests.cs`
- ไม่แตะ Storage / Domain / contracts / schema

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| `dotnet test tests/Sptb.Analytics.Tests -c Release --filter TrackCoverage` ก่อนเขียนโค้ด (red) | คลาวด์ Linux | FAIL 34/34 (ตามที่ต้องการ) |
| `dotnet test tests/Sptb.Analytics.Tests -c Release` | คลาวด์ Linux | PASS 506/506 (main เดิม 472) · รอบหลังแก้รีวิว ครั้งแรก FAIL 1 (`GrassPitchMaskTests.Detection_on_hd_frame_is_fast_under_budget` เทสต์จับเวลา ไม่ใช่ของ T39) รันซ้ำ 2 ครั้ง PASS 506/506 |
| `dotnet build tests/Sptb.Desktop.Tests -c Debug -p:EnableWindowsTargeting=true` และ `-c Release` | คลาวด์ Linux | PASS 0 warning 0 error (คอมไพล์เท่านั้น) |
| โปรเจกต์ทดลองชั่วคราวนอก repo: `AutomationIdPolicyTests`, `TextResourceTests` (ไฟล์จริง), `SeenBarViewModelTests` 21 ข้อ (ตัดข้อคลิกผ่าน control ออก) กับ view model จริง โดยใช้ตัวแทนของวิดีโอ/แผนที่/ตัวส่งงาน UI, และจับเวลาอ่านฐานข้อมูล 1 ข้อ | คลาวด์ Linux | PASS 55/55 · ไม่ใช่การรันบน WPF จริง |
| คำนวณคอนทราสต์และระยะสีตาบอดสีจากไฟล์ token ด้วยสคริปต์ (สูตรเดียวกับ ThemeTests) | คลาวด์ Linux | ต่ำสุด: เข้ม 3.06:1, สว่าง 3.45:1 · ระยะ CIELAB ต่ำสุด เข้ม 19.8, สว่าง 32.8 (เกณฑ์ 15) |
| `Sptb.Desktop.Tests` ทั้งหมด รวมเทสต์ใหม่และ `ThemeTests` | Windows | NOT RUN (ไม่มี Windows) |
| `scripts/verify.ps1` | Windows | NOT RUN (ไม่มี Windows) |
| UIA บนโปรแกรมจริง / ดูหน้าตา / ลองกับวิดีโอจริง | Windows | NOT RUN (ไม่มีหน้าจอ วิดีโอ โปรเจกต์จริง) |

เทสต์ view model ชุดแรกเขียนหลังโค้ด (red-first ทำกับตรรกะแบ่งช่วง และกับข้อแก้จากรีวิว)

ตัวเลขความเร็ว (เครื่องคลาวด์ ไม่ใช่เครื่องบลู, ข้อมูลสังเคราะห์ 22 แทร็ก × 81,000 เฟรม):
- สร้างแถบทั้งแมตช์ในหน่วยความจำ 113–125 ms
- อ่านช่วงชีวิตแทร็ก (`ListTrackSpans`) 0.6–1.3 วินาที · อ่านหนึ่งหน้า 60 วินาที (39,600 จุด) 144–238 ms · สร้างแถบหนึ่งหน้า ~1 ms · อ่านบน worker thread ไม่ค้าง UI
- เวลา UI ค้างของรายการ 22 และ 300 แถว: NOT RUN (มีเทสต์ใน `SeenBarControlTests`)

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 verify.ps1 + red-first | ทำแล้วบางส่วน · verify.ps1 NOT RUN | red 34/34 → green, Analytics 506/506, คอมไพล์ 0 warning |
| 2 ไม่รู้ต้องไม่เป็น "เห็นจริง" | ทำแล้ว | `TrackCoverageBuilder`: ไม่มีจุด/`Inferred`/`Imported` = หาย/ไม่รู้, `Interpolated` = เติม · เทสต์ใน `TrackCoverageTests` |
| 3 ไทย+อังกฤษ และ AutomationId | ทำแล้ว (ตรวจจากไฟล์) · UIA NOT RUN | `TextResourceTests`, `AutomationIdPolicyTests` ผ่านในโปรเจกต์ทดลอง |
| 4 สร้าง ≤ 300 ms นอก UI thread, UI ค้าง ≤ 50 ms | สร้างทำแล้ว · UI ค้าง NOT RUN | 113–125 ms (ไม่รวมเวลาอ่าน ดูด้านบน) |
| 5 คลิกแล้วได้เฟรมถูก (คลาด ≤ 1) | เขียนแล้ว · เทสต์ผ่าน control จริง NOT RUN | `TrackCoverageMap` ผ่านใน Analytics · `SeenBarViewModelTests`, `SeenBarControlTests` |

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## ข้อที่ควรรู้
- เปอร์เซ็นต์ปัดลงทศนิยมหนึ่งตำแหน่ง จึงไม่ขึ้น 100% ถ้ายังมีเฟรมขาด
- หาช่องว่างทั้งแมตช์ในกรณี "ไม่มีช่องว่าง" ใช้ราว 8.5 วินาทีบนเครื่องคลาวด์ (22 แทร็ก × 81,000 เฟรม) เพราะแผนให้อ่านเป็นหน้าด้วย `ListTrackPointsInRange` เท่านั้น · อ่านนอก UI thread และยกเลิกได้
- "แก้โดยคน" ยังไม่ปรากฏในโปรแกรมวันนี้ เพราะไม่มีส่วนใดเรียก `ProjectStore.SetTrackPoint` (การแยกแทร็กและแก้ตัวตนไม่เปลี่ยน source ของจุด)
- ถ้าสั่งไปเฟรมแล้วตัวเล่นล้มเหลว การกดช่องว่างครั้งถัดไปจะหาต่อจากเฟรมที่สั่ง จนกว่าภาพจะเปลี่ยน
- หลังแก้แทร็ก/Undo/นำเข้า CV อ่านช่วงชีวิตแทร็กใหม่ (0.6–1.3 วินาทีบนเครื่องคลาวด์) ระหว่างนั้นขึ้น "กำลังอ่าน..." และปุ่มช่องว่างกดไม่ได้
- ล้อเมาส์เหนือรายการแทร็กจะเลื่อนรายการ ไม่เลื่อนแผงด้านขวา
- `src/Sptb.Desktop/Shell/AutomationIds.TrackAnalyze.cs` ขึ้นว่าแก้ใน working tree อยู่ก่อนแล้ว (line ending) ไม่ได้ commit

## คำถามถึง Claude/บลู
- ดูหน้าจอจริงแล้วสีและลายแยกง่ายพอไหม

## งานถัดไปที่ทำได้
1. รัน `scripts/verify.ps1` บนเครื่องบลู แล้วลองหน้าตรวจแทร็กกับโปรเจกต์จริง
