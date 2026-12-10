// 语音页的设置项：范围、默认值、吸附点、显示格式、悬停说明。主窗口和托盘小面板共用这一份，
// 改默认值或说明文字只改这里。
import { t as tr } from './i18n.js';
import { slider } from './controls.js';

const pct = v => `${v}%`;

/** 平衡 0–255 → “均衡 / 游戏 60% / 语音 70%”。 */
export const balText = v => {
  const g = Math.round(v / 255 * 100);
  return g === 50 ? tr('均衡', 'Balanced') : g > 50 ? tr(`游戏 ${g}%`, `Game ${g}%`) : tr(`语音 ${100 - g}%`, `Voice ${100 - g}%`);
};

/**
 * 滑条设置。def = 恢复默认的值；snap = 拖到附近会吸住的点；
 * tip / short = 主窗口 / 小面板里悬停在名字上的说明；defNote = 说明最后一行（默认值是怎么来的）。
 * 默认值：平衡来自基站固件的出厂设置表（128）；其他三项固件里没能对上号，用常用值。
 */
export const SLIDERS = {
  mic: {
    method: 'setMicLevel', key: 'micLevel', min: 0, max: 100, def: 100, format: pct,
    tip: tr('麦克风送出去的音量，也就是队友和对方听到你的声音有多大。声音太小别人听不清，太大容易爆音、把键盘声也带进去。', 'How loud your microphone is — how loudly teammates hear you. Too low and they can’t hear you; too high and it distorts and picks up your keyboard.'),
    short: tr('队友和对方听到你的声音有多大。太小别人听不清，太大容易爆音。', 'How loudly others hear you. Too low and they can’t hear you; too high and it distorts.'),
    defNote: tr('常用值 100%（出厂值没能确认）', 'Typical value 100% (factory value not confirmed)'),
  },
  side: {
    method: 'setSideTone', key: 'sideTone', min: 0, max: 100, def: 0, format: pct,
    tip: tr('把你自己说话的声音实时送回你的耳机里。戴着封闭耳机说话时会觉得闷、不自觉提高音量，开一点侧音就自然了。0% 就是完全听不到自己。', 'Feeds your own voice back into the headset. Closed headphones make your voice sound muffled so you talk louder; a little sidetone feels natural. 0% means you don’t hear yourself at all.'),
    defNote: tr('常用值 0%（出厂值没能确认）', 'Typical value 0% (factory value not confirmed)'),
  },
  bal: {
    method: 'setBalance', key: 'balance', min: 0, max: 255, def: 128, snap: 128, format: balText,
    tip: tr('耳机开机时游戏声和语音声的比例，往左语音大、往右游戏大。只决定开机时的初始位置，使用中可以用耳机右侧的平衡按键随时调。中间有吸附点。', 'The game/voice mix when the headset powers on — left is more voice, right is more game. Only sets the starting point; use the balance buttons on the headset any time. Snaps at the middle.'),
    short: tr('耳机开机时游戏声和语音声的比例，往左语音大、往右游戏大。用的时候也可以按耳机上的平衡键随时调。中间有吸附点。', 'The game/voice mix at power-on — left is more voice, right is more game. The headset’s balance buttons change it any time. Snaps at the middle.'),
    defNote: tr('出厂默认 50%（均衡，基站固件里的值是 128）', 'Factory default 50% (balanced; 128 in the base firmware)'),
  },
  alert: {
    method: 'setAlertVolume', key: 'alertVolume', min: 0, max: 100, def: 50, snap: 50, format: pct,
    tip: tr('耳机自己发出的提示音有多响，比如开机、关机、低电量、切换 EQ 时的“嘀”声。不影响游戏和语音的音量。中间有吸附点。', 'How loud the headset’s own beeps are (power on/off, low battery, EQ switch). Doesn’t affect game or voice volume. Snaps at the middle.'),
    defNote: tr('常用值 50%（出厂值没能确认）', 'Typical value 50% (factory value not confirmed)'),
  },
};

/** 噪声门 4 档：名字、页面上的一句话说明、悬停说明。 */
export const GATE = [
  { name: tr('直播', 'Streaming'), desc: tr('直播：门限最低，几乎不切掉声音，适合安静房间和直播。', 'Streaming: lowest threshold, cuts almost nothing; for quiet rooms and streaming.'), tip: tr('门限最低，几乎不切掉声音。适合安静房间、直播，声音最自然。', 'Lowest threshold, cuts almost nothing. For quiet rooms and streaming; sounds most natural.') },
  { name: tr('夜间', 'Night'), desc: tr('夜间：轻度降噪，压掉键盘声和风扇声。', 'Night: light gating, removes keyboard and fan noise.'), tip: tr('轻度降噪：压掉键盘声、风扇声这类小噪音，正常说话不受影响。', 'Light gating: removes small noises like keyboard and fans; normal speech is unaffected.') },
  { name: tr('居家', 'Home'), desc: tr('居家：中度降噪，适合有家人说话、电视声的环境。', 'Home: medium gating, for rooms with other people talking or a TV.'), tip: tr('中度降噪：家里有人说话、开着电视时用，小声说话可能被切掉一部分。', 'Medium gating: for when others are talking or the TV is on; quiet speech may be partly cut.') },
  { name: tr('比赛', 'Tournament'), desc: tr('比赛：门限最高，只在你大声说话时开麦，适合网吧和线下赛。', 'Tournament: highest threshold, opens only when you speak loudly; for LAN cafes and events.'), tip: tr('门限最高：只有你清楚、大声说话时才开麦，适合网吧和线下比赛。', 'Highest threshold: opens only when you speak clearly and loudly; for LAN cafes and live events.') },
];

/**
 * 把页面上的滑条接起来。
 * @param {Record<string, {slider: string, value: string}>} ids  每个设置项对应的元素 id
 * @param {(method: string, params: object) => void} act  发给程序
 * @param {{short?: boolean}} [opt]  short = 用小面板的短说明
 * 页面结构：滑条所在的 .row / .f-slider 里有 .name（悬停说明挂这里）和 .reset-btn[data-reset=key]。
 * 返回 { render(state) }。
 */
export function bindSliders(ids, act, opt = {}) {
  const $ = id => document.getElementById(id);
  const items = Object.entries(ids).map(([key, { slider: sid, value: vid }]) => {
    const def = SLIDERS[key];
    const el = $(sid), valueEl = $(vid);
    const row = el.closest('.row, .f-slider');
    const name = row?.querySelector('.name');
    if (name) {
      name.dataset.tip = (opt.short && def.short) || def.tip;
      name.dataset.tipDef = def.defNote;
    }
    const s = slider(el, {
      min: def.min, max: def.max, snap: def.snap,
      onInput: v => { valueEl.textContent = def.format(v); act(def.method, { value: v }); sync(); },
    });
    const reset = row?.querySelector(`.reset-btn[data-reset="${key}"]`);
    reset?.addEventListener('click', () => s.reset(def.def));
    return { key, def, s, valueEl, reset };
  });

  // ↺ 恢复默认：只有当前值不是默认值时才出现（鼠标移到这一行时显示）
  function sync() {
    for (const it of items) it.reset?.classList.toggle('show', it.s.value !== it.def.def);
  }

  return {
    render(state) {
      for (const it of items) {
        const v = state[it.def.key];
        it.s.set(v);
        if (!it.s.dragging) it.valueEl.textContent = it.def.format(v);
      }
      sync();
    },
  };
}
