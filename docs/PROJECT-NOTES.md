# Aegis DNS – project notes

How this project came about, what's been decided, and how to carry on. Written so
someone (or a new Claude chat) can pick it up with no other context.

## Where it started

`Block_ISP.docx` (in `Aegis-DNS-complete.zip` → `original/`, and in the Claude project files) is a short Quad9 guide for
Windows: open Control Panel, open the adapter's IPv4 properties, enter
9.9.9.9 / 149.112.112.112 (and IPv6 2620:fe::fe / 2620:fe::9), click OK.

From it we made, in order:
1. A corrected, designed PDF of the guide, now `docs/Aegis DNS Setup Guide.pdf` (generator: `guide/make.py`).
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
- **Icon:** concept 2, "Aspis": a round Greek shield with an A. Source: `aspis.svg` (in `Aegis-DNS-complete.zip` → `design/icon/`; the built icon is `src/AegisDns/icon.ico`).
- **Design canvas (claude.ai):** https://claude.ai/artifact/VFhJ6LGcCpH65fQHZgkVUK
  The same files are in `Aegis-DNS-complete.zip` → `design/canvas/` (`.dc.html` files plus `canvas.json`).

## What the app does (v3.2.0)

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
- Minimising hides the window and shows the tray icon (`OnResize`); a left click on the icon
  opens it again. Without Keep me protected, the icon is removed once the window is back. A
  one-off "in the tray" tip is remembered as `tray_tip_seen`. `restoring` stops the restore
  itself from sending the window back to the tray (found and fixed in a Mono test).
- Warns when Chrome/Edge/Brave (`Local State` → `dns_over_https.mode = secure`) or
  Firefox (`prefs.js` → `network.trr.mode` 2 or 3) use a non-Quad9 secure DNS, or a VPN is up.
- Turning off restores the exact previous settings (static servers read from
  `Tcpip\Parameters\Interfaces\{GUID}\NameServer`, or automatic).
