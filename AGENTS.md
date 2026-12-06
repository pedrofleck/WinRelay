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
It aims to match the functional power of Transmission Qt/GTK while replacing dense legacy menu bars
and modal pop-ups with clean Fluent 2 ergonomics.

*(Note: WinRelay is an independent, unofficial client licensed under GNU GPLv3. Never present it as
an official Transmission release in store listings or UI copy.)*

---

## 0. Current status & Roadmap

| Step | Target Version | Scope | Status |
|------|----------------|-------|--------|
| 0 | `v0.1.0-alpha.1` | Solution scaffold (`WinRelay`, `WinRelay.Core`, `WinRelay.Rpc`, `WinRelay.Rpc.Tests`), `.editorconfig`, `Directory.Build.props`, Central Package Management, `en-US` / `pt-BR` MRT Core resources, VS Code tasks/launch, vendored `docs/transmission/rpc-spec.md`, `AGENTS.md`, `TODO.md` | ✅ Done |
| 1 | `v0.1.x` | **`WinRelay.Rpc`:** Dual-dialect HTTP client (JSON-RPC 2.0 `snake_case` for 4.1+ & legacy `kebab-case`/`camelCase` fallback for 3.x/4.0.x via `X-Transmission-Rpc-Version` on HTTP `409`), CSRF token handler, batching, `format: "table"` parser, `recently_active` / `recently-active` delta sync, and unit tests | 📋 Next Up |
| 2 | `v0.2.x` | **Minimalist WinUI 3 Shell & `TorrentStore`:** Mica Base backdrop, 48 DIPs integrated TitleBar, compact `CommandBar`, collapsible `NavigationView` (status, labels, trackers), virtualized `ListView` keyed by `hash_string`, instant search, and minimal status footer | 📋 Planned |
| 3 | `v0.3.x` | **Add Torrent & Context Actions:** Local Bencode parser for `.torrent` files (instant file-tree preview), `magnet:` paused-add → metadata polling → `files_unwanted` workflow, drag-and-drop, `free_space` check, and full `MenuFlyout` (verify, relocate, rename, priority, queue, remove with/without local data) | 📋 Planned |
| 4 | `v0.4.x` | **Collapsible Inspector & Settings:** `SplitView` + `GridSplitter` side inspector (`SelectorBar`: General, Files `TreeView`, Trackers, Peers, Pieces visualization) and 2-column Fluent `SettingsView` (`SettingsCard` / `SettingsExpander` covering `session_set`, alt-speed schedule, `port_test`, bandwidth groups, and Local/Remote connection profiles) | 📋 Planned |
| 5 | `v0.5.x` | **Local Daemon & Windows Integration:** `DaemonHostService` managing `transmission-daemon.exe` (`-f` / `--foreground`, loopback RPC, `%LocalAppData%` config, graceful `session_close` + Job Object crash fallback), System Tray (`H.NotifyIcon.WinUI`), single-instance `.torrent`/`magnet:` activation, Toast notifications, and MSIX Store packaging | 📋 Planned |

---

## 1. Non-negotiable constraints (aligned with WinPDF)

1. **Stack:** WinUI 3 (Windows App SDK `1.8.x`) + C# + `.NET 10` (`net10.0-windows10.0.26100.0`,
   minimum OS `10.0.19041.0`). No WPF, no WinForms, no WebView-based UI.
2. **Engine strategy:** Communicate exclusively via **Transmission RPC** over HTTP (local daemon or
   remote server). **Do NOT** link `libtransmission` via P/Invoke or C++/CLI.
3. **MVVM & DI:** `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`) and
   `Microsoft.Extensions.DependencyInjection`.
4. **Platforms:** `x64`, `x86`, `ARM64` only (WinUI 3 cannot build as `AnyCPU`). Pure `.NET` class
   libraries (`WinRelay.Rpc`, `WinRelay.Core`, `WinRelay.Rpc.Tests`) target `net10.0` (`AnyCPU`) so
   they remain UI-free and fast to unit test.
5. **Zero hardcoded user-visible strings** in XAML or C#. Every string must live in both
   `src/WinRelay/Strings/en-US/Resources.resw` and `src/WinRelay/Strings/pt-BR/Resources.resw`. Run
   `tools/Check-Resources.ps1` to verify key parity.
6. **All code, identifiers, comments, and commit messages in English.** XML docs (`/// <summary>`)
   are mandatory on every public/protected type and member (`GenerateDocumentationFile=true`).
7. **Floating `<InfoBar>` Legibility Rule (from WinPDF):** Any `<InfoBar>` floating over content
   MUST be wrapped in a Fluent 2 Acrylic `<Border>` with `CardStrokeColorDefaultBrush`, `CornerRadius="8"`,
   `ThemeShadow`, and transparent inner `<InfoBar>` resources to avoid WinUI 3's double border and
   washed-out informational tint.
