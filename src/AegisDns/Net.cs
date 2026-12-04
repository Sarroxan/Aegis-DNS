// Aegis DNS - network, settings and system logic.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AegisDns
{
    class Service
    {
        public string Key, Name, Doh;
        public string[] V4, V6;

        public static readonly Service Standard = new Service
        {
            Key = "standard", Name = "Standard",
            V4 = new[] { "9.9.9.9", "149.112.112.112" },
            V6 = new[] { "2620:fe::fe", "2620:fe::9" },
            Doh = "https://dns.quad9.net/dns-query"
        };
        public static readonly Service Ecs = new Service
        {
            Key = "ecs", Name = "Better streaming (ECS)",
            V4 = new[] { "9.9.9.11", "149.112.112.11" },
            V6 = new[] { "2620:fe::11", "2620:fe::fe:11" },
            Doh = "https://dns11.quad9.net/dns-query"
        };
        public static Service Get(string key) { return key == "ecs" ? Ecs : Standard; }
        public static bool IsQuad9Address(string ip) { return Standard.V4.Contains(ip) || Standard.V6.Contains(ip) || Ecs.V4.Contains(ip) || Ecs.V6.Contains(ip); }
    }

    class Adapter
    {
        public string Name, Description, Id;
        public bool UsesIPv6, IsVpn;
        public List<string> Dns = new List<string>();
    }

    enum Verify { Unknown, NotQuad9, Plain, Encrypted }

    // Simple key=value settings in C:\ProgramData\AegisDNS\settings.txt
    static class Settings
    {
        static readonly Dictionary<string, string> v = new Dictionary<string, string>();
        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AegisDNS"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }

        public static void Load()
        {
            v.Clear();
            try
            {
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) v[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch { }
        }
        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, v.Select(kv => kv.Key + "=" + kv.Value).ToArray());
            }
            catch { }
        }
        public static string Get(string k, string def = "") { string s; return v.TryGetValue(k, out s) ? s : def; }
        public static void Set(string k, string val) { v[k] = val; }
        public static void Remove(string k) { v.Remove(k); }
        public static List<string> KeysStarting(string prefix) { return v.Keys.Where(x => x.StartsWith(prefix, StringComparison.Ordinal)).ToList(); }
        public static bool Bool(string k, bool def) { var s = Get(k, def ? "1" : "0"); return s == "1"; }
        public static void SetBool(string k, bool val) { Set(k, val ? "1" : "0"); }

        public static bool WantProtected { get { return Bool("want_protected", false); } set { SetBool("want_protected", value); } }
        public static bool Encrypt { get { return Bool("encrypt", true); } set { SetBool("encrypt", value); } }
        public static bool KeepProtected { get { return Bool("keep_protected", false); } set { SetBool("keep_protected", value); } }
        // Privacy extras (Settings → Privacy). All off unless the user turns them on.
        public static bool RequireEncryption { get { return Bool("require_encryption", false); } set { SetBool("require_encryption", value); } }
        public static bool StopLeaks { get { return Bool("stop_leaks", false); } set { SetBool("stop_leaks", value); } }
        public static bool BrowserDoh { get { return Bool("browser_doh", false); } set { SetBool("browser_doh", value); } }
        public static bool RandomWifi { get { return Bool("random_wifi", false); } set { SetBool("random_wifi", value); } }
        public static bool CountBlocks { get { return Bool("count_blocks", false); } set { SetBool("count_blocks", value); } }
        // Network tab
        public static bool LockDns { get { return Bool("lock_dns", false); } set { SetBool("lock_dns", value); } }
        public static bool HidePublic { get { return Bool("hide_public", false); } set { SetBool("hide_public", value); } }
        public static bool BlockInbound { get { return Bool("block_inbound_public", false); } set { SetBool("block_inbound_public", value); } }
        public static bool NoWpad { get { return Bool("no_wpad", false); } set { SetBool("no_wpad", value); } }
        public static bool NoOpenHotspots { get { return Bool("no_open_hotspots", false); } set { SetBool("no_open_hotspots", value); } }
        public static bool NoMdns { get { return Bool("no_mdns", false); } set { SetBool("no_mdns", value); } }
        public static bool VpnLock { get { return Bool("vpn_lock", false); } set { SetBool("vpn_lock", value); } }
        public static bool NoUpdateSharing { get { return Bool("no_update_sharing", false); } set { SetBool("no_update_sharing", value); } }
        public static Service Svc { get { return Service.Get(Get("service", "standard")); } set { Set("service", value.Key); } }
    }

    static class Net
    {
        static readonly Regex VpnWords = new Regex(@"vpn|tap-windows|wintun|wireguard|openvpn|nordlynx|mullvad|proton|expressvpn|fortinet|anyconnect|globalprotect|zscaler|tailscale|zerotier|hamachi", RegexOptions.IgnoreCase);

        // Names of every wired or Wi-Fi adapter that isn't a VPN, connected or not
        public static List<string> PhysicalAdapterNames()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                 n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet || n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT ||
                                 n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx)
                                && !VpnWords.IsMatch(n.Description + " " + n.Name))
                    .Select(n => n.Name).Distinct().ToList();
            }
            catch { return new List<string>(); }
        }

        public static List<Adapter> FindConnected()
        {
            var list = new List<Adapter>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                IPInterfaceProperties p;
                try { p = ni.GetIPProperties(); } catch { continue; }

                bool v4Gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                bool v6Gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6 && !g.Address.Equals(IPAddress.IPv6Any));
                if (!v4Gw && !v6Gw) continue;

                // Quad9 warns: only use IPv6 DNS when Windows really has a working IPv6 address.
                bool globalV6 = p.UnicastAddresses.Any(u =>
                    u.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                    !u.Address.IsIPv6LinkLocal && !u.Address.IsIPv6SiteLocal && !u.Address.IsIPv6Teredo &&
                    !u.Address.ToString().StartsWith("fd", StringComparison.OrdinalIgnoreCase) &&
                    !u.Address.ToString().StartsWith("fc", StringComparison.OrdinalIgnoreCase));

                var a = new Adapter
                {
                    Name = ni.Name, Description = ni.Description, Id = ni.Id,
                    UsesIPv6 = globalV6 && v6Gw,
                    IsVpn = ni.NetworkInterfaceType == NetworkInterfaceType.Ppp || VpnWords.IsMatch(ni.Description + " " + ni.Name)
                };
                foreach (var d in p.DnsAddresses)
                {
                    if (d.IsIPv6SiteLocal) continue;
                    a.Dns.Add(d.ToString().Split('%')[0]);
                }
                list.Add(a);
            }
            return list;
        }

        public static bool IsQuad9(Adapter a) { return a.Dns.Count > 0 && Service.IsQuad9Address(a.Dns[0]); }

        // ---------- running system tools ----------

        public static string Run(string file, string args, bool throwOnError = true)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var pr = Process.Start(psi))
            {
                string o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd();
                pr.WaitForExit(60000);
                if (throwOnError && pr.ExitCode != 0)
                    throw new Exception((o ?? "").Trim().Length > 0 ? o.Trim() : Path.GetFileName(file) + " failed (code " + pr.ExitCode + ")");
                return o ?? "";
            }
        }

        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }
        static string Netsh(string args) { return Run(Sys("netsh.exe"), args); }

        public static string PowerShell(string script)
        {
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';" + script));
            try { return Run(ps, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, false).Trim(); }
            catch { return ""; }
        }

        // ---------- setting DNS ----------

        static void SetFamily(Adapter a, string fam, string[] servers)
        {
            string n = "\"" + a.Name + "\"";
            if (servers == null || servers.Length == 0)
            {
                Netsh("interface " + fam + " set dnsservers name=" + n + " source=dhcp");
                return;
            }
            Netsh("interface " + fam + " set dnsservers name=" + n + " source=static address=" + servers[0] + " register=primary validate=no");
            for (int i = 1; i < servers.Length; i++)
                Netsh("interface " + fam + " add dnsservers name=" + n + " address=" + servers[i] + " index=" + (i + 1) + " validate=no");
        }

        public static void SetQuad9(Adapter a, Service s)
        {
            SetFamily(a, "ipv4", s.V4);
            if (a.UsesIPv6) SetFamily(a, "ipv6", s.V6);
        }

        public static void FlushCache() { Run(Sys("ipconfig.exe"), "/flushdns", false); }

        // ---------- remembering and restoring the old settings ----------

        static RegistryKey Hklm { get { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default); } }

        static string[] ReadStatic(string tcpipKey, string id)
        {
            try
            {
                using (var k = Hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + tcpipKey + @"\Parameters\Interfaces\" + id))
                {
                    var s = k == null ? null : k.GetValue("NameServer") as string;
                    if (string.IsNullOrWhiteSpace(s)) return new string[0];
                    return s.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                }
            }
            catch { return new string[0]; }
        }

        // Saves what each adapter used before Aegis DNS changed it (only the first time).
        public static void RememberOriginal(Adapter a)
        {
            string key = "orig." + a.Id;
            if (Settings.Get(key + ".v4", null) != null) return;
            var v4 = ReadStatic("Tcpip", a.Id).Where(x => !Service.IsQuad9Address(x)).ToArray();
            var v6 = ReadStatic("Tcpip6", a.Id).Where(x => !Service.IsQuad9Address(x)).ToArray();
            Settings.Set(key + ".v4", v4.Length > 0 ? string.Join(",", v4) : "auto");
            Settings.Set(key + ".v6", v6.Length > 0 ? string.Join(",", v6) : "auto");
        }

        public static string Restore(Adapter a)
        {
            string key = "orig." + a.Id;
            string v4 = Settings.Get(key + ".v4", "auto"), v6 = Settings.Get(key + ".v6", "auto");
            SetFamily(a, "ipv4", v4 == "auto" ? null : v4.Split(','));
            try { SetFamily(a, "ipv6", v6 == "auto" ? null : v6.Split(',')); } catch { }
            Settings.Remove(key + ".v4"); Settings.Remove(key + ".v6");
            return v4 == "auto" ? "automatic" : v4;
        }

        public static void WriteBackupFile(List<Adapter> adapters)
        {
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                var sb = new StringBuilder();
                sb.AppendLine("DNS settings seen " + DateTime.Now);
                foreach (var a in adapters)
                    sb.AppendLine(a.Name + " (" + a.Description + "): " + (a.Dns.Count > 0 ? string.Join(", ", a.Dns) : "automatic"));
                File.WriteAllText(Path.Combine(Settings.Dir, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"), sb.ToString());
            }
            catch { }
        }

        // ---------- encrypted DNS (Windows 11) ----------

        public static bool IsWindows11()
        {
            try
            {
                using (var k = Hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int b;
                    return k != null && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out b) && b >= 22000;
                }
            }
            catch { return false; }
        }

        static string DohBase(string id) { return @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\" + id + @"\DohInterfaceSettings"; }

        public static void EnableEncryption(List<Adapter> adapters, Service s)
        {
            // Make sure Windows knows Quad9's encrypted address for each server
            var sb = new StringBuilder();
            foreach (var ip in s.V4.Concat(s.V6))
                sb.Append("if (Get-DnsClientDohServerAddress -ServerAddress '" + ip + "' -ErrorAction SilentlyContinue) " +
                          "{ Set-DnsClientDohServerAddress -ServerAddress '" + ip + "' -DohTemplate '" + s.Doh + "' -AllowFallbackToUdp $false -AutoUpgrade $true } " +
                          "else { Add-DnsClientDohServerAddress -ServerAddress '" + ip + "' -DohTemplate '" + s.Doh + "' -AllowFallbackToUdp $false -AutoUpgrade $true };");
            PowerShell(sb.ToString());

            // Turn on "DNS over HTTPS: On (automatic template)" for each adapter, as the Settings app does
            foreach (var a in adapters)
            {
                DisableEncryption(a);
                foreach (var ip in s.V4) WriteDohFlag(a.Id, "Doh", ip);
                if (a.UsesIPv6) foreach (var ip in s.V6) WriteDohFlag(a.Id, "Doh6", ip);
            }
        }

        static void WriteDohFlag(string id, string fam, string ip)
        {
            using (var k = Hklm.CreateSubKey(DohBase(id) + @"\" + fam + @"\" + ip))
                k.SetValue("DohFlags", 1L, RegistryValueKind.QWord);
        }

        public static void DisableEncryption(Adapter a)
        {
            try { Hklm.DeleteSubKeyTree(DohBase(a.Id), false); } catch { }
        }

        // ---------- checking it really works ----------

        // Asks Quad9 itself whether this PC's lookups reach it, and how (encrypted or not).
        public static Verify Check()
        {
            string o = PowerShell(
                "Clear-DnsClientCache;" +
                "try { $r = Resolve-DnsName -Name proto.on.quad9.net -Type TXT -DnsOnly -QuickTimeout -ErrorAction Stop;" +
                " ($r | ForEach-Object { [string]$_.NameHost + ' ' + ($_.Strings -join ' ') }) -join ' ' } catch { 'NOTQUAD9' }").ToLowerInvariant();
            if (o.Length == 0) return Verify.Unknown;
            if (o.Contains("notquad9")) return Verify.NotQuad9;
            if (Regex.IsMatch(o, @"\bdoh\b|\bdot\b|\bdoq\b|doh\.|dot\.")) return Verify.Encrypted;
            if (Regex.IsMatch(o, @"\budp\b|\btcp\b|udp\.|tcp\.")) return Verify.Plain;
            return Verify.Plain;
        }

        public static bool SystemLookupWorks()
        {
            try { return Dns.GetHostAddresses("quad9.net").Length > 0; } catch { return false; }
        }

        // ---------- browsers that skip Windows DNS ----------

        public class Warning { public string Title, Fix, ActionText; public Action Act; }

        // Everything worth flagging once Quad9 is on
        public static List<Warning> Warnings()
        {
            var list = BrowserWarnings();
            foreach (var w in new[] { Ipv6PrivacyWarning(), HiddenNetworkWarning(), PcNameWarning() })
                if (w != null) list.Add(w);
            return list;
        }

        // Saved Wi-Fi networks set to "connect even if not broadcasting" make Windows call out
        // their names everywhere. Read from an export of the profiles (no passwords), cached for 10 minutes.
        static Warning hiddenCache; static DateTime hiddenAt = DateTime.MinValue;
        static Warning HiddenNetworkWarning()
        {
            if (DateTime.UtcNow - hiddenAt < TimeSpan.FromMinutes(10)) return hiddenCache;
            hiddenAt = DateTime.UtcNow;
            hiddenCache = null;
            string dir = Path.Combine(Path.GetTempPath(), "aegis-dns-wlan-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                var names = HiddenNetworks(WlanProfiles());
                if (names.Count > 0)
                {
                    var fixNames = names.ToList();
                    hiddenCache = new Warning
                    {
                        Title = names.Count == 1 ? "A saved Wi-Fi network gives away its name" : "Saved Wi-Fi networks give away their names",
                        Fix = "Windows is set to look for " + string.Join(", ", names.Select(x => "“" + x + "”")) + " even when it isn’t broadcasting. " +
                              "So your PC calls out " + (names.Count == 1 ? "that name" : "those names") + " wherever you go, and anyone nearby can see it.\n\n" +
                              "Click “Fix it” to stop it. It's put back as it was when you turn protection off. Only keep it on for a network that really is hidden.",
                        ActionText = "Fix it",
                        Act = () => { Privacy.FixHiddenNetworks(fixNames); hiddenAt = DateTime.MinValue; }
                    };
                }
            }
            catch { }
            finally { try { Directory.Delete(dir, true); } catch { } }
            return hiddenCache;
        }

        // Saved Wi-Fi profiles as XML (no passwords), or an empty list
        public static List<string> WlanProfiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "aegis-dns-wlan-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                Run(Sys("netsh.exe"), "wlan export profile folder=\"" + dir + "\"", false);
                return Directory.GetFiles(dir, "*.xml").Select(f => File.ReadAllText(f)).ToList();
            }
            catch { return new List<string>(); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // Saved networks with no password that Windows joins by itself
        public static List<string> OpenAutoNetworks(IEnumerable<string> profileXml)
        {
            var list = new List<string>();
            foreach (var xml in profileXml)
            {
                if (!Regex.IsMatch(xml, @"<authentication>\s*open\s*</authentication>", RegexOptions.IgnoreCase)) continue;
                if (!Regex.IsMatch(xml, @"<encryption>\s*none\s*</encryption>", RegexOptions.IgnoreCase)) continue;
                if (!Regex.IsMatch(xml, @"<connectionMode>\s*auto\s*</connectionMode>", RegexOptions.IgnoreCase)) continue;
                var m = Regex.Match(xml, @"<name>([^<]*)</name>");
                if (m.Success) list.Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
            }
            return list.Distinct().ToList();
        }

        public static List<string> HiddenNetworks(IEnumerable<string> profileXml)
        {
            var list = new List<string>();
            foreach (var xml in profileXml)
            {
                if (!Regex.IsMatch(xml, @"<nonBroadcast>\s*true\s*</nonBroadcast>", RegexOptions.IgnoreCase)) continue;
                var m = Regex.Match(xml, @"<name>([^<]*)</name>");
                if (m.Success) list.Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
            }
            return list.Distinct().ToList();
        }

        // Windows sends the PC's name to every network. Warn if it contains the user's name.
        static Warning PcNameWarning()
        {
            string pc = Environment.MachineName;
            if (!NameLooksPersonal(pc, Environment.UserName)) return null;
            return new Warning
            {
                Title = "Your PC’s name includes your name",
                Fix = "Windows sends your PC’s name, “" + pc + "”, to every network you join, so anyone running the network can see it.\n\n" +
                      "To change it, go to Settings > System > About > Rename this PC. Pick something general, then restart.\n\n" +
                      "If other devices connect to this PC by name, they’ll need the new name."
            };
        }

        public static bool NameLooksPersonal(string pc, string user)
        {
            if (string.IsNullOrEmpty(pc) || string.IsNullOrEmpty(user)) return false;
            foreach (var part in Regex.Split(user, @"[^A-Za-z]+"))
                if (part.Length >= 3 && pc.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // IPv6 "temporary addresses" change your address regularly. Windows turns them on by default.
        static Warning Ipv6PrivacyWarning()
        {
            try
            {
                if (!FindConnected().Any(a => a.UsesIPv6 && !a.IsVpn)) return null;
                string o = Run(Sys("netsh.exe"), "interface ipv6 show privacy", false);
                if (!Regex.IsMatch(o, @"Use Temporary Addresses\s*:\s*disabled", RegexOptions.IgnoreCase)) return null;
                return new Warning
                {
                    Title = "IPv6 privacy addresses are off",
                    Fix = "Your PC uses the same IPv6 address everywhere, which makes it easier to track. Windows normally changes it regularly, but something has turned this off.\n\n" +
                          "Click “Fix it” to turn it back on. It's put back as it was when you turn protection off.",
                    ActionText = "Fix it",
                    Act = Privacy.FixIpv6Privacy
                };
            }
            catch { return null; }
        }

        public static List<Warning> BrowserWarnings()
        {
            var list = new List<Warning>();
            // When Aegis DNS sets the browsers itself, their own settings no longer apply
            if (Settings.BrowserDoh && Settings.WantProtected) return list;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var chromium = new[]
            {
                new[] { "Chrome", @"Google\Chrome\User Data\Local State", "Settings > Privacy and security > Security > Use secure DNS" },
                new[] { "Edge", @"Microsoft\Edge\User Data\Local State", "Settings > Privacy, search, and services > Security > Use secure DNS" },
                new[] { "Brave", @"BraveSoftware\Brave-Browser\User Data\Local State", "Settings > Privacy and security > Security > Use secure DNS" },
            };
            foreach (var c in chromium)
            {
                try
                {
                    string path = Path.Combine(local, c[1]);
                    if (!File.Exists(path)) continue;
                    string json = File.ReadAllText(path);
                    var block = Regex.Match(json, "\"dns_over_https\"\\s*:\\s*\\{[^}]*\\}");
                    if (!block.Success) continue;
                    string mode = Regex.Match(block.Value, "\"mode\"\\s*:\\s*\"(\\w+)\"").Groups[1].Value;
                    string templates = Regex.Match(block.Value, "\"templates\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
                    if (mode == "secure" && templates.IndexOf("quad9", StringComparison.OrdinalIgnoreCase) < 0)
                        list.Add(new Warning
                        {
                            Title = c[0] + " is using its own secure DNS",
                            Fix = c[0] + " is set to send lookups to a different provider, which skips Quad9's protection.\n\n" +
                                  "To fix it, open " + c[0] + " and go to:\n" + c[2] + "\n\n" +
                                  "Choose \"With your current service provider\", or choose a custom provider and enter:\nhttps://dns.quad9.net/dns-query"
                        });
                }
                catch { }
            }
            try
            {
                string profiles = Path.Combine(roaming, @"Mozilla\Firefox\Profiles");
                if (Directory.Exists(profiles))
                    foreach (var prefs in Directory.GetFiles(profiles, "prefs.js", SearchOption.AllDirectories))
                    {
                        string t = File.ReadAllText(prefs);
                        string mode = Regex.Match(t, "user_pref\\(\"network\\.trr\\.mode\",\\s*(\\d+)\\)").Groups[1].Value;
                        string uri = Regex.Match(t, "user_pref\\(\"network\\.trr\\.uri\",\\s*\"([^\"]*)\"\\)").Groups[1].Value;
                        if ((mode == "2" || mode == "3") && uri.IndexOf("quad9", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            list.Add(new Warning
                            {
                                Title = "Firefox is using its own secure DNS",
                                Fix = "Firefox is set to send lookups to a different provider, which skips Quad9's protection.\n\n" +
                                      "To fix it, open Firefox and go to:\nSettings > Privacy & Security > DNS over HTTPS\n\n" +
                                      "Turn it Off, or choose Custom and enter:\nhttps://dns.quad9.net/dns-query"
                            });
                            break;
                        }
                    }
            }
            catch { }
            return list;
        }

        // ---------- "Keep me protected": a sign-in task that starts the tray app ----------

        const string TaskName = "Aegis DNS";

        public static void InstallStartupTask(string exePath)
        {
            string user = Environment.UserDomainName + "\\" + Environment.UserName;
            string xml =
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>Keeps this PC on Quad9 DNS.</Description></RegistrationInfo>\r\n" +
"  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + Esc(user) + "</UserId><Delay>PT15S</Delay></LogonTrigger></Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>" + Esc(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
"  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
"<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled><Priority>7</Priority></Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>" + Esc(exePath) + "</Command><Arguments>--tray</Arguments></Exec></Actions>\r\n" +
"</Task>\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "aegis-dns-task.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            try { Run(Sys("schtasks.exe"), "/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F"); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static void RemoveStartupTask()
        {
            Run(Sys("schtasks.exe"), "/Delete /TN \"" + TaskName + "\" /F", false);
        }

        static string Esc(string s) { return System.Security.SecurityElement.Escape(s); }
    }

    // Privacy extras. Each value is saved before it's changed and put back exactly
    // when protection is turned off (or the option is turned off).
    static class Privacy
    {
        static RegistryKey Hklm { get { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default); } }

        const string DnsPolicy = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";
        const string NetBt = @"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces\Tcpip_";
        const string FirefoxPolicy = @"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS";
        static readonly string[] ChromiumPolicies =
        {
            @"SOFTWARE\Policies\Google\Chrome",
            @"SOFTWARE\Policies\Microsoft\Edge",
            @"SOFTWARE\Policies\BraveSoftware\Brave",
        };
        const string Reg = "priv.reg|", NewKey = "priv.newkey|", Wifi = "priv.wifi|";

        // Applies the options that are on and undoes the ones that are off. Returns a note for the user, or "".
        static readonly object Gate = new object();

        public static string Apply(List<Adapter> adapters, Service s)
        {
            lock (Gate) return ApplyLocked(adapters, s);
        }

        static string ApplyLocked(List<Adapter> adapters, Service s)
        {
            bool strict = Settings.RequireEncryption;
            string note = "";

            if (Settings.StopLeaks)
            {
                Put(DnsPolicy, "EnableMulticast", 0, RegistryValueKind.DWord);               // LLMNR off
                Put(DnsPolicy, "DisableSmartNameResolution", 1, RegistryValueKind.DWord);    // no lookups to every network at once
                foreach (var a in adapters)
                {
                    Put(NetBt + a.Id, "NetbiosOptions", 2, RegistryValueKind.DWord);          // NetBIOS off
                    NetbiosNow(a.Id, 2);
                }
                TunnelsOff();
            }
            else UndoLeaks();

            if (Settings.NoMdns) Put(Mdns, "EnableMDNS", 0, RegistryValueKind.DWord); else Undo(Mdns, "EnableMDNS");
            if (Settings.NoWpad) WpadOff(); else UndoWpad();
            if (Settings.NoOpenHotspots) OpenHotspotsOff(); else UndoOpenHotspots();
            if (Settings.LockDns) LockDnsOn(adapters, s); else UndoLockDns();
            if (Settings.HidePublic) HidePublicOn(); else UndoHidePublic();
            if (Settings.BlockInbound) BlockInboundOn(); else UndoBlockInbound();
            if (Settings.NoUpdateSharing) Put(DeliveryOpt, "DODownloadMode", 0, RegistryValueKind.DWord); else Undo(DeliveryOpt, "DODownloadMode");
            if (Settings.VpnLock) note += VpnLockOn(s); else { UndoVpnLock(); Settings.Remove("vpnlock.servers"); }

            if (Settings.BrowserDoh)
            {
                foreach (var p in ChromiumPolicies)
                {
                    Put(p, "DnsOverHttpsMode", strict ? "secure" : "automatic", RegistryValueKind.String);
                    Put(p, "DnsOverHttpsTemplates", s.Doh, RegistryValueKind.String);
                }
                Put(FirefoxPolicy, "Enabled", 1, RegistryValueKind.DWord);
                Put(FirefoxPolicy, "ProviderURL", s.Doh, RegistryValueKind.String);
                Put(FirefoxPolicy, "Fallback", strict ? 0 : 1, RegistryValueKind.DWord);
            }
            else UndoBrowsers();

            if (Settings.RandomWifi) note += WifiOn();
            else UndoWifi();

            if (Settings.CountBlocks) Blocks.Start();
            else { Blocks.Stop(); Blocks.Reset(); }

            TidyKeys();
            Settings.Save();
            return note;
        }

        public static void UndoAll()
        {
            lock (Gate)
            {
                UndoLeaks();
                UndoBrowsers();
                UndoWifi();
                Undo(Mdns, "EnableMDNS");
                UndoWpad();
                UndoOpenHotspots();
                UndoLockDns();
                UndoHidePublic();
                UndoBlockInbound();
                UndoIpv6Privacy();
                UndoHidden();
                Undo(DeliveryOpt, "DODownloadMode");
                UndoVpnLock();  // keeps the learned VPN servers for next time
                Blocks.Stop();  // keeps the count, so it carries on next time
                TidyKeys();
                Settings.Save();
            }
        }

        // Called after the network changes: picks a fresh Wi-Fi address between networks
        public static void OnNetworkChanged()
        {
            lock (Gate)
            {
                if (!Settings.WantProtected) return;
                Net.FlushCache();  // so the next network can't see what was looked up on the last one
                if (Settings.RandomWifi) WifiOn();
                if (Settings.VpnLock) VpnLockOn(Settings.Svc);  // learns a newly connected VPN's server
                Settings.Save();
            }
        }

        static void UndoLeaks()
        {
            Undo(DnsPolicy, "EnableMulticast");
            Undo(DnsPolicy, "DisableSmartNameResolution");
            UndoTunnels();
            foreach (var k in Settings.KeysStarting(Reg + NetBt))
            {
                string path = k.Substring(Reg.Length).Split('|')[0];
                Undo(path, "NetbiosOptions");
                int now = 0;
                try { using (var key = Hklm.OpenSubKey(path)) if (key != null) now = Convert.ToInt32(key.GetValue("NetbiosOptions", 0)); } catch { }
                NetbiosNow(path.Substring(NetBt.Length), now);
            }
        }

        static void UndoBrowsers()
        {
            foreach (var p in ChromiumPolicies) { Undo(p, "DnsOverHttpsMode"); Undo(p, "DnsOverHttpsTemplates"); }
            Undo(FirefoxPolicy, "Enabled"); Undo(FirefoxPolicy, "ProviderURL"); Undo(FirefoxPolicy, "Fallback");
        }

        // Makes the NetBIOS change take effect now, not just after a restart
        static void NetbiosNow(string id, int option)
        {
            Net.PowerShell("Get-CimInstance Win32_NetworkAdapterConfiguration -Filter \"SettingID='" + id.Replace("'", "") + "'\" | " +
                           "Invoke-CimMethod -MethodName SetTcpipNetbios -Arguments @{TcpipNetbiosOptions=[uint32]" + option + "} | Out-Null");
        }

        // ---------- registry values, saved before changing ----------
        // Paths are under HKLM, or under the current user when they start with "HKCU\".

        static RegistryKey Root(string path, out string sub)
        {
            if (path.StartsWith(@"HKCU\", StringComparison.Ordinal)) { sub = path.Substring(5); return Registry.CurrentUser; }
            sub = path; return Hklm;
        }
        static RegistryKey OpenKey(string path, bool write = false) { string sub; return Root(path, out sub).OpenSubKey(sub, write); }
        static RegistryKey CreateKey(string path) { string sub; return Root(path, out sub).CreateSubKey(sub); }
        static void DeleteKey(string path) { string sub; Root(path, out sub).DeleteSubKey(sub, false); }

        static string Key(string path, string name) { return Reg + path + "|" + name; }

        static void Remember(string path, string name)
        {
            string k = Key(path, name);
            if (Settings.Get(k, null) != null) return;
            string saved = "none";
            using (var key = OpenKey(path))
            {
                if (key == null) MarkNewKeys(path);
                else
                {
                    object v = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (v != null)
                    {
                        var kind = key.GetValueKind(name);
                        if (kind == RegistryValueKind.DWord) saved = "dword:" + ((int)v).ToString(CultureInfo.InvariantCulture);
                        else if (kind == RegistryValueKind.String) saved = "sz:" + v;
                        else if (kind == RegistryValueKind.Binary) saved = "bin:" + BitConverter.ToString((byte[])v).Replace("-", "");
                        else saved = "keep";  // a type we don't expect: leave it alone
                    }
                }
            }
            Settings.Set(k, saved);
        }

        // Notes every key Aegis DNS is about to create, so they can be removed again if left empty
        static void MarkNewKeys(string path)
        {
            for (string p = path; p.LastIndexOf('\\') > 0; p = p.Substring(0, p.LastIndexOf('\\')))
            {
                using (var key = OpenKey(p)) if (key != null) break;
                if (Settings.Get(NewKey + p, null) == null) Settings.Set(NewKey + p, "1");
            }
        }

        static void Put(string path, string name, object value, RegistryValueKind kind)
        {
            Remember(path, name);
            if (Settings.Get(Key(path, name), "") == "keep") return;
            using (var key = CreateKey(path)) key.SetValue(name, value, kind);
        }

        static void Undo(string path, string name)
        {
            string k = Key(path, name);
            string s = Settings.Get(k, null);
            if (s == null) return;
            try
            {
                using (var key = OpenKey(path, true))
                {
                    if (key != null)
                    {
                        if (s == "none") key.DeleteValue(name, false);
                        else if (s.StartsWith("dword:")) key.SetValue(name, int.Parse(s.Substring(6), CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                        else if (s.StartsWith("sz:")) key.SetValue(name, s.Substring(3), RegistryValueKind.String);
                        else if (s.StartsWith("bin:")) key.SetValue(name, FromHex(s.Substring(4)), RegistryValueKind.Binary);
                    }
                }
            }
            catch { return; }  // keep the backup so it can be tried again
            Settings.Remove(k);
            RemoveIfEmpty(path);
        }

        // Removes keys Aegis DNS created once nothing it changed is left inside them, deepest first.
        // A key someone else has since put things in is kept, and just forgotten.
        static void TidyKeys()
        {
            foreach (var mark in Settings.KeysStarting(NewKey).OrderByDescending(x => x.Length))
            {
                string path = mark.Substring(NewKey.Length);
                if (Settings.KeysStarting(Reg + path + "|").Count > 0 || Settings.KeysStarting(Reg + path + "\\").Count > 0) continue;
                try
                {
                    using (var key = OpenKey(path))
                    {
                        if (key != null && key.ValueCount == 0 && key.SubKeyCount == 0) { key.Close(); DeleteKey(path); }
                    }
                }
                catch { continue; }
                Settings.Remove(mark);
            }
        }

        static byte[] FromHex(string h)
        {
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(h.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }

        static void RemoveIfEmpty(string path)
        {
            while (Settings.Get(NewKey + path, null) != null)
            {
                if (Settings.KeysStarting(Reg + path + "|").Count > 0) return;
                try
                {
                    using (var key = OpenKey(path))
                        if (key != null && (key.ValueCount > 0 || key.SubKeyCount > 0)) return;  // still in use: TidyKeys checks again later
                    DeleteKey(path);
                }
                catch { return; }
                Settings.Remove(NewKey + path);
                int i = path.LastIndexOf('\\');
                if (i <= 0) return;
                path = path.Substring(0, i);
            }
        }

        // ---------- Network tab ----------

        const string Mdns = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters";
        const string V6Transition = @"SOFTWARE\Policies\Microsoft\Windows\TCPIP\v6Transition";
        const string WinHttp = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp";
        const string UserConnections = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings\Connections";
        const string WifiSense = @"SOFTWARE\Microsoft\WcmSvc\wifinetworkmanager\config";
        const string FwGroup = "Aegis DNS";
        const string OpenAuto = "priv.openauto|", FwOff = "priv.fwoff|", FwProfile = "priv.fwprof|";

        // Old IPv6 tunnels (Teredo, 6to4, ISATAP) can send traffic around DNS and VPN settings
        static void TunnelsOff()
        {
            foreach (var n in new[] { "Teredo_State", "6to4_State", "ISATAP_State" }) Put(V6Transition, n, "Disabled", RegistryValueKind.String);
        }
        static void UndoTunnels()
        {
            foreach (var n in new[] { "Teredo_State", "6to4_State", "ISATAP_State" }) Undo(V6Transition, n);
        }

        // Automatic proxy discovery (WPAD), for Windows and for the "Automatically detect settings" switch
        static void WpadOff()
        {
            Put(WinHttp, "DisableWpad", 1, RegistryValueKind.DWord);
            try
            {
                byte[] b;
                using (var k = OpenKey(UserConnections)) b = k == null ? null : k.GetValue("DefaultConnectionSettings") as byte[];
                if (b != null && b.Length > 8 && (b[8] & 0x08) != 0)
                {
                    var nb = (byte[])b.Clone();
                    nb[8] = (byte)(nb[8] & ~0x08);
                    nb[4] = (byte)(nb[4] + 1);  // Windows' change counter
                    Put(UserConnections, "DefaultConnectionSettings", nb, RegistryValueKind.Binary);
                }
            }
            catch { }
        }
        static void UndoWpad()
        {
            Undo(WinHttp, "DisableWpad");
            Undo(UserConnections, "DefaultConnectionSettings");
        }

        // Stops Windows joining open hotspots by itself, including saved ones with no password
        static void OpenHotspotsOff()
        {
            Put(WifiSense, "AutoConnectAllowedOEM", 0, RegistryValueKind.DWord);
            foreach (var name in Net.OpenAutoNetworks(Net.WlanProfiles()))
            {
                if (name.IndexOf('"') >= 0 || Settings.Get(OpenAuto + name, null) != null) continue;
                Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan set profileparameter name=\"" + name + "\" connectionmode=manual", false);
                Settings.Set(OpenAuto + name, "auto");
            }
        }
        static void UndoOpenHotspots()
        {
            Undo(WifiSense, "AutoConnectAllowedOEM");
            foreach (var k in Settings.KeysStarting(OpenAuto))
            {
                try { Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan set profileparameter name=\"" + k.Substring(OpenAuto.Length) + "\" connectionmode=auto", false); } catch { }
                Settings.Remove(k);
            }
        }

        // Windows Firewall rules that block plain DNS (53) and DNS over TLS (853) to anything but Quad9,
        // only on the connections Aegis DNS set, so a VPN's own DNS isn't affected
        static void LockDnsOn(List<Adapter> adapters, Service s)
        {
            UndoLockDns();
            var aliases = adapters.Where(a => !a.IsVpn).Select(a => "'" + a.Name.Replace("'", "''") + "'").ToList();
            if (aliases.Count == 0) return;
            string remote = string.Join(",", OtherAddresses(s).Select(r => "'" + r + "'"));
            string common = " -Group '" + FwGroup + "' -Direction Outbound -Action Block -RemotePort 53,853 -RemoteAddress " + remote +
                            " -InterfaceAlias " + string.Join(",", aliases) + " | Out-Null;";
            Net.PowerShell(
                "New-NetFirewallRule -Name 'AegisDNS-Lock-UDP' -DisplayName 'Aegis DNS: only Quad9 for DNS (UDP)' -Protocol UDP" + common +
                "New-NetFirewallRule -Name 'AegisDNS-Lock-TCP' -DisplayName 'Aegis DNS: only Quad9 for DNS (TCP)' -Protocol TCP" + common);
            Settings.Set("priv.fwlock", "1");
        }
        static void UndoLockDns()
        {
            if (Settings.Get("priv.fwlock", null) == null) return;
            Net.PowerShell("Remove-NetFirewallRule -Group '" + FwGroup + "' -ErrorAction SilentlyContinue");
            Settings.Remove("priv.fwlock");
        }

        // Every address except the Quad9 servers in use, as firewall ranges
        public static List<string> OtherAddresses(Service s)
        {
            return Except(s.V4.Concat(s.V6));
        }

        // Every address except the given addresses and CIDR blocks (e.g. "10.0.0.0/8"), as ranges
        public static List<string> Except(IEnumerable<string> keep)
        {
            var list = new List<string>();
            var blocks = keep.Select(Block).Where(b => b != null).ToList();
            foreach (int len in new[] { 4, 16 })
            {
                var fam = blocks.Where(b => b[0].Length == len).OrderBy(b => b[0], ByteOrder.Instance).ToList();
                byte[] from = new byte[len];
                bool more = true;
                foreach (var b in fam)
                {
                    if (ByteOrder.Instance.Compare(from, b[0]) < 0) list.Add(new IPAddress(from) + "-" + new IPAddress(Step(b[0], -1)));
                    if (b[1].All(x => x == 0xFF)) { more = false; break; }
                    var next = Step(b[1], 1);
                    if (ByteOrder.Instance.Compare(next, from) > 0) from = next;
                }
                if (more) list.Add(new IPAddress(from) + "-" + new IPAddress(Enumerable.Repeat((byte)0xFF, len).ToArray()));
            }
            return list;
        }

        // An address or CIDR block as {first, last}, or null
        static byte[][] Block(string text)
        {
            string[] p = text.Split('/');
            IPAddress ip;
            if (!IPAddress.TryParse(p[0], out ip)) return null;
            var first = ip.GetAddressBytes();
            int bits = first.Length * 8;
            if (p.Length == 2 && (!int.TryParse(p[1], out bits) || bits < 0 || bits > first.Length * 8)) return null;
            var last = (byte[])first.Clone();
            for (int i = 0; i < first.Length; i++)
            {
                int keepBits = Math.Max(0, Math.Min(8, bits - i * 8));
                byte mask = (byte)(keepBits == 0 ? 0 : 0xFF << (8 - keepBits));
                first[i] = (byte)(first[i] & mask);
                last[i] = (byte)(first[i] | ~mask);
            }
            return new[] { first, last };
        }

        // ---------- block the internet if the VPN drops ----------
        // While the VPN is connected, its server addresses are learned. A firewall rule then blocks
        // everything on the normal (non-VPN) connections except those servers, the local network and
        // Quad9, so if the VPN drops nothing leaks out, and the VPN can still reconnect.

        const string VpnGroup = "Aegis DNS VPN";
        static readonly string[] LocalBlocks =
        {
            "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/4", "255.255.255.255",
            "fe80::/10", "fc00::/7", "ff00::/8",
        };

        static string VpnLockOn(Service s)
        {
            LearnVpnServers();
            var servers = Settings.Get("vpnlock.servers", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (servers.Count == 0) return " To use “Block internet if the VPN drops”, connect your VPN once so Aegis DNS can learn its server.";
            var aliases = Net.PhysicalAdapterNames().Select(a => "'" + a.Replace("'", "''") + "'").ToList();
            if (aliases.Count == 0) return "";
            var ranges = Except(servers.Concat(LocalBlocks).Concat(s.V4).Concat(s.V6));
            Net.PowerShell(
                "Remove-NetFirewallRule -Group '" + VpnGroup + "' -ErrorAction SilentlyContinue;" +
                "New-NetFirewallRule -Name 'AegisDNS-VPN-Lock' -DisplayName 'Aegis DNS: block the internet if the VPN drops' -Group '" + VpnGroup + "'" +
                " -Direction Outbound -Action Block -RemoteAddress " + string.Join(",", ranges.Select(r => "'" + r + "'")) +
                " -InterfaceAlias " + string.Join(",", aliases) + " | Out-Null");
            Settings.Set("priv.vpnlock", "1");
            return "";
        }

        static void UndoVpnLock()
        {
            if (Settings.Get("priv.vpnlock", null) == null) return;
            Net.PowerShell("Remove-NetFirewallRule -Group '" + VpnGroup + "' -ErrorAction SilentlyContinue");
            Settings.Remove("priv.vpnlock");
        }

        // Adds the servers of any connected VPN to the remembered list
        static void LearnVpnServers()
        {
            var found = new List<string>();
            var physical = new HashSet<string>(Net.PhysicalAdapterNames(), StringComparer.OrdinalIgnoreCase);
            if (Net.FindConnected().Any(a => a.IsVpn))
            {
                // Most VPNs add a route to their server through the normal connection
                string o = Net.PowerShell("Get-NetRoute -ErrorAction SilentlyContinue | Where-Object { $_.DestinationPrefix -match '/(32|128)$' } | " +
                                          "ForEach-Object { $_.DestinationPrefix + '|' + $_.NextHop + '|' + $_.InterfaceAlias }");
                found.AddRange(VpnRoutes(o, physical));
            }
            // WireGuard binds to the normal connection instead, but can list its servers
            string wg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WireGuard\wg.exe");
            if (File.Exists(wg))
            {
                try { found.AddRange(WireGuardEndpoints(Net.Run(wg, "show all endpoints", false))); } catch { }
            }
            var known = Settings.Get("vpnlock.servers", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var ip in found) if (!known.Contains(ip)) known.Add(ip);
            if (known.Count > 0) Settings.Set("vpnlock.servers", string.Join(",", known.Take(64)));
        }

        // Single-address routes through a gateway on a normal connection, to a public address
        public static List<string> VpnRoutes(string routeLines, ICollection<string> physical)
        {
            var list = new List<string>();
            foreach (var line in routeLines.Split('\n'))
            {
                var p = line.Trim().Split('|');
                if (p.Length != 3 || !physical.Contains(p[2].Trim())) continue;
                string hop = p[1].Trim();
                if (hop == "0.0.0.0" || hop == "::" || hop.Length == 0) continue;
                IPAddress ip;
                if (!IPAddress.TryParse(p[0].Split('/')[0], out ip) || !IsPublic(ip)) continue;
                list.Add(ip.ToString());
            }
            return list.Distinct().ToList();
        }

        // "tunnel <tab> key <tab> 1.2.3.4:51820" or "[2001:db8::1]:51820"
        public static List<string> WireGuardEndpoints(string output)
        {
            var list = new List<string>();
            foreach (var line in output.Split('\n'))
            {
                var p = line.Trim().Split('\t');
                if (p.Length < 3) continue;
                string ep = p[p.Length - 1].Trim();
                string host = ep.StartsWith("[") ? ep.Substring(1, Math.Max(0, ep.IndexOf(']') - 1)) : ep.Contains(":") ? ep.Substring(0, ep.LastIndexOf(':')) : ep;
                IPAddress ip;
                if (IPAddress.TryParse(host, out ip) && IsPublic(ip)) list.Add(ip.ToString());
            }
            return list.Distinct().ToList();
        }

        static bool IsPublic(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal) return false;
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
                return !(b[0] == 10 || b[0] == 0 || b[0] >= 224 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                         (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127));
            return (b[0] & 0xFE) != 0xFC;
        }

        // ---------- hidden networks ----------
        const string Hidden = "priv.hidden|";

        public static void FixHiddenNetworks(List<string> names)
        {
            lock (Gate)
            {
                foreach (var name in names)
                {
                    if (name.IndexOf('"') >= 0) continue;
                    Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan set profileparameter name=\"" + name + "\" nonBroadcast=no", false);
                    if (Settings.Get(Hidden + name, null) == null) Settings.Set(Hidden + name, "yes");
                }
                Settings.Save();
            }
        }
        static void UndoHidden()
        {
            foreach (var k in Settings.KeysStarting(Hidden))
            {
                try { Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan set profileparameter name=\"" + k.Substring(Hidden.Length) + "\" nonBroadcast=yes", false); } catch { }
                Settings.Remove(k);
            }
        }

        // ---------- Windows Update sharing ----------
        const string DeliveryOpt = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";

        // ---------- network history ----------
        const string NetList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList";

        // Removes Windows' records of networks you've joined, except the ones you're on now.
        // Returns how many were removed. This can't be undone, so the app asks first.
        public static int ClearNetworkHistory(ICollection<string> keepNames)
        {
            int removed = 0;
            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var profiles = Hklm.OpenSubKey(NetList + @"\Profiles", true))
            {
                if (profiles == null) return 0;
                foreach (var guid in profiles.GetSubKeyNames())
                {
                    string name;
                    using (var k = profiles.OpenSubKey(guid)) name = k == null ? null : k.GetValue("ProfileName") as string;
                    if (name != null && keepNames.Contains(name)) continue;
                    try { profiles.DeleteSubKeyTree(guid); gone.Add(guid); removed++; } catch { }
                }
            }
            foreach (var kind in new[] { "Managed", "Unmanaged" })
            {
                using (var sigs = Hklm.OpenSubKey(NetList + @"\Signatures\" + kind, true))
                {
                    if (sigs == null) continue;
                    foreach (var sig in sigs.GetSubKeyNames())
                    {
                        string guid;
                        using (var k = sigs.OpenSubKey(sig)) guid = k == null ? null : k.GetValue("ProfileGuid") as string;
                        if (guid != null && gone.Contains(guid)) { try { sigs.DeleteSubKeyTree(sig); } catch { } }
                    }
                }
            }
            return removed;
        }

        public static int ClearNetworkHistory()
        {
            var keep = new HashSet<string>(Net.PowerShell("Get-NetConnectionProfile -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }")
                .Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0), StringComparer.OrdinalIgnoreCase);
            return ClearNetworkHistory(keep);
        }

        static byte[] Step(byte[] ip, int d)
        {
            var b = (byte[])ip.Clone();
            for (int i = b.Length - 1; i >= 0; i--)
            {
                int v = b[i] + d;
                b[i] = (byte)(v & 0xFF);
                if (v >= 0 && v <= 0xFF) break;
            }
            return b;
        }
        class ByteOrder : IComparer<byte[]>
        {
            public static readonly ByteOrder Instance = new ByteOrder();
            public int Compare(byte[] a, byte[] b)
            {
                for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
                return 0;
            }
        }

        // Network discovery and file and printer sharing off for Public networks only
        // (the firewall rule groups are named by resource IDs, so this works in any language)
        static void HidePublicOn()
        {
            string o = Net.PowerShell(
                "Get-NetFirewallRule -Group '@FirewallAPI.dll,-32752','@FirewallAPI.dll,-28502' -ErrorAction SilentlyContinue | " +
                "Where-Object { $_.Enabled -eq 'True' -and ($_.Profile -band 4) } | ForEach-Object { $_.Name + '|' + [int]$_.Profile }");
            var cmds = new List<string>();
            foreach (var line in o.Split('\n'))
            {
                var p = line.Trim().Split('|');
                int prof;
                if (p.Length != 2 || p[0].Length == 0 || p[0].IndexOf('\'') >= 0 || !int.TryParse(p[1], out prof)) continue;
                if (prof == 0 || prof == 4 || (prof & 2) == 0)
                {
                    // Public only (or Public and Domain): turn the rule off
                    cmds.Add("Disable-NetFirewallRule -Name '" + p[0] + "'");
                    Settings.Set(FwOff + p[0], "1");
                }
                else
                {
                    // Shared with Private: take Public out of the rule, keep the rest
                    cmds.Add("Set-NetFirewallRule -Name '" + p[0] + "' -Profile " + (prof & ~4));
                    Settings.Set(FwProfile + p[0], prof.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (cmds.Count > 0) Net.PowerShell(string.Join(";", cmds));
        }
        static void UndoHidePublic()
        {
            var cmds = new List<string>();
            foreach (var k in Settings.KeysStarting(FwOff)) { cmds.Add("Enable-NetFirewallRule -Name '" + k.Substring(FwOff.Length) + "'"); Settings.Remove(k); }
            foreach (var k in Settings.KeysStarting(FwProfile)) { cmds.Add("Set-NetFirewallRule -Name '" + k.Substring(FwProfile.Length) + "' -Profile " + Settings.Get(k, "7")); Settings.Remove(k); }
            if (cmds.Count > 0) Net.PowerShell(string.Join(";", cmds));
        }

        // "Block all incoming connections" on Public networks
        static void BlockInboundOn()
        {
            if (Settings.Get("priv.pubinbound", null) != null) return;
            string o = Net.PowerShell("(Get-NetFirewallProfile -Name Public).AllowInboundRules").Trim();
            if (o != "True" && o != "False" && o != "NotConfigured") return;  // can't read it, so don't change it
            Settings.Set("priv.pubinbound", o);
            Net.PowerShell("Set-NetFirewallProfile -Name Public -AllowInboundRules False");
        }
        static void UndoBlockInbound()
        {
            string o = Settings.Get("priv.pubinbound", null);
            if (o == null) return;
            Net.PowerShell("Set-NetFirewallProfile -Name Public -AllowInboundRules " + o);
            Settings.Remove("priv.pubinbound");
        }

        // IPv6 privacy addresses back on (from the warning's "Fix it" button)
        public static void FixIpv6Privacy()
        {
            lock (Gate)
            {
                if (Settings.Get("priv.ipv6priv", null) == null) Settings.Set("priv.ipv6priv", "disabled");
                Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "interface ipv6 set privacy state=enabled", false);
                Settings.Save();
            }
        }
        static void UndoIpv6Privacy()
        {
            if (Settings.Get("priv.ipv6priv", null) == null) return;
            try { Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "interface ipv6 set privacy state=disabled", false); } catch { }
            Settings.Remove("priv.ipv6priv");
        }

        // ---------- random Wi-Fi hardware addresses ----------
        // First choice: Windows' own "random hardware addresses". If the adapter doesn't support
        // that, Aegis DNS sets a random address through the Wi-Fi driver ("Network Address"),
        // and picks a new one between networks, when Wi-Fi isn't connected.

        const string MacAddr = "priv.mac|", MacUsed = "priv.macused|", MacFail = "priv.macfail|";
        const string NetClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        static List<NetworkInterface> WifiAdapters()
        {
            try { return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211).ToList(); }
            catch { return new List<NetworkInterface>(); }
        }

        // "on", "off", or null if Windows didn't say (then Aegis DNS leaves it alone)
        static string WifiState(string name)
        {
            string o;
            try { o = Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan show randomization", false); }
            catch { return null; }
            foreach (var line in o.Split('\n'))
            {
                if (line.IndexOf("\"" + name + "\"", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (Regex.IsMatch(line, @"\bdisabled\b", RegexOptions.IgnoreCase)) return "off";
                if (Regex.IsMatch(line, @"\benabled\b", RegexOptions.IgnoreCase)) return "on";
            }
            return null;
        }

        static void SetWifi(string name, bool on)
        {
            try { Net.Run(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan set randomization enabled=" + (on ? "yes" : "no") + " interface=\"" + name + "\"", false); }
            catch { }
        }

        // Returns a note for the user, or "".
        static string WifiOn()
        {
            var notes = new List<string>();
            foreach (var ni in WifiAdapters())
            {
                string name = ni.Name;
                if (Settings.Get(Wifi + name, null) == null && Settings.Get(MacAddr + ni.Id, null) == null)
                {
                    string state = WifiState(name);
                    if (state == "on") continue;  // Windows already does it
                    if (state == "off")
                    {
                        SetWifi(name, true);
                        if (WifiState(name) == "on") { Settings.Set(Wifi + name, "off"); continue; }
                    }
                }
                else if (Settings.Get(Wifi + name, null) != null) continue;  // turned on by Aegis DNS before

                // Windows can't do it on this adapter: use the driver instead
                string n = DriverAddress(ni);
                if (n.Length > 0) notes.Add(n);
            }
            return notes.Count > 0 ? " " + notes[0] : "";
        }

        static string DriverAddress(NetworkInterface ni)
        {
            string id = ni.Id;
            if (Settings.Get(MacFail + id, null) != null) return "This Wi-Fi adapter can’t use a random address.";
            string cls = FindClassKey(id);
            if (cls == null || !DriverSupportsAddress(cls)) return "This Wi-Fi adapter can’t use a random address.";

            bool connected = ni.OperationalStatus == OperationalStatus.Up;
            bool have = Settings.Get(MacAddr + id, null) != null;
            if (have && connected) { Settings.Set(MacUsed + id, "1"); return ""; }           // in use on this network: keep it
            if (have && Settings.Get(MacUsed + id, null) == null) return "";              // not used on any network yet

            // Pick and apply a new address
            string mac = RandomMac();
            Put(cls, "NetworkAddress", mac, RegistryValueKind.String);
            RestartAdapter(ni.Name);
            if (WaitForAddress(id, mac))
            {
                Settings.Set(MacAddr + id, mac);
                Settings.Remove(MacUsed + id);
                return "";
            }
            // The driver ignored it: put the real address back and don't try again
            Undo(cls, "NetworkAddress");
            RestartAdapter(ni.Name);
            Settings.Remove(MacAddr + id); Settings.Remove(MacUsed + id);
            Settings.Set(MacFail + id, "1");
            return "This Wi-Fi adapter can’t use a random address.";
        }

        static void UndoWifi()
        {
            foreach (var k in Settings.KeysStarting(Wifi))
            {
                SetWifi(k.Substring(Wifi.Length), false);
                Settings.Remove(k);
            }
            foreach (var k in Settings.KeysStarting(MacAddr))
            {
                string id = k.Substring(MacAddr.Length);
                string cls = FindClassKey(id);
                if (cls != null) Undo(cls, "NetworkAddress");
                var ni = WifiAdapters().FirstOrDefault(n => n.Id == id);
                if (ni != null) RestartAdapter(ni.Name);
                Settings.Remove(k); Settings.Remove(MacUsed + id);
            }
            foreach (var k in Settings.KeysStarting(MacFail)) Settings.Remove(k);  // try again next time it's turned on
        }

        // The driver's settings key for an adapter, found by its GUID
        public static string FindClassKey(string id)
        {
            try
            {
                using (var cls = Hklm.OpenSubKey(NetClass))
                {
                    if (cls == null) return null;
                    foreach (var sub in cls.GetSubKeyNames())
                    {
                        try
                        {
                            using (var k = cls.OpenSubKey(sub))
                                if (k != null && string.Equals(k.GetValue("NetCfgInstanceId") as string, id, StringComparison.OrdinalIgnoreCase))
                                    return NetClass + "\\" + sub;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return null;
        }

        static bool DriverSupportsAddress(string cls)
        {
            try { using (var k = Hklm.OpenSubKey(cls + @"\Ndi\Params\NetworkAddress")) return k != null; }
            catch { return false; }
        }

        // A random "locally administered" unicast address, e.g. 0A1B2C3D4E5F. Many Wi-Fi drivers
        // only accept these (second hex digit 2, 6, A or E).
        public static string RandomMac()
        {
            var b = new byte[6];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider()) rng.GetBytes(b);
            b[0] = (byte)((b[0] & 0xFC) | 0x02);
            return string.Concat(b.Select(x => x.ToString("X2")));
        }

        static void RestartAdapter(string name)
        {
            Net.PowerShell("Restart-NetAdapter -Name '" + name.Replace("'", "''") + "' -Confirm:$false");
        }

        static bool WaitForAddress(string id, string mac)
        {
            for (int i = 0; i < 30; i++)
            {
                try
                {
                    var ni = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == id);
                    if (ni != null && string.Equals(ni.GetPhysicalAddress().ToString(), mac, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                System.Threading.Thread.Sleep(500);
            }
            return false;
        }
    }

    // Counts lookups Quad9 blocked. Windows' DNS Client log (turned on only while counting)
    // lists lookups that failed with "name doesn't exist". Each name is then asked of Quad9
    // over encrypted DNS: Quad9 answers a block with NXDOMAIN and an empty AUTHORITY section,
    // and a name that really doesn't exist with one authority record.
    static class Blocks
    {
        const string Log = "Microsoft-Windows-DNS-Client/Operational";
        const long LogSize = 8 * 1024 * 1024;
        static readonly object Gate = new object();
        static readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>();

        public static int Count { get { int n; return int.TryParse(Settings.Get("blocks.count", "0"), out n) ? n : 0; } }
        public static DateTime Since
        {
            get { DateTime d; return DateTime.TryParse(Settings.Get("blocks.since", ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d) ? d : DateTime.Now; }
        }
        public static List<string> Recent { get { return Settings.Get("blocks.recent", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList(); } }

        public static void Reset()
        {
            Settings.Remove("blocks.count");
            Settings.Remove("blocks.recent");
            Settings.Remove("blocks.since");
            lock (seen) seen.Clear();
        }

        static string Wevtutil(string args) { return Net.Run(Path.Combine(Environment.SystemDirectory, "wevtutil.exe"), args, false); }

        // Turns the log on, after saving how it was
        public static void Start()
        {
            if (Settings.Get("priv.dnslog", null) == null)
            {
                string o = Wevtutil("gl " + Log);
                var en = Regex.Match(o, @"enabled:\s*(true|false)", RegexOptions.IgnoreCase);
                var ms = Regex.Match(o, @"maxSize:\s*(\d+)", RegexOptions.IgnoreCase);
                if (!en.Success || !ms.Success) return;  // can't read it, so don't change it
                Settings.Set("priv.dnslog", en.Groups[1].Value.ToLowerInvariant() + "|" + ms.Groups[1].Value);
                long size = long.Parse(ms.Groups[1].Value, CultureInfo.InvariantCulture);
                Wevtutil("sl " + Log + " /e:true" + (size < LogSize ? " /ms:" + LogSize.ToString(CultureInfo.InvariantCulture) : ""));
            }
            if (Settings.Get("blocks.since", null) == null) Settings.Set("blocks.since", DateTime.Now.ToString("o", CultureInfo.InvariantCulture));
            if (Settings.Get("blocks.last", null) == null) Settings.Set("blocks.last", NewestRecord().ToString(CultureInfo.InvariantCulture));
        }

        // Puts the log back exactly as it was
        public static void Stop()
        {
            string saved = Settings.Get("priv.dnslog", null);
            if (saved != null)
            {
                var p = saved.Split('|');
                Wevtutil("sl " + Log + " /e:" + p[0] + " /ms:" + p[1]);
                Settings.Remove("priv.dnslog");
            }
            Settings.Remove("blocks.last");
        }

        static long NewestRecord()
        {
            try
            {
                var q = new System.Diagnostics.Eventing.Reader.EventLogQuery(Log, System.Diagnostics.Eventing.Reader.PathType.LogName) { ReverseDirection = true };
                using (var r = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
                using (var e = r.ReadEvent()) return e != null && e.RecordId.HasValue ? e.RecordId.Value : 0;
            }
            catch { return 0; }
        }

        // Reads new failed lookups and counts the ones Quad9 blocked. Returns true if the count changed.
        public static bool Poll(Service s)
        {
            if (!Settings.CountBlocks || !Settings.WantProtected || Settings.Get("blocks.last", null) == null) return false;
            lock (Gate)
            {
                long last;
                long.TryParse(Settings.Get("blocks.last", "0"), out last);
                if (NewestRecord() < last) last = 0;  // the log was cleared

                var names = new HashSet<string>();
                try
                {
                    var q = new System.Diagnostics.Eventing.Reader.EventLogQuery(Log, System.Diagnostics.Eventing.Reader.PathType.LogName,
                        "*[System[(EventID=3008) and (EventRecordID>" + last.ToString(CultureInfo.InvariantCulture) + ")]]");
                    using (var r = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
                    {
                        for (int i = 0; i < 20000; i++)
                        {
                            using (var e = r.ReadEvent())
                            {
                                if (e == null) break;
                                if (e.RecordId.HasValue) last = Math.Max(last, e.RecordId.Value);
                                string name = FailedName(e.ToXml());
                                if (name != null) names.Add(name);
                            }
                        }
                    }
                }
                catch { return false; }
                Settings.Set("blocks.last", last.ToString(CultureInfo.InvariantCulture));

                int added = 0;
                var recent = Recent;
                foreach (var name in names.Take(60))
                {
                    lock (seen)
                    {
                        DateTime t;
                        if (seen.TryGetValue(name, out t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(30)) continue;
                        seen[name] = DateTime.UtcNow;
                    }
                    if (!IsBlocked(name, s.Doh)) continue;
                    added++;
                    recent.Remove(name);
                    recent.Insert(0, name);
                }
                if (added > 0)
                {
                    Settings.Set("blocks.count", (Count + added).ToString(CultureInfo.InvariantCulture));
                    Settings.Set("blocks.recent", string.Join("|", recent.Take(5)));
                }
                Settings.Save();
                return added > 0;
            }
        }

        // The name from a DNS Client 3008 event that failed with "name doesn't exist" (9003), or null
        public static string FailedName(string xml)
        {
            var status = Regex.Match(xml, @"<Data Name=['""]QueryStatus['""]>(\d+)</Data>");
            if (!status.Success || status.Groups[1].Value != "9003") return null;
            var m = Regex.Match(xml, @"<Data Name=['""]QueryName['""]>([^<]+)</Data>");
            if (!m.Success) return null;
            string name = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim().TrimEnd('.').ToLowerInvariant();
            return Worth(name) ? name : null;
        }

        // Skips local names that never go to Quad9 as real lookups
        static readonly string[] LocalEndings = { ".local", ".lan", ".home", ".internal", ".localdomain", ".corp", ".arpa", ".localhost", ".test", ".invalid" };
        public static bool Worth(string name)
        {
            if (name.Length == 0 || name.Length > 253 || name.IndexOf('.') < 0) return false;
            if (!Regex.IsMatch(name, @"^[a-z0-9_-]{1,63}(\.[a-z0-9_-]{1,63})+$")) return false;
            foreach (var end in LocalEndings) if (name.EndsWith(end, StringComparison.Ordinal)) return false;
            if (name.StartsWith("wpad.", StringComparison.Ordinal)) return false;
            return true;
        }

        // Asks Quad9 (over DNS over HTTPS) whether it blocks this name
        static bool IsBlocked(string name, string doh)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;  // TLS 1.2
                byte[] query = BuildQuery(name);
                string b64 = Convert.ToBase64String(query).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                var req = (HttpWebRequest)WebRequest.Create(doh + "?dns=" + b64);
                req.Accept = "application/dns-message";
                req.Timeout = 6000; req.ReadWriteTimeout = 6000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var st = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    return IsBlockResponse(ms.ToArray());
                }
            }
            catch { return false; }
        }

        public static byte[] BuildQuery(string name)
        {
            var b = new List<byte> { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1 };  // id 0 (RFC 8484), RD, 1 question, 1 additional
            foreach (var label in name.Split('.'))
            {
                var bytes = Encoding.ASCII.GetBytes(label);
                b.Add((byte)bytes.Length); b.AddRange(bytes);
            }
            b.AddRange(new byte[] { 0, 0, 1, 0, 1 });                       // root, type A, class IN
            b.AddRange(new byte[] { 0, 0, 41, 4, 208, 0, 0, 0, 0, 0, 0 });  // OPT: 1232-byte UDP size, so Quad9 can add extended errors
            return b.ToArray();
        }

        // A Quad9 block: NXDOMAIN, no answers, no authority records, and not the "Synthesized"
        // extended error (29) Quad9 uses for private names it answers itself.
        public static bool IsBlockResponse(byte[] r)
        {
            if (r == null || r.Length < 12) return false;
            if ((r[2] & 0x80) == 0 || (r[3] & 0x0F) != 3) return false;
            int qd = r[4] << 8 | r[5], an = r[6] << 8 | r[7], ns = r[8] << 8 | r[9], ar = r[10] << 8 | r[11];
            if (an != 0 || ns != 0) return false;
            int i = 12;
            for (int q = 0; q < qd; q++) { i = SkipName(r, i); i += 4; }
            for (int a = 0; a < ar && i + 10 <= r.Length; a++)
            {
                i = SkipName(r, i);
                if (i + 10 > r.Length) break;
                int type = r[i] << 8 | r[i + 1];
                int len = r[i + 8] << 8 | r[i + 9];
                int rd = i + 10;
                if (type == 41)
                    for (int o = rd; o + 4 <= rd + len && o + 4 <= r.Length; )
                    {
                        int code = r[o] << 8 | r[o + 1], olen = r[o + 2] << 8 | r[o + 3];
                        if (code == 15 && olen >= 2 && o + 6 <= r.Length && (r[o + 4] << 8 | r[o + 5]) == 29) return false;
                        o += 4 + olen;
                    }
                i = rd + len;
            }
            return true;
        }

        static int SkipName(byte[] r, int i)
        {
            while (i < r.Length)
            {
                int l = r[i];
                if (l == 0) return i + 1;
                if ((l & 0xC0) == 0xC0) return i + 2;
                i += l + 1;
            }
            return i;
        }
    }
}
