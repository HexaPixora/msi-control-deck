# MSI Control Deck — full plan

Status: the original design plan, written before the code (2026-12-11). Some details changed while building; the [README](../README.md) describes the app as it is.

A single Windows app for the MSI Cyborg 15 A13VE that replaces MSI Center for
performance and fan control, and adds a one-click manager for background apps,
services and memory. It lives in the system tray and opens as a panel above the
taskbar.

## 1. What it does

| Area | Feature |
|---|---|
| Tray panel | Opens from the tray icon or a hotkey; compact panel above the taskbar, plus a full window |
| Apps | Live list of running apps with icon, title, publisher, RAM, CPU, process count |
| Apps | One click stops an app together with its child processes and its own services |
| Services | Live list of running Windows services with owner app, RAM, start type; stop, restart, disable |
| Memory | RAM overview and a "Free RAM" action equivalent to RAMMap's empty commands |
| Profiles | Work, Gaming, Default: one switch applies power plan, performance mode, fan mode, app rules |
| Fans | Automatic fan control driven by temperature, Cooler Boost toggle, manual override |
| Monitoring | CPU/GPU temperature, fan RPM, CPU/GPU/RAM usage, current performance and fan mode |
| Safety | Protected list, firmware allowlist, read-back verification, emergency "Restore default" |
| Log | Every action recorded as applied, unsupported, or failed |

Operating rules carried over from the first plan: manual switching only, no
game detection, nothing unknown is killed automatically, every change is
reversible, hardware safety beats performance.

## 2. Facts established on this laptop

- Board MS-15K1, BIOS E15K1IMS.114, i7-13700H, RTX 4050, Windows 11 Pro.
- Firmware exposes MSI's own control class `MSI_ACPI` (namespace `root\WMI`).
  MSI Center uses it. No third-party kernel driver is needed.
- Calls need Administrator rights (confirmed: "Access denied" without them).
- Read-only snapshot taken 2026-12-11 09:54 through `audit/Read-MsiFirmware.ps1`:

| Read | Result | Meaning |
|---|---|---|
| `Get_Data 0xD2` | `C4` | Performance mode = highest (Extreme Performance) |
| `Get_Data 0xD4` and `Get_AP 1` | `0D` | Fan mode = Auto; both reads agree |
| `Get_Data 0x98` and `Get_Thermal 3` | `06` | Cooler Boost off (bit 7 clear); both reads agree |
| `Get_Data 0xEB` | `00` | Super Battery off |
| `Get_Temperature 0` | `5F 53` | CPU 95 °C, GPU 83 °C |
| `Get_Fan 0` | `00 67` | about 4,660 RPM; only one fan reading returned |

- These match the documented register map for this board (Linux `msi-ec`,
  config `CONF_G2_1`), so the documented values apply to this unit.
- Versions read 2026-12-11 10:02: interface version 2.8, controller firmware
  `15K1IMS1.113` (built 2024-08-19). Both are exactly what the documentation
  lists for this board. The write gate will require `15K1IMS1.113`.
- Second snapshot eight minutes after the first: CPU 94 °C, GPU 82 °C, fan
  about 4,700 RPM, modes unchanged. The high temperature is sustained.
- Mode snapshots taken 2026-12-11 10:34-10:37 by switching MSI Center by hand:

| MSI Center setting | `0xD2` | `0xEB` | `0x98` | Fan | CPU / GPU |
|---|---|---|---|---|---|
| Extreme Performance | `C4` | `00` | `06` | 4,660 RPM | 96 / 85 °C |
| Balanced | `C4` (unchanged) | `00` | `06` | 4,660 RPM | 95 / 85 °C |
| Silent | `C2` | `0F` | `06` | 2,710 RPM | 94 / 83 °C |
| Silent + Cooler Boost on | `C2` | `0F` | `86` | 7,160 RPM | 89 / 81 °C |

  Fan mode `0xD4` stayed `0D` (Auto) and charge limit `0xD7` stayed `E4` (100%) in all four.
- MSI Center's Balanced does not change the firmware performance mode on this
  unit; it stays at the highest value. Silent sets the low-power value and the
  Super Battery flag together. There is no Super Battery option in this MSI Center.
  (Since 0.10 Control Deck calls this mode Super Battery: MSI's code writes `C2`
  for Super Battery only, and the controller sets `0xEB` by itself to match.)
