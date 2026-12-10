import { t as tr, translatePage } from './i18n.js';
import { segmented, toggle } from './controls.js';
import { bindSliders, GATE } from './settings.js';
import { eqEditor } from './eq.js';
import { call, onState, onEvent, onNav, isMock } from './bridge.js';
import { diagPage } from './diag.js';
import { applyAccent } from './accent.js';
import { presetLibrary } from './library.js';
import { initTips } from './tips.js';
import { applyMainTips } from './tiptext.js';

const $ = id => document.getElementById(id);
translatePage(); // 先把页面上的固定文字换成当前语言，后面的代码会读这些文字
let state = null;

// ---------------- 提示 ----------------

const toastEl = $('toast');
let toastTimer = 0;
function toast(text) {
  if (!text) return;
  toastEl.innerHTML = `<span></span>`;
  toastEl.firstChild.textContent = text;
  toastEl.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastEl.classList.remove('show'), 2600);
}

async function act(method, params) {
  try { await call(method, params); }
  catch (e) { toast(e.message); }
}

// ---------------- 左侧导航与页面切换 ----------------

const pages = [...document.querySelectorAll('.page')];
const navItems = [...document.querySelectorAll('.nav-item[data-value]')];

let diag = null;
let current = null;
function showPage(name) {
  if (name === current) return;
  current = name;
  pages.forEach(p => p.classList.toggle('active', p.dataset.page === name));
  navItems.forEach(b => b.classList.toggle('selected', b.dataset.value === name));
  if (name === 'diag') diag?.show(); else diag?.hide();
}
navItems.forEach(b => b.addEventListener('click', () => showPage(b.dataset.value)));
// 点系统通知打开时，地址里带 #diag
const startPage = location.hash.slice(1) || 'home';
onNav(page => showPage(page));
$('btn-collapse').addEventListener('click', () => act('collapse'));

matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => state && applyAccent(state));

// ---------------- 概览 ----------------

function presetButtons(root) {
  root.querySelectorAll('button').forEach(b => b.remove());
  for (let i = 1; i <= 3; i++) {
    const b = document.createElement('button');
    b.dataset.value = String(i);
    b.textContent = `EQ ${i}`;
    root.appendChild(b);
  }
}
presetButtons($('seg-home'));
presetButtons($('seg-eq'));
const onPreset = v => act('selectPreset', { preset: +v });
const segHome = segmented($('seg-home'), onPreset);
const segEq = segmented($('seg-eq'), onPreset);

// ---------------- 均衡器 ----------------

const eq = eqEditor($('eq'), (band, gain) => act('setGain', { band, gain }));
$('btn-reset').addEventListener('click', () => act('resetEq'));

const backdrop = $('sheet-backdrop');
const renameInput = $('rename-input');
$('btn-rename').addEventListener('click', () => {
  renameInput.value = state?.presets[state.activePreset - 1]?.name ?? '';
  backdrop.classList.add('show');
  setTimeout(() => { renameInput.focus(); renameInput.select(); }, 60);
});
const closeSheet = () => backdrop.classList.remove('show');
$('rename-cancel').addEventListener('click', closeSheet);
backdrop.addEventListener('click', e => { if (e.target === backdrop) closeSheet(); });
async function commitRename() {
  const name = renameInput.value.trim();
  if (!name) return;
  if (new TextEncoder().encode(name).length > 20) { toast(tr('名称太长（最多 20 个字节）', 'The name is too long (20 bytes max)')); return; }
  closeSheet();
  await act('rename', { name });
}
$('rename-ok').addEventListener('click', commitRename);
renameInput.addEventListener('keydown', e => {
  if (e.key === 'Enter') commitRename();
  if (e.key === 'Escape') closeSheet();
});

const library = presetLibrary({ call, toast, getState: () => state });

// ---------------- 语音 ----------------

const segGate = segmented($('seg-gate'), v => act('setNoiseGate', { value: +v }));
const sliders = bindSliders({
  mic: { slider: 'sl-mic', value: 'v-mic' },
  side: { slider: 'sl-side', value: 'v-side' },
  bal: { slider: 'sl-bal', value: 'v-bal' },
  alert: { slider: 'sl-alert', value: 'v-alert' },
}, act);

// ---------------- 设置 ----------------

