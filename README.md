<p align="right"><b>English</b> &nbsp;·&nbsp; <a href="README.zh-CN.md">简体中文</a></p>

<p align="center"><img src="docs/images/logo.svg" width="112" alt="OpenA50"></p>

<h1 align="center">OpenA50</h1>

<p align="center">A fast, open-source control app and diagnostics recorder<br>for the <b>ASTRO A50 Gen 4</b> wireless headset on Windows.</p>

<p align="center"><a href="https://github.com/Masaomi114/OpenA50/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/Masaomi114/OpenA50?style=flat-square&color=f25c00"></a> <a href="#requirements"><img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white"></a> <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white"></a> <a href="README.zh-CN.md"><img alt="zh / en" src="https://img.shields.io/badge/UI-中文%20%7C%20English-555?style=flat-square"></a> <a href="LICENSE"><img alt="MIT" src="https://img.shields.io/github/license/Masaomi114/OpenA50?style=flat-square&color=2ea44f"></a></p>

<p align="center"><a href="https://github.com/Masaomi114/OpenA50/releases/latest"><b>⬇ Download</b></a> &nbsp;·&nbsp; <a href="#features">Features</a> &nbsp;·&nbsp; <a href="#screenshots">Screenshots</a> &nbsp;·&nbsp; <a href="#install--use">Install</a> &nbsp;·&nbsp; <a href="docs/protocol.md">Protocol notes</a></p>

<p align="center"><img src="docs/images/home-en.png" width="760" alt="OpenA50"></p>

> **Unofficial.** OpenA50 is not affiliated with, endorsed by, or supported by Logitech or ASTRO Gaming.
> "ASTRO" and "A50" are trademarks of their owners and are used here only to say which hardware this works with.
> It talks to the base station with reverse-engineered commands — **use at your own risk**.
> It does **not** update firmware; use the official software for that.

## Features

- **Starts in about a second**, lives in the tray, reconnects automatically when the base is replugged.
- **EQ**: switch the 3 slots, drag 5 bands (±7 dB) on a live response curve, rename slots, reset.
- **Preset library** on your PC with any number of curves: try one on the current slot and undo, keep it, or save it to the headset. Imports/exports Command Center `.astroeq` files; includes Command Center's 5 factory presets. Frequencies and bandwidths are written too, not only gains.
- **Voice**: noise gate (Streaming / Night / Home / Tournament), mic level, sidetone, default game/voice balance, alert volume — with reset-to-default buttons, a snap point at the middle, and hover help on every option.
- **Save to headset** writes to flash only when you ask; everything else is live but reverts at power-off.
- **Compact panel** from the tray icon; `OpenA50.exe --eq 1|2|3` to switch EQ from a shortcut or macro key.
- **Diagnostics** (runs in the background, kept forever in a local SQLite file):
  - samples base / headset / dock / battery / charging / EQ / Windows audio device every 2 s;
  - reads the base's and headset's own firmware debug logs;
  - turns state changes into events with *what happened / possible cause / what to do*: base disconnected (unplugged vs. stalled vs. sleep), headset dropouts, auto-sleep, empty-battery shutdown, battery jumps, charging stalls, wireless errors, firmware error codes, the A50 sound device missing or not default;
  - an **"I just switched off, but it stayed on"** button that captures the moment with both logs;
  - battery/status chart and timeline; Windows notifications for problems.
- **Chinese and English** UI (Settings → Language, or follow Windows).

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/images/eq-en.png" alt="Equalizer & preset library"><p align="center"><sub>Equalizer & preset library</sub></p></td>
    <td width="50%"><img src="docs/images/voice-en.png" alt="Voice settings"><p align="center"><sub>Voice settings</sub></p></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/diag-en.png" alt="Diagnostics"><p align="center"><sub>Diagnostics</sub></p></td>
    <td width="50%" align="center"><img src="docs/images/flyout-en.png" width="300" alt="Compact tray panel"><p align="center"><sub>Compact tray panel</sub></p></td>
  </tr>
