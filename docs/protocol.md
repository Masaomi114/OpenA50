# A50 Gen4 HID protocol (firmware reverse-engineering notes)

> Static analysis was done on the firmware files shipped with the official Astro Command Center package
> (base v35155 / headset v34843). The device used for on-device checks runs newer firmware
> (base 40372.43 / headset 39964.43). Command numbers are largely the same, but behaviour should still be confirmed on a real device.
>
> **Unofficial.** Nothing here comes from Logitech or ASTRO Gaming. Sending unknown commands can hang or brick a device — see the risk levels below.

## 1. Transport

| Item | Value |
|---|---|
| USB | VID `0x9886` PID `0x002C`, interface MI_06 |
| HID | Usage page `0xFF32`, report ID `2`, 64-byte reports |
| Request | `[02, cmd, len, payload…]`; the low 6 bits of `len` are the length, the top 2 bits are flags |
| Reply | `[02, status, len, data…]`; status `02` = data, `00` = accepted without data, `01` = error (`data[4..]` is a NUL-terminated `HID_ERROR_*` name, explained in `Diagnostics/ErrorCodes.cs`) |

The length field of replies is not always accurate (also observed by HeadsetControl). OpenA50 recognises a reply by its status and, where the command echoes it, by the command byte (and preset/slider index) instead of trusting `len`. See `A50Protocol.Specs`.

### Dispatch inside the base (`src/hid.c`, thread `0x8015980`)
1. `0x80157B0`: generic commands `0x00–0x0A`
2. `0x800F120` (`hid_proj.c`): `0x48–0x5C`; **commands with `cmd & 0x80` are forwarded to the headset as-is**
3. `0x8010BC0`: `0x60–0x7D`
4. anything else → `HID_ERROR_UNHANDLED_PACKET`

The Xbox (GIP) path `0x801D3F2` calls the same `0x800F120`, so both paths accept the same commands.

### Forwarding to the headset
Request: `[02, cmd(≥0x80), len, timeout, payload for the headset…]`
- `len` includes the timeout byte;
- `timeout` is in units of 100 ms, e.g. `0x0A` = 1 s.

> ⚠️ **Base firmware bug (hit on a real device)**: with `len = 0` the base answers `HID_ERROR_INVALID_MSG_SIZE` but then **keeps going**, computing the timeout from 0: `(0×100000−1)/1000+1` underflows to ~4.3 million ticks (~72 minutes) and the length becomes −1. The HID thread hangs and no further command gets through (audio keeps working) until the base is unplugged.
> **Commands forwarded to the headset must always carry the timeout byte.**

Base function `0x80105C0`: when the headset is docked the command goes over 1-Wire (the dock contacts), otherwise over the 2.4 GHz link.
**`0xF0–0xFF` are 1-Wire only**: over the air they return `SLAVE_1WIRE_REQUIRED`. This range is the headset's flashing, DFU and production commands.

## 2. Risk levels

| Mark | Meaning |
|---|---|
| 🟢 read-only | Changes nothing; safe to probe |
| 🟡 reversible write | Changes runtime state; reverts at power-off or can be written back |
| 🟠 intrusive | Disturbs normal operation (kills threads, injects UI events, raw I²C) |
| 🔴 forbidden | Flashing, DFU, reboot, saving, clearing the fuel gauge. OpenA50 **never sends these** |

## 3. Base station commands

### Generic 0x00–0x0A
| cmd | Function | Level |
|---|---|---|
| 00 | ping | 🟢 |
| 01 | set flag, SYSRESETREQ — base reboots | 🔴 |
| 02 | set flag, reboot into bootloader/DFU | 🔴 |
| 03 | device info (0x25 bytes) | 🟢 |
| 04 | partial device info | 🟢 |
| 05 | read log mask (`0x20002750`) | 🟢 |
| 06 / 07 | set / clear log mask bits | 🟡 |
| 08 | raw I²C transfer | 🟠 |
| 09 | read a u32 in RAM (`0x20010EFC`, meaning unknown) | 🟢 |
| 0A | **Read memory**: `[02, 0A, len, count, addr (u32 LE, bytes 4–7)]`, count ≤ 48. ⚠ A second process bulk-reading RAM with 0A (48 bytes at a time from 0x20000000 while another client was also polling) hung the base's HID thread **and cut USB audio** after ~10 s; only replugging recovered it. Don't scan RAM in bulk and never let two clients send 0A at the same time. | 🟢 RAM `0x20000000–0x2001FFFF` and flash only |

