<p align="right"><a href="README.md">English</a> &nbsp;·&nbsp; <b>简体中文</b></p>

<p align="center"><img src="docs/images/logo.svg" width="112" alt="OpenA50"></p>

<h1 align="center">OpenA50</h1>

<p align="center"><b>ASTRO A50 Gen 4</b> 无线耳机的开源 Windows 控制程序<br>启动快、连接稳，还能在后台记录掉线和电量问题。</p>

<p align="center"><a href="https://github.com/Masaomi114/OpenA50/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/Masaomi114/OpenA50?style=flat-square&color=f25c00"></a> <a href="#运行环境"><img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white"></a> <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white"></a> <a href="README.md"><img alt="zh / en" src="https://img.shields.io/badge/UI-中文%20%7C%20English-555?style=flat-square"></a> <a href="LICENSE"><img alt="MIT" src="https://img.shields.io/github/license/Masaomi114/OpenA50?style=flat-square&color=2ea44f"></a></p>

<p align="center"><a href="https://github.com/Masaomi114/OpenA50/releases/latest"><b>⬇ 下载</b></a> &nbsp;·&nbsp; <a href="#功能">功能</a> &nbsp;·&nbsp; <a href="#截图">截图</a> &nbsp;·&nbsp; <a href="#使用">使用</a> &nbsp;·&nbsp; <a href="docs/protocol.zh-CN.md">协议笔记</a></p>

<p align="center"><img src="docs/images/home-zh.png" width="760" alt="OpenA50"></p>

> **非官方项目。** OpenA50 和 Logitech、ASTRO Gaming 没有任何关系，也没有得到它们的认可或支持。“ASTRO”“A50”是各自所有者的商标，这里只用来说明支持哪款硬件。
> 程序用逆向得到的命令和基站通信，**风险自负**。不提供固件升级，升级请用官方程序。

## 功能

- **约 1 秒启动**，常驻托盘；基站拔插后自动重连。
- **均衡器**：切换 3 个槽位，在实时频响曲线上拖动 5 个频段（±7 dB），改名、归零。
- **预设库**：存在电脑上，条数不限。可以在当前槽位上试听、撤销、保留或保存到耳机；能导入导出 Command Center 的 `.astroeq` 文件，自带它的 5 条出厂预设。频点和带宽也会一起写入，不只是增益。
- **语音**：噪声门（直播 / 夜间 / 居家 / 比赛）、麦克风音量、侧音、开机默认平衡、提示音音量。每项都有恢复默认按钮，中点有吸附，鼠标停在名字上会显示说明。
- **保存到耳机**：只有点了才写进闪存；其他改动立即生效，但断电后恢复。
- **托盘小面板**；`OpenA50.exe --eq 1|2|3` 可以绑到快捷方式或宏键上切换 EQ。
- **诊断**（后台运行，永久保存在本地 SQLite 文件）：
  - 每 2 秒采样基站、耳机、底座、电量、充电、EQ、Windows 声卡状态；
  - 读取基站和耳机固件自己的调试日志；
  - 把状态变化翻译成“发生了什么 / 可能原因 / 建议操作”的事件：基站断开（拔出 / 卡住 / 睡眠）、耳机掉线、自动休眠、电量耗尽、电量跳变、充电不涨、无线错误、固件错误码、A50 声卡不可用或不是默认设备；
  - **“我刚拨了关机，耳机没关”** 按钮，记下这一刻的状态和两边的日志；
  - 电量 / 状态曲线和时间线；出问题时弹 Windows 通知。
- **中英双语**（设置 → 语言，或跟随 Windows）。

## 截图

