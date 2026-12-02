# T03 CV Baseline Benchmark Report — SoccerTrack v2 Panoramic Player Detection & Tracking

**Date:** 2026-12-02  
**Branch:** `task/t03-cv-baseline` (branched from `task/t02-cv-env`)  
**Scope:** Zero-shot COCO-pretrained Apache-2.0 baselines (`person` class only) — no fine-tuning or training performed; hyperparameter tuning performed strictly on `117093` (never on test clips `118578` or `132877`).

---

## 1. Environment, Hardware & Model Provenance

### Hardware & OS
- **CPU:** AMD Ryzen 7 7735HS with Radeon Graphics (8 cores / 16 logical processors)
- **Discrete GPU (`DXGI device_id=1`):** NVIDIA GeForce RTX 4050 Laptop GPU (`5920 MB` dedicated VRAM, driver `32.0.16.2124`)
- **Integrated GPU (`DXGI device_id=0`):** AMD Radeon(TM) 680M (`483 MB` dedicated VRAM, driver `32.0.21045.22005`)
- **Python:** 3.12 (`cv\.venv` for `runtime`/DirectML/CPU, `cv\.venv-cuda` for CUDA export & caching)

### Exact Package Versions
- **Runtime venv (`cv\.venv`):** `numpy==2.5.5`, `opencv-python-headless==5.1.0.95`, `onnxruntime-directml==1.24.4`, `pyarrow==26.0.1`, `pycocotools==2.0.11`, `scipy==1.18.1`, `scikit-learn==1.9.1`, `supervision==0.32.3`, `trackers==2.7.0`, `trackeval==1.3.0`, `pytest==9.2.0`, `pipdeptree==4.2.16`.
- **CUDA venv (`cv\.venv-cuda`):** `numpy==2.5.5`, `onnx==1.23.2`, `onnxruntime-gpu==1.24.4`, `onnxscript==0.7.2`, `rfdetr==1.12.1`, `torch==2.9.1+cu126`, `torchvision==0.24.1+cu126`, `pyarrow==26.0.1`, `pycocotools==2.0.11`, `supervision==0.32.3`, `trackers==2.7.0`, `trackeval==1.3.0`, `pytest==9.2.0`, `pipdeptree==4.2.16`.
- **Compliance check:** `license_report.py` reports 0 violations on both venvs; `pipdeptree` confirms neither `ultralytics` nor non-headless `opencv-python` is installed.

### Model Registry & Checksums (`models/registry.json`)
All models use static batch-1 ONNX exported from Apache-2.0 COCO weights stored outside git under `%SPTB_MODELS_DIR%` (`C:\SPTRACKBALL\models`):

| Model | Weights License | Input Size | `person` Class ID | Source SHA-256 (`sources/*.pth`) | Local ONNX SHA-256 (`onnx/*.onnx`) |
|---|---|---|---|---|---|
| `rf-detr-n` | Apache-2.0 | `384x384` | `1` (91-class COCO) | `d8d6b9ee57d4d0ed2b1f305163624712a0532cb7bce0c747317984fc5457440d` | `af42c866b8dd541e04a02dee85f1fb97d7b216f7f09ff8877870ab3d272a48a2` |
| `rf-detr-s` | Apache-2.0 | `512x512` | `1` (91-class COCO) | `d81979a9213a2109345158ce9232668df4c1ae52e9b8db3f2ec0a8cbad959b33` | `277375b013e0a23f6877b900fc16ab62623d0eb9e1c9165ecce5b8e0a0e31c50` |
| `rf-detr-m` | Apache-2.0 | `576x576` | `1` (91-class COCO) | `749ff6071828aaffac63e204c4f4135ed3d6cdae4d702e086c360edc3b5768c8` | `a9b75419a303d105f8101d79ddc1e35d42e5bca55b3681b2f70e33faf6842066` |
| `yolox-s` | Apache-2.0 | `640x640` | `0` (80-class COCO) | `f55ded7181e1b0c13285c56e7790b8f0e8f8db590fe4edb37f0b7f345c913a30` | `e5dcd910b567c58c23ab1767b6ac9ac4e890a6640a87963949f8079699036ec9` |
| `yolox-m` | Apache-2.0 | `640x640` | `0` (80-class COCO) | `60076992b32da82951c90cfa7bd6ab70eba9eda243e08b940a396f60ac2d19b6` | `18f44a4a2982473cf901c3cab1e0a5cfa926c5263fd8a9619dd2957a06e8373c` |

Note on `rf-detr-m`: exported (`120,764,984` bytes) and cached/benchmarked cleanly inside 6 GB RTX 4050 VRAM (`max_sub_batch=4` for YOLOX tiled CUDA caching; static batch-1 inference for speed benchmarks). No OOM on M.

---

## 2. Dataset & Step 1 Frame Offset Verification

### Clips Evaluated (Metadata Read Dynamically From `.mp4`)
- **`117093` (Tuning):** `4096x1080`, `5976` frames, `25.0 fps` (`131,472` GT boxes — 22 players/frame, no ball/referees).
- **`118578` (Test):** `4096x1080`, `6000` frames, `25.0 fps` (`132,000` GT boxes).
- **`132877` (Test):** `4096x1084`, `5958` frames, `25.0 fps` (`131,076` GT boxes).

### Frame Offset Check (Acceptance #2)
Run on the first 50 frames (`0..49`, evaluated across interior frames `1..48` so `-1, 0, +1` share identical frame support) using `rf-detr-n.onnx` (`1x8` tiled):

| Clip ID | Offset `-1` Mean IoU (@0.3 / @0.5) | Offset `0` Mean IoU (@0.3 / @0.5) | Offset `+1` Mean IoU (@0.3 / @0.5) | Optimal Offset |
|---|---:|---:|---:|---:|
| `118578` | `0.807443 (TP=1053)` / `0.810606 (TP=1047)` | **`0.827471 (TP=1054)` / `0.829534 (TP=1051)`** | `0.772581 (TP=1054)` / `0.775744 (TP=1047)` | **`0`** |
| `132877` | `0.793312 (TP=1015)` / `0.799334 (TP=997)` | **`0.827841 (TP=1020)` / `0.830879 (TP=1012)`** | `0.782620 (TP=1019)` / `0.787593 (TP=1005)` | **`0`** |
| `117093` | `0.806357 (TP=1038)` / `0.818559 (TP=1022)` | **`0.837737 (TP=1038)` / `0.846575 (TP=1030)`** | `0.799840 (TP=1038)` / `0.808788 (TP=1027)` | **`0`** |

Result: Optimal frame offset is **`0`** on every tested clip (stop condition cleared).

### Pitch Mask Coverage (`cv/benchmarks/T03/pitch_masks.json`)
Hand-defined pitch polygons verified against all ground-truth player foot points `(x + w/2, y + h)`:
- `117093`: `131,472 / 131,472` (`100.0000%`) inside pitch polygon (`47` vertices).
- `118578`: `132,000 / 132,000` (`100.0000%`) inside pitch polygon (`32` vertices).
- `132877`: `131,076 / 131,076` (`100.0000%`) inside pitch polygon (`44` vertices).

