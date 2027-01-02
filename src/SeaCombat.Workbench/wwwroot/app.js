// SeaCombat Workbench — Zero-dependency SPA (Upgraded for FOW/EW, 12 Playbooks, Carriers, Islands & Aircraft Editing)
const FACTIONS = ['eagle', 'dragon', 'bear', 'lion', 'griffin', 'crane', 'tiger', 'elephant'];
const FACTION_LABEL = {
  eagle: 'Đại Bàng (Mỹ)',
  dragon: 'Rồng (Trung Quốc)',
  bear: 'Gấu Trắng (Nga)',
  lion: 'Sư Tử (Anh / NATO)',
  griffin: 'Điểu Sư (Pháp / Ý / TBN)',
  crane: 'Hạc Đầu Đỏ (Nhật Bản)',
  tiger: 'Hổ (Hàn Quốc)',
  elephant: 'Voi (Ấn Độ)'
};
const WEAPON_TYPES = ['ashm','sam','torpedo','asroc','owa_uav','ciws','laser_hel','hpm','railgun','main_gun','arm','aam','light_missile'];
const SEEKER_TYPES = ['arh','iir','dual','arm','acoustic','supercavitating','datalink_cec','beam','ballistic'];
const MIDCOURSE_TYPES = ['auto','ins_only','datalink','sarh_illumination','command_beam','wire_guided'];
const SENSOR_TYPES = ['active_radar','passive_esm','eo_ir','hull_sonar','towed_sonar','dipping_sonar'];
const SENSOR_BANDS = ['vhf','uhf','l','s','c','x','dual_sx','ir','acoustic','esm'];
const DECK_TYPES = ['helipad','stovl','stobar','catobar','emals'];
const SUB_POWER_TYPES = ['diesel_electric','aip','nuclear'];
const DOMAINS = ['surface','subsurface','air'];
const ROLE_TAG_SUGGESTIONS = [
  'carrier','cvn','cruiser','ddg','iamd','frigate','corvette','fast_attack','usv','convoy','hvu','logistics',
  'ssn','ssgn','ssk','aip','hunter','asw','strike','stealth',
  'fighter','bomber','aew','isr','ew','sead','mpa','heli','uav','carrier_air'
];
const MISSION_PROFILES = ['standard','convoy_escort','strait_breakout','asw_barrier_hunt'];

let db = null;
let selWeaponId = null;
let selScenarioId = null;
let selPlatformId = null;
let selPlatformPreset = null;
let selSensorId = null;
let pfDomainFilter = '';
let scenarioOverrideActive = false;
let filterPlatformByFaction = true;

// Replay viewer state
let replay = null;
let viewMode = 'truth';
let snapIdx = 0;
let playing = false;
let lastFrame = 0;
let accum = 0;
let zoom = 1.0, panX = 0, panY = 0;
let dragging = false, dragMoved = false, dragStart = null;
let mousePos = null; // {x, y} in CSS px inside simCanvas
let hoveredEntity = null; // {kind:'munition'|'unit'|'track', id, data, sx, sy}
let pinnedEntity = null;  // {kind:'munition'|'unit', id}
let evtFilter = 'all';
let lastViewTransform = null;

const $ = id => document.getElementById(id);

function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
function fmtTime(s) {
  if (!Number.isFinite(s) || s < 0) return 'n/a';
  if (s >= 86400) {
    const d = Math.floor(s / 86400) + 1;
    const rem = s % 86400;
    const h = Math.floor(rem / 3600), m = Math.floor((rem % 3600) / 60);
    return `D${d} ${String(h).padStart(2,'0')}:${String(m).padStart(2,'0')}`;
  }
  const m = Math.floor(s / 60), sec = Math.floor(s % 60);
  return `${String(m).padStart(2,'0')}:${String(sec).padStart(2,'0')}`;
}
function fmtSpeedAir(v) { return `${(v * 1.94384).toFixed(0)} kt · Mach ${(v / 340.3).toFixed(2)}`; }
function fmtSpeedSea(v) { return `${(v * 1.94384).toFixed(1)} kt`; }
function fmtEndurance(s) { return `${(s / 60).toFixed(0)} phút (${(s / 3600).toFixed(2)} giờ)`; }

function toast(msg, kind = 'ok') {
  const el = $('toast');
  el.textContent = msg;
  el.className = `toast ${kind}`;
  clearTimeout(toast._t);
  toast._t = setTimeout(() => el.classList.add('hidden'), 4200);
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
  populateSensorFilters();
  refreshScenarioDropdown();
  await refreshSavedReplays();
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
  $('wpFilterType').innerHTML = `<option value="">Tất cả loại</option>` +
    WEAPON_TYPES.map(t => `<option value="${t}">${t}</option>`).join('');
}

function populateSensorFilters() {
  const types = [...new Set([...SENSOR_TYPES, ...db.sensors.map(s => s.type)])];
  const bands = [...new Set([...SENSOR_BANDS, ...db.sensors.map(s => s.band)])];
  $('snFilterType').innerHTML = `<option value="">Tất cả loại</option>` + types.map(t => `<option value="${t}">${t}</option>`).join('');
  $('snFilterBand').innerHTML = `<option value="">Tất cả băng tần</option>` + bands.map(b => `<option value="${b}">${b}</option>`).join('');
}

function refreshScenarioDropdown() {
  const sel = $('simScenarioSelect');
  const cur = sel.value;
  sel.innerHTML = db.scenarios.map(s => `<option value="${esc(s.id)}">${esc(s.id)} — ${esc(s.team_a.name)} vs ${esc(s.team_b.name)}</option>`).join('');
  if (cur && db.scenarios.some(s => s.id === cur)) sel.value = cur;
}

async function refreshSavedReplays() {
  try {
    const list = await api('/api/replays');
    const sel = $('savedReplaySelect');
    if (!list.length) {
      sel.innerHTML = `<option value="">(out/ trống)</option>`;
      return;
    }
    sel.innerHTML = list.map(f => `<option value="${esc(f.name)}">${esc(f.name)} (${f.size_kb} KB)</option>`).join('');
  } catch { /* ignore */ }
}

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
    await loadAllData();
    toast(r.message, 'ok');
  } catch (e) { toast(e.message, 'err'); }
});

