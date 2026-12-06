<!--
  WinRelay Engineering & Performance Guidelines
  Rule file automatically loaded by agentic coding assistants.
-->

# WinRelay Engineering & Performance Guidelines

These guidelines are mandatory for all AI agents and engineers working on WinRelay.

> **Mandatory Progress Tracking:** Before finishing any task, you **MUST** update `AGENTS.md` and
> `TODO.md` to record what was implemented (with file links and architectural notes) and keep the
> remaining roadmap accurate for future sessions.

## 1. Strict Priority Hierarchy

1. **Low Idle & Battery Footprint:** Pause UI polling when minimized to tray or disconnected; slow
   polling when no transfers are active. Never run `CanvasAnimatedControl` or unthrottled spin loops.
2. **Protocol Correctness & Compatibility:** Always honor dual-dialect RPC detection
   (`X-Transmission-Rpc-Version` on HTTP `409`), `hash_string` primary keys, `recently_active`
   (4.1+) / `recently-active` (legacy), and `format: "table"`.
3. **Clean Separation of Concerns:** Keep `WinRelay.Rpc` and `WinRelay.Core` 100% free of WinUI 3 /
   XAML references so every protocol and store behavior is unit-testable via `dotnet test`.
4. **Minimalist Fluent 2 UX:** Never reintroduce legacy multi-level menu bars or modal inspector
   pop-ups. Keep actions discoverable via `CommandBar`, `MenuFlyout`, keyboard shortcuts, and the
   collapsible side inspector.

## 2. Hard Rules

- **Zero hardcoded UI strings:** Put every user-visible string in `Strings/en-US/Resources.resw`
  and `Strings/pt-BR/Resources.resw` and run `tools/Check-Resources.ps1`.
- **English code + XML docs:** Every public/protected type and member requires `/// <summary>`.
- **Windows daemon safety:** Never spawn `transmission-daemon.exe` without `-f` (`--foreground`).
  Never pass `-v <password>` on CLI arguments. Always shut down via `session_close` before letting
  a crash-fallback Job Object terminate the process.
- **Floating `<InfoBar>` legibility:** Wrap floating `<InfoBar>` elements in an Acrylic `<Border>`
  with `CardStrokeColorDefaultBrush` and transparent inner `InfoBar` resources.
