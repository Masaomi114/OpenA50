// EQ 曲线编辑器：按设备读到的 5 段（频点 / 带宽 / 增益）计算频响曲线，上下拖动圆点改增益。
// 第 1、5 段带宽为 0，按低/高搁架滤波处理；2–4 段为峰值滤波，Q = 4096 / 带宽值。
// 这是根据参数算出的示意曲线，不是对耳机实测。
const FS = 48000;
const F_MIN = 20, F_MAX = 20000;
const DB = 9; // 纵轴范围 ±9 dB（设备增益 ±7）
const clamp = (v, a, b) => Math.min(b, Math.max(a, v));

function coeffs(type, f0, gain, q) {
  const A = Math.pow(10, gain / 40);
  const w0 = 2 * Math.PI * f0 / FS;
  const cos = Math.cos(w0), sin = Math.sin(w0);
  if (type === 'peak') {
    const alpha = sin / (2 * q);
    return [1 + alpha * A, -2 * cos, 1 - alpha * A, 1 + alpha / A, -2 * cos, 1 - alpha / A];
  }
  const alpha = sin / 2 * Math.SQRT2;
  const s = 2 * Math.sqrt(A) * alpha;
  if (type === 'low') {
    return [
      A * ((A + 1) - (A - 1) * cos + s), 2 * A * ((A - 1) - (A + 1) * cos), A * ((A + 1) - (A - 1) * cos - s),
      (A + 1) + (A - 1) * cos + s, -2 * ((A - 1) + (A + 1) * cos), (A + 1) + (A - 1) * cos - s,
    ];
  }
  return [
    A * ((A + 1) + (A - 1) * cos + s), -2 * A * ((A - 1) + (A + 1) * cos), A * ((A + 1) + (A - 1) * cos - s),
    (A + 1) - (A - 1) * cos + s, 2 * ((A - 1) - (A + 1) * cos), (A + 1) - (A - 1) * cos - s,
  ];
}

function magDb([b0, b1, b2, a0, a1, a2], f) {
  const w = 2 * Math.PI * f / FS;
  const c1 = Math.cos(w), s1 = Math.sin(w), c2 = Math.cos(2 * w), s2 = Math.sin(2 * w);
  const nr = b0 + b1 * c1 + b2 * c2, ni = -(b1 * s1 + b2 * s2);
  const dr = a0 + a1 * c1 + a2 * c2, di = -(a1 * s1 + a2 * s2);
  return 10 * Math.log10((nr * nr + ni * ni) / (dr * dr + di * di));
}

function bandType(b, i, n) {
  if (b.bw > 0) return 'peak';
  return i === 0 ? 'low' : i === n - 1 ? 'high' : 'peak';
}

