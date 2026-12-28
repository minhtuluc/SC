// SeaCombat Workbench — Zero-dependency SPA
const FACTIONS = ['eagle', 'dragon', 'bear', 'lion'];
const FACTION_LABEL = {
  eagle: 'Đại Bàng (Mỹ)',
  dragon: 'Rồng (Trung Quốc)',
  bear: 'Gấu Trắng (Nga)',
  lion: 'Sư Tử (Bắc Âu)'
};
const WEAPON_TYPES = ['ashm','sam','torpedo','asroc','owa_uav','ciws','laser_hel','hpm','railgun','main_gun','arm','aam','light_missile'];
const SEEKER_TYPES = ['arh','iir','dual','arm','acoustic','supercavitating','datalink_cec','beam','ballistic'];
const DOMAINS = ['surface','subsurface','air'];

let db = null;
let selWeaponId = null;
let selScenarioId = null;
let selPlatformId = null;
let selSensorId = null;
let scenarioOverrideActive = false;

// Replay viewer state
let replay = null;
let viewMode = 'truth';
let snapIdx = 0;
let playing = false;
let lastFrame = 0;
let accum = 0;
let zoom = 1.0, panX = 0, panY = 0, dragging = false, dragStart = null;

const $ = id => document.getElementById(id);

function toast(msg, kind = 'ok') {
  const el = $('toast');
  el.textContent = msg;
  el.className = `toast ${kind}`;
  clearTimeout(toast._t);
  toast._t = setTimeout(() => el.classList.add('hidden'), 4000);
}

async function api(path, method = 'GET', body = null) {
  const opts = { method, headers: {} };
  if (body !== null) {
    opts.headers['Content-Type'] = 'application/json';
    opts.body = JSON.stringify(body);
  }
  const res = await fetch(path, opts);
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error || `HTTP ${res.status}`);
  return data;
}

async function loadAllData() {
  db = await api('/api/data');
  $('dataPathBadge').textContent = db.data_dir.split(/[\\/]/).slice(-2).join('/');
  populateWeaponTypeFilter();
  refreshScenarioDropdown();
  if (!selWeaponId && db.weapons.length) selWeaponId = db.weapons[0].id;
  if (!selScenarioId && db.scenarios.length) selScenarioId = db.scenarios[0].id;
  if (!selPlatformId && db.platforms.length) selPlatformId = db.platforms[0].id;
  if (!selSensorId && db.sensors.length) selSensorId = db.sensors[0].id;
  renderWeaponsTab();
  renderScenariosTab();
  renderDoctrinesTab();
  renderConstantsTab();
  renderIncidentsTab();
  renderPlatformsTab();
  renderSensorsTab();
}

function populateWeaponTypeFilter() {
  const sel = $('wpFilterType');
  sel.innerHTML = `<option value="">Tất cả loại</option>` +
    WEAPON_TYPES.map(t => `<option value="${t}">${t}</option>`).join('');
}

function refreshScenarioDropdown() {
  const sel = $('simScenarioSelect');
  const cur = sel.value;
  sel.innerHTML = db.scenarios.map(s => `<option value="${esc(s.id)}">${esc(s.id)} — ${esc(s.team_a.name)} vs ${esc(s.team_b.name)}</option>`).join('');
  if (cur && db.scenarios.some(s => s.id === cur)) sel.value = cur;
}

function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
function fmtTime(s) { const m = Math.floor(s/60), sec = Math.floor(s%60); return `${String(m).padStart(2,'0')}:${String(sec).padStart(2,'0')}`; }

// ---------------- TABS ----------------
document.querySelectorAll('#mainTabs .tab').forEach(btn => {
  btn.addEventListener('click', () => {
    document.querySelectorAll('#mainTabs .tab').forEach(b => b.classList.remove('active'));
    document.querySelectorAll('main > .panel').forEach(p => p.classList.remove('active'));
    btn.classList.add('active');
    $(`tab-${btn.dataset.tab}`).classList.add('active');
    if (btn.dataset.tab === 'sim') resizeSimCanvas();
    if (btn.dataset.tab === 'scenarios') drawScenarioPreview();
  });
});

document.querySelectorAll('.subtab').forEach(btn => {
  btn.addEventListener('click', () => {
    document.querySelectorAll('.subtab').forEach(b => b.classList.remove('active'));
    document.querySelectorAll('.subpanel').forEach(p => p.classList.remove('active'));
    btn.classList.add('active');
    $(`sub-${btn.dataset.sub}`).classList.add('active');
  });
});

$('btnReload').addEventListener('click', async () => {
  try {
    const r = await api('/api/data/reload', 'POST');
    db = r.data; scenarioOverrideActive = false; $('overrideBadge').classList.add('hidden');
    loadAllData();
    toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'err'); }
});

$('btnBackup').addEventListener('click', async () => {
  try {
    const r = await api('/api/data/backup', 'POST');
    toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'err'); }
});

// ---------------- TAB 1: SIM & REPLAY ----------------
$('btnRandSeed').addEventListener('click', () => { $('simSeed').value = Math.floor(Math.random() * 99999) + 1; });

$('btnRunSingle').addEventListener('click', async () => {
  try {
    const scId = $('simScenarioSelect').value;
    const body = { seed: Number($('simSeed').value) || 42, replay_interval_s: 1.0 };
    if (scenarioOverrideActive) body.scenario_override = getCurrentScenario();
    else body.scenario_id = scId;

    $('btnRunSingle').disabled = true;
    const r = await api('/api/sim/run', 'POST', body);
    replay = r.replay;
    snapIdx = 0; playing = true; lastFrame = performance.now(); accum = 0; zoom = 1; panX = 0; panY = 0;
    $('btnPlay').textContent = 'Pause';
    $('scrubber').max = Math.max(0, replay.snapshots.length - 1);
    $('scrubber').value = 0;
    $('simMeta').textContent = `${replay.scenario_id} | seed=${replay.seed} | Thắng: ${replay.winner} @ ${fmtTime(replay.duration_s)} (${r.elapsed_ms}ms, ${r.realtime_mult}x RT)`;
    renderSingleResults(r.report, r.elapsed_ms, r.realtime_mult);
    drawSim(); updateLiveSidebar();
  } catch (e) { toast(e.message, 'err'); }
  finally { $('btnRunSingle').disabled = false; }
});

$('btnRunBatch').addEventListener('click', async () => {
  try {
    const scId = $('simScenarioSelect').value;
    const body = { runs: Number($('simRuns').value) || 50, base_seed: Number($('simSeed').value) || 1 };
    if (scenarioOverrideActive) body.scenario_override = getCurrentScenario();
    else body.scenario_id = scId;

    $('btnRunBatch').disabled = true;
    toast(`Đang chạy ${body.runs} trận Monte Carlo...`, 'ok');
    const r = await api('/api/sim/batch', 'POST', body);
    renderBatchResults(r);
    toast(`Hoàn tất ${r.runs} trận trong ${r.elapsed_ms} ms (${r.realtime_mult}x RT)!`, 'ok');
  } catch (e) { toast(e.message, 'err'); }
  finally { $('btnRunBatch').disabled = false; }
});

$('simScenarioSelect').addEventListener('change', () => {
  scenarioOverrideActive = false;
  $('overrideBadge').classList.add('hidden');
});