- Frozen allowlist, observed on this unit: `0xD2` = `C4` or `C2`; `0xEB` = `00`
  or `0F`; `0x98` bit 7. Documented but not observed here: `0xD2` = `C1`
  (the middle mode) and `0xD4` = `1D` (Silent fan). These two need a supervised
  first test before they go on the allowlist.
- Observation: 95 °C CPU with the fan at about 4,660 RPM in Auto. Worth
  checking what load was running; it is the case automatic fan control must handle.

## 3. Architecture

This is the first plan. Since 1.2.0 the window is drawn by WPF, without React and
WebView2; see [NATIVE-WINDOW.md](NATIVE-WINDOW.md).

```
React + shadcn/ui panel  (WebView2)          unprivileged
        |  local named pipe, JSON, fixed command list
.NET 10 tray host (WPF shell, tray icon, hotkeys, window)   unprivileged
        |  local named pipe, caller signature checked
.NET 10 Windows service "ControlDeck.Agent"   LocalSystem
        |- Firmware   MSI_ACPI calls, allowlist, read-back
        |- Processes  app grouping, stop, priorities
        |- Services   query, stop, start type
        |- Memory     working set and standby list trimming
        |- Power      power plans
        |- Sensors    temperatures, RPM, usage
```

Why this shape:

- shadcn/ui is a React component set, so the UI is a web UI. WebView2 is already
  part of Windows 11 and keeps the backend in C#, where the Windows calls are easy.
- Firmware, service control and memory trimming all need Administrator rights.
  A small service holds those rights so the UI never runs elevated and there is
  no prompt on every click.
- The service accepts a short fixed list of commands, never raw addresses or
  free-form input. A bug in the UI cannot send an arbitrary firmware write.

Stack: C# / .NET 10, WPF shell + WebView2, React + TypeScript + Tailwind +
shadcn/ui, Serilog, xUnit, JSON config, installer with WiX or Inno Setup.

## 4. Feature detail

### 4.1 Tray panel and window

- Tray icon shows the active profile; tooltip shows CPU/GPU temperature.
- Left click: panel anchored above the taskbar (about 420 x 640) with profile
  switches, temperatures, RAM bar, top apps by memory, Free RAM button.
- "Open full view": resizable window with tabs Apps, Services, Memory, Fans,
  Profiles, Activity, Settings.
- Global hotkeys for the three profiles and for the panel.
- Dark theme by default, light theme available, both from shadcn tokens.

### 4.2 Apps

- Processes are grouped into apps by executable path, package identity and
  parent/child tree, so Chrome shows as one row, not forty.
- Each row: icon extracted from the executable or package, window title or
  product name, publisher, RAM, CPU, process count, number of services it owns.
- Expand a row to see its processes and services.
- Stop button, in this order:
  1. Ask windows to close (same as clicking X), wait a few seconds.
  2. Stop the services whose executable belongs to that app.
  3. End the remaining process tree.
  If the app shows a save prompt, it is left alone and reported as "waiting on you".
- Filters: user apps, background apps, startup apps. Search box.
- "Stop all background" stops everything in a user-defined list, never an
  automatic guess.
- Optional per-app setting: also prevent it from restarting (service start type
  set to Manual, startup entry disabled), with one-click undo.

### 4.3 Services

- Table of running services: display name, owning app and icon, status, start
  type, RAM of the host process, description.
- Actions: stop, start, restart, set Manual/Disabled, restore original.
- Shared-host services (`svchost`) are shown individually; stopping one never
  kills the shared host.
- Dependents are listed before a stop so nothing is taken down by surprise.
- Original start type of every changed service is stored for undo.

### 4.4 Memory

- Overview: in use, standby cache, modified, free, commit, top consumers.
- "Free RAM" runs the same operations RAMMap offers, each selectable:
  empty working sets, empty standby list, empty modified page list,
  empty priority-0 standby list.
- Shows before and after numbers.
- Honest limits: this clears caches and pushes idle memory out; it does not
  make programs use less. Windows refills the cache, and apps may briefly feel
  slower as they reload pages. Useful before launching a game or a model, not
  as a timer running every minute.

### 4.5 Performance and fans

Lower-risk controls, in version 1:

