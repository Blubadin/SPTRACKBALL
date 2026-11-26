# Handoffs — lane cv (ใหม่สุดอยู่บนสุด)

# Handoff — 2026-11-27 — T02 — Neon (medium)

## ทำแล้ว
- สร้างแพ็กเกจ Python `sptb-cv` ใน `cv/` (`pyproject.toml` Python `>=3.12,<3.13`, `src` layout, extras `[runtime]`, `[cuda]`, `[dev]`)
- สร้างโมดูลหลัก:
  - `cv/src/sptb_cv/paths.py`: แปลง path แบบ absolute จาก `SPTB_DATA_DIR` / `SPTB_MODELS_DIR` (ค่าเริ่มต้น `C:\SPTRACKBALL\data` และ `C:\SPTRACKBALL\models`)
  - `cv/src/sptb_cv/models.py`: `ensure_source()` ดาวน์โหลดน้ำหนักต้นฉบับไปที่ `SPTB_MODELS_DIR\sources\` พร้อมตรวจ `source_sha256` (ถ้าไม่ตรงจะลบไฟล์และ raise `HashMismatchError`); `load_onnx()` ตรวจ `onnx_sha256_local` (ถ้ามีค่า) แล้วคืน `onnxruntime.InferenceSession`
  - `cv/src/sptb_cv/runtime.py` และ `__main__.py`: เลือก provider ตามลำดับ `CUDAExecutionProvider` -> `DmlExecutionProvider` -> `CPUExecutionProvider` (override ด้วย `--device cuda|dml|cpu`), ลงทะเบียน `torch/lib` และ `nvidia/*/bin` ผ่าน `os.add_dll_directory` ก่อน import `onnxruntime`, และคำสั่ง `python -m sptb_cv doctor` สร้างโมเดล ONNX จิ๋วใน memory รัน inference จริงแล้วรายงาน JSON
- สร้างสคริปต์และ lockfile:
  - `cv/scripts/setup.ps1` (ASCII ล้วน): รองรับ `-Profile runtime|cuda`, สร้าง `.venv` / `.venv-cuda` ด้วย `py -3.12`, ติดตั้งจาก lockfile แบบ `--no-deps` เพื่อป้องกัน `trackers==2.7.0` ดึง `opencv-python` (non-headless) หรือ `rfdetr` ดึง `onnxruntime` ปกติ, และตรวจหลังติดตั้งว่ามี `onnxruntime-directml` (`.venv`) หรือ `onnxruntime-gpu` (`.venv-cuda`) เพียงตัวเดียว และไม่มี `ultralytics`
  - `cv/requirements-runtime.lock` (58 packages) และ `cv/requirements-cuda.lock` (89 packages พร้อม `--extra-index-url https://download.pytorch.org/whl/cu126`, `torch==2.9.1+cu126`, `torchvision==0.24.1+cu126`, `onnxruntime-gpu==1.24.4`)
  - `cv/scripts/license_report.py`: สแกนไลเซนส์ทุกแพ็กเกจใน venv, ล้มด้วย exit code 1 เมื่อเจอ AGPL/GPL (ยกเว้น LGPL), CC-BY-NC, non-commercial, `ultralytics`, หรือ `UNKNOWN`, พร้อม allowlist ที่มีเหตุผลชัดเจน (`numpy`, `scipy`, `opencv-python-headless`, `av`)
- สร้างทะเบียนโมเดล `models/registry.json` สำหรับ `rf-detr-n`, `rf-detr-s`, `rf-detr-m`, `yolox-s`, `yolox-m` (Apache-2.0 เท่านั้น) พร้อม `source_sha256` ที่สตรีมคำนวณจริงจาก URL ต้นทาง (และตรวจ MD5 ตรงกับ `rfdetr.assets.model_weights`)
- เขียนเทสต์แบบ Red-first ใน `cv/tests/test_env_and_models.py` (เห็น Red ล้ม 9/9 ก่อนเขียนโค้ด แล้วแก้จน Green 10/10 ทั้ง 2 venv)
- เพิ่มแถวบัญชีไลเซนส์ท้ายตาราง `docs/licenses.md` (ไม่แก้แถวเดิม)

## ไฟล์ที่เปลี่ยน
- `cv/pyproject.toml`
- `cv/requirements-runtime.lock`
- `cv/requirements-cuda.lock`
- `cv/scripts/setup.ps1`
- `cv/scripts/license_report.py`
- `cv/src/sptb_cv/__init__.py`
- `cv/src/sptb_cv/__main__.py`
- `cv/src/sptb_cv/models.py`
- `cv/src/sptb_cv/paths.py`
- `cv/src/sptb_cv/runtime.py`
- `cv/tests/test_env_and_models.py`
- `models/registry.json`
- `docs/licenses.md` (เพิ่มแถวท้ายตารางเท่านั้น)
- `docs/plan/handoffs/cv.md`

## ทดสอบ
| คำสั่ง/ขั้นตอน | เครื่อง | ผล |
|---|---|---|
| Red-first: `cv\.venv\Scripts\python -m pytest cv\tests -q` (ก่อนเขียน logic) | Windows 11 / RTX 4050 + Radeon 680M | FAIL as expected (9 failed in 1.80s) |
| Clean rebuild: ลบ `cv\.venv` และ `cv\.venv-cuda` แล้วรัน `powershell -NoProfile -File cv\scripts\setup.ps1 -Profile runtime` และ `-Profile cuda` | Windows 11 / Python 3.12.10 | PASS (`Verified 59 packages; sole ORT=onnxruntime-directml==1.24.4`, `Verified 91 packages; sole ORT=onnxruntime-gpu==1.24.4`) |
| `cv\.venv\Scripts\python -m pytest cv\tests -q` | Windows 11 | PASS (10 passed in 5.26s) |
| `cv\.venv-cuda\Scripts\python -m pytest cv\tests -q` | Windows 11 | PASS (10 passed in 8.92s) |
| `cv\.venv\Scripts\python -m sptb_cv doctor` | Windows 11 | PASS (`selected_provider: DmlExecutionProvider`, `inference_ok: true`) |
| `cv\.venv-cuda\Scripts\python -m sptb_cv doctor` | Windows 11 | PASS (`selected_provider: CUDAExecutionProvider`, `torch_cuda_available: true`, `inference_ok: true`) |
| `cv\.venv\Scripts\python cv\scripts\license_report.py` | Windows 11 | PASS (60 packages scanned, 0 violations) |
| `cv\.venv-cuda\Scripts\python cv\scripts\license_report.py` | Windows 11 | PASS (91 packages scanned, 0 violations) |
| `pipdeptree` ทั้งสอง venv | Windows 11 | PASS (ไม่พบ `ultralytics`) |

## เกณฑ์ผ่านในแคปซูล (ทีละข้อ)
| ข้อ | ผล | หลักฐาน |
|---|---|---|
| 1. ลบ venv ทั้งสองแล้วรัน `setup.ps1 -Profile runtime` และ `-Profile cuda` สำเร็จ | ทำแล้ว (PASS) | `setup.ps1` จบด้วย exit 0 ทั้งสองโปรไฟล์หลังลบ `cv\.venv` และ `cv\.venv-cuda` |
| 2. `cv\.venv\Scripts\python -m pytest cv\tests -q` ผ่าน | ทำแล้ว (PASS) | `10 passed in 5.26s` (และ `10 passed in 8.92s` ใน `.venv-cuda`) |
| 3. `doctor` แสดง `DmlExecutionProvider` (`.venv`) และ `CUDAExecutionProvider` (`.venv-cuda`) | ทำแล้ว (PASS) | แนบ JSON ด้านล่างทั้งสองตัว (`inference_ok: true` ทั้งคู่) |
| 4. `license_report.py` ผ่านทั้งสอง venv และทุกแพ็กเกจหลักอยู่ใน `docs/licenses.md` | ทำแล้ว (PASS) | `60 packages` (`.venv`) และ `91 packages` (`.venv-cuda`) 0 violations; เพิ่มแถวใน `docs/licenses.md` |
| 5. `pipdeptree` ยืนยันว่าไม่มี `ultralytics` | ทำแล้ว (PASS) | `Select-String -Pattern "ultralytics"` ว่างทั้งสอง venv (แนบสรุป `pipdeptree` ด้านล่าง) |

### หลักฐาน JSON จาก `doctor`

#### `cv\.venv\Scripts\python -m sptb_cv doctor`
```json
{
  "python_version": "3.12.10",
  "venv_prefix": "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv",
  "cuda_dll_dirs_added": [],
  "available_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_provider": "DmlExecutionProvider",
  "active_session_providers": [
    "DmlExecutionProvider",
    "CPUExecutionProvider"
  ],
  "inference_ok": true,
  "inference_error": null,
  "torch_version": null,
  "torch_cuda_available": null,
  "gpu_names": [
    "AMD Radeon(TM) 680M",
    "NVIDIA GeForce RTX 4050 Laptop GPU"
  ],
  "sptb_data_dir": "C:\\SPTRACKBALL\\data",
  "sptb_models_dir": "C:\\SPTRACKBALL\\models"
}
```
*(ช่อง `"packages"` มี 60 แพ็กเกจ ตรงกับ `cv/requirements-runtime.lock` + `sptb-cv==0.1.0`)*

#### `cv\.venv-cuda\Scripts\python -m sptb_cv doctor`
```json
{
  "python_version": "3.12.10",
  "venv_prefix": "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv-cuda",
  "cuda_dll_dirs_added": [
    "C:\\SPTRACKBALL_WT\\t02\\cv\\.venv-cuda\\Lib\\site-packages\\torch\\lib"
  ],
  "available_providers": [
    "TensorrtExecutionProvider",
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_providers": [
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "selected_provider": "CUDAExecutionProvider",
  "active_session_providers": [
    "CUDAExecutionProvider",
    "CPUExecutionProvider"
  ],
  "inference_ok": true,
  "inference_error": null,
  "torch_version": "2.9.1+cu126",
  "torch_cuda_available": true,
  "gpu_names": [
    "AMD Radeon(TM) 680M",
    "NVIDIA GeForce RTX 4050 Laptop GPU"
  ],
  "sptb_data_dir": "C:\\SPTRACKBALL\\data",
  "sptb_models_dir": "C:\\SPTRACKBALL\\models"
}
```
*(ช่อง `"packages"` มี 91 แพ็กเกจ ตรงกับ `cv/requirements-cuda.lock` + `sptb-cv==0.1.0`)*

### หลักฐาน `pipdeptree` (ตรวจสอบ `ultralytics` และโครง dependency หลัก)
- ค้นหาคำว่า `ultralytics` ในผล `pipdeptree` ของทั้ง `cv\.venv` และ `cv\.venv-cuda`: **ไม่พบ** (0 matches)
- ข้อสังเกตจาก `pipdeptree`: `trackers==2.7.0` ประกาศ dependency `opencv-python>=4.8.0` แต่โปรเจกต์เลือกติดตั้ง `opencv-python-headless==5.1.0.95` เพียงตัวเดียวผ่าน lockfile (`--no-deps`) เพื่อหลีกเลี่ยง `opencv-python` ตัวเต็มและรักษาสิทธิ์ใช้งานโมดูล `cv2`
- ใน `.venv`: `onnxruntime-directml==1.24.4` (ไม่พบ `onnxruntime` หรือ `onnxruntime-gpu`)
- ใน `.venv-cuda`: `onnxruntime-gpu==1.24.4`, `torch==2.9.1+cu126`, `torchvision==0.24.1+cu126`, `rfdetr==1.12.1`, `onnx==1.23.2`, `onnxscript==0.7.2` (ไม่พบ `onnxruntime` หรือ `onnxruntime-directml`)

## Dependency ใหม่ (ต้องอยู่ใน docs/licenses.md)
- runtime (`cv\.venv`): `numpy==2.5.5`, `opencv-python-headless==5.1.0.95` (LGPL FFmpeg bundled), `onnxruntime-directml==1.24.4` (+ Microsoft `DirectML.dll`), `pyarrow==26.0.1`, `scipy==1.18.1`, `scikit-learn==1.9.1`, `supervision==0.32.3` (ดึง `av==19.0.2`), `trackers==2.7.0`
- cuda (`cv\.venv-cuda`, ใช้ในเครื่องเท่านั้น): เพิ่ม `onnxruntime-gpu==1.24.4`, `torch==2.9.1+cu126` (รวม CUDA/cuDNN DLLs ใน `torch/lib`), `torchvision==0.24.1+cu126`, `rfdetr==1.12.1`, `onnx==1.23.2`, `onnxscript==0.7.2`
- dev: `pytest==9.2.0`, `pipdeptree==4.2.16`
- บันทึกครบใน `docs/licenses.md` แล้ว

## ข้อสังเกต/คำถามถึง Claude/บลู
- **ข้อสังเกตเรื่อง `av` (`PyAV 19.0.2`) ที่ถูกดึงโดย `supervision==0.32.3`:** โค้ด Python ของ `av` เป็น `BSD-3-Clause` และ `avcodec_license()` รายงาน `LGPL version 3 or later` แต่ในโฟลเดอร์ `site-packages\av.libs\` ของ wheel บน PyPI มีไฟล์ `libx264-165-*.dll` และ `libx265-*.dll` ติดมาด้วย (จากการคอมไพล์ `--enable-libx264 --enable-libx265`) โดยโปรเจกต์ `sptb-cv` ไม่ได้ใช้ `av` เข้ารหัสวิดีโอ — ก่อนปล่อย/แจกจ่ายเชิงพาณิชย์ควรลบ DLL ทั้งสองหรือเปลี่ยนวิธีบิลด์ `av` เพื่อไม่ให้มีปัญหาลิขสิทธิ์ x264/x265 (ได้ใส่หมายเหตุใน allowlist ของ `license_report.py` และ `docs/licenses.md` แล้ว)

## งานถัดไปที่ทำได้
1. พร้อมให้ Claude ตรวจ T02 และเริ่มงาน **T03** (วัดฐาน CV บน SoccerTrack v2 โดยแตกจาก `task/t02-cv-env` หรือ `main` หลัง merge)
