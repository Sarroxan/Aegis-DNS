<#
.SYNOPSIS
    Sets Quad9 DNS on every network adapter that is connected to the internet.

.DESCRIPTION
    Automates the "Set up guide for Windows" steps:
      Step 1-2  Finds the adapter(s) connected to the internet (any adapter with a default gateway).
      Step 3    Sets IPv4 DNS to 9.9.9.9 (preferred) and 149.112.112.112 (alternative).
                If the adapter uses IPv6, also sets 2620:fe::fe (preferred) and 2620:fe::9 (alternative).
      Step 4    Saves the settings, flushes the DNS cache and shows the result.

    Your current DNS settings are saved to a backup file before anything is changed.

.PARAMETER Undo
    Puts the adapters back to "Obtain DNS server address automatically" (DHCP).

.PARAMETER IPv4Only
    Skips the IPv6 addresses.

.EXAMPLE
    .\Set-Quad9DNS.ps1
.EXAMPLE
    .\Set-Quad9DNS.ps1 -Undo
#>
[CmdletBinding()]
param(
    [switch]$Undo,
    [switch]$IPv4Only
)

$ErrorActionPreference = 'Stop'

$IPv4Servers = @('9.9.9.9', '149.112.112.112')
$IPv6Servers = @('2620:fe::fe', '2620:fe::9')
$BackupDir   = Join-Path $env:ProgramData 'Quad9DNS'

# --- Re-launch as Administrator if needed ------------------------------------
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Administrator rights are needed. Asking Windows for permission...' -ForegroundColor Yellow
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($Undo)     { $argList += '-Undo' }
    if ($IPv4Only) { $argList += '-IPv4Only' }
    try {
        Start-Process -FilePath 'powershell.exe' -ArgumentList $argList -Verb RunAs
    } catch {
        Write-Host 'Permission was refused, so nothing was changed.' -ForegroundColor Red
        Read-Host 'Press Enter to close'
    }
    exit
}

function Pause-End {
    Write-Host ''
    Read-Host 'Press Enter to close'
}

Write-Host ''
Write-Host '=== Quad9 DNS setup ===' -ForegroundColor Cyan
Write-Host ''

# --- Steps 1-2: find the adapter(s) connected to the internet ----------------
$configs = @(Get-NetIPConfiguration | Where-Object {
    $_.NetAdapter.Status -eq 'Up' -and ($_.IPv4DefaultGateway -or $_.IPv6DefaultGateway)
})

if ($configs.Count -eq 0) {
    Write-Host 'No adapter connected to the internet was found. Connect to a network and try again.' -ForegroundColor Red
    Pause-End
    exit 1
}

foreach ($cfg in $configs) {
    $alias = $cfg.InterfaceAlias
    $index = $cfg.InterfaceIndex
    Write-Host "Adapter: $alias ($($cfg.NetAdapter.InterfaceDescription))" -ForegroundColor White

    try {
        if ($Undo) {
            Set-DnsClientServerAddress -InterfaceIndex $index -ResetServerAddresses
            Write-Host '  DNS set back to automatic (DHCP).' -ForegroundColor Green
            continue
        }

        # Back up the current settings
        New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null
        $stamp  = Get-Date -Format 'yyyyMMdd-HHmmss'
        $backup = Join-Path $BackupDir ("backup-{0}-{1}.json" -f ($alias -replace '[^\w-]', '_'), $stamp)
        Get-DnsClientServerAddress -InterfaceIndex $index |
            Select-Object InterfaceAlias, InterfaceIndex, AddressFamily, ServerAddresses |
            ConvertTo-Json | Set-Content -Path $backup -Encoding UTF8
        Write-Host "  Old settings saved to $backup" -ForegroundColor DarkGray

        # Step 3: IPv4 always; IPv6 only if this connection really uses IPv6
        # (Quad9 warns that IPv6 DNS without a working IPv6 address can break lookups)
        $servers = @() + $IPv4Servers
        $ipv6On  = $false
        if (-not $IPv4Only) {
            $binding   = Get-NetAdapterBinding -Name $alias -ComponentID 'ms_tcpip6' -ErrorAction SilentlyContinue
            $globalV6  = Get-NetIPAddress -InterfaceIndex $index -AddressFamily IPv6 -ErrorAction SilentlyContinue |
                         Where-Object { $_.PrefixOrigin -ne 'WellKnown' -and $_.IPAddress -notlike 'fe80*' -and $_.AddressState -eq 'Preferred' }
            $ipv6On    = [bool]($binding -and $binding.Enabled -and $globalV6 -and $cfg.IPv6DefaultGateway)
            if ($ipv6On) { $servers += $IPv6Servers }
        }

        Set-DnsClientServerAddress -InterfaceIndex $index -ServerAddresses $servers

        Write-Host "  IPv4 DNS: $($IPv4Servers -join ', ')" -ForegroundColor Green
        if ($ipv6On) {
            Write-Host "  IPv6 DNS: $($IPv6Servers -join ', ')" -ForegroundColor Green
        } elseif (-not $IPv4Only) {
            Write-Host '  This connection does not use IPv6, so IPv6 DNS was skipped.' -ForegroundColor DarkGray
        }
    } catch {
        Write-Host "  Could not change this adapter: $($_.Exception.Message)" -ForegroundColor Red
    }
}

# --- Step 4: save, flush and confirm -----------------------------------------
Clear-DnsClientCache
Write-Host ''
Write-Host 'DNS cache cleared. Current settings:' -ForegroundColor Cyan
foreach ($cfg in $configs) {
    Get-DnsClientServerAddress -InterfaceIndex $cfg.InterfaceIndex |
        Where-Object { $_.ServerAddresses } |
        ForEach-Object { Write-Host ("  {0} [{1}]: {2}" -f $_.InterfaceAlias, $_.AddressFamily, ($_.ServerAddresses -join ', ')) }
}

if (-not $Undo) {
    Write-Host ''
    Write-Host 'Testing a lookup through Quad9...' -ForegroundColor Cyan
    try {
        $r = Resolve-DnsName -Name 'quad9.net' -Server $IPv4Servers[0] -Type A -DnsOnly -ErrorAction Stop | Select-Object -First 1
        Write-Host "  OK - quad9.net resolved to $($r.IPAddress)" -ForegroundColor Green
        Write-Host '  To double-check, visit https://on.quad9.net in your browser.' -ForegroundColor DarkGray
    } catch {
        Write-Host '  The test lookup failed. Your network may block outside DNS servers.' -ForegroundColor Yellow
        Write-Host '  Run "Undo Quad9 DNS.bat" if websites stop loading.' -ForegroundColor Yellow
    }
}

Write-Host ''
Write-Host 'Done.' -ForegroundColor Cyan
Pause-End