function renderSingleResults(rep, elapsedMs, rtMult) {
  $('resultsPanel').classList.remove('hidden');
  $('winBarWrap').classList.add('hidden');
  $('resultsTitle').textContent = `Báo cáo 1 trận: ${rep.scenario_id} (seed=${rep.seed}) — Thắng: ${rep.winner} (${rep.end_reason})`;
  $('resultsSpeed').textContent = `${elapsedMs} ms · ${rtMult}x RT`;
  const incEntries = Object.entries(rep.incidents_triggered || {});
  const incSummary = incEntries.length ? incEntries.map(([k,v]) => `${k}:${v}`).join(' · ') : 'Không có';
  $('kpiRow').innerHTML = `
    <div class="kpi">Thời lượng<b>${fmtTime(rep.duration_s)}</b></div>
    <div class="kpi">1st Detect A/B<b>${rep.first_detection_team_as}s / ${rep.first_detection_team_bs}s</b></div>
    <div class="kpi">Ammo Burn A/B<b>${rep.total_ammo_cost_team_a} / ${rep.total_ammo_cost_team_b}</b></div>
    <div class="kpi">AI Sanity<b>${rep.ai_sanity.passed_all ? 'PASS' : 'WARN'} (SAM:${rep.ai_sanity.wasted_expensive_sam_vs_drone_pct}% · OK:${rep.ai_sanity.overkill_vs_mission_kill_pct}%)</b></div>
    <div class="kpi">Sự cố<b>${esc(incSummary)}</b></div>
  `;
  $('tblUnits').innerHTML = `<thead><tr><th>Team</th><th>Callsign</th><th>Platform</th><th>Status</th><th>Hull%</th><th>Dmg</th><th>K</th><th>Fired</th><th>Int</th><th>AmmoCost</th><th>Bat%</th></tr></thead><tbody>` +
    rep.units.map(u => `<tr>
      <td class="${u.team==='TeamA'?'team-a':'team-b'}">${u.team==='TeamA'?'A':'B'}</td>
      <td class="left">${esc(u.callsign)}</td>
      <td class="left">${esc(u.platform_id)}</td>
      <td class="left">${esc(u.outcome)}</td>
      <td>${u.hull_pct.toFixed(1)}</td>
      <td>${u.damage_dealt.toFixed(0)}</td>
      <td>${u.kills}</td>
      <td>${u.shots_fired}</td>
      <td>${u.intercepts_scored}</td>
      <td>${u.ammo_cost_burned.toFixed(1)}</td>
      <td>${u.battery_pct.toFixed(0)}</td>
    </tr>`).join('') + `</tbody>`;
  renderWeaponTable('tblWeaponsA', rep.weapons_team_a, false);
  renderWeaponTable('tblWeaponsB', rep.weapons_team_b, false);
}

function renderBatchResults(b) {
  $('resultsPanel').classList.remove('hidden');
  $('winBarWrap').classList.remove('hidden');
  $('resultsTitle').textContent = `Tổng hợp Batch: ${b.scenario_id} (${b.runs} trận)`;
  $('resultsSpeed').textContent = `${b.elapsed_ms} ms · ${b.sims_per_s} sims/s · ${b.realtime_mult}x RT`;
  $('barA').style.width = `${b.win_a_pct}%`;
  $('barD').style.width = `${b.draw_pct}%`;
  $('barB').style.width = `${b.win_b_pct}%`;
  $('winBarLabels').innerHTML = `
    <span class="team-a">${esc(b.team_a_name)}: ${b.win_a}/${b.runs} (${b.win_a_pct}%)</span>
    <span class="muted">Hòa: ${b.draw} (${b.draw_pct}%)</span>
    <span class="team-b">${esc(b.team_b_name)}: ${b.win_b}/${b.runs} (${b.win_b_pct}%)</span>
  `;
  const incTotals = Object.entries(b.incidents_total || {}).sort((a,c) => c[1]-a[1]);
  const incChip = incTotals.length ? incTotals.slice(0,5).map(([k,v]) => `${k}:${v}`).join(' · ') : 'Không có';
  $('kpiRow').innerHTML = `
    <div class="kpi">Thời lượng TB<b>${fmtTime(b.avg_duration_s)}</b></div>
    <div class="kpi">1st Detect A/B<b>${b.avg_first_detect_a_s}s / ${b.avg_first_detect_b_s}s</b></div>
    <div class="kpi">Ammo Burn TB A/B<b>${b.avg_ammo_cost_a} / ${b.avg_ammo_cost_b}</b></div>
    <div class="kpi">AI Sanity<b>SAM:${b.ai_sanity.wasted_sam_pct}% · OK:${b.ai_sanity.overkill_pct}% · SSK:${b.ai_sanity.undet_ssk_fast_pct}%</b></div>
    <div class="kpi">Sự cố/${b.runs} trận<b>${esc(incChip)}</b></div>
  `;
  $('tblUnits').innerHTML = `<thead><tr><th>Team</th><th>Callsign</th><th>Platform</th><th>Surv%</th><th>MK%</th><th>Sunk%</th><th>AvgDmg</th><th>AvgK</th><th>AvgInt</th><th>AvgAmmo</th></tr></thead><tbody>` +
    b.units.map(u => `<tr>
      <td class="${u.team==='TeamA'?'team-a':'team-b'}">${u.team==='TeamA'?'A':'B'}</td>
      <td class="left">${esc(u.callsign)}</td>
      <td class="left">${esc(u.platform_id)}</td>
      <td>${u.surv_pct.toFixed(1)}</td>
      <td>${u.mkill_pct.toFixed(1)}</td>
      <td>${u.sunk_pct.toFixed(1)}</td>
      <td>${u.avg_damage.toFixed(0)}</td>
      <td>${u.avg_kills.toFixed(2)}</td>
      <td>${u.avg_intercepts.toFixed(2)}</td>
      <td>${u.avg_ammo_cost.toFixed(1)}</td>
    </tr>`).join('') + `</tbody>`;
  renderWeaponTable('tblWeaponsA', b.weapons_a, true);
  renderWeaponTable('tblWeaponsB', b.weapons_b, true);
}

function renderWeaponTable(id, list, isBatch) {
  if (!list || !list.length) {
    $(id).innerHTML = `<tbody><tr><td class="left muted">Không bắn vũ khí nào</td></tr></tbody>`;
    return;
  }
  $(id).innerHTML = `<thead><tr><th>Weapon</th><th>Type</th><th>Fired</th><th>SAMInt</th><th>SoftK</th><th>PDK</th><th>Hits</th><th>Kills</th><th>${isBatch?'AvgDmg':'Dmg'}</th></tr></thead><tbody>` +
    list.map(w => `<tr>
      <td class="left">${esc(w.weapon_id)}</td>
      <td class="left">${esc(w.type)}</td>
      <td>${w.fired}</td>
      <td>${w.sam_intercepted}</td>
      <td>${w.soft_killed}</td>
      <td>${w.point_def_killed}</td>
      <td>${w.hits}</td>
      <td>${w.kills}</td>
      <td>${isBatch ? w.avg_damage : Math.round(w.total_damage ?? 0)}</td>
    </tr>`).join('') + `</tbody>`;
}

// Canvas Viewer
const simCanvas = $('simCanvas');
const simCtx = simCanvas.getContext('2d');
function resizeSimCanvas() {
  const wrap = simCanvas.parentElement;
  if (!wrap.clientWidth) return;
  simCanvas.width = wrap.clientWidth * devicePixelRatio;
  simCanvas.height = wrap.clientHeight * devicePixelRatio;
  simCtx.setTransform(devicePixelRatio, 0, 0, devicePixelRatio, 0, 0);
  drawSim();
}
window.addEventListener('resize', () => { resizeSimCanvas(); drawScenarioPreview(); });

document.querySelectorAll('.seg button').forEach(b => {
  b.addEventListener('click', () => {
    document.querySelectorAll('.seg button').forEach(x => x.classList.remove('active'));
    b.classList.add('active');
    viewMode = b.dataset.vmode;
    drawSim();
  });
});
$('chkSensors').addEventListener('change', drawSim);
$('chkLabels').addEventListener('change', drawSim);
$('btnResetView').addEventListener('click', () => { zoom = 1; panX = 0; panY = 0; drawSim(); });
$('btnPlay').addEventListener('click', () => {
  if (!replay) return;
  playing = !playing;
  $('btnPlay').textContent = playing ? 'Pause' : 'Play';
  lastFrame = performance.now();
});
$('scrubber').addEventListener('input', () => { snapIdx = Number($('scrubber').value); drawSim(); updateLiveSidebar(); });

simCanvas.addEventListener('wheel', e => {
  e.preventDefault();
  zoom = Math.max(0.5, Math.min(8, zoom * (e.deltaY < 0 ? 1.15 : 0.87)));
  drawSim();
}, { passive: false });
simCanvas.addEventListener('mousedown', e => { dragging = true; dragStart = { x: e.clientX - panX, y: e.clientY - panY }; });
window.addEventListener('mousemove', e => { if (!dragging) return; panX = e.clientX - dragStart.x; panY = e.clientY - dragStart.y; drawSim(); });
window.addEventListener('mouseup', () => dragging = false);

