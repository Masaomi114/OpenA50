// 诊断页：电量曲线 + 状态色带 + 事件时间线。数据来自 C# 端的 SQLite 记录。
import { t as tr } from './i18n.js';
import { segmented } from './controls.js';

const NS = 'http://www.w3.org/2000/svg';
const HOUR = 3600e3, DAY = 24 * HOUR;
const GAP = 150e3; // 两条记录相隔超过这个时间（心跳是 60 秒）就认为中间程序没在运行

// 行格式：[ts, base, on, docked, battery, charging, audioOk, audioDefault, error]
const T = 0, BASE = 1, ON = 2, DOCK = 3, BAT = 4, CHG = 5, AOK = 6, ADEF = 7;

const LANES = [
  { name: tr('耳机', 'Headset'), state: r => r[ON] === true ? ['on', tr('开机', 'On')] : r[BASE] && r[ON] === false ? [null, tr('关机', 'Off')] : [null, '—'] },
  { name: tr('底座', 'Dock'), state: r => r[DOCK] === true ? ['dock', r[CHG] ? tr('在底座 · 充电中', 'Docked · charging') : tr('在底座', 'Docked')] : [null, r[DOCK] === false ? tr('不在底座', 'Not docked') : '—'] },
  { name: tr('基站', 'Base'), state: r => r[BASE] ? ['ok', tr('已连接', 'Connected')] : ['bad', tr('断开', 'Disconnected')] },
  { name: tr('声卡', 'Audio'), state: r => !r[BASE] ? [null, '—'] : r[AOK] === false ? ['bad', tr('不可用', 'Unavailable')] : r[ADEF] === false ? ['warn', tr('不是默认设备', 'Not the default device')] : ['ok', tr('正常', 'OK')] },
];

const pad = n => String(n).padStart(2, '0');
const hms = t => { const d = new Date(t); return `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`; };
const IS_ERR = l => /error|fail|mismatch|exceeded/i.test(l);
// 这些事件和设备无关，不显示设备日志
const NO_LOG = new Set(['app_start', 'app_exit', 'sleep', 'resume', 'diag_error', 'baselog_off', 'audio_default_away', 'audio_default_back']);
const hm = t => { const d = new Date(t); return `${pad(d.getHours())}:${pad(d.getMinutes())}`; };
const md = t => { const d = new Date(t); return `${d.getMonth() + 1}/${d.getDate()}`; };
function dayLabel(t) {
  const d = new Date(t), today = new Date();
  const start = new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime();
  if (t >= start) return tr('今天', 'Today');
  if (t >= start - DAY) return tr('昨天', 'Yesterday');
  return tr(`${d.getMonth() + 1}月${d.getDate()}日`, d.toLocaleDateString('en', { month: 'short', day: 'numeric' }));
}
function ago(t) {
  const s = (Date.now() - t) / 1000;
  if (s < 60) return tr('刚刚', 'just now');
  if (s < 3600) return tr(`${Math.floor(s / 60)} 分钟前`, `${Math.floor(s / 60)} min ago`);
  if (s < 86400) return tr(`${Math.floor(s / 3600)} 小时前`, `${Math.floor(s / 3600)} h ago`);
  return tr(`${Math.floor(s / 86400)} 天前`, `${Math.floor(s / 86400)} days ago`);
}
function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
}
function svg(tag, attrs = {}) {
  const e = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v);
  return e;
}

/** 把记录切成区间：每条记录的状态持续到下一条，超过 GAP 视为程序没运行。 */
function intervals(rows, from, to) {
  const out = [], gaps = [];
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    const next = rows[i + 1]?.[T] ?? to;
    let end = next - r[T] > GAP ? r[T] + 60e3 : next;
    if (i === rows.length - 1 && to - r[T] > GAP) end = r[T] + 60e3;
    const s = Math.max(r[T], from), e = Math.min(end, to);
    if (e > s) out.push({ s, e, r });
    const gs = Math.max(end, from), ge = Math.min(next, to);
    if (ge - gs > 1000) gaps.push([gs, ge]);
  }
  if (!rows.length || rows[0][T] > from) gaps.unshift([from, Math.min(rows[0]?.[T] ?? to, to)]);
  return { out, gaps };
}

