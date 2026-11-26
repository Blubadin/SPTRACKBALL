# Low-cost football tracking from free/open parts: licence and feasibility brief (as of 2026-11-27)

**Method.** I read GitHub READMEs and LICENSE files via WebFetch and used web search for the rest. The fetch tool did not expose last-commit dates, so "activity" below is the latest dated news item in the README, or NOT STATED. Anything marked UNVERIFIED is from general knowledge or a secondary source. This is not legal advice.

**Headline.** For an app that is free now but might be sold later, a fully permissive stack exists for detection, tracking and the minimap. The only weak areas are:
- Pitch-calibration code and jersey-number code (copyleft or non-commercial).
- Most good football datasets (non-commercial or NDA).
- Ball detection, which is still the hardest part.

## 1. Detection (players, referee, goalkeeper, ball)

| Model | Repo | Code licence | Weights licence | Maturity | Verdict |
|---|---|---|---|---|---|
| RF-DETR (N/S/M/L) | [roboflow/rf-detr](https://github.com/roboflow/rf-detr) | Apache-2.0 (LICENSE file checked) | Apache-2.0 for Detection N/S/M/L, Segmentation and Keypoint (preview). **Atto/Femto/Pico/XL/2XL and NAS models are PML 1.0** (`rfdetr[plus]`); commercial self-hosting needs an Enterprise add-on | PyPI 1.12.1, 12 Nov 2026; active | **Best default.** Use only the Apache sizes. ONNX is an install extra; I could not confirm the ONNX Runtime path in the docs (UNVERIFIED) |
| RT-DETR / v2 / v4 | [lyuwenyu/RT-DETR](https://github.com/lyuwenyu/RT-DETR), [RT-DETRs/RT-DETRv4](https://github.com/RT-DETRs/RT-DETRv4) | Apache-2.0 | NOT STATED (Google Drive checkpoints). v4 distils from DINOv3 teacher weights, licence not given | v4 accepted at ECCV 2026 (README news item) | Good. v4 has `export_onnx.py`, ONNX Runtime inference script, TensorRT via trtexec |
| D-FINE | [Peterande/D-FINE](https://github.com/Peterande/D-FINE) | Apache-2.0 | NOT STATED. Objects365-trained checkpoints may carry Objects365 terms; do not assume commercial clearance | Last dated news 2024-11 | ONNX, ONNX Runtime and TensorRT scripts. Use COCO-only checkpoints |
| DEIM | [Intellindust-AI-Lab/DEIM](https://github.com/Intellindust-AI-Lab/DEIM) | Apache-2.0 | NOT STATED | 2025-09 | ONNX export works |
| **DEIMv2** | [Intellindust-AI-Lab/DEIMv2](https://github.com/Intellindust-AI-Lab/DEIMv2) | **Non-commercial "DEIMv2 License"** (LICENSE.md read: commercial use not permitted, SaaS/APIs excluded) | Same licence, covers weights | Dated 2026-10-22; COCO AP 23.8 to 57.8 (Atto to X) | **Do not use** if sale is possible |
| YOLOX | [Megvii-BaseDetection/YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) | Apache-2.0 | Apache-2.0 for the repo; weights NOT STATED separately | Mature, slow-moving | Safe and old. ONNX and ONNX Runtime demo included |
| Ultralytics YOLOv8 / YOLO11 / YOLO26 | [ultralytics/ultralytics](https://github.com/ultralytics/ultralytics) | **AGPL-3.0** or paid Enterprise licence | AGPL-3.0 as distributed; Ultralytics' own models are AGPL-3.0 per the Roboflow page | YOLO26 (NMS-free, ONNX export); YOLO27 listed "coming soon" | Best tooling, **licence problem** (see below) |
| YOLOv10 | [THU-MIG/yolov10](https://github.com/THU-MIG/yolov10) | AGPL-3.0 | NOT STATED | Last dated item 2024-06 | Avoid (AGPL) |
| YOLOv9 | [WongKinYiu/yolov9](https://github.com/WongKinYiu/yolov9) | GPL-3.0 | NOT STATED | n/a | Avoid (copyleft) |
| YOLOv12 | [sunsmarterjie/yolov12](https://github.com/sunsmarterjie/yolov12) | AGPL-3.0 | NOT STATED | 2025-07 | Avoid (AGPL) |

**AGPL-3.0 implication (interpretation, UNVERIFIED legally).**
- If you ship an app that includes or links Ultralytics code, the whole combined work must be offered under AGPL-3.0 with source. Network use also triggers the obligation.
- Closed-source or paid distribution needs the Ultralytics Enterprise licence.
- Fine-tuned weights are widely treated as covered too.
- Roboflow's own football example uses YOLOv8 and is therefore tainted, even though it sits in an MIT repo.

**Export.**
- RF-DETR, RT-DETRv4, D-FINE, DEIM and YOLOX all ship ONNX export. Everything except RF-DETR also has TensorRT guidance and an ONNX Runtime inference script.
- All of these are ordinary ONNX, so DirectML (any GPU), CUDA and TensorRT execution providers apply. I did not test DirectML operator coverage (UNVERIFIED). Transformer detectors usually run fine but should be benchmarked on DirectML.

## 2. Small and fast ball detection

| Item | Code licence | Weights/data licence | Notes and verdict |
|---|---|---|---|
| [WASB-SBDT](https://github.com/nttcom/WASB-SBDT) (the `yt-koike` URL returned 404) | MIT | NOT STATED (MODEL_ZOO.md); dataset licence NOT STATED | Multi-sport. Includes WASB, TrackNetV2, MonoTrack, DeepBall, BallSeg evaluation. README news dated 2023-11. **Best open ball baseline, but football weights and licences must be checked** |
| [TrackNetV3](https://github.com/qaz812345/TrackNetV3) | MIT (README says code and checkpoints are MIT, commercial allowed) | Checkpoints are tennis/badminton-trained | Needs fine-tuning on football. Chalmers thesis found it weak for slow or occluded balls (search snippet) |
| [FootAndBall](https://github.com/jac99/FootAndBall) | MIT | Weights trained on ISSIA-CNR and SoccerPlayerDetection; their dataset terms are UNVERIFIED | Old (2019/2020) but football-specific. Cheap fallback |
| [SAHI](https://github.com/obss/sahi) | MIT (LICENSE read) | n/a | Tiling for small objects, supports RF-DETR/RT-DETR/YOLOX/MMDet. Costs several times the compute |
| Roboflow Universe ball datasets | n/a | Per-dataset; the football-players family I saw is mostly CC BY 4.0 (search snippets); the canonical Roboflow page returned 403 | Check each page; fine-tune a detector with a high-resolution tile or crop. NOT STATED for roboflow/sports weights |
| Interpolation / Kalman | Standard OpenCV/filterpy | n/a | Smooth the ball track, fill gaps up to about 10 frames, reject jumps using physical speed limits |

A 2026 arXiv paper ([2602.18504](https://arxiv.org/abs/2602.18504)) says ball detection remains the primary weakness even with YOLO plus ByteTrack. Expect this regardless of model.

## 3. Multi-object tracking and re-ID

| Tracker | Licence | Verdict |
|---|---|---|
| [roboflow/trackers](https://github.com/roboflow/trackers) | Apache-2.0 | **Recommended wrapper.** SORT, ByteTrack, OC-SORT, C-BIoU, BoT-SORT, McByte. Re-ID only for BoT-SORT via the `reid` extra |
| [roboflow/supervision](https://github.com/roboflow/supervision) | MIT | Detections, annotators, zones, ByteTrack, perspective transform |
| [ByteTrack](https://github.com/ifzhang/ByteTrack) | MIT | Simple, strong baseline |
| [OC-SORT](https://github.com/noahcao/OC_SORT) | MIT | Good for non-linear motion, news item dated 2026-03 |
| [BoT-SORT](https://github.com/NirAharon/BoT-SORT) | MIT | Camera-motion compensation helps pans and drones |
| [Deep OC-SORT](https://github.com/GerardMaggiolino/Deep-OC-SORT) | MIT | OK |
| [Hybrid-SORT](https://github.com/ymzis69/HybridSORT) | MIT | OK |
| [StrongSORT](https://github.com/dyhBUPT/StrongSORT) | **GPL-3.0** | Avoid |
| [BoxMOT](https://github.com/mikel-brostrom/boxmot) | **AGPL-3.0** | Avoid as a dependency, though it benchmarks many trackers on SportsMOT |
| [SAMURAI](https://github.com/yangchris11/samurai) / [SAM2](https://github.com/facebookresearch/sam2) | Apache-2.0; SAM 2 checkpoints Apache-2.0 | Too heavy for a modest GPU. Use only for interactive "click to track" helpers |

**What the SoccerNet winners use.**
- 2024 GSR winner: YOLOv5m detector, DeepSORT-style tracker in pitch coordinates, ResNet50 and OSNet re-ID. GS-HOTA 63.81, up to 80 FPS with TensorRT FP16 on an RTX 3080Ti laptop ([arXiv 2504.06357](https://arxiv.org/html/2504.06357v1)). No code or licence statement was found.
- 2025 GSR winner: YOLOX, Deep-EIoU with OSNet re-ID, GS-HOTA 63.90 (baseline 29.01), per the [2025 results paper](https://arxiv.org/html/2508.19182).
- SoccerTrack 2025 winner: Deep-EIoU plus global tracklet association, HOTA 0.60 ([arXiv 2602.00484](https://arxiv.org/abs/2602.00484)). Code is reportedly at ron941/GTATrack-STC2025 (UNVERIFIED, licence unknown).

## 4. Team assignment and jersey colour

- **Roboflow approach.** [roboflow/sports](https://github.com/roboflow/sports) is MIT code. It uses SigLIP crop embeddings, UMAP and KMeans (k=2). Its README does not say how goalkeepers and referees are handled; they come out of detection as separate classes. SigLIP `google/siglip-base-patch16-224` is Apache-2.0 ([HF](https://huggingface.co/google/siglip-base-patch16-224)). UMAP and scikit-learn are BSD (from general knowledge, UNVERIFIED this session).
- **Cheaper alternative.** Crop the torso region, filter out grass, then run KMeans in LAB or HSV. This needs no neural net and runs on CPU.
- **Goalkeepers and referees.** Treat them as separate detector classes, or as outlier clusters. The 2024 winner clusters into five groups: two teams, two goalkeepers, and referees.
- **Recommendation.** Colour clustering by default, SigLIP optional for hard kits. Include a manual "pick team colours" UI for schools, since matches often have similar kits.

## 5. Jersey number recognition

| Item | Licence | Verdict |
|---|---|---|
| [mkoshkina/jersey-number-pipeline](https://github.com/mkoshkina/jersey-number-pipeline) (ResNet34 legibility classifier, ViTPose-guided crops, PARSeq) | **CC BY-NC 3.0, non-commercial.** Weights on Google Drive, licence NOT STATED | Research reference only |
| [SoccerNet/sn-jersey](https://github.com/SoccerNet/sn-jersey) | NOT STATED | Data and challenge only. 2023 leaderboard best was 92.85% (ZZPM, per search result) on short tracklets, not on whole matches |
| PARSeq (library) | UNVERIFIED (believed Apache-2.0) | Check before use |

Real jersey OCR from broadcast or drone footage is unreliable. Treat it as an optional feature with a manual roster-assignment UI (click a track, type a number).

## 6. Pitch calibration and homography

| Item | Code licence | Weights licence | Verdict |
|---|---|---|---|
| [Roboflow pitch keypoint model](https://github.com/roboflow/sports) | MIT repo; model weights NOT STATED, dataset licence per Universe page (UNVERIFIED) | NOT STATED | Fine-tune your own keypoint detector instead (RF-DETR Keypoint preview is Apache-2.0) |
| [PnLCalib](https://github.com/mguti97/PnLCalib) | **GPL-2.0-or-later** | CC BY 4.0, but base models were trained on SoccerNet-Calibration "under a research agreement that has since expired" | Strong accuracy; GPL blocks closed distribution. Updated 2026-03 |
| [No Bells Just Whistles](https://github.com/mguti97/No-Bells-Just-Whistles) | **GPL-2.0** (LICENSE read) | NOT STATED | Same GPL concern |
| [TVCalib](https://github.com/MM4SPA/tvcalib) | MIT | NOT STATED | Permissive code. Needs a trained model and SoccerNet-Calibration data (NDA/research terms) |
| [sn-calibration](https://github.com/SoccerNet/sn-calibration) | NOT STATED (no LICENSE file visible) | NOT STATED | Challenge baseline and evaluation only |
| Manual 4-point (or more) click calibration with OpenCV `findHomography` | Apache-2.0 | n/a | **Must be the primary fallback and probably the default** |

**By camera type.**
- **Fixed camera.** Calibrate once, from one click session. This is reliable and very cheap.
- **Panning or broadcast camera.** The homography changes per frame. Either run automatic keypoint detection per frame (needs a trained model, with temporal smoothing) or track the pan with feature-based camera motion compensation from a manual initial calibration. The 2024 winner needed a 15-frame smoothing delay.
- **Drone.** Top-down footage is nearly a similarity or affine transform, with 2 to 4 clicks. Oblique drones need a full homography. Drift or zoom needs per-segment recalibration or optical-flow tracking of pitch lines. I did not find open-source drone-specific calibration code (UNVERIFIED).

## 7. Multi-camera

- **(a) Panorama stitching (Veo/Pixellot style).** Works only with a fixed rig where the cameras share optical centre and overlap. OpenCV's stitching module is Apache-2.0 (general knowledge, UNVERIFIED). Build the stitch once from a calibration frame, then cache the warp maps. Parallax between separate tripods causes ghosting on players near the seam.
- **(b) Homography per camera, fuse in pitch coordinates.** Calibrate each camera to the pitch plane, detect and track per camera, project foot points to pitch metres, and associate across cameras in the overlap zone by distance, team colour and, if available, jersey number. This is the more robust design for tripod cameras or two halves of a pitch. Treat the ball as above-plane (a height error appears with the homography).
- **(c) Time sync.** Audio cross-correlation (whistle or crowd), a clap or flash, or timecode. These are standard techniques and I did not verify tools for them. Expect sub-frame accuracy to fail with rolling shutter or variable phone frame rates, so re-encode both to constant frame rate before sync.
- **Open-source projects.** I found no complete, verified open-source multi-camera football tracker. Leads:
  - [Football-PitchVision](https://github.com/DesusLove/Football-PitchVision): README claims multi-camera homography, tiny adoption, licence UNVERIFIED.
  - A graph-based multi-camera soccer tracker paper ([arXiv 2211.02125](https://arxiv.org/pdf/2211.02125)), no code link found.
  - [SoccerTrack v2](https://github.com/AtomScott/SoccerTrack-v2): multi-view (panoramic) dataset and baselines, MIT code.
- **Verdict.** Build (b) yourself, and offer (a) only for a fixed twin-camera rig.

## 8. Drone specifics

- [SoccerTrack v1](https://github.com/AtomScott/SoccerTrack) (SportsLabKit): code **GPL-3.0**, dataset licence NOT STATED (Kaggle). A search result says the drone data was not released at publication (UNVERIFIED; confirm on Kaggle).
- [SoccerTrack v2](https://github.com/AtomScott/SoccerTrack-v2): **panoramic 4K, not drone.** Ten full matches. Dataset **CC BY 4.0**, code MIT. Annotations cover GSR, BAS (12 action classes) and MOT. Hugging Face mirror: [atomscott/soccertrack-v2](https://huggingface.co/datasets/atomscott/soccertrack-v2). One search source said the public release had been "coming soon" in Aug 2025, so check the links are live.
- Stabilisation. Use OpenCV feature-based (ORB/LK) stabilisation, or calibrate against pitch lines each segment (UNVERIFIED as a library recommendation).
- Drone-specific tracking: players are about 15 to 40 px tall at typical altitude, so use a high-resolution input or tiling, and train on top-down data.

## 9. Game State Reconstruction

- [SoccerNet/sn-gamestate](https://github.com/SoccerNet/sn-gamestate): **GPL-3.0.** It runs on [TrackLab](https://github.com/TrackingLaboratory/tracklab) (**MIT**; supports YOLO, YOLOX, RTMDet, RT-DETR; DeepSORT, StrongSORT, OC-SORT; BPBReID).
- The sn-gamestate default detector is YOLO11 (AGPL). Other components: PRTReid/BPBReID, TVCalib (PnLCalib and NBJW selectable), MMOCR for jersey numbers.
- Outputs: a minimap MP4, a `.pklz` tracker state (detections, boxes, embeddings, jersey numbers, track IDs) and the GS-HOTA score. Last README item 2026-05-01.
- GS-HOTA scores the 2D position within 5 m and requires role, team and jersey number to all match, so even winners at about 64 are not a "tracking accuracy" number.
- Data: SN-GSR-2024/2025 are listed as public on Hugging Face; the licence is NOT STATED.
- **Verdict.** Use as a reference only. You cannot ship GPL code with a possibly closed app, and the default pipeline pulls AGPL.

## 10. Event / action spotting

| Item | Licence | Result and verdict |
|---|---|---|
| [T-DEED](https://github.com/arturxe2/T-DEED) | **GPL-3.0** (plus a separate E2E-Spot licence file) | Winner base of SoccerNet 2024 BAS. Weights licence NOT STATED. 2025 Team-BAS winner scored Team-mAP@1 60.03 (baseline 51.72) |
| [E2E-Spot](https://github.com/jhong93/spot) | BSD-3-Clause | Code only; models in a separate repo, licence NOT STATED. A fine, permissive base |
| [sn-spotting](https://github.com/SoccerNet/sn-spotting) | NOT STATED | Baselines. Videos need NDA |

**Realistic accuracy.** Spotting a pass or shot within 1 frame is about 60 mAP at best on broadcast video that has the SoccerNet camera style. It will be materially worse on drone or fixed wide shots. A practical approach is heuristic events from tracks and the ball (possession changes, ball-speed spikes, goal-mouth entry) with a human confirming each event in the UI.

## 11. Datasets for fine-tuning

| Dataset | Licence / terms | Note |
|---|---|---|
| [SoccerNet](https://www.soccer-net.org/data) | Mixed. Some public, video-gated sets need NDA via Hugging Face; the NDA text itself says nothing public about commercial use (NOT STATED). The `SoccerNet` pip package is MIT | Read the NDA before any use beyond research |
| [SportsMOT](https://github.com/MCG-NJU/SportsMOT) | **CC BY-NC 4.0**, no redistribution without permission | Non-commercial only. 240 clips (football, basketball, volleyball) |
| SoccerTrack v2 | CC BY 4.0 (data), MIT (code) | **Best permissive fit** if downloadable |
| SoccerTrack v1 | NOT STATED | See section 8 |
| Roboflow Universe football sets | Per dataset; many CC BY 4.0, canonical pages blocked (403) | Check each. Attribution needed for CC BY |
| [Metrica sample-data](https://github.com/metrica-sports/sample-data) | No formal licence; "be responsible", acknowledge source | Anonymised, 105x68 m, good for demo and testing |
| [SkillCorner opendata](https://github.com/SkillCorner/opendata) | Repo MIT; data licence NOT STATED, credit requested | Broadcast tracking |
| [StatsBomb open-data](https://github.com/statsbomb/open-data) | Attribution required; commercial use NOT STATED (LICENSE.pdf not read) | Event data only |

Because many Thai football scenes (grass, kits, camera heights) differ from European broadcast data, plan to label your own 300 to 1,000 frames per camera type. That avoids most dataset-licence issues.

## 12. Analytics libraries

| Library | Licence | Maturity |
|---|---|---|
| [kloppy](https://github.com/PySport/kloppy) | BSD-3-Clause | Active; many tracking and event providers |
| [socceraction](https://github.com/ML-KULeuven/socceraction) | MIT | SPADL, VAEP, xT; README says **not actively developed** |
| [mplsoccer](https://github.com/andrewRowlinson/mplsoccer) | MIT | Pitch plots |
| [floodlight](https://github.com/floodlight-sports/floodlight) | MIT | Tracking and event data analysis |
| [databallpy](https://github.com/Alek050/databallpy) | MIT | Smaller project |

All five are safe. Dates were not visible in the fetched pages.

## 13. Reference pipeline (safest licences)

| Stage | Choice | Licence |
|---|---|---|
| Decode and UI | WPF front end, local Python worker or ONNX Runtime | MIT / Apache |
| Detector | RF-DETR N/S/M (Apache sizes only), fine-tuned on own labelled frames; YOLOX or RT-DETRv4 (check weights) as alternates | Apache-2.0 |
| Small ball | Detector on high-res crop or SAHI tiles; optional WASB/TrackNetV3 fine-tuned on own data | MIT |
| Ball post-processing | Kalman plus gap interpolation | permissive |
| Tracking | `roboflow/trackers` ByteTrack or BoT-SORT; OC-SORT for erratic motion | Apache-2.0 |
| Team | LAB/HSV KMeans, manual override; SigLIP optional | Apache-2.0 / BSD |
| Calibration | Manual clicks with OpenCV homography; own keypoint model for auto mode (do not ship PnLCalib/NBJW) | Apache-2.0 |
| Multi-camera | Per-camera homography, fuse in pitch metres; stitching only for fixed rigs | n/a |
| Events | Rule-based from tracks, human-confirmed; E2E-Spot optional | BSD-3 |
| Export | kloppy, mplsoccer, own CSV | BSD / MIT |
| Inference runtime | ONNX Runtime with DirectML, CUDA or TensorRT execution providers | MIT (general knowledge) |

**Realistic accuracy and speed (all UNVERIFIED estimates except where cited).**
- Players: usually good in clean fixed wide shots; accuracy drops for tiny players (high drone, far side of pitch). Fine-tuning is needed.
- Ball: weakest link. Expect many missed frames in wide shots.
- Identity: switches in crowded clusters. Published best GS-HOTA is about 64 with the full identity requirement.
- Speed: the 2024 winner hit up to 80 FPS only with TensorRT FP16 on an RTX 3080Ti laptop. A small RF-DETR on a modest GPU or DirectML is plausibly near real time. CPU-only should be treated as offline batch processing, at several times slower than real time.

## Top 5 risks

1. **Copyleft and non-commercial contamination.** Ultralytics and YOLOv9/10/12 (AGPL/GPL), StrongSORT and BoxMOT (GPL/AGPL), sn-gamestate (GPL-3.0), PnLCalib/NBJW (GPL-2), DEIMv2 (non-commercial), the jersey pipeline (CC BY-NC). Keep a licence inventory per package and per weight file.
2. **Weights and dataset terms are unclear or restricted.** Many repos say NOT STATED for weights; SoccerNet is NDA; SportsMOT is non-commercial; PnLCalib's base models were trained under an expired SoccerNet research agreement.
3. **Ball tracking quality.** Small, fast, often occluded; a user-visible weak spot on wide or drone footage.
4. **Camera diversity.** Panning phones, shaky drones and unsynchronised dual cameras break calibration and fusion; budget for manual calibration UI and clear per-camera guidance.
5. **Hardware variance.** Modest or no GPU means batch-only processing; DirectML operator coverage for transformer detectors is untested here.

**Corrections to assumptions.** The `yt-koike/WASB-SBDT` URL does not exist; the repo is `nttcom/WASB-SBDT`. SoccerTrack v2 is panoramic, not drone. RF-DETR is Apache-2.0 only for some sizes.
