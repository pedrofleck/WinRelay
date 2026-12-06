# Security & Engine Transparency

**WinRelay is strictly a native Windows 11 user interface (UI) and HTTP RPC remote for
[Transmission](https://transmissionbt.com/).**

## 100% Transmission BitTorrent Engine — Zero Custom P2P Code

To make WinRelay easy to audit and trustworthy for end users:

1. **No custom BitTorrent engine:** WinRelay contains **zero** peer-to-peer networking, DHT, uTP,
   tracker, piece-hashing/downloading, or cryptographic transport code. Every BitTorrent operation
   is performed exclusively by the official, unmodified **Transmission** engine
   (`transmission-daemon`), whether running locally on `127.0.0.1` or on a remote server (NAS,
   seedbox, Linux host).
2. **Auditable HTTP-only boundary (`src/WinRelay.Rpc/`):** The entire communication layer between
   WinRelay and Transmission is a small, pure `.NET` HTTP JSON-RPC client implementing the
   official specification vendored at `docs/transmission/rpc-spec.md`. It connects **only** to the
   Transmission RPC URL explicitly configured by the user.
3. **Zero telemetry, zero ads, zero hidden network calls:** WinRelay includes no analytics SDKs,
   no crash-reporting phone-home services, no advertising frameworks, and no background network
   requests outside the user-configured Transmission RPC endpoint.
4. **Local daemon credential hygiene:** When managing a local `transmission-daemon.exe` (Step 5),
   WinRelay binds RPC strictly to `127.0.0.1` and writes generated credentials to a private
   `settings.json` inside `%LocalAppData%\WinRelay\daemon` rather than passing passwords on the
   command line.
5. **Open-source under GNU GPLv3:** All WinRelay source code is public at
   [github.com/pedrofleck/WinRelay](https://github.com/pedrofleck/WinRelay) so any user or
   reviewer can inspect and build it from source.

## Reporting a Vulnerability

If you discover a security issue in WinRelay's RPC client, credential handling, or daemon
lifecycle management, please open a private security advisory on GitHub at
`https://github.com/pedrofleck/WinRelay/security/advisories/new`.

For vulnerabilities in the BitTorrent engine itself, please report them upstream to the
[Transmission project](https://github.com/transmission/transmission/security).
