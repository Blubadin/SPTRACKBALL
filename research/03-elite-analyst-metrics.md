# What elite analysts use, and what our workstation should compute and show

Research date: 2026-11-27. Scope: offline Windows football analysis tool for Thai universities (teaching, student research), then coaches. Data: manual event tags (location mandatory only for shots, fouls, set pieces) plus single fixed high-sideline camera tracking (all players and ball, 2D pitch coordinates, ~25 fps, imperfect ball, human-corrected IDs). Drone and 2-camera later.

Confidence key: claims with a URL were read in this session. Claims marked **UNVERIFIED** come from background knowledge or secondary sources only.

---

## 1. How elite analysts work, and what each step needs from software

| Stage | What analysts do | What it needs from software |
|---|---|---|
| Pre-match (opposition) | Combine video with event/tracking exports to profile the opponent's style, strengths and weaknesses, then build playlists, slides, telestrations and animations for team, unit and individual meetings ([Hudl, pre-match workflow](https://www.hudl.com/blog/workflows-pre-match-opposition-analysis)). | Clip playlists linked to tags; phase and set-piece filters; formation and shape summaries; one-page opponent report; export to slides. |
| Live and half-time | Live coding on a tablet, shared to connected devices so staff can pull clips during the game ([Hudl Coda/Sportscode](https://www.hudl.com/blog/workflows-pre-match-opposition-analysis)). No neutral description of a half-time routine was found (**UNVERIFIED**). | Fast tagging UI, instant counts (shots, xG, possession, PPDA) and a few clips. Our tracking will not be live in v1, so this is a tagging-only feature. |
| Post-match (own team) | Add a subjective tactical tag layer after the match; import event, GPS and physical data; run review sessions for team, units or individuals; players can review playlists independently. Event data is expected within about 12 hours ([Hudl, post-match](https://www.hudl.com/blog/high-performance-workflows-post-match-analysis-and-review)). | Match report with KPIs, clips per KPI, per-player cards, physical summary, PDF/PNG export. |
| Player development | Repeated individual feedback: video clips plus a few KPIs tracked over weeks (same Hudl source). | Per-player history across matches, percentile comparisons, clip collections. |
| Recruitment / scouting | Percentile profiles and possession-value metrics (xT, VAEP, OBV) to shortlist, then video to confirm ([Hudl on possession-value models](https://www.hudl.com/blog/possession-value-models-explained)). | Not our target. Player cards with percentiles are still useful for teaching. |

Takeaway: video-linked tags are the backbone of all five stages. Numbers are there to find clips. Every table row in our tool should be one click from video.

---

## 2. Framework: moments of the game and phases of play

**Four moments (five if set pieces are separate).** In possession, defensive organisation, attacking transition, defensive transition. Sources credit the Dutch FA with this split, and academic work often adds a fifth, set pieces ([overview of sources](https://soccermavericks.com/what-are-the-four-moments-of-soccer), [Springer review](https://link.springer.com/article/10.1007/s12662-024-00951-9), [The FA on transition](https://www.thefa.com/bootroom/resources/coaching/what-is-transition)). A UEFA-licence document defining this was **not found; UNVERIFIED** as a UEFA standard. One source reports that World Cup 2006 goals came 20.3% from counterattacks and 32.6% from set pieces (same Springer review), which is the usual argument for tagging transitions and set pieces.

**FIFA Enhanced Football Intelligence (EFI) phases of play.** The FIFA explanation document ([EFI explainer PDF, v1.1, 2023](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) is the best primary template. It classifies tracking frames into:
- 9 out-of-possession phases: high press, high block, mid press, mid block, low press, low block, counter-press, recovery, defensive transition.
- 7 in-possession phases: build-up opposed, build-up unopposed, progression, long ball, final third, counter-attack, attacking transition.
- 4 set-play phases: corner, free kick, throw-in, penalty.
- Frame-level classification from player and ball positions, distances, speeds and directions; runs of consistent frames are merged into sequences; output is the percentage of ball-in-play time per phase.

Hudl StatsBomb uses a different three-layer scheme: control state (in/out of possession x transition/control), pitch third, and possession directness ([Hudl StatsBomb phases of play](https://www.hudl.com/blog/phases-of-play-hudl-statsbomb)). Thresholds are not published.

UEFA EURO 2024 technical report sections include build-up, chance creation, final-third entries, high press and mid-block ([report PDF](https://indd.adobe.com/view/publication/0e247454-9a52-47ea-bc78-8607a34a7923/68h3/publication-web-resources/pdf/EURO2024_Technical-Report_DIGITAL_With_Videos_(drudd@twelfthman.co).pdf), via search snippets; **full text not read**).

**How analysts tag and report by phase.** Each event or possession gets a phase label, then every KPI (shots, xG, regains, distance covered) is split by phase. FIFA reports time share per phase (for example team A high in final third, team B high in low block).

**Our implementation.** Manual tags: moment (4+set pieces), plus own/mid/final third derived automatically from location or tracking. Automatic phase rules from tracking (block height from team line, ball third, who has possession from the manual pass tags) are feasible at coarse level, but the EFI algorithm uses ball motion, so ours should be labelled "approximate" when ball track is weak.

---

## 3. Metric catalogue

Legend. Data: E = events only, E+L = events with location, T = tracking. "Ours?": yes / approx / no.

### 3a. Event-based and possession-value metrics

| Metric | Meaning | Data | Ours? | Best visualisation |
|---|---|---|---|---|
| Shots, shot maps | Where and how shots were taken | E+L (mandatory for shots) | yes | Shot map, size = xG |
| xG | Probability a shot scores. FIFA's model uses distance, angle, blockers in goal mouth, pressure, body part, goalkeeper position, but not player skill ([EFI explainer](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) | E+L (+ body part, situation) | approx: location + body part + situation only. Teach as "simple xG", never compare to provider xG | Shot map, xG race chart |
| xGOT | xG after shot placement, needs end-point of shot on goal frame | E + shot end location | no, unless taggers add placement (**optional later**) | Goal-mouth plot |
| xA / key passes | xG of the shot a pass leads to | E + shot link + L | approx (needs pass-to-shot link tag) | Pass-to-shot arrows |
| xT | Value of a zone = probability of scoring soon; actions credited for moving ball between zones. Original uses a 16x12 grid, iterates move/shoot values, counts only successful moves; ignores dribble path and defender context ([Karun Singh](https://karun.in/blog/expected-threat.html), [socceraction docs](https://socceraction.readthedocs.io/en/stable/documentation/valuing_actions/xT.html)) | E+L of passes (start and end) | approx. Passes lack mandatory location, so xT only on located passes or on pass start/end inferred from tracking (player position at tag time) | xT grid, player xT bars |
| VAEP / OBV / PV | Value every action by change in scoring and conceding probability. OBV (Hudl StatsBomb) trains on xG, has goals-for and -against parts; PV (Stats Perform) is next 10 s scoring ([Hudl comparison](https://www.hudl.com/blog/possession-value-models-explained); socceraction implements VAEP) | Full SPADL-style event stream with locations | approx / skip in MVP: needs complete located events and a training set we do not have; use published models as teaching demo only | Action value timeline |
| Possession % | Share of time or passes. FIFA splits it into team A, "in contest", team B, out of play ([EFI explainer](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) | E (pass/possession tags) or T+ball | yes from tags, approx from tracking (ball track is imperfect) | Stacked bar, per 15 min |
| Field tilt | Team's share of final-third passes (or touches) of both teams; says where, not how good ([Spiideo glossary](https://support.spiideo.com/en/articles/16760804-definitions-autodata-soccer-advanced), [Driblab](https://www.driblab.com/blog/field-tilt-percentage-of-passes-and-touches-in-the-final-third)) | E+L, or T | approx: needs pass location (derive from tracking) | Timeline, bar |
| Passes into final third / box, final-third entries | Count entries; FIFA splits entries into 5 vertical channels | E+L | approx (needs start/end) | Arrow map, channel bar |
| Progressive passes / carries | Moves ball significantly toward goal. Exact thresholds vary by provider (**UNVERIFIED**) | E+L; carries need T | approx (carries from tracking of the ball carrier, which needs ball-possession assignment) | Arrow map |
| Line breaks | Pass, cross or carry beyond the deepest player of an opponent line; FIFA classes units (defence/midfield/attack) and direction (through/around/over) ([EFI explainer](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) | Passes + opponent positions at pass time (T) | approx: manual pass timestamp plus tracking of the 10 opponents gives lines even if ball is bad | Pass arrows over team-shape snapshot |
| Packing (Impect) | Opponents bypassed by an action; definitions differ by provider ([Impect overview](https://www.espn.com/soccer/story/_/id/37452677/stefan-reinartz-new-metric-packing-helps-us-understand-effective-passing)) | Passes + opponent positions | approx (same data as line breaks) | Per-player bars |
| Pass networks | Nodes = average positions, edges = pass counts | E (player, receiver) | yes | Network on pitch |
| Heatmaps | Where a player spent time or acted | T (positions) or E+L | yes (T-based, strong) | KDE heatmap |
| Average positions | Mean position per player | T | yes | Dots on pitch |
| Set-piece analysis | Routines, delivery zone, first contact, outcome | E+L (mandatory) | yes | Delivery map, routine cards, clips |

### 3b. Tracking-based tactical metrics

| Metric | Meaning | Data | Ours? | Best visualisation |
|---|---|---|---|---|
| Team shape / formation detection | Functional roles from relative positions, aggregated over time; EFI says nominal 4-3-3 is rare in practice ([EFI explainer](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) | T | yes, in or out of possession from player tracks only (no ball needed) | Shape snapshot with lines, "shape over time" |
| Defensive line height | Mean height of deepest line from own goal line; EFI uses deepest player per unit, split by ball third and possession | T | yes | Line chart per 5 min, pitch lines |
| Team length, width, stretch index, convex hull | Literature range: length about 31-46 m, width about 35-48 m, stretch index about 7-16 m ([systematic review](https://doaj.org/article/7a7ea0fcb9c2448bbea95d777b73d88f), via snippet) | T | yes. Centroid reliable at about 2 m error, distance-based metrics less so ([RGU thesis](https://rgu-repository.worktribe.com/output/1880207)) | Hull polygon, time series |
| Distance between lines | Gap defence-midfield-attack | T | yes | Shape snapshot with line gaps |
| Pitch control / space control | Probability each team controls a location, physics-based using positions, velocities ([Spearman](https://staff.science.uva.nl/a.visser/education/masterProjects/Thesis_Ramon_Dop_MsDS.pdf), summarised; [Laurie Shaw tutorial code](https://www.github.com/Friends-of-Tracking-Data-FoTD/LaurieOnTracking)) | T (ball location for time-to-intercept) | approx: Voronoi (no ball) is yes; Spearman model needs ball position and speed, so use "ball = event location" for frames | Voronoi / control surface frame |
| EPV, OBSO | Deep-learning value from 22 players + ball ([Fernandez, Bornn, Cervone](https://link.springer.com/10.1007/s10994-021-05989-6)) | T+ball+training data | no (research-level, skip) | n/a |
| Pressure / pressing intensity | EFI scores pressure on ball carrier by defender distance, angle, proximity, moderate or heavy | T + ball carrier | approx: carrier from last tagged touch; distance-to-nearest-defender is robust | Pressure heat, timeline |
| PPDA | Opponent passes divided by defensive actions beyond a zone; Hudl "Beyond40" uses Opta x = 40; Wyscout last 60%; zones differ by provider ([Hudl](https://www.hudl.com/blog/defensive-metrics-measuring-the-intensity-of-a-high-press), [Premier League](https://www.premierleague.com/news/4250153)). Does not show press success | E+L (defensive actions) | approx: needs tagged tackles/interceptions with location; report zone definition | Rolling line, bars |
| Counter-press success | Regain within about 5 s after loss; operational definition is secondary ([xG Football Club](https://thexgfootballclub.substack.com/p/harnessing-statsbomb-data-to-evaluate-counter-pressing-ebc3ff06e818); ML detection on six Bundesliga seasons in [Data Mining and Knowledge Discovery paper](https://link.springer.com/article/10.1007/s10618-021-00763-7)) | E (loss and regain, timestamped) | yes (event timestamps only) | Table, clip list |
| Ball recovery time | Time between a team's last control and its next control ([EFI explainer](https://fifatrainingcentre.com/media/native/tournaments/womens-world-cup/2023/FIFA%20Enhanced%20Football%20Intelligence%20(EFI)%20Explainations_EN%20v1.1.pdf)) | E | yes | Histogram |
| Transitions: time to shot after regain | Directness and speed after turnover | E (regain, shot timestamps) | yes | Table, timeline |

### 3c. Physical metrics (tracking only)

| Metric | Meaning and thresholds | Ours? | Best visualisation |
|---|---|---|---|
| Total distance, metres per minute | Standard load measure. Agrees well between optical and GPS (ICC 0.97 in [one EPL comparison](https://pmc.ncbi.nlm.nih.gov/articles/PMC10358465)) | yes | Bar by player, per-period |
| HSR | 19.8-25.2 km/h in academic papers ([Biol Sport](https://www.termedia.pl/Characterizing-the-most-demanding-passages-of-kinematic-and-r-nmechanical-activity-in-elite-football-a-multifactorial-approach,78,52314,1,1.html)); FIFA reports use >20 km/h ([FIFA Training Centre](https://fifatrainingcentre.com/en/fwc2022/physical-analysis/what-distances-did-teams-cover.php)) | approx | Stacked speed-zone bar |
| Sprint | >25.2 km/h (academic) or >25 km/h (FIFA). FIFA WC 2022 team mean: about 108 km total, about 9.0 km high-intensity, about 2.3 km sprint | approx | Sprint count and distance table |
| Youth / female thresholds | Elite U14/U16 female: HSR >=3.00 m/s (10.8 km/h), VHSR >=4.83 m/s (17.4), sprint >=5.76 m/s (20.7) ([Essex study](https://repository.essex.ac.uk/33411/)). Female team-sport review: HSR cut-offs range 11.1-21.6 km/h, no standard ([summary](https://doaj.org/article/f1eb349567bd4fdbac8962fa75d0967a)). Women-specific sprint >22 km/h ([LJMU thesis](https://researchonline.ljmu.ac.uk/id/eprint/4273/1/2016DatsonPhD.pdf)). Individualisation via max sprint speed is also used. | Make thresholds user-editable with presets | Zone table |
| Max speed | Peak speed in the match | approx: noisy, needs smoothing; report as "tracked max" | Bar |
| Accelerations / decelerations | Common cut-off about 3 m/s2, a 2019 systematic review used >2.5 and >3.5 m/s2 ([review](https://pmc.ncbi.nlm.nih.gov/articles/PMC6851047)) | approx / weak: second derivative of 25 fps noisy positions | Count table only |
| Work rate by phase | Distance and HSR split by possession phase (FIFA does this) | approx | Bar by phase |

**Key caution for physical data.** Optical and GPS systems disagree most at speed: in an EPL comparison optical reported total distance about 4% higher but HSR 12% and sprint 18% higher; the authors advise regression to align systems ([Biol Sport 2026](https://www.termedia.pl/Interchangeability-of-external-player-load-variables-from-different-athlete-tracking-systems-in-English-Premier-League-soccer-players,78,56509,1,0.html)). Another found Catapult vs Tracab ICC 0.97 for total distance but 0.64-0.82 for sprint/HSR ([PMC6687125](https://pmc.ncbi.nlm.nih.gov/articles/PMC6687125)). Our single-camera system is not validated, so label all speed-zone outputs as "camera-estimated" and do not compare to GPS norms without a calibration study (itself a good student project).

### 3d. What is trustworthy with a single fixed camera and imperfect ball

- **Trustworthy:** anything from player positions only: heatmaps, average positions, team shape, lines, length/width/hull, distance covered, Voronoi, formation detection. Per-frame error matters less when averaged over time.
- **Conditionally trustworthy:** speed zones (smooth first, state filter), pressure by nearest-defender distance, line breaks using manual pass timestamps plus tracked opponents.
- **Depends on the ball:** pitch control (Spearman-style), possession from tracking, automatic phase labels, carries, pass detection, automatic events. Use manual events as the ball truth and tracking for players.
- **Design trick:** when a tagger records a pass with player ID and time, the pass start location can be read from that player's track at that frame; receiver location from the receiver's track at the next event. This makes location effectively mandatory without adding tagging work, and enables xT, field tilt, progressive passes, line breaks. Mark as inferred, with an uncertainty note. This inference is our recommendation, not from a source.
- **Far-side and far-end players** are smaller in a high sideline view, so tracking error is not uniform across the pitch. Report error maps if measured (**UNVERIFIED for our camera**).

---

## 4. Visualisations analysts actually use

| Visual | Question it answers | Teaching | Research |
|---|---|---|---|
| Shot map (xG-sized) | Where did chances come from, how good? | Excellent | Good |
| Pass map / arrows | Where did a player or team move the ball? | Excellent | Good |
| Pass network | Who connects with whom, and where is the structure? Caveat: ignores quality and context | Excellent (needs caveats) | Moderate |
| Heatmap | Where was a player active? | Excellent | Good |
| Zone grids: 18 zones, 5 channels (left, left inside, central, right inside, right; EFI final-third entries use these five), half-spaces | Where do entries and attacks happen? | Excellent | Good |
| xT grid | Which zones are valuable, who adds value? | Good (shows how a model is built) | Good |
| Voronoi / pitch control frame | Who owns space right now? | Excellent | Excellent |
| Team shape snapshot with lines, hull | Is the block compact, high, stretched? | Excellent | Excellent |
| Radar / pizza with percentiles | How does a player compare to a reference group? Needs a reference population, which we do not have | Caution (small sample misleads) | Weak without reference |
| Momentum / xG race / rolling timeline | How did the match flow? | Good | Moderate |
| Possession-chain / sequence map | How did an attack unfold? | Excellent | Good |
| Speed-zone bars and sprint maps | Who did how much high-intensity work, where? | Good | Good (with validity caveat) |

Open-source libraries that produce these and are used in teaching: mplsoccer, Soccermatics course (born from Friends of Tracking; [docs](https://soccermatics.readthedocs.io)), Laurie Shaw's [tracking tutorials](https://www.github.com/Friends-of-Tracking-Data-FoTD/LaurieOnTracking).

---

## 5. University and research needs

- **Raw data export.** CSV/Parquet of events and tracking, plus match metadata, with a **data dictionary** (field names, units, coordinate system, origin, direction of play, frame rate, definition of every event type and every derived metric, thresholds used).
- **Standard formats.** [kloppy](https://github.com/PySport/kloppy) is a vendor-neutral model for tracking and event data (loaders for Metrica, StatsBomb, Sportec and more). [socceraction](https://socceraction.readthedocs.io) converts provider events to SPADL / atomic-SPADL and implements xT and VAEP. Exporting SPADL-compatible events and kloppy-compatible tracking would let students use existing tutorials and public data. Public practice data: [Metrica sample data](https://github.com/metrica-sports/sample-data) (3 matches), [IDSSE/Sportec: 7 Bundesliga matches, 25 fps, loadable in kloppy](https://huggingface.co/datasets/pysport/idsse-data/blob/main/README.md), [SkillCorner open data](https://github.com/SkillCorner/opendata) (A-League, 10 fps), PFF FC World Cup 2022 broadcast tracking (64 matches, released 2024; seen only in search snippets, no URL verified, check licence). Check licences before redistributing.
- **Reliability of manual tagging.** Report inter-observer and intra-observer agreement: Cohen's kappa for categorical tags (published soccer notation studies report kappa of about 0.86-0.89, e.g. [Malaysian soccer study](https://eprints.ums.edu.my/id/eprint/29385)); sequence alignment is a known problem for kappa, so match events by time window and type first ([Redalyc study](https://www.redalyc.org/pdf/167/16745250032.pdf)). Use ICC for continuous values such as timestamps and locations; common bands: below 0.5 poor, 0.5-0.75 moderate, 0.75-0.9 good, above 0.9 excellent ([Koo and Li 2016](https://pmc.ncbi.nlm.nih.gov/articles/4913118), thresholds via secondary sources). Build in a second-tagger mode and an agreement report.
- **Validity of tracking.** Provide a way to compare against GPS or manual measurement (see 3c) and show the error ranges. This is a dissertation topic in itself.
- **Reproducibility.** Store software version, model parameters (grid size, thresholds, xG model version) and a run log inside each export; keep derived metrics regenerable from raw data.
- **Ethics and privacy.** Thai university IRB and PDPA considerations for youth players (**UNVERIFIED**, check locally).

---

## 6. Final recommendation

### MVP must show (about 10)
1. Match overview: score, shots, simple xG, possession (tags), field tilt, passes into final third. *Needs only tags.*
2. Shot map with simple xG. *Location mandatory for shots.*
3. Set-piece map and table (delivery zone, outcome, routine). *Location mandatory; high teaching value.*
4. Pass map and pass network per team and player. *Tags + player.*
5. Heatmap and average positions. *Tracking-only, robust.*
6. Team shape snapshot with lines and defensive line height. *Tracking-only, no ball needed.*
7. Team length, width, hull, distance between lines as time series. *Tracking-only.*
8. Physical summary: total distance, m/min, speed zones, sprints with editable thresholds and "camera-estimated" label. *Tracking-only.*
9. Counter-press regain within N seconds and time-to-shot after regain. *Timestamps only.*
10. Clip links from every table row, plus CSV/Parquet export with data dictionary. *The analyst workflow is video-first; students need raw data.*

### Phase 2 (about 10)
1. Voronoi space control frames (no ball needed).
2. xT grid with inferred pass start/end from tracking (flag as inferred).
3. Line breaks and receptions behind lines from pass timestamp + tracked opponents.
4. Approximate phase-of-play labels (block height, build-up, progression, final third) with manual override.
5. Pressure on ball carrier (nearest-defender distance).
6. PPDA with the zone as a visible parameter.
7. Final-third entries by 5 channels.
8. Per-player match cards and multi-match history.
9. kloppy / SPADL export and importer for public datasets.
10. Inter-tagger agreement report (kappa/ICC).

### Later or skip
- **Skip for now:** xGOT, EPV/OBSO, VAEP/OBV training (no training data or full located events), automatic xG model claims, radar charts without a reference population, accelerations as headline metric (noisy second derivatives), Spearman pitch control until ball track is reliable.
- **Later with drone / 2-camera:** ball-based pitch control, carries, automatic phase detection, pressure with ball, GPS validation study.

### Screen ideas
1. **Match overview:** scoreboard, xG race chart, possession by 15 min, field tilt, shot list with clips.
2. **Team shape:** pitch with player dots, three lines, hull, length/width, line height chart, formation label by period and phase (in/out of possession).
3. **Physical:** speed-zone stacked bars by player, m/min by period, sprint list with clips, threshold presets (senior male, female, youth) and validity note.
4. **Player card:** heatmap, average position, passes and receptions, defensive actions, distance and sprints, tagged clips, comparison to own earlier matches.
5. **Set pieces:** corner/free-kick delivery map, routine tags, first contact, outcome, xG, clips.
6. **Data and research:** export, data dictionary, reliability report, run log.

---

## Source gaps to be aware of
- UEFA licence game-model documents and a half-time routine description were not found.
- The FIFA EFI PDF and Hudl pages are primary or vendor sources; the xG Football Club counter-press definition, field tilt definitions and Impect descriptions are secondary.
- Spearman's and Fernandez-Bornn's original papers were not opened directly; descriptions come from theses and abstracts.
- Karun Singh's xT grid is 16x12 (checked on his post), not 12x8.
