/* SPTRACKBALL offline 3D replay viewer (T30b).
 * Plain classic script + vendored three.js (global THREE). No network, no build step.
 * Pitch axes follow docs/contracts/domain-v1.md section 3: x 0..L from goal G1 to G2, y 0..W from touchline T1, metres.
 * World mapping: three X = x - L/2, three Z = y - W/2, three Y = up (right-handed, not mirrored).
 * Missing x/y are UNKNOWN: the entity is hidden for that frame and never drawn at 0.
 */
(function () {
  'use strict';

  // ---------------------------------------------------------------- i18n
  var I18N = {
    th: {
      title: 'SPTRACKBALL 3D เล่นซ้ำแมตช์', open: 'เปิดไฟล์ JSON', drop_here: 'วางไฟล์ JSON ที่นี่',
      view_broadcast: 'มุมถ่ายทอดสด', view_behind: 'หลังประตู', view_top: 'มุมสูงแทคติก',
      layers: 'ชั้นแสดงผล', trails: 'เส้นทางเดิน', trail_secs: 'ความยาวเส้นทาง (วินาที)',
      heat: 'ฮีตแมป', heat_off: 'ปิด', team_a: 'ทีม A', team_b: 'ทีม B',
      shape: 'รูปทรงทีม (เปลือกนูน + จุดศูนย์กลาง)', labels: 'ป้าย ID',
      leg_a: 'ทีม A', leg_b: 'ทีม B', leg_gk: 'ผู้รักษาประตู', leg_ref: 'ผู้ตัดสิน', leg_other: 'อื่น ๆ / ไม่ทราบ',
      ball_section: 'บอล การจ่าย และการครองบอล',
      no_ball: 'ต้องมีข้อมูลบอล', no_ball_full: 'ต้องมีข้อมูลบอล: ไฟล์นี้ไม่มี "ball" จึงไม่แสดงบอล การครองบอล และลูกจ่าย (ไม่เดาค่า)',
      ball_ok: 'มีข้อมูลบอล', events_ok: 'จำนวนเหตุการณ์', passes_no_events: 'ไม่มีลูกจ่ายใน "events"',
      possession: 'การครองบอล', estimated: '(ประมาณการ)',
      stats: 'สถิติทีม', now: 'ตอนนี้', overall: 'ทั้งหมด',
      avg_pos: 'ตำแหน่งเฉลี่ย (x, y)', team_width: 'ความกว้างทีม (ม.)', team_length: 'ความยาวทีม (ม.)',
      located: 'ผู้เล่นที่รู้ตำแหน่ง', unknown: 'ไม่ทราบ',
      dist_title: 'ระยะวิ่งต่อคน (กม., ประมาณการ)', col_player: 'ผู้เล่น', col_now: 'ถึงตอนนี้', col_total: 'รวม',
      dist_note: 'ประมาณการ: เฉลี่ยตำแหน่ง 1 วินาที ตัดช่วงที่ไม่มีข้อมูลและความเร็วเกิน 12 ม./วินาที ออก จึงต่ำกว่าระยะจริงเล็กน้อย',
      speed: 'ความเร็ว', frame: 'เฟรม',
      heat_note: 'KDE กริด 1 ม. (σ = 2.5 ม.) จากทุกเฟรม รวมผู้รักษาประตู',
      pitch_assumed: 'ขนาดสนาม: สมมติ (ยังไม่ยืนยัน)', pitch_confirmed: 'ขนาดสนาม: ยืนยันแล้ว', pitch_unknown: 'ขนาดสนาม: ไม่ทราบ (ใช้ 105 x 68 ชั่วคราว)',
      load_prompt: 'เปิดไฟล์ JSON ข้อมูลแมตช์เพื่อเริ่ม\n(หรือลากไฟล์มาวางในหน้านี้)',
      loading: 'กำลังอ่านไฟล์...', computing: 'กำลังคำนวณ...',
      err_json: 'อ่านไฟล์ไม่ได้: ไม่ใช่ JSON ที่ถูกต้อง', err_frames: 'ไฟล์ไม่มี "frames" หรือว่างเปล่า',
      err_fps: 'ค่า "fps" ไม่ถูกต้อง', err_big: 'ไฟล์ใหญ่เกินไป (ช่วงเฟรมเกิน 500,000) ให้ส่งออกแบบเว้นเฟรมหรือตัดเป็นช่วงสั้นลง',
      warn_large: 'ไฟล์ใหญ่ ({n} เฟรม): อาจช้าและใช้หน่วยความจำมาก แนะนำส่งออกแบบเว้นเฟรม (stride 2-5) หรือตัดเป็นช่วงสั้น ๆ', far_goal: 'ประตูฝั่งไกลของกล้อง',
      err_webgl: 'เบราว์เซอร์นี้ใช้ WebGL ไม่ได้ จึงแสดง 3D ไม่ได้', source: 'แหล่งข้อมูล',
      skipped: 'ข้ามระเบียนที่ไม่ถูกต้อง', lang_btn: 'EN'
    },
    en: {
      title: 'SPTRACKBALL 3D Match Replay', open: 'Open JSON file', drop_here: 'Drop JSON file here',
      view_broadcast: 'Broadcast', view_behind: 'Behind goal', view_top: 'Top-down tactical',
      layers: 'Layers', trails: 'Trails', trail_secs: 'Trail length (s)',
      heat: 'Heatmap', heat_off: 'Off', team_a: 'Team A', team_b: 'Team B',
      shape: 'Team shape (hull + centroid)', labels: 'ID labels',
      leg_a: 'Team A', leg_b: 'Team B', leg_gk: 'Goalkeeper', leg_ref: 'Referee', leg_other: 'Other / unknown',
      ball_section: 'Ball, passes and possession',
      no_ball: 'Needs ball data', no_ball_full: 'Needs ball data: this file has no "ball", so ball, possession and passes are not drawn (nothing is guessed).',
      ball_ok: 'Ball data present', events_ok: 'Events', passes_no_events: 'No passes in "events"',
      possession: 'Possession', estimated: '(estimated)',
      stats: 'Team statistics', now: 'Now', overall: 'Overall',
      avg_pos: 'Average position (x, y)', team_width: 'Team width (m)', team_length: 'Team length (m)',
      located: 'Players located', unknown: 'UNKNOWN',
      dist_title: 'Distance covered per player (km, estimated)', col_player: 'Player', col_now: 'To now', col_total: 'Total',
      dist_note: 'Estimated: 1 s position smoothing, gaps and speeds above 12 m/s are skipped, so this is slightly below the true distance.',
      speed: 'Speed', frame: 'Frame',
      heat_note: '1 m grid KDE (sigma 2.5 m) over all frames, goalkeepers included',
      pitch_assumed: 'Pitch size: assumed (not confirmed)', pitch_confirmed: 'Pitch size: confirmed', pitch_unknown: 'Pitch size: UNKNOWN (105 x 68 placeholder)',
      load_prompt: 'Open a match data JSON file to start\n(or drag the file onto this page)',
      loading: 'Reading file...', computing: 'Computing...',
      err_json: 'Cannot read file: not valid JSON', err_frames: 'File has no "frames" or it is empty',
      err_fps: 'Invalid "fps" value', err_big: 'File too large (frame range above 500,000): export with a larger stride or cut a shorter range',
      warn_large: 'Large file ({n} frames): may be slow and memory hungry. Export with a stride of 2-5 or cut a shorter range.', far_goal: 'Far goal (camera)',
      err_webgl: 'This browser cannot use WebGL, so 3D cannot be shown', source: 'Source',
      skipped: 'Skipped invalid records', lang_btn: 'TH'
    }
  };
  var lang = 'th';
  try { var saved = window.localStorage.getItem('sptb_viewer_lang'); if (saved === 'th' || saved === 'en') lang = saved; } catch (e) { /* storage may be blocked */ }
  function t(key) { return (I18N[lang] && I18N[lang][key]) || I18N.en[key] || key; }

  // ---------------------------------------------------------------- helpers
  var $ = function (id) { return document.getElementById(id); };
  function esc(s) { return String(s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function isNum(v) { return typeof v === 'number' && isFinite(v); }
  function clamp(v, a, b) { return v < a ? a : (v > b ? b : v); }
  function fmt(v, d) { return isNum(v) ? v.toFixed(d) : t('unknown'); }
  function fmtTime(sec) {
    if (!isNum(sec) || sec < 0) sec = 0;
    var m = Math.floor(sec / 60), s = sec - m * 60;
    var h = Math.floor(m / 60); m = m % 60;
    var ss = s.toFixed(1); if (s < 9.95) ss = '0' + ss;
    return (h > 0 ? h + ':' + (m < 10 ? '0' : '') + m : m) + ':' + ss;
  }

  var COL = { a: 0xffffff, b: 0x2f6fe4, gk: 0xe040fb, ref: 0xffd400, other: 0x8a8f98 };
  var HULL_COL = { a: 0xf2f2f2, b: 0x4d8dff };
  var dirty = true;                    // render only when something changed (or while playing / tweening)
  function invalidate() { dirty = true; }
  function parseColor(v) {
    if (typeof v !== 'string') return null;
    var m = /^#([0-9a-f]{6})$/i.exec(v.trim());
    if (m) return parseInt(m[1], 16);
    m = /^#([0-9a-f])([0-9a-f])([0-9a-f])$/i.exec(v.trim());
    return m ? parseInt(m[1] + m[1] + m[2] + m[2] + m[3] + m[3], 16) : null;
  }
  function hex6(n) { return '#' + ('000000' + n.toString(16)).slice(-6); }
  // team colours come from teams.a.color / teams.b.color in the data (fallback white / blue);
  // teams.none.color tints referees and teams.unknown.color tints other/unknown entities when given
  function teamColor(tm) { var c = state.model && state.model.colors[tm]; return c != null ? c : COL[tm]; }
  function refColor() { var c = state.model && state.model.colors.ref; return c != null ? c : COL.ref; }
  function otherColor() { var c = state.model && state.model.colors.other; return c != null ? c : COL.other; }

  // ---------------------------------------------------------------- state
  var state = {
    model: null,        // dense data model (see buildModel)
    pos: 0,             // playback position in samples (float)
    playing: false,
    speed: 1,
    lastTick: 0,
    lastPanel: 0,
    heatTeam: 'off',
    heatCache: {},
    pitch: { L: 105, W: 68, status: 'assumed' }
  };

  // ---------------------------------------------------------------- renderer / scene
  var canvas = $('gl');
  var renderer;
  try {
    renderer = new THREE.WebGLRenderer({ canvas: canvas, antialias: true, alpha: false });
  } catch (e) {
    $('overlay-msg').className = 'error'; $('overlay-msg').textContent = t('err_webgl');
    return;
  }
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.setClearColor(0x0b0e11, 1);
  var scene = new THREE.Scene();
  var camera = new THREE.PerspectiveCamera(40, 1, 1, 3000);
  scene.add(new THREE.HemisphereLight(0xffffff, 0x2a4a2a, 0.85));
  var sun = new THREE.DirectionalLight(0xffffff, 0.7); sun.position.set(-40, 90, 60); scene.add(sun);

  var pitchGroup = new THREE.Group(); scene.add(pitchGroup);
  var playerGroup = new THREE.Group(); scene.add(playerGroup);
  var trailGroup = new THREE.Group(); scene.add(trailGroup);
  var shapeGroup = new THREE.Group(); scene.add(shapeGroup);
  var arrowGroup = new THREE.Group(); scene.add(arrowGroup);
  var ballMesh = null;
  var heatMesh = null;

  function canvasTexture(c) { var tx = new THREE.CanvasTexture(c); tx.colorSpace = THREE.SRGBColorSpace; tx.anisotropy = 4; return tx; }
  function disposeGroup(g) {
    while (g.children.length) {
      var o = g.children.pop();
      o.traverse(function (n) {
        if (n.geometry) n.geometry.dispose();
        if (n.material) { var ms = Array.isArray(n.material) ? n.material : [n.material]; ms.forEach(function (m) { if (m.map) m.map.dispose(); m.dispose(); }); }
      });
    }
  }

  // ---------------------------------------------------------------- pitch
  // All geometry is built from polylines in pitch coordinates (x,y metres) turned into flat ribbons.
  function ribbon(points, width, y, closed) {
    var n = points.length, pos = [], idx = [], half = width / 2;
    var segs = closed ? n : n - 1;
    for (var i = 0; i < segs; i++) {
      var p = points[i], q = points[(i + 1) % n];
      var dx = q[0] - p[0], dy = q[1] - p[1], len = Math.sqrt(dx * dx + dy * dy);
      if (len < 1e-9) continue;
      var nx = -dy / len * half, ny = dx / len * half;
      var base = pos.length / 3;
      // extend slightly so corners overlap
      var ex = dx / len * half * 0.5, ey = dy / len * half * 0.5;
      var ax = p[0] - ex, ay = p[1] - ey, bx = q[0] + ex, by = q[1] + ey;
      pos.push(ax + nx, y, ay + ny, ax - nx, y, ay - ny, bx + nx, y, by + ny, bx - nx, y, by - ny);
      idx.push(base, base + 1, base + 2, base + 2, base + 1, base + 3);
    }
    return { pos: pos, idx: idx };
  }
  function arcPoints(cx, cy, r, a0, a1, steps) {
    var out = [];
    for (var i = 0; i <= steps; i++) { var a = a0 + (a1 - a0) * i / steps; out.push([cx + r * Math.cos(a), cy + r * Math.sin(a)]); }
    return out;
  }
  function buildPitch(L, W) {
    disposeGroup(pitchGroup);
    var halfL = L / 2, halfW = W / 2;
    // run-off ground
    var ground = new THREE.Mesh(new THREE.PlaneGeometry(L + 120, W + 120), new THREE.MeshLambertMaterial({ color: 0x1d3a22 }));
    ground.rotation.x = -Math.PI / 2; ground.position.y = -0.06; pitchGroup.add(ground);
    // striped grass (14 stripes along x) on a canvas
    var gc = document.createElement('canvas'); gc.width = 1400; gc.height = 920;
    var g = gc.getContext('2d');
    for (var s = 0; s < 14; s++) { g.fillStyle = s % 2 ? '#2f7d3a' : '#348b40'; g.fillRect(s * 100, 0, 100, 920); }
    var grass = new THREE.Mesh(new THREE.PlaneGeometry(L, W), new THREE.MeshLambertMaterial({ map: canvasTexture(gc) }));
    grass.rotation.x = -Math.PI / 2; grass.position.y = 0; pitchGroup.add(grass);

    var polys = [];
    var lw = 0.12;
    function P(x, y) { return [x - halfL, y - halfW]; }   // pitch -> world (x,z)
    function poly(list, closed) { polys.push({ pts: list.map(function (p) { return P(p[0], p[1]); }), closed: !!closed }); }
    poly([[0, 0], [L, 0], [L, W], [0, W]], true);                       // touchlines + goal lines
    poly([[L / 2, 0], [L / 2, W]], false);                              // halfway line
    poly(arcPoints(L / 2, W / 2, 9.15, 0, 2 * Math.PI, 72), true);      // centre circle
    // penalty / goal areas (16.5 x 40.32, 5.5 x 18.32), penalty spot 11 m, penalty arc r 9.15
    var cy = W / 2;
    [[0, 1], [L, -1]].forEach(function (e) {
      var x0 = e[0], dir = e[1];
      poly([[x0, cy - 20.16], [x0 + dir * 16.5, cy - 20.16], [x0 + dir * 16.5, cy + 20.16], [x0, cy + 20.16]], false);
      poly([[x0, cy - 9.16], [x0 + dir * 5.5, cy - 9.16], [x0 + dir * 5.5, cy + 9.16], [x0, cy + 9.16]], false);
      var th = Math.acos((16.5 - 11) / 9.15);
      var spotX = x0 + dir * 11;
      var a0 = dir > 0 ? -th : Math.PI - th, a1 = dir > 0 ? th : Math.PI + th;
      poly(arcPoints(spotX, cy, 9.15, a0, a1, 24), false);
    });
    // corner arcs r = 1 m
    poly(arcPoints(0, 0, 1, 0, Math.PI / 2, 8), false);
    poly(arcPoints(L, 0, 1, Math.PI / 2, Math.PI, 8), false);
    poly(arcPoints(L, W, 1, Math.PI, 1.5 * Math.PI, 8), false);
    poly(arcPoints(0, W, 1, 1.5 * Math.PI, 2 * Math.PI, 8), false);

    var positions = [], indices = [];
    function addRibbon(pts, closed, width) {
      var r = ribbon(pts, width, 0.03, closed), base = positions.length / 3;
      for (var i = 0; i < r.pos.length; i++) positions.push(r.pos[i]);
      for (var j = 0; j < r.idx.length; j++) indices.push(r.idx[j] + base);
    }
    polys.forEach(function (p) { addRibbon(p.pts, p.closed, lw); });
    // spots as small discs
    [[L / 2, W / 2], [11, W / 2], [L - 11, W / 2]].forEach(function (s) { addRibbon(arcPoints(s[0] - halfL, s[1] - halfW, 0.1, 0, 2 * Math.PI, 12), true, 0.2); });
    var lg = new THREE.BufferGeometry();
    lg.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
    lg.setIndex(indices);
    var lines = new THREE.Mesh(lg, new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2 }));
    pitchGroup.add(lines);

    // goals (7.32 m wide, 2.44 m high, 2 m deep) with a light net
    [[0, -1], [L, 1]].forEach(function (e) {
      var gx = e[0] - halfL, dir = e[1];
      var post = new THREE.MeshLambertMaterial({ color: 0xf5f5f5 });
      var gw = 7.32, gh = 2.44, gd = 2.0, zl = -gw / 2, zr = gw / 2;
      function bar(x0, y0, z0, x1, y1, z1, r) {
        var a = new THREE.Vector3(x0, y0, z0), b = new THREE.Vector3(x1, y1, z1), d = new THREE.Vector3().subVectors(b, a);
        var m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, d.length(), 8), post);
        m.position.copy(a).addScaledVector(d, 0.5);
        m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.clone().normalize());
        pitchGroup.add(m);
      }
      bar(gx, 0, zl, gx, gh, zl, 0.06); bar(gx, 0, zr, gx, gh, zr, 0.06); bar(gx, gh, zl, gx, gh, zr, 0.06);
      var bx = gx + dir * gd;
      bar(bx, 0, zl, bx, 0, zr, 0.03); bar(bx, gh * 0.6, zl, bx, gh * 0.6, zr, 0.03);
      bar(gx, gh, zl, bx, gh * 0.6, zl, 0.03); bar(gx, gh, zr, bx, gh * 0.6, zr, 0.03);
      var nv = [];
      for (var zz = zl; zz <= zr + 1e-6; zz += 0.61) { nv.push(bx, 0, zz, bx, gh * 0.6, zz); nv.push(gx, gh, zz, bx, gh * 0.6, zz); }
      for (var hh = 0; hh <= gh * 0.6 + 1e-6; hh += 0.61) nv.push(bx, hh, zl, bx, hh, zr);
      for (var xx = 0; xx <= gd + 1e-6; xx += 0.61) { nv.push(gx + dir * xx, gh - (gh * 0.4) * (xx / gd), zl, gx + dir * xx, gh - (gh * 0.4) * (xx / gd), zr); }
      var ng = new THREE.BufferGeometry(); ng.setAttribute('position', new THREE.Float32BufferAttribute(nv, 3));
      pitchGroup.add(new THREE.LineSegments(ng, new THREE.LineBasicMaterial({ color: 0xffffff, transparent: true, opacity: 0.25 })));
    });
    state.pitch.L = L; state.pitch.W = W;
    // heat overlay plane (texture assigned later)
    heatMesh = new THREE.Mesh(new THREE.PlaneGeometry(L, W), new THREE.MeshBasicMaterial({ transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 }));
    heatMesh.rotation.x = -Math.PI / 2; heatMesh.position.y = 0.02; heatMesh.visible = false; heatMesh.renderOrder = 1;
    pitchGroup.add(heatMesh);
  }

  // ---------------------------------------------------------------- orbit camera (own implementation, no addons)
  var cam = { theta: 0, phi: 1.1, r: 95, target: new THREE.Vector3(0, 0, 0), tween: null };
  var PRESETS = {
    broadcast: function (L) { return { theta: 0, phi: 1.12, r: L * 0.8, target: new THREE.Vector3(0, 0, 0) }; },
    behind: function (L) { return { theta: -Math.PI / 2, phi: 1.32, r: L * 0.62, target: new THREE.Vector3(-L * 0.18, 0, 0) }; },
    top: function (L) { return { theta: 0, phi: 0.012, r: L * 1.02, target: new THREE.Vector3(0, 0, 0) }; }
  };
  function applyCam() {
    var sp = Math.sin(cam.phi);
    camera.position.set(cam.target.x + cam.r * sp * Math.sin(cam.theta), cam.target.y + cam.r * Math.cos(cam.phi), cam.target.z + cam.r * sp * Math.cos(cam.theta));
    camera.up.set(0, 1, 0);
    camera.lookAt(cam.target);
    invalidate();
  }
  function setPreset(name, instant) {
    var p = PRESETS[name](state.pitch.L);
    if (instant) { cam.theta = p.theta; cam.phi = p.phi; cam.r = p.r; cam.target.copy(p.target); cam.tween = null; applyCam(); return; }
    var dth = p.theta - cam.theta; while (dth > Math.PI) dth -= 2 * Math.PI; while (dth < -Math.PI) dth += 2 * Math.PI;
    cam.tween = { t0: performance.now(), dur: 650, from: { theta: cam.theta, phi: cam.phi, r: cam.r, target: cam.target.clone() }, dth: dth, to: p };
  }
  function stepTween(now) {
    if (!cam.tween) return;
    var tw = cam.tween, k = clamp((now - tw.t0) / tw.dur, 0, 1), e = k < 0.5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
    cam.theta = tw.from.theta + tw.dth * e; cam.phi = tw.from.phi + (tw.to.phi - tw.from.phi) * e; cam.r = tw.from.r + (tw.to.r - tw.from.r) * e;
    cam.target.lerpVectors(tw.from.target, tw.to.target, e);
    applyCam();
    if (k >= 1) cam.tween = null;
  }
  (function setupPointer() {
    var ptrs = {}, lastPinch = 0;
    canvas.addEventListener('contextmenu', function (e) { e.preventDefault(); });
    canvas.addEventListener('pointerdown', function (e) {
      canvas.setPointerCapture(e.pointerId); cam.tween = null;
      ptrs[e.pointerId] = { x: e.clientX, y: e.clientY, btn: e.button, shift: e.shiftKey };
      lastPinch = 0;
    });
    canvas.addEventListener('pointerup', function (e) { delete ptrs[e.pointerId]; lastPinch = 0; });
    canvas.addEventListener('pointercancel', function (e) { delete ptrs[e.pointerId]; lastPinch = 0; });
    canvas.addEventListener('pointermove', function (e) {
      var p = ptrs[e.pointerId]; if (!p) return;
      var dx = e.clientX - p.x, dy = e.clientY - p.y; p.x = e.clientX; p.y = e.clientY;
      var ids = Object.keys(ptrs);
      if (ids.length >= 2) {
        var a = ptrs[ids[0]], b = ptrs[ids[1]], d = Math.hypot(a.x - b.x, a.y - b.y);
        if (lastPinch > 0) cam.r = clamp(cam.r * lastPinch / d, 4, 500);
        lastPinch = d; applyCam(); return;
      }
      if (p.btn === 2 || p.shift || p.btn === 1) {
        var right = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 0);
        var fwd = new THREE.Vector3(-right.z, 0, right.x); // ground-plane vector at 90 degrees to right, pointing away from the camera when looking down -z
        var k = cam.r * 0.0016;
        cam.target.addScaledVector(right, -dx * k).addScaledVector(fwd, dy * k * -1);
      } else {
        cam.theta -= dx * 0.006; cam.phi = clamp(cam.phi - dy * 0.006, 0.012, Math.PI / 2 - 0.02);
      }
      applyCam();
    });
    canvas.addEventListener('wheel', function (e) { e.preventDefault(); cam.tween = null; cam.r = clamp(cam.r * Math.exp(e.deltaY * 0.001), 4, 500); applyCam(); }, { passive: false });
  })();
  function resize() {
    var stage = $('stage'), w = Math.max(10, stage.clientWidth), h = Math.max(10, stage.clientHeight);
    renderer.setSize(w, h, false); camera.aspect = w / h; camera.updateProjectionMatrix(); invalidate();
  }
  window.addEventListener('resize', resize);

  // ---------------------------------------------------------------- data model
  function normRole(r) {
    r = String(r == null ? '' : r).toLowerCase();
    if (r === 'goalkeeper' || r === 'gk' || r === 'keeper') return 'goalkeeper';
    if (r === 'referee' || r === 'ref') return 'referee';
    if (r === 'player') return 'player';
    return 'other';
  }
  function normTeam(tm) { tm = String(tm == null ? '' : tm).toLowerCase(); return (tm === 'a' || tm === 'b') ? tm : null; }

  function buildModel(raw) {
    var skipped = 0;
    if (!raw || !Array.isArray(raw.frames) || raw.frames.length === 0) throw new Error('err_frames');
    var fps = raw.fps;
    if (!isNum(fps) || fps <= 0 || fps > 1000) throw new Error('err_fps');
    var frames = raw.frames.filter(function (fr) { if (fr && isNum(fr.f)) return true; skipped++; return false; });
    if (!frames.length) throw new Error('err_frames');
    var f0 = Infinity, f1 = -Infinity;
    frames.forEach(function (fr) { if (fr.f < f0) f0 = fr.f; if (fr.f > f1) f1 = fr.f; });
    f0 = Math.floor(f0); f1 = Math.floor(f1);
    var N = f1 - f0 + 1;
    if (N > 500000) throw new Error('err_big');
    // typical spacing between data frames (stride); gaps up to about one stride are bridged when drawing
    var fs = frames.map(function (fr) { return Math.floor(fr.f); }).sort(function (a, b) { return a - b; }), diffs = [];
    for (var di = 1; di < fs.length; di++) if (fs[di] > fs[di - 1]) diffs.push(fs[di] - fs[di - 1]);
    diffs.sort(function (a, b) { return a - b; });
    var stride = diffs.length ? Math.max(1, diffs[diffs.length >> 1]) : 1;

    var players = [], byKey = {};
    var hasBall = false;
    var bx = null, by = null, bz = null;
    function ensureBall() { if (!bx) { bx = new Float32Array(N).fill(NaN); by = new Float32Array(N).fill(NaN); bz = new Float32Array(N).fill(NaN); } }
    frames.forEach(function (fr) {
      var n = Math.floor(fr.f) - f0;
      var list = Array.isArray(fr.players) ? fr.players : [];
      list.forEach(function (p) {
        if (!p || (!isNum(p.id) && typeof p.id !== 'string')) { skipped++; return; }
        var team = normTeam(p.team);
        var key = (team || '?') + ':' + p.id;
        var pl = byKey[key];
        if (!pl) {
          pl = byKey[key] = { key: key, id: p.id, team: team, role: normRole(p.role), label: (p.label != null && p.label !== '') ? String(p.label) : String(p.id),
            xs: new Float32Array(N).fill(NaN), ys: new Float32Array(N).fill(NaN) };
          players.push(pl);
        }
        if (isNum(p.x) && isNum(p.y)) { pl.xs[n] = p.x; pl.ys[n] = p.y; }   // missing x/y stays NaN = UNKNOWN
      });
      if (fr.ball && typeof fr.ball === 'object') {
        hasBall = true; ensureBall();
        if (isNum(fr.ball.x) && isNum(fr.ball.y)) { bx[n] = fr.ball.x; by[n] = fr.ball.y; if (isNum(fr.ball.z)) bz[n] = fr.ball.z; }
      }
    });
    if (Array.isArray(raw.ball)) {   // optional top-level ball array: [{f,x,y,z?}]
      raw.ball.forEach(function (b) {
        if (!b || !isNum(b.f)) return;
        var n = Math.floor(b.f) - f0; if (n < 0 || n >= N) return;
        hasBall = true; ensureBall();
        if (isNum(b.x) && isNum(b.y)) { bx[n] = b.x; by[n] = b.y; if (isNum(b.z)) bz[n] = b.z; }
      });
    }
    var anyBall = false;
    if (hasBall) { for (var i = 0; i < N; i++) if (!isNaN(bx[i])) { anyBall = true; break; } }

    players.sort(function (a, b) { return (a.team || 'z').localeCompare(b.team || 'z') || (typeof a.id === 'number' && typeof b.id === 'number' ? a.id - b.id : String(a.id).localeCompare(String(b.id))); });

    var events = [];
    if (Array.isArray(raw.events)) raw.events.forEach(function (e) { if (e && isNum(e.f)) events.push(e); else skipped++; });

    var pitch = { L: 105, W: 68, status: 'unknown' };
    if (raw.pitch && isNum(raw.pitch.length) && isNum(raw.pitch.width) && raw.pitch.length > 20 && raw.pitch.width > 20) {
      pitch = { L: raw.pitch.length, W: raw.pitch.width, status: raw.pitch.status === 'confirmed' ? 'confirmed' : 'assumed' };
    }
    var tcol = function (k) { return raw.teams && raw.teams[k] ? parseColor(raw.teams[k].color) : null; };
    var colors = { a: tcol('a'), b: tcol('b'), ref: tcol('none'), other: tcol('unknown') };
    var farGoal = (raw.far_goal === 'G1' || raw.far_goal === 'G2') ? raw.far_goal : '';
    var teams = { a: { name: (raw.teams && raw.teams.a && raw.teams.a.name) || '' }, b: { name: (raw.teams && raw.teams.b && raw.teams.b.name) || '' } };
    var model = { fps: fps, f0: f0, N: N, players: players, hasBall: anyBall, bx: bx, by: by, bz: bz, events: events, pitch: pitch, teams: teams,
      source: typeof raw.source === 'string' ? raw.source : '', skipped: skipped,
      colors: colors, farGoal: farGoal, stride: stride, large: N > 100000 };
    computeDerived(model);
    return model;
  }

  // smoothed series, cumulative distance, per-frame team shape, possession
  function computeDerived(m) {
    var N = m.N, win = Math.max(1, Math.round(m.fps * 1.0)), half = win >> 1;
    m.players.forEach(function (p) {
      var sx = new Float64Array(N + 1), sy = new Float64Array(N + 1), sc = new Int32Array(N + 1);
      for (var i = 0; i < N; i++) {
        var ok = !isNaN(p.xs[i]);
        sx[i + 1] = sx[i] + (ok ? p.xs[i] : 0); sy[i + 1] = sy[i] + (ok ? p.ys[i] : 0); sc[i + 1] = sc[i] + (ok ? 1 : 0);
      }
      var cum = new Float32Array(N), total = 0, px = NaN, py = NaN, pn = -1;
      var maxGap = Math.max(m.stride, Math.round(0.5 * m.fps));   // short gaps (sparse frames or a brief dropout) do not reset the distance
      for (var n = 0; n < N; n++) {
        if (!isNaN(p.xs[n])) {
          var lo = Math.max(0, n - half), hi = Math.min(N, n + half + 1), c = sc[hi] - sc[lo];
          var cx = (sx[hi] - sx[lo]) / c, cy = (sy[hi] - sy[lo]) / c;
          if (pn >= 0 && n - pn <= maxGap) {
            var d = Math.hypot(cx - px, cy - py);
            if (d <= 12 * (n - pn) / m.fps) total += d;   // speed guard: 12 m/s
          }
          px = cx; py = cy; pn = n;
        }
        cum[n] = total;
      }
      p.cumM = cum; p.totalKm = total / 1000;
    });
    // per-frame team shape (outfield players only; needs >= 3 located)
    m.shape = {};
    ['a', 'b'].forEach(function (tm) {
      var cxA = new Float32Array(m.N).fill(NaN), cyA = new Float32Array(m.N).fill(NaN), wA = new Float32Array(m.N).fill(NaN), lA = new Float32Array(m.N).fill(NaN);
      var list = m.players.filter(function (p) { return p.team === tm && p.role === 'player'; });
      var sc = 0, sw = 0, sl = 0, sx = 0, sy = 0;
      for (var n = 0; n < m.N; n++) {
        var cnt = 0, x = 0, y = 0, minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
        for (var k = 0; k < list.length; k++) {
          var px = list[k].xs[n]; if (isNaN(px)) continue; var py = list[k].ys[n];
          cnt++; x += px; y += py; if (px < minX) minX = px; if (px > maxX) maxX = px; if (py < minY) minY = py; if (py > maxY) maxY = py;
        }
        if (cnt >= 3) { cxA[n] = x / cnt; cyA[n] = y / cnt; wA[n] = maxY - minY; lA[n] = maxX - minX; sc++; sx += cxA[n]; sy += cyA[n]; sw += wA[n]; sl += lA[n]; }
      }
      m.shape[tm] = { cx: cxA, cy: cyA, w: wA, l: lA, avgX: sc ? sx / sc : NaN, avgY: sc ? sy / sc : NaN, avgW: sc ? sw / sc : NaN, avgL: sc ? sl / sc : NaN, frames: sc };
    });
    // possession: nearest located player (team a/b, not referee) within 2.5 m of a located ball
    m.poss = null;
    if (m.hasBall) {
      var pa = new Int32Array(m.N + 1), pb = new Int32Array(m.N + 1), cand = m.players.filter(function (p) { return p.team && p.role !== 'referee'; });
      for (var n2 = 0; n2 < m.N; n2++) {
        var a = 0, b = 0;
        if (!isNaN(m.bx[n2]) && (isNaN(m.bz[n2]) || m.bz[n2] <= 3)) {
          var best = 2.5, who = null;
          for (var q = 0; q < cand.length; q++) {
            var cx2 = cand[q].xs[n2]; if (isNaN(cx2)) continue;
            var dd = Math.hypot(cx2 - m.bx[n2], cand[q].ys[n2] - m.by[n2]);
            if (dd < best) { best = dd; who = cand[q].team; }
          }
          if (who === 'a') a = 1; else if (who === 'b') b = 1;
        }
        pa[n2 + 1] = pa[n2] + a; pb[n2 + 1] = pb[n2] + b;
      }
      m.poss = { a: pa, b: pb };
    }
  }

  // ---------------------------------------------------------------- scene objects for a model
  var playerObjs = [];       // { pl, group, body, ring, sprite, trail }
  var labelsVisible = true;
  var shapeObjs = {};
  var arrowObjs = [];

  function makeLabelSprite(text) {
    var c = document.createElement('canvas'); c.width = 128; c.height = 64;
    var g = c.getContext('2d');
    g.fillStyle = 'rgba(10,14,18,0.78)';
    g.beginPath(); if (g.roundRect) g.roundRect(4, 8, 120, 48, 10); else g.rect(4, 8, 120, 48); g.fill();
    g.fillStyle = '#ffffff'; g.font = 'bold 34px "Segoe UI", "Leelawadee UI", sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
    var s = String(text); if (s.length > 5) s = s.slice(0, 5);
    g.fillText(s, 64, 33);
    var sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: canvasTexture(c), transparent: true, depthTest: false }));
    sp.scale.set(3.0, 1.5, 1); sp.position.y = 2.6; sp.renderOrder = 5;
    return sp;
  }
  function colourFor(pl) {
    if (pl.role === 'goalkeeper') return COL.gk;
    if (pl.role === 'referee') return refColor();
    if (pl.role === 'player' && (pl.team === 'a' || pl.team === 'b')) return teamColor(pl.team);
    return otherColor();
  }
  function hullColorOf(tm) { var c = state.model && state.model.colors[tm]; return c != null ? c : HULL_COL[tm]; }
  var MAX_TRAIL_PTS = 160;
  function buildEntities(m) {
    disposeGroup(playerGroup); disposeGroup(trailGroup); disposeGroup(shapeGroup); disposeGroup(arrowGroup);
    playerObjs = []; shapeObjs = {}; arrowObjs = [];
    var capGeo = new THREE.CapsuleGeometry(0.3, 1.2, 4, 12);
    var ringGeo = new THREE.RingGeometry(0.55, 0.78, 24); ringGeo.rotateX(-Math.PI / 2);
    m.players.forEach(function (pl) {
      var group = new THREE.Group(); group.visible = false;
      var body = new THREE.Mesh(capGeo, new THREE.MeshLambertMaterial({ color: colourFor(pl) }));
      body.position.y = 0.9; group.add(body);
      var ring = null;
      if (pl.role !== 'referee') {
        var rc = (pl.team === 'a' || pl.team === 'b') ? teamColor(pl.team) : otherColor();
        ring = new THREE.Mesh(ringGeo, new THREE.MeshBasicMaterial({ color: rc, side: THREE.DoubleSide })); ring.position.y = 0.05; group.add(ring);
      }
      var sprite = makeLabelSprite(pl.label); sprite.visible = labelsVisible; group.add(sprite);
      playerGroup.add(group);
      // trail: line segments, preallocated
      var tg = new THREE.BufferGeometry();
      tg.setAttribute('position', new THREE.BufferAttribute(new Float32Array(MAX_TRAIL_PTS * 2 * 3), 3));
      tg.setDrawRange(0, 0);
      var tc = pl.role === 'goalkeeper' ? COL.gk : ((pl.team === 'a' || pl.team === 'b') ? teamColor(pl.team) : otherColor());
      var trail = new THREE.LineSegments(tg, new THREE.LineBasicMaterial({ color: tc, transparent: true, opacity: 0.85 }));
      trail.frustumCulled = false; trail.visible = false; trailGroup.add(trail);
      playerObjs.push({ pl: pl, group: group, trail: trail, sprite: sprite });
    });
    // ball
    ballMesh = null;
    if (m.hasBall) {
      ballMesh = new THREE.Mesh(new THREE.SphereGeometry(0.3, 16, 12), new THREE.MeshLambertMaterial({ color: 0xffffff, emissive: 0x555555 }));
      ballMesh.visible = false; playerGroup.add(ballMesh);
    }
    // team shape objects
    ['a', 'b'].forEach(function (tm) {
      var fill = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial({ color: hullColorOf(tm), transparent: true, opacity: 0.18, side: THREE.DoubleSide, depthWrite: false }));
      fill.geometry.setAttribute('position', new THREE.BufferAttribute(new Float32Array(3 * 3 * 40), 3));
      var outline = new THREE.LineLoop(new THREE.BufferGeometry(), new THREE.LineBasicMaterial({ color: hullColorOf(tm) }));
      outline.geometry.setAttribute('position', new THREE.BufferAttribute(new Float32Array(3 * 40), 3));
      var cen = new THREE.Mesh(new THREE.CylinderGeometry(0.9, 0.9, 0.12, 24), new THREE.MeshBasicMaterial({ color: hullColorOf(tm) }));
      var cenRing = new THREE.Mesh(new THREE.RingGeometry(1.0, 1.3, 24).rotateX(-Math.PI / 2), new THREE.MeshBasicMaterial({ color: 0x000000, side: THREE.DoubleSide }));
      cen.add(cenRing); cenRing.position.y = 0.01;
      [fill, outline, cen].forEach(function (o) { o.visible = false; o.frustumCulled = false; shapeGroup.add(o); });
      shapeObjs[tm] = { fill: fill, outline: outline, cen: cen };
    });
    // pass arrows (pre-built, shown by time window)
    if (m.events.length && m.events.length <= 6000) {
      m.events.forEach(function (ev, i) {
        if (String(ev.type).toLowerCase() !== 'pass') return;
        var pts = eventPoints(m, ev);
        if (!pts) return;
        var dir = new THREE.Vector3(pts.x1 - pts.x0, 0, pts.y1 - pts.y0), len = dir.length();
        if (len < 0.5) return;
        var team = normTeam(ev.team) || teamOfId(m, ev.from);
        var col = team === 'a' ? 0xffffff : (team === 'b' ? 0x6fa0ff : 0xcccccc);
        var arrow = new THREE.ArrowHelper(dir.clone().normalize(), new THREE.Vector3(pts.x0 - state.pitch.L / 2, 0.15, pts.y0 - state.pitch.W / 2), len, col, Math.min(2, len * 0.3), 0.8);
        arrow.visible = false; arrowGroup.add(arrow);
        arrowObjs.push({ f: Math.floor(ev.f) - m.f0, arrow: arrow, mat: [arrow.line.material, arrow.cone.material] });
      });
      arrowObjs.forEach(function (o) { o.mat.forEach(function (mt) { mt.transparent = true; }); });
    }
  }
  function teamOfId(m, id) {
    for (var i = 0; i < m.players.length; i++) if (m.players[i].id === id && m.players[i].team) return m.players[i].team;
    return null;
  }
  function playerAt(m, id, team, n) {
    for (var i = 0; i < m.players.length; i++) {
      var p = m.players[i];
      if (p.id === id && (!team || p.team === team) && n >= 0 && n < m.N && !isNaN(p.xs[n])) return [p.xs[n], p.ys[n]];
    }
    return null;
  }
  function eventPoints(m, ev) {
    var n = Math.floor(ev.f) - m.f0, team = normTeam(ev.team);
    var x0 = ev.x0, y0 = ev.y0, x1 = ev.x1, y1 = ev.y1;
    if (!(isNum(x0) && isNum(y0))) { var a = playerAt(m, ev.from, team, n); if (a) { x0 = a[0]; y0 = a[1]; } }
    if (!(isNum(x1) && isNum(y1))) { var b = playerAt(m, ev.to, team, n); if (b) { x1 = b[0]; y1 = b[1]; } }
    return (isNum(x0) && isNum(y0) && isNum(x1) && isNum(y1)) ? { x0: x0, y0: y0, x1: x1, y1: y1 } : null;
  }

  // ---------------------------------------------------------------- heatmap (KDE on a 1 m grid)
  var SIGMA = 2.5;
  function computeHeat(m, team) {
    var L = state.pitch.L, W = state.pitch.W, cols = Math.ceil(L), rows = Math.ceil(W);
    var grid = new Float32Array(cols * rows);
    var list = m.players.filter(function (p) { return p.team === team && p.role !== 'referee'; });
    var step = Math.max(1, Math.ceil(m.N / 8000)), R = Math.ceil(3 * SIGMA), inv = 1 / (2 * SIGMA * SIGMA);
    var wx = new Float64Array(2 * R + 2), wy = new Float64Array(2 * R + 2);
    var used = 0;
    for (var n = 0; n < m.N; n += step) {
      for (var k = 0; k < list.length; k++) {
        var x = list[k].xs[n]; if (isNaN(x)) continue; var y = list[k].ys[n];
        if (x < 0 || x >= L || y < 0 || y >= W) continue;
        var ci = Math.floor(x), rj = Math.floor(y);
        var i0 = Math.max(0, ci - R), i1 = Math.min(cols - 1, ci + R), j0 = Math.max(0, rj - R), j1 = Math.min(rows - 1, rj + R);
        for (var i = i0; i <= i1; i++) { var dx = i + 0.5 - x; wx[i - i0] = Math.exp(-dx * dx * inv); }
        for (var j = j0; j <= j1; j++) {
          var dy = j + 0.5 - y, w = Math.exp(-dy * dy * inv), base = j * cols;
          for (var ii = i0; ii <= i1; ii++) grid[base + ii] += w * wx[ii - i0];
        }
        used++;
      }
    }
    var max = 0; for (var q = 0; q < grid.length; q++) if (grid[q] > max) max = grid[q];
    return { grid: grid, cols: cols, rows: rows, max: max, used: used };
  }
  function heatColour(v, team) {   // v in 0..1 -> [r,g,b,a]
    if (v < 0.02) return [0, 0, 0, 0];
    var a = Math.min(0.78, 0.15 + v * 0.75);
    var stops = team === 'a'
      ? [[0, [255, 240, 120]], [0.5, [255, 150, 30]], [1, [220, 20, 20]]]
      : [[0, [120, 240, 255]], [0.5, [60, 130, 255]], [1, [120, 30, 220]]];
    var lo = stops[0], hi = stops[1];
    if (v > 0.5) { lo = stops[1]; hi = stops[2]; }
    var u = v <= 0.5 ? v / 0.5 : (v - 0.5) / 0.5;
    return [lo[1][0] + (hi[1][0] - lo[1][0]) * u, lo[1][1] + (hi[1][1] - lo[1][1]) * u, lo[1][2] + (hi[1][2] - lo[1][2]) * u, a * 255];
  }
  function updateHeat() {
    invalidate();
    var m = state.model; if (!m || !heatMesh) return;
    var tm = state.heatTeam;
    if (tm === 'off') { heatMesh.visible = false; return; }
    var h = state.heatCache[tm]; if (!h) h = state.heatCache[tm] = computeHeat(m, tm);
    if (!h.texture) {
      // render at 4 px per metre with bilinear interpolation between 1 m cell centres (smooth overlay)
      var UP = 4, bw = h.cols * UP, bh = h.rows * UP;
      var big = document.createElement('canvas'); big.width = bw; big.height = bh;
      var bg = big.getContext('2d'), img = bg.createImageData(bw, bh);
      for (var py = 0; py < bh; py++) {
        var gy = (py + 0.5) / UP - 0.5, j0 = Math.floor(gy), fy = gy - j0, j1 = Math.min(h.rows - 1, j0 + 1); j0 = Math.max(0, j0);
        for (var px = 0; px < bw; px++) {
          var gx = (px + 0.5) / UP - 0.5, i0 = Math.floor(gx), fx = gx - i0, i1 = Math.min(h.cols - 1, i0 + 1); i0 = Math.max(0, i0);
          var v = (h.grid[j0 * h.cols + i0] * (1 - fx) + h.grid[j0 * h.cols + i1] * fx) * (1 - fy) + (h.grid[j1 * h.cols + i0] * (1 - fx) + h.grid[j1 * h.cols + i1] * fx) * fy;
          var c = heatColour(h.max > 0 ? v / h.max : 0, tm), o = (py * bw + px) * 4;   // canvas row 0 = pitch y 0
          img.data[o] = c[0]; img.data[o + 1] = c[1]; img.data[o + 2] = c[2]; img.data[o + 3] = c[3];
        }
      }
      bg.putImageData(img, 0, 0);
      h.texture = canvasTexture(big);
    }
    // grid covers ceil(L) x ceil(W); the plane is L x W, so scale the texture to the covered fraction
    heatMesh.material.map = h.texture; heatMesh.material.needsUpdate = true;
    h.texture.repeat.set(state.pitch.L / h.cols, state.pitch.W / h.rows);
    h.texture.offset.set(0, 1 - state.pitch.W / h.rows);
    heatMesh.visible = true;
  }

  // ---------------------------------------------------------------- per-frame update
  // Position at fractional sample index `pos`. Linear interpolation between the nearest located samples on each side when they are
  // at most G samples apart (G = data stride, so sparse frames are bridged); otherwise the nearest located sample within half a sample;
  // otherwise null = UNKNOWN (not drawn).
  function sample(arrX, arrY, pos, N, G) {
    G = G || 1;
    var n0 = Math.floor(pos);
    if (n0 < 0 || n0 >= N) return null;
    var i = -1, j = -1, k;
    for (k = n0; k >= 0 && k > n0 - G; k--) if (!isNaN(arrX[k])) { i = k; break; }
    for (k = n0 + 1; k < N && k <= n0 + G; k++) if (!isNaN(arrX[k])) { j = k; break; }
    if (i >= 0 && j >= 0 && j - i <= G) { var f = (pos - i) / (j - i); return [arrX[i] + (arrX[j] - arrX[i]) * f, arrY[i] + (arrY[j] - arrY[i]) * f]; }
    if (i >= 0 && pos - i < 0.5) return [arrX[i], arrY[i]];
    if (j >= 0 && j - pos <= 0.5) return [arrX[j], arrY[j]];
    return null;   // UNKNOWN: not drawn
  }
  function hull(points) {
    var p = points.slice().sort(function (a, b) { return a[0] - b[0] || a[1] - b[1]; });
    if (p.length < 3) return p;
    function cross(o, a, b) { return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]); }
    var lo = [], up = [], i;
    for (i = 0; i < p.length; i++) { while (lo.length >= 2 && cross(lo[lo.length - 2], lo[lo.length - 1], p[i]) <= 0) lo.pop(); lo.push(p[i]); }
    for (i = p.length - 1; i >= 0; i--) { while (up.length >= 2 && cross(up[up.length - 2], up[up.length - 1], p[i]) <= 0) up.pop(); up.push(p[i]); }
    up.pop(); lo.pop();
    return lo.concat(up);
  }
  var liveShape = { a: null, b: null };
  function updateScene() {
    invalidate();
    var m = state.model; if (!m) return;
    var pos = clamp(state.pos, 0, m.N - 1), L = state.pitch.L, W = state.pitch.W;
    var hx = L / 2, hz = W / 2;
    var cur = { a: [], b: [] };
    playerObjs.forEach(function (o) {
      var s = sample(o.pl.xs, o.pl.ys, pos, m.N, m.stride);
      if (!s) { o.group.visible = false; return; }
      o.group.visible = true; o.group.position.set(s[0] - hx, 0, s[1] - hz);
      if (o.pl.team && o.pl.role === 'player') cur[o.pl.team].push(s);
    });
    // trails
    var trailsOn = $('opt-trails').checked, secs = +$('trail-secs').value;
    playerObjs.forEach(function (o) {
      o.trail.visible = trailsOn; if (!trailsOn) return;
      var span = Math.max(2, Math.round(secs * m.fps)), stepF = Math.max(1, span / (MAX_TRAIL_PTS - 2));
      var arr = o.trail.geometry.attributes.position.array, cnt = 0, prev = null;
      var head = sample(o.pl.xs, o.pl.ys, pos, m.N, m.stride);
      if (head) prev = [head[0] - hx, 0.08, head[1] - hz];
      for (var q = 1; q * stepF <= span && cnt < MAX_TRAIL_PTS - 1; q++) {
        var tp = pos - q * stepF; if (tp < 0) break;
        var sp = sample(o.pl.xs, o.pl.ys, tp, m.N, m.stride);
        if (!sp) { prev = null; continue; }   // gap longer than one stride: break the trail (UNKNOWN), never bridge it
        var cp = [sp[0] - hx, 0.08, sp[1] - hz];
        if (prev) { arr[cnt * 6] = prev[0]; arr[cnt * 6 + 1] = prev[1]; arr[cnt * 6 + 2] = prev[2]; arr[cnt * 6 + 3] = cp[0]; arr[cnt * 6 + 4] = cp[1]; arr[cnt * 6 + 5] = cp[2]; cnt++; }
        prev = cp;
      }
      o.trail.geometry.setDrawRange(0, cnt * 2); o.trail.geometry.attributes.position.needsUpdate = true;
    });
    // ball
    if (ballMesh) {
      var b = sample(m.bx, m.by, pos, m.N, m.stride);
      if (b) { var z = sample(m.bz, m.bz, pos, m.N, m.stride); ballMesh.visible = true; ballMesh.position.set(b[0] - hx, 0.3 + (z ? Math.max(0, z[0]) : 0), b[1] - hz); } else ballMesh.visible = false;
    }
    // pass arrows (last 3 s)
    var nowN = Math.floor(pos), winN = Math.round(3 * m.fps);
    arrowObjs.forEach(function (o) {
      var age = nowN - o.f, vis = age >= 0 && age <= winN;
      o.arrow.visible = vis;
      if (vis) { var op = 1 - age / winN * 0.8; o.mat.forEach(function (mt) { mt.opacity = op; }); }
    });
    // team shape
    var shapeOn = $('opt-shape').checked;
    ['a', 'b'].forEach(function (tm) {
      var so = shapeObjs[tm], pts = cur[tm]; liveShape[tm] = null;
      if (!so) return;
      if (!shapeOn || pts.length < 3) { so.fill.visible = so.outline.visible = so.cen.visible = false; if (pts.length >= 3) liveShape[tm] = shapeStats(pts); return; }
      var hp = hull(pts); liveShape[tm] = shapeStats(pts);
      if (hp.length < 3) { so.fill.visible = so.outline.visible = so.cen.visible = false; return; }
      var cx = liveShape[tm].cx, cy = liveShape[tm].cy;
      var fa = so.fill.geometry.attributes.position.array, oa = so.outline.geometry.attributes.position.array, k = Math.min(hp.length, 40);
      for (var i = 0; i < k; i++) {
        var p = hp[i], q = hp[(i + 1) % k];
        fa[i * 9] = cx - hx; fa[i * 9 + 1] = 0.05; fa[i * 9 + 2] = cy - hz;
        fa[i * 9 + 3] = p[0] - hx; fa[i * 9 + 4] = 0.05; fa[i * 9 + 5] = p[1] - hz;
        fa[i * 9 + 6] = q[0] - hx; fa[i * 9 + 7] = 0.05; fa[i * 9 + 8] = q[1] - hz;
        oa[i * 3] = p[0] - hx; oa[i * 3 + 1] = 0.07; oa[i * 3 + 2] = p[1] - hz;
      }
      so.fill.geometry.attributes.position.needsUpdate = true; so.fill.geometry.setDrawRange(0, k * 3);
      so.outline.geometry.attributes.position.needsUpdate = true; so.outline.geometry.setDrawRange(0, k);
      so.cen.position.set(cx - hx, 0.1, cy - hz);
      so.fill.visible = so.outline.visible = so.cen.visible = true;
    });
  }
  function shapeStats(pts) {
    var x = 0, y = 0, minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
    pts.forEach(function (p) { x += p[0]; y += p[1]; minX = Math.min(minX, p[0]); maxX = Math.max(maxX, p[0]); minY = Math.min(minY, p[1]); maxY = Math.max(maxY, p[1]); });
    return { cx: x / pts.length, cy: y / pts.length, w: maxY - minY, l: maxX - minX, n: pts.length };
  }

  // ---------------------------------------------------------------- panels
  function teamTitle(tm) {
    var nm = state.model && state.model.teams[tm].name;
    return (tm === 'a' ? t('team_a') : t('team_b')) + (nm ? ' - ' + nm : '');
  }
  function updatePanels(force) {
    var m = state.model; if (!m) return;
    var idx = Math.round(state.pos);
    $('timecode').textContent = fmtTime(idx / m.fps);
    $('frameinfo').textContent = t('frame') + ' ' + (m.f0 + idx);
    if ($('slider').value !== String(idx)) $('slider').value = idx;
    var now = performance.now();
    if (!force && now - state.lastPanel < 120) return;
    state.lastPanel = now;
    // possession bar
    var pe = $('possession');
    if (m.poss) {
      pe.hidden = false;
      var a = m.poss.a[idx + 1], b = m.poss.b[idx + 1], tot = a + b, ta = m.poss.a[m.N], tb = m.poss.b[m.N];
      $('poss-a').style.width = (tot ? 100 * a / tot : 50) + '%'; $('poss-b').style.width = (tot ? 100 * b / tot : 50) + '%';
      $('poss-a-num').textContent = tot ? (100 * a / tot).toFixed(0) + '%' : '-';
      $('poss-b-num').textContent = tot ? (100 * b / tot).toFixed(0) + '%' : '-';
      $('poss-a-num').title = $('poss-b-num').title = t('overall') + ': A ' + (ta + tb ? (100 * ta / (ta + tb)).toFixed(0) : '-') + '% / B ' + (ta + tb ? (100 * tb / (ta + tb)).toFixed(0) : '-') + '%';
    } else pe.hidden = true;
    // stats
    var html = '';
    ['a', 'b'].forEach(function (tm) {
      var sh = m.shape[tm], ls = liveShape[tm], mem = m.players.filter(function (p) { return p.team === tm; });
      if (!mem.length) return;
      html += '<div class="team-block"><h3><i class="dot" style="background:' + hex6(teamColor(tm)) + '"></i>' + esc(teamTitle(tm)) + '</h3>';
      html += '<div class="kv">' +
        '<span>' + t('avg_pos') + ' ' + t('overall') + '</span><span>' + (isNum(sh.avgX) ? fmt(sh.avgX, 1) + ', ' + fmt(sh.avgY, 1) : t('unknown')) + '</span>' +
        '<span>' + t('avg_pos') + ' ' + t('now') + '</span><span>' + (ls ? fmt(ls.cx, 1) + ', ' + fmt(ls.cy, 1) : t('unknown')) + '</span>' +
        '<span>' + t('team_width') + ' ' + t('overall') + ' / ' + t('now') + '</span><span>' + (isNum(sh.avgW) ? fmt(sh.avgW, 1) : t('unknown')) + ' / ' + (ls ? fmt(ls.w, 1) : t('unknown')) + '</span>' +
        '<span>' + t('team_length') + ' ' + t('overall') + ' / ' + t('now') + '</span><span>' + (isNum(sh.avgL) ? fmt(sh.avgL, 1) : t('unknown')) + ' / ' + (ls ? fmt(ls.l, 1) : t('unknown')) + '</span>' +
        '<span>' + t('located') + '</span><span>' + (ls ? ls.n : 0) + '</span></div>';
      html += '<table><thead><tr><th>' + t('col_player') + '</th><th>' + t('col_now') + '</th><th>' + t('col_total') + '</th></tr></thead><tbody>';
      mem.slice().sort(function (p, q) { return q.totalKm - p.totalKm; }).forEach(function (p) {
        html += '<tr><td>' + esc(p.label) + (p.label !== String(p.id) ? ' <span class="muted">#' + esc(p.id) + '</span>' : '') + (p.role === 'goalkeeper' ? ' GK' : '') + '</td><td>' + (p.cumM[idx] / 1000).toFixed(2) + '</td><td>' + p.totalKm.toFixed(2) + '</td></tr>';
      });
      html += '</tbody></table></div>';
    });
    html += '<div class="muted small-text">' + t('dist_title') + ': ' + t('dist_note') + '</div>';
    $('stats').innerHTML = html;
  }
  function refreshStatic() {
    var m = state.model;
    document.documentElement.lang = lang;
    document.title = t('title');
    document.querySelectorAll('[data-i18n]').forEach(function (el) { el.textContent = t(el.getAttribute('data-i18n')); });
    $('lang-toggle').textContent = t('lang_btn');
    $('heat-note').textContent = t('heat_note');
    var cA = teamColor('a'), cB = teamColor('b');   // legend honours teams.{a,b}.color (fallback white / blue)
    $('leg-dot-a').style.background = hex6(cA); $('leg-dot-b').style.background = hex6(cB);
    $('leg-dot-ref').style.background = hex6(refColor()); $('leg-dot-other').style.background = hex6(otherColor());
    $('poss-a').style.background = hex6(cA); $('poss-b').style.background = hex6(cB);
    $('leg-a').textContent = t('leg_a') + (m && m.teams.a.name ? ' - ' + m.teams.a.name : '');
    $('leg-b').textContent = t('leg_b') + (m && m.teams.b.name ? ' - ' + m.teams.b.name : '');
    var mi = $('meta-info'), dw = $('data-warn');
    mi.hidden = !(m && m.farGoal); if (m && m.farGoal) mi.textContent = t('far_goal') + ': ' + m.farGoal;
    dw.hidden = !(m && m.large); if (m && m.large) dw.textContent = t('warn_large').replace('{n}', m.N);
    $('btn-play').innerHTML = state.playing ? '&#10074;&#10074;' : '&#9654;';
    var ph = $('pitch-chip');
    if (m) {
      ph.hidden = false;
      var st = m.pitch.status; ph.className = 'chip ' + (st === 'confirmed' ? 'ok' : 'warn');
      ph.textContent = st === 'confirmed' ? t('pitch_confirmed') : (st === 'assumed' ? t('pitch_assumed') : t('pitch_unknown'));
      $('source-info').textContent = m.source ? t('source') + ': ' + m.source : '';
      $('source-info').title = m.source;
      var bn = $('ball-note');
      if (m.hasBall) {
        var passes = m.events.filter(function (e) { return String(e.type).toLowerCase() === 'pass'; }).length;
        bn.className = 'note ok';
        bn.textContent = t('ball_ok') + (m.events.length ? ' - ' + t('events_ok') + ': ' + m.events.length : '') + (passes ? ' (pass ' + passes + ')' : ' - ' + t('passes_no_events'));
      } else { bn.className = 'note'; bn.textContent = t('no_ball_full'); }
    } else {
      ph.hidden = true; $('ball-note').className = 'note'; $('ball-note').textContent = t('no_ball_full');
      setOverlay(t('load_prompt'), false);
    }
  }
  function setOverlay(msg, isErr) { var o = $('overlay-msg'); o.textContent = msg || ''; o.className = isErr ? 'error' : ''; }

  // ---------------------------------------------------------------- loading
  function loadData(raw) {
    var m;
    try { m = buildModel(raw); }
    catch (e) { setOverlay(I18N[lang][e.message] ? t(e.message) : String(e.message), true); return false; }
    Object.keys(state.heatCache).forEach(function (k) { if (state.heatCache[k].texture) state.heatCache[k].texture.dispose(); });
    if (heatMesh) heatMesh.material.map = null;
    state.model = m; state.heatCache = {}; state.pos = 0; state.playing = false;
    buildPitch(m.pitch.L, m.pitch.W);
    buildEntities(m);
    $('slider').max = m.N - 1; $('slider').value = 0;
    $('opt-heat').value = 'off'; state.heatTeam = 'off';
    setPreset('broadcast', true);
    setOverlay('', false);
    refreshStatic(); updateScene(); updatePanels(true);
    if (m.skipped) $('source-info').textContent += ' [' + t('skipped') + ': ' + m.skipped + ']';
    return true;
  }
  function loadFile(file) {
    if (!file) return;
    setOverlay(t('loading'), false);
    var rd = new FileReader();
    rd.onload = function () {
      var obj;
      try { obj = JSON.parse(rd.result); } catch (e) { setOverlay(t('err_json'), true); return; }
      setTimeout(function () { loadData(obj); }, 20);
    };
    rd.onerror = function () { setOverlay(t('err_json'), true); };
    rd.readAsText(file);
  }

  // ---------------------------------------------------------------- UI wiring
  function setPlaying(on) { state.playing = on && !!state.model; state.lastTick = performance.now(); $('btn-play').innerHTML = state.playing ? '&#10074;&#10074;' : '&#9654;'; }
  function seek(p) { if (!state.model) return; state.pos = clamp(p, 0, state.model.N - 1); updateScene(); updatePanels(true); }
  $('file-input').addEventListener('change', function (e) { loadFile(e.target.files[0]); e.target.value = ''; });
  $('btn-play').addEventListener('click', function () { if (state.model && state.pos >= state.model.N - 1) state.pos = 0; setPlaying(!state.playing); });
  $('btn-prev').addEventListener('click', function () { setPlaying(false); seek(Math.round(state.pos) - 1); });
  $('btn-next').addEventListener('click', function () { setPlaying(false); seek(Math.round(state.pos) + 1); });
  $('slider').addEventListener('input', function (e) { seek(+e.target.value); });
  $('speed').addEventListener('change', function (e) { state.speed = +e.target.value; });
  $('view-broadcast').addEventListener('click', function () { setPreset('broadcast'); });
  $('view-behind').addEventListener('click', function () { setPreset('behind'); });
  $('view-top').addEventListener('click', function () { setPreset('top'); });
  $('opt-trails').addEventListener('change', function () { updateScene(); });
  $('opt-shape').addEventListener('change', function () { updateScene(); });
  $('trail-secs').addEventListener('input', function (e) { $('trail-secs-out').textContent = e.target.value; updateScene(); });
  $('opt-labels').addEventListener('change', function (e) { labelsVisible = e.target.checked; playerObjs.forEach(function (o) { o.sprite.visible = labelsVisible; }); invalidate(); });
  $('opt-heat').addEventListener('change', function (e) {
    state.heatTeam = e.target.value;
    if (state.heatTeam !== 'off' && !state.heatCache[state.heatTeam]) { setOverlay(t('computing'), false); setTimeout(function () { updateHeat(); setOverlay('', false); }, 30); }
    else updateHeat();
  });
  $('lang-toggle').addEventListener('click', function () {
    lang = lang === 'th' ? 'en' : 'th';
    try { window.localStorage.setItem('sptb_viewer_lang', lang); } catch (e) { /* ignore */ }
    refreshStatic(); updatePanels(true);
  });
  window.addEventListener('keydown', function (e) {
    var tag = (e.target && e.target.tagName) || '', typ = e.target && e.target.type;
    if (tag === 'SELECT' || (tag === 'INPUT' && typ !== 'range' && typ !== 'checkbox')) return;
    if (e.code === 'Space' && tag === 'BUTTON') return;                       // the focused button handles Space itself
    if ((e.code === 'ArrowLeft' || e.code === 'ArrowRight') && tag === 'INPUT' && typ === 'range') return; // native slider keys
    if (e.code === 'Space') { e.preventDefault(); $('btn-play').click(); }
    else if (e.code === 'ArrowLeft') { e.preventDefault(); seek(state.pos - (e.shiftKey && state.model ? state.model.fps : 1)); }
    else if (e.code === 'ArrowRight') { e.preventDefault(); seek(state.pos + (e.shiftKey && state.model ? state.model.fps : 1)); }
  });
  // drag and drop
  var dz = $('dropzone'), dragDepth = 0;
  window.addEventListener('dragenter', function (e) { e.preventDefault(); dragDepth++; dz.hidden = false; });
  window.addEventListener('dragleave', function (e) { e.preventDefault(); if (--dragDepth <= 0) { dragDepth = 0; dz.hidden = true; } });
  window.addEventListener('dragover', function (e) { e.preventDefault(); });
  window.addEventListener('drop', function (e) { e.preventDefault(); dragDepth = 0; dz.hidden = true; if (e.dataTransfer && e.dataTransfer.files.length) loadFile(e.dataTransfer.files[0]); });

  // ---------------------------------------------------------------- main loop
  function frame(now) {
    requestAnimationFrame(frame);
    var m = state.model;
    if (state.playing && m) {
      var dt = Math.min(0.1, (now - state.lastTick) / 1000);
      state.pos += dt * state.speed * m.fps;
      if (state.pos >= m.N - 1) { state.pos = m.N - 1; setPlaying(false); }
      updateScene(); updatePanels(false);
    }
    state.lastTick = now;
    stepTween(now);
    if (dirty || state.playing || cam.tween) { renderer.render(scene, camera); dirty = false; }   // idle = no GPU work
  }

  // ---------------------------------------------------------------- boot
  buildPitch(105, 68);
  resize(); setPreset('broadcast', true);
  refreshStatic();
  requestAnimationFrame(frame);
  // optional: ?data=<url> works only when the page is served over http(s) (browsers block fetch on file://)
  try {
    var q = new URLSearchParams(window.location.search).get('data');
    if (q && /^https?:$/.test(window.location.protocol)) {
      setOverlay(t('loading'), false);
      fetch(q).then(function (r) { return r.json(); }).then(loadData).catch(function () { setOverlay(t('err_json'), true); });
    }
  } catch (e) { /* ignore */ }

  window.SPTBViewer = { sample: sample, loadData: loadData, state: state, buildModel: buildModel, seek: seek, setPlaying: setPlaying, setPreset: setPreset, THREE_REVISION: THREE.REVISION };
})();