export function diagPage({ call, onEvent, toast }) {
  const $ = id => document.getElementById(id);
  const chartBox = $('d-chart');
  const timeline = $('d-timeline');
  const more = $('d-more');
  let hours = 24;
  let visible = false;
  let events = [];       // 已加载的事件（新 → 旧）
  let exhausted = false;
  let expanded = new Set();
  let lastData = null;

  const range = segmented($('seg-range'), v => { hours = +v; refresh(); });
  range.set('24');

  $('btn-datafolder').addEventListener('click', () => call('openDataFolder').catch(e => toast(e.message)));

  // ---------------- 图表 ----------------

  const tip = el('div', 'chart-tip');
  const W = () => chartBox.clientWidth;
  const H = 232, PL = 36, PR = 8;
  const PLOT = { top: 22, bottom: 128 };
  const LANE_TOP = 142, LANE_H = 10, LANE_GAP = 7;
  const AXIS_Y = 224;

  function draw() {
    if (!lastData) return;
    const { rows, from, to } = lastData;
    const w = W();
    if (w < 50) return;
    const x = t => PL + (t - from) / (to - from) * (w - PL - PR);
    const y = b => PLOT.bottom - b / 100 * (PLOT.bottom - PLOT.top);
    const root = svg('svg', { width: w, height: H, viewBox: `0 0 ${w} ${H}`, class: 'chart-svg' });
    const { out, gaps } = intervals(rows, from, to);

    // 没有数据的时间段
    for (const [gs, ge] of gaps)
      root.append(svg('rect', { x: x(gs), y: PLOT.top - 6, width: Math.max(1, x(ge) - x(gs)), height: LANE_TOP + 4 * (LANE_H + LANE_GAP) - PLOT.top, class: 'nodata' }));

    // 电量网格（0 / 50 / 100）
    for (const b of [0, 50, 100]) {
      root.append(svg('line', { x1: PL, x2: w - PR, y1: y(b), y2: y(b), class: b === 0 ? 'axis' : 'grid' }));
      const t = svg('text', { x: PL - 6, y: y(b) + 3.5, class: 'tick', 'text-anchor': 'end' });
      t.textContent = `${b}%`;
      root.append(t);
    }

    // 电量曲线：连接各记录点，遇到空档断开；同一像素列只取一个点
    let d = '', lastPx = -1, run = null;
    const endRun = () => { if (run) d += `L${x(run.e).toFixed(1)},${y(run.b)}`; run = null; };
    for (const iv of out) {
      const b = iv.r[BAT];
      if (b == null) { endRun(); continue; }
      if (run && Math.abs(iv.s - run.e) > 1000) endRun();
      const px = Math.round(x(iv.s));
      if (!run) d += `M${x(iv.s).toFixed(1)},${y(b)}`;
      else if (px !== lastPx) d += `L${x(iv.s).toFixed(1)},${y(b)}`;
      lastPx = px;
      run = { e: iv.e, b };
    }
    endRun();
    root.append(svg('path', { d, class: 'bat-line' }));

    // 状态色带
    LANES.forEach((lane, li) => {
      const ly = LANE_TOP + li * (LANE_H + LANE_GAP);
      const label = svg('text', { x: PL - 6, y: ly + LANE_H - 1, class: 'tick', 'text-anchor': 'end' });
      label.textContent = lane.name;
      root.append(label);
      let cur = null;
      const flush = () => { if (cur && cur.cls) root.append(svg('rect', { x: x(cur.s), y: ly, width: Math.max(1.5, x(cur.e) - x(cur.s)), height: LANE_H, rx: 3, class: `lane ${cur.cls}` })); };
      for (const iv of out) {
        const [cls] = lane.state(iv.r);
        if (cur && cur.cls === cls && Math.abs(cur.e - iv.s) < 1000) { cur.e = iv.e; continue; }
        flush();
        cur = { cls, s: iv.s, e: iv.e };
      }
      flush();
    });

    // 时间轴
    const hours = lastData.hours;
    const step = hours <= 6 ? HOUR : hours <= 24 ? 4 * HOUR : hours <= 168 ? DAY : 5 * DAY;
    // 刻度对齐到本地整点 / 零点
    const d0 = new Date(from);
    let t0;
    if (step >= DAY) { d0.setHours(0, 0, 0, 0); t0 = d0.getTime() + DAY; }
    else { d0.setMinutes(0, 0, 0); t0 = d0.getTime() + HOUR; while (new Date(t0).getHours() % (step / HOUR)) t0 += HOUR; }
    for (let t = t0; t < to; t += step) {
      const tx = x(t);
      if (tx < PL + 14 || tx > w - PR - 14) continue;
      root.append(svg('line', { x1: tx, x2: tx, y1: PLOT.top, y2: PLOT.bottom, class: 'grid v' }));
      const lb = svg('text', { x: tx, y: AXIS_Y, class: 'tick', 'text-anchor': 'middle' });
      lb.textContent = step >= DAY ? md(t) : hm(t);
      root.append(lb);
    }

    // 十字线
    const cross = svg('line', { y1: PLOT.top - 6, y2: LANE_TOP + 4 * (LANE_H + LANE_GAP) - LANE_GAP, class: 'cross' });
    root.append(cross);

    // 事件标记（只标异常），放在曲线上方
    const marks = events.filter(e => e.level !== 'info' && e.ts >= from && e.ts <= to);
    const markG = svg('g');
    for (const e of marks) {
      const g = svg('g', { class: `mark ${e.level}`, transform: `translate(${x(e.ts)},${PLOT.top - 12})` });
      g.append(svg('circle', { r: 11, class: 'hit' }), svg('circle', { r: 4.5, class: 'dot' }));
      g.addEventListener('pointerenter', () => showTip(x(e.ts), `<b>${hm(e.ts)} ${md(e.ts)}</b><br>${escape(e.title)}`));
      g.addEventListener('pointerleave', hideTip);
      g.addEventListener('click', () => focusEvent(e.id));
      markG.append(g);
    }

    // 悬停：显示这一刻的状态
    const hover = svg('rect', { x: PL, y: PLOT.top - 6, width: w - PL - PR, height: AXIS_Y - PLOT.top, class: 'hover' });
    hover.addEventListener('pointermove', ev => {
      const rx = ev.clientX - root.getBoundingClientRect().left;
      const t = from + (rx - PL) / (w - PL - PR) * (to - from);
      const iv = out.find(v => t >= v.s && t < v.e);
      cross.setAttribute('x1', rx); cross.setAttribute('x2', rx);
      cross.style.opacity = 1;
      if (!iv) { showTip(rx, tr(`<b>${md(t)} ${hm(t)}</b><br>没有数据（程序没在运行）`, `<b>${md(t)} ${hm(t)}</b><br>No data (the app wasn’t running)`)); return; }
      const r = iv.r;
      const lines = [`<b>${md(t)} ${hm(t)}</b>`, tr(`电量　${r[BAT] != null ? r[BAT] + '%' : '—'}`, `Battery  ${r[BAT] != null ? r[BAT] + '%' : '—'}`)];
      for (const lane of LANES) lines.push(`${lane.name}　${lane.state(r)[1]}`);
      showTip(rx, lines.join('<br>'));
    });
    hover.addEventListener('pointerleave', () => { cross.style.opacity = 0; hideTip(); });
    root.append(hover, markG);

    chartBox.replaceChildren(root, tip);
  }

  function escape(s) { const d = document.createElement('div'); d.textContent = s; return d.innerHTML; }
  function showTip(px, html) {
    tip.innerHTML = html;
    tip.classList.add('show');
    const w = W(), tw = tip.offsetWidth;
    tip.style.left = `${Math.min(w - tw - 4, Math.max(4, px + 12 + tw > w ? px - tw - 12 : px + 12))}px`;
  }
  function hideTip() { tip.classList.remove('show'); }

  // ---------------- 时间线 ----------------

  function renderTimeline() {
    timeline.replaceChildren();
    if (!events.length) {
      timeline.append(el('div', 'empty', tr('还没有记录到事件。', 'No events recorded yet.')));
    }
    let curDay = null, group = null;
    for (const e of events) {
      const day = dayLabel(e.ts);
      if (day !== curDay) {
        curDay = day;
        timeline.append(el('div', 'day-title', day));
        group = el('div', 'group events');
        timeline.append(group);
      }
      group.append(eventRow(e));
    }
    more.style.display = exhausted || !events.length ? 'none' : '';
  }

  function eventRow(e) {
    const wrap = el('div', `ev ${e.level}`);
    wrap.dataset.id = e.id;
    const head = el('button', 'row ev-head');
    head.append(el('span', 'ev-dot'), el('span', 'label', e.title), el('span', 'value small', hm(e.ts)));
    wrap.append(head);
    const hasDetail = e.what || e.cause || e.advice;
    if (hasDetail) {
      const body = el('div', 'ev-body');
      const sec = (t, v) => { if (!v) return; body.append(el('div', 'ev-k', t), el('div', 'ev-v', v)); };
      sec(tr('发生了什么', 'What happened'), e.what);
      sec(tr('可能原因', 'Possible cause'), e.cause);
      sec(tr('建议', 'What to do'), e.advice);
      if (!NO_LOG.has(e.kind)) body.append(devLogBlock(e));
      if (e.evidence && e.evidence !== '{}' && e.evidence !== 'null') {
        const det = el('details', 'ev-raw');
        det.append(el('summary', null, tr('原始记录', 'Raw record')));
        let txt = e.evidence;
        try { txt = JSON.stringify(JSON.parse(e.evidence), null, 2); } catch { }
        det.append(el('pre', null, txt));
        body.append(det);
      }
      wrap.append(body);
      head.addEventListener('click', () => {
        wrap.classList.toggle('open');
        if (wrap.classList.contains('open')) expanded.add(e.id); else expanded.delete(e.id);
      });
      if (expanded.has(e.id)) wrap.classList.add('open');
    } else head.classList.add('plain');
    return wrap;
  }

  /** 展开时才去取前后 30 秒的设备日志（基站自己记的，和耳机上报的）。 */
  function devLogBlock(e) {
    const det = el('details', 'ev-raw ev-log');
    det.append(el('summary', null, tr('前后 30 秒的设备日志', 'Device log ±30 s')));
    const pre = el('pre', null, tr('读取中…', 'Loading…'));
    det.append(pre);
    let loaded = false;
    det.addEventListener('toggle', async () => {
      if (!det.open || loaded) return;
      loaded = true;
      try {
        const rows = await call('getDevLog', { from: e.ts - 30e3, to: e.ts + 30e3 });
        if (!rows?.length) { pre.textContent = tr('这段时间没有设备日志。', 'No device log in this period.'); return; }
        // 连续重复的行合并成 ×N
        const merged = [];
        for (const r of rows) {
          // 程序入库时已把同一次读到的重复行合并成 "xxx ×N"
          const m = /^(.*) ×(\d+)$/.exec(r[2]);
          const line = m ? m[1] : r[2], n = m ? +m[2] : 1;
          const last = merged[merged.length - 1];
          if (last && last.src === r[1] && last.line === line) last.n += n;
          else merged.push({ ts: r[0], src: r[1], line, approx: r[3], n });
        }
        pre.replaceChildren(...merged.map(({ ts, src, line, approx, n }) => {
          const ln = el('div', `log-line${IS_ERR(line) ? ' err' : ''}`);
          const at = ts < e.ts ? `−${Math.round((e.ts - ts) / 1000)}s` : `+${Math.round((ts - e.ts) / 1000)}s`;
          ln.append(el('span', 'log-t', `${approx ? '≈' : ' '}${hms(ts)} ${at.padStart(5)}`), el('span', 'log-src', src === 'base' ? tr('基站', 'Base') : tr('耳机', 'Headset')),
            document.createTextNode(line + (n > 1 ? `  ×${n}` : '')));
          return ln;
        }));
        if (merged.some(m => m.approx)) pre.append(el('div', 'log-note', tr('≈ 表示时间是推算的：这些是读取时设备里已有的旧日志，实际发生时间更早。', '≈ means the time is estimated: these lines were already in the device when read, so they happened earlier.')));
      } catch (err) { pre.textContent = tr('读取失败：', 'Loading failed: ') + err.message; loaded = false; }
    });
    return det;
  }

  // 报告开关失灵
  const switchBtn = $('btn-switch'), switchLabel = $('btn-switch-label');
  switchBtn.addEventListener('click', async () => {
    if (switchBtn.disabled) return;
    switchBtn.disabled = true;
    const old = switchLabel.textContent;
    switchLabel.textContent = tr('正在记录，读耳机日志需要几秒…', 'Recording; reading the headset log takes a few seconds…');
    try {
      const ev = await call('reportSwitch');
      if (ev) {
        if (!events.some(x => x.id === ev.id)) events.unshift(ev);
        focusEvent(ev.id);
        toast(tr('已记录，详情见下面的事件', 'Recorded; see the event below'));
      }
    } catch (err) { toast(err.message); }
    finally { switchBtn.disabled = false; switchLabel.textContent = old; }
  });

  function focusEvent(id) {
    expanded.add(id);
    renderTimeline();
    const node = timeline.querySelector(`.ev[data-id="${id}"]`);
    if (!node) return;
    node.scrollIntoView({ behavior: 'smooth', block: 'center' });
    node.animate([{ background: 'color-mix(in srgb, var(--accent) 18%, transparent)' }, { background: 'transparent' }], { duration: 1400 });
  }

  // ---------------- 摘要 ----------------

  function renderSummary(from) {
    const bad = events.filter(e => e.level !== 'info' && e.ts >= from);
    const icon = $('d-sum-icon');
    const title = $('d-sum-title'), sub = $('d-sum-sub');
    const span = hours >= 168 ? tr(`过去 ${hours / 24} 天`, `In the last ${hours / 24} days`) : tr(`过去 ${hours} 小时`, `In the last ${hours} hours`);
    if (!bad.length) {
      icon.style.setProperty('--c', 'var(--green)');
      icon.innerHTML = '<svg><use href="#i-check"/></svg>';
      title.textContent = tr(`${span}没有异常`, `${span}: no problems`);
      sub.textContent = '';
    } else {
      const err = bad.some(e => e.level === 'error');
      icon.style.setProperty('--c', err ? 'var(--red)' : 'var(--orange)');
      icon.innerHTML = '<svg><use href="#i-info"/></svg>';
      title.textContent = tr(`${span}有 ${bad.length} 次异常`, `${span}: ${bad.length} problem${bad.length > 1 ? 's' : ''}`);
      sub.textContent = tr(`最近：${bad[0].title} · ${ago(bad[0].ts)}`, `Latest: ${bad[0].title} · ${ago(bad[0].ts)}`);
    }
  }

  // ---------------- 数据 ----------------

  let reqSeq = 0;
  async function refresh() {
    const my = ++reqSeq; // 切换范围时旧请求的结果作废
    const h = hours;
    try {
      const to = Date.now(), from = to - h * HOUR;
      const limit = Math.max(100, events.length);
      const [rows, evs] = await Promise.all([
        call('getSeries', { from, to }),
        call('getEvents', { before: 0, limit }),
      ]);
      if (my !== reqSeq) return;
      events = evs ?? [];
      exhausted = events.length < limit;
      lastData = { rows: rows ?? [], from, to, hours: h };
      draw();
      renderTimeline();
      renderSummary(from);
    } catch (e) { if (my === reqSeq) toast(e.message); }
  }

  more.addEventListener('click', async () => {
    const before = events[events.length - 1]?.ts ?? 0;
    const older = await call('getEvents', { before, limit: 100 });
    if (!older?.length || older.length < 100) exhausted = true;
    events = events.concat(older ?? []);
    renderTimeline();
  });

  // 新事件：立即插到时间线顶部，曲线稍后刷新
  let pendingRefresh = 0;
  onEvent(e => {
    if (events.some(x => x.id === e.id)) return;
    events.unshift(e);
    if (events.length > 500) events.length = 500; // 页面一直开着时不要无限增长
    if (!visible) return;
    renderTimeline();
    if (lastData) renderSummary(lastData.from);
    clearTimeout(pendingRefresh);
    pendingRefresh = setTimeout(refresh, 1500);
  });

  let timer = 0;
  new ResizeObserver(() => { if (visible) draw(); }).observe(chartBox);

  return {
    show() {
      visible = true;
      refresh();
      clearInterval(timer);
      timer = setInterval(refresh, 30e3);
    },
    hide() { visible = false; clearInterval(timer); },
  };
}
