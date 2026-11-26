# SPTRACKBALL

โปรแกรมวิเคราะห์และสเกาต์ฟุตบอลแบบออฟไลน์บน Windows 11 สำหรับการเรียนการสอนและงานวิจัยระดับมหาวิทยาลัย พัฒนาด้วย WPF (.NET 10) ร่วมกับโปรเซส CV แยก (Python + ONNX Runtime) เพื่อรองรับทั้งการแท็กเหตุการณ์ด้วยคีย์บอร์ด/จอยและการแทร็กผู้เล่นและลูกบอล

## วิธีรันการตรวจสอบ (.NET)

```powershell
powershell -NoProfile -File scripts/verify.ps1
```

สคริปต์จะค้นหา .NET SDK `10.0.401` ตามลำดับ (`$env:SPTB_DOTNET` → `%LOCALAPPDATA%\SportScoutTools\dotnet\dotnet.exe` → `dotnet` ใน `PATH`) จากนั้นรัน `restore --locked-mode`, `build -c Debug --no-restore`, `build -c Release --no-restore`, และ `test -c Release --no-build --no-restore` พร้อมบันทึก log ไว้ที่ `%TEMP%\sptb-verify-*.log`

## เอกสารหลัก
- แผนหลักและสถาปัตยกรรม: [docs/plan/MASTER.md](docs/plan/MASTER.md)
- บันทึกการตัดสินใจ: [docs/decisions.md](docs/decisions.md)
- บัญชีไลเซนส์: [docs/licenses.md](docs/licenses.md)