- Settings file and backups: `C:\ProgramData\AegisDNS\`.
- Quad9 services: Standard 9.9.9.9 / 149.112.112.112 (DoH dns.quad9.net) or
  ECS 9.9.9.11 / 149.112.112.11 (DoH dns11.quad9.net). Never mix secured and unsecured.
- Scaling (3.0.1): the app scales itself instead of relying on Windows. `Theme.K` is worked
  out from the screen's DPI and shrunk if the window wouldn't fit the screen. Every control
  is sized with `Theme.Place` / `Theme.S` and every font with `Theme.F`. Forms use
  `AutoScaleMode.None`; never use `AutoScaleMode.Dpi`. To test another scale, set
  `AEGIS_SCALE=1.5` before starting the app.
- Theme (3.1.0): Settings → Theme offers Match Windows (default), Light or Dark, saved as
  `theme=system|light|dark` in the settings file. Match Windows reads
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`
  (missing means dark) and follows changes live via `SystemEvents.UserPreferenceChanged`.
  `Theme.Apply(dark)` swaps every colour; `Theme.Refresh()` repaints all open windows.
  Labels say which colour they use with `Tag` ("muted", "title"). The icon keeps its own
  colours in both themes. Light uses a deeper violet (#6D4BD8) with white button text.
- Privacy tab (3.2.0), all off by default, applied by `Privacy.Apply()` in Net.cs each
  time protection is turned on or re-applied, and undone by `Privacy.UndoAll()` when it's turned off:
  - Require encryption: the Quad9 DoH entries already use `-AllowFallbackToUdp $false`; this
    stops the app itself turning encryption off when a network blocks it, and sets browsers to
    strict mode.
  - Stop DNS leaks: `HKLM\SOFTWARE\Policies\Microsoft\Windows NT\DNSClient`
    `EnableMulticast=0` (LLMNR) and `DisableSmartNameResolution=1`; per adapter
    `NetBT\Parameters\Interfaces\Tcpip_{GUID}\NetbiosOptions=2`, applied live with
    `Win32_NetworkAdapterConfiguration.SetTcpipNetbios`.
  - Set browsers to Quad9: `DnsOverHttpsMode` (automatic, or secure when strict) and
    `DnsOverHttpsTemplates` under `SOFTWARE\Policies\Google\Chrome`, `Microsoft\Edge` and
    `BraveSoftware\Brave`; Firefox `SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS`
    `Enabled`, `ProviderURL`, `Fallback`. Browser warnings are skipped while this is on.
  - Random Wi-Fi address: first `netsh wlan set/show randomization` (only changed when the
    current state can be read, i.e. English output, so it can always be put back). If that isn't
    available, the driver fallback writes a random locally administered address (second hex
    digit 2/6/A/E) to `NetworkAddress` in the adapter's key under
    `Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\NNNN` (found by `NetCfgInstanceId`,
    only if `Ndi\Params\NetworkAddress` exists), restarts the adapter, and checks the address
    really changed. If the driver ignored it, it's put back and marked `priv.macfail|{GUID}` so it
    isn't retried until the option is turned off and on. A new address is picked between
    networks: once an address has been used on a network (`priv.macused|`), the next time Wi-Fi
    is disconnected (`Privacy.OnNetworkChanged`, needs the app running, e.g. Keep me protected).
    It never changes while connected, so it doesn't cut you off.
  - Every registry value is saved first in the settings file as `priv.reg|<path>|<name>` =
    `none`, `dword:N` or `sz:text`, and keys the app creates are noted as `priv.newkey|<path>`
    so they're removed again if left empty. A Mono test of apply/change/undo passed.
  - IPv6 privacy addresses: warning only, from `netsh interface ipv6 show privacy`.
  - Count blocked sites (`Blocks` in Net.cs): turns on the Windows log
    `Microsoft-Windows-DNS-Client/Operational` with `wevtutil sl` (size raised to 8 MB if smaller;
    the original enabled/maxSize saved as `priv.dnslog` and put back on undo). Every 3 minutes,
    and when the window refreshes, reads new event 3008 entries (from `blocks.last`) whose
    QueryStatus is 9003 (name doesn't exist), skips local names, and asks Quad9 about each one
    over DoH (the chosen service's URL). Quad9 answers a block with NXDOMAIN and AUTHORITY 0;
    a name that really doesn't exist has AUTHORITY 1 (docs.quad9.net FAQ). Quad9's private-name
    answers carry extended error 29 and aren't counted. Stores `blocks.count`, `blocks.since`
    and the last five names in `blocks.recent`. Turning protection off stops the log but keeps
    the count; turning the option off also clears it. A fourth "BLOCKED" tile shows while
    counting and protected; clicking it lists recent blocks. Limits: browsers with their own
    DoH bypass the Windows log, and blocks while the app isn't running can be missed if the log
    wraps. The live check against Quad9 couldn't be run in the sandbox (no network to Quad9).
- Settings tabs (unreleased): General | Privacy (encryption, leaks, browsers, update sharing, block
  counter) | Network (Lock DNS, VPN lock, WPAD, mDNS, clear history) | Wi-Fi (random address, hide
  on public, block incoming on public, open hotspots).
- Block internet if the VPN drops (`vpn_lock`): `LearnVpnServers` remembers VPN server addresses in
  `vpnlock.servers` from /32 and /128 routes through a gateway on a normal adapter (most VPNs add
  one) and from `wg.exe show all endpoints` (WireGuard binds instead of routing). A firewall rule
  (group "Aegis DNS VPN", `AegisDNS-VPN-Lock`) then blocks all outbound traffic on every non-VPN
  wired/Wi-Fi adapter (`Net.PhysicalAdapterNames`) except those servers, local and multicast
  ranges, and the Quad9 servers (so the VPN app can look up its server to reconnect). Refreshed on
  every network change. Turning protection off removes the rule but keeps the learned servers;
  turning the option off forgets them. Limit: a VPN app switching to a server it hasn't used
  while this was on can't connect until it's turned off; VPN apps' own kill switches know their
  servers better.
- Stop update sharing: `SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization\DODownloadMode=0`
  (HTTP only, no peering; 99 is for offline PCs and 100 is deprecated in Windows 11).
- Hidden-network warning Fix it: `netsh wlan set profileparameter name=X nonBroadcast=no`,
  put back on undo (`priv.hidden|`). Several fixable warnings get one "Fix all" button.
- Clear network history: deletes `NetworkList\Profiles\{GUID}` for networks not currently
  connected (names from `Get-NetConnectionProfile`) and their `Signatures\Managed|Unmanaged`
  entries. Can't be undone; the app asks first. Saved Wi-Fi profiles are untouched.
- Network tab options (unreleased), all off by default, applied and undone the same way as the Privacy tab:
  - Lock DNS to Quad9: two firewall rules (group "Aegis DNS", names `AegisDNS-Lock-UDP/TCP`)
    block outbound UDP/TCP 53 and 853 to every address except the chosen service's Quad9
    servers (`Privacy.OtherAddresses` works out the ranges), only on the connections Aegis DNS
    set (`-InterfaceAlias`), so VPN tunnels keep their own DNS. Recreated on every apply.
  - Hide this PC on public Wi-Fi: the built-in Network Discovery (`@FirewallAPI.dll,-32752`) and
    File and Printer Sharing (`@FirewallAPI.dll,-28502`) rules that are enabled for Public are
    turned off (`priv.fwoff|`), or Public is taken out of rules shared with Private
    (`priv.fwprof|` = original profile). Rules for Domain+Public are turned off for both.
  - Block incoming on public Wi-Fi: `Set-NetFirewallProfile -Name Public -AllowInboundRules False`,
    original saved as `priv.pubinbound`.
  - Turn off proxy auto-detect: `HKLM\...\Internet Settings\WinHttp\DisableWpad=1` (Microsoft,
    Windows 10 1809+) and the user's "Automatically detect settings" bit (0x08 in byte 8 of
    `HKCU\...\Internet Settings\Connections\DefaultConnectionSettings`, counter in byte 4).
    Registry helpers accept `HKCU\` paths; binary values are saved as `bin:HEX`.
  - Don't join open hotspots: `HKLM\SOFTWARE\Microsoft\WcmSvc\wifinetworkmanager\config\AutoConnectAllowedOEM=0`
    (Wi-Fi Sense policy), and saved profiles with open authentication, no encryption and
    connectionMode auto are set to manual with `netsh wlan set profileparameter` (`priv.openauto|`).
  - Turn off multicast DNS: `Dnscache\Parameters\EnableMDNS=0`.
- Stop DNS leaks also sets `SOFTWARE\Policies\Microsoft\Windows\TCPIP\v6Transition`
  `Teredo_State`, `6to4_State`, `ISATAP_State` = "Disabled" (applies after a restart).
- IPv6 privacy warning has a Fix it button (`Warning.Act`, `InfoForm` action button):
  `netsh interface ipv6 set privacy state=enabled`, put back to disabled on undo (`priv.ipv6priv`).
- The DNS cache is flushed on every network change while protected (`Privacy.OnNetworkChanged`).
- `TidyKeys()` removes registry keys Aegis DNS created once nothing it changed is left in
  them, deepest first (fixes stray empty keys when two settings shared a new parent key).
  Mono tests: apply/change/undo, firewall ranges, open networks, HKCU binary round trip.
- Warnings (shown while protected): hidden-network Wi-Fi profiles (`netsh wlan export profile`
  without keys, look for `<nonBroadcast>true`, cached 10 minutes) and a PC name containing the
  user's name (`Environment.MachineName` vs `Environment.UserName`). Both only advise.

## The PDF guide

- `docs/Aegis DNS Setup Guide.pdf`, 9 pages, violet Aegis look. Cover, before you start,
  the Aegis DNS app (pages 3–4), its Privacy tab (5), Control Panel by hand (6–8),
  Windows 11 Settings (9).
- Built by `guide/make.py`: `python3 guide/make.py --pdf` writes `guide/guide.html` and prints
  it to the PDF with headless Chrome (fonts: Inter, DejaVu Sans Mono).
- `guide/img/s1–s4.png` are the Windows 10 Control Panel screenshots. `guide/img/app-*.png` are
  the app's real screens captured under Mono at `AEGIS_SCALE=2`, with the network tile set to
  "Wi-Fi". `app-settings.png` (General tab) and `app-privacy.png` (Privacy tab) are current as
  of 3.2.0. Recapture them if the main or settings window changes.
- Inside pages use a deeper violet (#6D4BD8) for text, because #A78BFA is too pale on white paper.

## Code map

- `src/AegisDns/MainForm.cs` – main window, settings window, tray, start-up, `Program.Main`
  (elevation and single instance).
- `src/AegisDns/Net.cs` – adapters, netsh calls, restore, encryption, Quad9 check,
  browser warnings, sign-in task, settings file.
- `src/AegisDns/Controls.cs` – colours and scaling (`Theme`), drawn icon, buttons, toggle,
  option cards, banner, dialog.
- Code is kept C# 5 compatible so `build.cmd` works with the compiler built into Windows.

## Building

- Windows: run `build.cmd` → `dist\Aegis DNS.exe`.
- GitHub: every push to `main` builds on Windows (GitHub Actions).
- Visual Studio: open `src/AegisDns/AegisDns.csproj` (SDK-style, .NET Framework 4.8, C# 5).
  GitHub Actions builds it with `dotnet build` on every push, so it's checked too.
- Releasing: bump `AssemblyVersion` in `src/AegisDns/MainForm.cs`, add a `CHANGELOG.md`
  entry and push to `main`. When the build sees a version that hasn't been released yet,
  it publishes the release (tag `vX.Y.Z`) with `Aegis-DNS.zip` by itself. No tag push
  needed (Claude sessions can't push tags anyway).
- Linux/Mac (for checking it compiles and looking at the screens): install Mono, then from the repo root
  `mcs -langversion:5 -sdk:4.5 -target:winexe -win32icon:src/AegisDns/icon.ico -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:"Aegis DNS.exe" src/AegisDns/*.cs`

## Not done yet / known gaps

- **Windows testing:** 3.0.1 runs on Sarroxan's Windows PC and looks right after the
  scaling fix. 3.1.0's light theme was only checked under Mono: the title bar colour, reading
  Windows' light/dark setting and switching live haven't been tried on Windows yet. A full feature-by-feature check hasn't been written down yet. Worth
  confirming: turn on, check the Encrypted tile, restart if asked, turn on "Keep me
  protected" and restart, turn off and check the internet still works.
- The Privacy tab hasn't been tried on Windows. Check each option turns on and is undone
  when protection is turned off (registry values, browsers showing the Quad9 setting, Wi-Fi).
- The Network tab hasn't been tried on Windows. Check with `Get-NetFirewallRule -Group 'Aegis DNS'`,
  `nslookup example.com 8.8.8.8` (should time out with Lock DNS on), `Get-NetFirewallProfile -Name Public`,
  and that turning protection off removes the rules and puts everything back.
- Count blocked sites hasn't been tried on Windows. Test: turn it on, visit
  isitblocked.org (Quad9's test domain, blocked on purpose), wait a few minutes or reopen the
  window, and the Blocked tile should go up by one.
- No code-signing certificate, so Windows SmartScreen warns on first run.

## Where things are

- Repository: https://github.com/Sarroxan/Aegis-DNS (public). Releases:
  https://github.com/Sarroxan/Aegis-DNS/releases
- Not in the repo (in `Aegis-DNS-complete.zip` and the Claude project files): the original
  `Block_ISP.docx`, the design canvas files and the icon artwork.

## Ideas for later

- Exact block counting with a local DNS relay, as a separate installed "Aegis DNS Service"
  (decided against for the portable app: it would break DNS whenever it isn't running).
- Code signing.
