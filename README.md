# NORYVI

[![Build](../../actions/workflows/build.yml/badge.svg)](../../actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

A lightweight web browser for Windows, built to use as little RAM as possible.

![NORYVI with five tabs open: four are asleep (moon icons) and the whole browser uses 64 MB](docs/images/screenshot.png)

*Five tabs open. Four are asleep (moon icons), and the whole browser uses 64 MB.*

NORYVI does not ship its own copy of Chromium. It drives the Microsoft Edge WebView2 engine that is already part of Windows 11, through a small native shell. Its memory savings come from how it manages that engine: tabs you aren't looking at go to sleep and then release their memory completely.

## Measured memory

These figures are the total private working set of every process each browser started. This is the number Task Manager shows in its "Memory" column. The method, the full tables and the caveats are in [docs/BENCHMARKS.md](docs/BENCHMARKS.md).

| | Chrome | Edge | Servo | **NORYVI** |
|---|---|---|---|---|
| One page (average over 5 sites) | 331 MB | 306 MB | 274 MB | **167 MB** |
| Five tabs, after 90 s | 542 MB | 520 MB | – | **295 MB** (184 MB with the Extreme saver) |

Starting NORYVI with an empty new tab uses **8 MB**, because the engine is not started until you open a page. Tabs that have not been opened yet, such as restored tabs, use no memory.

The RAM chip in the toolbar shows the live total. Click it, or press Ctrl+Shift+M, to see memory for each process and each tab.

## How it saves memory

1. **Tabs sleep, then unload.** A background tab is first hidden and asked to free its caches. Next it is frozen (`TrySuspendAsync`), which stops its scripts and trims its memory. Finally it is unloaded completely: the WebView is destroyed, and only the URL and title are kept, so it uses 0 MB. Clicking the tab reloads it. Tabs that are playing audio are never put to sleep.
2. **A limit on awake tabs.** Only a few tabs may hold a WebView at once. The least recently used ones are unloaded first.
3. **Lazy tabs.** Restored tabs, URLs passed on the command line and Ctrl+clicked links all open unloaded, so they cost nothing until you open them.
4. **A native new tab page.** A blank tab is drawn by the shell itself, so it doesn't need a renderer process. When no tab is awake, the engine shuts down entirely.
5. **Software rendering by default.** This removes the GPU process's 50–120 MB. You can turn the GPU back on in the menu for heavy video, WebGL or games.
6. **Eco engine flags.** These enable Chromium's low-end-device mode, V8 `--optimize-for-size`, a limit of 4 renderer processes, process-per-site, and turn off background services such as Translate, component updates and optimization hints.
7. **Built-in ad and tracker blocking.** Blocked scripts, frames and images never load, so they use no memory. The lookup itself allocates nothing.
8. **A small shell.** It uses workstation non-concurrent GC with `ConserveMemory`, invariant globalization and ReadyToRun code. Controls are drawn by hand rather than built from per-tab child windows. When minimized, the shell compacts its heap and returns its working set to Windows.
9. **Responds to system memory pressure.** If Windows reports 90% of RAM or more in use, every background tab is unloaded at once.

## Memory saver levels (menu ⋯ → Memory saver)

| Level | Sleep after | Unload after | Max awake tabs |
|---|---|---|---|
| Balanced | 1 min | 30 min | 6 |
| **Strong** (default) | 15 s | 5 min | 3 |
| Extreme | 5 s | 1 min | 1 (only the visible tab) |

## Features

- Tabs with memory-state indicators: a green dot means awake, a moon means sleeping, a speaker means playing audio. Hover over a tab to see its state.
- An address bar that also searches. You can choose DuckDuckGo, Google, Bing or Brave.
- Back, forward, reload/stop and home buttons.
- Session restore. Restored tabs come back unloaded.
- Popups open as real tabs, so sign-in and payment popups keep working.
- Fullscreen video, and F11 fullscreen.
- Reopen closed tabs, clear browsing data, and set any page as your home page.
- Downloads, find in page (Ctrl+F), zoom, printing, and DevTools (F12) from the engine.
- A dark interface with a dark title bar, and support for mixed-DPI (per-monitor) setups.

### Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+T / Ctrl+N | New tab |
| Ctrl+W / Ctrl+F4 | Close tab |
| Ctrl+Shift+T | Reopen closed tab |
| Ctrl+Tab / Ctrl+Shift+Tab, Ctrl+PgDn / Ctrl+PgUp | Next / previous tab |
| Ctrl+1…8, Ctrl+9 | Go to tab N / the last tab |
| Ctrl+L, Alt+D, F6 | Focus the address bar |
| Alt+Left / Alt+Right | Back / forward |
| F5 / Ctrl+R | Reload |
| Alt+Home | Home |
| F11 | Fullscreen |
| Ctrl+Shift+M | Memory details |
| Mouse wheel over the tabs, or middle-click a tab | Switch tabs / close a tab |

## Download

Download the latest zip from [Releases](../../releases):

- `NORYVI-vX.Y.Z-win-x64.zip` is small, but needs the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0).
- `NORYVI-vX.Y.Z-win-x64-self-contained.zip` is larger, and runs on any Windows 10/11 PC.