### Engineering commands 0x48–0x5C (`hid_proj.c`)
| cmd | Function | Level |
|---|---|---|
| 48 | SPI + Avnera + flash (firmware update path) | 🔴 |
| 49 | write Avnera flash | 🔴 |
| 4A | finish Avnera flash write and reset | 🔴 |
| 4C | uses GPIO/timers (PWM/LED-like) | 🟠 |
| 4E | no-op, plain ACK | 🟢 |
| 52 | posts byte 3 to the base mailbox `0x200120B8` (a message to some thread) | 🟠 |
| 53 | read GPIO input pins | 🟢 |
| 54 | headset status via 1-Wire (bit 0 docked, bit 1 linked) | 🟢 |
| 55 | Avnera firmware version (base firmware minor) | 🟢 |
| 58 / 59 | set / get a pairing-related value | 58 🔴 (may affect pairing), 59 🟢 |
| 5A | SPI + AT25DF041B flash | 🔴 |
| 5B | Avnera NonExtCmd pass-through | 🟠 |
| 5C | Avnera read | 🟢 |

### Audio/settings 0x60–0x7D (matches eh-fifty; OpenA50 uses part of these)
| cmd | Function | Level |
|---|---|---|
| 60 | reload codec / write WM8998 registers | 🟠 |
| 61 | **save to flash** | 🔴 (only sent when the user clicks "Save to headset") |
| 62–70, 72, 73, 76, 77, 7A, 7C | EQ, noise gate, mic, sidetone, balance, alert volume, battery — known reads/writes | 🟡 / 🟢 |
| 6F | **Set a band's frequency and bandwidth** (eh-fifty `SET_EQ_PRESET_FREQ_AND_BW`): `[02, 6F, 06, preset 1–3, band 1–5, bandwidth u16 LE, frequency u16 LE]`. Reply `[6F, preset, band, 0]` or status 00 without data (HeadsetControl, `logitech_astro_a50_gen4.hpp`); either counts as success. Frequency 80–15000 Hz — out of range returns `HID_ERROR_FC_NOT_VALID` (FC = center frequency). Bandwidth = (bandwidth / center) × 4096 = 4096 / Q; 409–12288 for bands 2–4 (the firmware does not actually check it; that's eh-fifty's conservative range); bands 1 and 5 are shelves and must be 0. Confirmed on a device: frequencies read back with 0x70 right after writing match. Read with 0x70: `[70, preset, band, bw, saved bw, freq, saved freq]` (u16 LE each). | 🟡 |
| 66 | read runtime state (struct at `0x20010B64/68`) | 🟢 |
| 71 | select mic EQ | 🟡 |
| 74 | writes byte 3 into the state struct +0x1A7 and echoes it | 🟡 |
| 75 | writes `0x20010D10` with a range check (pairs with 79) | 🟡 |
| 78 / 79 / 7B | byte 3 = 0 reads a state byte (`0x20010D0F` / `0x20010D10` / `0x20010BB1`), non-zero writes it | read 🟢 / write 🟡 |
| 7D | returns a constant table from flash | 🟢 |

## 4. Headset commands (forwarded by the base, `cmd & 0x80`)

Headset: Cortex-M0, ChibiOS; the firmware contains `src/mimasrx/th_ui.c`, `src/board/bq27421.c` (fuel gauge), `lis2dh.c` (accelerometer) and a TCA9555 I/O expander (the power switch and buttons sit on it).

### Generic 0x80–0x8A (`0x8007E30`, jump table)
| cmd | Function | Level |
|---|---|---|
| 80 | ping (device answers `2F00`) | 🟢 |
| 81 / 82 | reboot / DFU (like base 01/02) | 🔴 |
| 83 | device info (on the device: the reply is too long and the wireless forward times out) | 🟢 |
| 84 | name: "Mimasrx" | 🟢 |
| 85 | log mask (`0F000000`) | 🟢 |
| 86 / 87 | set / clear log mask bits | 🟡 |
| 88 | raw I²C | 🟠 |
| 89 | unknown u32 (= 4, same as base 09) | 🟢 |
| 8A | **Read headset memory**: `[02, 8A, 06, timeout, count, addr u32]`, count ≤ 15; RAM `0x20000000–0x20001FFF` | 🟢 |

> The headset's generic commands are the base's `0x00–0x0A` plus `0x80`.
> ⚠️ Wireless replies carry **at most 15 useful bytes**; the rest is garbage (`55 FE 12 19 00`). Beyond ~20 bytes the base logs "Avnera response length counter exceeded" and **the headset link drops briefly**.

