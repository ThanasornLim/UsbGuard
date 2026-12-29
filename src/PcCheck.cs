// ตรวจเครื่องหา "ตัวน่ารำคาญ": adware, browser hijacker, startup/task แปลกๆ, miner
// ทำงานเฉพาะตอนกดปุ่ม ไม่สแกนตลอดเวลา -> ไม่หนักเครื่อง
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace UsbGuard
{
    class CheckReport
    {
        public List<string> Fixed = new List<string>();     // แก้ให้แล้ว
        public List<string> Apps = new List<string>();      // โปรแกรมน่ารำคาญที่ติดตั้งอยู่ (ให้ผู้ใช้ถอนเอง)
        public List<string> Failed = new List<string>();    // ทำไม่สำเร็จ ต้องทำเอง
    }

    // ปุ่ม "ยกเลิก" ตั้งค่านี้ งานที่ทำอยู่จะหยุดที่จุดตรวจถัดไป
    static class Cancel { public static volatile bool Requested; }

    class PcCheck
    {
        readonly Action<string> log;
        public PcCheck(Action<string> log) { this.log = log; }
        public bool PortableMode;   // เครื่องคนอื่น: ไม่เปลี่ยนการตั้งค่า Defender และไม่แตะโปรแกรมความปลอดภัย
        CheckReport report;

        // อยู่ในรายชื่อน่ารำคาญ แต่เป็นโปรแกรมความปลอดภัย: แจ้งให้ถอนเองเท่านั้น
        static readonly string[] SecurityNames = { "360 total security", "tencent pc manager", "kingsoft", "windows defender",
            "malware fighter", "baidu antivirus", "bytefence" };
        bool Keep(string s)
        {
            string l = (s ?? "").ToLowerInvariant();
            return PortableMode && SecurityNames.Any(n => l.Contains(n));
        }

        // ชื่อ adware / PUP ที่เจอบ่อย (ตัวพิมพ์เล็ก)
        static readonly string[] PupNames = {
            "webcompanion", "web companion", "conduit", "babylon", "opencandy", "wajam", "searchprotect", "search protect",
            "mywebsearch", "ask toolbar", "askpartner", "segurazo", "safebytes", "bytefence", "reimage", "restoro",
            "driver booster", "driverupdate", "driver update", "driver support", "pc accelerate", "pcaccelerate",
            "mypc backup", "advanced mac", "wave browser", "wavebrowser", "onelaunch", "shift browser", "pc app store",
            "clean master", "cleanmaster", "systweak", "advanced system protector", "pc optimizer", "speedupmypc",
            "slimcleaner", "mobogenie", "baidu", "hao123", "360 total security", "tencent pc manager", "kingsoft",
            "yahoo toolbar", "browsersafeguard", "crossbrowse", "superfish", "sweetim", "delta toolbar",
            "iobit", "avast secure browser", "winzip driver updater", "pcmax", "auslogics driver updater"
        };
        static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "launcher.exe", "iexplore.exe", "vivaldi.exe" };

        public CheckReport Run()
        {
            var r = report = new CheckReport();
            log("=== ตรวจเครื่อง: หาโปรแกรมน่ารำคาญ ===");
            Step("ตรวจ shortcut เบราว์เซอร์", () => FixBrowserShortcuts(r));
            Step("ตรวจรายการเปิดอัตโนมัติ", () => FixStartupPups(r));
            Step("ตรวจงานตั้งเวลา (Task Scheduler)", () => FixTasks(r));
            Step("ตรวจโปรแกรมแอบใช้ CPU (miner)", () => FixMiners(r));
            Step("ตรวจโปรแกรมที่ติดตั้งไว้", () => FindPupApps(r));
            if (!PortableMode) Step("เปิดการบล็อกโปรแกรมพ่วงของ Windows Defender", EnablePua);
            if (Cancel.Requested) { log("=== ยกเลิกการตรวจเครื่องแล้ว (สิ่งที่แก้ไปก่อนหน้ายังมีผล) ==="); return r; }
            log("=== ตรวจเครื่องเสร็จ: แก้ " + r.Fixed.Count + " รายการ, โปรแกรมน่ารำคาญที่ควรถอน " + r.Apps.Count + " ตัว ===");
            return r;
        }

        void Step(string name, Action a)
        {
            if (Cancel.Requested) return;
            log(name + " ...");
            try { a(); } catch (Exception ex) { log("  ข้าม (" + ex.Message + ")"); report.Failed.Add(name + " (" + ex.Message + ")"); }
        }

        static bool IsPup(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string l = s.ToLowerInvariant();
            return PupNames.Any(p => l.Contains(p));
        }

        // ---------- 1) shortcut เบราว์เซอร์ที่ถูกแอบใส่ลิงก์ ----------
        void FixBrowserShortcuts(CheckReport r)
        {
            var dirs = new List<string> {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch")
            };
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            foreach (var d in dirs.Where(Directory.Exists))
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(d, "*.lnk", SearchOption.AllDirectories).ToList(); } catch { continue; }
                foreach (var f in files)
                {
                    if (Cancel.Requested) return;
                    bool bad = false;
                    try
                    {
                        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { f });
                        Type lt = lnk.GetType();
                        string target = (string)lt.InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) ?? "";
                        string args = (string)lt.InvokeMember("Arguments", BindingFlags.GetProperty, null, lnk, null) ?? "";
                        string exe = Path.GetFileName(target).ToLowerInvariant();
                        if (!Browsers.Contains(exe)) continue;
                        string la = args.ToLowerInvariant();
                        if (!(la.Contains("http:") || la.Contains("https:") || la.Contains("www.") || la.Contains(".com") || la.Contains("--load-extension"))) continue;
                        bad = true;
                        // เก็บส่วน --profile-directory ไว้ ตัดลิงก์ทิ้ง
                        string keep = string.Join(" ", args.Split(' ').Where(a => a.StartsWith("--profile-directory", StringComparison.OrdinalIgnoreCase)));
                        lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { keep });
                        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                        string msg = "แก้ shortcut เบราว์เซอร์ที่ถูกแอบใส่ลิงก์: " + Path.GetFileName(f);
                        r.Fixed.Add(msg); log("[แก้แล้ว] " + msg + "  (เดิม: " + args + ")");
                    }
                    catch (Exception ex) { if (bad) r.Failed.Add("แก้ shortcut " + f + " ไม่ได้: " + ex.Message); }
                }
            }
        }

        // ---------- 2) startup ที่เป็น adware / รันจาก Temp ----------
        static bool BadPath(string cmd)
        {
            string c = Environment.ExpandEnvironmentVariables(cmd ?? "").ToLowerInvariant();
            return c.Contains("\\appdata\\local\\temp\\") || c.Contains("\\windows\\temp\\") || IsPup(c);
        }

        void FixStartupPups(CheckReport r)
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" })
                {
                    using (var k = hive.OpenSubKey(path, true))
                    {
                        if (k == null) continue;
                        foreach (var v in k.GetValueNames())
                        {
                            string cmd = Convert.ToString(k.GetValue(v));
                            if (v == "UsbGuard" || !(BadPath(cmd) || IsPup(v)) || Keep(v) || Keep(cmd)) continue;
                            File.AppendAllText(Path.Combine(Scanner.DataDir, "removed_startup.txt"),
                                DateTime.Now + "\t" + hive.Name + "\\" + path + "\t" + v + "\t" + cmd + Environment.NewLine);
                            k.DeleteValue(v);
                            string msg = "เอาออกจากการเปิดอัตโนมัติ: " + v;
                            r.Fixed.Add(msg); log("[แก้แล้ว] " + msg + "  (" + cmd + ")");
                        }
                    }
                }
        }

        // ---------- 3) Scheduled tasks แปลกๆ -> ปิดใช้งาน (ไม่ลบ) ----------
        void FixTasks(CheckReport r)
        {
            var psi = new ProcessStartInfo("schtasks.exe", "/Query /FO CSV /V /NH") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            string output;
            using (var p = Process.Start(psi)) { output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in output.Split('\n'))
            {
                if (Cancel.Requested) return;
                var cols = SplitCsv(line);
                if (cols.Count < 9) continue;
                string name = cols[1], run = cols[8], status = cols.Count > 3 ? cols[3] : "";
                if (name.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase) || done.Contains(name)) continue;
                if (name.Equals("\\UsbGuard", StringComparison.OrdinalIgnoreCase)) continue;
                if (status.Equals("Disabled", StringComparison.OrdinalIgnoreCase)) continue;   // ปิดไปแล้วรอบก่อน
                string l = run.ToLowerInvariant();
                bool bad = IsPup(name) || IsPup(run) || BadPath(run)
                    || l.Contains("wscript") || l.Contains("cscript") || l.Contains("mshta")
                    || (l.Contains("powershell") && (l.Contains(" -enc") || l.Contains("-encodedcommand") || l.Contains("hidden")));
                if (!bad || Keep(name) || Keep(run)) continue;
                done.Add(name);
                // จดไว้ก่อนปิด จะได้เปิดคืนได้
                File.AppendAllText(Path.Combine(Scanner.DataDir, "disabled_tasks.txt"),
                    DateTime.Now + "\t" + name + "\t" + run + "\tเปิดคืน: schtasks /Change /TN \"" + name + "\" /ENABLE" + Environment.NewLine);
                if (Schtasks("/Change /TN \"" + name + "\" /DISABLE") != 0) { log("  ปิดงานตั้งเวลาไม่ได้: " + name); r.Failed.Add("ปิดงานตั้งเวลา " + name.TrimStart('\\')); }
                else
                {
                    string msg = "ปิดงานตั้งเวลาที่น่าสงสัย: " + name.TrimStart('\\');
                    r.Fixed.Add(msg); log("[แก้แล้ว] " + msg + "  (" + run + ")");
                }
            }
        }

        static List<string> SplitCsv(string line)
        {
            var res = new List<string>(); var sb = new System.Text.StringBuilder(); bool q = false;
            foreach (char c in line.TrimEnd('\r'))
            {
                if (c == '"') q = !q;
                else if (c == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            res.Add(sb.ToString());
            return res;
        }

        static int Schtasks(string args)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode; }
        }

        // ---------- 4) miner: กิน CPU สูง + อยู่ในโฟลเดอร์ที่โปรแกรมปกติไม่อยู่ ----------
        void FixMiners(CheckReport r)
        {
            var procs = Process.GetProcesses();
            var before = new Dictionary<int, TimeSpan>();
            foreach (var p in procs) { try { before[p.Id] = p.TotalProcessorTime; } catch { } }
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 20 && !Cancel.Requested; i++) Thread.Sleep(100);
            if (Cancel.Requested) return;
            double ms = sw.Elapsed.TotalMilliseconds;
            string[] minerNames = { "xmrig", "nicehash", "phoenixminer", "nbminer", "t-rex", "lolminer", "cpuminer", "minerd" };
            foreach (var p in procs)
            {
                if (Cancel.Requested) return;
                try
                {
                    TimeSpan b;
                    if (!before.TryGetValue(p.Id, out b)) continue;
                    double cores = (p.TotalProcessorTime - b).TotalMilliseconds / ms; // 1.0 = ใช้ 1 core เต็ม
                    // คัดกรองแบบเร็วก่อน: อ่าน path ของโปรแกรม (ช้า) เฉพาะตัวที่กิน CPU สูง หรือชื่อเหมือน miner
                    string pn = p.ProcessName.ToLowerInvariant();
                    if (cores < 1.5 && !minerNames.Any(n => pn.Contains(n))) continue;
                    string exe = p.MainModule.FileName;
                    string l = exe.ToLowerInvariant();
                    // MsMpEng อยู่ใน ProgramData และกิน CPU สูงตอนสแกน ห้ามแตะ รวมถึงตัวเราเอง
                    if (l.Contains("\\windows defender") || p.Id == Process.GetCurrentProcess().Id) continue;
                    bool knownMiner = new[] { "xmrig", "nicehash", "phoenixminer", "nbminer", "t-rex", "lolminer", "cpuminer", "minerd" }.Any(n => l.Contains(n));
                    bool oddPlace = l.Contains("\\appdata\\") || l.Contains("\\temp\\") || l.Contains("\\programdata\\") || l.Contains("\\users\\public\\");
                    if (!(knownMiner || (cores > 1.5 && oddPlace && p.MainWindowHandle == IntPtr.Zero))) continue;
                    // เครื่องคนอื่น: โปรแกรมที่มีลายเซ็น (เช่น แอนติไวรัส) ไม่แตะ
                    if (PortableMode && !knownMiner && (Keep(exe) || Signature.IsTrusted(exe))) continue;
                    try { p.Kill(); }
                    catch (Exception ex) { r.Failed.Add("หยุดโปรแกรม " + Path.GetFileName(exe) + " ไม่ได้: " + ex.Message); continue; }
                    if (!QuarantineFile(exe)) r.Failed.Add("กักไฟล์ไม่ได้: " + exe);
                    string msg = "หยุดโปรแกรมแอบขุดเหมือง/กิน CPU: " + Path.GetFileName(exe);
                    r.Fixed.Add(msg); log("[แก้แล้ว] " + msg + "  (" + exe + ", CPU " + (cores * 100).ToString("0") + "%)");
                }
                catch { }
            }
        }

        bool QuarantineFile(string f)
        {
            try
            {
                Thread.Sleep(300);
                string q = Path.Combine(Scanner.QuarantineDir, "PC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(q);
                string dest = Path.Combine(q, Path.GetFileName(f) + ".quarantine");
                File.Copy(f, dest, true); File.Delete(f);
                File.AppendAllText(Path.Combine(q, "index.txt"), dest + "\t<- " + f + Environment.NewLine);
                return true;
            }
            catch (Exception ex) { log("  กักไม่ได้ " + f + " : " + ex.Message); return false; }
        }

        // ---------- 5) โปรแกรมน่ารำคาญที่ติดตั้งอยู่ (แจ้งให้ถอนเอง) ----------
        void FindPupApps(CheckReport r)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                    using (var k = hive.OpenSubKey(path))
                    {
                        if (k == null) continue;
                        foreach (var sub in k.GetSubKeyNames())
                            using (var s = k.OpenSubKey(sub))
                            {
                                string name = s == null ? null : s.GetValue("DisplayName") as string;
                                if (name != null && IsPup(name) && seen.Add(name)) { r.Apps.Add(name); log("[ควรถอน] " + name); }
                            }
                    }
        }

        // ---------- 6) เปิด PUA protection ของ Defender ----------
        void EnablePua()
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"Set-MpPreference -PUAProtection Enabled\"") { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi).Dispose();   // สั่งแล้วไม่ต้องรอ (PowerShell เปิดช้า) ทำงานต่อเบื้องหลังเอง
            log("  สั่งเปิดแล้ว: Defender จะบล็อกโปรแกรมพ่วง/adware ตอนดาวน์โหลดและติดตั้ง");
        }
    }
}