Unzip it and run `NORYVI.exe`. No installation is needed.

## Build and run

Requirements: Windows 10/11, the .NET 11 SDK, and the WebView2 Runtime (included with Windows 11).

```powershell
dotnet publish -c Release -o dist
.\dist\NORYVI.exe                      # or pass URLs: NORYVI.exe example.com github.com
```

The build in `dist` is framework-dependent and needs the .NET 11 Desktop Runtime. To produce a single folder that runs on any PC without .NET installed, add `--self-contained`.

## Data and settings

- Settings, the saved session and the browser profile are stored in `%LOCALAPPDATA%\NORYVI`. Set the environment variable `NORYVI_HOME` to use another folder, for example for a portable install.
- `blocklist.txt` in that folder adds your own blocked domains. It accepts plain hosts, `0.0.0.0 host` lines in hosts-file format, and `||host^` lines in Adblock format.
- `ExtraBrowserArgs` in `settings.json` passes additional Chromium switches to the engine. A switch given here replaces NORYVI's built-in switch of the same name. For example, `--js-flags=--lite-mode` replaces the default `--js-flags=--optimize-for-size`.
- `--visit-all=N` on the command line opens each start tab in turn for N seconds. The benchmark uses it to simulate a person reading tabs.

## Code map

| File | Purpose |
|---|---|
| `src/BrowserForm.cs` | Window, tab lifecycle, the memory policy engine, engine flags, menu, shortcuts |
| `src/BrowserTab.cs` | Tab model and states (blank, unloaded, suspended, awake) |
| `src/TabStrip.cs` | Hand-drawn tab strip |
| `src/Controls.cs` | Theme, icon buttons, address field, native start page, dark menus |
| `src/AdBlocker.cs` | Allocation-free host blocking |
| `src/Native.cs` | Task Manager-equivalent memory readings, system memory load, working-set trim |
| `src/Settings.cs` | JSON settings (source-generated serializer) |
| `tools/bench/bench.ps1` | Memory benchmark that compares NORYVI with other browsers |

## Roadmap

- Rewrite the shell in C++/Win32 to reduce the shell from about 8 MB to about 2 MB. Nothing else would change, because the engine memory is the same either way.
- Favicons, a bookmarks bar, a history page and a downloads panel.
- Drag-and-drop to reorder tabs.
- Larger filter lists, such as EasyList and EasyPrivacy, loaded into a compact trie.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first. In short, any change that could affect memory must include before-and-after benchmark numbers. To report a security problem, follow [SECURITY.md](SECURITY.md). Everyone taking part is expected to follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

[MIT](LICENSE) © 2026 NORYVI contributors.

NORYVI uses the Microsoft Edge WebView2 Runtime and the `Microsoft.Web.WebView2` SDK, which Microsoft distributes under its own license terms. "NORYVI" is the name of this project and is not affiliated with Microsoft, Google or the Servo project.