| Control | Firmware value |
|---|---|
| Performance mode | register `0xD2`: three documented values (`C1`, `C2`, `C4`) |
| Fan mode | register `0xD4`: Auto `0D`, Silent `1D` |
| Fan curve (0.10) | `Set_Fan` 1: six speeds, factory to 100%, then `0xD4` bit 7 (`8D`). Automatic: factory speeds, then `0D` |
| Cooler Boost | register `0x98`, bit 7 only, read-modify-write |
| Super Battery | register `0xEB`, documented mask |

Automatic fan control in version 1 is rule-based on top of the firmware's own
Auto mode, which keeps its built-in thermal protection:

- CPU or GPU above a threshold for N seconds: Cooler Boost on.
- Back below a lower threshold for M seconds: Cooler Boost off.
- Thresholds per profile (Gaming more aggressive, Work quieter), with hysteresis
  so the fan does not flap.

Custom fan curves are deliberately not in version 1. The only documented
incidents on MSI laptops (hard resets, fans staying off) came from curve
writes. They can be a later milestone, limited to curves that never go below
the factory duty at any temperature.

Never written: power limits, charge thresholds, any address outside the allowlist.

### 4.6 Profiles

| Profile | Power plan | Performance | Fan | Apps |
|---|---|---|---|---|
| Work | Balanced copy tuned for builds | Balanced | Auto, quiet thresholds | Keep dev tools, Docker, Laragon, Node, ComfyUI, LLM tools; close listed launchers |
| Gaming | High-performance copy | Highest | Auto, aggressive Cooler Boost thresholds | Close the user's list, keep launchers, anti-cheat, audio; game priority Above Normal |
| Default | Restore captured baseline | Restore | Restore | Restart nothing, restore service start types |

Switching is a transaction: validate, capture state, apply step by step, read
back, and roll back on failure. Applying the same profile twice changes nothing.

### 4.7 Safety

- Protected list that can never be stopped: Windows core processes, security
  software, drivers, audio, input, the shell, this app's own service.
- Never Realtime priority, never disable Defender or Windows Update.
- Firmware gate: writes are refused unless the controller version string
  matches the verified one; only allowlisted values; every write is read back;
  minimum 500 ms between firmware calls; one call at a time.
- Thermal guard in the service, independent of the UI: above a hard limit it
  forces fan Auto + Cooler Boost on and drops performance mode.
- On service stop, crash, sleep or shutdown: fan mode back to Auto, Cooler
  Boost off. The firmware also returns to Auto by itself on a cold boot.
- "Restore default" is always one click and also available from the tray menu.
- Physical fallback: the controller reset hole on the bottom of the laptop.

## 5. Removing MSI Center

Done on 2026-12-12. What was removed, what has to stay and what is open:
[REMOVING-MSI-CENTER.md](REMOVING-MSI-CENTER.md). The plan as written before:

Only after the app has run all three profiles reliably for at least a week.

What is lost with MSI Center and how it is covered:

| MSI Center function | After removal |
|---|---|
| User Scenario, fan mode, Cooler Boost | This app |
| Battery charge limit | Not in version 1; check current setting before removal |
| Fn-key overlays and hotkey actions | To be tested; some hotkeys are handled by firmware, some by MSI's service |
| Keyboard backlight | Firmware hotkey keeps working; to be confirmed |
| Driver and BIOS updates | Manual download from MSI's site |

Order: disable MSI's three services first and run for a few days (fully
reversible), then uninstall MSI Center, MSI Center SDK and NBFoundation Service.
Running both at once is not supported long term because the firmware call is
not safe for two programs at the same time.

## 6. Milestones

1. **Firmware map.** Fix the version reads; capture one snapshot per MSI Center
   mode; freeze the allowlist. Reads only.
2. **Agent service.** Named-pipe protocol, sensors, read-only firmware state, logging.
3. **UI shell.** Tray icon, panel, full window, shadcn theme, live monitoring.
4. **Apps and services.** Grouping, icons, stop flow, service table, undo store.
5. **Memory.** Overview and Free RAM actions.
6. **First firmware writes.** Performance mode, then fan mode, then Cooler
   Boost, one at a time, each with read-back, while watching temperatures.
7. **Profiles.** Transaction engine, baseline capture, rollback, hotkeys.
8. **Automatic fan rules and thermal guard.**
9. **Installer, startup, recovery tests, then MSI Center removal.**

## 7. Open questions

- Does this unit report a second fan? Only one reading came back.
- Which three performance values does MSI Center map to its scenario names here?
- Which Fn-key functions depend on MSI's service?
- Which apps go on the Gaming close list and the Work keep list?
