<div align="center">

<a href="README.md"><img src="https://img.shields.io/badge/English-0A84FF?style=for-the-badge" alt="English"></a>
<a href="README.zh-TW.md"><img src="https://img.shields.io/badge/%E6%AD%A3%E9%AB%94%E4%B8%AD%E6%96%87-3A3A3C?style=for-the-badge" alt="正體中文"></a>

<img src="docs/icon.png" width="96" alt="EdgeBar icon">

# EdgeBar

A portable Dynamic Island for Windows 11 built with C# and WPF — bringing AI coding quotas, agent sessions, an App Dock, notifications, music, system readings, device batteries, weather, and a planner to the top of your screen.<br>
Forked from [BrimDeck](https://github.com/MoFeng2223/BrimDeck).

![Platform](https://img.shields.io/badge/Windows%2011-x64-9CB9FF?style=flat-square)
![Runtime](https://img.shields.io/badge/.NET-10-98DBB0?style=flat-square)
[![License](https://img.shields.io/badge/License-Apache%202.0-E5A385?style=flat-square)](LICENSE)
![Languages](https://img.shields.io/badge/UI-%E6%AD%A3%E9%AB%94%E4%B8%AD%E6%96%87%20%7C%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87%20%7C%20English-B9A8FF?style=flat-square)

<p><a href="#features">Features</a> · <a href="#setup--quick-start">Setup</a> · <a href="#build-from-source">Build</a> · <a href="#traceless-removal">Removal</a> · <a href="#privacy">Privacy</a> · <a href="#faq">FAQ</a> · <a href="#license--credits">License</a> · <a href="README.zh-TW.md">正體中文</a></p>

</div>

## Features

- **Collapsed bar**: Notch (default), Capsule, and Indicator styles with quota rings, album cover, equalizer, synced lyrics, clock, alerts, and compact readings. Drag to resize or dock to any screen edge or taskbar, with per-display and per-app rules.
- **Portable & traceless**: Runs from a standalone folder with no installer, and includes one-click system trace and data cleanup.
- **Localization**: Defaults to Traditional Chinese (Taiwan), with full Simplified Chinese and English catalogs.

| Module | Highlights | Docs |
| --- | --- | --- |
| **AI usage** | Up to 7 columns for Claude, Codex, Cursor, Antigravity, and more — quota bars, reset countdowns, today/7-day tokens, and model cost breakdowns. | [Supported tools](docs/en-US/ai-tools.md) |
| **App Dock** | Pin apps, files, or folders; Grid, List, and Big Icon views with hover wave magnification; curved fan quick-launch menu anchored to the top-right header icon. | [App Dock & fan menu](docs/en-US/dock.md) |
| **Music** | Synced lyrics, playback controls, multi-player switching, equalizer spectrum, blurred cover/glow backdrop, and mouse/trackpad gestures. | [Supported players](docs/en-US/music-players.md) |
| **System monitor** | Real-time CPU/per-core load, GPU, memory, network speed, merged upload/download totals, disk I/O and space, power, battery, temperatures, FPS, and savable presets. | [Monitor](docs/en-US/system-monitor.md) · [Sensors](docs/en-US/enhanced-sensors.md) |
| **Device batteries** | Wireless mice, keyboards, headsets, controllers, and AirPods with warning/critical thresholds and optional time estimates. | [Supported devices](docs/en-US/devices.md) |
| **Notices & agents** | Windows notifications with one-click verification code copy, plus AI coding agent session status with on-island approvals and replies. | [Notices](docs/en-US/notices.md) · [Agents](docs/en-US/agents.md) |
| **Planner** | Month calendar with timed/repeating events, reminders, to-dos, and daily notes. | [Planner](docs/en-US/planner.md) |
| **Weather** | Current conditions, 5-minute rain outlook, hourly/daily forecasts, dot-matrix sky style, warnings, and optional Taiwan CWA / QWeather API keys with Open-Meteo backfill. | [Weather](docs/en-US/weather.md) |
| **Themes** | Dark, Light, Liquid Glass (frosted backdrop with curved edge refraction and dual specular caustics), One Dark Pro, GitHub, Dracula, Night Owl, Cyberpunk, and custom theme editing. | [Theme guide](docs/en-US/themes.md) |

## Setup & quick start

Requires **Windows 11 (x64)** (limited support on Windows 10 2004+) and the **.NET 10 Desktop Runtime (x64)**.

1. Download `EdgeBar-<version>-Portable-x64.zip` from [Releases](https://github.com/huenlil/EdgeBar/releases) (or [build from source](#build-from-source)).
2. Extract and run `EdgeBar.exe` (package includes `EdgeBar.exe`, `EdgeBar.Sensors.exe`, `edgebar-cli.exe`, `EdgeBar.portable`, `LICENSE`, and `ThirdPartyNotices.txt`).
3. If SmartScreen prompts, choose **More info → Run anyway**.
4. Hover (or click, if configured) the collapsed bar to expand; use the top-left switcher to change pages, the top-right Dock icon for the fan menu, and the gear icon / right-click / tray icon for Settings.

Settings and data live in `%LOCALAPPDATA%\EdgeBar` (movable under **Settings › About › Data storage**). In-app updates verify `update.json` (size and SHA-256) and only replace files listed in `EdgeBar.portable`.

## Build from source

Requires the **.NET 10 SDK** on Windows x64:

```powershell
dotnet build EdgeBar.sln -c Release
./scripts/Build-Portable.ps1
```

See [Development tooling](docs/dev/tooling.md) for test suites, icon generation, and packaging scripts.

## Traceless removal

Open **Settings › About › System cleanup & traceless removal**:

- **Clean traces**: Removes PATH entries, startup keys, banner overrides, and sensor services while keeping your settings.
- **Remove all…**: Clears all system traces and local data, then exits. Delete the extracted folder afterward to leave no trace.

## Privacy

- Reads only local sign-in state and usage records; never modifies accounts or uploads conversations.
- Tokens stay in memory only; manually entered API keys (e.g., CWA, QWeather) are encrypted locally with Windows DPAPI.
- Notices, planner entries, Dock items, and device readings remain on your PC.
- See [Data and privacy](docs/en-US/privacy.md).

## FAQ

**A tool shows "Not connected" or "Waiting for update".**
Verify that the tool is signed in locally (e.g., Antigravity desktop/IDE running or CLI signed in). EdgeBar never fabricates missing quota numbers.

**No CPU temperature or power readings in System monitor?**
Enable enhanced sensors under **Settings › Enhanced sensors** (`EdgeBar.Sensors.exe` is bundled) or run HWiNFO / LibreHardwareMonitor. See [Enhanced sensors](docs/en-US/enhanced-sensors.md).

**Wireless device battery does not appear?**
Check [Supported devices](docs/en-US/devices.md) for compatible receivers and models.

**Agent sessions do not show on the island?**
Install hooks under **Settings › Notices › Agents** and complete any tool-side trust step (such as `/hooks` in Codex). See [Agents](docs/en-US/agents.md).

## License & credits

Licensed under the [Apache License 2.0](LICENSE). Third-party notices are in [ThirdPartyNotices.txt](src/EdgeBar/ThirdPartyNotices.txt).

- Forked from [BrimDeck](https://github.com/MoFeng2223/BrimDeck) by MoFeng2223 (Apache License 2.0).
- System monitor adapted from [ftop](https://github.com/Nongfsq/ftop) (MIT License).
- Dot-matrix sky weather style ported from [bilibili-margin](https://github.com/jiuyang5354/bilibili-margin) (MIT License), originally adapted from [Weather Widget](https://21st.dev/@vijayksingh/components/weather) (MIT License).
- Device battery protocol acknowledgements are listed in [Supported devices](docs/en-US/devices.md#acknowledgements).
- Built-in third-party app and tool icons are trademarks of their respective owners and are not covered by Apache License 2.0.
