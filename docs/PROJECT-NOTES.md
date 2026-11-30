# Aegis DNS – project notes

How this project came about, what's been decided, and how to carry on. Written so
someone (or a new Claude chat) can pick it up with no other context.

## Where it started

`Block_ISP.docx` (in the archive's `original/` folder) is a short Quad9 guide for
Windows: open Control Panel, open the adapter's IPv4 properties, enter
9.9.9.9 / 149.112.112.112 (and IPv6 2620:fe::fe / 2620:fe::9), click OK.

From it we made, in order:
1. A corrected, designed PDF of the guide (`docs/Quad9 DNS Setup Guide.pdf`).
2. A PowerShell script that does the guide's steps (`scripts/`).
3. A portable Windows app, first called "Quad9 DNS", then "Sarroxan's DNS", now **Aegis DNS**.

## Corrections made to the original guide

- All four Quad9 addresses were right.
- IPv6 needs its own Properties window (TCP/IPv6), not the IPv4 one.
- The IPv6 alternate (2620:fe::9) is the normal second server now, not "optional".
- Only set IPv6 DNS if the connection really has IPv6, or lookups can fail (Quad9's warning).
- Windows labels the box "Alternate", not "Alternative".
- The "STEP 1–4" labels baked into the screenshots didn't match the text, so they were cropped off.
- Added: verifying at on.quad9.net, how to undo, Windows 11 Settings method with
  encryption, troubleshooting.

## Design decisions

- **Look:** "Shield" layout, violet palette (concept "A · Violet" on the design canvas).
  Colours: background #0D0A1A, tiles #171228, accent #A78BFA, accent text #1A0F3D,
  text #EEEAF8, muted #9A91B5. Dark Windows title bar to match.
- **Name:** Aegis DNS.
- **Icon:** concept 2, "Aspis": a round Greek shield with an A. Source: `design/icon/aspis.svg`.
- **Design canvas (claude.ai):** https://claude.ai/artifact/VFhJ6LGcCpH65fQHZgkVUK
  The same files are in `design/canvas/` (`.dc.html` files plus `canvas.json`).

## What the app does (v3.0.1)

- 3.0.1: the app scales itself (Theme.K, Theme.Place, Theme.F) so it looks right at 125%/150%.

- Finds connected adapters (skips VPN adapters), remembers their old DNS, sets Quad9.
- IPv6 servers only when the adapter has a global IPv6 address and an IPv6 gateway.
- Windows 11: turns on DNS over HTTPS per adapter by writing
  `HKLM\SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\{GUID}\DohInterfaceSettings\Doh\<ip>`
  (`Doh6` for IPv6) `DohFlags` = 1 (QWORD), the same as Settings' "On (automatic template)",
  and registers Quad9's DoH template with `Add/Set-DnsClientDohServerAddress`.
  If lookups then fail, it turns encryption back off.
- Verifies with Quad9: `Resolve-DnsName -Type TXT proto.on.quad9.net`. An answer means
  lookups reach Quad9; "doh"/"dot" means encrypted; no answer means something bypasses it.
- "Keep me protected": a Task Scheduler task (sign-in, highest privileges, battery-safe)
  starts `Aegis DNS.exe --tray`; it re-applies Quad9 after network changes.
- Warns when Chrome/Edge/Brave (`Local State` → `dns_over_https.mode = secure`) or
  Firefox (`prefs.js` → `network.trr.mode` 2 or 3) use a non-Quad9 secure DNS, or a VPN is up.
- Turning off restores the exact previous settings (static servers read from
  `Tcpip\Parameters\Interfaces\{GUID}\NameServer`, or automatic).
- Settings file and backups: `C:\ProgramData\AegisDNS\`.
- Quad9 services: Standard 9.9.9.9 / 149.112.112.112 (DoH dns.quad9.net) or
  ECS 9.9.9.11 / 149.112.112.11 (DoH dns11.quad9.net). Never mix secured and unsecured.

## Code map

- `src/AegisDns/MainForm.cs` – main window, settings window, tray, start-up, `Program.Main`
  (elevation and single instance).
- `src/AegisDns/Net.cs` – adapters, netsh calls, restore, encryption, Quad9 check,
  browser warnings, sign-in task, settings file.
- `src/AegisDns/Controls.cs` – colours, drawn icon, buttons, toggle, option cards, banner, dialog.
- Code is kept C# 5 compatible so `build.cmd` works with the compiler built into Windows.

## Building

- Windows: run `build.cmd` → `dist\Aegis DNS.exe`.
- GitHub: every push builds; tag `vX.Y.Z` to publish a release with the zip.
- Linux/Mac (how it was built in the chat): install Mono, then
  `mcs -sdk:4.5 -target:winexe -win32icon:src/AegisDns/icon.ico -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:"Aegis DNS.exe" src/AegisDns/*.cs`

## Not done yet / known gaps

- **Not yet tested on a real Windows PC.** Screens were checked under Mono; the DNS,
  encryption, tray task and browser checks only run on Windows. Test: turn on, check the
  Encrypted tile, restart if asked, turn on "Keep me protected" and restart, turn off and
  check the internet still works.
- The Visual Studio project file (`AegisDns.csproj`) hasn't been build-tested.
- No code-signing certificate, so Windows SmartScreen warns on first run.
- The PDF guide still says "Quad9 DNS" and uses the teal look; it could be restyled
  violet and branded Aegis DNS (generator: `guide/make.py`).
- Repository: https://github.com/Sarroxan/Aegis-DNS. Push to `main` to build;
  bump AssemblyVersion in MainForm.cs and push: the build publishes
  the release with the zip automatically (no tag push needed).

## Ideas for later

- Show how many lookups Quad9 blocked (would need local logging).
- Code signing.
- Optional light theme.
