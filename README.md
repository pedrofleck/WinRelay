# WinRelay

A modern, minimalist, 100% native Windows 11 desktop client for [Transmission](https://transmissionbt.com/),
built with **WinUI 3 (Windows App SDK 1.8)** and **C# / .NET 10**.

- Repository: [github.com/pedrofleck/WinRelay](https://github.com/pedrofleck/WinRelay)
- Unofficial client communicating via Transmission RPC (JSON-RPC 2.0 for 4.1+ and legacy fallback for 3.x/4.0.x)
- Bilingual UI (`en-US` and `pt-BR`) via MRT Core
- Licensed under GNU GPLv3

## Prerequisites (Windows 10/11)

- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.100` or newer, pinned in `global.json`)
- Windows 10 SDK `10.0.26100.0` (installed via Visual Studio Build Tools or Visual Studio)
- VS Code with the **C# Dev Kit** extension (`ms-dotnettools.csdevkit`)

## Build & Run (CLI or VS Code)

```powershell
# Build the WinUI 3 app + libraries (x64)
dotnet build WinRelay.sln -c Debug -p:Platform=x64

# Run unit tests
dotnet test tests/WinRelay.Rpc.Tests/WinRelay.Rpc.Tests.csproj

# Verify en-US / pt-BR resource parity
pwsh -File tools/Check-Resources.ps1

# Launch unpackaged app
.\src\WinRelay\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\WinRelay.exe
```

In VS Code, press `Ctrl+Shift+B` to build (`build:x64:debug`) or `F5` to launch and debug.

See [AGENTS.md](AGENTS.md) for the complete architecture, protocol rules, and 5-step roadmap.