const autostart = toggle($('tg-autostart'), v => act('setAutoStart', { value: v }));
const notify = toggle($('tg-notify'), v => act('setNotify', { value: v }));
const hslog = toggle($('tg-hslog'), v => act('setHeadsetLog', { value: v }));
const segTheme = segmented($('seg-theme'), v => act('setTheme', { value: v }));
// 语言：程序会带着新语言重新打开页面；浏览器模拟模式下自己换地址
const segLang = segmented($('seg-lang'), async v => {
  await act('setLanguage', { value: v });
  if (isMock) { const u = new URL(location.href); u.searchParams.set('lang', v === 'auto' ? (navigator.language.startsWith('zh') ? 'zh' : 'en') : v); u.hash = 'settings'; location.href = u.href; }
});
$('btn-refresh').addEventListener('click', async () => { await act('refresh'); toast(tr('已重新读取', 'Re-read')); });

// ---------------- 保存 ----------------

const savePill = $('save-pill');
savePill.addEventListener('click', () => act('save'));

// ---------------- 状态渲染 ----------------

let lastMessage = '';

function render(s) {
  const prev = state;
  state = s;
  document.body.classList.toggle('offline', !s.connected);
  document.body.classList.toggle('no-headset', s.connected && !s.headsetOnline);

  applyAccent(s);

  // 顶部卡片
  const pctNum = parseInt(s.battery, 10);
  const charging = s.battery.includes('⚡');
  const batt = $('batt');
  batt.classList.toggle('charging', charging);
  batt.style.setProperty('--pct', Number.isFinite(pctNum) ? `${pctNum}%` : '0%');
  batt.style.setProperty('--batt-color', pctNum <= 20 ? 'var(--red)' : 'var(--green)');
  $('batt-pct').textContent = Number.isFinite(pctNum) ? `${pctNum}%` : '—';
  $('hero-sub').textContent = !s.connected ? tr('未找到基站，插上 USB 会自动连接', 'Base station not found; it connects automatically when plugged in')
    : !s.headsetOnline ? tr('基站已连接 · 耳机未开机', 'Base station connected · headset off') : tr(`已连接 · ${s.headset}`, `Connected · ${s.headset}`);

  $('v-headset').textContent = s.connected ? s.headset : '—';
  $('v-base').textContent = s.connected ? tr('已连接', 'Connected') : tr('未连接', 'Not connected');
  $('v-battery').textContent = s.connected ? s.battery.replace('⚡', tr(' · 充电中', ' · charging')) : '—';
  const active = s.presets.find(p => p.index === s.activePreset);
  $('v-eq').textContent = active ? `${s.activePreset} · ${active.name}` : '—';
  $('fw').textContent = s.firmware;
  $('v-fw').textContent = s.firmware.replace(tr('基站固件 ', 'Base firmware '), tr('基站 ', 'Base ')).replace(tr('耳机固件 ', 'Headset firmware '), tr('耳机 ', 'Headset ')) || '—';

  // 预设名
  for (const root of [$('seg-home'), $('seg-eq')]) {
    root.querySelectorAll('button').forEach(b => {
      const p = s.presets.find(x => x.index === +b.dataset.value);
      b.textContent = p ? p.name : `EQ ${b.dataset.value}`;
    });
  }
  if (s.activePreset) { segHome.set(s.activePreset); segEq.set(s.activePreset); }
  $('v-preset-name').textContent = active?.name ?? '';

  // EQ
  const presetChanged = prev && prev.activePreset !== s.activePreset;
  eq.set(s.bands, !s.connected || !s.headsetOnline);
  if (presetChanged) $('eq').animate([{ opacity: .3 }, { opacity: 1 }], { duration: 300 });
  library.render();

  // 语音
  segGate.set(s.noiseGate);
  $('gate-desc').textContent = GATE[s.noiseGate]?.desc ?? '';
  sliders.render(s);

  autostart.set(s.autoStart);
  notify.set(s.notify);
  hslog.set(s.headsetLog ?? true);
  segTheme.set(s.theme ?? 'auto');
  segLang.set(s.langSetting ?? 'auto');
  $('d-path').textContent = s.dataPath ? tr(`记录永久保存在 ${s.dataPath}`, `Records are kept permanently in ${s.dataPath}`) : '';
  savePill.classList.toggle('show', s.dirty && s.connected);

  if (s.message && s.message !== lastMessage) toast(s.message);
  lastMessage = s.message;
}

// ---------------- 诊断 ----------------

diag = diagPage({ call, onEvent, toast });
applyMainTips();
initTips();
showPage(startPage);
// 地址里的 #eq 等会让浏览器滚到同名元素上，打开时回到顶部
requestAnimationFrame(() => { scrollTo(0, 0); document.querySelectorAll('main, .page, .page-inner').forEach(e => (e.scrollTop = 0)); });

onState(render);
call('getState');
if (isMock) console.info(tr('OpenA50：浏览器模拟模式（window.mockDevice 可改状态）', 'OpenA50: browser mock mode (change state via window.mockDevice)'));
