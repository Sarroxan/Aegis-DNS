// Aegis DNS - network, settings and system logic.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        public static bool Bool(string k, bool def) { var s = Get(k, def ? "1" : "0"); return s == "1"; }
        public static void SetBool(string k, bool val) { Set(k, val ? "1" : "0"); }

        public static bool WantProtected { get { return Bool("want_protected", false); } set { SetBool("want_protected", value); } }
        public static bool Encrypt { get { return Bool("encrypt", true); } set { SetBool("encrypt", value); } }
        public static bool KeepProtected { get { return Bool("keep_protected", false); } set { SetBool("keep_protected", value); } }
        public static Service Svc { get { return Service.Get(Get("service", "standard")); } set { Set("service", value.Key); } }
    }

    static class Net
    {
        static readonly Regex VpnWords = new Regex(@"vpn|tap-windows|wintun|wireguard|openvpn|nordlynx|mullvad|proton|expressvpn|fortinet|anyconnect|globalprotect|zscaler|tailscale|zerotier|hamachi", RegexOptions.IgnoreCase);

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

        public class Warning { public string Title, Fix; }

        public static List<Warning> BrowserWarnings()
        {
            var list = new List<Warning>();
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
}