### Engineering commands (`0x80069A0` comparison tree)
| cmd | Function | Level |
|---|---|---|
| C0 / C8 | set alert / sidetone volume and message the UI thread | 🟡 |
| C3 | read accelerometer XYZ | 🟢 |
| C4 | toggle accelerometer messages | 🟡 |
| **C5** | **reads both TCA9555 ports (16 bits) + GPIOB bit 1 = raw levels of the power switch and buttons**, but **terminates the headset's UI thread first** (`chThdTerminate`, thread function `0x8005C50`, log "UI thread terminating.") — the switch, buttons and battery stop working until the battery runs out | 🔴 |
| C9 | puts a message in the UI thread's mailbox (`0x2000145C`), like a fake button/UI event | 🟠 |
| CA | select noise gate mode | 🟡 |
| D3 | **clears the bq27421 fuel gauge flash** ("bq27421: flash cleared") — loses the battery learning data | 🔴 |
| D6 / DA | firmware version | 🟢 |
| D7 | Avnera extended command pass-through (write) | 🟠 |
| D8 | Avnera query pass-through (read) | 🟢 (read-only queries) |
| D9 / F8 | debug ("Remove this section once PCBA3 arrives") | 🟠 |
| F9–FC | 1-Wire only: flashing / DFU / production | 🔴 |

## 5. Findings about three common symptoms

### Switched off, but it stayed on
- The power switch does not cut power directly; it is wired to the **TCA9555 I/O expander**.
- The headset's **UI thread** (`th_ui.c`) gets the expander interrupt, reads the pins over I²C and then decides to power off. The same thread also handles fuel gauge init, the Avnera link state and the accelerometer.
- The firmware has these failure logs: "Failed reading I/O expander!", "TCA9555 Init failed, retrying...", "in(exp)(ignored)", "in(ignored)". So **when reading the expander fails, or the event arrives in a state that ignores input, that flip of the switch is lost**. Likely causes:
  - the I²C bus is busy with another device (gauge, accelerometer) and times out;
  - the UI thread is in a state that ignores input (pairing, resync).
- C5 could read the switch level directly but kills the UI thread first, so OpenA50 never uses it. Instead it reads the headset's debug log continuously (see §6) and has an "I just switched off" button that records the state and logs.

### Dropouts / sudden silence
- The headset's Avnera link has 5 states: Link active / Pairing / Searching / Resyncing / invalid.
- Losing the USB sound device or the Windows default device is recorded from the Windows side.
- **Only one of Game/Voice plays, or Voice silences everything**: seen when the base sat behind a USB 2.0 hub shared with other full-speed devices (wireless receivers). The base needs isochronous bandwidth for Game out, Voice out and the mic at the same time; plug it into a port directly on the PC's controller.

### Shuts down by itself / inaccurate battery
- Battery comes from a TI **BQ27421** fuel gauge that calibrates by learning full charge/discharge cycles.
- At init the firmware logs "bq27421: backup valid, loading" or "Gauge couldn't be unsealed on init": the headset backs up and restores the gauge parameters; when restoring fails the reading can jump.
- D3 would clear it — **never send it**.
- A full calibration helps: charge fully → use until it shuts off → charge fully.

## 6. On-device results (base 40372.43)

| cmd | Reply | Meaning |
|---|---|---|
| 00 | status 0, no data | ping |
| 03 | 38 bytes | +4 VID/PID `9886/002C`; +8 build time 2022-04-20 09:04:39 (year u16, month, day, h, m, s); +20 firmware number 40372; the rest are flash pointers |
| 04 | empty | — |
| 05 | `0F000001` | log mask |
| 09 | `04000000` | unknown u32 = 4 |
| 4E | status 0 | no-op |
| 53 | `0C00` | GPIO input levels |
| 55 | `2B` | firmware minor 43 |
| 66 | `6600` | — |
| 78 | `0F` | — |
| 79 | 9 × `46` | nine bytes of 70 |
| 7B | `02` | — |
| 7D | `B49D0000` | 40372 again |

### Headset commands (≤ 15 bytes)
| cmd | Reply | Meaning |
|---|---|---|
| D6 / DA | `2B` / `1C9C0000` | headset firmware 39964.43 |
| C3 | `68FF40FF040015` | accelerometer XYZ |

