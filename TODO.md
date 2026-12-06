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

## Step 1 — `WinRelay.Rpc` (`v0.1.x`) - Done
- [x] Implement `SessionIdHandler` (`DelegatingHandler`) handling HTTP `409` CSRF token refresh and `X-Transmission-Rpc-Version` dialect detection (`src/WinRelay.Rpc/Protocol/SessionIdHandler.cs`)
- [x] Implement JSON-RPC 2.0 (`snake_case`, 4.1+) and legacy (`kebab-case`/`camelCase`, 3.x/4.0.x) request/response adapters (`src/WinRelay.Rpc/Protocol/RpcNameMapper.cs`, `src/WinRelay.Rpc/TransmissionRpcClient.cs`)
- [x] Implement `format: "table"` and `"objects"` decoder for `torrent_get` (`src/WinRelay.Rpc/Protocol/TorrentTableParser.cs`)
- [x] Implement core methods: `session_get`, `session_set`, `session_stats`, `session_close`, `torrent_get`, `torrent_add`, `torrent_set`, `torrent_start`/`start_now`/`stop`/`verify`/`reannounce`, `torrent_remove`, `torrent_set_location`, `torrent_rename_path`, `free_space`, `port_test`
- [x] Support JSON-RPC 2.0 batch requests (`PollSummaryAndStatsAsync`)
- [x] Add xUnit test suite (`tests/WinRelay.Rpc.Tests/`) and `SECURITY.md` engine transparency document
- [x] Audit & harden `WinRelay.Rpc` against `docs/transmission/rpc-spec.md` (HTTP `401` fast-fail, mid-session `409` token refresh, CSRF-disabled dialect persistence, legacy `kebab-case` keys/fields, acronym `snake_case` normalization, null-safe table parsing, and expanded xUnit coverage)

## Step 2 — WinUI 3 Shell & `TorrentStore` (`v0.2.x`) 🚧 In Progress
- [x] Implement `TorrentStore` in `WinRelay.Core` keyed by `hash_string` with secondary `id -> hash_string` map, initial full sync, `recently_active` deltas, and 60 s full-refresh safeguard (`src/WinRelay.Core/Store/ITorrentStore.cs`, `TorrentStore.cs`, `TorrentStoreModels.cs`, `tests/WinRelay.Rpc.Tests/TorrentStoreTests.cs`)
- [x] Implement power-aware polling scheduler (throttled when idle, paused when minimized to tray) (`src/WinRelay.Core/Polling/PollingModels.cs`, `IPollingScheduler.cs`, `PollingScheduler.cs`, `tests/WinRelay.Rpc.Tests/PollingSchedulerTests.cs`)
- [ ] Build main shell in `MainWindow.xaml` (Mica Base, 48 DIPs TitleBar, compact `CommandBar`, `AutoSuggestBox`, collapsible `NavigationView`, virtualized `ListView`, minimal status footer)
- [ ] Display clear "Powered by Transmission" engine/connection badge in the footer & About view for user transparency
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