8. **Licensing:** WinRelay is licensed under **GNU GPLv3** (`LICENSE`). If `transmission-daemon.exe`
   is ever bundled in a release/MSIX, the release MUST include `docs/transmission/COPYING` and
   publish the exact corresponding source archive alongside the binaries.

---

## 2. Transmission RPC Architecture & Protocol Rules

Reference spec vendored in this repository: **`docs/transmission/rpc-spec.md`** (Transmission 4.1+).

### 2.1 Dual-Dialect Support (4.1+ JSON-RPC 2.0 and Legacy 3.x / 4.0.x)
Many NAS devices, seedboxes, and Linux LTS distros still run Transmission 3.00 or 4.0.x. Supporting
remote servers reliably requires detecting the server dialect automatically:

- **CSRF Handshake (`HTTP 409 Conflict`):** Implement a `DelegatingHandler` (`SessionIdHandler`)
  that intercepts `HTTP 409`, stores `X-Transmission-Session-Id`, and retries transparently.
- **Version Detection on `409`:** Per `docs/rpc-spec.md`, starting with `rpc_version_semver`
  `6.0.0` (Transmission 4.1.0), the `409` response includes:
  ```http
  X-Transmission-Rpc-Version: 6.0.0
  ```
  - **If present and major >= 6:** Use **JSON-RPC 2.0** (`"jsonrpc": "2.0"`, `"params"`, `"result"`,
    `snake_case` method names and field names, e.g. `torrent_get`, `recently_active`).
  - **If absent (or major < 6):** Fall back to the **legacy Transmission RPC** format (`"method"`,
    `"arguments"`, `kebab-case` methods, `camelCase` fields, e.g. `torrent-get`, `recently-active`).
- Use `System.Text.Json` Source Generators (`JsonSerializerContext`) for low-allocation, AOT-friendly
  serialization.

### 2.2 Synchronization & `TorrentStore` Rules
1. **Primary key is `hash_string`:** Per `docs/rpc-spec.md`, integer `id` values are **not stable
   across daemon restarts**. `TorrentStore` MUST key torrents by `hash_string` (case-insensitive)
   and keep a secondary `Dictionary<int, string>` (`id -> hash_string`) strictly to map the
   `removed` array returned by delta polls.
2. **Initial full sync, then delta polls:**
   - On connect/reconnect: issue a full `torrent_get` **without** `ids`.
   - On subsequent ticks: issue `torrent_get` with `"ids": "recently_active"` (4.1+) or
     `"ids": "recently-active"` (legacy).
   - Periodically (e.g. every 60 seconds): issue a full `torrent_get` as a safety net against state
     drift.
3. **Use `format: "table"`:** Request `"format": "table"` on `torrent_get` so Transmission returns
   columnar arrays instead of repeating key names for every torrent.
4. **Minimal list fields + on-demand inspector:**
   - Main list poll fetches only lightweight fields (`id`, `hash_string`, `name`, `status`,
     `percent_done`, `metadata_percent_complete`, `rate_download`, `rate_upload`, `eta`, `error`,
     `error_string`, `labels`, `total_size`, `upload_ratio`, `queue_position`, `added_date`).
   - Heavy fields (`files`, `file_stats`, `peers`, `tracker_stats`, `pieces`, `piece_count`) are
     fetched **only** for the currently selected torrent when the side inspector is open.
5. **Adaptive / Power-Aware Polling:**
   - Pause or throttle polling aggressively (e.g., stop UI polling when minimized to tray; slow down
     when no torrents are actively downloading/seeding/verifying) to preserve laptop battery life.
6. **JSON-RPC 2.0 Batching:** Combine `torrent_get` and `session_stats` in a single HTTP batch on
   4.1+ servers to cut round-trips over remote connections.

---

## 3. Add Torrent Flows (`.torrent` vs. `magnet:`)

