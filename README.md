# WinRelay

A modern, minimalist, 100% native Windows 11 desktop interface for [Transmission](https://transmissionbt.com/),
built with **WinUI 3 (Windows App SDK 1.8)** and **C# / .NET 10**.

> **Engine & Security Transparency:** WinRelay does **not** implement its own BitTorrent engine,
> does **not** bundle adware or telemetry, and makes **no** network connections other than standard
> HTTP RPC calls to the official **Transmission** daemon (`127.0.0.1` or your remote server). See
> [SECURITY.md](SECURITY.md) for the full audit boundary.

- Repository: [github.com/pedrofleck/WinRelay](https://github.com/pedrofleck/WinRelay)
- Dual-dialect Transmission RPC (`src/WinRelay.Rpc/`): JSON-RPC 2.0 (`snake_case`) for Transmission
  4.1+ and automatic legacy fallback for Transmission 3.x / 4.0.x
- Bilingual UI (`en-US` and `pt-BR`) via MRT Core
- Licensed under GNU GPLv3 (`LICENSE`)

## Prerequisites (Windows 10/11)

- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.100` or newer, pinned in `global.json`)
- Windows 10 SDK `10.0.26100.0` (via Visual Studio Build Tools or Visual Studio)
- VS Code with **C# Dev Kit** (`ms-dotnettools.csdevkit`)

## Build & Run (CLI or VS Code)

```powershell
# Build the WinUI 3 app + libraries (x64)
dotnet build WinRelay.sln -c Debug -p:Platform=x64

# Run unit tests (WinRelay.Rpc + WinRelay.Core)
dotnet test tests/WinRelay.Rpc.Tests/WinRelay.Rpc.Tests.csproj

# Verify en-US / pt-BR resource parity
pwsh -NoProfile -ExecutionPolicy Bypass -File tools/Check-Resources.ps1

# Launch unpackaged app
.\src\WinRelay\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\WinRelay.exe
```

See [AGENTS.md](AGENTS.md) for the complete architecture, protocol rules, and 5-step roadmap.
