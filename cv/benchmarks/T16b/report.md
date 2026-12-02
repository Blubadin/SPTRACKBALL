# T16b report: ball data and ball-detection baseline

**Date:** 2026-12-02 · **Branch:** `task/t16b-ball-data` · **Written by:** Claude (main session), from the implementing agent's final report, because the agent's Write tool refused report files.

## 1. GSR file
- **File:** `%SPTB_DATA_DIR%\soccertrack-v2\gsr\117093\117093_1st.json`, 2,712,752,520 bytes, SHA-256 `ceb740ea03b445e27d45f49e7001795f03dbd95eaebde85304e42fd9d0581b19`.
- **Licence:** CC BY 4.0. Credit SoccerTrack v2, Scott et al. The dataset card asks users to cite the paper, which is in submission.
- **Reader:** `ijson` is not installed, so `sptb_cv.ball.gsr` is our own streaming reader. A full pass takes about 41 s.
- **Top-level keys:**
  - `info`
  - `images`: 67,625 entries, which is the whole first half at 25 fps
  - `annotations`: 1,555,334 entries
  - `categories`
- **Ball:** category `ball` (id 4) is declared but has **0 annotations**, so ball coverage is **0 %**. There is no ball-visibility flag. `referee`, `camera` and `other` are also empty.
- **What is present:**
  - **`player`** (1,352,459) and **`goalkeeper`** (135,250):
    - `bbox_image` is in pixels on the 4096×1080 frame.
    - `bbox_pitch` is in metres with the pitch centre as origin.
    - The boxes are not tight. Height is a constant 43 px and width varies from 27 to 64 px, so compare centres, not IoU.
  - **`pitch`** (67,625, one per frame): 26 pitch lines per frame as normalised points. T16 calibration can use these.
- **Frame base:** image files `000001.jpg`…`067625.jpg` are 1-based, so video frame (0-based) = file number − 1.
- **Overlap with T03:** the T03 tuning clip 117093 is the start of this half, frames 0–5975.
- **Elsewhere in the dataset (not downloaded):**
  - `ball/117093_1st_ball.npz` (~128 kB) and `bas/` (ball action events) exist.
  - The card describes the ball track as a reconstruction: anchored at events and linearly interpolated between them.
  - That makes it unsuitable as 10 px ground truth. It can only seed candidate positions at event frames.