function drawSim() {
  const w = simCanvas.clientWidth, h = simCanvas.clientHeight;
  simCtx.clearRect(0, 0, w, h);
  if (!replay || !replay.snapshots.length) return;
  const snap = replay.snapshots[snapIdx];
  const pad = 26;
  const baseScale = Math.min((w - pad*2) / replay.width_m, (h - pad*2) / replay.height_m);
  const scale = baseScale * zoom;
  const ox = (w - replay.width_m * scale) / 2 + panX;
  const oy = (h - replay.height_m * scale) / 2 + panY;
  const toX = x => ox + x * scale;
  const toY = y => oy + (replay.height_m - y) * scale;

  simCtx.strokeStyle = 'rgba(30,58,86,0.4)'; simCtx.lineWidth = 1;
  for (let gx = 0; gx <= replay.width_m; gx += 50000) {
    simCtx.beginPath(); simCtx.moveTo(toX(gx), toY(0)); simCtx.lineTo(toX(gx), toY(replay.height_m)); simCtx.stroke();
  }
  for (let gy = 0; gy <= replay.height_m; gy += 50000) {
    simCtx.beginPath(); simCtx.moveTo(toX(0), toY(gy)); simCtx.lineTo(toX(replay.width_m), toY(gy)); simCtx.stroke();
  }
  simCtx.strokeStyle = 'rgba(251,191,36,0.45)'; simCtx.setLineDash([5,4]);
  simCtx.beginPath(); simCtx.arc(toX(replay.objective_x), toY(replay.objective_y), replay.objective_radius_m * scale, 0, Math.PI*2); simCtx.stroke();
  simCtx.setLineDash([]);

  const showSensors = $('chkSensors').checked, showLabels = $('chkLabels').checked;
  if (viewMode === 'a' || viewMode === 'b') {
    const trks = viewMode === 'a' ? snap.tracks_a : snap.tracks_b;
    const col = viewMode === 'a' ? '#f87171' : '#38bdf8';
    for (const tr of trks) {
      const x = toX(tr.x), y = toY(tr.y);
      simCtx.strokeStyle = tr.level === 3 ? col : 'rgba(251,191,36,0.65)';
      if (tr.level < 3) {
        simCtx.setLineDash([4,3]); simCtx.beginPath(); simCtx.arc(x, y, Math.max(8, tr.uncertainty_m * scale), 0, Math.PI*2); simCtx.stroke(); simCtx.setLineDash([]);
      } else simCtx.strokeRect(x-6, y-6, 12, 12);
      if (showLabels) { simCtx.fillStyle = col; simCtx.font = '10px monospace'; simCtx.fillText(`TRK#${tr.target_id} L${tr.level}`, x+9, y+3); }
    }
  }
  for (const u of snap.units) {
    if (viewMode === 'a' && u.team !== 0) continue;
    if (viewMode === 'b' && u.team !== 1) continue;
    const x = toX(u.x), y = toY(u.y), col = u.team === 0 ? '#38bdf8' : '#f87171';
    if (showSensors && !u.sunk && u.radar_on && u.radar_range_m > 0) {
      simCtx.strokeStyle = u.team === 0 ? 'rgba(56,189,248,0.14)' : 'rgba(248,113,113,0.14)';
      simCtx.setLineDash([4,4]); simCtx.beginPath(); simCtx.arc(x, y, u.radar_range_m * scale, 0, Math.PI*2); simCtx.stroke(); simCtx.setLineDash([]);
    }
    simCtx.save(); simCtx.translate(x, y); simCtx.globalAlpha = u.sunk ? 0.35 : 1;
    simCtx.fillStyle = u.mission_killed ? '#fbbf24' : col; simCtx.strokeStyle = col;
    if (u.domain === 'surface') simCtx.fillRect(-5,-5,10,10);
    else if (u.domain === 'subsurface') { simCtx.beginPath(); simCtx.arc(0,0,5,0,Math.PI*2); simCtx.fill(); if (u.snorkel) { simCtx.strokeStyle='#fbbf24'; simCtx.stroke(); } }
    else { simCtx.beginPath(); simCtx.moveTo(0,-6); simCtx.lineTo(5,5); simCtx.lineTo(-5,5); simCtx.closePath(); simCtx.fill(); }
    simCtx.restore();
    if (showLabels) { simCtx.fillStyle = u.sunk?'#64748b':'#e2e8f0'; simCtx.font = '10px monospace'; simCtx.fillText(`${u.callsign}${u.sunk?'[X]':u.mission_killed?'[MK]':''}`, x+8, y+3); }
  }
  for (const m of snap.munitions) {
    simCtx.fillStyle = m.type==='sam'?'#a7f3d0':m.type==='torpedo'?'#fde047':(m.team===0?'#7dd3fc':'#fca5a5');
    simCtx.beginPath(); simCtx.arc(toX(m.x), toY(m.y), m.type==='sam'?2:3, 0, Math.PI*2); simCtx.fill();
  }
  const flags = [];
  if (snap.ducting_active) flags.push('DUCTING');
  if (snap.squall_active) flags.push('SQUALL');
  if (snap.cec_blackout_a) flags.push('CEC-A OFF');
  if (snap.cec_blackout_b) flags.push('CEC-B OFF');
  if (flags.length) {
    simCtx.fillStyle = '#fbbf24'; simCtx.font = 'bold 11px monospace';
    simCtx.fillText(`⚡ ${flags.join(' | ')}`, 10, 18);
  }
  $('timeLabel').textContent = `${fmtTime(snap.time_s)} / ${fmtTime(replay.duration_s)}`;
}

function updateLiveSidebar() {
  if (!replay) return;
  const snap = replay.snapshots[snapIdx];
  $('liveUnits').innerHTML = snap.units.map(u => {
    const cls = u.sunk ? 'u-row sunk' : u.mission_killed ? 'u-row mkill' : 'u-row';
    const extra = u.domain==='subsurface' ? `B${u.battery_pct}%` : `A${u.ammo_left}`;
    return `<div class="${cls}"><span class="${u.team===0?'team-a':'team-b'}">${esc(u.callsign)}</span><span>${u.hull_pct.toFixed(0)}% | ${extra}</span></div>`;
  }).join('');
  const evs = replay.events.filter(e => e.time_s <= snap.time_s).slice(-60).reverse();
  $('liveEvents').innerHTML = evs.map(e => {
    const c = e.type==='incident'?'#fbbf24':(e.team==='TeamA'?'#38bdf8':e.team==='TeamB'?'#f87171':'#94a3b8');
    return `<div class="evt-row"><span class="muted">${fmtTime(e.time_s)}</span> <span style="color:${c}">${esc(e.message)}</span></div>`;
  }).join('');
}

function tickAnim(now) {
  if (playing && replay) {
    const dt = (now - lastFrame) / 1000; lastFrame = now;
    accum += dt * Number($('speedSel').value);
    const step = Math.floor(accum);
    if (step > 0) {
      accum -= step;
      snapIdx = Math.min(replay.snapshots.length - 1, snapIdx + step);
      $('scrubber').value = snapIdx;
      drawSim(); updateLiveSidebar();
      if (snapIdx >= replay.snapshots.length - 1) { playing = false; $('btnPlay').textContent = 'Play'; }
    }
  }
  requestAnimationFrame(tickAnim);
}

// ---------------- TAB 2: WEAPONS ----------------
function renderWeaponsTab() {
  const q = $('wpSearch').value.trim().toLowerCase();
  const fac = $('wpFilterFaction').value;
  const typ = $('wpFilterType').value;
  const filtered = db.weapons.filter(w =>
    (!q || w.id.toLowerCase().includes(q)) &&
    (!fac || w.factions.includes(fac)) &&
    (!typ || w.type === typ)
  );
  $('wpList').innerHTML = filtered.map(w => `
    <div class="list-item ${w.id === selWeaponId ? 'active' : ''}" data-id="${esc(w.id)}">
      <span class="id">${esc(w.id)}</span>
      <span class="meta">${w.type} · ${w.seeker_type} · ${(w.max_range_m/1000).toFixed(0)}km · ${w.factions.join(', ')}</span>
    </div>`).join('');
  $('wpList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selWeaponId = el.dataset.id; renderWeaponsTab(); });
  });
  renderWeaponEditor();
}

