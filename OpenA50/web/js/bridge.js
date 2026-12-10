// 与 C# 宿主通信。在普通浏览器里打开时（没有 WebView2），自动切换到模拟设备，方便调界面。

const listeners = new Set();
const pending = new Map();
let seq = 0;

const host = window.chrome?.webview;
export const isMock = !host;

export function onState(fn) { listeners.add(fn); }
function emit(state) { for (const fn of listeners) fn(state); }

// 诊断事件推送与页面跳转（点系统通知时）
const eventListeners = new Set();
const navListeners = new Set();
export function onEvent(fn) { eventListeners.add(fn); }
export function onNav(fn) { navListeners.add(fn); }

export function call(method, params = {}) {
  const id = String(++seq);
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    if (host) host.postMessage({ id, method, params });
    else mock.handle(id, method, params);
  });
}

function onMessage(msg) {
  if (msg.type === 'state') emit(msg.state);
  else if (msg.type === 'event') eventListeners.forEach(f => f(msg.event));
  else if (msg.type === 'nav') navListeners.forEach(f => f(msg.page));
  else if (msg.type === 'reply') {
    const p = pending.get(msg.id);
    if (!p) return;
    pending.delete(msg.id);
    msg.ok ? p.resolve(msg.result) : p.reject(new Error(msg.error || '操作失败'));
  }
}

if (host) host.addEventListener('message', e => onMessage(e.data));

// ---------------- 模拟设备 ----------------

