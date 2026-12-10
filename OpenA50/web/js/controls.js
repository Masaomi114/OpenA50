// Windows 11 Fluent 风格控件：分段选择、滑块、开关。接口和旧版一致，app.js / diag.js / flyout.js 共用。

const clamp = (v, a, b) => Math.min(b, Math.max(a, v));

// ---------------- 分段选择 ----------------

/**
 * @param {HTMLElement} root  .segmented 容器，内含若干 button[data-value]
 * @param {(value:string)=>void} onChange
 */
export function segmented(root, onChange) {
  const items = () => [...root.querySelectorAll(':scope > button')];
  const ind = document.createElement('div');
  ind.className = 'seg-indicator';
  root.prepend(ind);
  let value = null;

  function place(immediate) {
    const i = items().findIndex(b => b.dataset.value === String(value));
    ind.style.opacity = i < 0 ? '0' : '1';
    items().forEach((b, j) => b.classList.toggle('selected', j === i));
    if (i < 0) return;
    const b = items()[i];
    if (immediate) ind.style.transition = 'none';
    ind.style.width = `${b.offsetWidth}px`;
    ind.style.transform = `translateX(${b.offsetLeft}px)`;
    if (immediate) { ind.offsetWidth; ind.style.transition = ''; }
  }

  root.addEventListener('click', e => {
    const b = e.target.closest('button');
    if (!b || b.parentElement !== root || root.classList.contains('disabled')) return;
    const v = b.dataset.value;
    if (v === String(value)) return;
    value = v;
    place(false);
    onChange(v);
  });

  new ResizeObserver(() => place(true)).observe(root);

  return {
    set(v) { if (String(v) === String(value)) return; const first = value === null; value = String(v); place(first); },
    get value() { return value; },
  };
}

// ---------------- 滑块 ----------------

/**
 * @param {HTMLElement} root .slider，内部结构自动创建
 * @param {{min:number,max:number,step?:number,onInput:(v:number)=>void,snap?:number}} o
 *   snap：拖动经过这个值时会“顿一下”（指针离它 10 像素以内都停在这里），轨道上画一个小刻度。
 */
export function slider(root, o) {
  const step = o.step ?? 1;
  root.innerHTML = '<div class="track"><div class="fill"></div></div><div class="thumb"></div>';
  const SNAP_ENTER = 8, SNAP_EXIT = 28, SNAP_LEAN = 7;
  if (o.snap !== undefined) {
    const tick = document.createElement('div');
    tick.className = 'snap-tick';
    tick.style.left = `${(o.snap - o.min) / (o.max - o.min) * 100}%`;
    root.querySelector('.track').appendChild(tick);
  }
  const track = root.querySelector('.track');
  const fill = root.querySelector('.fill');
  const thumb = root.querySelector('.thumb');
  let value = o.min;
  let dragging = false;

  const frac = v => (v - o.min) / (o.max - o.min);
  function render(f = frac(value), lean = 0) {
    const w = track.offsetWidth;
    fill.style.width = `${f * w + lean}px`;
    thumb.style.transform = `translateX(${f * w + lean}px)`;
  }

  // 吸附（带回差）：指针靠近到 ENTER 像素以内时滑块被“吸”过去；吸住以后要拉开到 EXIT 像素
  // 以外才会脱开。吸住期间滑块朝指针方向被拽着轻微偏一点（越拉越紧），表现“对抗”的阻力；
  // 吸入和脱开都用一个很短的弹簧动画过渡，不会瞬移。
  let snapped = false, springTimer = 0;
  function spring() {
    root.classList.add('snap-spring');
    clearTimeout(springTimer);
    springTimer = setTimeout(() => root.classList.remove('snap-spring'), 160);
  }
  function setFromClient(clientX) {
    const r = track.getBoundingClientRect();
    const W = r.width;
    let f = W ? clamp((clientX - r.left) / W, 0, 1) : 0;
    let v = clamp(Math.round((o.min + f * (o.max - o.min)) / step) * step, o.min, o.max);
    let lean = 0;
    if (o.snap !== undefined) {
      const c = frac(o.snap) * W, d = f * W - c, ad = Math.abs(d);
      const was = snapped;
      snapped = was ? ad <= SNAP_EXIT : ad <= SNAP_ENTER;
      if (snapped) {
        f = frac(o.snap); v = o.snap;
        // 阻力：拉得越远偏得越多，但越来越吃力，最多偏 SNAP_LEAN 像素
        lean = Math.sign(d) * SNAP_LEAN * (1 - Math.exp(-ad / (SNAP_EXIT * 0.6)));
      }
      if (snapped !== was) spring();
      if (snapped && !was) { root.classList.remove('snap-pulse'); root.offsetWidth; root.classList.add('snap-pulse'); }
    }
    render(f, lean);
    if (v !== value) { value = v; o.onInput(v); }
  }

  root.addEventListener('pointerdown', e => {
    if (root.classList.contains('disabled')) return;
    dragging = true;
    try { root.setPointerCapture(e.pointerId); } catch { /* 合成事件没有真实指针 */ }
    root.classList.add('dragging');
    snapped = false;
    setFromClient(e.clientX);
  });
  root.addEventListener('pointermove', e => { if (dragging) setFromClient(e.clientX); });
  const end = () => {
    if (!dragging) return;
    dragging = false;
    root.classList.remove('dragging');
    if (snapped) spring(); // 松手时被拽偏的滑块弹回吸附点
    snapped = false;
    render(); // 吸附到刻度
  };
  root.addEventListener('pointerup', end);
  root.addEventListener('pointercancel', end);

  root.tabIndex = 0;
  root.addEventListener('keydown', e => {
    const d = e.key === 'ArrowRight' || e.key === 'ArrowUp' ? step : e.key === 'ArrowLeft' || e.key === 'ArrowDown' ? -step : 0;
    if (!d) return;
    e.preventDefault();
    value = clamp(value + d, o.min, o.max);
    render();
    o.onInput(value);
  });

  new ResizeObserver(() => render()).observe(root);

  return {
    set(v) { if (dragging) return; value = v; render(); },
    /** 由程序改值并通知（例如“恢复默认”），带一个滑过去的动画。 */
    reset(v) {
      root.classList.add('animating');
      value = v; render(); o.onInput(v);
      setTimeout(() => root.classList.remove('animating'), 260);
    },
    get value() { return value; },
    get dragging() { return dragging; },
  };
}

// ---------------- 开关 ----------------

export function toggle(root, onChange) {
  root.innerHTML = '<div class="knob"></div>';
  root.tabIndex = 0;
  let on = false;
  const flip = () => {
    if (root.classList.contains('disabled')) return;
    on = !on;
    root.classList.toggle('on', on);
    onChange(on);
  };
  root.addEventListener('click', flip);
  root.addEventListener('keydown', e => { if (e.key === ' ' || e.key === 'Enter') { e.preventDefault(); flip(); } });
  return { set(v) { if (v === on) return; on = v; root.classList.toggle('on', on); } };
}
