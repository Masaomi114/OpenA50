// 均衡器页的“预设库”：电脑上存任意多条曲线，点一条预览，套用到当前槽位；存当前曲线、导入/导出 .astroeq。
import { t as tr } from './i18n.js';
import { miniCurve } from './eq.js';

const $ = id => document.getElementById(id);
const fmtHz = hz => (hz >= 1000 ? `${+(hz / 1000).toFixed(1)}k` : `${hz}`);
const fmtDb = g => (g > 0 ? `+${g}` : `${g}`);
const toBands = p => p.gains.map((gain, i) => ({ gain, hz: p.hz[i], bw: p.bw[i] }));
const sameCurve = (p, bands) => bands?.length === 5 && bands.every((b, i) => b.gain === p.gains[i] && b.hz === p.hz[i] && b.bw === p.bw[i]);

function curveSvg(p, w, h, cls) {
  return `<svg class="${cls}" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none">
    <line x1="0" y1="${h / 2}" x2="${w}" y2="${h / 2}"/><path d="${miniCurve(toBands(p), w, h)}"/></svg>`;
}

export function presetLibrary({ call, toast, getState }) {
  const list = $('lib-list');
  const backdrop = $('lib-backdrop');
  const title = $('lib-title'), nameInput = $('lib-name'), preview = $('lib-preview'), bandsEl = $('lib-bands');
  const hint = $('lib-hint'), tools = $('lib-tools'), ok = $('lib-ok');
  let items = [];
  let sheet = null; // { mode: 'view' | 'save' | 'rename', item }

  async function load() {
    try { items = await call('getLibrary'); } catch (e) { toast(e.message); return; }
    renderList();
  }

  let lastKey = '';
  function renderList() {
    const s = getState();
    const key = JSON.stringify([items, s?.headsetOnline, s?.bands]);
    if (key === lastKey) return; // 状态推送很频繁，没变就不重画
    lastKey = key;
    list.innerHTML = '';
    for (const p of items) {
      const b = document.createElement('button');
      b.className = 'row action lib-row';
      const inUse = s?.headsetOnline && sameCurve(p, s.bands);
      b.innerHTML = `${curveSvg(p, 64, 28, 'lib-thumb')}
        <div class="label"><span class="lib-name"></span>${p.builtIn ? tr('<span class="lib-tag">内置</span>', '<span class="lib-tag">Built-in</span>') : ''}${inUse ? tr('<span class="lib-tag on">当前槽位</span>', '<span class="lib-tag on">Current slot</span>') : ''}</div>
        <svg class="chev"><use href="#i-chevron"/></svg>`;
      b.querySelector('.lib-name').textContent = p.name;
      b.addEventListener('click', () => open('view', p));
      list.appendChild(b);
    }
  }

  function open(mode, item) {
    const s = getState();
    sheet = { mode, item };
    const online = !!(s?.connected && s.headsetOnline);
    const slot = s?.presets?.find(x => x.index === s.activePreset);
    const curve = mode === 'save' ? { gains: s.bands.map(b => b.gain), hz: s.bands.map(b => b.hz), bw: s.bands.map(b => b.bw) } : item;

    title.textContent = mode === 'save' ? tr('存进预设库', 'Save to library') : mode === 'rename' ? tr('重命名', 'Rename') : item.name;
    nameInput.hidden = mode === 'view';
    nameInput.value = mode === 'save' ? (slot?.name ?? '') : mode === 'rename' ? item.name : '';
    preview.innerHTML = curveSvg(curve, 352, 96, 'lib-big');
    bandsEl.innerHTML = curve.gains.map((g, i) => `<div><b>${fmtDb(g)}</b><span>${fmtHz(curve.hz[i])} Hz</span></div>`).join('');
    tools.hidden = mode !== 'view';
    $('lib-rename').hidden = $('lib-delete').hidden = !!item?.builtIn;

    if (mode === 'view') {
      const au = s?.audition;
      const orig = au && au.slot === s.activePreset ? au.original : slot?.name;
      ok.textContent = online ? tr(`在 EQ ${s.activePreset} 上试听`, `Try on EQ ${s.activePreset}`) : tr('耳机未开机', 'Headset is off');
      ok.disabled = !online;
      hint.textContent = online
        ? tr(`暂时替换 EQ ${s.activePreset}（${orig}）的增益、频点、带宽和名称。不满意点“撤销”恢复原样；点“保存到耳机”才永久生效。`, `Temporarily replaces the gains, frequencies, bandwidths and name of EQ ${s.activePreset} (${orig}). “Undo” restores it; “Save to headset” makes it permanent.`)
        : tr('开机或放回底座后才能试听。', 'Turn the headset on or dock it to try presets.');
    } else {
      ok.textContent = mode === 'save' ? tr('存进库', 'Save') : tr('完成', 'Done');
      ok.disabled = false;
      hint.textContent = mode === 'save' ? tr(`保存 EQ ${s.activePreset} 现在的曲线（增益 + 频点 + 带宽）。`, `Saves the current curve of EQ ${s.activePreset} (gains + frequencies + bandwidths).`) : '';
    }
    backdrop.classList.add('show');
    if (!nameInput.hidden) setTimeout(() => { nameInput.focus(); nameInput.select(); }, 60);
  }
  const close = () => { backdrop.classList.remove('show'); sheet = null; };

  async function confirm() {
    if (!sheet) return;
    const { mode, item } = sheet;
    try {
      if (mode === 'view') {
        ok.disabled = true;
        ok.textContent = tr('正在写入…', 'Writing…');
        await call('applyLibrary', { id: item.id });
        close();
      } else {
        const name = nameInput.value.trim();
        if (!name) { nameInput.focus(); return; }
        if (mode === 'save') {
          const r = await call('saveToLibrary', { name });
          toast(tr(`已存进预设库：${r.name}`, `Saved to the library: ${r.name}`));
        } else await call('renameLibrary', { id: item.id, name });
        close();
        await load();
      }
    } catch (e) {
      toast(e.message);
      if (mode === 'view') open('view', item);
    }
  }

  ok.addEventListener('click', confirm);
  $('lib-cancel').addEventListener('click', close);
  backdrop.addEventListener('click', e => { if (e.target === backdrop) close(); });
  nameInput.addEventListener('keydown', e => {
    if (e.key === 'Enter') confirm();
    if (e.key === 'Escape') close();
  });
  backdrop.addEventListener('keydown', e => { if (e.key === 'Escape') close(); });

  $('lib-rename').addEventListener('click', () => open('rename', sheet.item));
  $('lib-delete').addEventListener('click', async () => {
    const { item } = sheet;
    const btn = $('lib-delete');
    // 点两次才删，避免误触
    if (!btn.classList.contains('armed')) {
      btn.classList.add('armed');
      btn.textContent = tr('再点一次删除', 'Click again to delete');
      setTimeout(() => { btn.classList.remove('armed'); btn.textContent = tr('删除', 'Delete'); }, 3000);
      return;
    }
    btn.classList.remove('armed');
    btn.textContent = tr('删除', 'Delete');
    try { await call('deleteLibrary', { id: item.id }); close(); toast(tr(`已删除 ${item.name}`, `Deleted ${item.name}`)); await load(); }
    catch (e) { toast(e.message); }
  });
  $('lib-export').addEventListener('click', async () => {
    try { if (await call('exportLibrary', { id: sheet.item.id })) toast(tr('已导出', 'Exported')); }
    catch (e) { toast(e.message); }
  });

  $('btn-lib-save').addEventListener('click', () => {
    const s = getState();
    if (!s?.connected || !s.headsetOnline) { toast(tr('耳机未开机，读不到当前曲线', 'Headset is off; the current curve cannot be read')); return; }
    open('save');
  });
  $('btn-lib-new').addEventListener('click', async e => {
    const s = getState();
    if (!s?.connected || !s.headsetOnline) { toast(tr('耳机未开机：开机或放回底座后再新建', 'Headset is off: turn it on or dock it first')); return; }
    const btn = e.currentTarget;
    btn.disabled = true;
    try { await call('newBlank'); await load(); document.getElementById('eq').scrollIntoView({ behavior: 'smooth', block: 'center' }); }
    catch (err) { toast(err.message); }
    finally { btn.disabled = false; }
  });

  // ---------------- 试听横幅 ----------------
  const au = $('audition');
  const auBusy = async (method, after) => {
    au.querySelectorAll('button').forEach(b => (b.disabled = true));
    try { await call(method); after?.(); } catch (e) { toast(e.message); }
    finally { au.querySelectorAll('button').forEach(b => (b.disabled = false)); }
  };
  $('au-undo').addEventListener('click', () => auBusy('undoAudition'));
  $('au-keep').addEventListener('click', () => auBusy('keepAudition'));
  $('au-save').addEventListener('click', () => auBusy('saveAudition', load));

  function renderAudition(s) {
    const a = s?.connected && s.headsetOnline ? s.audition : null;
    au.hidden = !a;
    if (!a) return;
    $('au-title').textContent = tr(`正在试听：${a.name}${a.changed ? '（已调整）' : ''}`, `Trying: ${a.name}${a.changed ? ' (edited)' : ''}`);
    $('au-sub').textContent = s.activePreset === a.slot
      ? tr(`EQ ${a.slot} 原来的「${a.original}」已暂存，撤销就恢复。拖动圆点可以边听边调。`, `EQ ${a.slot}’s original “${a.original}” is kept aside; Undo restores it. Drag the dots to tune while listening.`)
      : tr(`试听在 EQ ${a.slot} 上，原来的「${a.original}」已暂存。`, `Trying on EQ ${a.slot}; the original “${a.original}” is kept aside.`);
    $('au-save').hidden = !(a.userPreset && a.changed);
  }

  $('btn-lib-import').addEventListener('click', async () => {
    try {
      const n = await call('importLibrary');
      if (n === null || n === undefined) return;
      toast(n ? tr(`导入了 ${n} 条`, `Imported ${n}`) : tr('这些预设库里已经有了', 'These are already in the library'));
      await load();
    } catch (e) { toast(e.message); }
  });

  load();
  return { render() { renderList(); renderAudition(getState()); } };
}