const mock = {
  state: {
    connected: true, headsetOnline: true, status: '已连接', battery: '96%', headset: '开机',
    firmware: '基站固件 40372.43 · 耳机固件 39964.43', message: '', dirty: false, activePreset: 3,
    presets: [{ index: 1, name: 'ASTRO' }, { index: 2, name: 'PRO' }, { index: 3, name: 'STUDIO' }],
    bands: [
      { band: 1, gain: 0, hz: 130, bw: 0 }, { band: 2, gain: 0, hz: 399, bw: 2867 },
      { band: 3, gain: 0, hz: 2500, bw: 2048 }, { band: 4, gain: 0, hz: 6500, bw: 2048 },
      { band: 5, gain: 0, hz: 8000, bw: 0 },
    ],
    noiseGate: 0, micLevel: 100, sideTone: 0, balance: 128, alertVolume: 50, autoStart: true,
    notify: true, headsetLog: true, theme: 'auto', accent: { light: '#005fb8', dark: '#60cdff' }, dataPath: 'C:\\Users\\you\\AppData\\Local\\OpenA50\\data\\opena50.db',
  },
  presetBands: {
    1: [[3, 100, 0], [1, 400, 3000], [-1, 1500, 2500], [2, 5000, 2500], [3, 10000, 0]],
    2: [[-5, 200, 0], [7, 4200, 2867], [-5, 7500, 2048], [6, 7800, 2048], [1, 5000, 0]],
    3: [[0, 130, 0], [0, 399, 2867], [0, 2500, 2048], [0, 6500, 2048], [0, 8000, 0]],
  },
  library: [
    ['astro', 'ASTRO', [6, -5, 0, 7, 7], [90, 406, 783, 4001, 7001], [0, 8192, 8192, 8192, 0]],
    ['pro', 'PRO', [5, -2, 1, 7, 1], [95, 406, 783, 3901, 6339], [0, 8192, 8192, 2048, 0]],
    ['studio', 'STUDIO', [0, 0, 0, 5, 7], [95, 419, 783, 3499, 6100], [0, 4096, 8192, 4096, 0]],
    ['media', 'MEDIA', [0, -3, 0, 2, 4], [95, 406, 783, 3901, 6339], [0, 8192, 8192, 6963, 0]],
    ['modkit', 'A50 MOD KIT', [-5, -7, 5, -7, 5], [200, 325, 2753, 6691, 11002], [0, 6963, 8192, 2048, 0]],
  ].map(([id, name, gains, hz, bw]) => ({ id: 'builtin-' + id, name, builtIn: true, gains, hz, bw })),
  push() { setTimeout(() => onMessage({ type: 'state', state: structuredClone(this.state) }), 0); },
  reply(id, ok = true, error, result) { setTimeout(() => onMessage({ type: 'reply', id, ok, error, result }), 60); },
  handle(id, method, p) {
    const s = this.state;
    switch (method) {
      case 'getState': break;
      case 'selectPreset':
        s.activePreset = p.preset;
        s.bands = this.presetBands[p.preset].map(([gain, hz, bw], i) => ({ band: i + 1, gain, hz, bw }));
        s.message = `已切换到 ${s.presets[p.preset - 1].name}`;
        break;
      case 'setGain': s.bands[p.band - 1].gain = p.gain; s.dirty = true; if (s.audition) s.audition.changed = true; break;
      case 'resetEq': s.bands.forEach(b => (b.gain = 0)); s.dirty = true; break;
      case 'rename': s.presets[s.activePreset - 1].name = p.name; s.dirty = true; break;
      case 'setNoiseGate': s.noiseGate = p.value; s.dirty = true; break;
      case 'setMicLevel': s.micLevel = p.value; s.dirty = true; break;
      case 'setSideTone': s.sideTone = p.value; s.dirty = true; break;
      case 'setBalance': s.balance = p.value; s.dirty = true; break;
      case 'setAlertVolume': s.alertVolume = p.value; s.dirty = true; break;
      case 'save': s.dirty = false; s.audition = null; s.message = '已保存到耳机，断电也不会丢'; break;
      case 'setAutoStart': s.autoStart = p.value; break;
      case 'refresh': break;
      case 'setNotify': s.notify = p.value; break;
      case 'setHeadsetLog': s.headsetLog = p.value; break;
      case 'collapse': case 'expand': case 'hideFlyout': case 'flyoutSize': break;
      case 'setTheme': s.theme = p.value; break;
      case 'setLanguage': s.langSetting = p.value; break;
      case 'getEvents': this.reply(id, true, undefined, mockDiag().events.filter(e => !p.before || e.ts < p.before).slice(0, p.limit || 100)); return;
      case 'getDevLog': this.reply(id, true, undefined, [
        [p.from + 8000, 'base', 'ERROR: Sequence mismatch! message(1) response(0)', false],
        [p.from + 12000, 'base', 'UI: slave disconnected', false],
        [p.from + 41000, 'base', 'UI: slave connected', false],
        [p.from + 41000, 'base', 'UI: batt: charge(0) level(87)', false]]); return;
      case 'reportSwitch': {
        const ev = { id: Date.now(), ts: Date.now(), kind: 'switch_fail', level: 'warn', title: '你报告：拨了关机，耳机没关',
          what: '你报告拨了关机开关但耳机没关。这一刻基站确认耳机仍然开着（不在底座上，电量 87%）。',
          cause: '耳机的调试输出里没有和开关相关的记录。', advice: '来回拨一次开关试试。', evidence: '{"headsetLog":["UI: accel_irq"]}' };
        setTimeout(() => this.reply(id, true, undefined, ev), 1200); return;
      }
      case 'getLibrary': this.reply(id, true, undefined, structuredClone(this.library)); return;
      case 'applyLibrary': {
        const l = this.library.find(x => x.id === p.id);
        if (!s.audition) this.orig = { bands: structuredClone(s.bands), name: s.presets[s.activePreset - 1].name, dirty: s.dirty };
        s.audition = { slot: s.activePreset, id: l.id, name: l.name, original: this.orig.name, userPreset: !l.builtIn, changed: false };
        s.bands = l.gains.map((gain, i) => ({ band: i + 1, gain, hz: l.hz[i], bw: l.bw[i] }));
        s.presets[s.activePreset - 1].name = l.name.slice(0, 20); s.dirty = true;
        s.message = `已把 ${l.name} 套用到 EQ ${s.activePreset}，记得点“保存到耳机”`;
        break;
      }
      case 'saveToLibrary': {
        const l = { id: 'u' + Date.now(), name: p.name, builtIn: false, gains: s.bands.map(b => b.gain), hz: s.bands.map(b => b.hz), bw: s.bands.map(b => b.bw) };
        this.library.push(l); this.reply(id, true, undefined, { id: l.id, name: l.name }); return;
      }
      case 'renameLibrary': this.library.find(x => x.id === p.id).name = p.name; break;
      case 'deleteLibrary': this.library = this.library.filter(x => x.id !== p.id); break;
      case 'newBlank': {
        let n = 1; while (this.library.some(x => x.name === `自定义 ${n}`)) n++;
        const l = { id: 'u' + Date.now(), name: `自定义 ${n}`, builtIn: false, gains: [0, 0, 0, 0, 0], hz: [95, 406, 783, 3901, 6339], bw: [0, 8192, 8192, 8192, 0] };
        this.library.push(l);
        this.handle('x', 'applyLibrary', { id: l.id });
        this.reply(id, true, undefined, { id: l.id, name: l.name }); return;
      }
      case 'undoAudition':
        s.bands = this.orig.bands; s.presets[s.audition.slot - 1].name = this.orig.name; s.dirty = this.orig.dirty;
        s.message = `已撤销，EQ ${s.audition.slot} 恢复成 ${this.orig.name}`; s.audition = null; break;
      case 'keepAudition': s.audition = null; break;
      case 'saveAudition': {
        const l = this.library.find(x => x.id === s.audition.id);
        l.gains = s.bands.map(b => b.gain); s.audition.changed = false; break;
      }
      case 'importLibrary': this.reply(id, true, undefined, 0); return;
      case 'exportLibrary': this.reply(id, true, undefined, true); return;
      case 'getSeries': this.reply(id, true, undefined, mockDiag().rows.filter(r => r[0] >= p.from - 120000 && r[0] <= p.to)); return;
    }
    this.push();
    this.reply(id);
  },
};

