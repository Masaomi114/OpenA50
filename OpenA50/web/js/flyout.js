// 托盘小面板：电量与状态、EQ / 噪声门 / "拨了关机没关" 磁贴、麦克风和平衡滑块、诊断摘要。
import { t as tr, translatePage } from './i18n.js';
import { bindSliders, GATE } from './settings.js';
import { call, onState, onEvent } from './bridge.js';
import { applyAccent } from './accent.js';
import { initTips } from './tips.js';
import { FLYOUT, FLYOUT_EQ } from './tiptext.js';

const $ = id => document.getElementById(id);
translatePage();
let state = null;

const toastEl = $('toast');
let toastTimer = 0;
function toast(text) {
  if (!text) return;
  toastEl.textContent = text;
  toastEl.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastEl.classList.remove('show'), 2400);
}
async function act(method, params) {
  try { return await call(method, params); } catch (e) { toast(e.message); }
}

// ---------------- 尺寸：告诉程序窗口该多高 ----------------

let lastH = 0;
function reportSize() {
  const h = Math.ceil($('fly').getBoundingClientRect().height);
  if (h && h !== lastH) { lastH = h; call('flyoutSize', { h }).catch(() => {}); }
}
new ResizeObserver(reportSize).observe($('fly'));

// ---------------- 磁贴 ----------------

const eqRoot = $('f-eq');
for (let i = 1; i <= 3; i++) {
  const b = document.createElement('button');
  b.className = 'f-tile';
  b.dataset.preset = String(i);
  b.innerHTML = `<svg><use href="#i-eq"/></svg><span>EQ ${i}</span>`;
  b.addEventListener('click', () => act('selectPreset', { preset: i }));
  eqRoot.appendChild(b);
}

$('f-gate').addEventListener('click', () => {
  if (!state) return;
  act('setNoiseGate', { value: (state.noiseGate + 1) % 4 }); // 点一下切到下一档
});

const switchBtn = $('f-switch');
switchBtn.addEventListener('click', async () => {
  if (switchBtn.disabled) return;
  switchBtn.disabled = true;
  $('f-switch-label').textContent = tr('正在记录…', 'Recording…');
  const ev = await act('reportSwitch');
  switchBtn.disabled = false;
  $('f-switch-label').textContent = tr('拨了关机没关', 'Didn’t turn off');
  if (ev) toast(ev.cause.length > 60 ? ev.cause.slice(0, 58) + '…' : ev.cause);
});

$('f-expand').addEventListener('click', () => act('expand', {}));
$('f-diag').addEventListener('click', () => act('expand', { page: 'diag' }));
$('f-save').addEventListener('click', () => act('save'));

// ---------------- 滑块 ----------------

const sliders = bindSliders({
  mic: { slider: 'f-mic', value: 'f-mic-v' },
  bal: { slider: 'f-bal', value: 'f-bal-v' },
}, act, { short: true });

// 悬停说明
for (const [sel, [tip]] of Object.entries(FLYOUT)) { const e = document.querySelector(sel); if (e) e.dataset.tip = tip; }
eqRoot.querySelectorAll('.f-tile').forEach(b => { b.dataset.tip = FLYOUT_EQ; });
initTips();

// ---------------- 状态 ----------------

function render(s) {
  state = s;
  applyAccent(s);
  document.body.classList.toggle('offline', !s.connected);
  document.body.classList.toggle('no-headset', s.connected && !s.headsetOnline);

  const pct = parseInt(s.battery, 10);
  const ring = $('f-ring');
  ring.style.setProperty('--pct', Number.isFinite(pct) ? pct : 0);
  ring.style.setProperty('--ring', pct <= 20 ? 'var(--red)' : 'var(--green)');
  ring.classList.toggle('charging', s.battery.includes('⚡'));
  $('f-pct').textContent = Number.isFinite(pct) ? `${pct}%` : '—';
  $('f-sub').textContent = !s.connected ? tr('未找到基站', 'Base station not found') : !s.headsetOnline ? tr('基站已连接 · 耳机未开机', 'Base connected · headset off') : tr(`已连接 · ${s.headset}`, `Connected · ${s.headset}`);

  eqRoot.querySelectorAll('.f-tile').forEach(b => {
    const p = s.presets.find(x => x.index === +b.dataset.preset);
    b.querySelector('span').textContent = p ? p.name : `EQ ${b.dataset.preset}`;
    b.classList.toggle('on', +b.dataset.preset === s.activePreset);
  });
  $('f-gate-label').textContent = tr(`噪声门 · ${GATE[s.noiseGate]?.name ?? '—'}`, `Noise gate · ${GATE[s.noiseGate]?.name ?? '—'}`);
  $('f-gate').classList.toggle('on', s.noiseGate > 0);

  sliders.render(s);
  $('f-save').classList.toggle('show', s.dirty && s.connected);
  reportSize();
}

// ---------------- 诊断摘要 ----------------

async function refreshSummary() {
  const evs = await call('getEvents', { before: 0, limit: 60 }).catch(() => null);
  if (!evs) return;
  const since = Date.now() - 24 * 3600e3;
  const bad = evs.filter(e => e.level !== 'info' && e.ts >= since);
  const dot = $('f-dot');
  dot.className = 'f-dot' + (bad.some(e => e.level === 'error') ? ' error' : bad.length ? ' warn' : '');
  $('f-sum').textContent = bad.length ? tr(`24 小时内 ${bad.length} 次异常 · ${bad[0].title}`, `${bad.length} problem${bad.length > 1 ? 's' : ''} in 24 h · ${bad[0].title}`) : tr('24 小时内没有异常', 'No problems in 24 h');
}
onEvent(() => refreshSummary());

// 每次弹出时重播进场动画、刷新摘要
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState !== 'visible') return;
  const f = $('fly');
  f.classList.add('replay'); f.offsetWidth; f.classList.remove('replay');
  refreshSummary();
});

document.addEventListener('keydown', e => { if (e.key === 'Escape') call('hideFlyout').catch(() => {}); });

onState(render);
call('getState');
refreshSummary();
