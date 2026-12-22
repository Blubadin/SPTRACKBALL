# Handoff — 2026-12-22 — T42 — Claude Sonnet (ผู้ลงมือ) · รีวิว: Claude Opus

## ทำแล้ว
- `config.json` ส่ง `tracker.name` เสมอ (ไม่ตั้ง = `bytetrack`) ส่วน `op_threshold`, `low_conf_threshold`, `lost_buffer`, `min_consec` ส่งเฉพาะค่าที่ตั้งเอง (ค่า 0 ที่ตั้งเองก็ส่ง)
- ตัวตรวจจับเดิม 5 ตัวยังได้ค่าใช้จริง 0.75 / 0.35 / 60 / 2 · T38 ได้ 0.90 / 0.10 / 60 / 2 จาก profile ฝั่ง Python (ไม่มีค่า T38 ในโค้ด C#)
- แก้คำอธิบายในโค้ด และวงเล็บท้ายบรรทัด v1.3.1 ของสัญญา

## ไฟล์ที่เปลี่ยน
- `src/Sptb.CvHost/CvConfigBuilder.cs`
- `src/Sptb.CvHost/CvConfigOptions.cs` (คำอธิบายอย่างเดียว)
- `tests/Sptb.CvHost.Tests/ConfigBuilderTests.cs`
- `tests/Sptb.CvHost.Tests/ConfigBuilderRealPythonTests.cs`
- `docs/contracts/cv-io-v1.md` (วงเล็บในบรรทัด v1.3.1)
- `docs/plan/handoffs/core-t42.md` (ไฟล์นี้)

## หลักฐานเทสต์ล้มก่อนแก้ (commit เทสต์อย่างเดียว ก่อนแก้โค้ด)
ตัวกรอง ConfigBuilder พร้อมเปิดเทสต์ Python จริง: **Failed 5, Passed 16, Skipped 1, รวม 22**
- `With_no_options_every_written_field_holds_its_contract_default_and_the_tracker_has_only_its_name`: คาด `["name"]` ได้ครบ 5 คีย์
- `Each_tracker_value_set_alone_is_the_only_key_besides_the_name`: คาด `["name", "op_threshold"]` ได้ครบ 5 คีย์
- `A_zero_the_user_set_is_sent_not_treated_as_unset`: คาด `["name", "lost_buffer"]` ได้ครบ 5 คีย์
- `The_t38_detector_without_tracker_settings_sends_none_of_the_four_tracker_values`: คาด `["name"]` ได้ครบ 5 คีย์
- `The_real_cv_gives_the_t38_detector_its_tuned_values_and_the_users_values_win`: คาด 0.90 / 0.10 / 60 / 2 ได้ 0.75 / 0.35 / 60 / 2

`The_real_cv_gives_the_older_detectors_the_same_tracker_values_as_before` ผ่านตั้งแต่ก่อนแก้ (ตั้งใจ เป็นตัวกันพฤติกรรมเดิมเปลี่ยน)

## ทดสอบ
`P=tests/Sptb.CvHost.Tests/Sptb.CvHost.Tests.csproj` · .NET SDK 10.0.401 · Python 3.12.3
"เปิด Python จริง" = `SPTB_CVHOST_REAL_TESTS=1 SPTB_CVHOST_REAL_PYTHON=/tmp/sptb-venv/bin/python SPTB_CVHOST_REAL_PYTHONPATH=$PWD/cv/src`

| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| ค่าฐานก่อนแก้: ทั้งโปรเจกต์ CvHost.Tests ไม่เปิด opt-in | คลาวด์ Linux | FAIL 5, Passed 49, Skipped 23, รวม 77 |
| ค่าฐานก่อนแก้: ตัวกรอง ConfigBuilder เปิด Python จริง | คลาวด์ Linux | PASS 16, Skipped 1 |
| `dotnet build $P -c Release` และ `-c Debug` หลังแก้ | คลาวด์ Linux | PASS, 0 warning, 0 error |
| `dotnet test $P -c Release --no-build --filter "FullyQualifiedName~ConfigBuilder"` เปิด Python จริง | คลาวด์ Linux | PASS 21, Failed 0, Skipped 1 |
| `dotnet test $P -c Release --no-build` ไม่เปิด opt-in | คลาวด์ Linux | FAIL 5, Passed 52, Skipped 25, รวม 82 · ชื่อเทสต์ที่ล้มตรงกับค่าฐานทุกตัว ไม่มีล้มเพิ่ม |
| `PYTHONPATH=$PWD/cv/src /tmp/sptb-venv/bin/python -m pytest cv/tests/test_cvio_tracker_profile.py cv/tests/test_cvio_config.py -q -p no:cacheprovider` | คลาวด์ Linux | PASS 48 |
| `scripts/verify.ps1` (Debug+Release บน Windows) | - | NOT RUN (คลาวด์เป็น Linux) |
| เทสต์ Desktop/WPF รวม `ReviewTracksConfigAndCacheTests` | - | NOT RUN (WPF รันบน Linux ไม่ได้) · อ่านโค้ดแล้ว เทสต์นี้ตรวจแค่ `tracker.name` แต่ยังไม่ได้รัน |
| GitHub Actions `windows-latest` | - | NOT RUN (ตามกติกาคลาวด์ ไม่มี Windows CI) |
| รัน CV จริงด้วยโมเดล T38 จากโปรแกรม | - | NOT RUN (ไม่มีวิดีโอ โมเดล การ์ดจอ) |
| ทำงานต่อ (resume) จากงานที่ค้างอยู่จริง | - | NOT RUN (ไม่มีวิดีโอ โมเดล การ์ดจอ) |

เทสต์ที่ Skipped:
- ตัวกรอง ConfigBuilder 1 ตัว: `The_built_request_runs_through_CvRunner_and_the_config_file_is_the_built_text` เป็น `[PythonFact]` ซึ่งข้ามบนคลาวด์ Linux เหมือนค่าฐาน
- ทั้งโปรเจกต์ 25 ตัว = 23 ตัวเดิมของค่าฐาน + เทสต์ opt-in ใหม่ 2 ตัว (รันแล้วในแถวที่เปิด Python จริง)

เทสต์ที่ล้ม 5 ตัว (เหมือนค่าฐาน เกี่ยวกับ Windows: `kernel32.dll` และ path `C:\`): `Terminating_a_job_that_is_already_disposed_does_not_throw` และ `LocatorAndLayoutTests` 4 ตัว

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1 ส่งเฉพาะคีย์ที่ตั้ง · 0 ต้องส่ง · เทสต์ล้มก่อน | ทำแล้ว | เทสต์ใหม่ใน `ConfigBuilderTests.cs` และหลักฐานด้านบน |
| 2 ตัวตรวจจับเดิมไม่เปลี่ยน | ทำแล้ว | Python จริง: 5 ตัว × `bytetrack`/`botsort` ได้ 0.75 / 0.35 / 60 / 2 · `The_real_cv_accepts_the_default_config_and_reads_it_as_its_own_defaults` ผ่านโดยไม่แก้ |
| 3 T38 ได้ค่าที่จูน · ค่าผู้ใช้ชนะ | ทำแล้ว | Python จริง: 0.90 / 0.10 / 60 / 2 · ตั้ง op 0.80 ได้ 0.80 / 0.10 · ตั้ง 0.75 / 0.35 ได้ตามนั้น · ตั้ง low 0 และ lost 0 ได้ 0 |
| 4 ค่าผิดยังได้ `BadConfig` | ทำแล้ว | `Values_below_their_minimum_...`, `Values_that_cannot_be_written_...`, `Every_option_is_written_to_its_contract_field` ผ่านโดยไม่แก้ |
| 5 `verify.ps1` บน Windows | ยังไม่ทำ | NOT RUN ต้องรันบนเครื่องบลูก่อน merge |
| 6 diff เฉพาะไฟล์ที่อนุญาต · handoff | ทำแล้ว | รายการไฟล์ด้านบน (handoff ใช้ `core-t42.md` ตามไฟล์คลาวด์) |
| 7 รายการ NOT RUN บนคลาวด์ | ระบุแล้ว | ตารางทดสอบ (ต้องใส่ใน PR ด้วย) |

## ผลรีวิว (R1, Opus subagent ตัวใหม่ที่ไม่ได้เขียนโค้ด)
- ไม่พบข้อที่ต้องแก้ก่อน merge ในโค้ด · ข้อ 1-4 และ 6 ครบ (ข้อ 2-3 ยืนยันระดับตัวอ่าน config) · ข้อ 5 NOT RUN · ข้อ 7 ระบุแล้วทั้งในไฟล์นี้และใน PR
- ผู้รีวิวเอาเทสต์ใหม่ไปรันกับโค้ดเดิมจาก `main` เอง: ล้ม 5 ตัวตรงกับที่รายงาน · เทียบค่าตั้งทั้งชุดแบบเก่ากับแบบใหม่ของตัวตรวจจับเดิม 5 ตัว × 2 ตัวแทร็ก: เท่ากันทั้ง 10 กรณี
- อ่านโค้ดแล้ว ไม่มีส่วนอื่นใน `src/` ที่อ่านค่าตัวแทร็กจาก `config.json` และการทำงานต่อเทียบค่าที่แปลงแล้ว ไม่ได้เทียบข้อความในไฟล์
- แก้ตามรีวิว: คำอธิบายใน `CvConfigBuilder.cs` และ `CvConfigOptions.cs` (เดิมเขียนว่า tracker เป็นข้อยกเว้นเดียว แต่ `ball` ก็ส่งเฉพาะค่าที่ตั้ง) แล้วรันเทสต์ซ้ำ ได้ผลเท่าเดิม
- เทสต์และโค้ดทั้งหมดเขียนโดย Sonnet ส่วน session หลัก (Opus) แก้เฉพาะคำอธิบายตามรีวิวและไฟล์นี้

## ข้อควรรู้ (ไม่ได้เพิ่มตรรกะใน C#)
- T38 มี profile low 0.10 / op 0.90 · ถ้าผู้ใช้ตั้งแค่ค่าเดียว ฝั่ง Python จะเอาไปรวมกับอีกค่าจาก profile: ตั้ง `OpThreshold` ต่ำกว่า 0.10 หรือ `LowConfThreshold` สูงกว่า 0.90 จะถูกปฏิเสธเป็น usage error (low ต้องไม่เกิน op) · ตัวตรวจจับเดิมก็เป็นแบบเดียวกันกับค่าตั้งต้น 0.35 / 0.75 เหมือนก่อนแก้
- งาน T38 + `bytetrack` ที่เริ่มก่อน T42 โดยไม่ได้ตั้งค่า tracker จะทำต่อไม่ได้ (`resume_mismatch`) เพราะค่าที่ใช้จริงเปลี่ยน ถูกต้องแล้ว และโปรแกรมยังไม่เปิดให้เลือก T38
- หน้า Review Tracks ตอนนี้ไม่ได้ตั้งค่า tracker หรือตัวตรวจจับ (`ReviewTracksConfigFactory`)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- ไม่มี

## คำถามถึง Claude/บลู
- ไม่มี

## งานถัดไปที่ทำได้
1. รัน `scripts/verify.ps1` บนเครื่องบลูก่อน merge
2. รัน CV จริงด้วยโมเดล T38 และลองทำต่องานที่ค้างอยู่