## 2. Alignment of GSR frames with the half video
- **Visual overlays:** at frames 100, 3000, 12000, 30000, 48000 and 66000 the GSR boxes sit on the players. The PNGs are in `%SPTB_DATA_DIR%\reports\T16b\` (not in git).
- **Motion-slope estimate:** detector-minus-GSR x was regressed against GSR velocity at 18 anchors of 40 frames each. The offset k ranges from −3.8 to +4.8 frames (mean −0.7, median −1.1).
- **Conclusion:** the "file number − 1" mapping holds on average to about 1 frame, but the offset is not constant and its cause is unknown. Any use of GSR persons as ground truth (T16, T24) needs a **±5 frame tolerance**. Labels made directly on video frames are not affected.
- **Seeking:** seek-to-frame 3000 gives the same picture as sequential decode.

## 3. Baseline: COCO "sports ball" on the first half
- **Setup:**
  - 200 frames stratified over the half, fixed seed 7, DirectML device 1 (RTX 4050), score floor 0.05.
  - Tiled = T03 1×8 tiles of 608×779.
  - RF-DETR uses COCO class 37 and YOLOX uses class 32.
- **recall@10 px, recall@20 px and false detections per frame: NOT RUN.** No ball labels exist, and positions must not be guessed.
- **fps in this run is contended:** a T13 job was using the same GPU at the same time. Use the uncontended T03 column as the speed reference.

| Model | Input | fps (contended) | fps (T03, uncontended) | detections/frame at score ≥ 0.05 / 0.1 / 0.2 / 0.3 / 0.5 |
|---|---|---:|---:|---|
| rf-detr-n | full | 6.24 | 31.1 | 11.5 / 3.5 / 1.1 / 0.36 / 0.01 |
| rf-detr-n | tiled | 1.29 | 7.3 | 94.7 / 26.5 / 12.1 / 8.1 / 5.4 |
| rf-detr-s | full | 6.63 | 25.3 | 23.2 / 9.5 / 2.7 / 1.6 / 0.20 |
| rf-detr-s | tiled | 0.94 | 4.3 | 90.1 / 29.1 / 14.7 / 9.5 / 5.9 |
| rf-detr-m | full | 3.59 | 19.9 | 26.1 / 11.6 / 3.9 / 2.3 / 0.32 |
| rf-detr-m | tiled | 0.91 | 2.8 | 82.5 / 30.6 / 13.9 / 8.8 / 5.5 |
| yolox-s | full | 9.09 | 74.0 | 0.01 / 0 / 0 / 0 / 0 |
| yolox-s | tiled | 3.47 | 9.8 | 7.5 / 6.0 / 5.1 / 4.5 / 3.5 |
| yolox-m | full | 19.57 | 47.0 | 0 / 0 / 0 / 0 / 0 |
| yolox-m | tiled | 2.61 | 5.9 | 7.8 / 5.8 / 4.5 / 4.0 / 3.4 |

**Reading the table:**
- There is one match ball per frame, so 4–9 tiled detections at score 0.3 are mostly false positives. This is unconfirmed without labels.
- On the full frame a 9 px ball shrinks to about 1 px. YOLOX full-frame finds nothing at any threshold.

**Re-running once labels exist:**
```
python cv/benchmarks/T16b/run_baseline.py --video <half.mp4> --labels <csv> --backend dml_dev1 --out <dir>
```

## 4. Labelling tool
- **File:** `cv/tools/label_ball.py`. It uses tkinter + cv2, because the venv has `opencv-python-headless`, which has no `imshow`.
- **Output:** `%SPTB_DATA_DIR%\labels\ball\<clip>.csv` with columns `frame,x,y,visible`. A frame that is not in the CSV is UNKNOWN.
- **Sampling:** `--sample 1000 --seed 7` builds a fixed sample list.
- **Testing:** `--selftest` passes. No human has used the tool yet.

## 5. Recommendations for T17 (estimates, nothing trained)
- **Tile size:**
  - Use square crops at native scale: 512 for RF-DETR-S, 576 for M, 640 for YOLOX. Then a 9 px ball stays about 9 px.
  - The current 1×8 tiles squeeze the ball to roughly 4–8 px.
- **Cost:**
  - Native-scale tiling needs 16–20 tiles per frame, about 0.5 s per frame for RF-DETR-S.
  - So use an ROI: sweep the whole pitch about once a second, otherwise check 1–3 tiles around the Kalman-predicted position.
- **Labels needed:**
  - Test set: ≥ 300 frames with a visible ball.
  - Training: about 2,000–3,000 frames with a visible ball, from ≥ 3 matches.
  - Labelling time: 5–10 s per frame, so about 1.5–3 h per 1,000 frames (untested).
- **Fine-tune time on the RTX 4050:** 3,000 crops × 30 epochs ≈ 2.5–4 h for RF-DETR-N and 5–8 h for RF-DETR-S (±2×).
- **Threshold:** do not go below score ≈ 0.3 without a tracker or gating.

## 6. Acceptance (capsule T16b)
| # | Result |
|---|---|
| 1 GSR structure + licence + ball answer | Done: no ball annotations |
| 2 ≥ 300 frames of ball data | **Not met**: 0 labels; needs Blue's decision |
| 3 Baseline table | **Partial**: fps and detections/frame for all 10 configurations; recall and false detections NOT RUN |
| 4 Reader and recall tests | Done: 59 tests pass in both venvs |

## 7. Decisions needed from Blue
1. **How to get ball data for T17:**
   - (a) label about 1,000 frames with the tool, and/or
   - (b) allow downloading the small `ball/117093_1st_ball.npz` + `bas/` files to seed candidates.
2. **Spare balls lying on the grass:** confirm the rule "label only the match ball in play".
