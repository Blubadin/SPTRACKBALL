# Handoff — 2026-12-22 — T39 — Sonnet (ลงมือ)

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
| `dotnet test tests/Sptb.Analytics.Tests -c Release` | คลาวด์ Linux | PASS 506/506 (main เดิม 472) |
| `dotnet build tests/Sptb.Desktop.Tests -c Debug -p:EnableWindowsTargeting=true` และ `-c Release` | คลาวด์ Linux | PASS 0 warning 0 error (คอมไพล์เท่านั้น) |
| โปรเจกต์ทดลองชั่วคราวนอก repo: `AutomationIdPolicyTests`, `TextResourceTests` (ไฟล์จริง), `SeenBarViewModelTests` 10 ข้อ (ตัดข้อคลิกผ่าน control ออก) กับ view model จริง โดยใช้ตัวแทนของวิดีโอ/แผนที่/ตัวส่งงาน UI, และจับเวลาอ่านฐานข้อมูล 1 ข้อ | คลาวด์ Linux | PASS 44/44 · ไม่ใช่การรันบน WPF จริง |
| คำนวณคอนทราสต์และระยะสีตาบอดสีจากไฟล์ token ด้วยสคริปต์ (สูตรเดียวกับ ThemeTests) | คลาวด์ Linux | ต่ำสุด: เข้ม 3.06:1, สว่าง 3.45:1 · ระยะ CIELAB ต่ำสุด เข้ม 19.8, สว่าง 32.8 (เกณฑ์ 15) |
| `Sptb.Desktop.Tests` ทั้งหมด รวมเทสต์ใหม่และ `ThemeTests` | Windows | NOT RUN (ไม่มี Windows) |
| `scripts/verify.ps1` | Windows | NOT RUN (ไม่มี Windows) |
| UIA บนโปรแกรมจริง / ดูหน้าตา / ลองกับวิดีโอจริง | Windows | NOT RUN (ไม่มีหน้าจอ วิดีโอ โปรเจกต์จริง) |

เทสต์ของ view model เขียนหลังโค้ด จึงไม่เคยเห็นล้มก่อน (red-first ทำเฉพาะตรรกะแบ่งช่วง)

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
- เปอร์เซ็นต์ปัดลงทศนิยมหนึ่งตำแหน่ง จึงไม่ขึ้น 100% ถ้ายังมีเฟรมขาด · ผลข้างเคียง: ขาด 1 จาก 1500 เฟรม แสดง "หาย/ไม่รู้ 0.0%" (จำนวนช่องว่างยังแสดง 1)
- หลังแก้แทร็ก/Undo/นำเข้า CV แถบจะอ่านใหม่ทั้งชุด บนแมตช์เต็มอาจขึ้น "กำลังอ่าน..." ราว 1 วินาที
- ล้อเมาส์เหนือรายการแทร็กจะเลื่อนรายการ ไม่เลื่อนแผงด้านขวา
- `src/Sptb.Desktop/Shell/AutomationIds.TrackAnalyze.cs` ขึ้นว่าแก้ใน working tree อยู่ก่อนแล้ว (line ending) ไม่ได้ commit

## คำถามถึง Claude/บลู
- ดูหน้าจอจริงแล้วสีและลายแยกง่ายพอไหม
- ถ้าอยากให้ขาดน้อยมากแสดงเป็น "น้อยกว่า 0.1%" แทน "0.0%" แก้ได้

## งานถัดไปที่ทำได้
1. รีวิว R1 โดย subagent ตัวใหม่
2. รัน `scripts/verify.ps1` บนเครื่องบลู แล้วลองหน้าตรวจแทร็กกับโปรเจกต์จริง