$('wpSearch').addEventListener('input', renderWeaponsTab);
$('wpFilterFaction').addEventListener('change', renderWeaponsTab);
$('wpFilterType').addEventListener('change', renderWeaponsTab);

$('btnWpClone').addEventListener('click', () => {
  const w = db.weapons.find(x => x.id === selWeaponId);
  if (!w) return;
  const copy = structuredClone(w);
  copy.id = `${w.id}-MOD`;
  let n = 2; while (db.weapons.some(x => x.id === copy.id)) copy.id = `${w.id}-MOD${n++}`;
  db.weapons.push(copy); selWeaponId = copy.id; renderWeaponsTab();
  toast(`Đã nhân bản thành ${copy.id}. Nhớ nhấn Lưu weapons.json.`, 'ok');
});

$('btnWpDelete').addEventListener('click', () => {
  const idx = db.weapons.findIndex(x => x.id === selWeaponId);
  if (idx < 0) return;
  const id = db.weapons[idx].id;
  db.weapons.splice(idx, 1);
  selWeaponId = db.weapons[0]?.id ?? null;
  renderWeaponsTab();
  toast(`Đã xóa ${id} khỏi bản nháp (nếu còn phương tiện tham chiếu thì server sẽ chặn khi lưu).`, 'warn');
});

$('btnSaveWeapons').addEventListener('click', async () => {
  try {
    const r = await api('/api/data/weapons', 'PUT', db.weapons);
    toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'err'); }
});

function numField(lbl, path, obj, key, step = 'any', hintFn = null) {
  const v = obj[key] ?? 0;
  const hint = hintFn ? `<span class="hint" id="hint-${path}">${hintFn(v)}</span>` : '';
  return `<div class="field"><label>${lbl}</label><input type="number" step="${step}" data-bind="${path}" value="${v}">${hint}</div>`;
}

function renderWeaponEditor() {
  const w = db.weapons.find(x => x.id === selWeaponId);
  if (!w) { $('wpEditorTitle').textContent = 'Không có vũ khí'; $('wpForm').innerHTML = ''; return; }
  $('wpEditorTitle').textContent = `Vũ khí: ${w.id}`;
  $('wpForm').innerHTML = `
    <div class="form-card">
      <h3>Định danh & Phân loại</h3>
      <div class="form-grid">
        <div class="field"><label>ID (mã quân sự)</label><input id="wf-id" value="${esc(w.id)}"></div>
        <div class="field"><label>Loại (type)</label><select id="wf-type">${WEAPON_TYPES.map(t=>`<option ${w.type===t?'selected':''}>${t}</option>`).join('')}</select></div>
        <div class="field"><label>Đầu dò (seeker_type)</label><select id="wf-seeker">${SEEKER_TYPES.map(t=>`<option ${w.seeker_type===t?'selected':''}>${t}</option>`).join('')}</select></div>
        <div class="field"><label>Mount class</label><input id="wf-mount" value="${esc(w.mount_class)}"></div>
        <div class="field"><label>Warhead type</label><select id="wf-whtype">${['topside','light_torp','heavy_torp','mine','kinetic'].map(t=>`<option ${w.warhead_type===t?'selected':''}>${t}</option>`).join('')}</select></div>
        <div class="field"><label>Payload weapon (ASROC)</label><input id="wf-payload" value="${esc(w.payload_weapon_id??'')}" placeholder="trống nếu không"></div>
      </div>
      <div class="checks" style="margin-top:8px;"><span class="muted">Phe dùng chung:</span>
        ${FACTIONS.map(f=>`<label><input type="checkbox" class="wf-fac" value="${f}" ${w.factions.includes(f)?'checked':''}> ${f}</label>`).join('')}
      </div>
      <div class="checks"><span class="muted">Domain mục tiêu:</span>
        ${DOMAINS.map(d=>`<label><input type="checkbox" class="wf-dom" value="${d}" ${w.target_domains.includes(d)?'checked':''}> ${d}</label>`).join('')}
      </div>
      <div class="checks">
        <label><input type="checkbox" id="wf-bal" ${w.is_ballistic?'checked':''}> Ballistic</label>
        <label><input type="checkbox" id="wf-hyp" ${w.is_hypersonic?'checked':''}> Hypersonic</label>
        <label><input type="checkbox" id="wf-ibal" ${w.can_intercept_ballistic?'checked':''}> Chặn Ballistic</label>
        <label><input type="checkbox" id="wf-ihyp" ${w.can_intercept_hypersonic?'checked':''}> Chặn Hypersonic</label>
        <label><input type="checkbox" id="wf-ss" ${w.sea_skim_capable?'checked':''}> Chặn Sea-Skim</label>
      </div>
    </div>
    <div class="form-card">
      <h3>Thông số Tầm, Sát thương & VLS</h3>
      <div class="form-grid">
        ${numField('Min range (m)','min_range_m',w,'min_range_m',500,v=>`${(v/1000).toFixed(1)} km`)}
        ${numField('Max range (m)','max_range_m',w,'max_range_m',1000,v=>`${(v/1000).toFixed(1)} km`)}
        ${numField('Min alt (m)','min_altitude_m',w,'min_altitude_m',10)}
        ${numField('Max alt (m)','max_altitude_m',w,'max_altitude_m',100)}
        ${numField('Warhead (kg)','warhead_kg',w,'warhead_kg',5)}
        ${numField('Impact mass (kg)','impact_mass_kg',w,'impact_mass_kg',10)}
        ${numField('Base Pk (0..1)','base_pk',w,'base_pk',0.01)}
        ${numField('Evasion (0..5)','evasion_rating',w,'evasion_rating',1)}
        ${numField('RCS (m²)','rcs_m2',w,'rcs_m2',0.01)}
        ${numField('IR sig','ir_signature',w,'ir_signature',0.1)}
        ${numField('VLS size','vls_size',w,'vls_size',0.25,v=>`${(1/Math.max(v,0.1)).toFixed(0)} quả/ô`)}
        ${numField('Ammo cost','ammo_cost',w,'ammo_cost',0.5)}
        ${numField('Reaction delay (s)','reaction_delay_s',w,'reaction_delay_s',0.5)}
        ${numField('Cadence (s)','launch_cadence_s',w,'launch_cadence_s',0.5)}
        ${numField('Max flight (s)','max_flight_time_s',w,'max_flight_time_s',10)}
        ${numField('CIWS Burst Pk','burst_pk',w,'burst_pk',0.01)}
        ${numField('Laser dwell (s)','dwell_time_s',w,'dwell_time_s',0.1)}
        ${numField('Laser ref (m)','dwell_ref_range_m',w,'dwell_ref_range_m',100)}
      </div>
    </div>
    <div class="form-card">
      <h3>Vật lý Khí động, Độ tin cậy & Quỹ đạo pha cuối</h3>
      <div class="form-grid">
        ${numField('Độ tin cậy (0..1)','reliability',w,'reliability',0.01)}
        ${numField('Bất định Pk (σ)','pk_uncertainty',w,'pk_uncertainty',0.01)}
        ${numField('Giới hạn G-load','max_g_load',w,'max_g_load',1)}
        ${numField('Thời gian boost (s)','boost_time_s',w,'boost_time_s',1)}
        ${numField('Hệ số cản (drag)','drag_coeff',w,'drag_coeff',0.00002)}
        <div class="field"><label>Cơ động pha cuối</label><select id="wf-man">${['none','sea_skim_weave','popup_dive','high_g_jink','ballistic_dive'].map(m=>`<option ${(w.terminal_maneuver||'none')===m?'selected':''}>${m}</option>`).join('')}</select></div>
      </div>
      <div class="checks" style="margin-top:6px;">
        <label><input type="checkbox" id="wf-plasma" ${w.plasma_attenuation?'checked':''}> Plasma attenuation (Mach 6+ giảm độ chính xác khi mục tiêu cơ động)</label>
      </div>
    </div>
    <div class="form-card">
      <h3>Các pha bay (phases[]) <button id="btnAddPhase" class="btn-secondary sm" style="float:right;">+ Thêm pha</button></h3>
      <table><thead><tr><th class="left">Tên pha</th><th>Tốc độ (m/s)</th><th>Mach</th><th>Độ cao (m)</th><th>Kích hoạt ≤ (m)</th><th></th></tr></thead><tbody>
        ${w.phases.map((p, i) => `<tr>
          <td class="left"><input data-pi="${i}" data-pk="name" value="${esc(p.name)}" style="width:90px"></td>
          <td><input type="number" data-pi="${i}" data-pk="speed_mps" value="${p.speed_mps}" style="width:90px"></td>
          <td class="muted">${(p.speed_mps/340.3).toFixed(2)}M</td>
          <td><input type="number" data-pi="${i}" data-pk="altitude_m" value="${p.altitude_m}" style="width:90px"></td>
          <td><input type="number" data-pi="${i}" data-pk="trigger_range_m" value="${p.trigger_range_m}" style="width:110px"></td>
          <td><button class="btn-danger sm" data-pdel="${i}">×</button></td>
        </tr>`).join('')}
      </tbody></table>
    </div>
  `;

  $('wf-id').addEventListener('change', e => { w.id = e.target.value.trim(); selWeaponId = w.id; renderWeaponsTab(); });
  $('wf-type').addEventListener('change', e => { w.type = e.target.value; renderWeaponsTab(); });
  $('wf-seeker').addEventListener('change', e => { w.seeker_type = e.target.value; });
  $('wf-mount').addEventListener('change', e => { w.mount_class = e.target.value.trim(); });
  $('wf-whtype').addEventListener('change', e => { w.warhead_type = e.target.value; });
  $('wf-payload').addEventListener('change', e => { w.payload_weapon_id = e.target.value.trim() || null; });
  $('wf-man').addEventListener('change', e => { w.terminal_maneuver = e.target.value; });
  $('wf-plasma').addEventListener('change', e => { w.plasma_attenuation = e.target.checked; });
  document.querySelectorAll('.wf-fac').forEach(cb => cb.addEventListener('change', () => {
    w.factions = [...document.querySelectorAll('.wf-fac:checked')].map(x => x.value);
    renderWeaponsTab();
  }));
  document.querySelectorAll('.wf-dom').forEach(cb => cb.addEventListener('change', () => {
    w.target_domains = [...document.querySelectorAll('.wf-dom:checked')].map(x => x.value);
  }));
  for (const [id, key] of [['wf-bal','is_ballistic'],['wf-hyp','is_hypersonic'],['wf-ibal','can_intercept_ballistic'],['wf-ihyp','can_intercept_hypersonic'],['wf-ss','sea_skim_capable']]) {
    $(id).addEventListener('change', e => w[key] = e.target.checked);
  }
  $('wpForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind;
      w[k] = Number(inp.value);
      const h = $(`hint-${k}`);
      if (h) {
        if (k.includes('range_m')) h.textContent = `${(w[k]/1000).toFixed(1)} km`;
        if (k === 'vls_size') h.textContent = `${(1/Math.max(w[k],0.1)).toFixed(0)} quả/ô`;
      }
    });
  });
  $('btnAddPhase').addEventListener('click', () => {
    w.phases.push({ name: 'terminal', speed_mps: 340, altitude_m: 10, trigger_range_m: 35000 });
    renderWeaponEditor();
  });
  $('wpForm').querySelectorAll('[data-pi]').forEach(inp => {
    inp.addEventListener('change', () => {
      const i = Number(inp.dataset.pi), k = inp.dataset.pk;
      w.phases[i][k] = k === 'name' ? inp.value : Number(inp.value);
      if (k === 'speed_mps') renderWeaponEditor();
    });
  });
  $('wpForm').querySelectorAll('[data-pdel]').forEach(btn => {
    btn.addEventListener('click', () => { w.phases.splice(Number(btn.dataset.pdel), 1); renderWeaponEditor(); });
  });
}