<table>
  <tr>
    <td width="50%"><img src="docs/images/eq-zh.png" alt="均衡器和预设库"><p align="center"><sub>均衡器和预设库</sub></p></td>
    <td width="50%"><img src="docs/images/voice-zh.png" alt="语音设置"><p align="center"><sub>语音设置</sub></p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/diag-zh.png" alt="诊断"><p align="center"><sub>诊断</sub></p></td>
    <td width="50%" align="center"><img src="docs/images/flyout-zh.png" width="300" alt="托盘小面板"><p align="center"><sub>托盘小面板</sub></p></td>
  </tr>
</table>

## 运行环境

- Windows 10/11，x64
- [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0)
- WebView2 运行时（Windows 11 自带）
- ASTRO A50 **Gen 4** 基站。其他代（Gen 3、A50 X / Gen 5）协议不同，不支持。

## 使用

1. 从 [Releases](https://github.com/Masaomi114/OpenA50/releases/latest) 下载 `OpenA50-<版本>-win-x64.zip`，解压到任意位置（或按下面的方法自己编译）。`web\` 文件夹要和 `OpenA50.exe` 放在一起。
2. **先退出 Astro Command Center / G HUB。** 同一时间只能有一个程序和基站通信，两个程序同时发命令可能把基站卡死，只能拔插恢复。
3. 运行 `OpenA50.exe`。点 × 是收进托盘；彻底退出请右键托盘图标选“退出”。
4. 第一次从非开发目录运行时会打开“开机自动启动”（在“启动”文件夹放一个最小化启动的快捷方式），可以在设置页或托盘菜单里关掉。

| 参数 | 作用 |
|---|---|
| `--minimized` | 只在托盘启动 |
| `--eq 1\|2\|3` | 切换 EQ 后退出（程序在运行时交给它去切）。退出码 0 成功，1 没找到设备或失败，2 参数错误 |
| `--test-toast` | 发一条测试通知后退出 |

数据（诊断数据库、预设库）存在 `%LOCALAPPDATA%\OpenA50\data`。想做成便携版：在 exe 所在目录（或上级目录）建一个 `data` 文件夹并放一个 `opena50.db`，程序就会用那里。

## 排查经验

- **Game 和 Voice 只有一路有声音，或者选 Voice 输出后全没声音**：基站很可能接在 USB 集线器后面（包括主板、显示器内置的集线器），和无线鼠标、键盘接收器等设备共用带宽。基站要同时传 Game、Voice 和麦克风三路等时音频，请插到直接连在电脑 USB 控制器上的接口。
- 换 USB 口后 Windows 会新建声卡（“2- Astro A50 Game”等），设置都是默认值：记得重新关掉音频增强，并在各个软件里重新选择设备。

## 编译

```powershell
dotnet build OpenA50.sln
dotnet test
dotnet publish OpenA50\OpenA50.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

界面是普通的 HTML/CSS/JS（不需要编译），在 `OpenA50\web`。在浏览器里用模拟设备调界面：`python OpenA50\tools\devserver.py 5180`，然后打开 `http://127.0.0.1:5180/?lang=zh`。

## 安全规则

OpenA50 **永不发送** 重启、DFU、刷写、配对、生产命令，也不发耳机的 `0xC5`（会终止 UI 线程）和 `0xD3`（清空电量计）。`0x61`（存到闪存）只在点“保存到耳机”时发送。转发给耳机的命令都带超时字节（不带会让基站 HID 线程卡死约 72 分钟）。所有和基站的通信都经过同一个优先级队列。详见 [docs/protocol.zh-CN.md](docs/protocol.zh-CN.md)。

## 致谢

- 协议基础来自 Tom Dryer 的 [eh-fifty](https://github.com/tdryer/eh-fifty)（MIT）。
- 回应的判断方式对照了 [HeadsetControl](https://github.com/Sapd/HeadsetControl)。
- `tools/eqfit` 可以用 [AutoEq](https://github.com/jaakkopasanen/AutoEq) 收录的公开测量数据，把 A50 的 EQ 拟合到目标曲线（比如扩散场）；测量数据不在仓库里。

## 许可证

[MIT](LICENSE)
