# Changelog

## Unreleased
- Settings now has four tabs: General, Privacy, Network and Wi-Fi. New options, all off until you turn them on:
  - Network: Lock DNS to Quad9 (firewall rules stop apps using any other DNS server, not on VPN connections)
  - Network: Block internet if the VPN drops (learns your VPN's server while it's connected, then blocks everything else on your normal connection)
  - Network: Turn off proxy auto-detect (WPAD) and Turn off multicast DNS
  - Network: Clear network history (asks first; can't be undone)
  - Wi-Fi: Hide this PC on public Wi-Fi, Block incoming on public Wi-Fi, Don't join open hotspots. Random Wi-Fi address moved here
  - Privacy: Stop update sharing (Windows Update no longer shares files with other PCs)
- Stop DNS leaks now also turns off old IPv6 tunnels (Teredo, 6to4, ISATAP)
- The IPv6 privacy and hidden-network warnings have a Fix it button (Fix all when there are several)
- The DNS cache is cleared when you move between networks
- Fixed: turning settings off could leave empty registry keys behind in rare cases

## 3.2.0
- New Privacy tab in Settings, all off until you turn them on:
  - Require encryption: never fall back to unencrypted lookups, in Windows or in browsers
  - Stop DNS leaks: turns off smart multi-homed name resolution, LLMNR and NetBIOS
  - Set browsers to Quad9: Chrome, Edge, Brave and Firefox use Quad9's encrypted DNS
  - Random Wi-Fi address: a different hardware address on each Wi-Fi network. If the Wi-Fi adapter doesn't support Windows' own option, Aegis DNS sets a random address through the driver and picks a new one between networks
  - Count blocked sites: a Blocked tile shows how many dangerous lookups Quad9 blocked. Click it to see the last five. Off by default, because Windows keeps a log of the sites you look up while it's on
- Warns if IPv6 privacy addresses have been turned off
- Warns if a saved Wi-Fi network is set to connect even when hidden, which makes your PC call out its name everywhere
- Warns if your PC's name includes your name, since Windows sends it to every network
- Everything is undone exactly when protection is turned off
- Minimising sends Aegis DNS to the tray. Click the shield icon to open it again

## 3.1.0
- Light theme. Settings → Theme: Match Windows (the default), Light or Dark. With Match Windows, the app switches when Windows does

## 3.0.1
- Fixed everything looking squished on screens with Windows scaling (125%, 150% and up): the app now scales itself, and shrinks to fit smaller screens
- A little more space between the parts of the main window

## 3.0.0
- Checks with Quad9 that lookups really reach it, and whether they're encrypted
- Encrypted DNS (DNS over HTTPS) on Windows 11, turned off automatically if a network blocks it
- "Keep me protected": tray mode that re-applies Quad9 after network or VPN changes
- Warnings for browsers using their own secure DNS, and for connected VPNs
- Turning protection off restores your exact previous settings
- Choice of Quad9 Standard or Better streaming (ECS)
- "Report a blocked site" link, settings window

## 2.0.0
- Renamed to Aegis DNS, violet design, round shield icon

## 1.0.0
- First version: one-click switch to Quad9 with backup and undo