// ---------------- TAB 3: SCENARIOS & FORMATIONS ----------------
function getCurrentScenario() { return db.scenarios.find(s => s.id === selScenarioId); }

function renderScenariosTab() {
  $('scList').innerHTML = db.scenarios.map(s => `
    <div class="list-item ${s.id === selScenarioId ? 'active' : ''}" data-id="${esc(s.id)}">
      <span class="id">${esc(s.id)}</span>
      <span class="meta">${esc(s.team_a.name)} (${s.team_a.units.length}) vs ${esc(s.team_b.name)} (${s.team_b.units.length})</span>
    </div>`).join('');
  $('scList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selScenarioId = el.dataset.id; renderScenariosTab(); });
  });
  renderScenarioEditor();
}

$('btnScNew').addEventListener('click', () => {
  const id = `custom_battle_${db.scenarios.length + 1}`;
  db.scenarios.push({
    id, description: 'Kịch bản tùy chỉnh', map_band: 'regional_sea',
    width_m: 420000, height_m: 240000, water_depth_m: 400, thermocline_depth_m: -100,
    ambient_noise_db: 68, sea_state: 3, weather: 'clear', max_match_duration_s: 5400,
    objective_zone: { x: 210000, y: 120000, radius_m: 25000, points_per_s: 0.5 },
    team_a: { name: 'Team A', faction: 'eagle', anchor_x_m: 75000, anchor_y_m: 120000, heading_deg: 0, units: [{ callsign: 'DDG-1', platform_id: 'DDG-51-FltIII', loadout: 'balanced', offset_x_m: 0, offset_y_m: 0 }] },
    team_b: { name: 'Team B', faction: 'dragon', anchor_x_m: 345000, anchor_y_m: 120000, heading_deg: 180, units: [{ callsign: '055-1', platform_id: 'Type-055', loadout: 'balanced', offset_x_m: 0, offset_y_m: 0 }] }
  });
  selScenarioId = id; refreshScenarioDropdown(); renderScenariosTab();
});

$('btnScClone').addEventListener('click', () => {
  const cur = getCurrentScenario(); if (!cur) return;
  const copy = structuredClone(cur);
  copy.id = `${cur.id}_copy`;
  let n = 2; while (db.scenarios.some(x => x.id === copy.id)) copy.id = `${cur.id}_copy${n++}`;
  db.scenarios.push(copy); selScenarioId = copy.id; refreshScenarioDropdown(); renderScenariosTab();
});

$('btnScDelete').addEventListener('click', () => {
  if (db.scenarios.length <= 1) return toast('Cần giữ ít nhất 1 kịch bản.', 'warn');
  const idx = db.scenarios.findIndex(x => x.id === selScenarioId);
  if (idx >= 0) db.scenarios.splice(idx, 1);
  selScenarioId = db.scenarios[0].id; refreshScenarioDropdown(); renderScenariosTab();
});

$('btnSaveScenarios').addEventListener('click', async () => {
  try {
    const r = await api('/api/data/scenarios', 'PUT', db.scenarios);
    scenarioOverrideActive = false; $('overrideBadge').classList.add('hidden');
    refreshScenarioDropdown();
    toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'err'); }
});

$('btnScTestNow').addEventListener('click', () => {
  scenarioOverrideActive = true;
  $('overrideBadge').classList.remove('hidden');
  document.querySelector('#mainTabs .tab[data-tab="sim"]').click();
  $('btnRunSingle').click();
});

