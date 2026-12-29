# SSH Tunnel for Windows

[فارسی](README.fa.md)

A small WinForms (.NET 10) app that sends a Windows 11 PC's traffic through your own SSH server.
If you already have a server with SSH access, there is no extra VPN server to install for TCP traffic.

![SSH Tunnel main window](docs/screenshot.png)

## Download

Get `SshTunnel-Setup.exe` from the [latest release](https://github.com/AIishah/ssh-tunnel-windows/releases/latest) and run it.
It needs Windows 11 x64 and administrator rights; .NET does not have to be installed.
The installer is not code signed, so Windows SmartScreen may warn you.

## Why

I wanted a simple Windows client that does one thing: tunnel the whole system over plain SSH,
with DNS handled inside the tunnel, a kill switch, auto connect and start at logon.
Leaks usually come from how a client routes DNS and reconnects, not from the protocol name,
so those parts are explicit here.

## Features

- System-wide TUN mode (no per-app proxy settings), plus a local HTTP/SOCKS proxy on `127.0.0.1:2080`
- Password or private key login, host key verification on first connect
- Secrets encrypted with Windows DPAPI; the core receives its config through stdin, not a file
- DNS through the tunnel (DoH to 1.1.1.1 / 1.0.0.1 by default, configurable)
- Kill switch built on the Windows Filtering Platform
- Auto reconnect with backoff (up to 100 attempts), also after sleep and network changes
- Auto connect, system tray, start at logon without a UAC prompt
- UDP over SSH through `badvpn-udpgw`
- Two-server chain (jump host), live traffic graph, ping

## How it works

```
apps -> TUN adapter (sing-box) -> SSH connection -> your server -> internet
              |
              +-- UDP -> local bridge -> SSH -> badvpn-udpgw on the server
```

### Design decisions

- **sing-box for TUN and SSH.** Writing a TCP/IP stack, routing and DNS hijacking myself would add
  a lot of risk. The app focuses on configuration, supervision and Windows integration.
- **Kill switch with dynamic WFP filters.** Windows removes them when the process ends, so a crash
  cannot leave the PC without internet. The trade-off is listed under limitations.
- **No silent DNS fallback.** Only the chosen DNS server is used; the backup is tried through the tunnel too.
- **IPv6** is captured and rejected by default, or tunneled if you enable it.

## Server requirements

- SSH with `AllowTcpForwarding yes`
- For UDP (games, calls, QUIC): `badvpn-udpgw` listening on `127.0.0.1:7300`

## Build

Requires Windows 11 x64 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1     # build into .\publish
powershell -ExecutionPolicy Bypass -File .\install.ps1   # install + start at logon
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1 # remove
```

`make-setup.ps1` creates a self-contained installer (needs [Inno Setup](https://jrsoftware.org/isinfo.php)).

## Limitations

- SSH is **not** hidden: a network filter can recognise the protocol or analyse traffic patterns,
  and websites see your server's IP address. This is not an anonymity tool.
- The kill switch is not active at boot before the app starts, or after the app is killed.
- Without the kill switch, traffic goes out directly while reconnecting.
- Devices on the local network are reached directly.
- "Use my network's DNS" sends DNS outside the tunnel on purpose.
- If the server is given as a domain name, your normal DNS resolves it before connecting.
- ICMP (ping) is blocked. All traffic shares one TCP connection, so lossy links slow everything down.
- The local proxy has no password. Keyboard-interactive login is not supported.

## Privacy

While connected, the app asks `ip-api.com` (plain HTTP, from the server's side) for the server's country
and downloads the flag from `flagcdn.com`. Health checks use `cp.cloudflare.com`.

## Third-party

[sing-box](https://github.com/SagerNet/sing-box) (GPLv3) is downloaded at build time, verified by SHA-256
and run as a separate process. If you distribute a build that includes it, follow its license.

## License

[MIT](LICENSE) for the code in this repository.