---

## 3. Input Strategies & Tuning Protocol (`117093` Only)

### Input Strategies
1. **`full_frame`:** Direct resize/letterbox of the entire `4096x1080` (`4096x1084`) panorama to model input resolution (`384..640`).
2. **`tiled` (`1x8` panoramic pitch strip):** `compute_pitch_tiles(w, h, rows=1, cols=8, y_min_frac=0.06, y_max_frac=0.78, overlap=0.18)` produces 8 horizontally overlapping crops covering the full pitch strip without horizontal tile seams cutting mid-pitch players (`608x779` for `4096x1080`; `608x781` for `4096x1084`), merged with greedy NMS (`IoU >= 0.50`, `yolox_nms_iou=0.45`). Empirically chosen on the first 100 frames of `117093`, where `1x8` outperformed `2x5..2x7` (`rf-detr-n`: `AP50=0.8814, P=0.7606, R=0.9777` vs `2x7`: `AP50=0.8604, P=0.6710`; `yolox-s`: `AP50=0.8885, P=0.7674, R=0.9836`).

### Detection Operating Curves & Tracker Tuning on `117093`
Full-clip (`5976` frames, `in_pitch`) detection `P / R / F1` sweep on `117093` demonstrates strong `tiled` detection quality when evaluated at balanced thresholds (`0.50–0.65`), whereas raw `full_frame` loses far-side small players:
- `tiled rf-detr-m` (`AP50=0.8883`): `R=0.939` @ `0.50`, `R=0.925` @ `0.55`, `R=0.904 / P=0.834` @ `0.60`, peak `F1=0.878` (`P=0.883, R=0.874`) @ `0.65`.
- `tiled yolox-m` (`AP50=0.8775`): peak `F1=0.890` (`P=0.887, R=0.893`) @ `0.55`; `P=0.903, R=0.874` @ `0.60`.
- `tiled rf-detr-s` (`AP50=0.8799`): peak `F1=0.868` (`P=0.849, R=0.888`) @ `0.60`; `tiled yolox-s` (`AP50=0.8657`): peak `F1=0.882` (`P=0.893, R=0.871`) @ `0.60`; `tiled rf-detr-n` (`AP50=0.8671`): peak `F1=0.866` (`P=0.868, R=0.865`) @ `0.55`.
- `full_frame`: `rf-detr-m` peaks at `AP50=0.5642` (`F1=0.659`, `R=0.609` @ `0.25`); `rf-detr-s` `AP50=0.5016`; `rf-detr-n` `AP50=0.2938`; `yolox-s` `AP50=0.0575`; `yolox-m` `AP50=0.0747`.

For ByteTrack and BoT-SORT (`trackers==2.7.0`, `enable_cmc=False`, deterministic `np.lexsort` input ordering, `max_dets_per_frame=100`, `minimum_consecutive_frames=2`), hyperparameter grids on the first 1500 frames of `117093` (`tuning_117093.json` -> `tuned_config_117093.json`, capped at `op_threshold <= 0.75` for `tiled` to prevent extreme high-threshold birth starvation) selected:
- Most `tiled` configs: `op_threshold=0.75`, `low_conf_threshold=0.25` (or `0.35` for `rf-detr-n/m` & `yolox-m` ByteTrack, where high `track_activation_threshold=0.75` suppresses false track births from off-pitch/borderline clutter while `low_conf=0.25–0.35` retains players during stage-2 association; `lost_buffer=30`, except `60` for `yolox-m` ByteTrack; `yolox-s` BoT-SORT peaked at `op=0.60, low=0.15, buf=30`).
- `full_frame` configs: `op_threshold=0.30–0.35` (`0.20–0.30` for YOLOX), `low_conf_threshold=0.10–0.15`, `lost_buffer=30`.

Note: Because `eval_benchmark.py` reports `P` and `R` at the tracker's `op_threshold` (`0.75` for most tiled runs), single-frame `R` in `results.csv` appears lower (`0.57–0.84`) than raw detection recall at `0.50–0.60` (`0.83–0.94`), even though ByteTrack stage-2 association still recovers `DetA=0.68–0.78` on pitch. `AP50` is threshold-independent.

---

## 4. Full Detection & Tracking Accuracy (`results.csv`)

