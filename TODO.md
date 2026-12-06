# WinRelay — Implementation Checklist

Keep this file in sync with `AGENTS.md` after every completed task.

## Step 0 — Repository Scaffold (`v0.1.0-alpha.1`)
- [x] Solution layout (`WinRelay`, `WinRelay.Core`, `WinRelay.Rpc`, `WinRelay.Rpc.Tests`)
- [x] `.NET 10` + Windows App SDK `1.8.x` + Central Package Management (`Directory.Packages.props`)
- [x] `.editorconfig`, `Directory.Build.props`, `global.json`, `.gitignore`
- [x] VS Code workspace config (`.vscode/tasks.json`, `launch.json`, `settings.json`, `extensions.json`)
- [x] Bilingual `en-US` / `pt-BR` MRT Core resources + `tools/Check-Resources.ps1`
- [x] Vendored `docs/transmission/rpc-spec.md`, `Transmission-Architecture.md`, and `COPYING`
- [x] `AGENTS.md` and `.agents/rules/winrelay-guidelines.md`

## Step 1 — `WinRelay.Rpc` (`v0.1.x`)
- [ ] Implement `SessionIdHandler` (`DelegatingHandler`) handling HTTP `409` CSRF token refresh and `X-Transmission-Rpc-Version` dialect detection
- [ ] Implement JSON-RPC 2.0 (`snake_case`, 4.1+) and legacy (`kebab-case`/`camelCase`, 3.x/4.0.x) request/response adapters using `System.Text.Json` Source Generators
- [ ] Implement `format: "table"` decoder for `torrent_get`
- [ ] Implement core methods: `session_get`, `session_set`, `session_stats`, `session_close`, `torrent_get`, `torrent_add`, `torrent_set`, `torrent_start`/`stop`, `torrent_remove`, `torrent_verify`, `torrent_set_location`, `torrent_rename_path`, `free_space`, `port_test`
- [ ] Support JSON-RPC 2.0 batch requests (`torrent_get` + `session_stats`)
- [ ] Add xUnit test suite covering `409` handshake, dual-dialect routing, `table` parsing, and `recently_active` / `removed` handling

## Step 2 — WinUI 3 Shell & `TorrentStore` (`v0.2.x`)
- [ ] Implement `TorrentStore` keyed by `hash_string` with secondary `id -> hash_string` map, initial full sync, `recently_active` deltas, and 60 s full-refresh safeguard
- [ ] Implement power-aware polling scheduler (throttled when idle, paused when minimized to tray)
- [ ] Build main shell in `MainWindow.xaml` (Mica Base, 48 DIPs TitleBar, compact `CommandBar`, `AutoSuggestBox`, collapsible `NavigationView`, virtualized `ListView`, minimal status footer)
- [ ] Implement Compact / Detailed list view toggle and multi-select

## Step 3 — Add Torrent & Context Actions (`v0.3.x`)
- [ ] Implement lightweight Bencode parser in `WinRelay.Core` for instant `.torrent` preview
- [ ] Build unified Add Torrent `ContentDialog` (`.torrent` local preview + `magnet:` paused-add → metadata poll → `files_unwanted` flow + `free_space` display + drag-and-drop)
- [ ] Implement `MenuFlyout` and keyboard shortcuts (Start/Pause, Verify, Relocate, Rename, Priority, Queue movement, Copy Magnet, Remove with/without local data)

## Step 4 — Collapsible Inspector & Settings (`v0.4.x`)
- [ ] Add collapsible `SplitView` + `GridSplitter` side inspector with `SelectorBar` (General, Files `TreeView`, Trackers, Peers, Pieces) fetching heavy fields on demand
- [ ] Add 2-column responsive `SettingsView` (`SettingsCard` / `SettingsExpander`) for `session_set`, alt-speed schedule, `port_test`, bandwidth groups, and Local/Remote profiles (`PasswordVault`)

## Step 5 — Local Daemon & Windows Integration (`v0.5.x`)
- [ ] Implement `DaemonHostService` launching `transmission-daemon.exe -f` with loopback RPC, private `--config-dir`, generated `settings.json` credentials, graceful `session_close`, and crash-fallback Windows Job Object
- [ ] Expose mutually exclusive lifecycle option (Coupled mode vs. Background/Tray mode)
- [ ] Add `H.NotifyIcon.WinUI` System Tray, single-instance `.torrent` / `magnet:` activation, and completion Toast notifications
- [ ] Configure MSIX packaging for Microsoft Store and GPLv3 source-release automation
