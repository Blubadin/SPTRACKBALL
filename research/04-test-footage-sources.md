# 04 - Test / training footage sources (football, fixed wide camera first)

Researched 2026-11-27 from public web pages only. Nothing downloaded. Not legal advice; re-read the licence text on the day you download and keep a dated screenshot. "Verified" = I read the page/metadata; "search-only" = seen only in a search snippet, re-check.

Verdict key: OK-C = OK to train, commercial use allowed (with attribution); OK-NC = train, non-commercial only; TEST = test/internal evaluation only; NOT OK; UNCLEAR = no licence stated (all rights reserved by default).

## 1. Summary table

| Source | Footage | Video licence | Annotation licence | Verdict |
|---|---|---|---|---|
| SoccerTrack v2 | Fixed panoramic, 10 matches | CC BY 4.0 | CC BY 4.0 | **OK-C** (best find) |
| TeamTrack (soccer part) | Fisheye + drone, 30 min each | Kaggle says MIT; site silent | same | UNCLEAR-to-OK (see 3) |
| SoccerTrack v1 | Fisheye 8K + drone 4K | Kaggle says LGPL-3.0; GitHub README silent | same | UNCLEAR (see 3) |
| Alfheim (Simula/Tromso) | Fixed 2-camera array, 2013 | NOT STATED | NOT STATED | UNCLEAR, treat TEST-only |
| SportsMOT | 720p/25fps clips, 240 | Underlying clips from MultiSports (broadcast) | CC BY-NC 4.0 | OK-NC at most |
| SoccerNet (video, GSR, tracking) | Broadcast 720p/224p | NDA, research/education only | per-repo | NOT OK commercial |
| DFL Bundesliga Data Shootout (Kaggle) | Tactical-cam clips | NOT VERIFIED | n/a | UNCLEAR, assume NOT OK |
| ISSIA-CNR | 6 cams, 2 min, 1080p/25 | NOT STATED | NOT STATED | UNCLEAR |
| IDSSE/Sportec, Metrica, SkillCorner | tracking/event data only, no video | n/a | CC BY 4.0 / none / MIT | Not footage |
| Roboflow Universe | images, mostly broadcast | per dataset | per dataset | UNCLEAR per set |
| Wikimedia Commons | short clips only | CC BY / CC BY-SA | n/a | OK for tests |
| Pexels / Pixabay / Videvo | stock clips | free-use licence | n/a | NOT OK for ML at scale |
| Veo / Trace public pages | match recordings | none granted | n/a | NOT OK |

## 2. Primary target: fixed wide camera

### 2.1 SoccerTrack v2 (top pick)
- URL: https://huggingface.co/datasets/atomscott/soccertrack-v2 ; project https://atomscott.github.io/SoccerTrack-v2/ ; paper https://arxiv.org/abs/2508.01802 ; code https://github.com/AtomScott/SoccerTrack-v2
- Footage: 10 full university-level amateur matches (about 932 min), fixed stitched panoramic BePro systems (Cerberus x2 matches, 3-camera x8), about 4K wide (3840 or 4096 px wide, 1080-1906 px tall), **25 fps**, one MP4 per half (20 files), about 145 GB total. Japan (University of Tsukuba).
- **Downloadable now: yes.** HF API (checked 2026-11-27) shows `gated: auto`, licence `cc-by-4.0`, last modified 2026-09-24, `videos/<match>/<match>_panorama_{1st,2nd}_half.mp4` present for all 10 matches. You must log in and click-accept the dataset terms (instant, automatic). Mirrors: Google Drive; script `scripts/download.sh --match <id>` in the GitHub repo.
- Annotations: game-state (pitch coords, jersey numbers, roles, teams), 12-class ball action events, ball track, calibration keypoints/homography. Bounding boxes (MOT) exist only for a curated subset: one 4-min clip per match (59,842 frames, about 1.3M boxes) in `mot/` - useful for detector training, but small. Full-match GSR coordinates can be projected back to pseudo-boxes.
- Licence text: HF card + project page: dataset CC BY 4.0 (video and annotations), code MIT; "permits academic and commercial use with attribution". Paper (arXiv HTML, ethics section): informed written consent, University of Tsukuba ethics approval, consent covers public release; players pseudonymised, but "may remain identifiable to those who know the teams".
- **Verdict: OK-C** for video and annotations. Keep attribution; keep a screenshot of the accepted HF terms. Caveat: panorama is stitched (some warping), not a raw single sideline camera.