let filterPlatformByFaction = true;
function renderScenarioEditor() {
  const sc = getCurrentScenario();
  if (!sc) return;
  $('scEditorTitle').textContent = `Kịch bản: ${sc.id}`;
  $('scForm').innerHTML = `
    <div class="form-card">
      <h3>Bản đồ & Môi trường</h3>
      <div class="form-grid">
        <div class="field"><label>ID</label><input id="sc-id" value="${esc(sc.id)}"></div>
        <div class="field" style="grid-column:span 2"><label>Mô tả</label><input id="sc-desc" value="${esc(sc.description)}"></div>
        <div class="field"><label>Width (m)</label><input type="number" id="sc-w" value="${sc.width_m}"></div>
        <div class="field"><label>Height (m)</label><input type="number" id="sc-h" value="${sc.height_m}"></div>
        <div class="field"><label>Độ sâu đáy (m)</label><input type="number" id="sc-depth" value="${sc.water_depth_m}"></div>
        <div class="field"><label>Tầng nhiệt (m)</label><input type="number" id="sc-thermo" value="${sc.thermocline_depth_m}"></div>
        <div class="field"><label>Ambient noise (dB)</label><input type="number" id="sc-nl" value="${sc.ambient_noise_db}"></div>
        <div class="field"><label>Sea State (0..6)</label><input type="number" min="0" max="6" id="sc-ss" value="${sc.sea_state}"></div>
        <div class="field"><label>Thời tiết</label><select id="sc-wx">${['clear','overcast','storm'].map(x=>`<option ${sc.weather===x?'selected':''}>${x}</option>`).join('')}</select></div>
        <div class="field"><label>Thời lượng max (s)</label><input type="number" id="sc-dur" value="${sc.max_match_duration_s}"></div>
      </div>
    </div>
    <div class="preview-box"><canvas id="scPreviewCanvas"></canvas></div>
    <div class="checks">
      <label><input type="checkbox" id="chkFilterPf" ${filterPlatformByFaction?'checked':''}> Chỉ hiện phương tiện đúng phe trong danh sách chọn</label>
    </div>
    ${renderTeamCard(sc, 'team_a', 'Team A (Xanh)', 'team-a')}
    ${renderTeamCard(sc, 'team_b', 'Team B (Đỏ)', 'team-b')}
  `;

  for (const [id, key, num] of [['sc-id','id',false],['sc-desc','description',false],['sc-w','width_m',true],['sc-h','height_m',true],['sc-depth','water_depth_m',true],['sc-thermo','thermocline_depth_m',true],['sc-nl','ambient_noise_db',true],['sc-ss','sea_state',true],['sc-wx','weather',false],['sc-dur','max_match_duration_s',true]]) {
    $(id).addEventListener('change', e => {
      sc[key] = num ? Number(e.target.value) : e.target.value;
      if (key === 'id') { selScenarioId = sc.id; refreshScenarioDropdown(); renderScenariosTab(); }
      drawScenarioPreview();
    });
  }
  $('chkFilterPf').addEventListener('change', e => { filterPlatformByFaction = e.target.checked; renderScenarioEditor(); });
  bindTeamCard(sc, 'team_a');
  bindTeamCard(sc, 'team_b');
  drawScenarioPreview();
}

function renderTeamCard(sc, tKey, label, cls) {
  const t = sc[tKey];
  const pfOptions = filterPlatformByFaction ? db.platforms.filter(p => p.factions.includes(t.faction)) : db.platforms;
  return `
  <div class="form-card">
    <h3 class="${cls}">${label} <button class="btn-secondary sm" style="float:right" data-addunit="${tKey}">+ Thêm đơn vị</button></h3>
    <div class="form-grid" style="margin-bottom:10px;">
      <div class="field"><label>Tên đội hình</label><input data-tf="${tKey}|name" value="${esc(t.name)}"></div>
      <div class="field"><label>Phe (Doctrine)</label><select data-tf="${tKey}|faction">${FACTIONS.map(f=>`<option value="${f}" ${t.faction===f?'selected':''}>${FACTION_LABEL[f]}</option>`).join('')}</select></div>
      <div class="field"><label>Anchor X (m)</label><input type="number" data-tf="${tKey}|anchor_x_m" value="${t.anchor_x_m}"></div>
      <div class="field"><label>Anchor Y (m)</label><input type="number" data-tf="${tKey}|anchor_y_m" value="${t.anchor_y_m}"></div>
      <div class="field"><label>Heading (°)</label><input type="number" data-tf="${tKey}|heading_deg" value="${t.heading_deg}"></div>
    </div>
    <table><thead><tr><th class="left">Callsign</th><th class="left">Platform</th><th class="left">Loadout</th><th>Offset X (m)</th><th>Offset Y (m)</th><th></th></tr></thead><tbody>
      ${t.units.map((u, i) => {
        const pf = db.platforms.find(p => p.id === u.platform_id);
        const presets = pf ? Object.keys(pf.loadout_presets || {}) : [];
        const optList = pfOptions.some(p => p.id === u.platform_id) ? pfOptions : [...pfOptions, ...(pf ? [pf] : [])];
        return `<tr>
          <td class="left"><input data-u="${tKey}|${i}|callsign" value="${esc(u.callsign)}" style="width:95px"></td>
          <td class="left"><select data-u="${tKey}|${i}|platform_id">${optList.map(p=>`<option value="${esc(p.id)}" ${p.id===u.platform_id?'selected':''}>${esc(p.id)} (${p.domain})</option>`).join('')}</select></td>
          <td class="left"><input data-u="${tKey}|${i}|loadout" value="${esc(presets.length?u.loadout:'balanced')}" style="width:85px" title="Preset: ${presets.join(', ')}"></td>
          <td><input type="number" data-u="${tKey}|${i}|offset_x_m" value="${u.offset_x_m}" style="width:95px"></td>
          <td><input type="number" data-u="${tKey}|${i}|offset_y_m" value="${u.offset_y_m}" style="width:95px"></td>
          <td><button class="btn-danger sm" data-delu="${tKey}|${i}">×</button></td>
        </tr>`;
      }).join('')}
    </tbody></table>
  </div>`;
}

function bindTeamCard(sc, tKey) {
  document.querySelectorAll(`[data-tf^="${tKey}|"]`).forEach(el => {
    el.addEventListener('change', () => {
      const k = el.dataset.tf.split('|')[1];
      sc[tKey][k] = (k.includes('anchor') || k.includes('heading')) ? Number(el.value) : el.value;
      if (k === 'faction') renderScenarioEditor();
      else drawScenarioPreview();
    });
  });
  document.querySelector(`[data-addunit="${tKey}"]`).addEventListener('click', () => {
    const t = sc[tKey];
    const pf = db.platforms.find(p => p.factions.includes(t.faction)) || db.platforms[0];
    t.units.push({ callsign: `${pf.id.slice(0,5)}-${t.units.length+1}`, platform_id: pf.id, loadout: 'balanced', offset_x_m: 0, offset_y_m: (t.units.length%2?1:-1)*15000 });
    renderScenarioEditor();
  });
  document.querySelectorAll(`[data-u^="${tKey}|"]`).forEach(el => {
    el.addEventListener('change', () => {
      const [, iStr, k] = el.dataset.u.split('|');
      const u = sc[tKey].units[Number(iStr)];
      u[k] = k.includes('offset') ? Number(el.value) : el.value;
      drawScenarioPreview();
    });
  });
  document.querySelectorAll(`[data-delu^="${tKey}|"]`).forEach(btn => {
    btn.addEventListener('click', () => {
      const i = Number(btn.dataset.delu.split('|')[1]);
      sc[tKey].units.splice(i, 1);
      renderScenarioEditor();
    });
  });
}

function drawScenarioPreview() {
  const cv = $('scPreviewCanvas'); if (!cv || !cv.clientWidth) return;
  const sc = getCurrentScenario(); if (!sc) return;
  cv.width = cv.clientWidth * devicePixelRatio; cv.height = cv.clientHeight * devicePixelRatio;
  const ctx = cv.getContext('2d'); ctx.setTransform(devicePixelRatio, 0, 0, devicePixelRatio, 0, 0);
  const w = cv.clientWidth, h = cv.clientHeight, pad = 20;
  ctx.clearRect(0, 0, w, h);
  const scale = Math.min((w - pad*2) / Math.max(sc.width_m, 10000), (h - pad*2) / Math.max(sc.height_m, 10000));
  const ox = (w - sc.width_m * scale) / 2, oy = (h - sc.height_m * scale) / 2;
  const toX = x => ox + x * scale, toY = y => oy + (sc.height_m - y) * scale;

  ctx.strokeStyle = 'rgba(30,58,86,0.5)'; ctx.strokeRect(toX(0), toY(sc.height_m), sc.width_m*scale, sc.height_m*scale);
  if (sc.objective_zone) {
    ctx.strokeStyle = 'rgba(251,191,36,0.5)'; ctx.setLineDash([4,4]);
    ctx.beginPath(); ctx.arc(toX(sc.objective_zone.x), toY(sc.objective_zone.y), sc.objective_zone.radius_m*scale, 0, Math.PI*2); ctx.stroke(); ctx.setLineDash([]);
  }
  const sepKm = Math.hypot(sc.team_b.anchor_x_m - sc.team_a.anchor_x_m, sc.team_b.anchor_y_m - sc.team_a.anchor_y_m) / 1000;
  ctx.fillStyle = '#94a3b8'; ctx.font = '11px monospace';
  ctx.fillText(`Khoảng cách neo A↔B: ${sepKm.toFixed(0)} km | Map ${(sc.width_m/1000).toFixed(0)}×${(sc.height_m/1000).toFixed(0)} km | Sâu ${sc.water_depth_m}m`, 10, 15);

  for (const [t, col] of [[sc.team_a, '#38bdf8'], [sc.team_b, '#f87171']]) {
    for (const u of t.units) {
      const pf = db.platforms.find(p => p.id === u.platform_id);
      const x = toX(t.anchor_x_m + u.offset_x_m), y = toY(t.anchor_y_m + u.offset_y_m);
      ctx.fillStyle = col;
      if (!pf || pf.domain==='surface') ctx.fillRect(x-4,y-4,8,8);
      else if (pf.domain==='subsurface') { ctx.beginPath(); ctx.arc(x,y,4,0,Math.PI*2); ctx.fill(); }
      else { ctx.beginPath(); ctx.moveTo(x,y-5); ctx.lineTo(x+4,y+4); ctx.lineTo(x-4,y+4); ctx.closePath(); ctx.fill(); }
      ctx.fillStyle = '#cbd5e1'; ctx.font = '10px monospace'; ctx.fillText(u.callsign, x+6, y+3);
    }
  }
}

