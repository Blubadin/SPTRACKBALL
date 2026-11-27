# บัญชีไลเซนส์ (ทุกแพ็กเกจ + ทุกไฟล์น้ำหนักโมเดล + ทุกชุดข้อมูล)

กฎ: อนุญาต Apache-2.0 / MIT / BSD / LGPL (dynamic link เท่านั้น) / CC BY (ข้อมูล, ต้องให้เครดิต)
ห้ามใช้: AGPL, GPL, CC BY-NC, "research only", NOT STATED · ถ้าไม่แน่ใจให้ถาม Claude ก่อนใช้

| ชื่อ | เวอร์ชัน | ใช้ที่ | ไลเซนส์โค้ด | ไลเซนส์น้ำหนัก/ข้อมูล | URL | ตรวจโดย/วันที่ |
|---|---|---|---|---|---|---|
| SoccerTrack v2 (ข้อมูล) | HF main @ 78198e4 | data/ (ทดสอบ/เทรน) | MIT | CC BY 4.0 (ต้องให้เครดิต Scott et al.) | https://huggingface.co/datasets/atomscott/soccertrack-v2 | Claude 2026-11-27 |
| RF-DETR | ต้องระบุ | cv | Apache-2.0 | Apache-2.0 **เฉพาะ N/S/M/L** (Atto/Femto/Pico/XL/2XL = PML ห้ามใช้) | https://github.com/roboflow/rf-detr | Claude 2026-11-27 (จากผลค้น) |
| Microsoft.NET.Test.Sdk | 17.14.1 | tests/Sptb.Foundation.Tests | MIT | – | https://github.com/microsoft/vstest | Anti-Gravity 2026-11-27 |
| xunit | 2.9.3 | tests/Sptb.Foundation.Tests | Apache-2.0 | – | https://github.com/xunit/xunit | Anti-Gravity 2026-11-27 |
| xunit.runner.visualstudio | 3.1.5 | tests/Sptb.Foundation.Tests | Apache-2.0 | – | https://github.com/xunit/visualstudio.xunit | Anti-Gravity 2026-11-27 |
| numpy | 2.5.5 | cv (runtime, cuda) | BSD-3-Clause (wheel รวม OpenBLAS/libgfortran ใต้ GCC Runtime Library Exception) | – | https://pypi.org/project/numpy/2.5.5/ | Anti-Gravity (T02) 2026-11-27 |
| opencv-python-headless | 5.1.0.95 | cv (runtime, cuda) | Apache-2.0 (ข้างใน wheel มีไบนารี FFmpeg แบบ **LGPL**; ห้ามติดตั้ง `opencv-python` ตัวเต็ม) | – | https://pypi.org/project/opencv-python-headless/5.1.0.95/ | Anti-Gravity (T02) 2026-11-27 |
| onnxruntime-directml | 1.24.4 | cv (runtime — แจกจ่าย) | MIT | – | https://pypi.org/project/onnxruntime-directml/1.24.4/ | Anti-Gravity (T02) 2026-11-27 |
| DirectML.dll | (มากับ onnxruntime-directml 1.24.4 / Windows) | cv (runtime — แจกจ่าย) | Microsoft Software License Terms (DirectML; ตรวจเงื่อนไข redistributable ก่อนปล่อย v1.0) | – | https://learn.microsoft.com/en-us/windows/ai/directml/dml | Anti-Gravity (T02) 2026-11-27 |
| pyarrow | 26.0.1 | cv (runtime, cuda) | Apache-2.0 | – | https://pypi.org/project/pyarrow/26.0.1/ | Anti-Gravity (T02) 2026-11-27 |
| scipy | 1.18.1 | cv (runtime, cuda) | BSD-3-Clause (wheel รวม OpenBLAS/libgfortran ใต้ GCC Runtime Library Exception) | – | https://pypi.org/project/scipy/1.18.1/ | Anti-Gravity (T02) 2026-11-27 |
| scikit-learn | 1.9.1 | cv (runtime, cuda) | BSD-3-Clause | – | https://pypi.org/project/scikit-learn/1.9.1/ | Anti-Gravity (T02) 2026-11-27 |
| supervision | 0.32.3 | cv (runtime, cuda) | MIT | – | https://pypi.org/project/supervision/0.32.3/ | Anti-Gravity (T02) 2026-11-27 |
| av (PyAV, ดึงโดย supervision) | 19.0.2 | cv (runtime, cuda) | BSD-3-Clause (binding); `avcodec_license()` รายงาน LGPL-3.0+ แต่ wheel มี `libx264`/`libx265` DLL ติดมาด้วย (**ต้องลบ/บิลด์ใหม่ก่อนแจกจ่ายเชิงพาณิชย์**) | – | https://pypi.org/project/av/19.0.2/ | Anti-Gravity (T02) 2026-11-27 |
| trackers | 2.7.0 | cv (runtime, cuda) | Apache-2.0 (ติดตั้งแบบ `--no-deps` จาก lockfile เพื่อกันการดึง `opencv-python`) | – | https://pypi.org/project/trackers/2.7.0/ | Anti-Gravity (T02) 2026-11-27 |
| onnxruntime-gpu | 1.24.4 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | MIT | – | https://pypi.org/project/onnxruntime-gpu/1.24.4/ | Anti-Gravity (T02) 2026-11-27 |
| torch | 2.9.1+cu126 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | BSD-3-Clause | – | https://download.pytorch.org/whl/cu126 | Anti-Gravity (T02) 2026-11-27 |
| CUDA / cuDNN DLLs (ใน `torch/lib`) | CUDA 12.6 / cuDNN 9 (มากับ `torch==2.9.1+cu126`) | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | NVIDIA CUDA EULA / cuDNN SLA (**ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | – | https://developer.nvidia.com/cuda-toolkit | Anti-Gravity (T02) 2026-11-27 |
| torchvision | 0.24.1+cu126 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | BSD-3-Clause | – | https://download.pytorch.org/whl/cu126 | Anti-Gravity (T02) 2026-11-27 |
| rfdetr (pinned) | 1.12.1 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | Apache-2.0 | Apache-2.0 เฉพาะ Detection N/S/M/L (ดูแถว RF-DETR ด้านบน) | https://pypi.org/project/rfdetr/1.12.1/ | Anti-Gravity (T02) 2026-11-27 |
| onnx | 1.23.2 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | Apache-2.0 | – | https://pypi.org/project/onnx/1.23.2/ | Anti-Gravity (T02) 2026-11-27 |
| onnxscript | 0.7.2 | cv (cuda — **ใช้ในเครื่องเท่านั้น ไม่แจกจ่าย**) | MIT | – | https://pypi.org/project/onnxscript/0.7.2/ | Anti-Gravity (T02) 2026-11-27 |
| pytest | 9.2.0 | cv (dev — ทดสอบเท่านั้น) | MIT | – | https://pypi.org/project/pytest/9.2.0/ | Anti-Gravity (T02) 2026-11-27 |
| pipdeptree | 4.2.16 | cv (dev — ตรวจสอบ dependency) | MIT | – | https://pypi.org/project/pipdeptree/4.2.16/ | Anti-Gravity (T02) 2026-11-27 |
| RF-DETR weights (N/S/M) | COCO `checkpoint_best_regular.pth` | models/registry.json (นอก git) | Apache-2.0 | Apache-2.0 | https://repo.roboflow.com/rfdetr/nano_coco/checkpoint_best_regular.pth (และ small/medium) | Anti-Gravity (T02) 2026-11-27 |
| YOLOX weights (`yolox-s`, `yolox-m`) | 0.1.1rc0 `.pth` | models/registry.json (นอก git) | Apache-2.0 | Apache-2.0 (Megvii-BaseDetection/YOLOX release 0.1.1rc0) | https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_s.pth | Anti-Gravity (T02) 2026-11-27 |