- **Local `.torrent` file:** Parse Bencode locally in `WinRelay.Core` (~150 lines of pure C#) so
  the Add Torrent `ContentDialog` displays the full file tree, sizes, and `free_space` check
  *before* calling `torrent_add` (passing `metainfo` in Base64 + `files_unwanted` / priority arrays).
- **Magnet link (`magnet:`):** A magnet URI does not contain the file tree. The required flow is:
  1. Call `torrent_add` with `filename` = magnet URI and `paused: true`.
  2. Poll `metadata_percent_complete` until it reaches `1.0` (displaying a non-blocking progress
     state in the dialog).
  3. Fetch `files` and show the selectable file tree to the user.
  4. On confirm: call `torrent_set` (`files_unwanted`, priorities, `download_dir` if changed) and
     `torrent_start`.
  5. On cancel: call `torrent_remove` with `delete_local_data: true`.

---

## 4. Local `transmission-daemon.exe` Lifecycle (Windows)

Verified directly against Transmission's `daemon/daemon-win32.cc`:

1. **`--foreground` (`-f`) is mandatory on Windows:** Without `-f`, `tr_daemon::spawn` calls
   `StartServiceCtrlDispatcherW` (Windows Service mode), which fails immediately when spawned as a
   normal child process. Always launch with `-f` and `ProcessStartInfo.CreateNoWindow = true`.
2. **Loopback RPC + Private Config Dir:**
   - Bind RPC exclusively to `127.0.0.1` (`--rpc-bind-address 127.0.0.1`) on an available port.
   - Pass `-g` / `--config-dir` pointing to `%LocalAppData%\WinRelay\daemon`.
   - **Never pass `-v <password>` on the command line** (visible in Task Manager / WMI). Write
     `settings.json` inside `--config-dir` with `rpc-authentication-required: true` and randomly
     generated credentials before launching (Transmission hashes `rpc-password` on startup).
3. **Graceful Shutdown + Crash Fallback (Mutually Exclusive Lifecycle Modes):**
   - **Coupled Mode (default when tray mode is off):** On app close, call `session_close` via RPC
     and wait up to 5–10 seconds for clean exit (allowing `.resume` files to flush and tracker
     `stopped` announces to send). Attach a Windows Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`)
     **strictly as a fallback** if the WinUI 3 process crashes.
   - **Background / Tray Mode:** Closing the window minimizes to System Tray (or detaches from the
     daemon). In detached mode, **do NOT** bind the daemon to a `KILL_ON_JOB_CLOSE` Job Object.
   - These two modes are mutually exclusive; expose a clear setting so behavior is never ambiguous.
4. **Windows Firewall note:** Even with RPC bound to `127.0.0.1`, `transmission-daemon.exe` listens
   on external interfaces for BitTorrent peers, DHT, and uTP, so Windows Defender Firewall will still
   prompt on first run. Plan onboarding UX accordingly.

---

## 5. Minimalist Fluent 2 UX Map (Replacing Qt/GTK Menu Clutter)

| Legacy Transmission Qt/GTK | WinRelay (WinUI 3 Fluent 2) |
|---|---|
| Menu bar (`File/Edit/Torrent/View/Help`) + toolbar | Unified 48 DIPs `TitleBar` (Mica Base) + concise `CommandBar` + `AutoSuggestBox` |
| Multi-dropdown `FilterBar` | Collapsible `NavigationView` (All, Downloading, Seeding, Paused, Active, Error, Labels, Trackers) |
| Separate modal `DetailsDialog` | Collapsible right-hand `SplitView` + `GridSplitter` (`SelectorBar`: General, Files `TreeView`, Trackers, Peers, Pieces) |
| Dense tabbed `PrefsDialog` | 2-column responsive `SettingsView` using `SettingsCard` / `SettingsExpander` |
| Status bar + tray | Minimal footer (↓/↑ speeds, alt-speed toggle, `free_space`, port status) + `H.NotifyIcon.WinUI` |

---

## 6. Repository Layout

```
WinRelay/
├─ AGENTS.md                           ← this file (engineering single source of truth)
├─ TODO.md                             ← active checklist for Steps 1–5
├─ README.md                           ← project overview & VS Code quickstart
├─ LICENSE                             ← GNU GPLv3
├─ THIRD-PARTY-NOTICES.txt
├─ WinRelay.sln                        ← platforms: x64, x86, ARM64 (no AnyCPU for WinUI)
├─ global.json                         ← .NET 10 SDK pin
├─ Directory.Build.props               ← repo-wide compiler, analyzer & version settings
├─ Directory.Packages.props            ← Central Package Management
├─ .editorconfig                       ← C# / XAML style & naming rules
├─ .agents/rules/winrelay-guidelines.md
├─ .vscode/                            ← VS Code tasks, launch, settings & extensions
├─ docs/transmission/                  ← vendored rpc-spec.md, Architecture & COPYING
├─ src/
│  ├─ WinRelay.Rpc/                    ← pure .NET 10 Transmission RPC library
│  ├─ WinRelay.Core/                   ← TorrentStore, Bencode, profiles, DaemonHostService
│  └─ WinRelay/                        ← WinUI 3 Fluent 2 desktop application
├─ tests/
│  └─ WinRelay.Rpc.Tests/              ← xUnit tests for RPC & Core
└─ tools/
   └─ Check-Resources.ps1              ← en-US / pt-BR .resw key parity check
```
