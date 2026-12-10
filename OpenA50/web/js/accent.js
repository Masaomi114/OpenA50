// 系统强调色：程序从 Windows 读出浅色 / 深色两种变体，随状态推送；页面按当前深浅色选用。
export function applyAccent(s) {
  if (!s?.accent) return;
  const dark = matchMedia('(prefers-color-scheme: dark)').matches;
  const c = dark ? s.accent.dark : s.accent.light;
  if (c) document.documentElement.style.setProperty('--accent', c);
}