// ---------------- TAB 4: DOCTRINES ----------------
function renderDoctrinesTab() {
  const fields = [
    ['emcon_aggressiveness', 'EMCON Aggressiveness', 0, 1, 0.05],
    ['salvo_size_target', 'Salvo Size Target', 2, 24, 1],
    ['use_shoot_shoot_look_below_s', 'SSL khi TTI dưới (s)', 10, 90, 5],
    ['risk_tolerance', 'Risk Tolerance', 0, 1, 0.05],
    ['swarm_priority', 'Swarm Priority', 0, 1, 0.05],
    ['asw_caution', 'ASW Caution', 0, 1, 0.05],
    ['ammo_conservation_ratio', 'Ammo Conservation', 0, 0.6, 0.05],
    ['sat_revisit_s', 'Chu kỳ vệ tinh (s)', 60, 600, 15]
  ];
  $('docGrid').innerHTML = db.doctrines.map((d, di) => `
    <div class="doc-card">
      <h3>${esc(FACTION_LABEL[d.faction] || d.faction)}</h3>
      ${fields.map(([k, lbl, mn, mx, st]) => `
        <div class="slider-row">
          <label>${lbl}</label>
          <input type="range" min="${mn}" max="${mx}" step="${st}" value="${d[k]}" data-di="${di}" data-dk="${k}">
          <span class="val" id="dv-${di}-${k}">${d[k]}</span>
        </div>`).join('')}
      <div class="field"><label>Chế độ vệ tinh</label>
        <select data-di="${di}" data-dk="sat_mode">${['sar_eo','sar','eo'].map(m=>`<option ${d.sat_mode===m?'selected':''}>${m}</option>`).join('')}</select>
      </div>
    </div>`).join('');

  $('docGrid').querySelectorAll('[data-di]').forEach(el => {
    el.addEventListener('input', () => {
      const di = Number(el.dataset.di), k = el.dataset.dk;
      db.doctrines[di][k] = k === 'sat_mode' ? el.value : Number(el.value);
      const valEl = $(`dv-${di}-${k}`); if (valEl) valEl.textContent = db.doctrines[di][k];
    });
  });
}