### 2.2 Alfheim "Soccer video and player position dataset" (Pettersen et al., MMSys 2014)
- URL: https://datasets.simula.no/alfheim/ (TLS cert fails from my fetcher; older mirror http://home.ifi.uio.no/paalh/dataset/alfheim/). Qualinet entry: https://qualinet.github.io/databases/video/soccer_video_and_player_position_dataset
- Footage: Alfheim Stadium (Tromso IL, Norway), 2013 matches; two camera arrays mounted mid-pitch, each usable alone or stitched to a panorama; ZXY sensor positions at 20 Hz; over 100 GB. Resolution/fps/length not stated on pages I could read. Professional, grass, floodlit.
- Annotations: sensor positions (not image boxes). No bounding boxes.
- Licence: **NOT STATED** in what I could read. Search-snippet of the Simula page (unverified): data may be used for "general object and people tracking" but re-identifying players or building player/club performance profiles is not allowed. Citation of the MMSys 2014 paper requested.
- **Verdict: UNCLEAR** (no licence). Use only for internal tests, and only after emailing Simula/authors for written terms.

### 2.3 DFL Bundesliga Data Shootout (Kaggle, 2022)
- URL: https://www.kaggle.com/competitions/dfl-bundesliga-data-shootout (rules/data tabs are JS pages my fetcher could not render).
- Footage (from memory, unverified): short tactical-camera clips of Bundesliga matches. Licence/rules NOT VERIFIED. Kaggle competition data is usually competition-use plus non-commercial research. **UNCLEAR, assume NOT OK** until you read Rules section on data use yourself.