</table>

## Requirements

- Windows 10/11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- WebView2 Runtime (included in Windows 11)
- An ASTRO A50 **Gen 4** base station. Other generations (Gen 3, A50 X / Gen 5) use different protocols and are not supported.

## Install / use

1. Download `OpenA50-<version>-win-x64.zip` from [Releases](https://github.com/Masaomi114/OpenA50/releases/latest) and unzip it anywhere (or build it, below). Keep the `web\` folder next to `OpenA50.exe`.
2. **Quit Astro Command Center / G HUB first.** Only one program may talk to the base at a time — two clients sending commands at once can hang the base until you replug it.
3. Run `OpenA50.exe`. Closing the window minimizes to the tray; right-click the tray icon → Exit to quit.
4. On first run from a non-development folder it enables "Start with Windows" (a shortcut in the Startup folder, minimized). Turn it off in Settings or the tray menu.

Command line:

| Option | Meaning |
|---|---|
| `--minimized` | start in the tray only |
| `--eq 1\|2\|3` | switch EQ and exit (handed to the running instance if there is one). Exit code 0 = OK, 1 = no device / failed, 2 = bad argument |
| `--test-toast` | send a test notification and exit |

Data (diagnostics database, preset library) goes to `%LOCALAPPDATA%\OpenA50\data`. For a portable setup, create a `data` folder with an `opena50.db` file next to the exe (or in a parent folder) and it will be used instead.

## Tips from real-world debugging

- **Only one of Game/Voice has sound, or selecting Voice silences everything**: the base is probably behind a USB hub (including hubs built into motherboards or monitors) shared with other devices such as wireless mouse/keyboard receivers. The base needs isochronous bandwidth for Game, Voice and the mic at the same time — plug it into a port directly on the PC's USB controller.
- After moving the base to another port Windows creates new audio devices ("2- Astro A50 Game" etc.) with default settings — turn audio enhancements off again and re-select the devices in your apps.

## Build

```powershell
dotnet build OpenA50.sln
dotnet test
dotnet publish OpenA50\OpenA50.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

The UI is plain HTML/CSS/JS (no build step) in `OpenA50\web`. To work on it in a normal browser with a simulated device: `python OpenA50\tools\devserver.py 5180` and open `http://127.0.0.1:5180/?lang=en`.

## Project layout

```
OpenA50.sln
OpenA50/
  Core/          HID transport, protocol table (A50Protocol.Specs), device commands, priority queue, connection
  Model/         UI state, settings, EQ slots + audition, preset library, app controller
  Diagnostics/   sampler, firmware log readers, rule engine (Rules/), SQLite store, Windows audio state, error codes
  UI/            WebView2 host, web bridge, tray, compact panel, notifications, autostart
  web/           the UI (index.html, flyout.html, js/, css/)
  L.cs           Chinese/English strings for the C# side
  docs/          protocol notes (docs/protocol.md)
  tools/         dev server; EQ fitting script
OpenA50.Tests/   xUnit tests: protocol bytes, a simulated base station, controller flows, rule replays
```

## Safety rules

OpenA50 **never sends** reboot/DFU/flash/pairing/production commands or the headset's `0xC5` (kills the UI thread) and `0xD3` (clears the fuel gauge). `0x61` (save to flash) is sent only when you click "Save to headset". Commands forwarded to the headset always carry the timeout byte (without it the base's HID thread hangs for ~72 minutes). All traffic to the base is serialized through one priority queue. Details: [docs/protocol.md](docs/protocol.md).

## Credits

- Protocol basics from [eh-fifty](https://github.com/tdryer/eh-fifty) by Tom Dryer (MIT).
- Reply handling cross-checked with [HeadsetControl](https://github.com/Sapd/HeadsetControl).
- `tools/eqfit` fits A50 EQ settings to a target curve (e.g. diffuse field) using public measurements from [AutoEq](https://github.com/jaakkopasanen/AutoEq); the measurement data is not included.

## License

[MIT](LICENSE)
