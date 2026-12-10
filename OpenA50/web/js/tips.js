// 悬停说明：鼠标在带 data-tip 的元素上停 0.6 秒，弹出这一项的解释。
// data-tip 写说明正文；可选 data-tip-title（标题）、data-tip-def（默认值那一行）。
const DELAY = 600;
let el = null, timer = 0, current = null;

function bubble() {
  if (el) return el;
  el = document.createElement('div');
  el.className = 'tip';
  el.setAttribute('role', 'tooltip');
  document.body.appendChild(el);
  return el;
}

function show(target) {
  const b = bubble();
  const title = target.dataset.tipTitle;
  const def = target.dataset.tipDef;
  b.innerHTML = '';
  if (title) { const t = document.createElement('b'); t.textContent = title; b.appendChild(t); }
  b.appendChild(document.createTextNode(target.dataset.tip));
  if (def) { const d = document.createElement('span'); d.className = 'tip-def'; d.textContent = def; b.appendChild(d); }
  b.style.left = '0px'; b.style.top = '0px';
  b.classList.add('show');
  const r = target.getBoundingClientRect(), br = b.getBoundingClientRect();
  const vw = innerWidth, vh = innerHeight;
  let left = Math.min(Math.max(8, r.left), vw - br.width - 8);
  let top = r.bottom + 8;
  if (top + br.height > vh - 8) top = r.top - br.height - 8; // 下面放不下就放上面
  b.style.left = `${left}px`; b.style.top = `${Math.max(8, top)}px`;
}

function hide() {
  clearTimeout(timer);
  current = null;
  el?.classList.remove('show');
}

export function initTips(root = document) {
  root.addEventListener('pointerover', e => {
    const t = e.target.closest?.('[data-tip]');
    if (t === current) return;
    hide();
    if (!t || !t.dataset.tip) return;
    current = t;
    timer = setTimeout(() => { if (current === t) show(t); }, DELAY);
  });
  root.addEventListener('pointerout', e => {
    if (!current) return;
    if (e.relatedTarget && current.contains(e.relatedTarget)) return;
    hide();
  });
  // 点下去、滚动、按键时收起，不挡操作
  for (const ev of ['pointerdown', 'wheel', 'keydown']) root.addEventListener(ev, hide, { passive: true });
  addEventListener('blur', hide);
}

/** 给一组 [data-value] 子元素按值设置说明（分段选择的每一项）。 */
export function tipValues(container, map, title) {
  container.querySelectorAll('[data-value]').forEach(b => {
    const text = map[b.dataset.value];
    if (!text) return;
    b.dataset.tip = text;
    if (title) b.dataset.tipTitle = title(b);
  });
}