$('btnSaveDoctrines').addEventListener('click', async () => {
  try { toast((await api('/api/data/doctrines', 'PUT', db.doctrines)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// ---------------- TAB 5: CONSTANTS / PLATFORMS / SENSORS ----------------
function renderConstantsTab() {
  const c = db.constants;
  const keys = [
    ['tick_dt_s','Fixed Tick dt (s)'],['kinetic_energy_coeff','Hệ số động năng (Mach 7–8)'],
    ['warhead_scale','Warhead scale'],['topside_damage_mult','Mult đánh thượng tầng'],
    ['light_torp_damage_mult','Mult ngư lôi nhẹ'],['heavy_torp_under_keel_mult','Mult ngư lôi nặng dưới sống'],
    ['mine_damage_mult','Mult thủy lôi'],['ongoing_fire_ratio','Tỷ lệ cháy/ngập (DPS)'],
    ['thermocline_penalty_mult','Suy giảm tầng nhiệt'],['cavitation_jump_db','Tạo bọt chân vịt (+dB)'],
    ['snorkel_noise_db','Tiếng ồn Snorkel (+dB)'],['snorkel_rcs_m2','RCS khi nổi Snorkel (m²)'],
    ['active_sonar_counter_detect_mult','Tầm lộ Active Sonar (×)'],['baffle_half_angle_deg','Góc mù đuôi ngầm (°)'],
    ['track_ttl_s','Thời gian giữ Track (s)'],['esm_range_min_mult','Hệ số ESM Min (×)'],
    ['sea_skim_multipath_mult','Multipath bám biển (×)'],['look_down_non_aew_clutter_mult','Nhiễu look-down (×)'],
    ['saturation_pk_penalty_per_ratio','Phạt bão hòa SAM'],['crossing_aspect_pk_penalty','Phạt bắn ngang sườn'],
    ['outer_range_pk_floor','Sàn năng lượng cuối tầm'],['stealth_lock_pk_mult','Phạt khóa đạn tàng hình'],
    ['max_jam_sam_pk_penalty','Phạt nhiễu EW lên SAM'],['sam_stall_speed_mps','Tốc độ stall SAM (m/s)'],
    ['plasma_drift_max_m','Trôi đầu dò Plasma (m)'],
    ['laser_weather_clear','Laser Clear'],['laser_weather_overcast','Laser Overcast'],['laser_weather_storm','Laser Storm']
  ];
  $('constForm').innerHTML = `<div class="form-card"><div class="form-grid">` +
    keys.map(([k, lbl]) => `<div class="field"><label>${lbl}</label><input type="number" step="any" data-ck="${k}" value="${c[k]}"></div>`).join('') +
    `</div></div>`;
  $('constForm').querySelectorAll('[data-ck]').forEach(inp => {
    inp.addEventListener('input', () => { c[inp.dataset.ck] = Number(inp.value); });
  });
}
$('btnSaveConstants').addEventListener('click', async () => {
  try { toast((await api('/api/data/constants', 'PUT', db.constants)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

function renderIncidentsTab() {
  const inc = db.incidents;
  const keys = [
    ['crew_reaction_jitter_max_s','Trễ phản ứng kíp trực max (s)'],
    ['warhead_dud_prob','XS đầu đạn tịt (Dud)'],
    ['vls_jam_prob_per_salvo','XS kẹt ống VLS/loạt'],
    ['vls_jam_duration_s','Thời gian kẹt VLS (s)'],
    ['radar_glitch_prob_per_min','XS lỗi radar/phút'],
    ['radar_glitch_duration_s','Thời gian lỗi radar (s)'],
    ['laser_overheat_dwell_threshold_s','Ngưỡng quá nhiệt Laser (s)'],
    ['laser_overheat_cooldown_s','Thời gian nguội Laser (s)'],
    ['propulsion_casualty_prob_on_hit','XS hỏng máy tàu khi trúng'],
    ['secondary_explosion_base_prob','XS nổ thứ cấp kho đạn'],
    ['secondary_explosion_dmg_mult','Hệ số sát thương nổ thứ cấp'],
    ['cic_critical_hit_prob','XS trúng CIC rối loạn'],
    ['evaporation_duct_prob_per_match','XS ống dẫn hơi (Ducting)/trận'],
    ['evaporation_duct_horizon_mult','Hệ số tăng chân trời radar'],
    ['squall_front_prob_per_match','XS giông biển (Squall)/trận'],
    ['biologics_false_contact_prob_per_match','XS mục tiêu sonar giả/trận'],
    ['cec_blackout_prob_per_match','XS mất kết nối CEC/trận'],
    ['cec_blackout_duration_s','Thời gian mất CEC (s)']
  ];
  $('incForm').innerHTML = `
    <div class="form-card">
      <div class="checks" style="margin-bottom:10px;">
        <label><input type="checkbox" id="inc-enabled" ${inc.enabled?'checked':''}> <b>Bật hệ thống sự cố ngẫu nhiên</b></label>
        <label><input type="checkbox" id="inc-pkunc" ${inc.enable_pk_uncertainty?'checked':''}> <b>Bật bất định Pk theo trận (epistemic σ)</b></label>
      </div>
      <div class="form-grid">
        ${keys.map(([k, lbl]) => `<div class="field"><label>${lbl}</label><input type="number" step="any" data-ik="${k}" value="${inc[k]}"></div>`).join('')}
      </div>
    </div>`;
  $('inc-enabled').addEventListener('change', e => inc.enabled = e.target.checked);
  $('inc-pkunc').addEventListener('change', e => inc.enable_pk_uncertainty = e.target.checked);
  $('incForm').querySelectorAll('[data-ik]').forEach(inp => {
    inp.addEventListener('input', () => { inc[inp.dataset.ik] = Number(inp.value); });
  });
}
$('btnSaveIncidents').addEventListener('click', async () => {
  try { toast((await api('/api/data/incidents', 'PUT', db.incidents)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

function renderPlatformsTab() {
  $('pfList').innerHTML = db.platforms.map(p => `
    <div class="list-item ${p.id===selPlatformId?'active':''}" data-id="${esc(p.id)}">
      <span class="id">${esc(p.id)}</span>
      <span class="meta">${p.domain} · ${p.hull_hp} HP · ${p.factions.join(',')}</span>
    </div>`).join('');
  $('pfList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selPlatformId = el.dataset.id; renderPlatformsTab(); });
  });
  const p = db.platforms.find(x => x.id === selPlatformId); if (!p) return;
  $('pfEditorTitle').textContent = `Phương tiện: ${p.id}`;
  const presetName = Object.keys(p.loadout_presets || {})[0] || 'balanced';
  const preset = (p.loadout_presets && p.loadout_presets[presetName]) || {};

  $('pfForm').innerHTML = `
    <div class="form-card">
      <h3>Thông số Thân tàu / Khí tài</h3>
      <div class="form-grid">
        ${numField('Hull HP','hull_hp',p,'hull_hp',10)}
        ${numField('Displacement (t)','displacement_tons',p,'displacement_tons',100)}
        ${numField('Max Speed (m/s)','max_speed_mps',p,'max_speed_mps',0.5,v=>`${(v*1.94384).toFixed(1)} kt`)}
        ${numField('Cruise Speed (m/s)','cruise_speed_mps',p,'cruise_speed_mps',0.5,v=>`${(v*1.94384).toFixed(1)} kt`)}
        ${numField('RCS (m²)','rcs_m2',p,'rcs_m2',1)}
        ${numField('Acoustic Base (dB)','acoustic_base_db',p,'acoustic_base_db',1)}
        ${numField('Cavitation (kt)','cavitation_speed_kt',p,'cavitation_speed_kt',1)}
        ${numField('Damage Control/s','damage_control_rate',p,'damage_control_rate',0.1)}
        ${numField('CEC Tier (1..3)','cec_tier',p,'cec_tier',1)}
        ${numField('Active RF Decoy','active_rf_decoy_ammo',p.decoys_ew,'active_rf_decoy_ammo',1)}
        ${numField('EW Jam Power','ew_jam_power',p.decoys_ew,'ew_jam_power',0.1)}
      </div>
    </div>
    <div class="form-card">
      <h3>Cấu hình Nạp đạn (${esc(presetName)})</h3>
      ${p.launch_mounts.map(m => {
        const mp = (preset[m.mount_id] ||= {});
        const used = m.allowed_weapon_ids.reduce((acc, wid) => {
          const w = db.weapons.find(x => x.id === wid);
          if (!w || w.type==='ciws' || w.type==='laser_hel' || w.type==='main_gun') return acc;
          return acc + (mp[wid] || 0) * w.vls_size;
        }, 0);
        const isUnlimited = ['ciws_gun','laser_hel','main_gun'].includes(m.mount_class);
        const over = !isUnlimited && used > m.cells + 1e-6;
        return `<div style="margin-bottom:10px;">
          <div class="mount-bar ${over?'over':''}">${esc(m.mount_id)} (${esc(m.mount_class)}): ${isUnlimited?'Fixed Mount':`${used.toFixed(2)} / ${m.cells} cells`}</div>
          <div class="form-grid">
            ${m.allowed_weapon_ids.map(wid => {
              const w = db.weapons.find(x => x.id === wid);
              const sz = w ? w.vls_size : 1;
              return `<div class="field"><label>${esc(wid)} (sz=${sz})</label><input type="number" min="0" data-pm="${esc(m.mount_id)}|${esc(wid)}" value="${mp[wid] ?? 0}"></div>`;
            }).join('')}
          </div>
        </div>`;
      }).join('') || '<span class="muted">Không có vũ khí (ISR/Hỗ trợ).</span>'}
    </div>
  `;
  $('pfForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind;
      if (k in p) p[k] = Number(inp.value); else p.decoys_ew[k] = Number(inp.value);
      const h = $(`hint-${k}`); if (h && k.includes('speed')) h.textContent = `${(Number(inp.value)*1.94384).toFixed(1)} kt`;
    });
  });
  $('pfForm').querySelectorAll('[data-pm]').forEach(inp => {
    inp.addEventListener('change', () => {
      const [mid, wid] = inp.dataset.pm.split('|');
      p.loadout_presets[presetName] ||= {};
      p.loadout_presets[presetName][mid] ||= {};
      p.loadout_presets[presetName][mid][wid] = Number(inp.value);
      renderPlatformsTab();
    });
  });
}
$('btnSavePlatforms').addEventListener('click', async () => {
  try { toast((await api('/api/data/platforms', 'PUT', db.platforms)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

function renderSensorsTab() {
  $('snList').innerHTML = db.sensors.map(s => `
    <div class="list-item ${s.id===selSensorId?'active':''}" data-id="${esc(s.id)}">
      <span class="id">${esc(s.id)}</span>
      <span class="meta">${s.type} · ${s.band} · ${(s.max_range_m/1000).toFixed(0)}km</span>
    </div>`).join('');
  $('snList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selSensorId = el.dataset.id; renderSensorsTab(); });
  });
  const s = db.sensors.find(x => x.id === selSensorId); if (!s) return;
  $('snEditorTitle').textContent = `Cảm biến: ${s.id}`;
  $('snForm').innerHTML = `<div class="form-card"><div class="form-grid">
    ${numField('Max range (m)','max_range_m',s,'max_range_m',1000,v=>`${(v/1000).toFixed(0)} km`)}
    ${numField('Sensitivity','sensitivity',s,'sensitivity',0.05)}
    ${numField('Scan rate (Hz)','scan_rate_hz',s,'scan_rate_hz',0.1)}
    ${numField('Stealth bonus','stealth_bonus_mult',s,'stealth_bonus_mult',0.05)}
    ${numField('FC channels','fire_control_channels',s,'fire_control_channels',1)}
    <div class="field"><label>Max Track</label><select id="sn-trl">${['bearing_only','coarse','fire_control'].map(t=>`<option ${s.max_track_level===t?'selected':''}>${t}</option>`).join('')}</select></div>
    <div class="checks"><label><input type="checkbox" id="sn-th" ${s.ignores_thermocline?'checked':''}> Xuyên tầng nhiệt</label></div>
  </div></div>`;
  $('snForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind; s[k] = Number(inp.value);
      const h = $(`hint-${k}`); if (h && k==='max_range_m') h.textContent = `${(s[k]/1000).toFixed(0)} km`;
    });
  });
  $('sn-trl').addEventListener('change', e => s.max_track_level = e.target.value);
  $('sn-th').addEventListener('change', e => s.ignores_thermocline = e.target.checked);
}
$('btnSaveSensors').addEventListener('click', async () => {
  try { toast((await api('/api/data/sensors', 'PUT', db.sensors)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// Boot
loadAllData().then(() => { resizeSimCanvas(); requestAnimationFrame(tickAnim); }).catch(e => toast(e.message, 'err'));
