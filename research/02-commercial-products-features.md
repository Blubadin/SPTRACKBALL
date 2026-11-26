# Football video analysis & scouting: product survey and feature recommendations
Research date: 2026-11-27. Method: official pages fetched via web tools (page text was summarised by a small model, so detail is limited). "UNVERIFIED" = not confirmed on an official page. Many vendors hide prices behind sales forms.

## 1. Product notes

### A. Manual code/tag + video analysis

**Hudl Sportscode** (https://www.hudl.com/products/sportscode, tiers: https://hudl.com/products/sportscode/tiers)
- Purpose: pro-level coding and analysis. Customisable code windows, timeline, matrix, scripting, Design Toolkit for custom output windows.
- Tiers: Gamebreaker, Pro Review, Pro, Elite Review, Elite.
  - Matrix and code-window scripting start at Pro Review.
  - IP capture is Pro and Elite; multi-angle IP capture is Elite plus an add-on.
  - Live streaming, shared timelines and Hudl Studio (telestration) are Elite only.
- Tagging: customisable buttons, with hotkey/label/action buttons per the manual index (https://www.hudl.com/support/manuals/sportscode/code/code-window). The old manual (https://static.hudl.com/craft/SportsCodeManual-2.pdf, per search snippets) describes lead/lag time, remote controls (Apple Remote, "Commando"), and hotkeys on any code or label button. It notes USB remotes or number pads speed up coding. Current Hudl support says Shift/Ctrl/Option/Cmd cannot be used as hotkeys. A Hudl Remote exists for flagging (per search snippet).
- Live: live capture and live share (Elite). The "Hudl Coda" iPad app is for live coding.
- Imports (https://www.hudl.com/support/manuals/sportscode/distribute/exporting-data-files):
  - Opta Football, Amisco, SportVU, GPSports, Polar HR, Champion Data, NBA, Genetic CSV, Edit List and XML Edit List, Auto XML Import.
  - Exports: XML Edit List, Final Cut XML, frequency reports, edit list.
- Outputs: matrix, frequency reports, clip playlists, Hudl upload of multi-angle playlists. Studio does CV auto-tracking of a highlighted player, auto-calibration and chroma key, and pulls Wyscout team data (https://www.hudl.com/products/studio; "Free with Hudl Sportscode (Elite)").
- Platform: the page only says "customized MacOS offline coding tools". The capture feature uses Apple AVFoundation. Mac-only is likely but UNVERIFIED. Price: quote only, UNVERIFIED.

**Nacsport** (https://www.nacsport.com; tier blog https://www.nacsport.com/blog/en-gb/Tips/which-nacsport-package-is-right-for-me)
- Tiers: Basic (subscription only), Basic+, Scout, Pro, Elite. Windows and macOS.
  - Basic+: up to 50 buttons in categories/descriptors; data matrix; XML/XLS export; live dashboards over a network.
  - Scout: unlimited buttons; multiple video; XY data; graphic descriptors. Pro: clustered buttons, dynamic matrices, movement maps. Elite: two analysts live together, dual-camera capture (up to 4 sources per the search summary), heatmaps, player connections, data patterns, Nacsport AI (LLM over your own data).
- Tagging: category/descriptor buttons with a hotkey on any button. The Nacsport blog says up to 240 key combinations; the Basic manual says up to 25 buttons (older manual; tier blog says 50 for Basic+).
- Companions: Tag&view (iOS live tagging), Live (stream to bench), Hub (online platform with a 24-button online tagging window), KlipDraw (animated drawings and auto-tracking, https://www.nacsport.com/klipdraw.php?lc=en-us).
- Joystick/gamepad support: not stated on any page found.
- Pricing: Basic+ and Scout are offered as 3 yearly instalments or a subscription; lifetime licences with optional support fee; Pro and Elite price on request. No dollar figures, UNVERIFIED.

**Metrica Sports: Play / PlayBase / Nexus** (https://www.metrica-sports.com, https://www.metrica-sports.com/metrica-nexus)
- Purpose: PlayBase is for amateur and semi-pro; Nexus is for elite staff. Windows and Mac, no extra hardware.
- Features:
  - Coding Pad with custom buttons and importable templates, and shortcuts shown on each element.
  - Telestration, playlists and presentations, team sharing.
  - Nexus Live: live sharing to multiple devices, any stream or automatic camera system. Nexus Mobile is a companion app.
  - Video tracking in three modes: Full Clip (Elite), Automatic, Manual. Works on broadcast, tactical camera or drone footage, with pitch detection for speed and distance.
  - Imports video and XML from any provider; XML export not described.
- Gamepad: not mentioned.
- Price: monthly Prime EUR60 / Pro EUR150 / Elite EUR300; 6-month billing saves 8% and yearly 16% (Nexus page). A newer search snippet showed USD90/225/450, which conflicts, so treat both as indicative. Free tier exists with limits (50 drawings per month per search snippet); 7-day Elite trial.

**Dartfish** (https://www.dartfish.com; https://support.dartfish.tv/en/support/solutions/articles/27000079351-tag-live-with-mydartfish-live-s-pro-s)
- Products: myDartfish Live S, Pro S, 360 S, Mobile; Soccer Live S has an advanced soccer tagging panel and an auto-generated dashboard per cloud video.
- Live Collaboration lets Pro S users exchange tags in real time. Custom tagging panels, CSV export from myDartfish Note, SimulCam and side-by-side comparison. Desktop plus mobile apps; prices UNVERIFIED.

**Once Sport** (https://once.sport/product-features-and-comparison/, https://once.sport/blog/tagging-match-events/)
- Analyser plus Telestrator, Coach Board and Autocam. Works offline from local files. Live mode accepts m3u8, RTSP and capture cards.
- Tagging: code buttons record a window around the click (adjustable "-" and "+", max about 20 s). "Recording mode" buttons are start/stop: Space starts, Enter stops all. Hotkeys can be assigned to any button. Labels are Good/Bad/Favourite, players, notes.
- One-click AI player tracking for drawings, 3D drawing elements, field mapping. Export as one video or clips. 14-day trial; prices not listed, UNVERIFIED.

**Catapult Pro Video / Thunder** (https://www.catapult.com/solutions/pro-video, https://www.catapult.com/solutions/thunder)
- Pro Video = Focus (capture), MatchTracker (data integration, 2D pitch, graphs) and Hub (cloud sharing). Multi-angle capture and livestream; presentations with auto-annotated movement.
- Thunder (formerly XOS) targets American football and ice hockey, so it is not relevant for football. Pricing UNVERIFIED.

**LongoMatch** (https://support.longomatch.com/en/support/solutions/articles/103000249610-where-can-i-find-longomatch-opensource-)
- Fluendo acquired it in 2014. Fluendo says it no longer offers or maintains the open source version; installing the free Basic edition replaces it. Code mirrors are labelled GPLv2 (GitHub/SourceForge, older releases). Verdict: open-source branch is abandoned. Its live tagging via webcam, USB, IP or HDMI is a design reference only.

**Kinovea** (https://github.com/Kinovea/Kinovea; https://kinovea.org/download/releases/2025.2.html)
- GPL-2.0, Windows (.NET Framework 4.8). Active: 2025.1 added tracked-point stabilisation; 2025.2 released March 2026 (minor).
- Capture, side-by-side compare, annotation, measurement, point tracking, KVA/JSON export. It is a motion/technique tool, not an event-tagging tool. Free.

**Hudl Studio / KlipDraw / Coach Paint**
- Studio: see Sportscode above. KlipDraw: Animate included in every Nacsport licence; Motion (auto-tracking) is an upgrade.
- Coach Paint (Chyron/TRACAB, https://chyron.com/products/uncategorized/coach-paint): chroma key, multi-angle telestration, presentation window, tracking-data import, auto player tracking and pitch calibration (v9); Coach Paint Lite for academies and freelancers.
- "Angles" and "Quantifiable": no reliable information found, UNVERIFIED. Spiideo Perform: see section C.

### B. Scouting/data platforms

- **Hudl Wyscout** (https://www.hudl.com/products/wyscout): video plus data for 1,000+ competitions, player profiles, filters, shortlists, reports, Sportscode XML download, Instant Save to Hudl, Wyscout Data API. Price on request.
- **Hudl StatsBomb** (https://www.hudl.com/products/statsbomb):
  - 3,400+ events per match; 360 freeze-frame player positions bundled with event data; AI Player ID in 360 frames.
  - xG uses freeze-frames (shot impact height, goalkeeper and defender positions).
  - Delivered via API, JSON, XML, CSV. Free open-data sample on GitHub (https://github.com/statsbomb/open-data); one source says non-commercial licence.
- **Hudl Instat** (https://www.hudl.com/products/instat): scouting video and data dashboard. The page cites basketball and ice hockey numbers, so football depth is UNVERIFIED.
- **Hudl tracking data** (https://www.hudl.com/en_gb/products/data/tracking-data): derived from single-camera footage across 120+ competitions, 25 fps XY for players and ball, FIFA-certified (vendor claim). Physical metrics available now; line height and compactness listed as "coming soon".
- **Opta / Stats Perform** (https://www.statsperform.com/opta-vision/): event data via humans, optical tracking and AI; Opta Vision merges tracking and events (80+ competitions, AI estimation for off-screen players, pressure values); xG with up to 35 factors. Feeds include F24 (events) and MA1/MA3. Quote-only price.
- **SkillCorner** (https://skillcorner.github.io/opendata/): broadcast and single-camera tracking, with positions of off-screen players extrapolated. Open sample is 10 A-League matches: JSON Lines at 10 fps, metres from the pitch centre, with an `is_detected` flag per player; dynamic events as CSV; about 97% identity accuracy; speed and acceleration need smoothing. Physical metrics: distance, speed zones, PSV99, accelerations. "Data On Demand" for non-broadcast single-camera video such as youth games.
- **Second Spectrum / TRACAB (Genius Sports / Chyron)**: optical tracking providers. Pages were not fetchable, details UNVERIFIED. Both are supported by kloppy (see section 5).
- **Sportlogiq** (https://sportlogiq.com): CV/ML analytics, hockey-led, football offering light; acquired by Teamworks per the page banner.
- **Impect** (https://www.catapult.com/solutions/impect): Packing (players bypassed), scouting, analysis and video platforms, event API for 150+ competitions, Catapult Pro Video integration. The site now sits under Catapult's domain, but the page does not explain how.

### C. Automated capture / AI cameras / wearables

- **Veo** (https://www.veo.com/en-us): Cam 3 (Wi-Fi/ethernet or 5G) and Veo Go (two iPhones). Editor auto-tags goals, shots, corners and free kicks, plus manual events, follow-cam, clips, drawings, MP4 download. Analytics 2 adds match report, heatmaps, shot/pass maps, 2D radar, AI chat (Coach Assist), player speed/distance overlays. Cam needs a subscription (a retailer listed Cam 3 plus Analytics 2 for 12 months at EUR1,857). Official prices are placeholders, so UNVERIFIED.
- **Trace** (https://www.traceup.com): AI camera with player-follow and reels. My Family USD25/mo, My Team USD150/mo.
- **Pixellot** (https://www.pixellot.tv): automated multi-camera systems sold as "Camera-as-a-Service"; schools and leagues are customers; analytics on top; prices UNVERIFIED.
- **Spiideo** (https://www.spiideo.com): Perform (cloud and AI video/data analysis, now with an Offline Mode update), Play (automated live production), Replay. Cameras sold separately; quote only.
- **XbotGo Chameleon** (https://xbotgo.com/blogs/how-tos/xbotgo-chameleon-cost): a phone-gimbal and camera that follows ball and players. About USD300-370, no subscription. This is the closest price benchmark for grassroots hardware.
- **Playermaker** (https://www.playermaker.com): boot sensors, 25 metrics (touches, passing, sprints, etc.), USD199.
- **STATSports** (https://statsports.com): GPS pods with the Sonra platform (prices UNVERIFIED). **Catapult**: GPS vendor, price UNVERIFIED.

## 2. Feature matrix (Y = yes, P = partial/tier/add-on, - = no/not found, ? = UNVERIFIED)

| Feature | Sportscode | Nacsport | Metrica Nexus | Dartfish | Once | Catapult Pro Video | Kinovea | Wyscout/Instat | StatsBomb/Opta/Impect | Hudl tracking/SkillCorner | Veo/Spiideo/Pixellot |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Tagging UI (custom buttons) | Y | Y | Y | Y | Y | Y | - | P (Wyscout tags) | - (provider-coded) | - | P (Veo auto, manual add) |
| Live tagging | P (Elite) | Y | Y | Y | Y | Y | - | - | - | - | P |
| Multi-angle sync | Y | P (Scout+) | ? | P (360) | ? | Y | P (dual) | - | - | - | Y (Spiideo) |
| Telestration | Y (Studio, Elite) | Y (KlipDraw) | Y | Y | Y | Y | Y | - | - | - | Y (Veo) |
| Clip playlists / presentations | Y | Y | Y | Y | Y | Y | P | Y | P (Impect video) | - | Y |
| Event stats / matrix | Y | Y | Y | Y | P | Y | - | Y | Y | - | Y (Veo) |
| Tracking / physical metrics | P (imports) | P (XY data) | Y (CV on video) | - | P (drawing track) | P (GPS link) | P (point tracking) | P | P (Opta Vision) | Y | P (Veo Vision) |
| Tactical metrics (xG, line height, packing) | - | - | P? | - | - | P | - | P | Y (xG, 360, Packing) | P (planned) | P |
| Minimap / 2D replay | - | P (movement maps) | ? | - | - | Y (2D pitch) | - | - | P (360 viewer) | - | Y (Veo 2D) |
| Scouting database / profiles | - | - | P (Explorer) | - | - | - | - | Y | Y | - | - |
| Sharing / collaboration | Y (Hudl) | Y (Hub) | Y | Y | P (link) | Y (Hub) | - | Y | Y | - | Y |
| Import/export standards | Y (XML, Opta) | XML, XLS | XML in | CSV | clips | ? | KVA/JSON | Sportscode XML | JSON/XML/CSV | JSONL/CSV | MP4 |
| Education use | ? | Hub Academic | ? | Y | - | - | Y | - | - | - | Y (schools: Pixellot) |
| Offline | Y | Y | ? | P | Y | P | Y | - | - | - | - |

Cells marked ? or P could not be confirmed on a public page.

## 3. Standard football metrics coaches and analysts expect

**Event-based**
- Goals, shots, shots on target, xG, xGOT, xA.
- Passes, pass completion, key passes, progressive passes, crosses, long balls.
- Possession %, touches, duels, aerial duels, tackles, interceptions, clearances, fouls, cards.
- Corners and set pieces, turnovers/recoveries.
- Shot maps, pass maps, pass networks.
- Possession value models: xT and VAEP (both in socceraction), OBV (Opta).
- PPDA and pressures, Packing (Impect).

**Tracking-based / physical**
- Total distance, high-speed running and sprint distance, sprint counts, max speed (PSV99).
- Accelerations and decelerations, work-rate per minute.
- Heatmaps, speed zones, minutes played.
- Quality scores and smoothing are needed, as SkillCorner notes.

**Tactical**
- Formation and shape per phase, team compactness (width/depth), defensive line height.
- Pitch control and space, pressure on the ball carrier, numerical balance and rest defence (Hudl lists these as "coming soon").
- 360 freeze-frame analysis and line-breaking passes.
- Possession sequences and phases of play, set-piece routines.

## 4. Gamepad/joystick tagging and fast tagging practice

- No commercial football tool was found documenting game-controller tagging. Sportscode documents Apple Remote and Commando remotes (older manual), a Hudl Remote for flagging, and keyboard/USB keypads. Nacsport documents keyboard hotkeys only (up to 240 combinations per its blog). Nexus and Once document keyboard shortcuts only.
- Open-source precedent: VideoAnalysisController (https://github.com/obraunsdorf/VideoAnalysisController) is a VLC-based tool driven by an Xbox-like gamepad, built for flag football. Its button mapping was tested on Xbox One.
- How pros tag fast:
  - A hotkey per code button, then labels afterwards. Hotkeys are shown on the buttons.
  - Instant buttons with lead/lag (for example 5 s before and 10 s after) versus start/stop toggles (Once: Space starts, Enter ends all).
  - Labels/descriptors added after the event (Good/Bad/Favourite, player, notes in Once).
  - Panel layouts: clustered buttons and up to 3 panel flows in Nacsport Pro; shortcut shown on every button in Metrica.
  - Edit afterwards on the timeline (change duration, rename, replace players).
  - Live: slightly lagging the play, then correcting the clip boundaries; multiple analysts split tasks (Dartfish Live Collaboration, Nacsport Elite).
- Academic note: manual tagging of a full match is estimated at 6-8 hours for about 2,000 events (https://arxiv.org/pdf/2103.02938v1.pdf, via search snippet).

## 5. Recommendations

**Top 15 features to adopt** (S/M/L effort)
1. Custom code panel with hotkey per button, categories plus descriptors, instant versus start/stop modes, lead/lag per button (M). This is the core of every product.
2. Gamepad/joystick mapping layer: a fast-tagging mode with a button map and on-screen overlay (M). Nobody ships this commercially; the open-source VAC proves feasibility.
3. Timeline with editable instances (drag, trim, rename, relabel, delete) (M).
4. Clip filter/sorter plus playlists with drag-to-reorder and MP4 export (M).
5. Matrix/dashboard with frequency by team and period, with click-through to clips (M).
6. Telestration: arrows, circles, zones, spotlight, text, freeze frames (M). Basic auto-tracking of one player via CV is the differentiator (L).
7. Pitch and minimap view: shot maps, pass maps, pass networks, heatmaps from tags (M).
8. Sportscode XML import/export and CSV (S-M). Kloppy provides a Sportscode XML exporter (BSD-3), which helps as a test fixture.
9. Open data import: StatsBomb open data, Metrica sample, SkillCorner open sample, via kloppy (M).
10. CV tracking of players and ball from drone, fixed or phone video, with pitch calibration, producing 2D replay and physical metrics (L).
11. Human confirmation of CV output: review/correct IDs, with a quality flag per frame (M). SkillCorner publishes an `is_detected` flag and about 97% ID accuracy, so correction tooling is clearly needed.
12. Physical metrics report: distance, sprints, speed zones, max speed with smoothing (M, after #10).
13. Basic tactical metrics from tracking: team width/depth, line height, compactness, simple Voronoi pitch control, plus xG from shot location (M-L).
14. Multi-angle sync (2 cameras) with a single timeline (M).
15. Reports and presentations (PDF/PPTX) with Thai templates for match reports and player cards (M).

**Skip (for now)**
- Cloud scouting database and player marketplace (Wyscout/Instat scale needs data licences).
- Proprietary possession-value or packing models.
- AI/LLM chat over data (Nacsport AI, Veo Coach Assist).
- Automatic camera hardware and streaming.
- GPS integration (do CSV import only).
- Multi-sport support.
- Heavy 3D telestration.

**Differentiators**
- Fully offline Windows operation (Once and Sportscode work offline; most others lean on cloud).
- Thai-language UI and templates, with school and university curricula features such as assignments and student role modes.
- Low hardware cost: a phone, an inexpensive 2-camera rig or a drone. XbotGo is about USD300-370 and Veo is a subscription, so a no-subscription pitch is strong.
- Drone and phone input with calibration help.
- Human-confirmed CV with an audit trail, rather than black-box numbers.
- Gamepad tagging.
- Free or cheap academic licence (Metrica offers a free tier; Kinovea is free).

**Open standards and formats to support**
- **Sportscode XML** (export via kloppy's exporter; import via the Edit List XML described in the Sportscode manual). Metrica Nexus also imports XML from any provider.
- **FIFA EPTS Standard Data Format** (https://inside.fifa.com/innovation/standards/epts/research-development-epts-standard-data-format): tracking exchange format; first version, updated 1 April 2026. Field-level schema was not retrieved, so check the attached documentation before building.
- **kloppy** (https://github.com/PySport/kloppy, BSD-3): loaders for DataFactory, HawkEye, Impect, Metrica (event+tracking), PFF, SecondSpectrum, Signality, SkillCorner, Sportec, StatsBomb (with 360), Stats Perform, Opta (F7/F24/F73), TRACAB, Wyscout; exports to dataframes and Sportscode XML.
- **SPADL / atomic-SPADL** (https://github.com/ML-KULeuven/socceraction, MIT): standard on-the-ball action table with xT and VAEP; converters from StatsBomb, Opta, Wyscout, WhoScored.
- **StatsBomb JSON** (open data), **SkillCorner JSONL/CSV**, **Metrica sample data**, plus plain CSV and MP4 clips.
- Own internal model: store events with a SPADL-like schema and tracking as frame tables, so exports are straightforward.

Source gaps: Sportscode OS support, Hudl/Nacsport/Pixellot/Spiideo prices, Second Spectrum/TRACAB pages, Angles and Quantifiable, LongoMatch commercial tier details, and the EPTS schema were not retrieved and remain UNVERIFIED.
