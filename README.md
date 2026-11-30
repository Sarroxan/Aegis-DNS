<p align="center">
  <img src="docs/icon.png" width="96" alt="Aegis DNS icon">
</p>

<h1 align="center">Aegis DNS</h1>

<p align="center">Switch a Windows PC to <a href="https://quad9.net">Quad9</a> DNS in one click: safer, more private browsing with no setup.</p>

<p align="center">
  <a href="https://github.com/Sarroxan/Aegis-DNS/actions/workflows/build.yml"><img src="https://github.com/Sarroxan/Aegis-DNS/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="https://github.com/Sarroxan/Aegis-DNS/releases/latest"><img src="https://img.shields.io/github/v/release/Sarroxan/Aegis-DNS?label=download" alt="Latest release"></a>
</p>

<p align="center">
  <img src="docs/screenshots/not-protected.png" width="260" alt="Not protected">
  <img src="docs/screenshots/protected.png" width="260" alt="Protected by Quad9">
  <img src="docs/screenshots/settings.png" width="260" alt="Settings">
</p>

## What it does

- **One button.** "Turn on protection" switches every connected Wi‑Fi or Ethernet adapter to Quad9, which blocks known harmful websites. "Turn off protection" puts back exactly what you had before.
- **Checks it really works.** Asks Quad9 itself whether your lookups reach it, and whether they're encrypted. If something bypasses Quad9, it says so.
- **Encrypted DNS on Windows 11.** Turns on DNS over HTTPS so your internet provider can't read the sites you look up. If a network blocks it, the app turns it off by itself so you stay online.
- **Keep me protected.** Optional: runs in the tray from sign-in and switches back to Quad9 if a new network, cable or VPN changes it.
- **Warnings that matter.** Spots Chrome, Edge, Brave or Firefox using their own secure DNS (which skips Quad9), and connected VPNs, with steps to fix.
- **IPv6 done safely.** Adds Quad9's IPv6 addresses only when the connection really uses IPv6.
- **Portable.** One small `.exe`, nothing to install. Settings and backups live in `C:\ProgramData\AegisDNS`.

## Download

Get `Aegis-DNS.zip` from the [latest release](https://github.com/Sarroxan/Aegis-DNS/releases/latest), unzip it, and double-click **Aegis DNS.exe**. Windows will ask for administrator permission, which is needed to change network settings.

> The app isn't code-signed yet, so the first time Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.

## Build it yourself

On any Windows 10 or 11 PC, no tools needed:

```
build.cmd
```

This uses the C# compiler built into Windows and writes `dist\Aegis DNS.exe`. You can also open `src/AegisDns/AegisDns.csproj` in Visual Studio.

Every push to `main` is built automatically on Windows by GitHub Actions.

## Making a release

1. Bump the version in `src/AegisDns/MainForm.cs` and add an entry to `CHANGELOG.md`.
2. On GitHub, go to **Releases → Draft a new release**, create a tag such as `v3.0.2`, and click **Publish release**.
3. About two minutes later the build attaches `Aegis-DNS.zip` to the release.

Pushing a `v*` tag from Git does the same thing.

## Project layout

| Path | What's there |
| --- | --- |
| `src/AegisDns/` | The app: `MainForm.cs` (windows and tray), `Net.cs` (DNS, encryption, checks), `Controls.cs` (look and controls) |
| `scripts/` | The original PowerShell script that does the basic switch, with double-click launchers |
| `docs/` | The Quad9 setup guide (PDF), icon and screenshots |

## Quad9 addresses used

| Service | IPv4 | IPv6 | Encrypted |
| --- | --- | --- | --- |
| Standard (default) | 9.9.9.9, 149.112.112.112 | 2620:fe::fe, 2620:fe::9 | https://dns.quad9.net/dns-query |
| Better streaming (ECS) | 9.9.9.11, 149.112.112.11 | 2620:fe::11, 2620:fe::fe:11 | https://dns11.quad9.net/dns-query |

Aegis DNS is an independent project and isn't made by or affiliated with Quad9.

## License

[MIT](LICENSE)