$('btnBackup').addEventListener('click', async () => {
  try { toast((await api('/api/data/backup', 'POST')).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// ---------------- TAB 1: SIM & REPLAY ----------------
$('btnRandSeed').addEventListener('click', () => { $('simSeed').value = Math.floor(Math.random() * 99999) + 1; });

function getIncidentsOverride() {
  const v = $('simIncidentsMode').value;
  return v === 'on' ? true : v === 'off' ? false : null;
}

function getSatOverrides() {
  const el = $('simSatMode');
  if (!el) return {};
  const v = el.value;
  if (v === 'off') return { enable_sat_isr_override: false };
  if (v === 'scenario') return {};
  const rev = Number(v);
  if (Number.isFinite(rev) && rev >= 60) {
    return {
      enable_sat_isr_override: true,
      sat_revisit_override_s: rev,
      sat_swath_width_m_override: 500000
    };
  }
  return {};
}

function hydrateReplayUnitMeta(rep) {
  if (!Array.isArray(rep?.unit_meta) || !Array.isArray(rep?.snapshots)) return;
  const map = new Map();
  for (const m of rep.unit_meta) map.set(m.id, m);
  for (const snap of rep.snapshots) {
    for (const u of snap.units || []) {
      const m = map.get(u.id);
      if (!m) continue;
      if (!u.callsign) u.callsign = m.callsign;
      if (!u.platform_id) u.platform_id = m.platform_id;
      if (!Array.isArray(u.role_tags) || u.role_tags.length === 0) u.role_tags = m.role_tags || [];
      if (!u.domain) u.domain = m.domain;
      if (!u.radar_range_m) u.radar_range_m = m.radar_range_m || 0;
    }
  }
}

function loadReplayObject(rep, metaExtra = '') {
  hydrateReplayUnitMeta(rep);
  replay = rep;
  snapIdx = 0;
  playing = false;
  pinnedEntity = null;
  hoveredEntity = null;
  zoom = 1; panX = 0; panY = 0;
  $('canvasTooltip').classList.add('hidden');
  $('pinnedInspector').classList.add('hidden');
  $('btnPlay').textContent = 'Play';
  $('scrubber').max = Math.max(0, (replay.snapshots?.length || 1) - 1);
  $('scrubber').value = 0;
  const endR = replay.end_reason ? ` [${replay.end_reason}]` : '';
  const fow = replay.strict_fog_of_war ? ' | STRICT FoW' : '';
  const cs = replay.campaign_score;
  const csTxt = cs ? ` | Score ${cs.total_a.toFixed(1)}-${cs.total_b.toFixed(1)}` : '';
  $('simMeta').textContent = `${replay.scenario_id} | seed=${replay.seed} | Thắng: ${replay.winner}${endR} @ ${fmtTime(replay.duration_s)}${fow}${csTxt}${metaExtra}`;
  resizeSimCanvas();
  drawTimelineMarkers();
  updateLiveSidebar();
}

$('btnRunSingle').addEventListener('click', async () => {
  try {
    const scId = $('simScenarioSelect').value;
    const body = {
      seed: Number($('simSeed').value) || 42,
      replay_interval_s: Number($('simReplayStep').value) || 1.0,
      incidents_enabled_override: getIncidentsOverride(),
      ...getSatOverrides()
    };
    if (scenarioOverrideActive) body.scenario_override = getCurrentScenario();
    else body.scenario_id = scId;

    $('btnRunSingle').disabled = true;
    const r = await api('/api/sim/run', 'POST', body);
    loadReplayObject(r.replay, ` (${r.elapsed_ms}ms, ${r.realtime_mult}x RT)`);
    playing = true; lastFrame = performance.now(); accum = 0;
    $('btnPlay').textContent = 'Pause';
    renderSingleResults(r.report, r.elapsed_ms, r.realtime_mult);
  } catch (e) { toast(e.message, 'err'); }
  finally { $('btnRunSingle').disabled = false; }
});

$('btnRunBatch').addEventListener('click', async () => {
  try {
    const scId = $('simScenarioSelect').value;
    const body = {
      runs: Number($('simRuns').value) || 50,
      base_seed: Number($('simSeed').value) || 1,
      incidents_enabled_override: getIncidentsOverride(),
      ...getSatOverrides()
    };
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

$('btnOpenReplay').addEventListener('click', async () => {
  const name = $('savedReplaySelect').value;
  if (!name) return toast('Chưa có file replay nào trong out/.', 'warn');
  try {
    $('btnOpenReplay').disabled = true;
    const rep = await api(`/api/replays/${encodeURIComponent(name)}`);
    loadReplayObject(rep, ` [mở từ ${name}]`);
    $('resultsPanel').classList.add('hidden');
    toast(`Đã mở ${name} (${rep.snapshots.length} frames)`, 'ok');
  } catch (e) { toast(e.message, 'err'); }
  finally { $('btnOpenReplay').disabled = false; }
});

$('btnImportReplay').addEventListener('click', () => $('replayFileInput').click());
$('replayFileInput').addEventListener('change', async e => {
  const file = e.target.files?.[0];
  if (!file) return;
  try {
    const text = file.name.toLowerCase().endsWith('.gz')
      ? await new Response(file.stream().pipeThrough(new DecompressionStream('gzip'))).text()
      : await file.text();
    const rep = JSON.parse(text);
    if (!Array.isArray(rep.snapshots)) throw new Error('File JSON không đúng định dạng ReplayDocument.');
    loadReplayObject(rep, ` [import ${file.name}]`);
    $('resultsPanel').classList.add('hidden');
    toast(`Đã import ${file.name} (${rep.snapshots.length} frames)`, 'ok');
  } catch (err) { toast(err.message, 'err'); }
  e.target.value = '';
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
    <div class="kpi">AI Sanity<b>${rep.ai_sanity.passed_all ? 'PASS' : 'WARN'} (SAM:${rep.ai_sanity.wasted_expensive_sam_vs_drone_pct ?? 'N/A'}${rep.ai_sanity.wasted_expensive_sam_vs_drone_pct != null ? '%' : ''} · OK:${rep.ai_sanity.overkill_vs_mission_kill_pct}% · SSK:${rep.ai_sanity.undetected_sub_high_speed_pct}%)</b></div>
    <div class="kpi">Sự cố<b>${esc(incSummary)}</b></div>
  `;
  const pbRow = $('playbookSummaryRow');
  if (rep.initial_playbook_team_a || rep.playbook_team_a) {
    pbRow.classList.remove('hidden');
    pbRow.innerHTML = `
      <div class="pb-box"><span class="team-a">Team A Playbook:</span> ${esc(rep.initial_playbook_team_a)} → <b>${esc(rep.playbook_team_a)}</b> (${rep.playbook_switches_a} lần đổi bài)</div>
      <div class="pb-box"><span class="team-b">Team B Playbook:</span> ${esc(rep.initial_playbook_team_b)} → <b>${esc(rep.playbook_team_b)}</b> (${rep.playbook_switches_b} lần đổi bài)</div>
    `;
  } else pbRow.classList.add('hidden');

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

function fmtDict(d) {
  return Object.entries(d || {}).sort((a,b) => b[1]-a[1]).map(([k,v]) => `${k}=${v}`).join(', ') || '—';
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
  const fdARange = b.first_detect_a_min_s >= 0 ? ` (${b.first_detect_a_min_s}–${b.first_detect_a_max_s}s)` : '';
  const fdBRange = b.first_detect_b_min_s >= 0 ? ` (${b.first_detect_b_min_s}–${b.first_detect_b_max_s}s)` : '';
  $('kpiRow').innerHTML = `
    <div class="kpi">Thời lượng TB<b>${fmtTime(b.avg_duration_s)}</b></div>
    <div class="kpi">1st Detect A/B<b>${b.avg_first_detect_a_s}s${fdARange} / ${b.avg_first_detect_b_s}s${fdBRange}</b></div>
    <div class="kpi">Ammo Burn TB A/B<b>${b.avg_ammo_cost_a} / ${b.avg_ammo_cost_b}</b></div>
    <div class="kpi">AI Sanity<b>SAM:${b.ai_sanity.wasted_sam_pct ?? 'N/A'}${b.ai_sanity.wasted_sam_pct != null ? '%' : ''} · OK:${b.ai_sanity.overkill_pct}% · SSK:${b.ai_sanity.undet_ssk_fast_pct}%</b></div>
    <div class="kpi">End Reasons<b>${esc(fmtDict(b.end_reasons))}</b></div>
    <div class="kpi">Sự cố/${b.runs} trận<b>${esc(incChip)}</b></div>
  `;
  const pbRow = $('playbookSummaryRow');
  pbRow.classList.remove('hidden');
  pbRow.innerHTML = `
    <div class="pb-box"><span class="team-a">Playbooks A Init (sw TB=${b.avg_switches_a ?? 0}):</span> ${esc(fmtDict(b.playbooks_a_init))}</div>
    <div class="pb-box"><span class="team-b">Playbooks B Init (sw TB=${b.avg_switches_b ?? 0}):</span> ${esc(fmtDict(b.playbooks_b_init))}</div>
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

// ---------------- CANVAS REPLAY VIEWER & HOVER HUD ----------------
const simCanvas = $('simCanvas');
const simCtx = simCanvas.getContext('2d');
const markerCanvas = $('timelineMarkers');
const markerCtx = markerCanvas.getContext('2d');

function resizeSimCanvas() {
  const wrap = simCanvas.parentElement;
  if (!wrap.clientWidth) return;
  simCanvas.width = wrap.clientWidth * devicePixelRatio;
  simCanvas.height = wrap.clientHeight * devicePixelRatio;
  simCtx.setTransform(devicePixelRatio, 0, 0, devicePixelRatio, 0, 0);
  drawSim();
  drawTimelineMarkers();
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
for (const id of ['chkSensors','chkLabels','chkTrails','chkMunLabels','chkIslands','chkEwSonar']) {
  $(id).addEventListener('change', drawSim);
}
$('btnResetView').addEventListener('click', () => { zoom = 1; panX = 0; panY = 0; drawSim(); });
function togglePlay() {
  if (!replay) return;
  playing = !playing;
  $('btnPlay').textContent = playing ? 'Pause' : 'Play';
  lastFrame = performance.now();
}
function stepFrame(delta) {
  if (!replay) return;
  playing = false; $('btnPlay').textContent = 'Play';
  snapIdx = Math.max(0, Math.min(replay.snapshots.length - 1, snapIdx + delta));
  $('scrubber').value = snapIdx;
  drawSim(); updateLiveSidebar();
}
$('btnPlay').addEventListener('click', togglePlay);
$('btnStepBack').addEventListener('click', () => stepFrame(-1));
$('btnStepFwd').addEventListener('click', () => stepFrame(1));
$('scrubber').addEventListener('input', () => { snapIdx = Number($('scrubber').value); drawSim(); updateLiveSidebar(); });

document.addEventListener('keydown', e => {
  const tag = document.activeElement?.tagName;
  if (tag === 'INPUT' || tag === 'SELECT' || tag === 'TEXTAREA') return;
  if (!$('tab-sim').classList.contains('active') || !replay) return;
  if (e.code === 'Space') { e.preventDefault(); togglePlay(); }
  else if (e.code === 'ArrowLeft') { e.preventDefault(); stepFrame(-1); }
  else if (e.code === 'ArrowRight') { e.preventDefault(); stepFrame(1); }
});

document.querySelectorAll('#evtFilters .ef-btn').forEach(btn => {
  btn.addEventListener('click', () => {
    document.querySelectorAll('#evtFilters .ef-btn').forEach(b => b.classList.remove('active'));
    btn.classList.add('active');
    evtFilter = btn.dataset.ef;
    updateLiveSidebar();
  });
});

simCanvas.addEventListener('wheel', e => {
  e.preventDefault();
  if (!replay) return;
  const rect = simCanvas.getBoundingClientRect();
  const mx = e.clientX - rect.left, my = e.clientY - rect.top;
  const factor = e.deltaY < 0 ? 1.18 : 0.85;
  const newZoom = Math.max(0.5, Math.min(12, zoom * factor));
  const w = simCanvas.clientWidth, h = simCanvas.clientHeight, pad = 26;
  const baseScale = Math.min((w - pad*2) / replay.width_m, (h - pad*2) / replay.height_m);
  const oldScale = baseScale * zoom, newScale = baseScale * newZoom;
  const oldOx = (w - replay.width_m * oldScale) / 2 + panX;
  const oldOy = (h - replay.height_m * oldScale) / 2 + panY;
  const worldX = (mx - oldOx) / oldScale;
  const worldY = replay.height_m - (my - oldOy) / oldScale;
  const newOx = mx - worldX * newScale;
  const newOy = my - (replay.height_m - worldY) * newScale;
  panX = newOx - (w - replay.width_m * newScale) / 2;
  panY = newOy - (h - replay.height_m * newScale) / 2;
  zoom = newZoom;
  drawSim();
}, { passive: false });

simCanvas.addEventListener('mousedown', e => {
  dragging = true; dragMoved = false;
  dragStart = { x: e.clientX - panX, y: e.clientY - panY };
  simCanvas.classList.add('dragging');
});
window.addEventListener('mousemove', e => {
  if (dragging) {
    const nx = e.clientX - dragStart.x, ny = e.clientY - dragStart.y;
    if (Math.hypot(nx - panX, ny - panY) > 3) dragMoved = true;
    panX = nx; panY = ny;
    drawSim();
  }
});
window.addEventListener('mouseup', () => {
  dragging = false;
  simCanvas.classList.remove('dragging');
});

simCanvas.addEventListener('mousemove', e => {
  const rect = simCanvas.getBoundingClientRect();
  mousePos = { x: e.clientX - rect.left, y: e.clientY - rect.top };
  if (!dragging) {
    updateHoverTarget();
    drawSim();
  }
});
simCanvas.addEventListener('mouseleave', () => {
  mousePos = null;
  hoveredEntity = null;
  $('canvasTooltip').classList.add('hidden');
  drawSim();
});
simCanvas.addEventListener('click', () => {
  if (dragMoved || !replay) return;
  updateHoverTarget();
  if (hoveredEntity && (hoveredEntity.kind === 'munition' || hoveredEntity.kind === 'unit')) {
    pinnedEntity = { kind: hoveredEntity.kind, id: hoveredEntity.id };
    renderPinnedInspector();
    drawSim();
  } else {
    pinnedEntity = null;
    $('pinnedInspector').classList.add('hidden');
    drawSim();
  }
});

function estimateMunitionKinematics(m, prevSnap) {
  let speed = m.speed_mps;
  let heading = m.heading;
  if ((!Number.isFinite(speed) || speed <= 0) && prevSnap) {
    const pm = prevSnap.munitions?.find(x => x.id === m.id);
    const dt = (replay.snapshots[snapIdx].time_s - prevSnap.time_s);
    if (pm && dt > 0.05) {
      const dx = m.x - pm.x, dy = m.y - pm.y;
      speed = Math.hypot(dx, dy) / dt;
      heading = Math.atan2(dy, dx);
    }
  }
  return { speed: Number.isFinite(speed) ? speed : 0, heading: Number.isFinite(heading) ? heading : 0 };
}

function updateHoverTarget() {
  if (!replay || !mousePos || !lastViewTransform || !replay.snapshots.length) {
    hoveredEntity = null;
    $('canvasTooltip').classList.add('hidden');
    return;
  }
  const snap = replay.snapshots[snapIdx];
  const { toX, toY } = lastViewTransform;
  let best = null;
  let bestDist = 14;

  // Priority 1: Munitions (closest within 14px)
  for (const m of snap.munitions || []) {
    const sx = toX(m.x), sy = toY(m.y);
    const d = Math.hypot(mousePos.x - sx, mousePos.y - sy);
    if (d <= bestDist) {
      bestDist = d;
      best = { kind: 'munition', id: m.id, data: m, sx, sy };
    }
  }
  // Priority 2: Visible Units (hide stowed rearming aircraft from hit-test)
  if (!best) {
    bestDist = 15;
    for (const u of snap.units || []) {
      if (u.air_state === 'rearming') continue;
      if (viewMode === 'a' && u.team !== 0) continue;
      if (viewMode === 'b' && u.team !== 1) continue;
      const sx = toX(u.x), sy = toY(u.y);
      const d = Math.hypot(mousePos.x - sx, mousePos.y - sy);
      if (d <= bestDist) {
        bestDist = d;
        best = { kind: 'unit', id: u.id, data: u, sx, sy };
      }
    }
  }
  // Priority 3: FoW Tracks
  if (!best && (viewMode === 'a' || viewMode === 'b')) {
    const trks = viewMode === 'a' ? snap.tracks_a : snap.tracks_b;
    bestDist = 14;
    for (const tr of trks || []) {
      const sx = toX(tr.x), sy = toY(tr.y);
      const d = Math.hypot(mousePos.x - sx, mousePos.y - sy);
      if (d <= bestDist) {
        bestDist = d;
        best = { kind: 'track', id: tr.target_id, data: tr, sx, sy };
      }
    }
  }

  hoveredEntity = best;
  const tt = $('canvasTooltip');
  if (!best) {
    tt.classList.add('hidden');
    return;
  }
  tt.innerHTML = buildInspectorHtml(best.kind, best.data, snap, false);
  tt.classList.remove('hidden');

  const wrap = $('canvasWrap');
  const tw = tt.offsetWidth || 260, th = tt.offsetHeight || 160;
  let left = mousePos.x + 16;
  let top = mousePos.y + 16;
  if (left + tw > wrap.clientWidth - 6) left = Math.max(6, mousePos.x - tw - 14);
  if (top + th > wrap.clientHeight - 6) top = Math.max(6, mousePos.y - th - 14);
  tt.style.left = `${left}px`;
  tt.style.top = `${top}px`;
}

function buildInspectorHtml(kind, data, snap, isPinned) {
  const closeBtn = isPinned ? `<button class="pin-close" id="btnUnpin" title="Bỏ ghim">×</button>` : '';
  if (kind === 'munition') {
    const m = data;
    const prevSnap = snapIdx > 0 ? replay.snapshots[snapIdx - 1] : null;
    const kin = estimateMunitionKinematics(m, prevSnap);
    const wSpec = db?.weapons?.find(w => w.id === m.weapon_id);
    const teamCls = m.team === 0 ? 'team-a' : 'team-b';
    const teamName = m.team === 0 ? 'Team A' : 'Team B';
    const isTorp = m.type === 'torpedo';
    const isHyp = m.is_hypersonic ?? wSpec?.is_hypersonic ?? false;
    const isBal = m.is_ballistic ?? wSpec?.is_ballistic ?? false;
    const isInt = m.is_interceptor ?? (m.intercept_target_munition_id >= 0);
    const shooter = m.shooter_callsign || '(legacy replay)';
    const tgtLabel = m.target_label || (m.target_unit_id >= 0 ? `#${m.target_unit_id}` : '—');
    const seeker = m.seeker_type || wSpec?.seeker_type || '—';
    const midc = m.midcourse || wSpec?.midcourse_guidance || '—';
    const spdText = isTorp
      ? `${kin.speed.toFixed(1)} m/s (${(kin.speed * 1.94384).toFixed(1)} kt)`
      : `${kin.speed.toFixed(0)} m/s (Mach ${(kin.speed / 340.3).toFixed(2)})`;
    const zText = m.z < 0 ? `${m.z.toFixed(0)} m (sâu)` : `${m.z.toFixed(0)} m`;
    const phase = m.phase_name || '—';
    const fltText = Number.isFinite(m.flight_time_s) && m.flight_time_s >= 0
      ? `${m.flight_time_s.toFixed(1)}s · ${((m.traveled_m || 0) / 1000).toFixed(1)} km`
      : '—';
    const ttiText = Number.isFinite(m.tti_s) && m.tti_s >= 0 ? `~${m.tti_s.toFixed(1)}s` : '—';

    const chips = [];
    if (isHyp) chips.push(`<span class="hud-chip hyp">HYPERSONIC</span>`);
    if (isBal) chips.push(`<span class="hud-chip hyp">BALLISTIC</span>`);
    if (isInt) chips.push(`<span class="hud-chip ok">INTERCEPTOR</span>`);
    if (m.seeker_locked) chips.push(`<span class="hud-chip ok">SEEKER LOCK</span>`);
    if (m.detected_by_enemy) chips.push(`<span class="hud-chip warn">DETECTED</span>`);
    if (m.datalink_jammed) chips.push(`<span class="hud-chip ew">DL JAMMED</span>`);
    if (m.jammed_ins_fallback) chips.push(`<span class="hud-chip ew">INS FALLBACK</span>`);
    if (m.home_on_jam_locked) chips.push(`<span class="hud-chip danger">HOJ LOCK</span>`);
    if (m.soft_kill_attempted) chips.push(`<span class="hud-chip warn">SOFT-KILL</span>`);
    if ((m.pending_interceptors || 0) > 0) chips.push(`<span class="hud-chip danger">SAM CHẶN: ${m.pending_interceptors}</span>`);

    return `
      <div class="tt-head">
        <span class="tt-title ${teamCls}">${esc(m.weapon_id)} <span class="muted">#${m.id}</span></span>
        <span><span class="hud-chip">${esc(m.type.toUpperCase())}</span> ${closeBtn}</span>
      </div>
      <div class="tt-route">${esc(shooter)} → <b>${esc(tgtLabel)}</b> <span class="muted">(${teamName})</span></div>
      <div class="tt-grid">
        <span class="tt-k">Tốc độ</span><span class="tt-v">${spdText}</span>
        <span class="tt-k">Độ cao / sâu</span><span class="tt-v">${zText}</span>
        <span class="tt-k">Pha bay</span><span class="tt-v">${esc(phase)}</span>
        <span class="tt-k">Đã bay</span><span class="tt-v">${fltText}</span>
        <span class="tt-k">TTI ước tính</span><span class="tt-v">${ttiText}</span>
        <span class="tt-k">Đầu dò / Giữa</span><span class="tt-v">${esc(seeker)} / ${esc(midc)}</span>
      </div>
      ${chips.length ? `<div class="tt-chips">${chips.join('')}</div>` : ''}
    `;
  }
  if (kind === 'unit') {
    const u = data;
    const teamCls = u.team === 0 ? 'team-a' : 'team-b';
    const spd = u.domain === 'air' ? fmtSpeedAir(u.speed_mps || 0) : fmtSpeedSea(u.speed_mps || 0);
    const chips = [];
    if (u.sunk) chips.push(`<span class="hud-chip danger">SUNK</span>`);
    else if (u.mission_killed) chips.push(`<span class="hud-chip warn">MISSION KILLED</span>`);
    if (u.radar_on) chips.push(`<span class="hud-chip ok">RADAR ON</span>`);
    if (u.jamming_on) chips.push(`<span class="hud-chip ew">JAMMING</span>`);
    if (u.active_sonar_on) chips.push(`<span class="hud-chip warn">ACTIVE SONAR</span>`);
    if (u.snorkel) chips.push(`<span class="hud-chip warn">SNORKEL</span>`);
    if (u.is_feint) chips.push(`<span class="hud-chip ew">FEINT</span>`);
    if (u.air_state && u.domain === 'air') chips.push(`<span class="hud-chip">${esc(u.air_state.toUpperCase())}</span>`);
    const subsys = u.sensors_pct !== undefined
      ? `S:${u.sensors_pct}% W:${u.weapons_pct}% P:${u.propulsion_pct}%${u.flight_deck_hp_pct > 0 ? ` D:${u.flight_deck_hp_pct}%` : ''}`
      : '—';
    const resLbl = u.domain === 'subsurface' ? 'Pin' : (u.domain === 'air' ? 'Nhiên liệu' : 'Hành trình');
    const resVal = u.domain === 'subsurface' ? `${u.battery_pct}%` : `${u.fuel_pct ?? 100}%`;
    return `
      <div class="tt-head">
        <span class="tt-title ${teamCls}">${esc(u.callsign)}</span>
        <span><span class="hud-chip">${esc(u.platform_id || u.domain)}</span> ${closeBtn}</span>
      </div>
      <div class="tt-grid">
        <span class="tt-k">Hull / Tốc độ</span><span class="tt-v">${u.hull_pct.toFixed(1)}% · ${spd}</span>
        <span class="tt-k">Độ cao / sâu</span><span class="tt-v">${u.z.toFixed(0)} m</span>
        <span class="tt-k">Đạn còn / ${resLbl}</span><span class="tt-v">${u.ammo_left} · ${resVal}</span>
        <span class="tt-k">Hệ thống phụ</span><span class="tt-v">${subsys}</span>
      </div>
      ${chips.length ? `<div class="tt-chips">${chips.join('')}</div>` : ''}
    `;
  }
  const tr = data;
  const lvlTxt = tr.level === 3 ? 'FireControl (L3)' : tr.level === 2 ? 'Coarse (L2)' : 'BearingOnly (L1)';
  const chips = [];
  if (tr.is_classified) chips.push(`<span class="hud-chip ok">CLASSIFIED</span>`);
  if (tr.is_false_ghost) chips.push(`<span class="hud-chip ew">DRFM GHOST</span>`);
  if (tr.is_sub_launch_datum) chips.push(`<span class="hud-chip warn">SUB DATUM</span>`);
  if (tr.is_dead_reckoned) chips.push(`<span class="hud-chip">DR</span>`);
  if (tr.has_active_emitter) chips.push(`<span class="hud-chip danger">EMITTER</span>`);
  return `
    <div class="tt-head"><span class="tt-title">Track #${tr.target_id}</span><span class="hud-chip">${esc(lvlTxt)}</span></div>
    <div class="tt-grid">
      <span class="tt-k">Nhận diện</span><span class="tt-v">${esc(tr.target_callsign || tr.domain || '—')}</span>
      <span class="tt-k">Sai số CEP</span><span class="tt-v">${((tr.uncertainty_m || 0) / 1000).toFixed(1)} km</span>
    </div>
    ${chips.length ? `<div class="tt-chips">${chips.join('')}</div>` : ''}
  `;
}

function renderPinnedInspector() {
  const el = $('pinnedInspector');
  if (!pinnedEntity || !replay || !replay.snapshots.length) {
    el.classList.add('hidden');
    return;
  }
  const snap = replay.snapshots[snapIdx];
  const item = pinnedEntity.kind === 'munition'
    ? (snap.munitions || []).find(m => m.id === pinnedEntity.id)
    : (snap.units || []).find(u => u.id === pinnedEntity.id);
  if (!item) {
    el.innerHTML = `<div class="tt-head"><span class="tt-title muted">Đã kết thúc #${pinnedEntity.id}</span><button class="pin-close" id="btnUnpin">×</button></div><div class="muted">Quả đạn / đơn vị không còn hoạt động ở frame này.</div>`;
    el.classList.remove('hidden');
    el.querySelector('#btnUnpin')?.addEventListener('click', () => { pinnedEntity = null; el.classList.add('hidden'); drawSim(); });
    return;
  }
  el.innerHTML = buildInspectorHtml(pinnedEntity.kind, item, snap, true);
  el.classList.remove('hidden');
  el.querySelector('#btnUnpin')?.addEventListener('click', () => { pinnedEntity = null; el.classList.add('hidden'); drawSim(); });
}

function drawUnitIcon(ctx, u, x, y, col) {
  const tags = u.role_tags || [];
  ctx.save();
  ctx.translate(x, y);
  ctx.globalAlpha = u.sunk ? 0.30 : (u.air_state === 'rtb' ? 0.72 : 1.0);
  ctx.fillStyle = u.mission_killed ? '#fbbf24' : col;
  ctx.strokeStyle = col;
  ctx.lineWidth = 1.4;
  if (u.domain === 'surface') {
    if (tags.includes('carrier') || tags.includes('cvn')) {
      ctx.fillRect(-8, -5, 16, 10);
      ctx.strokeStyle = '#fff'; ctx.lineWidth = 1;
      ctx.strokeRect(-8, -5, 16, 10);
    } else if (tags.includes('cruiser')) {
      ctx.beginPath(); ctx.moveTo(0, -7); ctx.lineTo(7, 0); ctx.lineTo(0, 7); ctx.lineTo(-7, 0); ctx.closePath(); ctx.fill();
    } else if (tags.includes('usv')) {
      ctx.fillRect(-3, -3, 6, 6);
    } else {
      ctx.fillRect(-5, -5, 10, 10);
    }
  } else if (u.domain === 'subsurface') {
    ctx.beginPath(); ctx.arc(0, 0, 5, 0, Math.PI * 2); ctx.fill();
    ctx.beginPath(); ctx.moveTo(-6, 0); ctx.lineTo(6, 0); ctx.strokeStyle = '#071019'; ctx.lineWidth = 1.5; ctx.stroke();
    if (u.snorkel) { ctx.strokeStyle = '#fbbf24'; ctx.lineWidth = 1.5; ctx.beginPath(); ctx.arc(0, 0, 8, 0, Math.PI * 2); ctx.stroke(); }
  } else {
    const ang = Number.isFinite(u.heading) ? -u.heading + Math.PI / 2 : 0;
    ctx.rotate(ang);
    if (tags.includes('aew')) {
      ctx.beginPath(); ctx.arc(0, 0, 6, 0, Math.PI * 2); ctx.strokeStyle = '#fde047'; ctx.lineWidth = 1.6; ctx.stroke();
      ctx.beginPath(); ctx.arc(0, 0, 3, 0, Math.PI * 2); ctx.fill();
    } else if (tags.includes('bomber')) {
      ctx.beginPath(); ctx.moveTo(0, -8); ctx.lineTo(7, 5); ctx.lineTo(0, 2); ctx.lineTo(-7, 5); ctx.closePath(); ctx.fill();
    } else if (tags.includes('heli')) {
      ctx.beginPath(); ctx.moveTo(-6, -4); ctx.lineTo(6, 4); ctx.moveTo(6, -4); ctx.lineTo(-6, 4); ctx.stroke();
      ctx.beginPath(); ctx.arc(0, 0, 2.6, 0, Math.PI * 2); ctx.fill();
    } else if (tags.includes('uav')) {
      ctx.beginPath(); ctx.moveTo(0, -6); ctx.lineTo(5, 4); ctx.lineTo(-5, 4); ctx.closePath(); ctx.stroke();
    } else {
      ctx.beginPath(); ctx.moveTo(0, -6); ctx.lineTo(5, 5); ctx.lineTo(-5, 5); ctx.closePath(); ctx.fill();
    }
  }
  ctx.restore();
}

function drawSim() {
  const w = simCanvas.clientWidth, h = simCanvas.clientHeight;
  simCtx.clearRect(0, 0, w, h);
  if (!replay || !replay.snapshots?.length) {
    $('hudPlaybooks').classList.add('hidden');
    $('munCountBadge').textContent = '0 đạn bay';
    return;
  }
  const snap = replay.snapshots[snapIdx];
  const prevSnap = snapIdx > 0 ? replay.snapshots[snapIdx - 1] : null;
  const pad = 26;
  const baseScale = Math.min((w - pad*2) / replay.width_m, (h - pad*2) / replay.height_m);
  const scale = baseScale * zoom;
  const ox = (w - replay.width_m * scale) / 2 + panX;
  const oy = (h - replay.height_m * scale) / 2 + panY;
  const toX = x => ox + x * scale;
  const toY = y => oy + (replay.height_m - y) * scale;
  lastViewTransform = { toX, toY, scale };

  // Tactical grid (adaptive spacing)
  const gridStep = replay.width_m >= 800000 ? 100000 : 50000;
  simCtx.strokeStyle = 'rgba(30,58,86,0.38)'; simCtx.lineWidth = 1;
  for (let gx = 0; gx <= replay.width_m; gx += gridStep) {
    simCtx.beginPath(); simCtx.moveTo(toX(gx), toY(0)); simCtx.lineTo(toX(gx), toY(replay.height_m)); simCtx.stroke();
  }
  for (let gy = 0; gy <= replay.height_m; gy += gridStep) {
    simCtx.beginPath(); simCtx.moveTo(toX(0), toY(gy)); simCtx.lineTo(toX(replay.width_m), toY(gy)); simCtx.stroke();
  }
  simCtx.strokeStyle = 'rgba(56,189,248,0.22)';
  simCtx.strokeRect(toX(0), toY(replay.height_m), replay.width_m * scale, replay.height_m * scale);

  const showSensors = $('chkSensors').checked;
  const showLabels = $('chkLabels').checked;
  const showTrails = $('chkTrails').checked;
  const showMunLabels = $('chkMunLabels').checked;
  const showIslands = $('chkIslands').checked;
  const showEwSonar = $('chkEwSonar').checked;

  // Islands, Bathymetry Shelves, Active Weather Fronts, Mission Goal & Objective Zone
  if (showIslands) {
    for (const bz of replay.bathymetry_zones || []) {
      const bx = toX(bz.x), by = toY(bz.y), br = Math.max(6, bz.radius_m * scale);
      simCtx.save();
      simCtx.fillStyle = 'rgba(14, 116, 144, 0.12)';
      simCtx.strokeStyle = 'rgba(56, 189, 248, 0.35)';
      simCtx.setLineDash([4, 4]);
      simCtx.lineWidth = 1;
      simCtx.beginPath(); simCtx.arc(bx, by, br, 0, Math.PI * 2); simCtx.fill(); simCtx.stroke();
      simCtx.setLineDash([]);
      simCtx.fillStyle = 'rgba(125, 211, 252, 0.72)'; simCtx.font = '9px monospace';
      simCtx.fillText(`${bz.water_depth_m}m shelf`, bx - br * 0.45, by + br - 4);
      simCtx.restore();
    }
    for (const isl of replay.islands || []) {
      const ix = toX(isl.x), iy = toY(isl.y), r = Math.max(4, isl.radius_m * scale);
      simCtx.fillStyle = 'rgba(52, 74, 58, 0.72)';
      simCtx.strokeStyle = 'rgba(134, 189, 130, 0.65)';
      simCtx.lineWidth = 1.2;
      simCtx.beginPath(); simCtx.arc(ix, iy, r, 0, Math.PI * 2); simCtx.fill(); simCtx.stroke();
      simCtx.fillStyle = '#bbf7d0'; simCtx.font = '10px monospace';
      simCtx.fillText(`${isl.name} (${isl.elevation_m}m)`, ix - r * 0.6, iy + 3);
    }
    if (replay.mission_goal && replay.mission_goal.profile !== 'standard') {
      const mg = replay.mission_goal;
      simCtx.strokeStyle = 'rgba(52,211,153,0.65)';
      simCtx.lineWidth = 1.6;
      simCtx.setLineDash([7, 4]);
      simCtx.beginPath(); simCtx.arc(toX(mg.goal_x), toY(mg.goal_y), mg.goal_radius_m * scale, 0, Math.PI * 2); simCtx.stroke();
      simCtx.setLineDash([]);
      simCtx.fillStyle = '#6ee7b7'; simCtx.font = 'bold 10px monospace';
      simCtx.fillText(`GOAL: ${mg.profile}`, toX(mg.goal_x) - 36, toY(mg.goal_y) - mg.goal_radius_m * scale - 4);
    }
    simCtx.strokeStyle = 'rgba(251,191,36,0.42)'; simCtx.setLineDash([5, 4]);
    simCtx.beginPath(); simCtx.arc(toX(replay.objective_x), toY(replay.objective_y), replay.objective_radius_m * scale, 0, Math.PI * 2); simCtx.stroke();
    simCtx.setLineDash([]);
  }
  for (const wf of snap.active_fronts || []) {
    const fx = toX(wf.x), fy = toY(wf.y), fr = Math.max(10, wf.radius_m * scale);
    simCtx.save();
    simCtx.fillStyle = wf.weather === 'storm' ? 'rgba(99, 102, 241, 0.16)' : 'rgba(148, 163, 184, 0.14)';
    simCtx.strokeStyle = wf.weather === 'storm' ? 'rgba(129, 140, 248, 0.65)' : 'rgba(203, 213, 225, 0.48)';
    simCtx.setLineDash([8, 5]);
    simCtx.lineWidth = 1.6;
    simCtx.beginPath(); simCtx.arc(fx, fy, fr, 0, Math.PI * 2); simCtx.fill(); simCtx.stroke();
    simCtx.setLineDash([]);
    simCtx.fillStyle = '#c7d2fe'; simCtx.font = 'bold 10px monospace';
    simCtx.fillText(`${wf.name} (${wf.weather.toUpperCase()} +${wf.sea_state_add}SS)`, fx - fr * 0.55, fy - fr + 14);
    simCtx.restore();
  }

  // Sonobuoys & Sub Launch Datums
  if (showEwSonar) {
    for (const sb of snap.sonobuoys || []) {
      const sx = toX(sb.x), sy = toY(sb.y);
      simCtx.strokeStyle = sb.team === 0 ? 'rgba(56,189,248,0.18)' : 'rgba(248,113,113,0.18)';
      simCtx.beginPath(); simCtx.arc(sx, sy, Math.max(3, sb.range_m * scale), 0, Math.PI * 2); simCtx.stroke();
      simCtx.fillStyle = sb.team === 0 ? '#7dd3fc' : '#fca5a5';
      simCtx.beginPath(); simCtx.arc(sx, sy, 1.5, 0, Math.PI * 2); simCtx.fill();
    }
    for (const dt of snap.sub_datums || []) {
      if (viewMode === 'a' && dt.team !== 0) continue;
      if (viewMode === 'b' && dt.team !== 1) continue;
      simCtx.strokeStyle = 'rgba(251,146,60,0.75)';
      simCtx.setLineDash([3, 3]);
      simCtx.beginPath(); simCtx.arc(toX(dt.x), toY(dt.y), Math.max(8, 12000 * scale), 0, Math.PI * 2); simCtx.stroke();
      simCtx.setLineDash([]);
    }
  }

  // FoW tracks
  if (viewMode === 'a' || viewMode === 'b') {
    const trks = viewMode === 'a' ? snap.tracks_a : snap.tracks_b;
    const col = viewMode === 'a' ? '#f87171' : '#38bdf8';
    for (const tr of trks || []) {
      const x = toX(tr.x), y = toY(tr.y);
      if (tr.is_false_ghost) {
        simCtx.strokeStyle = '#c084fc';
        simCtx.setLineDash([3, 2]);
        simCtx.beginPath(); simCtx.moveTo(x, y-7); simCtx.lineTo(x+7, y); simCtx.lineTo(x, y+7); simCtx.lineTo(x-7, y); simCtx.closePath(); simCtx.stroke();
        simCtx.setLineDash([]);
        if (showLabels) { simCtx.fillStyle = '#d8b4fe'; simCtx.font = '9.5px monospace'; simCtx.fillText('GHOST', x+9, y+3); }
        continue;
      }
      simCtx.strokeStyle = tr.level === 3 ? col : (tr.is_classified ? '#fbbf24' : 'rgba(251,191,36,0.55)');
      if (tr.level < 3) {
        simCtx.setLineDash([4, 3]); simCtx.beginPath(); simCtx.arc(x, y, Math.max(8, (tr.uncertainty_m || 0) * scale), 0, Math.PI * 2); simCtx.stroke(); simCtx.setLineDash([]);
      } else simCtx.strokeRect(x - 6, y - 6, 12, 12);
      if (showLabels) {
        simCtx.fillStyle = col; simCtx.font = '10px monospace';
        const name = tr.is_classified && tr.target_callsign ? tr.target_callsign : `TRK#${tr.target_id}`;
        simCtx.fillText(`${name} L${tr.level}`, x + 9, y + 3);
      }
    }
  }

  // Count stowed aircraft per carrier
  const stowedCounts = new Map();
  for (const u of snap.units || []) {
    if (u.air_state === 'rearming' && u.home_ship_id >= 0 && !u.sunk) {
      stowedCounts.set(u.home_ship_id, (stowedCounts.get(u.home_ship_id) || 0) + 1);
    }
  }

  // Draw units
  for (const u of snap.units || []) {
    if (u.air_state === 'rearming') continue;
    if (viewMode === 'a' && u.team !== 0) continue;
    if (viewMode === 'b' && u.team !== 1) continue;
    const x = toX(u.x), y = toY(u.y), col = u.team === 0 ? '#38bdf8' : '#f87171';
    if (showSensors && !u.sunk && u.radar_on && u.radar_range_m > 0) {
      simCtx.strokeStyle = u.team === 0 ? 'rgba(56,189,248,0.12)' : 'rgba(248,113,113,0.12)';
      simCtx.setLineDash([4, 4]); simCtx.beginPath(); simCtx.arc(x, y, u.radar_range_m * scale, 0, Math.PI * 2); simCtx.stroke(); simCtx.setLineDash([]);
    }
    if (showEwSonar && !u.sunk && u.jamming_on) {
      simCtx.strokeStyle = 'rgba(192,132,252,0.55)';
      simCtx.lineWidth = 1.2;
      simCtx.setLineDash([2, 3]);
      simCtx.beginPath(); simCtx.arc(x, y, Math.max(12, 40000 * scale), 0, Math.PI * 2); simCtx.stroke();
      simCtx.setLineDash([]);
    }
    drawUnitIcon(simCtx, u, x, y, col);
    if (showLabels) {
      simCtx.fillStyle = u.sunk ? '#64748b' : '#e2e8f0'; simCtx.font = '10px monospace';
      const stowed = stowedCounts.get(u.id);
      const suffix = `${u.sunk ? '[X]' : u.mission_killed ? '[MK]' : ''}${stowed ? ` [✈${stowed}]` : ''}${u.air_state === 'rtb' ? ' [RTB]' : ''}`;
      simCtx.fillText(`${u.callsign}${suffix}`, x + 9, y + 3);
    }
  }

  // Munition trails (last 10 snapshots)
  if (showTrails && snapIdx > 0) {
    const startIdx = Math.max(0, snapIdx - 10);
    const activeIds = new Set((snap.munitions || []).map(m => m.id));
    const paths = new Map();
    for (let si = startIdx; si <= snapIdx; si++) {
      for (const m of replay.snapshots[si].munitions || []) {
        if (!activeIds.has(m.id)) continue;
        if (!paths.has(m.id)) paths.set(m.id, { team: m.team, type: m.type, hyp: m.is_hypersonic, pts: [] });
        paths.get(m.id).pts.push([toX(m.x), toY(m.y)]);
      }
    }
    simCtx.lineWidth = 1.2;
    for (const p of paths.values()) {
      if (p.pts.length < 2) continue;
      simCtx.strokeStyle = p.type === 'sam' ? 'rgba(167,243,208,0.35)'
        : p.type === 'torpedo' ? 'rgba(253,224,71,0.45)'
        : p.hyp ? 'rgba(251,146,60,0.62)'
        : (p.team === 0 ? 'rgba(125,211,252,0.45)' : 'rgba(252,165,165,0.45)');
      simCtx.beginPath();
      simCtx.moveTo(p.pts[0][0], p.pts[0][1]);
      for (let i = 1; i < p.pts.length; i++) simCtx.lineTo(p.pts[i][0], p.pts[i][1]);
      simCtx.stroke();
    }
  }

  // Munitions (shaped + heading-oriented + EW warning ring)
  for (const m of snap.munitions || []) {
    const x = toX(m.x), y = toY(m.y);
    const kin = estimateMunitionKinematics(m, prevSnap);
    const fill = m.type === 'sam' ? '#6ee7b7'
      : m.type === 'torpedo' ? '#fde047'
      : m.type === 'arm' ? '#c084fc'
      : m.type === 'aam' ? '#67e8f9'
      : (m.is_hypersonic || m.is_ballistic) ? '#fb923c'
      : (m.team === 0 ? '#7dd3fc' : '#fca5a5');

    simCtx.save();
    simCtx.translate(x, y);
    simCtx.fillStyle = fill;
    if (m.type === 'sam') {
      simCtx.beginPath(); simCtx.arc(0, 0, 2.5, 0, Math.PI * 2); simCtx.fill();
    } else if (m.is_hypersonic || m.is_ballistic) {
      simCtx.rotate(-kin.heading + Math.PI / 2);
      simCtx.beginPath(); simCtx.moveTo(0, -6); simCtx.lineTo(4.5, 4); simCtx.lineTo(-4.5, 4); simCtx.closePath(); simCtx.fill();
    } else if (m.type === 'torpedo') {
      simCtx.rotate(-kin.heading);
      simCtx.fillRect(-4, -1.6, 8, 3.2);
    } else {
      simCtx.rotate(-kin.heading + Math.PI / 2);
      simCtx.beginPath(); simCtx.moveTo(0, -5); simCtx.lineTo(3.5, 3.5); simCtx.lineTo(0, 1.5); simCtx.lineTo(-3.5, 3.5); simCtx.closePath(); simCtx.fill();
    }
    simCtx.restore();

    if (m.datalink_jammed || m.home_on_jam_locked) {
      simCtx.strokeStyle = m.home_on_jam_locked ? '#ef4444' : '#c084fc';
      simCtx.lineWidth = 1.2;
      simCtx.beginPath(); simCtx.arc(x, y, 7, 0, Math.PI * 2); simCtx.stroke();
    }
    if (showMunLabels) {
      simCtx.fillStyle = fill; simCtx.font = '9px monospace';
      simCtx.fillText(m.weapon_id, x + 6, y - 4);
    }
  }

  // Highlight vector & ring for hovered or pinned entity
  const focusList = [];
  if (pinnedEntity) {
    const pItem = pinnedEntity.kind === 'munition'
      ? (snap.munitions || []).find(m => m.id === pinnedEntity.id)
      : (snap.units || []).find(u => u.id === pinnedEntity.id);
    if (pItem) focusList.push({ kind: pinnedEntity.kind, data: pItem, color: '#fbbf24' });
  }
  if (hoveredEntity && (!pinnedEntity || hoveredEntity.id !== pinnedEntity.id || hoveredEntity.kind !== pinnedEntity.kind)) {
    focusList.push({ kind: hoveredEntity.kind, data: hoveredEntity.data, color: '#22d3ee' });
  }
  for (const f of focusList) {
    const fx = toX(f.data.x), fy = toY(f.data.y);
    simCtx.strokeStyle = f.color;
    simCtx.lineWidth = 1.8;
    simCtx.beginPath(); simCtx.arc(fx, fy, 11, 0, Math.PI * 2); simCtx.stroke();
    if (f.kind === 'munition') {
      const m = f.data;
      // Line from shooter (if alive in snapshot)
      if (m.shooter_callsign) {
        const sh = (snap.units || []).find(u => u.callsign === m.shooter_callsign);
        if (sh) {
          simCtx.strokeStyle = 'rgba(148,163,184,0.45)';
          simCtx.setLineDash([3, 3]);
          simCtx.beginPath(); simCtx.moveTo(toX(sh.x), toY(sh.y)); simCtx.lineTo(fx, fy); simCtx.stroke();
          simCtx.setLineDash([]);
        }
      }
      // Target vector line
      if (Number.isFinite(m.target_x) && Number.isFinite(m.target_y) && (m.target_x > 0 || m.target_y > 0)) {
        simCtx.strokeStyle = f.color;
        simCtx.lineWidth = 1.4;
        simCtx.setLineDash([5, 4]);
        simCtx.beginPath(); simCtx.moveTo(fx, fy); simCtx.lineTo(toX(m.target_x), toY(m.target_y)); simCtx.stroke();
        simCtx.setLineDash([]);
        simCtx.beginPath(); simCtx.arc(toX(m.target_x), toY(m.target_y), 5, 0, Math.PI * 2); simCtx.stroke();
      }
    }
  }

  // Top-left Playbook & status HUD
  const hud = $('hudPlaybooks');
  const lines = [];
  if (snap.playbook_a || snap.playbook_b) {
    const aFlags = [snap.defensive_cap_a ? 'DEF CAP' : '', snap.hold_back_a ? 'HOLD BACK' : '', snap.withdrawing_a ? 'WITHDRAW' : ''].filter(Boolean).map(x => `<span class="hud-chip warn">${x}</span>`).join('');
    const bFlags = [snap.defensive_cap_b ? 'DEF CAP' : '', snap.hold_back_b ? 'HOLD BACK' : '', snap.withdrawing_b ? 'WITHDRAW' : ''].filter(Boolean).map(x => `<span class="hud-chip warn">${x}</span>`).join('');
    lines.push(`<div class="hud-line"><span class="team-a">A:</span> <b>${esc(snap.playbook_a)}</b> ${aFlags}</div>`);
    lines.push(`<div class="hud-line"><span class="team-b">B:</span> <b>${esc(snap.playbook_b)}</b> ${bFlags}</div>`);
  }
  const envFlags = [];
  if (replay.strict_fog_of_war) envFlags.push(`<span class="hud-chip ok">STRICT FOW</span>`);
  if (snap.sat_isr_status) {
    const satCls = snap.sat_isr_status === 'denied' ? 'danger' : (snap.sat_isr_status === 'limited' ? 'ok' : 'warn');
    const satLbl = snap.sat_isr_status === 'denied' ? 'SAT: DENIED (FOW)' : `SAT: ${snap.sat_isr_status.replace('_', ' ').toUpperCase()}`;
    envFlags.push(`<span class="hud-chip ${satCls}">${satLbl}</span>`);
  }
  if (snap.diurnal_phase) {
    const hh = Math.floor(snap.local_hour || 0).toString().padStart(2, '0');
    const mm = Math.floor(((snap.local_hour || 0) % 1) * 60).toString().padStart(2, '0');
    envFlags.push(`<span class="hud-chip ${snap.diurnal_phase==='night'?'ew':(snap.diurnal_phase==='twilight'?'warn':'ok')}">${snap.diurnal_phase.toUpperCase()} ${hh}:${mm}</span>`);
  }
  if (snap.active_fronts && snap.active_fronts.length) envFlags.push(`<span class="hud-chip warn">FRONT ×${snap.active_fronts.length}</span>`);
  if (snap.ducting_active) envFlags.push(`<span class="hud-chip warn">DUCTING</span>`);
  if (snap.squall_active) envFlags.push(`<span class="hud-chip warn">SQUALL</span>`);
  if (snap.cec_blackout_a) envFlags.push(`<span class="hud-chip danger">CEC-A OFF</span>`);
  if (snap.cec_blackout_b) envFlags.push(`<span class="hud-chip danger">CEC-B OFF</span>`);
  if (envFlags.length) lines.push(`<div class="hud-line">${envFlags.join('')}</div>`);
  if (lines.length) {
    hud.innerHTML = lines.join('');
    hud.classList.remove('hidden');
  } else hud.classList.add('hidden');

  $('munCountBadge').textContent = `${(snap.munitions || []).length} đạn bay`;
  $('timeLabel').textContent = `${fmtTime(snap.time_s)} / ${fmtTime(replay.duration_s)}`;
  if (pinnedEntity) renderPinnedInspector();
  if (hoveredEntity && mousePos) updateHoverTarget();
}

function drawTimelineMarkers() {
  if (!replay || !markerCanvas.clientWidth) return;
  markerCanvas.width = markerCanvas.clientWidth * devicePixelRatio;
  markerCanvas.height = 10 * devicePixelRatio;
  markerCtx.setTransform(devicePixelRatio, 0, 0, devicePixelRatio, 0, 0);
  const w = markerCanvas.clientWidth;
  markerCtx.clearRect(0, 0, w, 10);
  const dur = Math.max(replay.duration_s, 1);
  for (const e of replay.events || []) {
    const x = Math.min(w - 2, Math.max(0, (e.time_s / dur) * w));
    if (e.type === 'sunk') { markerCtx.fillStyle = '#ef4444'; markerCtx.fillRect(x, 0, 2, 10); }
    else if (e.type === 'playbook_switch') { markerCtx.fillStyle = '#fbbf24'; markerCtx.fillRect(x, 1, 2, 8); }
    else if (e.type === 'deck_launch') { markerCtx.fillStyle = '#38bdf8'; markerCtx.fillRect(x, 3, 1.5, 6); }
    else if (e.type === 'mission_kill') { markerCtx.fillStyle = '#fb923c'; markerCtx.fillRect(x, 2, 2, 7); }
  }
}

function matchesEvtFilter(e) {
  if (evtFilter === 'all') return true;
  if (evtFilter === 'combat') return ['launch','hit','sunk','mission_kill','intercept','pd_kill','soft_kill'].includes(e.type);
  if (evtFilter === 'playbook') return ['playbook_selected','playbook_switch','fleet_withdraw'].includes(e.type);
  if (evtFilter === 'ew') return ['ew_datalink_jam','hoj_lock','drfm_spoof','esm_triangulate','cec_blackout'].includes(e.type);
  if (evtFilter === 'asw') return ['sonobuoy_drop','sub_datum'].includes(e.type);
  if (evtFilter === 'deck') return ['deck_launch','air_rtb','air_relaunch','helo_rtb','helo_relaunch','flight_deck_disabled'].includes(e.type);
  if (evtFilter === 'incident') return e.type === 'incident';
  return true;
}

function updateLiveSidebar() {
  if (!replay) return;
  const snap = replay.snapshots[snapIdx];
  const aliveA = snap.units.filter(u => u.team === 0 && !u.sunk).length;
  const aliveB = snap.units.filter(u => u.team === 1 && !u.sunk).length;
  $('liveUnitSummary').textContent = `A:${aliveA} · B:${aliveB}`;
  $('liveUnits').innerHTML = snap.units.map(u => {
    const cls = u.sunk ? 'u-row sunk' : u.mission_killed ? 'u-row mkill' : u.air_state === 'rearming' ? 'u-row rearm' : 'u-row';
    const extra = u.domain === 'subsurface' ? `B${u.battery_pct}%` : (u.air_state === 'rearming' ? 'HANGAR' : `A${u.ammo_left}`);
    return `<div class="${cls}"><span class="${u.team===0?'team-a':'team-b'}">${esc(u.callsign)}</span><span>${u.hull_pct.toFixed(0)}% | ${extra}</span></div>`;
  }).join('');
  const evs = replay.events.filter(e => e.time_s <= snap.time_s && matchesEvtFilter(e)).slice(-80).reverse();
  $('liveEvents').innerHTML = evs.map(e => {
    const c = e.type === 'incident' ? '#fbbf24'
      : e.type === 'playbook_switch' ? '#fde047'
      : e.type === 'sunk' ? '#f87171'
      : (e.team === 'TeamA' ? '#38bdf8' : e.team === 'TeamB' ? '#f87171' : '#94a3b8');
    return `<div class="evt-row" data-t="${e.time_s}" title="Nhấn để nhảy tới ${fmtTime(e.time_s)}"><span class="muted">${fmtTime(e.time_s)}</span> <span style="color:${c}">${esc(e.message)}</span></div>`;
  }).join('');
  $('liveEvents').querySelectorAll('.evt-row').forEach(row => {
    row.addEventListener('click', () => {
      const targetT = Number(row.dataset.t);
      let best = 0;
      for (let i = 0; i < replay.snapshots.length; i++) {
        if (replay.snapshots[i].time_s <= targetT) best = i;
        else break;
      }
      snapIdx = best;
      $('scrubber').value = snapIdx;
      drawSim(); updateLiveSidebar();
    });
  });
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

// ---------------- HELPERS ----------------
function numField(lbl, path, obj, key, step = 'any', hintFn = null) {
  const v = obj[key] ?? 0;
  const hint = hintFn ? `<span class="hint" id="hint-${path}">${hintFn(v)}</span>` : '';
  return `<div class="field"><label>${lbl}</label><input type="number" step="${step}" data-bind="${path}" value="${v}">${hint}</div>`;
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
  const w = db.weapons.find(x => x.id === selWeaponId); if (!w) return;
  const copy = structuredClone(w);
  copy.id = `${w.id}-MOD`;
  let n = 2; while (db.weapons.some(x => x.id === copy.id)) copy.id = `${w.id}-MOD${n++}`;
  db.weapons.push(copy); selWeaponId = copy.id; renderWeaponsTab();
  toast(`Đã nhân bản thành ${copy.id}. Nhớ nhấn Lưu weapons.json.`, 'ok');
});
$('btnWpDelete').addEventListener('click', () => {
  const idx = db.weapons.findIndex(x => x.id === selWeaponId); if (idx < 0) return;
  const id = db.weapons[idx].id;
  db.weapons.splice(idx, 1); selWeaponId = db.weapons[0]?.id ?? null; renderWeaponsTab();
  toast(`Đã xóa ${id} khỏi bản nháp (nếu còn phương tiện tham chiếu thì server sẽ chặn khi lưu).`, 'warn');
});
$('btnSaveWeapons').addEventListener('click', async () => {
  try { toast((await api('/api/data/weapons', 'PUT', db.weapons)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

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
        ${numField('Tầm thả payload (m)','payload_release_range_m',w,'payload_release_range_m',200,v=>`${(v/1000).toFixed(1)} km`)}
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
      <h3>Dẫn đường Pha giữa & Kháng EW / ECCM</h3>
      <div class="form-grid">
        <div class="field"><label>Midcourse Guidance</label><select id="wf-midc">${MIDCOURSE_TYPES.map(t=>`<option ${(w.midcourse_guidance||'auto')===t?'selected':''}>${t}</option>`).join('')}</select></div>
        ${numField('Kháng nhiễu Datalink (0..1)','datalink_jam_resistance',w,'datalink_jam_resistance',0.02)}
        ${numField('Kháng ECCM (0..1)','eccm_resistance',w,'eccm_resistance',0.02)}
      </div>
      <div class="checks" style="margin-top:8px;">
        <label><input type="checkbox" id="wf-hoj" ${w.home_on_jam_capable?'checked':''}> Home-on-Jam (HOJ)</label>
        <label><input type="checkbox" id="wf-esmcue" ${w.has_passive_esm_cueing?'checked':''}> Passive ESM Cueing</label>
        <label><input type="checkbox" id="wf-mmw" ${w.has_mmw_terminal_backup?'checked':''}> MMW Terminal Backup</label>
      </div>
    </div>
    <div class="form-card">
      <h3>Thông số Tầm, Sát thương & VLS</h3>
      <div class="form-grid">
        ${numField('Min range (m)','min_range_m',w,'min_range_m',500,v=>`${(v/1000).toFixed(1)} km`)}
        ${numField('Max range (m)','max_range_m',w,'max_range_m',1000,v=>`${(v/1000).toFixed(1)} km`)}
        <div class="field"><label>Agile Envelope (m) <span class="hint" id="hint-agile_envelope_range_m">${w.agile_envelope_range_m ? `${(w.agile_envelope_range_m/1000).toFixed(0)} km` : 'không giới hạn'}</span></label><input type="number" step="1000" min="0" id="wf-agile" value="${w.agile_envelope_range_m ?? ''}" placeholder="trống = full tầm"></div>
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
        ${numField('CIWS Burst Int (s)','burst_interval_s',w,'burst_interval_s',0.2)}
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
        ${numField('Hệ số cản (drag)','drag_coeff',w,'drag_coeff',0.00001)}
        <div class="field"><label>Cơ động pha cuối</label><select id="wf-man">${['none','sea_skim_weave','popup_dive','high_g_jink','ballistic_dive'].map(m=>`<option ${(w.terminal_maneuver||'none')===m?'selected':''}>${m}</option>`).join('')}</select></div>
      </div>
      <div class="checks" style="margin-top:6px;">
        <label><input type="checkbox" id="wf-plasma" ${w.plasma_attenuation?'checked':''}> Plasma attenuation (Mach 6+ giảm chính xác khi mục tiêu cơ động)</label>
      </div>
      <div class="field" style="margin-top:8px;"><label>Ghi chú (notes)</label><input id="wf-notes" value="${esc(w.notes||'')}"></div>
    </div>
    <div class="form-card">
      <h3>Các pha bay (phases[]) <button id="btnAddPhase" class="btn-secondary sm" style="float:right;">+ Thêm pha</button></h3>
      <table><thead><tr><th class="left">Tên pha</th><th>Tốc độ (m/s)</th><th>Mach</th><th>Độ cao (m)</th><th>Kích hoạt ≤ (m)</th><th></th></tr></thead><tbody>
        ${w.phases.map((p, i) => `<tr>
          <td class="left"><input data-pi="${i}" data-pk="name" value="${esc(p.name)}" style="width:110px"></td>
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
  $('wf-agile').addEventListener('input', e => {
    w.agile_envelope_range_m = e.target.value === '' ? null : Number(e.target.value);
    const h = $('hint-agile_envelope_range_m');
    if (h) h.textContent = w.agile_envelope_range_m ? `${(w.agile_envelope_range_m/1000).toFixed(0)} km` : 'không giới hạn';
  });
  $('wf-midc').addEventListener('change', e => { w.midcourse_guidance = e.target.value; });
  $('wf-man').addEventListener('change', e => { w.terminal_maneuver = e.target.value; });
  $('wf-notes').addEventListener('change', e => { w.notes = e.target.value.trim() || null; });
  for (const [id, key] of [
    ['wf-bal','is_ballistic'],['wf-hyp','is_hypersonic'],['wf-ibal','can_intercept_ballistic'],
    ['wf-ihyp','can_intercept_hypersonic'],['wf-ss','sea_skim_capable'],['wf-plasma','plasma_attenuation'],
    ['wf-hoj','home_on_jam_capable'],['wf-esmcue','has_passive_esm_cueing'],['wf-mmw','has_mmw_terminal_backup']
  ]) $(id).addEventListener('change', e => w[key] = e.target.checked);
  document.querySelectorAll('.wf-fac').forEach(cb => cb.addEventListener('change', () => {
    w.factions = [...document.querySelectorAll('.wf-fac:checked')].map(x => x.value); renderWeaponsTab();
  }));
  document.querySelectorAll('.wf-dom').forEach(cb => cb.addEventListener('change', () => {
    w.target_domains = [...document.querySelectorAll('.wf-dom:checked')].map(x => x.value);
  }));
  $('wpForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind; w[k] = Number(inp.value);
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
  const q = ($('scSearch')?.value || '').trim().toLowerCase();
  const list = db.scenarios.filter(s => !q || s.id.toLowerCase().includes(q) || (s.description || '').toLowerCase().includes(q));
  $('scList').innerHTML = list.map(s => `
    <div class="list-item ${s.id === selScenarioId ? 'active' : ''}" data-id="${esc(s.id)}">
      <span class="id">${esc(s.id)}</span>
      <span class="meta">${esc(s.mission_goal?.profile || 'standard')}${s.strict_fog_of_war ? ' · FoW' : ''} · ${s.team_a.units.length}v${s.team_b.units.length}</span>
    </div>`).join('');
  $('scList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selScenarioId = el.dataset.id; renderScenariosTab(); });
  });
  renderScenarioEditor();
}
$('scSearch').addEventListener('input', renderScenariosTab);

$('btnScNew').addEventListener('click', () => {
  const id = `custom_battle_${db.scenarios.length + 1}`;
  db.scenarios.push({
    id, description: 'Kịch bản tùy chỉnh', map_band: 'regional_sea',
    width_m: 420000, height_m: 240000, water_depth_m: 400, thermocline_depth_m: -100,
    ambient_noise_db: 68, sea_state: 3, weather: 'clear', max_match_duration_s: 5400,
    enable_sat_isr: false, enable_sbirs_warning: false, strict_fog_of_war: true,
    islands: [],
    withdrawal_rules: { enabled: true, min_loss_ratio: 0.4, min_loss_gap: 0.25, collapse_loss_ratio: 0.6, winchester_loss_ratio: 0.3, disengage_duration_s: 300 },
    objective_zone: { x: 210000, y: 120000, radius_m: 25000, points_per_s: 0.5 },
    team_a: { name: 'Team A', faction: 'eagle', anchor_x_m: 75000, anchor_y_m: 120000, heading_deg: 0, posture: 'auto', units: [{ callsign: 'DDG-1', platform_id: 'DDG-51-FltIII', loadout: 'balanced', offset_x_m: 0, offset_y_m: 0 }] },
    team_b: { name: 'Team B', faction: 'dragon', anchor_x_m: 345000, anchor_y_m: 120000, heading_deg: 180, posture: 'auto', units: [{ callsign: '055-1', platform_id: 'Type-055', loadout: 'balanced', offset_x_m: 0, offset_y_m: 0 }] }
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

function renderScenarioEditor() {
  const sc = getCurrentScenario();
  if (!sc) return;
  sc.islands ||= [];
  $('scEditorTitle').textContent = `Kịch bản: ${sc.id}`;
  const oz = sc.objective_zone || { x: sc.width_m / 2, y: sc.height_m / 2, radius_m: 25000, points_per_s: 0.5 };
  const mg = sc.mission_goal;
  const wr = sc.withdrawal_rules;
  $('scForm').innerHTML = `
    <div class="form-card">
      <h3>Bản đồ, Môi trường & Fog-of-War</h3>
      <div class="form-grid">
        <div class="field"><label>ID</label><input id="sc-id" value="${esc(sc.id)}"></div>
        <div class="field"><label>Map Band</label><input id="sc-band" value="${esc(sc.map_band||'regional_sea')}"></div>
        <div class="field" style="grid-column:span 2"><label>Mô tả</label><input id="sc-desc" value="${esc(sc.description)}"></div>
        <div class="field"><label>Width (m)</label><input type="number" id="sc-w" value="${sc.width_m}"></div>
        <div class="field"><label>Height (m)</label><input type="number" id="sc-h" value="${sc.height_m}"></div>
        <div class="field"><label>Độ sâu đáy (m)</label><input type="number" id="sc-depth" value="${sc.water_depth_m}"></div>
        <div class="field"><label>Tầng nhiệt (m)</label><input type="number" id="sc-thermo" value="${sc.thermocline_depth_m}"></div>
        <div class="field"><label>Ambient noise (dB)</label><input type="number" id="sc-nl" value="${sc.ambient_noise_db}"></div>
        <div class="field"><label>Sea State (0..6)</label><input type="number" min="0" max="6" id="sc-ss" value="${sc.sea_state}"></div>
        <div class="field"><label>Thời tiết</label><select id="sc-wx">${['clear','overcast','storm'].map(x=>`<option ${sc.weather===x?'selected':''}>${x}</option>`).join('')}</select></div>
        <div class="field"><label>Thời lượng max (s)</label><input type="number" id="sc-dur" value="${sc.max_match_duration_s}"></div>
        <div class="field"><label>Trễ vệ tinh đầu (s)</label><input type="number" id="sc-satd" value="${sc.first_sat_sweep_delay_s ?? ''}" placeholder="trống = auto"></div>
      </div>
      <div class="checks" style="margin-top:8px;">
        <label><input type="checkbox" id="sc-fow" ${sc.strict_fog_of_war?'checked':''}> <b>Strict Fog-of-War</b></label>
        <label><input type="checkbox" id="sc-sat" ${sc.enable_sat_isr?'checked':''}> Bật Sat-ISR</label>
        <label><input type="checkbox" id="sc-sbirs" ${sc.enable_sbirs_warning?'checked':''}> Bật SBIRS cảnh báo tên lửa</label>
      </div>
    </div>

    <div class="form-card">
      <h3>Objective Zone & Mission Goal</h3>
      <div class="form-grid">
        <div class="field"><label>Obj X (m)</label><input type="number" id="sc-ozx" value="${oz.x}"></div>
        <div class="field"><label>Obj Y (m)</label><input type="number" id="sc-ozy" value="${oz.y}"></div>
        <div class="field"><label>Obj Radius (m)</label><input type="number" id="sc-ozr" value="${oz.radius_m}"></div>
        <div class="field"><label>Obj Points/s</label><input type="number" step="0.1" id="sc-ozp" value="${oz.points_per_s}"></div>
      </div>
      <div class="checks" style="margin-top:10px;">
        <label><input type="checkbox" id="sc-mgen" ${mg?'checked':''}> <b>Bật Mission Goal tùy chỉnh</b></label>
      </div>
      ${mg ? `<div class="form-grid" style="margin-top:8px;">
        <div class="field"><label>Profile</label><select id="sc-mgp">${MISSION_PROFILES.map(p=>`<option ${mg.profile===p?'selected':''}>${p}</option>`).join('')}</select></div>
        <div class="field"><label>Attacker Team</label><select id="sc-mga"><option value="team_a" ${mg.attacker_team==='team_a'?'selected':''}>team_a</option><option value="team_b" ${mg.attacker_team==='team_b'?'selected':''}>team_b</option></select></div>
        <div class="field"><label>Goal X (m)</label><input type="number" id="sc-mgx" value="${mg.goal_x}"></div>
        <div class="field"><label>Goal Y (m)</label><input type="number" id="sc-mgy" value="${mg.goal_y}"></div>
        <div class="field"><label>Goal Radius (m)</label><input type="number" id="sc-mgr" value="${mg.goal_radius_m}"></div>
        <div class="field"><label>Survival Ratio (0..1)</label><input type="number" step="0.05" id="sc-mgs" value="${mg.required_survival_ratio}"></div>
      </div>` : ''}
    </div>

    <div class="form-card">
      <h3>Luật Rút lui (Withdrawal Rules)</h3>
      <div class="checks" style="margin-bottom:8px;">
        <label><input type="checkbox" id="sc-wren" ${wr?.enabled?'checked':''}> <b>Bật luật rút lui khi tổn thất nặng</b></label>
      </div>
      ${wr ? `<div class="form-grid">
        <div class="field"><label>Min Loss Ratio</label><input type="number" step="0.05" id="sc-wrm" value="${wr.min_loss_ratio}"></div>
        <div class="field"><label>Min Loss Gap</label><input type="number" step="0.05" id="sc-wrg" value="${wr.min_loss_gap}"></div>
        <div class="field"><label>Collapse Loss Ratio</label><input type="number" step="0.05" id="sc-wrc" value="${wr.collapse_loss_ratio}"></div>
        <div class="field"><label>Winchester Loss Ratio</label><input type="number" step="0.05" id="sc-wrw" value="${wr.winchester_loss_ratio}"></div>
        <div class="field"><label>Disengage Duration (s)</label><input type="number" step="10" id="sc-wrd" value="${wr.disengage_duration_s}"></div>
      </div>` : ''}
    </div>

    <div class="form-card">
      <h3>Địa hình Đảo (islands[]) <button class="btn-secondary sm" style="float:right" id="btnAddIsland">+ Thêm đảo</button></h3>
      ${sc.islands.length ? `<div class="table-wrap"><table><thead><tr><th class="left">Tên đảo</th><th>X (m)</th><th>Y (m)</th><th>Radius (m)</th><th>Elevation (m)</th><th></th></tr></thead><tbody>
        ${sc.islands.map((isl, i) => `<tr>
          <td class="left"><input data-isl="${i}|name" value="${esc(isl.name)}" style="width:140px"></td>
          <td><input type="number" data-isl="${i}|x" value="${isl.x}" style="width:105px"></td>
          <td><input type="number" data-isl="${i}|y" value="${isl.y}" style="width:105px"></td>
          <td><input type="number" data-isl="${i}|radius_m" value="${isl.radius_m}" style="width:95px"></td>
          <td><input type="number" data-isl="${i}|elevation_m" value="${isl.elevation_m}" style="width:85px"></td>
          <td><button class="btn-danger sm" data-isldel="${i}">×</button></td>
        </tr>`).join('')}
      </tbody></table></div>` : '<span class="muted">Biển mở (không có đảo).</span>'}
    </div>

    <div class="preview-box"><canvas id="scPreviewCanvas"></canvas></div>
    <div id="scGeomWarnings"></div>
    <div class="checks">
      <label><input type="checkbox" id="chkFilterPf" ${filterPlatformByFaction?'checked':''}> Chỉ hiện phương tiện đúng phe trong danh sách chọn</label>
    </div>
    ${renderTeamCard(sc, 'team_a', 'Team A (Xanh)', 'team-a')}
    ${renderTeamCard(sc, 'team_b', 'Team B (Đỏ)', 'team-b')}
  `;

  for (const [id, key, num] of [['sc-id','id',false],['sc-band','map_band',false],['sc-desc','description',false],['sc-w','width_m',true],['sc-h','height_m',true],['sc-depth','water_depth_m',true],['sc-thermo','thermocline_depth_m',true],['sc-nl','ambient_noise_db',true],['sc-ss','sea_state',true],['sc-wx','weather',false],['sc-dur','max_match_duration_s',true]]) {
    $(id).addEventListener('change', e => {
      sc[key] = num ? Number(e.target.value) : e.target.value;
      if (key === 'id') { selScenarioId = sc.id; refreshScenarioDropdown(); renderScenariosTab(); }
      drawScenarioPreview();
    });
  }
  $('sc-satd').addEventListener('change', e => sc.first_sat_sweep_delay_s = e.target.value === '' ? null : Number(e.target.value));
  $('sc-fow').addEventListener('change', e => sc.strict_fog_of_war = e.target.checked);
  $('sc-sat').addEventListener('change', e => sc.enable_sat_isr = e.target.checked);
  $('sc-sbirs').addEventListener('change', e => sc.enable_sbirs_warning = e.target.checked);

  for (const [id, key] of [['sc-ozx','x'],['sc-ozy','y'],['sc-ozr','radius_m'],['sc-ozp','points_per_s']]) {
    $(id).addEventListener('change', e => { sc.objective_zone = sc.objective_zone || oz; sc.objective_zone[key] = Number(e.target.value); drawScenarioPreview(); });
  }
  $('sc-mgen').addEventListener('change', e => {
    sc.mission_goal = e.target.checked ? { profile: 'convoy_escort', attacker_team: 'team_a', goal_x: sc.width_m * 0.65, goal_y: sc.height_m * 0.5, goal_radius_m: 40000, required_survival_ratio: 0.6 } : null;
    renderScenarioEditor();
  });
  if (sc.mission_goal) {
    for (const [id, key, num] of [['sc-mgp','profile',false],['sc-mga','attacker_team',false],['sc-mgx','goal_x',true],['sc-mgy','goal_y',true],['sc-mgr','goal_radius_m',true],['sc-mgs','required_survival_ratio',true]]) {
      $(id).addEventListener('change', e => { sc.mission_goal[key] = num ? Number(e.target.value) : e.target.value; drawScenarioPreview(); });
    }
  }
  $('sc-wren').addEventListener('change', e => {
    if (e.target.checked) sc.withdrawal_rules = sc.withdrawal_rules ? { ...sc.withdrawal_rules, enabled: true } : { enabled: true, min_loss_ratio: 0.4, min_loss_gap: 0.25, collapse_loss_ratio: 0.6, winchester_loss_ratio: 0.3, disengage_duration_s: 300 };
    else if (sc.withdrawal_rules) sc.withdrawal_rules.enabled = false;
    renderScenarioEditor();
  });
  if (sc.withdrawal_rules) {
    for (const [id, key] of [['sc-wrm','min_loss_ratio'],['sc-wrg','min_loss_gap'],['sc-wrc','collapse_loss_ratio'],['sc-wrw','winchester_loss_ratio'],['sc-wrd','disengage_duration_s']]) {
      $(id).addEventListener('change', e => sc.withdrawal_rules[key] = Number(e.target.value));
    }
  }
  $('btnAddIsland').addEventListener('click', () => {
    sc.islands.push({ name: `Island-${sc.islands.length+1}`, x: Math.round(sc.width_m*0.5), y: Math.round(sc.height_m*0.5), radius_m: 16000, elevation_m: 180 });
    renderScenarioEditor();
  });
  $('scForm').querySelectorAll('[data-isl]').forEach(inp => {
    inp.addEventListener('change', () => {
      const [i, k] = inp.dataset.isl.split('|');
      sc.islands[Number(i)][k] = k === 'name' ? inp.value : Number(inp.value);
      drawScenarioPreview();
    });
  });
  $('scForm').querySelectorAll('[data-isldel]').forEach(btn => {
    btn.addEventListener('click', () => { sc.islands.splice(Number(btn.dataset.isldel), 1); renderScenarioEditor(); });
  });

  $('chkFilterPf').addEventListener('change', e => { filterPlatformByFaction = e.target.checked; renderScenarioEditor(); });
  bindTeamCard(sc, 'team_a');
  bindTeamCard(sc, 'team_b');
  drawScenarioPreview();
}

const POSTURES = [
  ['auto', 'Tự động (Auto)'],
  ['fleet_clash', 'Đối kháng hạm đội (FleetClash)'],
  ['expeditionary_strike', 'Viễn chinh tấn công (ExpeditionaryStrike)'],
  ['bastion_hold', 'Pháo đài A2/AD (BastionHold)'],
  ['convoy_escort', 'Hộ tống HVU (ConvoyEscort)'],
  ['raider_strike', 'Tập kích chớp nhoáng (RaiderStrike)'],
  ['strait_breakout', 'Đột phá eo biển (StraitBreakout)'],
  ['littoral_ambush', 'Phục kích ven bờ (LittoralAmbush)'],
  ['barrier_defense', 'Khóa tuyến ASW (BarrierDefense)'],
  ['stealth_breakout', 'Vượt tuyến ngầm (StealthBreakout)']
];

function renderTeamCard(sc, tKey, label, cls) {
  const t = sc[tKey];
  const pfOptions = filterPlatformByFaction ? db.platforms.filter(p => p.factions.includes(t.faction)) : db.platforms;
  const curPosture = t.posture || 'auto';
  return `
  <div class="form-card">
    <h3 class="${cls}">${label} <button class="btn-secondary sm" style="float:right" data-addunit="${tKey}">+ Thêm đơn vị</button></h3>
    <div class="form-grid" style="margin-bottom:10px;">
      <div class="field"><label>Tên đội hình</label><input data-tf="${tKey}|name" value="${esc(t.name)}"></div>
      <div class="field"><label>Phe (Doctrine)</label><select data-tf="${tKey}|faction">${FACTIONS.map(f=>`<option value="${f}" ${t.faction===f?'selected':''}>${FACTION_LABEL[f]}</option>`).join('')}</select></div>
      <div class="field"><label>Posture (Vai trò)</label><select data-tf="${tKey}|posture">${POSTURES.map(([v,lbl])=>`<option value="${v}" ${curPosture===v?'selected':''}>${lbl}</option>`).join('')}</select></div>
      <div class="field"><label>Anchor X (m)</label><input type="number" data-tf="${tKey}|anchor_x_m" value="${t.anchor_x_m}"></div>
      <div class="field"><label>Anchor Y (m)</label><input type="number" data-tf="${tKey}|anchor_y_m" value="${t.anchor_y_m}"></div>
      <div class="field"><label>Heading (°)</label><input type="number" data-tf="${tKey}|heading_deg" value="${t.heading_deg}"></div>
    </div>
    <div class="table-wrap"><table><thead><tr><th class="left">Callsign</th><th class="left">Platform</th><th class="left">Loadout Preset</th><th>Offset X (m)</th><th>Offset Y (m)</th><th>Init Z (m)</th><th>Launch Delay (s)</th><th>On Contact</th><th></th></tr></thead><tbody>
      ${t.units.map((u, i) => {
        const pf = db.platforms.find(p => p.id === u.platform_id);
        const presets = pf ? Object.keys(pf.loadout_presets || {}) : [];
        const optList = pfOptions.some(p => p.id === u.platform_id) ? pfOptions : [...pfOptions, ...(pf ? [pf] : [])];
        const loadoutHtml = presets.length
          ? `<select data-u="${tKey}|${i}|loadout">${presets.map(pr => `<option value="${esc(pr)}" ${u.loadout===pr?'selected':''}>${esc(pr)}</option>`).join('')}</select>`
          : `<span class="muted">none</span>`;
        return `<tr>
          <td class="left"><input data-u="${tKey}|${i}|callsign" value="${esc(u.callsign)}" style="width:105px"></td>
          <td class="left"><select data-u="${tKey}|${i}|platform_id">${optList.map(p=>`<option value="${esc(p.id)}" ${p.id===u.platform_id?'selected':''}>${esc(p.id)} (${p.domain})</option>`).join('')}</select></td>
          <td class="left">${loadoutHtml}</td>
          <td><input type="number" data-u="${tKey}|${i}|offset_x_m" value="${u.offset_x_m}" style="width:88px"></td>
          <td><input type="number" data-u="${tKey}|${i}|offset_y_m" value="${u.offset_y_m}" style="width:88px"></td>
          <td><input type="number" data-u="${tKey}|${i}|initial_z_m" value="${u.initial_z_m ?? ''}" placeholder="auto" style="width:68px"></td>
          <td><input type="number" data-u="${tKey}|${i}|launch_delay_s" value="${u.launch_delay_s ?? ''}" placeholder="0" style="width:68px"></td>
          <td style="text-align:center"><input type="checkbox" data-u="${tKey}|${i}|launch_on_contact" ${u.launch_on_contact?'checked':''}></td>
          <td><button class="btn-danger sm" data-delu="${tKey}|${i}">×</button></td>
        </tr>`;
      }).join('')}
    </tbody></table></div>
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
    const presets = Object.keys(pf.loadout_presets || {});
    t.units.push({ callsign: `${pf.id.slice(0,5)}-${t.units.length+1}`, platform_id: pf.id, loadout: presets[0] || 'balanced', offset_x_m: 0, offset_y_m: (t.units.length%2?1:-1)*15000 });
    renderScenarioEditor();
  });
  document.querySelectorAll(`[data-u^="${tKey}|"]`).forEach(el => {
    el.addEventListener('change', () => {
      const [, iStr, k] = el.dataset.u.split('|');
      const u = sc[tKey].units[Number(iStr)];
      if (k === 'launch_on_contact') u[k] = el.checked;
      else if (k === 'initial_z_m' || k === 'launch_delay_s') u[k] = el.value === '' ? null : Number(el.value);
      else if (k.includes('offset')) u[k] = Number(el.value);
      else if (k === 'platform_id') {
        u[k] = el.value;
        const pf = db.platforms.find(p => p.id === el.value);
        const presets = pf ? Object.keys(pf.loadout_presets || {}) : [];
        u.loadout = presets[0] || 'balanced';
        renderScenarioEditor();
        return;
      } else u[k] = el.value;
      drawScenarioPreview();
    });
  });
  document.querySelectorAll(`[data-delu^="${tKey}|"]`).forEach(btn => {
    btn.addEventListener('click', () => { sc[tKey].units.splice(Number(btn.dataset.delu.split('|')[1]), 1); renderScenarioEditor(); });
  });
}

function drawScenarioPreview() {
  const cv = $('scPreviewCanvas'); if (!cv || !cv.clientWidth) return;
  const sc = getCurrentScenario(); if (!sc) return;
  cv.width = cv.clientWidth * devicePixelRatio; cv.height = cv.clientHeight * devicePixelRatio;
  const ctx = cv.getContext('2d'); ctx.setTransform(devicePixelRatio, 0, 0, devicePixelRatio, 0, 0);
  const w = cv.clientWidth, h = cv.clientHeight, pad = 22;
  ctx.clearRect(0, 0, w, h);
  const scale = Math.min((w - pad*2) / Math.max(sc.width_m, 10000), (h - pad*2) / Math.max(sc.height_m, 10000));
  const ox = (w - sc.width_m * scale) / 2, oy = (h - sc.height_m * scale) / 2;
  const toX = x => ox + x * scale, toY = y => oy + (sc.height_m - y) * scale;

  ctx.strokeStyle = 'rgba(30,58,86,0.5)'; ctx.strokeRect(toX(0), toY(sc.height_m), sc.width_m*scale, sc.height_m*scale);
  for (const isl of sc.islands || []) {
    ctx.fillStyle = 'rgba(52,74,58,0.75)'; ctx.strokeStyle = '#86efac';
    ctx.beginPath(); ctx.arc(toX(isl.x), toY(isl.y), Math.max(4, isl.radius_m * scale), 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    ctx.fillStyle = '#bbf7d0'; ctx.font = '9.5px monospace'; ctx.fillText(isl.name, toX(isl.x) - 18, toY(isl.y) + 3);
  }
  if (sc.objective_zone) {
    ctx.strokeStyle = 'rgba(251,191,36,0.5)'; ctx.setLineDash([4,4]);
    ctx.beginPath(); ctx.arc(toX(sc.objective_zone.x), toY(sc.objective_zone.y), sc.objective_zone.radius_m*scale, 0, Math.PI*2); ctx.stroke(); ctx.setLineDash([]);
  }
  if (sc.mission_goal && sc.mission_goal.profile !== 'standard') {
    const mg = sc.mission_goal;
    ctx.strokeStyle = 'rgba(52,211,153,0.75)'; ctx.setLineDash([6,3]);
    ctx.beginPath(); ctx.arc(toX(mg.goal_x), toY(mg.goal_y), mg.goal_radius_m*scale, 0, Math.PI*2); ctx.stroke(); ctx.setLineDash([]);
  }
  const sepKm = Math.hypot(sc.team_b.anchor_x_m - sc.team_a.anchor_x_m, sc.team_b.anchor_y_m - sc.team_a.anchor_y_m) / 1000;
  ctx.fillStyle = '#94a3b8'; ctx.font = '11px monospace';
  ctx.fillText(`Khoảng cách neo A↔B: ${sepKm.toFixed(0)} km | Map ${(sc.width_m/1000).toFixed(0)}×${(sc.height_m/1000).toFixed(0)} km | Đảo: ${(sc.islands||[]).length} | Sâu ${sc.water_depth_m}m`, 10, 15);

  const warns = [];
  for (const [t, col] of [[sc.team_a, '#38bdf8'], [sc.team_b, '#f87171']]) {
    const sea = [];
    for (const u of t.units) {
      if ((u.launch_delay_s || 0) > 0) continue;
      const pf = db.platforms.find(p => p.id === u.platform_id);
      const wx = t.anchor_x_m + u.offset_x_m, wy = t.anchor_y_m + u.offset_y_m;
      const x = toX(wx), y = toY(wy);
      ctx.fillStyle = col;
      if (!pf || pf.domain === 'surface') ctx.fillRect(x-4, y-4, 8, 8);
      else if (pf.domain === 'subsurface') { ctx.beginPath(); ctx.arc(x, y, 4, 0, Math.PI*2); ctx.fill(); }
      else { ctx.beginPath(); ctx.moveTo(x, y-5); ctx.lineTo(x+4, y+4); ctx.lineTo(x-4, y+4); ctx.closePath(); ctx.fill(); }
      ctx.fillStyle = '#cbd5e1'; ctx.font = '9.5px monospace'; ctx.fillText(u.callsign, x+6, y+3);

      if (pf && (pf.domain === 'surface' || pf.domain === 'subsurface')) {
        sea.push({ cs: u.callsign, wx, wy });
        for (const isl of sc.islands || []) {
          const clr = Math.hypot(wx - isl.x, wy - isl.y) - isl.radius_m;
          if (clr < 25000) warns.push(`${u.callsign} cách đảo ${isl.name} ${(clr/1000).toFixed(1)} km (< 25 km)`);
        }
      }
      if (wx <= 0 || wx >= sc.width_m || wy <= 0 || wy >= sc.height_m)
        warns.push(`${u.callsign} nằm ngoài biên bản đồ`);
    }
    for (let i = 0; i < sea.length; i++) {
      for (let j = i + 1; j < sea.length; j++) {
        const d = Math.hypot(sea[i].wx - sea[j].wx, sea[i].wy - sea[j].wy);
        if (d < 10000) warns.push(`${sea[i].cs} ↔ ${sea[j].cs} quá gần: ${(d/1000).toFixed(1)} km (< 10 km)`);
      }
    }
  }
  const wEl = $('scGeomWarnings');
  if (wEl) {
    wEl.innerHTML = warns.length
      ? `<div class="geom-warn"><b>⚠️ Cảnh báo hình học (${warns.length}):</b> ${warns.slice(0, 8).map(esc).join(' · ')}</div>`
      : '';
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

// ---------------- TAB 5A: CONSTANTS (ALL FIELDS GROUPED) ----------------
function renderConstantsTab() {
  const c = db.constants;
  const groups = [
    ['Mô phỏng & Sát thương', [
      ['tick_dt_s','Fixed Tick dt (s)'],['warhead_scale','Warhead scale'],['kinetic_energy_coeff','Hệ số động năng (Mach 7–8)'],
      ['topside_damage_mult','Mult thượng tầng'],['light_torp_damage_mult','Mult ngư lôi nhẹ'],['heavy_torp_under_keel_mult','Mult ngư lôi nặng'],
      ['mine_damage_mult','Mult thủy lôi'],['ongoing_fire_ratio','Cháy/ngập (DPS)'],['hull_mission_kill_pct','Ngưỡng Hull MK%'],
      ['mission_kill_score_weight','Trọng số điểm MK'],['ship_hit_radius_m','Hit radius tàu (m)'],['air_hit_radius_m','Hit radius máy bay (m)'],['sub_hit_radius_m','Hit radius tàu ngầm (m)']
    ]],
    ['Thủy âm & Tàu ngầm', [
      ['thermocline_penalty_mult','Suy giảm tầng nhiệt'],['active_sonar_counter_detect_mult','Tầm lộ Active Sonar (×)'],
      ['baffle_half_angle_deg','Góc mù đuôi (°)'],['baffle_penalty_db','Phạt góc mù (dB)'],['cavitation_jump_db','Tạo bọt (+dB)'],
      ['snorkel_noise_db','Ồn Snorkel (+dB)'],['snorkel_rcs_m2','RCS Snorkel (m²)'],['passive_sonar_ref_range_m','Passive Ref Range (m)'],
      ['passive_sonar_snr_offset_db','Passive SNR Offset (dB)'],['passive_sonar_sens_gain_db','Passive Sens Gain (dB)'],
      ['towed_sonar_self_noise_mult','Towed Self-Noise (×)'],['towed_sonar_di_bonus_db','Towed DI Bonus (+dB)'],
      ['sub_sonar_di_bonus_db','Sub Sonar DI (+dB)'],['sonobuoy_snr_offset_db','Sonobuoy SNR Offset (dB)'],
      ['active_sonar_ref_range_m','Active Ref Range (m)'],['sonar_speed_noise_slope','Hệ số ồn tốc độ'],['quiet_speed_kt','Tốc độ êm (kt)'],
      ['self_noise_slope','Self-noise slope'],['self_noise_threshold_kt','Ngưỡng self-noise (kt)'],
      ['sub_hotel_power_kw','Hotel power (kW)'],['sub_drag_power_coeff','Drag power coeff'],
      ['snorkel_threshold_pct','Ngưỡng sạc Snorkel (%)'],['snorkel_exit_pct','Ngưỡng ngắt Snorkel (%)']
    ]],
    ['Radar, ESM, Track & Thời tiết', [
      ['track_ttl_s','Track TTL (s)'],['triangulation_min_deg','Tam giác hóa min (°)'],['triangulation_max_deg','Tam giác hóa max (°)'],
      ['esm_range_min_mult','ESM Min (×)'],['esm_range_max_mult','ESM Max (×)'],
      ['sea_skim_multipath_mult','Multipath bám biển (×)'],['look_down_non_aew_clutter_mult','Nhiễu look-down (×)'],
      ['ir_weather_clear','IR Clear'],['ir_weather_overcast','IR Overcast'],['ir_weather_storm','IR Storm'],
      ['laser_weather_clear','Laser Clear'],['laser_weather_overcast','Laser Overcast'],['laser_weather_storm','Laser Storm']
    ]],
    ['Đạn đạo, Khí động & Pk', [
      ['saturation_pk_penalty_per_ratio','Phạt bão hòa SAM'],['crossing_aspect_pk_penalty','Phạt bắn ngang sườn'],
      ['outer_range_pk_floor','Sàn năng lượng cuối tầm'],['stealth_lock_rcs_threshold_m2','Ngưỡng RCS tàng hình (m²)'],
      ['stealth_lock_pk_mult','Phạt khóa tàng hình'],['max_jam_sam_pk_penalty','Phạt nhiễu EW lên SAM'],
      ['sam_stall_speed_mps','Stall speed SAM (m/s)'],['max_missile_accel_mps2','Gia tốc tên lửa max (m/s²)'],
      ['max_missile_climb_mps','Leo cao tên lửa max (m/s)'],['plasma_drift_max_m','Trôi đầu dò Plasma (m)']
    ]]
  ];
  $('constForm').innerHTML = `
    <div class="form-card"><h3>Chế độ Chân thực Cảm biến & TEWA</h3>
      <div class="checks">
        <label><input type="checkbox" id="ck-obs-tewa" ${(c.observable_only_tewa ?? true) ? 'checked' : ''}> <b>Observable-Only TEWA</b> — TEWA chỉ dựa trên dữ liệu cảm biến quan sát (không đọc nội bộ tên lửa đang bay)</label>
      </div>
    </div>` + groups.map(([title, keys]) => `
    <div class="form-card"><h3>${title}</h3><div class="form-grid">
      ${keys.map(([k, lbl]) => `<div class="field"><label>${lbl}</label><input type="number" step="any" data-ck="${k}" value="${c[k] ?? 0}"></div>`).join('')}
    </div></div>`).join('');
  $('ck-obs-tewa').addEventListener('change', e => { c.observable_only_tewa = e.target.checked; });
  $('constForm').querySelectorAll('[data-ck]').forEach(inp => {
    inp.addEventListener('input', () => { c[inp.dataset.ck] = Number(inp.value); });
  });
}
$('btnSaveConstants').addEventListener('click', async () => {
  try { toast((await api('/api/data/constants', 'PUT', db.constants)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// ---------------- TAB 5B: INCIDENTS (ALL FIELDS) ----------------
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
    ['propulsion_casualty_duration_s','Thời gian hỏng máy (s)'],
    ['secondary_explosion_base_prob','XS nổ thứ cấp kho đạn'],
    ['secondary_explosion_hull_threshold_pct','Ngưỡng Hull nổ thứ cấp'],
    ['secondary_explosion_dmg_mult','Hệ số sát thương nổ thứ cấp'],
    ['cic_critical_hit_prob','XS trúng CIC rối loạn'],
    ['cic_disrupt_duration_s','Thời gian rối loạn CIC (s)'],
    ['evaporation_duct_prob_per_match','XS ống dẫn hơi (Ducting)/trận'],
    ['evaporation_duct_horizon_mult','Hệ số tăng chân trời radar'],
    ['evaporation_duct_duration_s','Thời gian Ducting (s)'],
    ['squall_front_prob_per_match','XS giông biển (Squall)/trận'],
    ['squall_sea_state_add','Cộng Sea State khi giông'],
    ['squall_duration_s','Thời gian giông biển (s)'],
    ['biologics_false_contact_prob_per_match','XS mục tiêu sonar giả/trận'],
    ['biologics_duration_s','Thời gian sonar giả (s)'],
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
        ${keys.map(([k, lbl]) => `<div class="field"><label>${lbl}</label><input type="number" step="any" data-ik="${k}" value="${inc[k] ?? 0}"></div>`).join('')}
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

// ---------------- TAB 5C: PLATFORMS & AIRCRAFT (FULL EDITOR) ----------------
document.querySelectorAll('#pfDomainPills .ef-btn').forEach(btn => {
  btn.addEventListener('click', () => {
    document.querySelectorAll('#pfDomainPills .ef-btn').forEach(b => b.classList.remove('active'));
    btn.classList.add('active');
    pfDomainFilter = btn.dataset.pdom;
    renderPlatformsTab();
  });
});
$('pfSearch').addEventListener('input', renderPlatformsTab);
$('pfFilterFaction').addEventListener('change', renderPlatformsTab);

$('btnPfClone').addEventListener('click', () => {
  const p = db.platforms.find(x => x.id === selPlatformId); if (!p) return;
  const copy = structuredClone(p);
  copy.id = `${p.id}-MOD`;
  let n = 2; while (db.platforms.some(x => x.id === copy.id)) copy.id = `${p.id}-MOD${n++}`;
  db.platforms.push(copy); selPlatformId = copy.id; selPlatformPreset = null; renderPlatformsTab();
  toast(`Đã nhân bản thành ${copy.id}. Nhớ nhấn Lưu platforms.json.`, 'ok');
});
$('btnPfDelete').addEventListener('click', () => {
  const idx = db.platforms.findIndex(x => x.id === selPlatformId); if (idx < 0) return;
  const id = db.platforms[idx].id;
  db.platforms.splice(idx, 1); selPlatformId = db.platforms[0]?.id ?? null; selPlatformPreset = null; renderPlatformsTab();
  toast(`Đã xóa ${id} khỏi bản nháp (nếu còn kịch bản tham chiếu thì server sẽ chặn khi lưu).`, 'warn');
});

function renderPlatformsTab() {
  const q = ($('pfSearch')?.value || '').trim().toLowerCase();
  const fac = $('pfFilterFaction')?.value || '';
  const filtered = db.platforms.filter(p =>
    (!q || p.id.toLowerCase().includes(q) || (p.role_tags || []).some(t => t.toLowerCase().includes(q))) &&
    (!pfDomainFilter || p.domain === pfDomainFilter) &&
    (!fac || p.factions.includes(fac))
  );
  $('pfList').innerHTML = filtered.map(p => `
    <div class="list-item ${p.id===selPlatformId?'active':''}" data-id="${esc(p.id)}">
      <span class="id">${p.domain==='air'?'✈️':p.domain==='subsurface'?'🤿':'🚢'} ${esc(p.id)}</span>
      <span class="meta">${p.domain} · ${p.hull_hp} HP · ${p.factions.join(', ')}</span>
    </div>`).join('');
  $('pfList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selPlatformId = el.dataset.id; selPlatformPreset = null; renderPlatformsTab(); });
  });

  const p = db.platforms.find(x => x.id === selPlatformId);
  if (!p) { $('pfEditorTitle').textContent = 'Không có phương tiện'; $('pfForm').innerHTML = ''; return; }
  const isAir = p.domain === 'air';
  const isSub = p.domain === 'subsurface';
  p.decoys_ew ||= { chaff_ir_ammo: 0, active_rf_decoy_ammo: 0, acoustic_decoy_ammo: 0, ew_jam_power: 0, cooldown_s: 12 };
  p.subsystems ||= { sensors: 100, weapons: 100, propulsion: 100, flight_deck: 50 };
  p.loadout_presets ||= {};
  const presetNames = Object.keys(p.loadout_presets);
  if (!selPlatformPreset || !presetNames.includes(selPlatformPreset)) selPlatformPreset = presetNames[0] || null;
  const activePreset = selPlatformPreset ? p.loadout_presets[selPlatformPreset] : null;
  const allRoleTags = [...new Set([...ROLE_TAG_SUGGESTIONS, ...(p.role_tags || [])])];

  $('pfEditorTitle').textContent = `${isAir ? 'Máy bay / UAV' : isSub ? 'Tàu ngầm' : 'Tàu mặt nước'}: ${p.id}`;
  $('pfForm').innerHTML = `
    <div class="form-card">
      <h3>Định danh, Động học & Tàng hình</h3>
      <div class="form-grid">
        <div class="field"><label>ID (mã khí tài)</label><input id="pf-id" value="${esc(p.id)}"></div>
        <div class="field"><label>Domain</label><select id="pf-dom">${DOMAINS.map(d=>`<option ${p.domain===d?'selected':''}>${d}</option>`).join('')}</select></div>
        ${numField('Hull HP','hull_hp',p,'hull_hp',10)}
        ${numField('Lượng giãn nước / KL (tấn)','displacement_tons',p,'displacement_tons',isAir?1:100)}
        ${numField(isAir?'Độ cao bay mặc định (m)':isSub?'Độ sâu mặc định (m)':'Độ cao cột radar (m)','default_altitude_m',p,'default_altitude_m',isAir?500:5,v=>isAir?`${(v/1000).toFixed(1)} km`:`${v} m`)}
        ${numField('Max Speed (m/s)','max_speed_mps',p,'max_speed_mps',isAir?10:0.5,v=>isAir?fmtSpeedAir(v):fmtSpeedSea(v))}
        ${numField('Cruise Speed (m/s)','cruise_speed_mps',p,'cruise_speed_mps',isAir?10:0.5,v=>isAir?fmtSpeedAir(v):fmtSpeedSea(v))}
        ${numField('Turn Rate (rad/s)','turn_rate_rad_s',p,'turn_rate_rad_s',0.01)}
        ${numField('Endurance / Nhiên liệu (s)','endurance_s',p,'endurance_s',300,v=>fmtEndurance(v))}
        ${numField('RCS (m²)','rcs_m2',p,'rcs_m2',isAir?0.01:1)}
        ${numField('IR Signature','ir_signature',p,'ir_signature',0.05)}
        ${numField('Acoustic Base (dB)','acoustic_base_db',p,'acoustic_base_db',1)}
        ${numField('Cavitation (kt)','cavitation_speed_kt',p,'cavitation_speed_kt',1)}
        ${numField('Target Strength (dB)','target_strength_db',p,'target_strength_db',1)}
        ${numField('Damage Control /s','damage_control_rate',p,'damage_control_rate',0.1)}
        ${numField('CEC Tier (1..3)','cec_tier',p,'cec_tier',1)}
        ${numField('Số phao Sonar (MPA/Helo)','sonobuoy_capacity',p,'sonobuoy_capacity',4)}
      </div>
      <div class="checks" style="margin-top:8px;"><span class="muted">Phe:</span>
        ${FACTIONS.map(f=>`<label><input type="checkbox" class="pf-fac" value="${f}" ${p.factions.includes(f)?'checked':''}> ${f}</label>`).join('')}
        <label style="margin-left:14px"><input type="checkbox" id="pf-mine" ${p.can_minesweep?'checked':''}> Rà phá thủy lôi</label>
      </div>
      <div style="margin-top:8px;"><span class="muted">Role Tags:</span>
        <div class="tag-grid" style="margin-top:4px;">
          ${allRoleTags.map(t=>`<label><input type="checkbox" class="pf-tag" value="${esc(t)}" ${(p.role_tags||[]).includes(t)?'checked':''}> ${esc(t)}</label>`).join('')}
        </div>
      </div>
      <div class="field" style="margin-top:8px;"><label>Ghi chú (notes)</label><input id="pf-notes" value="${esc(p.notes||'')}"></div>
    </div>

    <div class="form-card">
      <h3>HP Hệ thống phụ & EW / Decoys</h3>
      <div class="form-grid">
        ${numField('HP Sensors','sub.sensors',p.subsystems,'sensors',10)}
        ${numField('HP Weapons','sub.weapons',p.subsystems,'weapons',10)}
        ${numField('HP Propulsion','sub.propulsion',p.subsystems,'propulsion',10)}
        ${numField('HP Flight Deck','sub.flight_deck',p.subsystems,'flight_deck',10)}
        ${numField('Chaff / IR Ammo','ew.chaff_ir_ammo',p.decoys_ew,'chaff_ir_ammo',1)}
        ${numField('Active RF Decoy','ew.active_rf_decoy_ammo',p.decoys_ew,'active_rf_decoy_ammo',1)}
        ${numField('Acoustic Decoy','ew.acoustic_decoy_ammo',p.decoys_ew,'acoustic_decoy_ammo',1)}
        ${numField('EW Jam Power','ew.ew_jam_power',p.decoys_ew,'ew_jam_power',0.1)}
        ${numField('EW Cooldown (s)','ew.cooldown_s',p.decoys_ew,'cooldown_s',1)}
      </div>
    </div>

    <div class="form-card">
      <h3>Cảm biến gắn trên nền tảng (sensor_ids)</h3>
      <div class="pill-list">
        ${(p.sensor_ids || []).map((sid, i) => `<span class="wp-pill">${esc(sid)} <button data-sndel="${i}">×</button></span>`).join('') || '<span class="muted">Chưa gắn cảm biến.</span>'}
      </div>
      <div class="row-inline">
        <select id="pf-add-sensor" style="max-width:260px">
          ${db.sensors.map(s => `<option value="${esc(s.id)}">${esc(s.id)} (${s.type} · ${(s.max_range_m/1000).toFixed(0)}km)</option>`).join('')}
        </select>
        <button class="btn-secondary sm" id="btnPfAddSensor">+ Gắn cảm biến</button>
      </div>
    </div>

    <div class="form-card">
      <h3>Giá treo / Bệ phóng (launch_mounts) <button class="btn-secondary sm" style="float:right" id="btnPfAddMount">+ Thêm bệ phóng</button></h3>
      ${(p.launch_mounts || []).map((m, mi) => `
        <div class="mount-card">
          <div class="mount-head">
            <div class="row-inline">
              <label class="muted">ID</label><input data-mi="${mi}" data-mk="mount_id" value="${esc(m.mount_id)}" style="width:110px">
              <label class="muted">Class</label><input data-mi="${mi}" data-mk="mount_class" value="${esc(m.mount_class)}" style="width:120px">
              <label class="muted">Cells / Pylons</label><input type="number" step="0.5" data-mi="${mi}" data-mk="cells" value="${m.cells}" style="width:70px">
            </div>
            <button class="btn-danger sm" data-mdel="${mi}">Xóa bệ</button>
          </div>
          <div class="pill-list">
            ${(m.allowed_weapon_ids || []).map((wid, wi) => `<span class="wp-pill">${esc(wid)} <button data-awdel="${mi}|${wi}">×</button></span>`).join('')}
          </div>
          <div class="row-inline">
            <select data-awsel="${mi}" style="max-width:250px">
              ${db.weapons.map(w => `<option value="${esc(w.id)}">${esc(w.id)} (${w.type} · sz=${w.vls_size})</option>`).join('')}
            </select>
            <button class="btn-secondary sm" data-awadd="${mi}">+ Cho phép vũ khí</button>
          </div>
        </div>`).join('') || '<span class="muted">Không có giá treo / bệ phóng (ISR / hỗ trợ).</span>'}
    </div>

    <div class="form-card">
      <h3>Cấu hình Nạp đạn (Đa Preset)</h3>
      <div class="preset-bar">
        <label class="muted">Chọn Preset:</label>
        <select id="pf-preset-sel">
          ${presetNames.map(n => `<option value="${esc(n)}" ${n===selPlatformPreset?'selected':''}>${esc(n)}</option>`).join('')}
        </select>
        <input id="pf-new-preset" placeholder="Tên preset mới (vd: cap_long)" style="width:170px">
        <button class="btn-secondary sm" id="btnPfAddPreset">+ Tạo preset</button>
        ${presetNames.length ? `<button class="btn-danger sm" id="btnPfDelPreset">Xóa preset</button>` : ''}
      </div>
      ${activePreset ? (p.launch_mounts || []).map(m => {
        const mp = (activePreset[m.mount_id] ||= {});
        const used = (m.allowed_weapon_ids || []).reduce((acc, wid) => {
          const w = db.weapons.find(x => x.id === wid);
          if (!w || w.type==='ciws' || w.type==='laser_hel' || w.type==='main_gun' || w.type==='railgun') return acc;
          return acc + (mp[wid] || 0) * w.vls_size;
        }, 0);
        const isUnlimited = ['ciws_gun','laser_hel','main_gun','railgun_pd'].includes(m.mount_class);
        const over = !isUnlimited && used > m.cells + 1e-6;
        return `<div style="margin-bottom:10px;">
          <div class="mount-bar ${over?'over':''}">${esc(m.mount_id)} (${esc(m.mount_class)}): ${isUnlimited?'Fixed Mount':`${used.toFixed(2)} / ${m.cells} cells`}${over?' — VƯỢT QUÁ GIỚI HẠN!':''}</div>
          <div class="form-grid">
            ${(m.allowed_weapon_ids || []).map(wid => {
              const w = db.weapons.find(x => x.id === wid);
              const sz = w ? w.vls_size : 1;
              return `<div class="field"><label>${esc(wid)} (sz=${sz})</label><input type="number" min="0" data-pm="${esc(m.mount_id)}|${esc(wid)}" value="${mp[wid] ?? 0}"></div>`;
            }).join('')}
          </div>
        </div>`;
      }).join('') : '<span class="muted">Chưa có loadout preset. Nhập tên và nhấn "+ Tạo preset" để thêm.</span>'}
    </div>

    <div class="form-card">
      <h3>Boong tàu sân bay / Hangar (hangar_spec)</h3>
      <div class="checks" style="margin-bottom:8px;">
        <label><input type="checkbox" id="pf-has-hangar" ${p.hangar_spec?'checked':''}> Bật Hangar / Flight Deck</label>
      </div>
      ${p.hangar_spec ? `<div class="form-grid">
        <div class="field"><label>Loại boong</label><select id="pf-hg-type">${DECK_TYPES.map(t=>`<option ${p.hangar_spec.deck_type===t?'selected':''}>${t}</option>`).join('')}</select></div>
        ${numField('Max Deck Spots','hg.max_deck_spots',p.hangar_spec,'max_deck_spots',1)}
        ${numField('Launch Interval (s)','hg.launch_interval_s',p.hangar_spec,'launch_interval_s',1)}
        ${numField('Recovery Interval (s)','hg.recovery_interval_s',p.hangar_spec,'recovery_interval_s',1)}
        ${numField('Rearm/Refuel (s)','hg.rearm_refuel_time_s',p.hangar_spec,'rearm_refuel_time_s',10)}
        ${numField('Payload Factor','hg.launch_payload_factor',p.hangar_spec,'launch_payload_factor',0.05)}
        <div class="field" style="grid-column:span 2"><label>Máy bay mặc định (phẩy cách)</label><input id="pf-hg-emb" value="${esc((p.hangar_spec.default_embarked_ids||[]).join(', '))}"></div>
      </div>` : ''}
    </div>

    <div class="form-card">
      <h3>Pin / AIP / Lò phản ứng tàu ngầm (battery_aip_spec)</h3>
      <div class="checks" style="margin-bottom:8px;">
        <label><input type="checkbox" id="pf-has-bat" ${p.battery_aip_spec?'checked':''}> Bật Battery / AIP Spec</label>
      </div>
      ${p.battery_aip_spec ? `<div class="form-grid">
        <div class="field"><label>Nguồn động lực</label><select id="pf-bat-type">${SUB_POWER_TYPES.map(t=>`<option ${p.battery_aip_spec.type===t?'selected':''}>${t}</option>`).join('')}</select></div>
        ${numField('Pin (kWh)','bat.battery_capacity_kwh',p.battery_aip_spec,'battery_capacity_kwh',500)}
        ${numField('AIP Endurance (s)','bat.aip_endurance_s',p.battery_aip_spec,'aip_endurance_s',600,v=>fmtEndurance(v))}
        ${numField('AIP Max Speed (m/s)','bat.aip_max_speed_mps',p.battery_aip_spec,'aip_max_speed_mps',0.2,v=>fmtSpeedSea(v))}
        ${numField('Snorkel Charge (kW)','bat.snorkel_charge_rate_kw',p.battery_aip_spec,'snorkel_charge_rate_kw',100)}
        ${numField('Snorkel Threshold (%)','bat.snorkel_threshold_pct',p.battery_aip_spec,'snorkel_threshold_pct',1)}
      </div>` : ''}
    </div>
  `;

  $('pf-id').addEventListener('change', e => { p.id = e.target.value.trim(); selPlatformId = p.id; renderPlatformsTab(); });
  $('pf-dom').addEventListener('change', e => { p.domain = e.target.value; renderPlatformsTab(); });
  $('pf-mine').addEventListener('change', e => { p.can_minesweep = e.target.checked; });
  $('pf-notes').addEventListener('change', e => { p.notes = e.target.value.trim() || null; });
  document.querySelectorAll('.pf-fac').forEach(cb => cb.addEventListener('change', () => {
    p.factions = [...document.querySelectorAll('.pf-fac:checked')].map(x => x.value); renderPlatformsTab();
  }));
  document.querySelectorAll('.pf-tag').forEach(cb => cb.addEventListener('change', () => {
    p.role_tags = [...document.querySelectorAll('.pf-tag:checked')].map(x => x.value);
  }));
  $('pfForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind;
      const val = Number(inp.value);
      if (k.startsWith('sub.')) p.subsystems[k.slice(4)] = val;
      else if (k.startsWith('ew.')) p.decoys_ew[k.slice(3)] = val;
      else if (k.startsWith('hg.')) p.hangar_spec[k.slice(3)] = val;
      else if (k.startsWith('bat.')) p.battery_aip_spec[k.slice(4)] = val;
      else p[k] = val;
      const h = $(`hint-${k}`);
      if (h) {
        if (k === 'max_speed_mps' || k === 'cruise_speed_mps') h.textContent = isAir ? fmtSpeedAir(val) : fmtSpeedSea(val);
        else if (k === 'bat.aip_max_speed_mps') h.textContent = fmtSpeedSea(val);
        else if (k === 'endurance_s' || k === 'bat.aip_endurance_s') h.textContent = fmtEndurance(val);
        else if (k === 'default_altitude_m') h.textContent = isAir ? `${(val/1000).toFixed(1)} km` : `${val} m`;
      }
    });
  });

  // Sensors picker
  $('btnPfAddSensor').addEventListener('click', () => {
    const sid = $('pf-add-sensor').value;
    p.sensor_ids ||= [];
    if (!p.sensor_ids.includes(sid)) { p.sensor_ids.push(sid); renderPlatformsTab(); }
  });
  $('pfForm').querySelectorAll('[data-sndel]').forEach(btn => {
    btn.addEventListener('click', () => { p.sensor_ids.splice(Number(btn.dataset.sndel), 1); renderPlatformsTab(); });
  });

  // Mounts editor
  $('btnPfAddMount').addEventListener('click', () => {
    p.launch_mounts ||= [];
    p.launch_mounts.push({ mount_id: isAir ? `pylon_${p.launch_mounts.length+1}` : `vls_${p.launch_mounts.length+1}`, mount_class: isAir ? 'air_pylon' : 'mk41_vls', cells: isAir ? 6 : 16, allowed_weapon_ids: [] });
    renderPlatformsTab();
  });
  $('pfForm').querySelectorAll('[data-mi]').forEach(inp => {
    inp.addEventListener('change', () => {
      const m = p.launch_mounts[Number(inp.dataset.mi)], k = inp.dataset.mk;
      if (k === 'mount_id') {
        const oldId = m.mount_id, newId = inp.value.trim();
        m.mount_id = newId;
        for (const pr of Object.values(p.loadout_presets || {})) {
          if (oldId in pr && !(newId in pr)) { pr[newId] = pr[oldId]; delete pr[oldId]; }
        }
      } else if (k === 'cells') m.cells = Number(inp.value);
      else m[k] = inp.value.trim();
      renderPlatformsTab();
    });
  });
  $('pfForm').querySelectorAll('[data-mdel]').forEach(btn => {
    btn.addEventListener('click', () => {
      const [removed] = p.launch_mounts.splice(Number(btn.dataset.mdel), 1);
      for (const pr of Object.values(p.loadout_presets || {})) delete pr[removed.mount_id];
      renderPlatformsTab();
    });
  });
  $('pfForm').querySelectorAll('[data-awadd]').forEach(btn => {
    btn.addEventListener('click', () => {
      const mi = Number(btn.dataset.awadd);
      const wid = $('pfForm').querySelector(`[data-awsel="${mi}"]`).value;
      const m = p.launch_mounts[mi];
      if (!m.allowed_weapon_ids.includes(wid)) { m.allowed_weapon_ids.push(wid); renderPlatformsTab(); }
    });
  });
  $('pfForm').querySelectorAll('[data-awdel]').forEach(btn => {
    btn.addEventListener('click', () => {
      const [mi, wi] = btn.dataset.awdel.split('|').map(Number);
      const m = p.launch_mounts[mi];
      const [removed] = m.allowed_weapon_ids.splice(wi, 1);
      for (const pr of Object.values(p.loadout_presets || {})) { if (pr[m.mount_id]) delete pr[m.mount_id][removed]; }
      renderPlatformsTab();
    });
  });

  // Multi-preset selector
  $('pf-preset-sel')?.addEventListener('change', e => { selPlatformPreset = e.target.value; renderPlatformsTab(); });
  $('btnPfAddPreset').addEventListener('click', () => {
    const nm = $('pf-new-preset').value.trim();
    if (!nm) return toast('Nhập tên preset mới.', 'warn');
    if (p.loadout_presets[nm]) return toast('Preset đã tồn tại.', 'warn');
    p.loadout_presets[nm] = activePreset ? structuredClone(activePreset) : {};
    selPlatformPreset = nm;
    renderPlatformsTab();
  });
  $('btnPfDelPreset')?.addEventListener('click', () => {
    if (!selPlatformPreset) return;
    delete p.loadout_presets[selPlatformPreset];
    selPlatformPreset = Object.keys(p.loadout_presets)[0] || null;
    renderPlatformsTab();
  });
  $('pfForm').querySelectorAll('[data-pm]').forEach(inp => {
    inp.addEventListener('change', () => {
      const [mid, wid] = inp.dataset.pm.split('|');
      p.loadout_presets[selPlatformPreset] ||= {};
      p.loadout_presets[selPlatformPreset][mid] ||= {};
      p.loadout_presets[selPlatformPreset][mid][wid] = Number(inp.value);
      renderPlatformsTab();
    });
  });

  // Hangar & Battery/AIP
  $('pf-has-hangar').addEventListener('change', e => {
    p.hangar_spec = e.target.checked ? { deck_type: isAir ? 'helipad' : 'stobar', max_deck_spots: 2, launch_interval_s: 45, recovery_interval_s: 60, rearm_refuel_time_s: 420, launch_payload_factor: 0.9, default_embarked_ids: [] } : null;
    renderPlatformsTab();
  });
  $('pf-hg-type')?.addEventListener('change', e => p.hangar_spec.deck_type = e.target.value);
  $('pf-hg-emb')?.addEventListener('change', e => p.hangar_spec.default_embarked_ids = e.target.value.split(',').map(x=>x.trim()).filter(Boolean));
  $('pf-has-bat').addEventListener('change', e => {
    p.battery_aip_spec = e.target.checked ? { type: 'diesel_electric', battery_capacity_kwh: 6000, aip_endurance_s: 0, aip_max_speed_mps: 3.1, snorkel_charge_rate_kw: 2600, snorkel_threshold_pct: 15 } : null;
    renderPlatformsTab();
  });
  $('pf-bat-type')?.addEventListener('change', e => p.battery_aip_spec.type = e.target.value);
}
$('btnSavePlatforms').addEventListener('click', async () => {
  try { toast((await api('/api/data/platforms', 'PUT', db.platforms)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// ---------------- TAB 5D: SENSORS (FULL EDITOR) ----------------
$('snSearch').addEventListener('input', renderSensorsTab);
$('snFilterFaction').addEventListener('change', renderSensorsTab);
$('snFilterType').addEventListener('change', renderSensorsTab);
$('snFilterBand').addEventListener('change', renderSensorsTab);

$('btnSnClone').addEventListener('click', () => {
  const s = db.sensors.find(x => x.id === selSensorId); if (!s) return;
  const copy = structuredClone(s);
  copy.id = `${s.id}-MOD`;
  let n = 2; while (db.sensors.some(x => x.id === copy.id)) copy.id = `${s.id}-MOD${n++}`;
  db.sensors.push(copy); selSensorId = copy.id; renderSensorsTab();
  toast(`Đã nhân bản thành ${copy.id}. Nhớ nhấn Lưu sensors.json.`, 'ok');
});
$('btnSnDelete').addEventListener('click', () => {
  const idx = db.sensors.findIndex(x => x.id === selSensorId); if (idx < 0) return;
  const id = db.sensors[idx].id;
  db.sensors.splice(idx, 1); selSensorId = db.sensors[0]?.id ?? null; renderSensorsTab();
  toast(`Đã xóa ${id} khỏi bản nháp (nếu còn phương tiện dùng thì server sẽ chặn khi lưu).`, 'warn');
});

function renderSensorsTab() {
  const q = ($('snSearch')?.value || '').trim().toLowerCase();
  const fac = $('snFilterFaction')?.value || '';
  const typ = $('snFilterType')?.value || '';
  const band = $('snFilterBand')?.value || '';
  const filtered = db.sensors.filter(s =>
    (!q || s.id.toLowerCase().includes(q)) &&
    (!fac || s.factions.includes(fac)) &&
    (!typ || s.type === typ) &&
    (!band || s.band === band)
  );
  $('snList').innerHTML = filtered.map(s => `
    <div class="list-item ${s.id===selSensorId?'active':''}" data-id="${esc(s.id)}">
      <span class="id">${esc(s.id)}</span>
      <span class="meta">${s.type} · ${s.band} · ${(s.max_range_m/1000).toFixed(0)}km · ${s.factions.join(', ')}</span>
    </div>`).join('');
  $('snList').querySelectorAll('.list-item').forEach(el => {
    el.addEventListener('click', () => { selSensorId = el.dataset.id; renderSensorsTab(); });
  });
  const s = db.sensors.find(x => x.id === selSensorId);
  if (!s) { $('snEditorTitle').textContent = 'Không có cảm biến'; $('snForm').innerHTML = ''; return; }
  $('snEditorTitle').textContent = `Cảm biến: ${s.id}`;
  $('snForm').innerHTML = `<div class="form-card"><div class="form-grid">
    <div class="field"><label>ID</label><input id="sn-id" value="${esc(s.id)}"></div>
    <div class="field"><label>Loại (type)</label><select id="sn-type">${SENSOR_TYPES.map(t=>`<option ${s.type===t?'selected':''}>${t}</option>`).join('')}</select></div>
    <div class="field"><label>Băng tần (band)</label><select id="sn-band">${SENSOR_BANDS.map(b=>`<option ${s.band===b?'selected':''}>${b}</option>`).join('')}</select></div>
    ${numField('Max range (m)','max_range_m',s,'max_range_m',1000,v=>`${(v/1000).toFixed(0)} km`)}
    ${numField('Ref RCS (m²)','ref_rcs_m2',s,'ref_rcs_m2',0.5)}
    ${numField('Ref TS (dB)','ref_ts_db',s,'ref_ts_db',0.5)}
    ${numField('Sensitivity','sensitivity',s,'sensitivity',0.05)}
    ${numField('Scan rate (Hz)','scan_rate_hz',s,'scan_rate_hz',0.05)}
    ${numField('Stealth bonus','stealth_bonus_mult',s,'stealth_bonus_mult',0.05)}
    ${numField('LPI Factor (0..1.5)','lpi_factor',s,'lpi_factor',0.05)}
    ${numField('FC channels','fire_control_channels',s,'fire_control_channels',1)}
    <div class="field"><label>Max Track</label><select id="sn-trl">${['bearing_only','coarse','fire_control'].map(t=>`<option ${s.max_track_level===t?'selected':''}>${t}</option>`).join('')}</select></div>
    <div class="field"><label>Towed Speed Cap (m/s)</label><input type="number" step="0.5" id="sn-tow" value="${s.towed_speed_cap_mps ?? ''}" placeholder="trống nếu không"></div>
    ${numField('Deploy time (s)','deploy_time_s',s,'deploy_time_s',10)}
  </div>
  <div class="checks" style="margin-top:8px;"><span class="muted">Phe:</span>
    ${FACTIONS.map(f=>`<label><input type="checkbox" class="sn-fac" value="${f}" ${s.factions.includes(f)?'checked':''}> ${f}</label>`).join('')}
    <label style="margin-left:12px"><input type="checkbox" id="sn-act" ${s.is_active?'checked':''}> Phát xạ chủ động (Active)</label>
    <label><input type="checkbox" id="sn-th" ${s.ignores_thermocline?'checked':''}> Xuyên tầng nhiệt</label>
  </div>
  <div class="field" style="margin-top:8px;"><label>Ghi chú (notes)</label><input id="sn-notes" value="${esc(s.notes||'')}"></div>
  </div>`;
  $('sn-id').addEventListener('change', e => { s.id = e.target.value.trim(); selSensorId = s.id; renderSensorsTab(); });
  $('sn-type').addEventListener('change', e => { s.type = e.target.value; renderSensorsTab(); });
  $('sn-band').addEventListener('change', e => { s.band = e.target.value; renderSensorsTab(); });
  $('sn-trl').addEventListener('change', e => s.max_track_level = e.target.value);
  $('sn-tow').addEventListener('change', e => s.towed_speed_cap_mps = e.target.value === '' ? null : Number(e.target.value));
  $('sn-act').addEventListener('change', e => s.is_active = e.target.checked);
  $('sn-th').addEventListener('change', e => s.ignores_thermocline = e.target.checked);
  $('sn-notes').addEventListener('change', e => s.notes = e.target.value.trim() || null);
  document.querySelectorAll('.sn-fac').forEach(cb => cb.addEventListener('change', () => {
    s.factions = [...document.querySelectorAll('.sn-fac:checked')].map(x => x.value); renderSensorsTab();
  }));
  $('snForm').querySelectorAll('[data-bind]').forEach(inp => {
    inp.addEventListener('input', () => {
      const k = inp.dataset.bind; s[k] = Number(inp.value);
      const h = $(`hint-${k}`); if (h && k === 'max_range_m') h.textContent = `${(s[k]/1000).toFixed(0)} km`;
    });
  });
}
$('btnSaveSensors').addEventListener('click', async () => {
  try { toast((await api('/api/data/sensors', 'PUT', db.sensors)).message, 'ok'); }
  catch (e) { toast(e.message, 'err'); }
});

// Boot
loadAllData().then(() => { resizeSimCanvas(); requestAnimationFrame(tickAnim); }).catch(e => toast(e.message, 'err'));
