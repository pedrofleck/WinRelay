# AGENTS.md — WinRelay engineering guide for AI agents and humans

> **Read this file completely before changing any code.** It is the single source of truth for
> architecture, Transmission RPC protocol rules, daemon lifecycle, Fluent 2 UX conventions, and
> roadmap. If you change any of these, update this file in the same commit.
>
> **Mandatory Progress Tracking for AI Agents:** You **MUST** continuously update `AGENTS.md` and
> `TODO.md` as work progresses — marking completed items, documenting architectural decisions and
> file links for what was built, and keeping the remaining task list accurate for future sessions
> and agents.

**WinRelay** ([github.com/pedrofleck/WinRelay](https://github.com/pedrofleck/WinRelay)) is a
modern, minimalist, 100% native Windows 11 desktop client for
[Transmission](https://transmissionbt.com/), built with **WinUI 3 (Windows App SDK 1.8.x) + C# / .NET 10 (LTS)**.

**Transparency Rule:** WinRelay MUST remain 100% transparent that all BitTorrent engine activity
belongs exclusively to the official **Transmission** daemon (`SECURITY.md`). Never add custom P2P
networking, hidden network calls, telemetry, or third-party ad/tracking SDKs.

---

## 0. Current status & Roadmap

| Step | Target Version | Scope | Status |
|------|----------------|-------|--------|
| 0 | `v0.1.0-alpha.1` | Solution scaffold, `.editorconfig`, `Directory.Build.props`, Central Package Management, `en-US` / `pt-BR` MRT Core resources, VS Code tasks/launch, vendored `docs/transmission/rpc-spec.md`, `AGENTS.md`, `TODO.md` | ✅ Done |
| 1 | `v0.1.x` | **`WinRelay.Rpc`:** Dual-dialect HTTP client (`TransmissionRpcClient`), `SessionIdHandler` (HTTP `409` CSRF + `X-Transmission-Rpc-Version` detection), `RpcNameMapper`, `TorrentTableParser` (`format: "table"` & `"objects"`), JSON-RPC 2.0 batching (`PollSummaryAndStatsAsync`), core RPC methods, `SECURITY.md`, and xUnit test suite | ✅ Done |
| 2 | `v0.2.x` | **Minimalist WinUI 3 Shell & `TorrentStore`:** Mica Base backdrop, 48 DIPs integrated TitleBar, compact `CommandBar`, collapsible `NavigationView` (status, labels, trackers), virtualized `ListView` keyed by `hash_string`, instant search, and minimal status footer | 🚧 In Progress |
| 3 | `v0.3.x` | **Add Torrent & Context Actions:** Local Bencode parser for `.torrent` files (instant file-tree preview), `magnet:` paused-add → metadata polling → `files_unwanted` workflow, drag-and-drop, `free_space` check, and full `MenuFlyout` (verify, relocate, rename, priority, queue, remove with/without local data) | 📋 Planned |
| 4 | `v0.4.x` | **Collapsible Inspector & Settings:** `SplitView` + `GridSplitter` side inspector (`SelectorBar`: General, Files `TreeView`, Trackers, Peers, Pieces visualization) and 2-column Fluent `SettingsView` (`SettingsCard` / `SettingsExpander` covering `session_set`, alt-speed schedule, `port_test`, bandwidth groups, and Local/Remote connection profiles) | 📋 Planned |
| 5 | `v0.5.x` | **Local Daemon & Windows Integration:** `DaemonHostService` managing `transmission-daemon.exe` (`-f` / `--foreground`, loopback RPC, `%LocalAppData%` config, graceful `session_close` + Job Object crash fallback), System Tray (`H.NotifyIcon.WinUI`), single-instance `.torrent`/`magnet:` activation, Toast notifications, and MSIX Store packaging | 📋 Planned |

---

## 1. Non-negotiable constraints (aligned with WinPDF)

1. **Stack:** WinUI 3 (Windows App SDK `1.8.x`) + C# + `.NET 10` (`net10.0-windows10.0.26100.0`,
   minimum OS `10.0.19041.0`). No WPF, no WinForms, no WebView-based UI.
2. **Engine strategy & transparency:** Communicate exclusively via **Transmission RPC** over HTTP
   (local daemon or remote server). **Do NOT** link `libtransmission` via P/Invoke or C++/CLI, and
   never add custom BitTorrent protocol code or telemetry (see `SECURITY.md`).
3. **MVVM & DI:** `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`) and
   `Microsoft.Extensions.DependencyInjection`.
4. **Platforms:** `x64`, `x86`, `ARM64` only for `WinRelay` (WinUI 3 cannot build as `AnyCPU`).
   Pure `.NET` libraries (`WinRelay.Rpc`, `WinRelay.Core`, `WinRelay.Rpc.Tests`) target `net10.0`.
5. **Zero hardcoded user-visible strings** in XAML or C#. Every string must live in both
   `src/WinRelay/Strings/en-US/Resources.resw` and `src/WinRelay/Strings/pt-BR/Resources.resw`.
6. **All code, identifiers, comments, and commit messages in English.** XML docs (`/// <summary>`)
   are mandatory on every public/protected type and member (`GenerateDocumentationFile=true`).
7. **Floating `<InfoBar>` Legibility Rule (from WinPDF):** Wrap floating `<InfoBar>` elements in a
   Fluent 2 Acrylic `<Border>` with `CardStrokeColorDefaultBrush`, `CornerRadius="8"`, `ThemeShadow`,
   and transparent inner `<InfoBar>` resources.
8. **Licensing:** GNU GPLv3 (`LICENSE`). Any release bundling `transmission-daemon.exe` MUST include
   `docs/transmission/COPYING` and publish the exact corresponding source archive.

---

## 2. Step 1 Implemented — `WinRelay.Rpc`

- `src/WinRelay.Rpc/RpcDialect.cs` — `Auto`, `JsonRpc2` (4.1+), `Legacy` (3.x/4.0.x).
- `src/WinRelay.Rpc/TransmissionRpcOptions.cs` — Endpoint, optional Basic Auth, timeout, preferred dialect.
- `src/WinRelay.Rpc/TransmissionRpcException.cs` — Structured HTTP & JSON-RPC 2.0 error metadata.
- `src/WinRelay.Rpc/Protocol/RpcNameMapper.cs` — Bidirectional `snake_case` ↔ legacy `kebab-case`/`camelCase` mapper (including legacy `file-count`/`primary-mime-type` torrent fields, session `kebab-case` keys, acronym-aware `NormalizeToSnakeCase`) and `X-Transmission-Rpc-Version` semver detector.
- `src/WinRelay.Rpc/Protocol/SessionIdHandler.cs` — Thread-safe `DelegatingHandler` for HTTP `409` CSRF handshake (including mid-session token refresh), Basic Auth injection, and dialect detection/persistence (including CSRF-disabled proxies).
- `src/WinRelay.Rpc/Protocol/TorrentTableParser.cs` — Null-safe decoder for `format: "table"` and `format: "objects"` responses (both `snake_case` and `camelCase`) plus `removed` IDs.
- `src/WinRelay.Rpc/Models/TorrentFields.cs` & `src/WinRelay.Rpc/Models/RpcModels.cs` — Canonical field sets, `TorrentStatus`, `TorrentIds`, and immutable RPC DTOs.
- `src/WinRelay.Rpc/ITransmissionRpcClient.cs` & `src/WinRelay.Rpc/TransmissionRpcClient.cs` — Full core RPC surface including JSON-RPC 2.0 batching (`PollSummaryAndStatsAsync`), HTTP 401/error fast-fail during negotiation, and single-target `torrent_rename_path` validation.
- `tests/WinRelay.Rpc.Tests/` — xUnit suite covering `409` handshake & mid-session refresh, HTTP `401` fast-fail, CSRF-disabled dialect persistence, dual-dialect routing, `table` & `objects` decoding (empty/null/missing fields), batching, error propagation, and core commands.

### Step 2 Progress (`WinRelay.Core`)
- `src/WinRelay.Core/Store/TorrentStoreModels.cs`, `ITorrentStore.cs`, `TorrentStore.cs` — Thread-safe in-memory store keyed by case-insensitive `hash_string`, maintaining a secondary `Dictionary<int, string>` (`id -> hash_string`) for `recently_active` removals, initial full `torrent_get` + `session_get` sync (`ConnectAsync`), incremental `recently_active` deltas (`PollAsync`), and a 60 s full-refresh safeguard against delta drift, with unit tests in `tests/WinRelay.Rpc.Tests/TorrentStoreTests.cs`.
- `src/WinRelay.Core/Polling/PollingModels.cs`, `IPollingScheduler.cs`, `PollingScheduler.cs` — Power-aware polling scheduler (`Active` 2 s foreground, `Throttled` 5 s background, `Idle` 10 s when no transfers are active, `Paused` with zero timer wakeups when minimized to tray, and exponential error backoff capped at 30 s), with deterministic unit tests in `tests/WinRelay.Rpc.Tests/PollingSchedulerTests.cs`.

---

## 3. Synchronization, Add Torrent & Local Daemon Design Rules (Steps 2–5)

- **`TorrentStore` (Step 2):** Key torrents by `hash_string` (case-insensitive); keep secondary
  `Dictionary<int, string>` (`id -> hash_string`) strictly for mapping `removed` IDs. Run a full
  `torrent_get` on connect, `recently_active` / `recently-active` deltas on ticks, and a periodic
  60 s full refresh against drift. Pause/throttle polling when minimized to tray or idle.
- **Add Torrent (Step 3):** Parse `.torrent` locally via Bencode in `WinRelay.Core` for instant
  file-tree preview. For `magnet:`, call `torrent_add` with `paused: true`, poll
  `metadata_percent_complete == 1.0`, let the user select files, apply `torrent_set` (`files_unwanted`)
  + `torrent_start` (or `torrent_remove` with `delete_local_data: true` on cancel).
- **Local `transmission-daemon.exe` (Step 5):** Always pass `-f` / `--foreground` on Windows
  (`daemon/daemon-win32.cc` calls `StartServiceCtrlDispatcherW` otherwise) + `CreateNoWindow = true`.
  Bind RPC to `127.0.0.1`, store private `settings.json` under `%LocalAppData%\WinRelay\daemon`
  (never pass `-v <password>` on CLI), shut down cleanly via `session_close` + timeout, and keep
  `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` strictly as crash fallback in Coupled Mode (never in detached
  Background/Tray Mode). Note that Windows Firewall will still prompt for BitTorrent peer/DHT/uTP ports.