### Headset RAM (8A, 8 KB)
- `0x200011A0`, `0x20001238`: **battery percent** (went 92 → 91 between reads, matching 0x7C).
- `0x200015A8`: debug output queue (ChibiOS output queue, 36 bytes): `+0x08` free bytes, `+0x0C` buffer start `0x200015DC`, `+0x10` end `0x2000165C` (128 bytes), `+0x14` write pointer, `+0x18` read pointer. Contains lines like "UI: accel_irq", "ERROR: Avnera get status failed".
- Reading all 8 KB takes 550 wireless round trips (~2 minutes) and occupies the link — not for continuous polling.

### Base RAM (0A, 128 KB, over USB)
**Most useful finding: the base's debug log ring buffer.**
- Queue struct at `0x20012928`: `+0x0C` free bytes (`0x200` = empty), `+0x10` buffer start `0x20012B50`, `+0x14` end `0x20012D50` (512 bytes), `+0x18` write pointer, `+0x1C` read pointer. OpenA50 finds the start/end pair by value and takes the field right after as the write pointer.
- Reading once around the ring from the write pointer gives the last 512 bytes of log in time order. Examples:
  ```
  UI: slave connected / UI: slave disconnected      ← headset connected / disconnected
  UI: batt: charge(0) level(92)                      ← battery change (charge = charging)
  UI: dolby(0) / UI: eq(3) / UI: mix(128)            ← state synced after the headset connects
  ERROR: Avnera response length counter exceeded     ← wireless reply too long
  ERROR: Sequence mismatch! message(1) response(0)   ← wireless sequence mismatch (loss / retransmit)
  ```
- Observed signatures:
  - Switching off by hand: `Avnera Searching...` → ~2 s later `ERROR: Avnera message timeout waiting for response!` → `UI: slave disconnected`. Switching on: `Avnera Link active` → another `message timeout` → `UI: slave connected` → dolby / eq / mix / batt synced (2–3 times). So `message timeout` alone is not a problem.
  - Replugging the base: cold boot, the log starts with `state(... -> MAIN_STATE_WAIT_INIT)`, `Starting Avnera...`, `Avnera FW Version: v43`; earlier log is lost.
  - Docking a headset that is on makes the base pair over the contacts; occasionally this loops (`Pairing failed. Trying again.`, `1-wire timeout waiting for response!`, `Response length mismatch!`) and the base restarts repeatedly until the headset is lifted.
- **Headset log** (reading the `0x200015A8` queue continuously):
  - Log mask `0x0F` already covers everything about the switch: category 2 = errors ("Failed reading I/O expander!", "UI: io(?)[%04x]"), category 8 = UI events ("in(ignored)", "poweroff", "poweron", "accel_irq", "batt_level"). The only problem is that 128 bytes are overwritten quickly by accel_irq, hence continuous reading.
  - Switch: off → `UI: power_switch(off)`, on → `UI: power_switch(auto)` (also logged when docked; the headset stays powered).
  - Switching off when not docked powers it down almost immediately, before `power_switch(off)` can be read; after power-on the backlog shows `Avnera init success...` → `main(POWERUP -> ON)` → `UI: poweron`.
  - So when it "didn't turn off": `power_switch(off)` in the log = the firmware got the signal but did not shut down; no switch entry at all = the signal never reached the firmware (switch contact / expander).
  - **Auto sleep**: the switch's "on" position is called auto in the firmware. After ~15–20 s without motion (after the last accel_irq) the headset sleeps and disconnects; the base log looks like a manual switch-off. Picking it up (`accel_wakeup`) wakes it, usually as a full power-up.
  - While charging, about every 2.5 minutes: `UI_EXP_IRQ_GAUGE` (gauge interrupt) → base and headset each log a new battery level.
- Reading the write pointer every 2 s (one 0A) and the new bytes when it moves costs very little.
- Addresses apply to base firmware 40372.43 / headset 39964.43 only. OpenA50 validates the queue structure first and disables log reading if it doesn't match.

### Signal strength (not found)
- Neither firmware has RSSI / link-quality strings or variables; link quality stays inside the Avnera radio chip.
- Base `0x5C` sends a fixed query to the Avnera chip (header `19 07 00`, params `02 06`) and always returns `33 03 1C 0A` — looks like a chip ID/version, not a signal value.
- Comparing full base RAM dumps near vs. far showed only stack and audio buffer noise.
- Conclusion: there is no safe way to read signal strength. OpenA50 uses indirect signs instead: wireless errors in the base log and dropout events.
