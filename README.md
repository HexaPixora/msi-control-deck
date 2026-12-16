# Control Deck for MSI

A small Windows tray app that replaces MSI Center on the **MSI Cyborg 15 A13VE**. It sets the performance mode, cooling, CPU speed, battery charge limit and graphics mode, handles the Fn keys, and shows what is using your memory and lets you stop it. It opens as a normal desktop window, and closing the window leaves it in the notification area.

[![Release](https://github.com/HexaPixora/msi-control-deck/actions/workflows/release.yml/badge.svg?branch=main)](https://github.com/HexaPixora/msi-control-deck/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

> **Not affiliated with MSI.** Control Deck for MSI is an independent project. It is not made, endorsed or supported by Micro-Star International. "MSI" and "Cyborg" are trademarks of their owner and are used here only to say which laptop this works with.

## Features

**On every page**

- **Profiles:** one click sets performance mode, cooling and CPU speed together. Three are built in (Performance, Balanced, Quiet), and you can add up to six of your own.

**Home**

- **Readings:** CPU and GPU temperature, fan speed and CPU speed, read from the laptop's firmware and Windows, over a graph of the last ten minutes.
- **Everyday controls:** mode, cooling, CPU speed and charge limit, ready to change, with the power source and graphics mode in use.
- **Memory:** RAM in use, and a Free RAM button that trims process memory and clears the standby list. Nothing is closed.
- **Battery and storage:** charge, power and wear, and the free space and health of your drives.

**Performance**

- **Performance mode:** Extreme, Balanced or Super Battery, the same firmware modes MSI Center uses. Each can also set the matching Windows power mode.
- **Cooling:** Normal, Max (Cooler Boost on), or Auto, which turns Cooler Boost on above a temperature you choose and off again once the last minute averages below a lower one.
- **Fan curve:** your own fan speeds for the laptop's six temperature steps. No step goes below its factory speed or above 100%. Drag the steps on the chart. Off until you click Apply, and Back to automatic restores the factory speeds.
- **CPU speed:** Turbo, a steady 4.2, 3.8 or 3.4 GHz, or Base (no turbo), with 80% and 60% of base under More. All go through the Windows power plan. A live line shows the current speed and whether heat or power is holding the CPU back.
- **History:** graphs of the last ten minutes of temperature, CPU speed, fan, GPU power and load.
- **Cooling health:** a short check of how well the laptop sheds heat.
- **CPU temperature alert:** a warning when the CPU stays above a limit you choose for a minute, with a button for full fan speed. Off until you turn it on.

**Battery and graphics**

- **Battery:** charge, wear, power in or out, and time left.
- **Battery charge limit:** 100%, 80% or 60%, the same three limits MSI offers. A lower limit helps the battery last if the laptop is mostly plugged in.
- **Battery history:** a graph of what the battery held when full, over the months, from Windows' own record.
- **Battery calibration:** guides you through one full charge, one drain to 8% and one full charge, so the percentage and the time left are more accurate. It tells you when to unplug and plug in, goes on after a restart, and puts your charge limit back.
- **Keyboard light:** off, low, medium or high, and if you like, off while the laptop runs on battery.
- **Power source:** pick a profile for plugged in and one for battery. It switches when you plug in or unplug, and is off until you turn it on.
- **Graphics mode:** MSHybrid or Integrated only. The switch takes effect after a shutdown, and the laptop turns itself back on.

**Games**

- **Your games:** pick a game by its .exe or from the running apps. The list shows its title and logo, read from the game's own file.
- **Game Mode:** when a game on your list starts, it applies a gaming profile and can shut down WSL, close apps and free memory. When the game ends, your earlier settings come back.
- **On top of a game:** FPS, CPU and graphics temperature and fan speed in a corner of the screen, only over the games on your list and only while the game is in front. Off at first. You choose the figures, the corner and a keyboard shortcut. Frames are counted from Windows' own event log, so nothing is loaded into the game; while the overlay is off, nothing runs. It needs a borderless or windowed full-screen mode to be visible.
- **Lag detective:** records the games on your list on its own, or anything you start it for, and names the likely causes of stutter, such as heat, power limits or full memory.
- **Game history:** keeps FPS, temperatures, fan speed and settings of each time you played a listed game, with graphs, and puts two sessions side by side. It stays on the laptop.

**Apps**

- Running apps grouped by program, with memory use, process count and the services each one owns.
- Stop an app: its windows are asked to close first, the same as clicking X. It is only forced if you choose to.
- Running services, with the same stop action.
- Windows, security and driver components are marked protected and can never be stopped.

**Tray icon and taskbar**

- Point at the tray icon to see the temperatures and the fan speed.
- Right-click it for a panel that changes profile, mode and cooling or frees RAM, without opening the window. A popup says what was set.
- Right-click Control Deck for MSI on the taskbar to set a profile or open a page.

**Settings**

- **UI Controls:** dark, light or as Windows is set, the colours behind the glass (they follow the performance mode, or stay one you choose), how strong they are, how clear the glass is, and whether things move.
- **Fn keys:** works without MSI's services. Fn+F5 mutes the microphone and Fn+F7 steps through the modes. Microphone, camera, mode, keyboard light, Fn lock, touchpad, Caps Lock and Num Lock each show a popup tile in the app's look, or your own pictures. While MSI's own key handler runs, Control Deck leaves those keys to it.
- **Shortcuts:** your own keys for each profile and for full fan speed. They need two of Ctrl, Alt and Shift, so they do not take keys other programs use, and none is set until you choose one.
- **Notifications:** a switch and an example for each kind: CPU running hot, after a game (how long it ran and whether it slowed down), a drive with a problem or little space left, a worn battery, and a new version. They come in the app's own look, or through Windows if you prefer. All but the heat warning wait until a full-screen game or film is over.
- **Your choices stay:** the mode, charge limit, cooling and fan curve you chose are put back after a restart, an update and sleep, also when MSI Center writes its own over them.
- **Screen:** Warm cuts blue light on the built-in screen. Default puts its own colours back.
- **This laptop:** each internal drive with Windows' own health verdict, then model, BIOS, controller firmware, CPU, memory, graphics, screens and Windows, with a button to copy them.
- Theme, your Windows accent colour, start with Windows, ask before stopping, what is shown, and refresh speed. Windows' contrast themes are followed.
- **Updates:** checks GitHub Releases by itself every hour, also from the tray, and when you open the window or click Check. A Windows notification tells you about a new version, and reminds you a day later if you have not installed it, never during a game. The taskbar button shows the progress of the download. You see what changed before and after the update, every earlier version, and what is planned. It downloads the new setup file, checks its SHA-256 against GitHub's record, and installs it after one Windows permission prompt.

## Supported hardware

| | |
|---|---|
| Laptop | MSI Cyborg 15 A13VE (board MS-15K1) |
| Embedded controller firmware | `15K1IMS1.113` |
| Windows | Windows 11, 64-bit |

**Writes are locked to that controller firmware version.** On any other firmware, Control Deck still shows temperatures and fan speed, but it refuses every change. Other MSI laptops use different register values, and a wrong value can misconfigure the hardware. Support for another model needs readings taken on that model first; see [Contributing](CONTRIBUTING.md).

## Install

1. Install the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0). The setup file checks for it and stops if it is missing.
2. Download `ControlDeckSetup-<version>.exe` from [Releases](https://github.com/HexaPixora/msi-control-deck/releases) and run it. Windows asks for Administrator rights once, to install the background service.
3. The window opens, and a tray icon stays in the notification area. Click the icon to open the window again; right-click it for quick changes or to quit.

Once installed, updates come through **Settings → Updates**.

**Uninstall:** Settings → Apps → Installed apps → Control Deck for MSI → Uninstall. This removes the service, the tray app and the start-with-Windows entry.

**Running MSI Center at the same time:** both apps write the same firmware settings, so whichever wrote last wins. Close MSI Center, or stop it from starting with Windows, if your choices keep changing back.

## How it stays safe

Control Deck changes hardware settings, so it is built to be cautious:

- **Only known values are written.** Every firmware write goes through one allowlist ([`FirmwareWritePolicy`](src/ControlDeck.Core/Firmware/FirmwareWritePolicy.cs)). Each value on it was either read on this laptop while MSI Center set it, or taken from MSI's own software for this machine. Anything else is refused before it is sent.
- **Every write is checked.** The current value is read first, one byte is written, and the value is read back. If it did not change, the app says so instead of showing the setting as applied.
- **No raw access from the window.** The window and the tray app run as you, without Administrator rights. A Windows service holds the rights, and it accepts only a fixed list of named commands, such as "cooler-boost on". No firmware address or value can be sent through it.
- **Only Control Deck may change things.** Anyone signed in may read status, but the service accepts changes only from the Control Deck tray app installed beside it, checked by its file path. The install folder is writable only by Administrators.
- **Not offered:** the Discrete-only graphics mode (the BIOS reports it unsupported), and firmware CPU power limits (MSI enables those only on other boards).

## Build from source

You need:

- Windows 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php), only to build the setup file

```powershell
git clone https://github.com/HexaPixora/msi-control-deck.git
cd msi-control-deck
dotnet test -c Release
```

Common tasks:

- **Run for development:** `scripts\dev.ps1` builds the solution, then starts the service and the tray app. Run it from an Administrator PowerShell to read the firmware; without that, apps, services and memory still work.
- **Work on the window alone:** start `ControlDeck.App.exe --sample`. It shows made-up data and changes nothing. `--look` shows your laptop's own readings beside an installed copy.
- **How the window is built:** see [docs/NATIVE-WINDOW.md](docs/NATIVE-WINDOW.md).
- **Build the setup file:** `scripts\build-setup.ps1` writes `dist\ControlDeckSetup-<version>.exe`.

## How it works

```
Tray app and its window (.NET 10, WPF)                   runs as you
        │  local named pipe, JSON, one request per line
Agent service (.NET 10)                                  LocalSystem
        ├─ Firmware: MSI_ACPI WMI class, allowlist, read-back
        ├─ Windows: power mode, processor state, apps, services, memory
        └─ Graphics: BIOS setting for the GPU switch
```

The firmware is reached through `MSI_ACPI`, the WMI class in `root\WMI` that MSI's own software uses. No extra kernel driver is installed.

| Folder | What is in it |
|---|---|
| `src/ControlDeck.Core` | Firmware map, write policy, reader and writer, automatic Cooler Boost rule, pipe protocol, models. No Windows calls, fully unit-tested. |
| `src/ControlDeck.Windows` | Windows calls: WMI transport, power settings, CPU counters, processes, services, memory. |
| `src/ControlDeck.Agent` | The background service and its named pipe server. |
| `src/ControlDeck.App` | The tray app with its window and the updates. |
| `src/ControlDeck.Probe` | Command-line tool to query the service while developing. |
| `installer` | Inno Setup script. |
| `audit` | Read-only scripts and the firmware readings the allowlist is based on. |
| `docs` | [Branching and releases](docs/BRANCHING.md), and the [original design plan](docs/PLAN.md). |

## Contributing

Bug reports and pull requests are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) first, especially the rules for anything that writes to firmware. To report a security problem, follow [SECURITY.md](SECURITY.md) rather than opening a public issue.

## Disclaimer

Control Deck changes firmware and Windows settings. It is tested on one laptop model, and it comes with no warranty, as the [MIT License](LICENSE) says. Use it at your own risk.

## Author

Built by **Umair Breet**, Software Engineer.

## License

[MIT](LICENSE) © 2026 HexaPixora