### 2.4 ISSIA-CNR Soccer dataset
- Search-only: 6 synchronised 1080p/25 fps cameras, about 2 min, Italian stadium, ground-truth positions (D'Orazio et al., AVSS 2009). I could not find the official download page or any licence. **UNCLEAR**. Tiny anyway; low priority.

### 2.5 SoccerNet
- https://www.soccer-net.org/data ; GSR: https://huggingface.co/datasets/SoccerNet/SN-GSR-2025
- Broadcast video (500+50 games, 720p/224p, 25 fps), main-camera tracking clips, GSR = 200 x 30 s clips. Wrong camera type (broadcast, panning).
- Terms: gated by NDA via Hugging Face account; page text I read says protected video is gated; derivative dataset cards (search-only) say research/education only, no redistribution, no commercial use. The SN-GSR-2025 HF tag says GPL-3.0 but the source video is NDA-protected, so do not rely on the tag.
- **Verdict: NOT OK for commercial; OK-NC research only.** Skip.

## 3. Secondary: drone / fisheye / multi-camera

### 3.1 SoccerTrack v1 and TeamTrack (same group)
- SoccerTrack: Kaggle https://www.kaggle.com/datasets/atomscott/soccertrack (6.8 GB; Kaggle metadata, verified via API: licence **LGPL-3.0**); GitHub https://github.com/AtomScott/SoccerTrack (code GPL-3.0; README states no dataset licence); paper https://openaccess.thecvf.com/content/CVPR2022W/CVSports/html/Scott_SoccerTrack_A_Dataset_and_Tracking_Algorithm_for_Soccer_With_Fish-Eye_CVPRW_2022_paper.html
- Footage: 8K fisheye (side, high, near-static) + 4K top-view drone, Japanese university players, about 82.8k frames, bounding boxes + GNSS.
- TeamTrack: https://atomscott.github.io/TeamTrack ; Kaggle https://www.kaggle.com/datasets/atomscott/teamtrack (17.7 GB, Kaggle licence **MIT**, verified via API). Soccer = 30 min 8K fisheye (Z CAM E2-F8) + 30 min 4K drone (DJI Mavic 3), 2.48M boxes; also basketball/handball. Project page only licenses the website (CC BY-SA 4.0), says nothing on the data.
- Problem: LGPL/MIT are software licences, odd for video/labels, and the project pages are silent; the Kaggle label is the uploader's choice. No consent/ethics text found for v1/TeamTrack.
- **Verdict: UNCLEAR, leaning OK-train** (the uploader/author set permissive labels). For commercial, email the author (Atom Scott, listed on the paper) for a written statement. Fine for tests now.

### 3.2 SportsMOT
- https://github.com/MCG-NJU/SportsMOT ; https://huggingface.co/datasets/MCG-NJU/SportsMOT (36.5 GB)
- 240 clips (about 20 s each, 720p, 25 fps, no shot changes) of basketball/volleyball/football, MOT17 format; football = aerial/elevated views; source videos taken from MultiSports (NCAA, Premier League, Olympics broadcast).
- Licence: CC BY-NC 4.0 (GitHub and HF metadata), plus GitHub terms "You agree not to distribute the SportsMOT dataset without prior written permission". Underlying broadcast copyright not cleared by the authors.
- **Verdict: OK-NC (research) only; NOT OK commercial.**

### 3.3 Data-only releases (no video)
- IDSSE/Sportec/DFL (7 Bundesliga matches, 25 fps tracking + events): https://huggingface.co/datasets/pysport/idsse-data , Figshare DOI 10.6084/m9.figshare.28196177, paper https://doi.org/10.1038/s41597-025-04505-y. CC BY 4.0, **no video**. Useful only to sanity-check pitch-coordinate/speed outputs.
- Metrica: https://github.com/metrica-sports/sample-data - 3 anonymised matches, **no video**, no formal licence (asks "be responsible", acknowledge source).
- SkillCorner: https://github.com/SkillCorner/opendata - 10 A-League matches, 10 fps broadcast-derived tracking + events, MIT repo, **no video**.

## 4. Open-licence video platforms

### 4.1 Wikimedia Commons
- Method: Commons search with `filetype:video football` (API: https://commons.wikimedia.org/w/api.php?action=query&list=search&srsearch=filetype:video+football&srnamespace=6&format=json). Result: only short clips, **no full matches found**.
- Concrete (licence read via API): 
  - https://commons.wikimedia.org/wiki/File:Amateurfu%C3%9Fball_Torschuss_von_oben.webm - CC BY-SA 4.0, 3840x2160, 32 s, amateur match filmed from above.
  - https://commons.wikimedia.org/wiki/File:KKW_Football_league_2025-08-05_at_2nd_floor.webm - **Thai** (Khon Kaen Wittayayon School), CC BY-SA 4.0, 1920x1080, 3 min 42 s, filmed from "2nd floor" (elevated; camera stability unchecked).
- CC BY-SA caveat: attribution + share-alike; whether a trained model is an "adaptation" is legally unsettled. Fine for tests; for commercial training prefer CC BY only.
- Verdict: **TEST / OK-NC-safe**; commercial training UNCLEAR (SA).

### 4.2 YouTube Creative Commons
- YouTube lets uploaders choose "Creative Commons - Attribution" (CC BY): https://support.google.com/youtube/answer/2797468 . Search method: YouTube search > Filters > Features > Creative Commons, queries like `full match tactical cam`, `veo full game`, `U15 full match`, `ฟุตบอล นัดเต็ม`, `บอลมหาวิทยาลัย`, `ฟุตบอลโรงเรียน`; also sort by Upload date and Duration > 20 min.
- I found **no verified CC full-match video** (web search surfaces none; a commercial guide says CC football footage essentially exists only as occasional fan/amateur uploads). I will not invent examples.
- Caveats: (a) YouTube's CC-BY flag is set by the uploader, who may not own the rights (club/league/broadcaster footage, music); check the uploader owns the footage. (b) CC BY grants copyright permission, but YouTube's own Terms restrict downloading outside its features; treat bulk download as a risk. (c) Players/children are identifiable (see PDPA, Thai part). **Verdict: UNCLEAR per video; case by case.**

### 4.3 Pexels / Pixabay / Videvo
- Pexels licence https://www.pexels.com/license/ and Pixabay https://pixabay.com/service/license-summary/ are silent on AI, but both Terms of Service section 8 prohibit data mining/scraping/bulk copying "including without limitation for machine learning purposes" without explicit permission (https://www.pexels.com/terms-of-service/ ; https://pixabay.com/service/terms/). Pexels help also forbids API collection to train ML. Videvo now redirects to Freepik licensing (not read).
- Clips are short, cinematic, mostly not fixed wide. **Verdict: NOT OK for training; a few hand-picked clips for demos are tolerable but low value.**

### 4.4 Veo / Trace public match pages
- Footage belongs to the club/recorder; sharing a Veo/Trace link does not licence third parties. I could not retrieve a Veo or Trace terms page that grants reuse (the Veo streaming terms I saw say the publisher decides how content is shared). **NOT OK / UNCLEAR - do not download.** The only legitimate route: ask the club/coach for written permission (see Thai section).

## 5. Roboflow Universe
- Licence is chosen per project by uploader; no licence = all rights reserved (https://docs.roboflow.com/universe/find-a-dataset-on-universe). Search results list several "football-players-detection" projects with CC BY 4.0 (e.g. https://universe.roboflow.com/stphane-dossou/football-players-detection-iyzmy ; https://universe.roboflow.com/kick-data/football-players-detection-3zvbc-7ocfe-jzrw7 ; classes player/goalkeeper/referee/ball). Roboflow itself blocked my fetcher (403), so licence and image counts are search-only.
- Thai lead: NECTEC project https://universe.roboflow.com/nectec-qnukh/football-player-detection-k1a4d (licence not read).
- Big caveat: CC BY on the labels does not cure copyright in the underlying images, which are mostly broadcast screenshots. **Verdict: UNCLEAR; OK only for sets with CC BY plus self-recorded/original source.** Models trained on them: also check Ultralytics AGPL if you use YOLO.

## 6. Other
- SoccerDB https://github.com/newsdata/SoccerDB : 346 games, broadcast-derived, no licence text found. UNCLEAR/NOT OK.
- Thai sources: none found with CC licence (no Thai university/school league channel verified). Only lead: the Wikimedia Khon Kaen clip and the NECTEC Roboflow set. Realistic expectation: **none usable at scale**.

## 7. Bottom line
Only **SoccerTrack v2** is a clean, large, fixed-camera, commercial-OK source. Everything else is test-only, non-commercial, or unclear.

---

## คำแนะนำภาษาไทย

**1) ดาวน์โหลดอะไรก่อน (สัปดาห์นี้ สำหรับทดสอบ)**
- SoccerTrack v2 (Hugging Face: atomscott/soccertrack-v2) ล็อกอิน + กดยอมรับเงื่อนไข (อัตโนมัติ) แล้วโหลดเฉพาะ 2 แมตช์ทดสอบ เช่น 117092 และ 117093 (ครึ่งเวลาละไฟล์ ประมาณ 4K, 25 fps) เพื่อไม่ต้องโหลดทั้ง 145 GB พร้อมโฟลเดอร์ `mot/clips` (กล่องบอกตำแหน่งผู้เล่น 4 นาที) และ `raw/` (ค่าคาลิเบรต)
- เสริม: TeamTrack (Kaggle) ส่วนโดรน/ฟิชอาย สำหรับทดสอบมุมสูง (สถานะลิขสิทธิ์ยังไม่ชัด ใช้ทดสอบภายในเท่านั้น)
- คลิปไทยสั้นๆ จาก Wikimedia (KKW Football league) ไว้ลองกับสนามหญ้าเทียม/ชุดแข่งหลากหลาย

**2) ใช้เทรน detector**
- ใช้ SoccerTrack v2 เป็นแกนหลัก (CC BY 4.0 ใช้เชิงพาณิชย์ได้ ต้องให้เครดิต) ใช้ `mot/` เป็นกล่องที่มีอยู่แล้ว และสร้างกล่องเพิ่มจากพิกัดเกม (GSR) หรือใช้โมเดลช่วยติดป้ายแล้วแก้เอง
- อย่าเอา SoccerNet, SportsMOT (non-commercial), ภาพจาก Veo/Trace/YouTube ที่ไม่มีใบอนุญาต หรือ Pexels/Pixabay มาเทรนเชิงพาณิชย์
- SoccerTrack v1/TeamTrack/Alfheim: ใช้ทดสอบภายในก่อน ถ้าจะเทรนเชิงพาณิชย์ให้อีเมลขอหนังสือยืนยันจากเจ้าของก่อน
- สนามไทย (หญ้าเทียม ชุดหลากหลาย) ไม่มีชุดข้อมูลเปิด จึงต้องถ่ายเอง

**3) ถ่ายฟุตเทจของเราเอง (ขอความยินยอม)**
- กล้อง 1 ตัวตั้งนิ่งบนขาตั้งสูง (อย่างน้อย 5-8 เมตร ถ้าทำได้ ที่อัฒจันทร์/ดาดฟ้า) กึ่งกลางเส้นข้างสนาม มองเห็นทั้งสนามรวมเส้นสนามและประตู ไม่แพนไม่ซูม ล็อกโฟกัสและแสง
- ความละเอียด 4K (ขั้นต่ำ 1080p) 25 หรือ 30 fps แบบคงที่ (constant frame rate ไม่ใช่ variable) ปิดการกันสั่นดิจิทัล ชัตเตอร์ประมาณ 1/500 ใช้การ์ดความจุพอสำหรับเต็มแมตช์
- ถ่ายหลายเงื่อนไข: กลางวัน/ไฟสนาม, หญ้าเทียม/หญ้าจริง, ทีมชุดสีต่างกัน, ผู้รักษาประตู/ผู้ตัดสินสีต่างกัน เสริมโดรนมุมสูง/เฉียงถ้าได้รับอนุญาตให้บิน
- ความยินยอม/PDPA: ฟอร์มให้โรงเรียน/มหาวิทยาลัย/โค้ช และผู้เล่น (ผู้ปกครองลงนามถ้าอายุต่ำกว่า 18) ระบุวัตถุประสงค์ (ฝึกและทดสอบโมเดลตรวจจับ), ผู้ควบคุมข้อมูล, ระยะเวลาเก็บ, สิทธิถอนความยินยอม/ขอลบ, ว่าจะแชร์ต่อสาธารณะหรือไม่ (แยกช่องติ๊ก), และใช้เชิงพาณิชย์ได้หรือไม่ เก็บเฉพาะรหัส/เบอร์เสื้อ ไม่เก็บชื่อ ติดป้ายแจ้งที่สนาม จำกัดการเข้าถึงไฟล์ดิบ และมอบสำเนาผลวิเคราะห์ให้ทีมเป็นข้อตอบแทน (ควรให้ที่ปรึกษากฎหมายตรวจแบบฟอร์มก่อนใช้)
