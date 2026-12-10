// Language for the web UI. The app opens pages with ?lang=zh|en (switching language reloads the page);
// in a normal browser (dev mock) it follows the browser language, or ?lang=… in the address.
// Strings in JS are written as pairs: t('中文', 'English'). Static text in the HTML is translated by
// translatePage() with the HTML dictionary below (keyed by the Chinese text).

const q = new URLSearchParams(location.search).get('lang');
export const lang = q === 'en' || q === 'zh' ? q : (navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en';
export const en = lang === 'en';
document.documentElement.lang = en ? 'en' : 'zh-CN';

/** Pick the text for the current language. */
export const t = (zh, english) => (en ? english : zh);

const HTML = {
  '概览': 'Overview',
  '均衡器': 'Equalizer',
  '语音': 'Voice',
  '诊断': 'Diagnostics',
  '收起为小面板': 'Compact panel',
  '设置': 'Settings',
  '正在查找基站…': 'Looking for the base station…',
  '均衡器预设': 'EQ preset',
  '状态': 'Status',
  '耳机': 'Headset',
  '基站': 'Base station',
  '电量': 'Battery',
  '当前 EQ': 'Current EQ',
  '撤销': 'Undo',
  '存回库': 'Save to library',
  '保留': 'Keep',
  '拖动圆点调整各频段增益（±7 dB），改动立即生效。曲线根据设备参数计算，仅作参考。':
    'Drag the dots to set each band’s gain (±7 dB); changes apply immediately. The curve is computed from the device parameters and is only a guide.',
  '重命名此预设': 'Rename this preset',
  '所有频段归零': 'Reset all bands to 0',
  '预设库': 'Preset library',
  '新建空白预设': 'New blank preset',
  '从平直曲线开始，在当前槽位上边听边调，随时可以撤销': 'Start from a flat curve and tune it on the current slot while listening; undo any time',
  '把当前曲线存进库': 'Save the current curve to the library',
  '导入 .astroeq 文件': 'Import .astroeq files',
  '耳机里只有 3 个槽位，库存在电脑上，可以放任意多条。点一条可以在当前槽位上试听，不满意就撤销，槽位会恢复原样；满意了点“保存到耳机”才永久写进耳机。内置的 5 条是 Command Center 给 A50 的出厂预设，文件格式也和它通用。':
    'The headset has only 3 slots; the library lives on your PC and can hold any number of curves. Click one to try it on the current slot — undo restores the slot; click “Save to headset” to make it permanent. The 5 built-ins are Command Center’s factory presets for the A50, and the file format is compatible with it.',
  '噪声门': 'Noise gate',
  '直播': 'Streaming',
  '夜间': 'Night',
  '居家': 'Home',
  '比赛': 'Tournament',
  '麦克风': 'Microphone',
  '麦克风音量': 'Mic level',
  '恢复默认': 'Reset to default',
  '侧音': 'Sidetone',
  '侧音是在耳机里听到自己说话的音量。': 'Sidetone is how loud you hear your own voice in the headset.',
  '混音与提示音': 'Mix and alerts',
  '开机默认平衡': 'Default balance at power-on',
  '提示音音量': 'Alert volume',
  '正在读取记录…': 'Loading records…',
  '我刚拨了关机，耳机没关': 'I just switched off, but the headset stayed on',
  '耳机没关的时候马上点（托盘右键菜单里也有）。会记下这一刻的状态，以及耳机和基站自己的日志，几次之后就能对比出规律。':
    'Click right away when the headset didn’t turn off (also in the tray menu). It records the current state plus the headset’s and base’s own logs; after a few records you can compare them.',
  '6 小时': '6 h',
  '24 小时': '24 h',
  '7 天': '7 days',
  '30 天': '30 days',
  '电量与状态': 'Battery and status',
  '浅灰色竖条表示那段时间程序没在运行，没有数据。曲线上方的圆点是异常事件，点它可以跳到下面的详情。':
    'Light grey bars mean the app wasn’t running (no data). Dots above the curve are problems; click one to jump to its details below.',
  '事件': 'Events',
  '加载更早的事件': 'Load earlier events',
  '打开数据文件夹': 'Open data folder',
  '开机自动启动': 'Start with Windows',
  '启动后只在托盘显示。诊断记录需要程序常驻后台。': 'Starts in the tray only. Diagnostics need the app running in the background.',
  '外观': 'Appearance',
  '白天': 'Light',
  '黑夜': 'Dark',
  '自动': 'Auto',
  '“自动”跟随 Windows 的深浅色设置。': '“Auto” follows the Windows light/dark setting.',
  '异常时发送系统通知': 'Notify me about problems',
  '基站断开、耳机短暂掉线、电量跳变、声卡异常等情况会弹出通知。所有事件都会记录在“诊断”页，不受这个开关影响。':
    'Shows a notification when the base disconnects, the headset drops out, the battery jumps, the sound device fails, etc. Every event is still recorded on the Diagnostics page.',
  '持续读取耳机日志': 'Read headset log continuously',
  '耳机开着时，每 2 秒通过无线读一次耳机固件自己的日志（耳机里只留最近 128 字节，很快会被覆盖）。用来查“拨了关机没关”和“自己关机”的原因。关掉后只在点“我刚拨了关机”时才读。':
    'While the headset is on, reads its own firmware log over the air every 2 s (it only keeps the last 128 bytes, which are overwritten quickly). Used to find out why it “didn’t turn off” or “turned itself off”. When off, the log is read only when you click “I just switched off”.',
  '语言': 'Language',
  '跟随系统': 'System',
  '“跟随系统”按 Windows 的显示语言选择中文或英文。': '“System” picks Chinese or English from the Windows display language.',
  '重新读取设备': 'Re-read device',
  '关于': 'About',
  '版本': 'Version',
  '固件': 'Firmware',
  '设备协议参考 eh-fifty（MIT 许可）。固件升级请使用官方程序。':
    'Protocol based on eh-fifty (MIT). Use the official software for firmware updates. Not affiliated with Logitech or ASTRO Gaming.',
  '保存到耳机': 'Save to headset',
  '重命名预设': 'Rename preset',
  '最多 20 个字节，英文和数字最稳妥。保存到耳机后才会永久生效。': 'Up to 20 bytes; plain letters and digits are safest. Permanent only after “Save to headset”.',
  '完成': 'Done',
  '取消': 'Cancel',
  '导出文件': 'Export file',
  '重命名': 'Rename',
  '删除': 'Delete',
  '打开完整窗口': 'Open full window',
  '拨了关机没关': 'Didn’t turn off',
  '保存': 'Save',
};

const ATTRS = ['title', 'placeholder', 'aria-label', 'data-title'];

/** Translate the static text of the page (text nodes and a few attributes) when English is in use. */
export function translatePage(root = document.body) {
  if (!en) return;
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    const key = n.nodeValue.trim();
    if (key && HTML[key]) n.nodeValue = n.nodeValue.replace(key, HTML[key]);
  }
  root.querySelectorAll('*').forEach(el => {
    for (const a of ATTRS) {
      const v = el.getAttribute(a);
      if (v && HTML[v]) el.setAttribute(a, HTML[v]);
    }
  });
  if (HTML[document.title]) document.title = HTML[document.title];
}