export function eqEditor(root, onGain) {
  root.innerHTML = `
    <svg class="eq-svg" preserveAspectRatio="none">
      <defs>
        <linearGradient id="eqFill" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stop-color="var(--accent)" stop-opacity=".22"/>
          <stop offset=".5" stop-color="var(--accent)" stop-opacity=".04"/>
          <stop offset="1" stop-color="var(--accent)" stop-opacity=".22"/>
        </linearGradient>
      </defs>
      <g class="grid"></g>
      <path class="area" fill="url(#eqFill)"/>
      <path class="curve"/>
    </svg>
    <div class="eq-knobs"></div>`;
  const svg = root.querySelector('svg');
  const grid = svg.querySelector('.grid');
  const area = svg.querySelector('.area');
  const curve = svg.querySelector('.curve');
  const knobLayer = root.querySelector('.eq-knobs');

  let bands = [];
  let knobs = [];
  let drag = null;
  let disabled = false;
  let curveD = '';
  const size = () => ({ w: root.clientWidth, h: root.clientHeight });
  const xOf = (f, w) => (Math.log10(f / F_MIN) / Math.log10(F_MAX / F_MIN)) * w;
  const yOf = (db, h) => h / 2 - (db / DB) * (h / 2 - 14);

  function drawGrid() {
    const { w, h } = size();
    svg.setAttribute('viewBox', `0 0 ${w} ${h}`);
    let g = '';
    for (const f of [50, 100, 200, 500, 1000, 2000, 5000, 10000]) {
      const x = xOf(f, w).toFixed(1);
      g += `<line x1="${x}" y1="0" x2="${x}" y2="${h}"/>`;
      g += `<text x="${+x + 3}" y="${h - 4}">${f >= 1000 ? f / 1000 + 'k' : f}</text>`;
    }
    for (const db of [-6, 0, 6]) {
      const y = yOf(db, h).toFixed(1);
      g += `<line class="${db === 0 ? 'zero' : ''}" x1="0" y1="${y}" x2="${w}" y2="${y}"/>`;
      g += `<text x="4" y="${+y - 3}">${db > 0 ? '+' + db : db}</text>`;
    }
    grid.innerHTML = g;
  }

  function drawCurve() {
    const { w, h } = size();
    if (!bands.length || !bands.every(b => b.hz > 0)) { curveD = ''; curve.setAttribute('d', ''); area.setAttribute('d', ''); return; }
    const cs = bands.map((b, i) => coeffs(bandType(b, i, bands.length), b.hz, b.gain, b.bw > 0 ? 4096 / b.bw : 0.707));
    let d = '';
    const N = 160;
    for (let i = 0; i <= N; i++) {
      const f = F_MIN * Math.pow(F_MAX / F_MIN, i / N);
      const db = cs.reduce((s, c) => s + magDb(c, f), 0);
      d += `${i ? 'L' : 'M'}${xOf(f, w).toFixed(1)},${yOf(clamp(db, -DB, DB), h).toFixed(1)}`;
    }
    curveD = d;
    curve.setAttribute('d', d);
    // 填充曲线和 0 dB 线之间的区域：提升的部分和衰减的部分都看得清
    const y0 = yOf(0, h).toFixed(1);
    area.setAttribute('d', `${d}L${w},${y0}L0,${y0}Z`);
  }

  function placeKnobs() {
    const { w, h } = size();
    bands.forEach((b, i) => {
      const k = knobs[i];
      if (!k) return;
      k.x = b.hz > 0 ? xOf(b.hz, w) : (i + 0.5) * w / bands.length;
      if (drag?.i !== i) k.y = yOf(b.gain, h);
      k.label.textContent = `${b.gain > 0 ? '+' : ''}${b.gain}`;
      k.render();
    });
  }

  function ensureKnobs(n) {
    if (knobs.length === n) return;
    knobLayer.innerHTML = '';
    knobs = [];
    for (let i = 0; i < n; i++) {
      const node = document.createElement('div');
      node.className = 'eq-knob';
      node.innerHTML = '<span></span>';
      knobLayer.appendChild(node);
      const k = { node, label: node.querySelector('span'), x: 0, y: 0 };
      k.render = () => { node.style.transform = `translate(${k.x - 11}px, ${k.y - 11}px)`; };
      node.addEventListener('pointerdown', e => {
        if (disabled) return;
        drag = { i, startY: e.clientY, startGain: bands[i].gain };
        try { node.setPointerCapture(e.pointerId); } catch { /* 合成事件没有真实指针 */ }
        node.classList.add('active');
      });
      node.addEventListener('pointermove', e => {
        if (drag?.i !== i) return;
        const { h } = size();
        const perDb = (h / 2 - 14) / DB;
        const y = clamp(yOf(drag.startGain, h) + (e.clientY - drag.startY), yOf(7, h), yOf(-7, h));
        k.y = y;
        k.render();
        const g = clamp(Math.round(drag.startGain - (e.clientY - drag.startY) / perDb), -7, 7);
        if (g !== bands[i].gain) {
          bands[i] = { ...bands[i], gain: g };
          k.label.textContent = `${g > 0 ? '+' : ''}${g}`;
          drawCurve();
          onGain(i + 1, g);
        }
      });
      const end = () => {
        if (drag?.i !== i) return;
        drag = null;
        node.classList.remove('active');
        k.y = yOf(bands[i].gain, size().h); // 吸附到整数 dB
        k.render();
      };
      node.addEventListener('pointerup', end);
      node.addEventListener('pointercancel', end);
      knobs.push(k);
    }
  }

  new ResizeObserver(() => { drawGrid(); drawCurve(); placeKnobs(); }).observe(root);

  return {
    set(newBands, isDisabled) {
      disabled = isDisabled;
      root.classList.toggle('disabled', isDisabled);
      // 正在拖的那一段以本地值为准，避免回显打架
      bands = newBands.map((b, i) => (drag?.i === i ? { ...b, gain: bands[i].gain } : { ...b }));
      ensureKnobs(bands.length);
      drawGrid();
      drawCurve();
      placeKnobs();
    },
  };
}

/** 预设库缩略图：返回 SVG path（0 dB 在中线），bands = [{gain, hz, bw}]。 */
export function miniCurve(bands, w, h, range = DB) {
  const cs = bands.map((b, i) => coeffs(bandType(b, i, bands.length), b.hz, b.gain, b.bw > 0 ? 4096 / b.bw : 0.707));
  const x = f => (Math.log10(f / F_MIN) / Math.log10(F_MAX / F_MIN)) * w;
  const y = db => h / 2 - (clamp(db, -range, range) / range) * (h / 2 - 2);
  let d = '';
  for (let i = 0; i <= 64; i++) {
    const f = F_MIN * Math.pow(F_MAX / F_MIN, i / 64);
    d += `${i ? 'L' : 'M'}${x(f).toFixed(1)},${y(cs.reduce((s, c) => s + magDb(c, f), 0)).toFixed(1)}`;
  }
  return d;
}
