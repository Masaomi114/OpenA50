// 全程序的悬停说明文字。key 是 CSS 选择器，值是 [说明] 或 [说明, 默认值那一行]。
// 滑条和噪声门的说明在 settings.js 里（主窗口和小面板共用）。
import { t as tr } from './i18n.js';
import { tipValues } from './tips.js';
import { GATE } from './settings.js';

const EQ_SLOT = tr('耳机里一共 3 个 EQ 槽位，耳机上的 EQ 按键也是在这 3 个之间切换。点这里切换当前用哪一个，曲线在“均衡器”页里改。', 'The headset has 3 EQ slots; its EQ button cycles through them too. Click to choose the active one; edit the curve on the Equalizer page.');

export const GATE_TIPS = Object.fromEntries(GATE.map((g, i) => [i, g.tip]));

const MAIN = {
  // 概览
  '[data-page="home"] .row:nth-child(1) .label': [tr('耳机开没开机、在不在底座上。耳机关机又不在底座上时，基站联系不到它，很多设置读不出来。', 'Whether the headset is on and whether it is docked. When it is off and not docked the base can’t reach it, so many settings can’t be read.')],
  '[data-page="home"] .row:nth-child(2) .label': [tr('基站（插 USB 的那个底座）有没有被电脑识别到。断开时声音和控制都会中断。', 'Whether the PC sees the base station (the USB dock). When it is disconnected, audio and control stop.')],
  '[data-page="home"] .row:nth-child(3) .label': [tr('耳机电池电量，由耳机里的电量芯片估算。⚡ 表示正在充电。', 'Headset battery level, estimated by its fuel gauge. ⚡ means charging.')],
  '[data-page="home"] .row:nth-child(4) .label': [tr('耳机现在用的是哪个 EQ 槽位和它的名字。', 'Which EQ slot the headset is using, and its name.')],
  // 均衡器
  '#btn-rename': [tr('给当前槽位改个名字（最多 20 个字节，英文和数字最稳妥）。名字只是标签，改名不会改曲线。', 'Rename the current slot (up to 20 bytes; letters and digits are safest). The name is just a label; it doesn’t change the curve.')],
  '#btn-reset': [tr('把当前槽位 5 个频段的增益都设成 0 dB（频点和带宽不变）。没点“保存到耳机”之前，关机就会恢复。', 'Sets all 5 band gains of the current slot to 0 dB (frequencies and bandwidths stay). Reverts at power-off unless you click “Save to headset”.')],
  '#btn-lib-new': [tr('在预设库里建一条平直的新曲线，并马上放到当前槽位上试听。调满意后可以“存回库”，再“撤销”把槽位恢复原样。', 'Creates a flat curve in the library and tries it on the current slot right away. When you like it, “Save to library”, then “Undo” to restore the slot.')],
  '#btn-lib-save': [tr('把当前槽位的曲线（增益 + 频点 + 带宽）复制一份存进电脑上的预设库，以后随时可以套回来。', 'Copies the current slot’s curve (gains + frequencies + bandwidths) into the library on your PC so you can apply it again later.')],
  '#btn-lib-import': [tr('导入 Astro Command Center 的 .astroeq 预设文件。打开的文件夹默认就是 Command Center 存预设的地方。', 'Import .astroeq preset files from Astro Command Center. The dialog opens where Command Center keeps its presets.')],
  // 诊断
  '#btn-switch': [tr('拨了关机开关但耳机没关的时候马上点。会记下这一刻的状态和耳机、基站自己的日志，几次之后就能看出规律。', 'Click right away when you switched off but the headset stayed on. Records the current state and the headset’s and base’s own logs; a few records reveal the pattern.')],
  '#btn-datafolder': [tr('打开存诊断记录的文件夹（opena50.db）。记录永久保留，不会自动删除。', 'Opens the folder with the diagnostic records (opena50.db). Records are kept forever, never deleted automatically.')],
  // 设置
  '[data-page="settings"] .row:has(#tg-autostart) .label': [tr('登录 Windows 后自动在托盘里启动（不弹窗口）。诊断记录需要程序一直在后台运行。', 'Starts in the tray after you sign in to Windows (no window). Diagnostics need the app running in the background.')],
  '[data-page="settings"] .row:has(#tg-notify) .label': [tr('基站断开、耳机掉线、电量跳变、声卡异常时弹出 Windows 通知。关掉后事件仍然会记在“诊断”页。', 'Shows a Windows notification when the base disconnects, the headset drops out, the battery jumps or the sound device fails. Events are still recorded on the Diagnostics page when this is off.')],
  '[data-page="settings"] .row:has(#tg-hslog) .label': [tr('耳机开着时每 2 秒读一次耳机自己的日志，用来查“拨了关机没关”和“自己关机”的原因。基本不费电，也不影响声音。', 'Reads the headset’s own log every 2 s while it is on, to find out why it “didn’t turn off” or “turned itself off”. Uses almost no battery and doesn’t affect audio.')],
  '#btn-refresh': [tr('重新从耳机和基站读一遍所有设置（EQ、名称、麦克风、平衡等）。界面显示的和耳机实际不一致时用。', 'Reads all settings from the headset and base again (EQ, names, mic, balance…). Use it when the app and the headset disagree.')],
};

export function applyMainTips() {
  for (const [sel, [tip, def]] of Object.entries(MAIN)) {
    document.querySelectorAll(sel).forEach(el => {
      el.dataset.tip = tip;
      if (def) el.dataset.tipDef = def;
    });
  }
  for (const id of ['seg-home', 'seg-eq']) {
    document.querySelectorAll(`#${id} [data-value]`).forEach(b => { b.dataset.tip = EQ_SLOT; });
  }
  tipValues(document.getElementById('seg-gate'), GATE_TIPS, b => tr(`噪声门 · ${b.textContent}`, `Noise gate · ${b.textContent}`));
  tipValues(document.getElementById('seg-theme'), {
    light: tr('始终用浅色界面。', 'Always use the light theme.'), dark: tr('始终用深色界面。', 'Always use the dark theme.'), auto: tr('跟随 Windows 的深浅色设置自动切换。', 'Follow the Windows light/dark setting.'),
  });
  tipValues(document.getElementById('seg-range'), {
    6: tr('看最近 6 小时的电量和状态。', 'Show battery and status for the last 6 hours.'), 24: tr('看最近 24 小时。', 'Last 24 hours.'), 168: tr('看最近 7 天。', 'Last 7 days.'), 720: tr('看最近 30 天。', 'Last 30 days.'),
  });
}

export const FLYOUT = {
  '#f-gate': [tr('点一下切到下一档噪声门：直播 → 夜间 → 居家 → 比赛，门限一档比一档高。', 'Click for the next noise gate mode: Streaming → Night → Home → Tournament, each with a higher threshold.')],
  '#f-switch': [tr('拨了关机开关但耳机没关的时候马上点，记下这一刻的状态和日志。', 'Click right away when you switched off but the headset stayed on; records the state and logs.')],
  '#f-expand': [tr('打开完整窗口。', 'Open the full window.')],
  '#f-diag': [tr('打开诊断页，看电量曲线和所有事件。', 'Open Diagnostics: battery chart and all events.')],
  '#f-save': [tr('把刚才的改动写进耳机，断电也不会丢。', 'Write the recent changes into the headset so they survive power-off.')],
};
export const FLYOUT_EQ = EQ_SLOT;