// 调试：在浏览器控制台里 window.mockDevice.state.connected = false; window.mockDevice.push()
if (isMock) window.mockDevice = mock;

// 模拟诊断数据：过去 3 天，一次电量跳变、一次短暂掉线、一次基站断开
let diagCache = null;
function mockDiag() {
  if (diagCache) return diagCache;
  const now = Date.now(), rows = [], events = [];
  const ev = (ts, kind, level, title, what, cause = '', advice = '', evidence = {}) =>
    events.push({ id: events.length + 1, ts, kind, level, title, what, cause, advice, evidence: JSON.stringify(evidence) });
  let bat = 100;
  for (let t = now - 3 * 86400e3; t <= now; t += 60e3) {
    const h = new Date(t).getHours();
    const sleeping = h >= 1 && h < 9;          // 夜里放在底座上
    const appOff = t > now - 40 * 3600e3 && t < now - 37 * 3600e3; // 程序没运行
    if (appOff) continue;
    const docked = sleeping;
    if (docked) bat = Math.min(100, bat + 0.4); else bat = Math.max(3, bat - 0.09);
    const baseLost = t > now - 5 * 3600e3 && t < now - 5 * 3600e3 + 4 * 60e3;
    const dropout = t > now - 2.5 * 3600e3 && t < now - 2.5 * 3600e3 + 60e3;
    rows.push([t, !baseLost, baseLost ? null : !dropout, baseLost ? null : docked, baseLost || dropout ? null : Math.round(bat),
      baseLost ? null : docked && bat < 100, !baseLost, !baseLost, null]);
  }
  ev(now - 50 * 3600e3, 'battery_jump', 'warn', '电量跳变 41% → 30%', '2 分 10 秒 内电量掉了 11%，而耳机没有在充电。',
    '电量计（BQ27421）的估算不准，或者电池老化后在负载变化时电压骤降。', '把耳机完整充满一次，再连续使用到自动关机。', { from: 41, to: 30 });
  ev(now - 40 * 3600e3, 'app_exit', 'info', 'OpenA50 退出', '程序停止记录。');
  ev(now - 37 * 3600e3, 'app_start', 'info', 'OpenA50 启动', '程序开始记录。');
  ev(now - 5 * 3600e3, 'base_lost', 'error', '基站断开了', '基站（USB 设备）从系统里消失了，耳机的声音和控制都会中断。',
    'USB 线松动、接口接触不良、USB 集线器/前置面板供电不足，或者基站自己重启了。', '换到机箱背后的 USB 口直接连接。', { reason: 'removed' });
  ev(now - 5 * 3600e3 + 4 * 60e3, 'base_back', 'info', '基站重新连接（断开了 4 分 0 秒）', '基站重新出现并连接成功。');
  ev(now - 2.5 * 3600e3 + 60e3, 'hs_dropout', 'warn', '耳机短暂掉线 1 分 0 秒', '耳机离线 1 分 0 秒 后又自己回来了（离线前电量 62%，回来后 62%）。',
    '离基站太远、中间有墙或金属遮挡、2.4G 干扰。', '把基站放在开阔位置。', { gapMs: 60000 });
  events.sort((a, b) => b.ts - a.ts);
  return (diagCache = { rows, events });
}
