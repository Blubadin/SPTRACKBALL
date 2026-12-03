# SPTRACKBALL 3D replay viewer (T30b)

Offline, single-page viewer for tracked match data. Nothing is downloaded at run time (three.js is vendored).

## How to open
1. Double-click `tools/viewer3d/index.html` (any recent Chrome / Edge / Firefox; needs WebGL).
2. Click **Open JSON file** (or drag a file onto the page) and choose a data file in the format below.
   The demo file made by `cv/benchmarks/T30b/export_gsr.py` is `C:\SPTRACKBALL\data\reports\T30b\gsr_117093_5min.json` (not in git).
3. Space = play/pause, Left/Right = one sample, Shift+Left/Right = one second.
   Mouse: left-drag orbit, right-drag or Shift-drag pan, wheel zoom; presets: broadcast, behind goal, top-down tactical.

`index.html?data=<url>` also works when the page is served over http(s) (browsers block `fetch` on `file://`); the file picker is the normal path.

## Data format (`sptb-viewer3d-v1`)
```json
{
  "fps": 25,
  "pitch": {"length": 105, "width": 68, "status": "assumed"},
  "teams": {"a": {"name": "...", "color": "#e63c3c"}, "b": {"name": "...", "color": "#2878e6"},
            "none": {"color": "#ffd700"}, "unknown": {"color": "#b4b4b4"}},
  "far_goal": "G2",
  "source": "credit / licence line (shown in the viewer)",
  "frames": [
    {"f": 0,
     "players": [{"id": 7, "team": "a", "role": "player", "label": "9", "x": 12.3, "y": 40.1}],
     "ball": {"x": 50.0, "y": 34.0, "z": 0.2}},
    ...
  ],
  "events": [{"f": 120, "type": "pass", "from": 7, "to": 9, "team": "a", "x0": 12.3, "y0": 40.1, "x1": 30.0, "y1": 38.0}]
}
```
* `fps`: sample rate of `frames`; time of a sample = `f / fps`. `f` must be strictly increasing integers; gaps are allowed (the entities are simply not drawn there).
* Axes follow `docs/contracts/domain-v1.md` section 3: **x** 0..L from goal G1 to goal G2, **y** 0..W from touchline T1 (the left-hand touchline when standing at G1 facing G2), metres. Values outside the pitch are legal (real data).
  Orientation in the viewer: G1 on the left, T1 at the top in the top-down view, and the broadcast camera stands on the y = W side (not mirrored).
* `pitch.status`: `assumed` (default 105 x 68 proposal, not confirmed) or `confirmed`. The viewer shows the status; if `pitch` is missing it uses 105 x 68 and labels it UNKNOWN.
* `teams.a.color` / `teams.b.color` (optional `#rrggbb` or `#rgb`): body, ring, trail, hull and legend colour of team a / b; fallback white / blue. `teams.none.color` tints referees and `teams.unknown.color` tints other/unknown entities when given (fallback yellow / grey). `teams.*.name` is shown in the legend and statistics.
* `far_goal` (optional `"G1"` or `"G2"`): which goal is at the far end of the source camera view (informational; shown in the info panel).
* `players[]`: `id` (unique within a team; number or string), `team` `a`|`b`|`none`|`unknown`|`other` (omit = unknown; anything other than a/b is drawn grey and left out of team statistics), `role` `player`|`goalkeeper`|`referee`|`other`|`unknown`, optional `label` (text shown above the head, default the id), `x`, `y`.
  **Missing `x`/`y` means UNKNOWN: omit the keys. Never write 0 or null.** The entity is not drawn for that sample.
* `ball` (per frame, optional; a top-level `"ball": [{"f":..,"x":..,"y":..,"z":..}]` array is accepted too) and `events` (optional; `type: "pass"` draws an arrow for 3 s, endpoints from `x0..y1` or looked up from `from`/`to`) are drawn **only when present**. Otherwise the panel shows "needs ball data / ต้องมีข้อมูลบอล". Possession (nearest team within 2.5 m of a located ball, estimated) is shown only when ball data exists.
* Colours: team a white, team b blue (or `teams.*.color`), goalkeeper magenta, referee yellow, other/unknown grey.
* Sparse frames: if `f` advances by more than 1 (for example every 2nd source frame), the viewer treats that spacing as the stride and bridges gaps of up to one stride by linear interpolation. Longer gaps stay UNKNOWN (entity hidden, trail broken). Distance is not reset by gaps up to max(stride, 0.5 s).
* Large files: above 100,000 frames (dense frame range) the viewer shows a warning and suggests exporting with a stride of 2-5 or a shorter range; above 500,000 frames it refuses the file.

Validate a file: `python tools/viewer3d/validate_data.py <file.json>` (stdlib only).

## What the panels compute (all in the browser, all "estimated")
* Heatmap per team: KDE with sigma 2.5 m on a 1 m grid from all samples (<= 8000 sampled frames), goalkeepers included, referees excluded; edges are slightly under-estimated.
* Team shape: convex hull + centroid of the located **outfield** players (needs >= 3). Width = y extent, length = x extent.
* Distance per player: 1 s moving-average smoothing, steps above 12 m/s and gaps are skipped, so it is a lower-bound estimate. SoccerTrack GSR positions are quantised to a ~1.05 x 0.68 m grid, which is why trails look stair-stepped.
* Ball is drawn larger than real (0.3 m radius) for visibility.

## Vendored library
`vendor/three.min.js` = three.js r159 (npm `three@0.159.0`, `build/three.min.js`, SHA-256 `7b1c5d75b28d9de15042e2b374f83566d8c7146697af8fdeb4558b0fb528a585`, MIT; licence text in `vendor/three.LICENSE.txt`). It prints a harmless deprecation warning in the console (r159 is the last release that ships a classic non-module build, which is what lets the page work from `file://`). Moving to ES modules later needs a small local web server or a bundler.

## Data export and report files
* `cv/benchmarks/T30b/export_gsr.py` builds the demo data from the SoccerTrack v2 GSR file (streaming, never loads 2.7 GB).
  Mapping: GSR `bbox_pitch` is metres from the pitch centre: `x = X + L/2`, `y = Y + W/2`; team `left` -> `a`, `right` -> `b`. Checked on the file itself: image x grows with GSR X (corr 0.97) and image y with GSR Y (corr 0.93), so G1 is the left goal and the far touchline is T1; no mirroring.
  This GSR file has no ball and no referees.
* `cv/benchmarks/T30b/render_replay_video.py --data <json>`: renders a multi-angle MP4 (H.264) and PNG diagrams. **Local report files only**: the libx264 in the PyAV wheel is GPL, so the MP4 path must never ship with the product.