Determinism verification (Acceptance #4): All **60** `(clip × model × strategy × tracker)` tracking runs verified bit-for-bit identical output arrays across two independent runs from Parquet caches (`repeat_exact = True` on all `120 / 120` rows, `status = OK`), and `TrackEval` was run twice on primary `rf-detr-s tiled bytetrack` across all 3 clips & both scopes with identical `HOTA`, `IDF1`, and `IDsw`.

### Clip `118578` (Test — `4096x1080`, `6000` frames)
| Model | Strategy | Tracker | Scope | low/op/buf | AP50 | P | R | HOTA | DetA | AssA | IDF1 | IDsw | MOTA |
|---|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `rf-detr-n` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.2304 | 0.5898 | 0.2507 | 0.0827 | 0.1798 | 0.0400 | 0.0671 | 1243 | -0.6394 |
| `rf-detr-n` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.2361 | 0.6072 | 0.2507 | 0.0870 | 0.1996 | 0.0400 | 0.0725 | 1243 | -0.4685 |
| `rf-detr-n` | `full_frame` | `botsort` | `all_frame` | 0.15/0.35/30 | 0.2304 | 0.5898 | 0.2507 | 0.0807 | 0.1846 | 0.0370 | 0.0753 | 853 | -0.1294 |
| `rf-detr-n` | `full_frame` | `botsort` | `in_pitch` | 0.15/0.35/30 | 0.2361 | 0.6072 | 0.2507 | 0.0836 | 0.1983 | 0.0370 | 0.0795 | 853 | -0.0397 |
| `rf-detr-n` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.8080 | 0.8558 | 0.5722 | 0.2635 | 0.5417 | 0.1288 | 0.2322 | 554 | 0.5910 |
| `rf-detr-n` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | 0.8614 | 0.8882 | 0.5722 | 0.2862 | 0.6396 | 0.1289 | 0.2561 | 554 | 0.7978 |
| `rf-detr-n` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.8080 | 0.8558 | 0.5722 | 0.2591 | 0.5380 | 0.1256 | 0.2268 | 475 | 0.6066 |
| `rf-detr-n` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8614 | 0.8882 | 0.5722 | 0.2723 | 0.5945 | 0.1256 | 0.2408 | 475 | 0.7253 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.3/30 | 0.3923 | 0.5137 | 0.4781 | 0.1111 | 0.2391 | 0.0543 | 0.0919 | 1646 | -0.5704 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.3/30 | 0.4144 | 0.5812 | 0.4781 | 0.1227 | 0.2928 | 0.0543 | 0.1061 | 1646 | -0.2187 |
| `rf-detr-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.35/30 | 0.3923 | 0.5899 | 0.4336 | 0.1242 | 0.2740 | 0.0591 | 0.1228 | 955 | -0.0315 |
| `rf-detr-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.35/30 | 0.4144 | 0.6414 | 0.4336 | 0.1297 | 0.2996 | 0.0591 | 0.1307 | 955 | 0.0887 |
| `rf-detr-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.8414 | 0.8629 | 0.7323 | 0.2980 | 0.5357 | 0.1665 | 0.2469 | 463 | 0.5260 |
| `rf-detr-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.8788 | 0.8960 | 0.7323 | 0.3365 | 0.6835 | 0.1664 | 0.2848 | 463 | 0.8420 |
| `rf-detr-s` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.8414 | 0.8629 | 0.7323 | 0.2996 | 0.5875 | 0.1539 | 0.2594 | 417 | 0.6636 |
| `rf-detr-s` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8788 | 0.8960 | 0.7323 | 0.3159 | 0.6534 | 0.1539 | 0.2759 | 417 | 0.7905 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.4823 | 0.6966 | 0.4827 | 0.1476 | 0.2848 | 0.0786 | 0.1366 | 1061 | -0.2440 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.5070 | 0.7571 | 0.4827 | 0.1610 | 0.3389 | 0.0788 | 0.1539 | 1061 | 0.0309 |
| `rf-detr-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.4823 | 0.6058 | 0.5455 | 0.1275 | 0.2802 | 0.0607 | 0.1155 | 1049 | -0.0833 |
| `rf-detr-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.5070 | 0.6958 | 0.5455 | 0.1392 | 0.3350 | 0.0607 | 0.1307 | 1049 | 0.1721 |
| `rf-detr-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.8533 | 0.8616 | 0.7664 | 0.3098 | 0.5898 | 0.1632 | 0.2696 | 422 | 0.6451 |
| `rf-detr-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | **0.8875** | 0.9014 | 0.7664 | 0.3359 | **0.6938** | 0.1632 | 0.2960 | 422 | **0.8463** |
| `rf-detr-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.8533 | 0.8616 | 0.7664 | 0.3257 | 0.6048 | 0.1763 | 0.2807 | 373 | 0.6821 |
| `rf-detr-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | **0.8875** | 0.9014 | 0.7664 | 0.3427 | 0.6700 | 0.1764 | 0.2978 | 373 | 0.8042 |
| `yolox-s` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0432 | 0.5673 | 0.0398 | 0.0416 | 0.0478 | 0.0370 | 0.0471 | 91 | 0.0070 |
| `yolox-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.0483 | 0.5798 | 0.0398 | 0.0417 | 0.0478 | 0.0370 | 0.0472 | 91 | 0.0086 |
| `yolox-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0432 | 0.5682 | 0.0253 | 0.0296 | 0.0297 | 0.0298 | 0.0307 | 65 | 0.0109 |
| `yolox-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.0483 | 0.5856 | 0.0253 | 0.0296 | 0.0297 | 0.0298 | 0.0308 | 65 | 0.0123 |
| `yolox-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.8384 | 0.8938 | 0.6955 | 0.3033 | 0.5930 | 0.1561 | 0.2783 | 475 | 0.6775 |
| `yolox-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.8611 | 0.9048 | 0.6955 | 0.3203 | 0.6612 | 0.1562 | 0.2964 | 475 | 0.8085 |
| `yolox-s` | `tiled` | `botsort` | `all_frame` | 0.15/0.6/30 | 0.8384 | 0.8265 | 0.8819 | 0.2899 | 0.5426 | 0.1562 | 0.2518 | 555 | 0.5550 |
| `yolox-s` | `tiled` | `botsort` | `in_pitch` | 0.15/0.6/30 | 0.8611 | 0.8903 | **0.8819** | 0.3144 | 0.6393 | 0.1562 | 0.2775 | 555 | 0.7657 |
| `yolox-m` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0544 | 0.6546 | 0.0473 | 0.0510 | 0.0525 | 0.0500 | 0.0585 | 90 | 0.0216 |
| `yolox-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.0573 | 0.6734 | 0.0473 | 0.0511 | 0.0528 | 0.0500 | 0.0588 | 90 | 0.0272 |
| `yolox-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0544 | 0.6457 | 0.0316 | 0.0348 | 0.0355 | 0.0341 | 0.0348 | 72 | 0.0221 |
| `yolox-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.0573 | 0.6688 | 0.0316 | 0.0348 | 0.0356 | 0.0341 | 0.0349 | 72 | 0.0240 |
| `yolox-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/60 | 0.8565 | 0.8999 | 0.7488 | 0.3404 | 0.6321 | 0.1843 | 0.2912 | 425 | 0.7269 |
| `yolox-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/60 | 0.8748 | **0.9092** | 0.7488 | **0.3542** | 0.6844 | **0.1843** | **0.3047** | 425 | 0.8209 |
| `yolox-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.8565 | 0.8999 | 0.7488 | 0.3209 | 0.6344 | 0.1631 | 0.2695 | 391 | 0.7361 |
| `yolox-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8748 | **0.9092** | 0.7488 | 0.3274 | 0.6607 | 0.1631 | 0.2760 | 391 | 0.7827 |

### Clip `132877` (Test — `4096x1084`, `5958` frames)
| Model | Strategy | Tracker | Scope | low/op/buf | AP50 | P | R | HOTA | DetA | AssA | IDF1 | IDsw | MOTA |
|---|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `rf-detr-n` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.2689 | 0.5514 | 0.2894 | 0.0913 | 0.1860 | 0.0465 | 0.0722 | 1263 | -0.5078 |
| `rf-detr-n` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.3666 | 0.7847 | 0.2893 | 0.1081 | 0.2624 | 0.0464 | 0.0932 | 1263 | 0.0061 |
| `rf-detr-n` | `full_frame` | `botsort` | `all_frame` | 0.15/0.35/30 | 0.2689 | 0.5514 | 0.2894 | 0.0832 | 0.1773 | 0.0406 | 0.0683 | 896 | -0.1330 |
| `rf-detr-n` | `full_frame` | `botsort` | `in_pitch` | 0.15/0.35/30 | 0.3666 | 0.7847 | 0.2893 | 0.0943 | 0.2287 | 0.0406 | 0.0831 | 896 | 0.1822 |
| `rf-detr-n` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.7247 | 0.7421 | 0.6988 | 0.3362 | 0.5643 | 0.2005 | 0.2909 | 373 | 0.5636 |
| `rf-detr-n` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | 0.9307 | **0.9456** | 0.6988 | 0.3788 | 0.7170 | 0.2005 | 0.3344 | 373 | 0.8600 |
| `rf-detr-n` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7247 | 0.7421 | 0.6988 | 0.3164 | 0.5530 | 0.1815 | 0.2567 | 330 | 0.5474 |
| `rf-detr-n` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.9307 | **0.9456** | 0.6988 | 0.3541 | 0.6931 | 0.1815 | 0.2933 | 330 | 0.8222 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.3/30 | 0.4549 | 0.5457 | 0.5536 | 0.1419 | 0.2490 | 0.0836 | 0.1130 | 1579 | -0.4266 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.3/30 | 0.6184 | 0.8202 | 0.5536 | 0.1778 | 0.3940 | 0.0836 | 0.1550 | 1579 | 0.3093 |
| `rf-detr-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.35/30 | 0.4549 | 0.6213 | 0.4779 | 0.1746 | 0.2724 | 0.1164 | 0.1476 | 908 | 0.0142 |
| `rf-detr-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.35/30 | 0.6184 | 0.8718 | 0.4779 | 0.2024 | 0.3679 | 0.1164 | 0.1818 | 908 | 0.4064 |
| `rf-detr-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.7822 | 0.7483 | 0.8247 | 0.3959 | 0.5917 | 0.2652 | 0.3333 | 284 | 0.5434 |
| `rf-detr-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.9441 | 0.9418 | 0.8247 | 0.4491 | 0.7610 | 0.2654 | 0.3854 | 284 | 0.8698 |
| `rf-detr-s` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7822 | 0.7483 | 0.8247 | 0.4039 | 0.5949 | 0.2745 | 0.3413 | 248 | 0.5613 |
| `rf-detr-s` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.9441 | 0.9418 | 0.8247 | **0.4534** | 0.7498 | **0.2745** | **0.3903** | 248 | 0.8510 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.5197 | 0.6567 | 0.5128 | 0.1885 | 0.3110 | 0.1158 | 0.1841 | 748 | -0.0426 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.7057 | 0.9060 | 0.5128 | 0.2275 | 0.4548 | 0.1158 | 0.2361 | 748 | 0.4984 |
| `rf-detr-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.5197 | 0.6013 | 0.6013 | 0.1564 | 0.2958 | 0.0854 | 0.1340 | 797 | 0.0276 |
| `rf-detr-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.7057 | 0.8719 | 0.6013 | 0.1870 | 0.4246 | 0.0854 | 0.1710 | 797 | 0.5116 |
| `rf-detr-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.7574 | 0.7296 | 0.8403 | 0.3853 | 0.6020 | 0.2467 | 0.3130 | 302 | 0.5557 |
| `rf-detr-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | **0.9502** | 0.9446 | 0.8403 | 0.4396 | **0.7835** | 0.2469 | 0.3640 | 302 | **0.8904** |
| `rf-detr-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7574 | 0.7296 | 0.8403 | 0.3872 | 0.6007 | 0.2499 | 0.3171 | 253 | 0.5597 |
| `rf-detr-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | **0.9502** | 0.9446 | 0.8403 | 0.4375 | 0.7673 | 0.2499 | 0.3652 | 253 | 0.8654 |
| `yolox-s` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0246 | 0.2255 | 0.0493 | 0.0476 | 0.0492 | 0.0468 | 0.0338 | 84 | -0.2088 |
| `yolox-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.0762 | 0.6862 | 0.0492 | 0.0527 | 0.0605 | 0.0468 | 0.0409 | 84 | 0.0272 |
| `yolox-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0246 | 0.2451 | 0.0319 | 0.0282 | 0.0321 | 0.0254 | 0.0206 | 71 | -0.1057 |
| `yolox-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.0762 | 0.7552 | 0.0319 | 0.0299 | 0.0362 | 0.0253 | 0.0232 | 71 | 0.0273 |
| `yolox-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.7960 | 0.8033 | 0.8335 | 0.3763 | 0.5809 | 0.2441 | 0.3361 | 293 | 0.5583 |
| `yolox-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.9345 | 0.9447 | 0.8335 | 0.4170 | 0.7136 | 0.2442 | 0.3789 | 293 | 0.8249 |
| `yolox-s` | `tiled` | `botsort` | `all_frame` | 0.15/0.6/30 | 0.7960 | 0.7186 | 0.9387 | 0.3435 | 0.5639 | 0.2096 | 0.2750 | 342 | 0.5110 |
| `yolox-s` | `tiled` | `botsort` | `in_pitch` | 0.15/0.6/30 | 0.9345 | 0.9006 | **0.9387** | 0.3846 | 0.7072 | 0.2096 | 0.3141 | 342 | 0.8118 |
| `yolox-m` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0241 | 0.1828 | 0.0457 | 0.0474 | 0.0432 | 0.0525 | 0.0329 | 64 | -0.2493 |
| `yolox-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.1000 | 0.8744 | 0.0457 | 0.0541 | 0.0562 | 0.0525 | 0.0421 | 64 | 0.0561 |
| `yolox-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0241 | 0.2118 | 0.0280 | 0.0298 | 0.0281 | 0.0319 | 0.0190 | 47 | -0.1553 |
| `yolox-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.1000 | 0.9223 | 0.0280 | 0.0326 | 0.0335 | 0.0319 | 0.0225 | 47 | 0.0388 |
| `yolox-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/60 | 0.7960 | 0.7722 | 0.8382 | 0.3896 | 0.6000 | 0.2532 | 0.3404 | 226 | 0.5609 |
| `yolox-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/60 | 0.9372 | 0.9451 | 0.8382 | 0.4376 | 0.7573 | 0.2532 | 0.3895 | 226 | 0.8551 |
| `yolox-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7960 | 0.7722 | 0.8382 | 0.4008 | 0.6043 | 0.2663 | 0.3347 | 232 | 0.5820 |
| `yolox-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.9372 | 0.9451 | 0.8382 | 0.4465 | 0.7502 | 0.2663 | 0.3793 | 232 | 0.8459 |

### Clip `117093` (Tuning Reference — `4096x1080`, `5976` frames)
| Model | Strategy | Tracker | Scope | low/op/buf | AP50 | P | R | HOTA | DetA | AssA | IDF1 | IDsw | MOTA |
|---|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `rf-detr-n` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.2366 | 0.5418 | 0.2884 | 0.0938 | 0.2027 | 0.0452 | 0.0811 | 1370 | -0.3346 |
| `rf-detr-n` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.2938 | 0.6568 | 0.2884 | 0.0997 | 0.2298 | 0.0451 | 0.0890 | 1370 | -0.1528 |
| `rf-detr-n` | `full_frame` | `botsort` | `all_frame` | 0.15/0.35/30 | 0.2366 | 0.5418 | 0.2884 | 0.0831 | 0.1887 | 0.0376 | 0.0803 | 1013 | -0.0187 |
| `rf-detr-n` | `full_frame` | `botsort` | `in_pitch` | 0.15/0.35/30 | 0.2938 | 0.6568 | 0.2884 | 0.0873 | 0.2083 | 0.0376 | 0.0867 | 1013 | 0.0997 |
| `rf-detr-n` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.7476 | 0.8072 | 0.6029 | 0.2982 | 0.5947 | 0.1498 | 0.2655 | 689 | 0.6591 |
| `rf-detr-n` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | 0.8671 | 0.9233 | 0.6029 | 0.3180 | 0.6763 | 0.1498 | 0.2862 | 689 | 0.8110 |
| `rf-detr-n` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7476 | 0.8072 | 0.6029 | 0.2685 | 0.5610 | 0.1288 | 0.2232 | 506 | 0.6027 |
| `rf-detr-n` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8671 | 0.9233 | 0.6029 | 0.2839 | 0.6277 | 0.1288 | 0.2389 | 506 | 0.7323 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.3/30 | 0.4142 | 0.5929 | 0.5242 | 0.1313 | 0.2813 | 0.0629 | 0.1212 | 1848 | -0.1722 |
| `rf-detr-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.3/30 | 0.5016 | 0.7504 | 0.5242 | 0.1446 | 0.3421 | 0.0629 | 0.1386 | 1848 | 0.1178 |
| `rf-detr-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.35/30 | 0.4142 | 0.6447 | 0.4791 | 0.1350 | 0.2858 | 0.0655 | 0.1337 | 966 | 0.0943 |
| `rf-detr-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.35/30 | 0.5016 | 0.7990 | 0.4791 | 0.1475 | 0.3421 | 0.0655 | 0.1514 | 966 | 0.3209 |
| `rf-detr-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.7648 | 0.8145 | 0.7307 | 0.3158 | 0.5580 | 0.1789 | 0.2642 | 513 | 0.4974 |
| `rf-detr-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.8799 | 0.9267 | 0.7307 | 0.3533 | 0.6986 | 0.1789 | 0.3020 | 513 | 0.7938 |
| `rf-detr-s` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7648 | 0.8145 | 0.7307 | 0.3345 | 0.6054 | 0.1852 | 0.3012 | 400 | 0.6197 |
| `rf-detr-s` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8799 | 0.9267 | 0.7307 | 0.3598 | 0.7009 | 0.1852 | 0.3282 | 400 | 0.7937 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `all_frame` | 0.15/0.35/30 | 0.4738 | 0.7048 | 0.5113 | 0.1729 | 0.3314 | 0.0923 | 0.1792 | 1249 | 0.0960 |
| `rf-detr-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.15/0.35/30 | 0.5642 | 0.8269 | 0.5113 | 0.1862 | 0.3854 | 0.0923 | 0.1981 | 1249 | 0.3007 |
| `rf-detr-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.4738 | 0.6706 | 0.5657 | 0.1518 | 0.3150 | 0.0748 | 0.1468 | 1102 | 0.1674 |
| `rf-detr-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.5642 | 0.7848 | 0.5657 | 0.1641 | 0.3688 | 0.0748 | 0.1635 | 1102 | 0.3674 |
| `rf-detr-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/30 | 0.7758 | 0.8102 | 0.7651 | 0.3154 | 0.6192 | 0.1608 | 0.2461 | 486 | 0.6193 |
| `rf-detr-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/30 | **0.8883** | 0.9319 | 0.7651 | 0.3468 | **0.7490** | 0.1608 | 0.2746 | 486 | **0.8526** |
| `rf-detr-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7758 | 0.8102 | 0.7651 | 0.3512 | 0.6366 | 0.1941 | 0.3039 | 392 | 0.6589 |
| `rf-detr-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | **0.8883** | 0.9319 | 0.7651 | 0.3776 | 0.7359 | 0.1941 | 0.3304 | 392 | 0.8286 |
| `yolox-s` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0193 | 0.2051 | 0.0443 | 0.0405 | 0.0452 | 0.0367 | 0.0377 | 107 | -0.1816 |
| `yolox-s` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.0575 | 0.6510 | 0.0442 | 0.0443 | 0.0542 | 0.0367 | 0.0446 | 107 | 0.0235 |
| `yolox-s` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0193 | 0.2236 | 0.0274 | 0.0259 | 0.0276 | 0.0247 | 0.0255 | 64 | -0.0800 |
| `yolox-s` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.0575 | 0.6662 | 0.0274 | 0.0271 | 0.0303 | 0.0247 | 0.0279 | 64 | 0.0199 |
| `yolox-s` | `tiled` | `bytetrack` | `all_frame` | 0.25/0.75/30 | 0.7668 | 0.8287 | 0.7195 | 0.3196 | 0.5752 | 0.1778 | 0.2769 | 621 | 0.5852 |
| `yolox-s` | `tiled` | `bytetrack` | `in_pitch` | 0.25/0.75/30 | 0.8657 | 0.9301 | 0.7195 | 0.3505 | 0.6920 | 0.1778 | 0.3088 | 621 | 0.8131 |
| `yolox-s` | `tiled` | `botsort` | `all_frame` | 0.15/0.6/30 | 0.7668 | 0.7549 | 0.8712 | 0.2830 | 0.5151 | 0.1559 | 0.2346 | 640 | 0.4169 |
| `yolox-s` | `tiled` | `botsort` | `in_pitch` | 0.15/0.6/30 | 0.8657 | 0.8933 | **0.8711** | 0.3160 | 0.6425 | 0.1559 | 0.2685 | 640 | 0.7192 |
| `yolox-m` | `full_frame` | `bytetrack` | `all_frame` | 0.1/0.2/30 | 0.0349 | 0.3707 | 0.0407 | 0.0406 | 0.0449 | 0.0369 | 0.0400 | 81 | -0.0530 |
| `yolox-m` | `full_frame` | `bytetrack` | `in_pitch` | 0.1/0.2/30 | 0.0747 | 0.7476 | 0.0407 | 0.0425 | 0.0491 | 0.0369 | 0.0435 | 81 | 0.0422 |
| `yolox-m` | `full_frame` | `botsort` | `all_frame` | 0.1/0.3/30 | 0.0349 | 0.3391 | 0.0243 | 0.0252 | 0.0262 | 0.0245 | 0.0238 | 58 | -0.0219 |
| `yolox-m` | `full_frame` | `botsort` | `in_pitch` | 0.1/0.3/30 | 0.0747 | 0.7210 | 0.0242 | 0.0258 | 0.0273 | 0.0245 | 0.0248 | 58 | 0.0235 |
| `yolox-m` | `tiled` | `bytetrack` | `all_frame` | 0.35/0.75/60 | 0.7848 | 0.8398 | 0.7558 | 0.3520 | 0.6046 | 0.2052 | 0.3229 | 447 | 0.6105 |
| `yolox-m` | `tiled` | `bytetrack` | `in_pitch` | 0.35/0.75/60 | 0.8775 | **0.9338** | 0.7558 | **0.3797** | 0.7037 | **0.2052** | **0.3530** | 447 | 0.7975 |
| `yolox-m` | `tiled` | `botsort` | `all_frame` | 0.25/0.75/30 | 0.7848 | 0.8398 | 0.7558 | 0.3178 | 0.6216 | 0.1631 | 0.2527 | 439 | 0.6508 |
| `yolox-m` | `tiled` | `botsort` | `in_pitch` | 0.25/0.75/30 | 0.8775 | **0.9338** | 0.7558 | 0.3370 | 0.6989 | 0.1631 | 0.2706 | 439 | 0.7872 |

---

## 5. Speed Benchmarks (First 300 Frames of `132877.mp4`)

Measured on an idle system with subprocess isolation (`--in-process`) per `(model, strategy)` so DirectML/CUDA arena memory never fragments across sessions, separating sequential `decode`, 5-frame-warmed `infer`, and `track` (`ByteTrack` / `BoT-SORT` using `tuned_config_117093.json`):

| Backend | Model | Strategy | Decode (ms/f) | Infer (ms/f) | Infer FPS | Track BT/BS (ms/f) | Total BT FPS | Total BS FPS | Status |
|---|---|---|---:|---:|---:|---:|---:|---:|---|
| `cuda` (RTX 4050) | `rf-detr-n` | `full_frame` | 11.47 | 42.03 | 23.79 | 1.68 / 2.11 | 18.12 | 17.98 | OK |
| `cuda` (RTX 4050) | `rf-detr-n` | `tiled` | 10.73 | 211.36 | 4.73 | 3.25 / 4.24 | 4.44 | 4.42 | OK |
| `cuda` (RTX 4050) | `rf-detr-s` | `full_frame` | 11.16 | 100.55 | 9.94 | 8.93 / 6.90 | 8.29 | 8.43 | OK |
| `cuda` (RTX 4050) | `rf-detr-s` | `tiled` | 16.21 | 253.71 | 3.94 | 2.32 / 3.40 | 3.67 | 3.66 | OK |
| `cuda` (RTX 4050) | `rf-detr-m` | `full_frame` | 10.61 | 60.14 | 16.63 | 2.15 / 3.96 | 13.72 | 13.39 | OK |
| `cuda` (RTX 4050) | `rf-detr-m` | `tiled` | 10.59 | 375.35 | 2.66 | 3.34 / 4.44 | 2.57 | 2.56 | OK |
| `cuda` (RTX 4050) | `yolox-s` | `full_frame` | 35.82 | 29.15 | 34.30 | 1.02 / 0.95 | 15.15 | 15.17 | OK |
| `cuda` (RTX 4050) | `yolox-s` | `tiled` | 10.98 | 248.42 | 4.03 | 12.43 / 12.80 | 3.68 | 3.67 | OK |
| `cuda` (RTX 4050) | `yolox-m` | `full_frame` | 23.01 | 75.43 | 13.26 | 2.80 / 2.49 | 9.88 | 9.91 | OK |
| `cuda` (RTX 4050) | `yolox-m` | `tiled` | 17.17 | 313.77 | 3.19 | 3.58 / 5.47 | 2.99 | 2.97 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-n` | `full_frame` | 13.46 | 32.13 | 31.13 | 1.53 / 1.68 | 21.22 | 21.16 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-n` | `tiled` | 10.49 | 137.44 | 7.28 | 1.22 / 1.88 | 6.70 | 6.67 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-s` | `full_frame` | 9.22 | 39.50 | 25.32 | 2.17 / 2.12 | 19.65 | 19.67 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-s` | `tiled` | 9.35 | 234.56 | 4.26 | 1.27 / 2.09 | 4.08 | 4.07 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-m` | `full_frame` | 9.17 | 50.16 | 19.94 | 2.02 / 3.43 | 16.30 | 15.93 | OK |
| `dml_dev1` (RTX 4050) | `rf-detr-m` | `tiled` | 10.52 | 363.91 | 2.75 | 2.46 / 3.41 | 2.65 | 2.65 | OK |
| `dml_dev1` (RTX 4050) | `yolox-s` | `full_frame` | 10.32 | **13.52** | **73.97** | 0.85 / 0.85 | **40.51** | **40.51** | OK |
| `dml_dev1` (RTX 4050) | `yolox-s` | `tiled` | 9.41 | **102.36** | **9.77** | 2.01 / 3.30 | **8.79** | **8.69** | OK |
| `dml_dev1` (RTX 4050) | `yolox-m` | `full_frame` | 9.57 | 21.27 | 47.02 | 0.73 / 0.66 | 31.67 | 31.74 | OK |
| `dml_dev1` (RTX 4050) | `yolox-m` | `tiled` | 9.69 | 169.87 | 5.89 | 1.92 / 2.88 | 5.51 | 5.48 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-n` | `full_frame` | 9.51 | 99.44 | 10.06 | 1.84 / 2.44 | 9.03 | 8.98 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-n` | `tiled` | 10.64 | 632.95 | 1.58 | 1.45 / 2.42 | 1.55 | 1.55 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-s` | `full_frame` | 9.18 | 147.85 | 6.76 | 2.17 / 2.23 | 6.28 | 6.28 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-s` | `tiled` | 8.81 | 1187.05 | 0.84 | 1.38 / 2.24 | 0.84 | 0.83 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-m` | `full_frame` | 10.14 | 254.74 | 3.93 | 1.63 / 3.02 | 3.75 | 3.73 | OK |
| `dml_dev0` (Radeon 680M) | `rf-detr-m` | `tiled` | 10.01 | 2382.69 | 0.42 | 15.35 / 20.12 | 0.42 | 0.41 | OK |
| `dml_dev0` (Radeon 680M) | `yolox-s` | `full_frame` | 11.88 | 48.60 | 20.58 | 1.04 / 0.80 | 16.25 | 16.32 | OK |
| `dml_dev0` (Radeon 680M) | `yolox-s` | `tiled` | 9.43 | 647.15 | 1.55 | 5.77 / 11.34 | 1.51 | 1.50 | OK |
| `dml_dev0` (Radeon 680M) | `yolox-m` | `full_frame` | 21.15 | 130.59 | 7.66 | 2.27 / 1.83 | 6.49 | 6.51 | OK |
| `dml_dev0` (Radeon 680M) | `yolox-m` | `tiled` | 18.46 | 780.20 | 1.28 | 2.06 / 3.29 | 1.25 | 1.25 | OK |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-n` | `full_frame` | 20.15 | 249.81 | 4.00 | 2.34 / 3.65 | 3.67 | 3.65 | OK |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-n` | `tiled` | 11.46 | 1749.31 | 0.57 | 3.71 / 5.41 | 0.57 | 0.57 | OK |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-s` | `full_frame` | 10.58 | 717.90 | 1.39 | 9.18 / 8.39 | 1.36 | 1.36 | OK |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-s` | `tiled` | 12.11 | 2807.71 | 0.36 | 4.52 / 6.65 | 0.35 | 0.35 | OK (run by Claude 2026-12-02) |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-m` | `full_frame` | 24.06 | 548.91 | 1.82 | 2.34 / 5.09 | 1.74 | 1.73 | OK |
| `cpu` (`CPUExecutionProvider`) | `rf-detr-m` | `tiled` | 15.34 | 3945.50 | 0.25 | 2.11 / 3.31 | 0.25 | 0.25 | OK (run by Claude 2026-12-02) |
| `cpu` (`CPUExecutionProvider`) | `yolox-s` | `full_frame` | 10.16 | 129.90 | 7.70 | 1.01 / 1.10 | 7.09 | 7.08 | OK |
| `cpu` (`CPUExecutionProvider`) | `yolox-s` | `tiled` | 12.91 | 1289.72 | 0.78 | 2.33 / 3.66 | 0.77 | 0.77 | OK |
| `cpu` (`CPUExecutionProvider`) | `yolox-m` | `full_frame` | 10.23 | 481.75 | 2.08 | 2.57 / 1.92 | 2.02 | 2.02 | OK |
| `cpu` (`CPUExecutionProvider`) | `yolox-m` | `tiled` | 11.74 | 2507.68 | 0.40 | 2.40 / 3.20 | 0.40 | 0.40 | OK (run by Claude 2026-12-02) |

### Key Speed Takeaways
1. **DirectML (`dml_dev1`) beats static batch-1 `CUDAExecutionProvider` across all 5 models on RTX 4050:** `dml_dev1` sets `allow_spinning=0` and runs all RF-DETR/YOLOX ops cleanly in D3D12 without CUDA↔CPU `Memcpy` node sync penalties seen in `onnxruntime-gpu` (`yolox-s` tiled: `8.79 FPS` vs `3.68 FPS`; `rf-detr-n` tiled: `6.70 FPS` vs `4.44 FPS`). (In offline batched mode with `dynamic_batch`, CUDA still cached `rf-detr-n tiled` at ~8–11 FPS and `yolox-s tiled` at ~7.9 FPS.)
2. **All 5 models (including `rf-detr-n/s/m`) run cleanly on both DirectML adapters** (`device_id=1` RTX 4050 and `device_id=0` Radeon 680M) when each ONNX session is isolated cleanly; multi-session accumulation inside one Python process previously caused DirectML crash/CUDA WDDM thrashing.
3. **AMD Radeon 680M iGPU (`dml_dev0`) provides 2–4x speedup over CPU** (`yolox-s full_frame`: `16.25 FPS` vs `7.09 FPS`; `yolox-s tiled`: `1.51 FPS` vs `0.77 FPS`).

---

## 6. Error Analysis (Inspected Visualizations Outside Git)

Worst-frame visualizations (`err_<clip>_<model>_<strategy>_f<frame>.png`, TP green, FP red, FN yellow, pitch mask cyan) saved under `C:\SPTRACKBALL\data\reports\T03\` reveal 4 consistent failure modes:
1. **Panoramic downscaling (`err_118578_rf-detr-m_full_frame_f545.png`):** Shrinking `4096x1080` directly to `576x576` collapses far-touchline players to `< 10 px` width, causing severe missed detections (`AP50=0.507`, YOLOX `AP50=0.048–0.100`). `1x8` tiling eliminates almost all scale loss (`AP50` jumps `+38 pp` for `rf-detr-m` and `+80 pp` for YOLOX).
2. **Unannotated referees inside the pitch (`err_132877_rf-detr-s_tiled_f20.png`, `err_132877_yolox-m_tiled_f20.png`, `err_118578_rf-detr-m_tiled_f353.png`):** COCO `person` detectors detect black-clad center/assistant referees at `0.86–0.87` confidence (`FP`), creating a ~4.3% false-positive ceiling (`1 / 23` people on pitch) even inside the pitch mask.
3. **Far-touchline small players & penalty-area occlusion (`err_118578_rf-detr-m_tiled_f353.png`, `err_132877_rf-detr-s_tiled_f20.png`):** Missed boxes (`FN`) concentrate on far-touchline runners (`~20 px` tall) and tightly clustered corner/penalty-box players whose confidence dips below `0.75` or who get suppressed by NMS during occlusion.
4. **Off-pitch team benches / spectators (`132877` bottom-right bench):** Pitch masking raises `rf-detr-m tiled` `AP50` from `0.7574` -> `0.9502` (`+19.3 pp`), Precision from `0.7296` -> `0.9446` (`+21.5 pp`), and `MOTA` from `0.5557` -> `0.8904`.
5. **Tracking ID switches & low `AssA` (`0.13–0.27` vs `DetA=0.64–0.78`):** Panoramic wide-angle motion has near-zero pixel displacement between slow players and small bounding boxes (~`17x46 px`), causing Kalman/IoU-only trackers (`enable_cmc=False`, no ReID) to swap or fragment IDs during crossing/clustering (`IDsw=226–554` over 6000 frames).

---

## 7. Recommendations & Plan to Reach Player Recall ≥ 0.90

### Recommended Configurations
- **Machine with GPU (`RTX 4050` / DirectML `device_id=1`, typical coaching laptop):**
  - **Best accuracy-speed trade-off (post-match offline analysis):** **`yolox-m` (`tiled 1x8`, `ByteTrack` or `BoT-SORT`)** — `5.51 total FPS` on DirectML `dev=1` (~`18 min` per 4-min `6000f` clip, even faster with batched dynamic ONNX), achieving the highest test `HOTA` on `118578` (`0.3542`) and strong `132877` `HOTA` (`0.4465` BoT-SORT) & `AP50` (`0.8748` / `0.9372`).
  - **Highest detection precision/recall baseline:** **`rf-detr-m` (`tiled 1x8`)** (`AP50=0.8875` / `0.9502`, `DetA=0.6938` / `0.7835`, `2.65 total FPS` DirectML `dev=1`) or **`rf-detr-s` (`tiled 1x8`)** (`4.08 total FPS` DirectML `dev=1`, `HOTA=0.4534` on `132877`, `AP50=0.8788` / `0.9441`).
  - **Fastest tiled baseline:** **`yolox-s` (`tiled 1x8` + `ByteTrack`)** at `8.79 total FPS` DirectML `dev=1` (~`11 min` per 4-min clip, `AP50=0.8611` / `0.9345`). **Do NOT use `full_frame`** for analytics (`YOLOX R < 0.05`, `RF-DETR R <= 0.60`).
- **CPU-only / iGPU machine (`AMD Radeon 680M` / `Ryzen 7 7735HS`):**
  - **If AMD 680M iGPU is available via DirectML (`device_id=0`):** use **`yolox-s` (`tiled 1x8` + `ByteTrack`)** (`1.51 total FPS`, ~`66 min` per 4-min clip in background queue).
  - **Strict CPU-only fallback:** **`yolox-s` (`tiled 1x8` + `ByteTrack`)** (`0.77 total FPS`, ~`130 min` per 4-min clip in background queue; avoids real-time use and reserves CPU for overnight batch processing).

### Concrete Training & Pipeline Plan to Reach Player Recall ≥ 0.90 (Not Run in T03)
Zero-shot `rf-detr-m` tiled already reaches `R = 0.925–0.939` at `thr=0.50–0.55` on `117093`, but drops to `0.766–0.840` at `thr=0.75` and loses points to referees + occluded clusters. To achieve **Player Recall ≥ 0.90** reliably on both night (`118578`) and day (`132877`) clips **without triggering referee FPs**:
1. **Fine-tune `yolox-m` and `rf-detr-s` strictly on SoccerTrack v2 training clips** (`117092`, `117093`, `118575`, `118576`, `118577`, `128058`, plus unused train clips — never `118578`/`132877`) using `1x8` pitch-strip crops (`~608x780`) so training and inference share exact native pixel scale (`17x46 px` players).
2. **Single-class `player` adaptation + hard-negative supervision:** Train with only `player` boxes positive inside the pitch mask, explicitly treating center/assistant referees and off-pitch bench staff as background negatives (eliminating the ~4.3% referee FP ceiling so the tracker can run safely at `op_threshold = 0.45–0.55`, where recall exceeds `0.92`).
3. **Crowd & night augmentation:** Add mild mosaic/copy-paste player overlap, motion blur, and night floodlight gamma jitter to recover far-touchline and penalty-box players.
4. **Upgrade association (`AssA`):** Add pitch-plane Kalman filtering (homography projection from pixel foot point to 2D pitch meters) + lightweight jersey-color/appearance ReID embeddings (`BoT-SORT` with tuned `match_thresh` and track-merge postprocessing).
5. **Estimated Compute:**
   - Sampling 1 frame every 5 frames (~`1,200` frames/clip × `6` clips = `7,200` frames -> `~57,600` `1x8` tiles): fine-tuning `yolox-m` (`640x640`, FP16 AMP, batch 8, 25–30 epochs) takes **~4–6 hours on RTX 4050 6 GB** (or **~45–75 min on a single 24 GB cloud L4/A100**); `rf-detr-s` (`512x512`, gradient accumulation to effective batch 16, 15–20 epochs) takes **~6–8 hours on RTX 4050 6 GB** (or **~1.5–2 hours on L4/A100**).

---

## 8. Reproduction Commands & Credit

### Environment & Verification
```powershell
Set-Location C:\SPTRACKBALL_WT\t03
powershell -NoProfile -File cv\scripts\setup.ps1 -Profile runtime
powershell -NoProfile -File cv\scripts\setup.ps1 -Profile cuda
cv\.venv\Scripts\python -m pytest cv\tests -v
cv\.venv-cuda\Scripts\python -m pytest cv\tests -v
cv\.venv\Scripts\python cv\scripts\license_report.py
cv\.venv-cuda\Scripts\python cv\scripts\license_report.py
```

### Benchmark Pipeline (Caching -> Tuning on `117093` -> Evaluation -> Speed)
```powershell
Set-Location C:\SPTRACKBALL_WT\t03
# 1. Cache detections (deterministic static ONNX models verified in models/registry.json)
cv\.venv-cuda\Scripts\python cv\benchmarks\T03\cache_detections.py --clips 117093 118578 132877

# 2. Tune tracker thresholds ONLY on 117093 (never on 118578 / 132877)
cv\.venv\Scripts\python cv\benchmarks\T03\tune_tracker.py --clip 117093 --strategy tiled --thrs 0.45 0.50 0.55 0.60 0.65 --low-confs 0.15 0.25 --bufs 30 --max-frames 1500 --workers 8 --out-json cv\benchmarks\T03\tuning_117093_tiled.json
cv\.venv\Scripts\python cv\benchmarks\T03\tune_tracker.py --clip 117093 --strategy tiled --thrs 0.65 0.70 0.75 --low-confs 0.25 0.35 --bufs 30 --max-frames 1500 --workers 8 --out-json cv\benchmarks\T03\tuning_117093_tiled_high.json
cv\.venv\Scripts\python cv\benchmarks\T03\tune_tracker.py --clip 117093 --strategy tiled --thrs 0.75 0.80 0.85 --low-confs 0.35 --bufs 30 60 --max-frames 1500 --workers 8 --out-json cv\benchmarks\T03\tuning_117093_tiled_top.json
cv\.venv\Scripts\python cv\benchmarks\T03\tune_tracker.py --clip 117093 --strategy full_frame --thrs 0.20 0.25 0.30 0.35 --low-confs 0.10 0.15 --bufs 30 --max-frames 1500 --workers 8 --out-json cv\benchmarks\T03\tuning_117093_full_frame.json

# 3. Full evaluation & determinism check (outputs cv/benchmarks/T03/results.csv and worst-frame PNGs outside git)
cv\.venv\Scripts\python cv\benchmarks\T03\eval_benchmark.py --config-json cv\benchmarks\T03\tuned_config_117093.json --workers 8

# 4. Speed benchmarks on first 300 frames of 132877.mp4
cv\.venv-cuda\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend cuda --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_cuda.json
cv\.venv\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend dml_dev1 --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_dml_dev1.json
cv\.venv\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend dml_dev0 --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_dml_dev0.json
cv\.venv\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend cpu --strategies full_frame --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_cpu_ff.json
cv\.venv\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend cpu --models rf-detr-n yolox-s --strategies tiled --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_cpu_tiled.json
```

`speed_cpu.json` is the hand-merged union of the `speed_cpu_ff.json` and `speed_cpu_tiled.json` runs plus `speed_cpu_tiled_rest.json` (rf-detr-s/m and yolox-m tiled, run 2026-12-02 by Claude):
```powershell
cv\.venv\Scripts\python cv\benchmarks\T03\speed_benchmark.py --backend cpu --models rf-detr-s rf-detr-m yolox-m --strategies tiled --config-json cv\benchmarks\T03\tuned_config_117093.json --out-json cv\benchmarks\T03\speed_cpu_tiled_rest.json
```

**TrackEval warning:** every run prints `Error importing BURST due to missing underlying dependency: No module named 'tabulate'`. BURST is a separate dataset class that T03 does not use. The `MotChallenge2DBox` metrics (HOTA, CLEAR, Identity) load and run without it, so the warning has no effect on any number in this report.

**Reproducibility / Seed Note:** Inference uses deterministic static ONNX graphs (`nms_xyxy` sorted via `mergesort`); `track_from_detections` sorts detections deterministically via `np.lexsort` before Kalman/Hungarian tracking (`ByteTrackTracker` / `BoTSORTTracker` with `enable_cmc=False`); no stochastic sampling or random seeds affect evaluation.

### Dataset Attribution
This benchmark uses **SoccerTrack v2** (`https://huggingface.co/datasets/atomscott/soccertrack-v2`), licensed under **CC BY 4.0** (code MIT), created by **Scott et al.** — credit attributed here and recorded in `docs/licenses.md`.
