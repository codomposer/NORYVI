# Changelog

All notable changes to NORYVI are recorded in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-22

The first public release.

### Added
- Tabbed browser shell on the Microsoft Edge WebView2 engine.
- Tab sleeping in three stages: hidden with caches reduced, then frozen, then fully unloaded. Clicking a tab reloads it.
- Memory saver levels: Balanced, Strong (the default) and Extreme.
- Restored tabs, Ctrl+clicked links and command-line URLs open unloaded and use no memory until opened.
- A native new tab page that starts no engine process.
- Eco engine flags: low-end-device mode, V8 optimize-for-size, a limit of 4 renderer processes, process-per-site, and background services turned off.
- Software rendering by default, with an option to turn the GPU on.
- Built-in ad and tracker blocking, extendable with `blocklist.txt`.
- A live RAM meter and a Memory details window that shows memory per process and per tab.
- Unloads background tabs when the system is under memory pressure.
- Session restore, reopening closed tabs, a choice of search engine, setting a home page, and clearing browsing data.
- Popups open as real tabs, so `window.opener` keeps working.
- Fullscreen, keyboard shortcuts, a dark interface, and per-monitor DPI support.
- The `NORYVI_HOME` environment variable for a separate data folder, and the `ExtraBrowserArgs` setting.
- The `--visit-all=N` option, used by the benchmark scripts.
