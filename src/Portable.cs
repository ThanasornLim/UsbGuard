// โหมดพกพา: รันจากแฟลชไดรฟ์ ล้างไวรัสในเครื่องที่เสียบ โดยไม่ติดตั้งอะไรลงเครื่องนั้น
// เหลือไว้ในเครื่องแค่ไฟล์กักกันกับบันทึกใน %ProgramData%\UsbGuard
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace UsbGuard
{
    static class Portable
    {
        const string Switch = "/portable", RunPrefix = "UsbGuard_run_";

        public static string Root = "";     // แฟลชไดรฟ์ที่เปิดโปรแกรมมา เช่น "E:\"
        public static bool AutoClean;       // ใช้ทดสอบเท่านั้น (ต้องมี /allowfixed)
        public static bool NoDefender;      // ใช้ทดสอบเท่านั้น: จำลองเครื่องที่ไม่มี Defender

        static bool Has(string[] args, string flag) { return args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase)); }

        static string ProgramData { get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData); } }

        // เปิดแบบพกพาเมื่อสั่ง /portable หรือเปิดจากแฟลชไดรฟ์ (/allowfixed = จำลองด้วย VHD ตอนทดสอบ)
        public static bool Wanted(string[] args)
        {
            if (Has(args, Switch)) return true;
            try
            {
                string root = Path.GetPathRoot(Application.ExecutablePath);
                var type = new DriveInfo(root).DriveType;
                if (type == DriveType.Removable) return true;
                return Has(args, "/allowfixed") && type == DriveType.Fixed
                    && !root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }   // เปิดจาก path เครือข่าย
        }

        public static int Start(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool allowFixed = Has(args, "/allowfixed");
            AutoClean = allowFixed && Has(args, "/autoclean");
            NoDefender = allowFixed && Has(args, "/nodefender");
            string ownDir = Path.GetDirectoryName(Application.ExecutablePath);
            bool isCopy = IsRunDir(ownDir);
            try
            {
                int i = Array.FindIndex(args, a => a.Equals(Switch, StringComparison.OrdinalIgnoreCase));
                string drive = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.GetPathRoot(Application.ExecutablePath);
                // สำเนาในเครื่องยังต้องเปิดได้แม้ถอดแฟลชไดรฟ์ไปแล้ว จึงตรวจว่าเป็นแฟลชไดรฟ์จริงเฉพาะตัวแรก
                Root = isCopy ? DriveLock.NormalizeRoot(drive) : DriveLock.RequireUsable(drive, allowFixed);
                // ผู้ใช้ทั่วไปสร้างโฟลเดอร์ใน ProgramData ได้: ห้ามเขียนกักกัน/บันทึกผ่าน junction ที่ถูกวางดักไว้
                foreach (var d in new[] { Scanner.DataDir, Scanner.QuarantineDir })
                    if (Directory.Exists(d) && (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("โฟลเดอร์ " + d + " ผิดปกติ (ถูกทำเป็นทางลัดไปที่อื่น) ลบหรือเปลี่ยนชื่อก่อน");
                RemoveLeftovers(ownDir);
                if (!isCopy) { Relaunch(args); return 0; }
            }
            catch (Exception ex)
            {
                Console.WriteLine("portable: " + ex.Message);
                if (!AutoClean) MessageBox.Show("เปิด USB Guard แบบพกพาไม่ได้\n\n" + ex.Message, "USB Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (isCopy) DeleteAfterExit(ownDir);
                return 1;
            }

            try
            {
                bool created;
                using (var m = new Mutex(true, "UsbGuard_Portable", out created))   // คนละตัวกับโปรแกรมที่ติดตั้งไว้
                {
                    if (!created) return 0;
                    Application.Run(new MainForm(false, false, true));
                }
                return 0;
            }
            finally { DeleteAfterExit(ownDir); }
        }

        // ก๊อปตัวเองไปโฟลเดอร์สุ่มที่เขียนได้เฉพาะ admin แล้วเปิดจากที่นั่น
        // (ไม่ใช้ %TEMP%: ผู้ใช้ทั่วไปเขียนได้ โปรแกรมสิทธิ์ admin ที่รันจากตรงนั้นโดนสลับไฟล์ได้)
        static void Relaunch(string[] args)
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(true, false);
            foreach (var sid in new[] { admins, system })
                sec.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            sec.SetOwner(admins);

            string dir = Path.Combine(ProgramData, RunPrefix + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(dir)) throw new IOException("มีโฟลเดอร์ชั่วคราวชื่อนี้อยู่แล้ว");
            Directory.CreateDirectory(dir, sec);
            try
            {
                string copy = Path.Combine(dir, "UsbGuard.exe");
                File.Copy(Application.ExecutablePath, copy);
                if (!IsSelf(copy)) throw new IOException("ก๊อปโปรแกรมไม่ครบ ลองใหม่อีกครั้ง");
                var flags = new[] { "/allowfixed", "/autoclean", "/nodefender" }.Where(f => Has(args, f));
                var psi = new ProcessStartInfo(copy, Switch + " " + Root.TrimEnd('\\') + " " + string.Join(" ", flags.ToArray()))
                    { UseShellExecute = false, WorkingDirectory = dir };   // ไม่ค้าง working directory ไว้ที่แฟลชไดรฟ์ จะได้ถอดได้
                Process.Start(psi).Dispose();
            }
            catch
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        static bool IsRunDir(string dir)
        {
            return dir != null && string.Equals(Path.GetDirectoryName(dir), ProgramData, StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(Path.GetFileName(dir), "^" + RunPrefix + "[0-9a-f]{32}$", RegexOptions.IgnoreCase);
        }

        // โฟลเดอร์ค้างจากครั้งก่อน (เช่น เครื่องดับ): ลบเฉพาะชื่อแบบของเราและเจ้าของเป็น admin ตัวที่ยังรันอยู่ลบไม่ได้อยู่แล้ว
        static void RemoveLeftovers(string ownDir)
        {
            foreach (var d in Directory.GetDirectories(ProgramData, RunPrefix + "*"))
            {
                try
                {
                    if (!IsRunDir(d) || d.Equals(ownDir, StringComparison.OrdinalIgnoreCase)) continue;
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                    var owner = (SecurityIdentifier)Directory.GetAccessControl(d, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                    if (!owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) && !owner.IsWellKnown(WellKnownSidType.LocalSystemSid)) continue;
                    Directory.Delete(d, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // โปรแกรมลบไฟล์ตัวเองตอนรันอยู่ไม่ได้ จึงให้ cmd รอจนเราปิดแล้วค่อยลบ
        static void DeleteAfterExit(string dir)
        {
            if (!IsRunDir(dir)) return;
            string sys = Environment.SystemDirectory;
            string cmd = "for /l %i in (1,1,60) do @(\"" + Path.Combine(sys, "ping.exe") + "\" -n 2 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\" 2>nul & if not exist \"" + dir + "\" exit)";
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(sys, "cmd.exe"), "/d /s /c \"" + cmd + "\"")
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = sys }).Dispose();
            }
            catch (System.ComponentModel.Win32Exception) { }   // ลบไม่ได้: ครั้งหน้า RemoveLeftovers จะเก็บให้
        }

        // ---------- จำตัวเองด้วยเนื้อไฟล์ (ไม่ใช่ชื่อไฟล์) ----------
        static byte[] selfHash;
        static long selfLength;

        public static bool IsSelf(string path)
        {
            try
            {
                if (selfHash == null)
                {
                    string me = Application.ExecutablePath;
                    selfLength = new FileInfo(me).Length;
                    selfHash = Hash(me);
                }
                return new FileInfo(path).Length == selfLength && Hash(path).SequenceEqual(selfHash);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static byte[] Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return sha.ComputeHash(s);
        }

        // ใส่โปรแกรมลงแฟลชไดรฟ์ (ในโฟลเดอร์ UsbGuard เพราะ exe ที่ root ของไดรฟ์จะถูกมองว่าเป็นของแปลกปลอม)
        public static string CopyToDrive(string root)
        {
            string dir = Path.Combine(root, "UsbGuard");
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, "UsbGuard.exe");
            if (File.Exists(dest)) File.SetAttributes(dest, FileAttributes.Normal);
            File.Copy(Application.ExecutablePath, dest, true);
            if (!IsSelf(dest)) throw new IOException("ก๊อปโปรแกรมไม่ครบ ลองใหม่อีกครั้ง");
            return dest;
        }
    }

    // ======================================================================
    //  Defender: อ่านสถานะ และสั่งสแกนเท่านั้น ไม่แก้การตั้งค่าใดๆ
    // ======================================================================
    class Defender
    {
        const string Ns = @"root\Microsoft\Windows\Defender";

        public bool Available;      // สั่งสแกนได้
        public string Problem;      // ทำไมถึงเชื่อผลว่า "ไม่พบไวรัส" ไม่ได้ (null = ปกติ)
        public string SignatureDate = "";
        public bool SignatureOld = true;   // เก่ากว่า 7 วัน

        static string Exe { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe"); } }

        static List<ManagementObject> Query(string ns, string wql)
        {
            using (var s = new ManagementObjectSearcher(ns, wql)) return s.Get().Cast<ManagementObject>().ToList();
        }

        public static Defender Read()
        {
            var d = new Defender();
            try
            {
                if (Portable.NoDefender || !File.Exists(Exe)) d.Problem = "ไม่พบ Windows Defender ในเครื่องนี้";
                else
                {
                    var st = Query(Ns, "SELECT * FROM MSFT_MpComputerStatus").First();
                    string mode = Convert.ToString(st["AMRunningMode"]);
                    bool on = Convert.ToBoolean(st["AMServiceEnabled"]) && Convert.ToBoolean(st["AntivirusEnabled"])
                        && mode.IndexOf("Passive", StringComparison.OrdinalIgnoreCase) < 0;
                    object date = st["AntivirusSignatureLastUpdated"];
                    if (date != null)
                    {
                        var updatedOn = ManagementDateTimeConverter.ToDateTime((string)date);
                        d.SignatureDate = updatedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                        d.SignatureOld = (DateTime.Now - updatedOn).TotalDays > 7;
                    }
                    d.Available = on;
                    if (!on) d.Problem = "Windows Defender ถูกปิดอยู่ หรือมีโปรแกรมแอนติไวรัสอื่นทำงานแทน";
                    else if (!Convert.ToBoolean(st["RealTimeProtectionEnabled"])) d.Problem = "การป้องกันแบบเรียลไทม์ของ Windows Defender ปิดอยู่";
                }
            }
            catch (Exception ex) { d.Problem = "อ่านสถานะ Windows Defender ไม่ได้ (" + ex.Message.Trim() + ")"; }
            if (d.Problem != null)
            {
                var others = OtherAntivirus();
                if (others.Length > 0) d.Problem += " (พบแอนติไวรัสอื่น: " + others + ")";
            }
            return d;
        }

        static string OtherAntivirus()
        {
            try
            {
                return string.Join(", ", Query(@"root\SecurityCenter2", "SELECT displayName FROM AntiVirusProduct")
                    .Select(o => Convert.ToString(o["displayName"])).Where(n => n.IndexOf("Defender", StringComparison.OrdinalIgnoreCase) < 0).Distinct().ToArray());
            }
            catch (Exception) { return ""; }   // เป็นข้อมูลเสริมเท่านั้น (Windows Server ไม่มี SecurityCenter2)
        }

        // คืน exit code, -1 = ยกเลิกหรือหมดเวลา
        static int Run(string args, int maxMinutes, StringBuilder output)
        {
            var psi = new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                var sw = Stopwatch.StartNew();
                while (!p.WaitForExit(300))
                    if (Cancel.Requested || sw.Elapsed.TotalMinutes > maxMinutes)
                    {
                        try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                        return -1;
                    }
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        public bool UpdateSignatures(Action<string> log)
        {
            var o = new StringBuilder();
            int code = Run("-SignatureUpdate", 10, o);
            log("[Defender] อัปเดตฐานข้อมูล จบด้วยรหัส " + code);
            return code == 0;
        }

        // done = สแกนจนจบจริง, found = ชื่อภัยที่เจอรอบนี้, active = ภัยที่ยังจัดการไม่ได้
        public void QuickScan(Action<string> log, DateTime start, out bool done, out List<string> found, out List<string> active)
        {
            var o = new StringBuilder();
            int code = Run("-Scan -ScanType 1", 60, o);
            if (code == -1) { var c = new StringBuilder(); Cancel.Requested = false; Run("-Scan -Cancel", 1, c); Cancel.Requested = true; }
            string text; lock (o) text = o.ToString();
            log("[Defender] สแกนแบบเร็ว จบด้วยรหัส " + code + ": " + text.Trim().Replace("\r", "").Replace("\n", " | "));

            found = new List<string>(); active = new List<string>();
            bool read = true;
            try
            {
                var threats = Query(Ns, "SELECT * FROM MSFT_MpThreat");
                var names = threats.GroupBy(t => Convert.ToInt64(t["ThreatID"])).ToDictionary(g => g.Key, g => Convert.ToString(g.First()["ThreatName"]));
                foreach (var t in Query(Ns, "SELECT * FROM MSFT_MpThreatDetection"))
                {
                    if (!new[] { "InitialDetectionTime", "LastThreatStatusChangeTime" }.Any(k => t[k] != null && ManagementDateTimeConverter.ToDateTime((string)t[k]) >= start)) continue;
                    string n; if (!names.TryGetValue(Convert.ToInt64(t["ThreatID"]), out n)) n = "ภัยคุกคามรหัส " + t["ThreatID"];
                    if (!found.Contains(n)) found.Add(n);
                }
                active = threats.Where(t => Convert.ToBoolean(t["IsActive"])).Select(t => Convert.ToString(t["ThreatName"])).Distinct().ToList();
            }
            catch (Exception ex) { read = false; log("[Defender] อ่านประวัติภัยไม่ได้: " + ex.Message); }

            // exit code 2 ใช้ทั้งตอน "เจอภัยที่ยังค้าง" และตอน "error"
            done = read && !text.Contains("CmdTool: Failed") && (code == 0 || (code == 2 && (found.Count > 0 || active.Count > 0 || text.Contains("found no threats"))));
            if (code == 2 && found.Count == 0 && !text.Contains("found no threats")) found.Add("ดูรายละเอียดใน Windows Security > Protection history");
        }

        // สแกนแบบออฟไลน์ (เครื่องรีบูต) คืน false ถ้าสั่งไม่สำเร็จ
        public static bool StartOfflineScan()
        {
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var psi = new ProcessStartInfo(ps, "-NoProfile -Command \"$ErrorActionPreference='Stop'; Start-MpWDOScan\"") { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(psi)) { return p.WaitForExit(120000) && p.ExitCode == 0; }
        }
    }

    // ======================================================================
    //  ล้างเครื่อง 1 คลิก (ไม่มี UI ในคลาสนี้)
    // ======================================================================
    class CleanRun
    {
        public static readonly string[] Steps = {
            "หยุดไวรัสที่กำลังทำงาน และล้างรายการเปิดอัตโนมัติ",
            "ตรวจ shortcut เบราว์เซอร์ งานตั้งเวลา และโปรแกรมน่ารำคาญ",
            "อัปเดตฐานข้อมูล Windows Defender",
            "สแกนด้วย Windows Defender (แบบเร็ว)" };
        public enum State { Waiting, Running, Done, Failed, Skipped }
        public const string CleanText = "ไม่พบไวรัสจากการตรวจครั้งนี้";

        readonly Action<string> log;
        readonly Action<int, State> mark;
        public CleanRun(Action<string> log, Action<int, State> mark) { this.log = log; this.mark = mark; }

        public bool Cancelled, OfferOffline, PcCleaned;
        public bool Warn = true;
        public string Title, Sub;
        public List<string> Lines = new List<string>();     // สรุปผล

        readonly List<string> fixedItems = new List<string>(), apps = new List<string>(), failed = new List<string>();
        List<string> found = new List<string>(), active = new List<string>();
        Defender defender;
        bool updated, scanned;
        int stopped;

        // ใส่รหัส admin คนอื่นตอนถาม UAC: HKCU และ Startup จะเป็นของบัญชี admin ไม่ใช่ของคนที่ใช้เครื่อง
        static bool OtherUserLoggedOn()
        {
            int session = Process.GetCurrentProcess().SessionId;
            using (var s = new ManagementObjectSearcher("SELECT * FROM Win32_Process WHERE Name='explorer.exe' AND SessionId=" + session))
                foreach (ManagementObject o in s.Get())
                {
                    var owner = new object[1];
                    if (Convert.ToInt32(o.InvokeMethod("GetOwnerSid", owner)) == 0)
                        return !WindowsIdentity.GetCurrent().User.Value.Equals((string)owner[0], StringComparison.OrdinalIgnoreCase);
                }
            return false;
        }

        bool Step(int i, Func<bool> work)
        {
            if (Cancel.Requested) { mark(i, State.Skipped); return false; }
            mark(i, State.Running);
            log("=== " + Steps[i] + " ===");
            bool ok = false;
            try { ok = work(); }
            catch (Exception ex) { failed.Add(Steps[i] + ": " + ex.Message); log("ผิดพลาด: " + ex.Message); }
            mark(i, Cancel.Requested ? State.Skipped : ok ? State.Done : State.Failed);
            return ok;
        }

        public void Execute()
        {
            Cancel.Requested = false;
            var start = DateTime.Now.AddSeconds(-5);   // นับภัยที่ Defender เจอตั้งแต่เริ่มล้าง ไม่ใช่แค่ตอนสแกน
            bool pcOk = Step(0, () =>
            {
                var pc = new PcGuard(log);
                stopped = pc.CleanPc();
                failed.AddRange(pc.Failed);
                if (OtherUserLoggedOn())
                    failed.Add("โปรแกรมรันด้วยบัญชีคนละบัญชีกับผู้ที่ล็อกอินอยู่ จึงไม่ได้ตรวจรายการเปิดอัตโนมัติของผู้ใช้นั้น (ล็อกอินด้วยบัญชี admin ของผู้ใช้เองแล้วล้างใหม่)");
                return failed.Count == 0;
            });
            bool checkOk = Step(1, () =>
            {
                var r = new PcCheck(log) { PortableMode = true }.Run();
                fixedItems.AddRange(r.Fixed); apps.AddRange(r.Apps); failed.AddRange(r.Failed);
                return r.Failed.Count == 0;
            });
            defender = Defender.Read();
            if (defender.Available)
            {
                Step(2, () => updated = defender.UpdateSignatures(log));
                Step(3, () => { defender.QuickScan(log, start, out scanned, out found, out active); return scanned; });
            }
            else { mark(2, State.Skipped); mark(3, State.Skipped); }
            Cancelled = Cancel.Requested;
            PcCleaned = !Cancelled && pcOk && checkOk && defender.Problem == null && scanned && active.Count == 0;
            Summarize();
            log("[สรุป] " + Title + " · " + Sub);
            foreach (var l in Lines) log("[สรุป] " + l);
        }

        void Summarize()
        {
            int total = stopped + fixedItems.Count;
            bool stale = !updated && defender.SignatureOld;
            bool clean = !Cancelled && defender.Problem == null && scanned && !stale && total == 0 && found.Count == 0 && active.Count == 0 && failed.Count == 0;
            Warn = !clean;
            OfferOffline = !Cancelled && defender.Available && (active.Count > 0 || !scanned);
            if (Cancelled) { Title = "ยกเลิกแล้ว ยังตรวจไม่ครบ"; Sub = "สิ่งที่แก้ไปก่อนหน้ายังมีผล กดล้างใหม่ได้"; }
            else if (active.Count > 0) { Title = "ยังมีไวรัสที่จัดการไม่ได้"; Sub = "แนะนำให้สแกนแบบออฟไลน์"; }
            else if (defender.Problem != null) { Title = "ล้างเบื้องต้นแล้ว แต่ยืนยันไม่ได้ว่าปลอดภัย"; Sub = "Windows Defender ไม่พร้อมทำงานเต็มที่"; }
            else if (!scanned) { Title = "ล้างเบื้องต้นแล้ว แต่ Defender สแกนไม่สำเร็จ"; Sub = "ยืนยันไม่ได้ว่าปลอดภัย"; }
            else if (found.Count > 0) { Title = "พบภัย และ Defender จัดการแล้ว"; Sub = "แนะนำให้ล้างซ้ำอีกรอบ"; }
            else if (failed.Count > 0) { Title = "ล้างแล้ว แต่บางอย่างทำไม่สำเร็จ"; Sub = "ดูรายการที่ต้องทำเองด้านล่าง"; }
            else if (stale) { Title = "ไม่พบภัย แต่ฐานข้อมูลไวรัสเก่า"; Sub = "ต่อเน็ตแล้วกดล้างใหม่อีกครั้ง"; }
            else if (total > 0) { Title = "พบสิ่งผิดปกติ และแก้แล้ว " + total + " รายการ"; Sub = "กดล้างซ้ำอีกรอบเพื่อตรวจว่าไม่กลับมา"; }
            else { Title = CleanText; Sub = "ไม่ได้แก้อะไรในเครื่อง"; }

            Lines.Add("แก้ให้แล้ว " + total + " รายการ");
            if (stopped > 0) Lines.Add("  • หยุด/กักไวรัสสคริปต์และรายการเปิดอัตโนมัติ " + stopped + " รายการ");
            Lines.AddRange(fixedItems.Select(x => "  • " + x));

            if (defender.Problem != null) Lines.Add("! " + defender.Problem);
            if (defender.Available && !Cancelled)
            {
                if (!updated) Lines.Add("! อัปเดตฐานข้อมูลไวรัสไม่ได้ (ไม่มีเน็ต?) ใช้ฐานข้อมูลเดิม " + defender.SignatureDate);
                Lines.Add(!scanned ? "! Defender สแกนไม่สำเร็จ" : found.Count == 0 && active.Count == 0 ? "Defender สแกนแบบเร็วจบแล้ว ไม่พบภัย" : "Defender พบภัย:");
                Lines.AddRange(found.Select(x => "  • " + x));
                if (active.Count > 0) { Lines.Add("! ภัยที่ยังจัดการไม่ได้:"); Lines.AddRange(active.Select(x => "  • " + x)); }
            }

            var todo = new List<string>();
            todo.AddRange(failed.Select(x => "ทำไม่สำเร็จ: " + x));
            todo.AddRange(apps.Select(x => "ถอนโปรแกรม: " + x));
            if (defender.Problem != null) todo.Add("สแกนทั้งเครื่องด้วยแอนติไวรัสของเครื่องนี้ หรือเปิด Windows Defender แล้วล้างใหม่");
            if (OfferOffline) todo.Add("กด \"สแกนแบบออฟไลน์\" (เครื่องจะรีบูต)");
            if (todo.Count > 0) { Lines.Add("ต้องทำเอง:"); Lines.AddRange(todo.Select(x => "  • " + x)); }
            Lines.Add("ไฟล์ที่จับได้และบันทึกค่าเดิมอยู่ที่ " + Scanner.DataDir);
        }
    }

    // ======================================================================
    //  หน้าต่างแบบพกพา
    // ======================================================================
    partial class MainForm
    {
        const string PortableIdle = "ไม่ได้ติดตั้งอะไรลงเครื่องนี้ · เลือกสิ่งที่จะทำ";
        const string Limits = "USB Guard ไม่ใช่โปรแกรมแอนติไวรัส และใช้แทนกันไม่ได้\n\n• ต้องรันด้วยสิทธิ์ admin\n• ถอดรหัสไฟล์ที่โดน ransomware ไม่ได้ และลบ rootkit ไม่ได้\n• ไวรัสบางตัวอาจบล็อกไม่ให้โปรแกรมเปิด\n• ถ้าสงสัยว่าติดไวรัสร้ายแรง ให้สแกนด้วยแอนติไวรัส และเปลี่ยนรหัสผ่านจากเครื่องอื่น";

        readonly List<Button> actions = new List<Button>();
        readonly Label[] stepLabels = new Label[CleanRun.Steps.Length];
        readonly RichTextBox result = new RichTextBox();
        Button offline;
        bool cleaning, pcCleaned;

        void BuildPortable()
        {
            Text = "USB Guard (พกพา)";
            ClientSize = new Size(640, 660);   // ต้องพอดีจอสูง 768
            MinimumSize = new Size(620, 640);
            chkDefender.Checked = true;

            lblStatus.Font = new Font(uiFont, 16f, FontStyle.Bold);
            lblSub.AutoSize = false; lblSub.AutoEllipsis = true; lblSub.Size = new Size(360, 24);
            lblStep.Size = new Size(360, 22);
            lblCount.Visible = false;
            SetStatus(Status.Safe, null, null);

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 4), BackColor = Theme.Bg };

            var main = BigButton("ล้างไวรัสในเครื่องนี้", true, () => StartClean());
            main.Dock = DockStyle.Top; main.Height = 68;

            var pair = new TableLayoutPanel { Dock = DockStyle.Top, Height = 68, ColumnCount = 2, RowCount = 1, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var scan = BigButton("สแกนแฟลชไดรฟ์นี้", false, () => ScanThisDrive());
            var lockBtn = BigButton("ล็อก / ปลดล็อก", false, () => ShowLockWindow());
            scan.Dock = lockBtn.Dock = DockStyle.Fill;
            scan.Margin = new Padding(0, 0, 5, 0); lockBtn.Margin = new Padding(5, 0, 0, 0);
            pair.Controls.Add(scan, 0, 0); pair.Controls.Add(lockBtn, 1, 0);

            var gap = new Panel { Dock = DockStyle.Top, Height = 12, BackColor = Theme.Bg };
            var card = new RoundPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 12, 12) };
            var steps = new FlowLayoutPanel { Dock = DockStyle.Top, Height = CleanRun.Steps.Length * 26 + 8, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
            for (int i = 0; i < stepLabels.Length; i++)
            {
                stepLabels[i] = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), Font = new Font(uiFont, 10f), BackColor = Color.White };
                steps.Controls.Add(stepLabels[i]);
                MarkStep(i, CleanRun.State.Waiting);
            }
            result.Dock = DockStyle.Fill; result.ReadOnly = true; result.BorderStyle = BorderStyle.None; result.BackColor = Color.White;
            result.ForeColor = Theme.Text; result.Font = new Font(uiFont, 10f); result.DetectUrls = false;
            result.Text = "กด \"ล้างไวรัสในเครื่องนี้\" เพื่อตรวจและล้างเครื่องที่เสียบอยู่\nไฟล์ที่จับได้จะถูกกักกันไว้ ไม่ได้ลบ";
            offline = PrimaryButton("สแกนแบบออฟไลน์ (เครื่องจะรีบูต)");
            offline.Dock = DockStyle.Bottom; offline.Height = 40; offline.BackColor = Theme.Warn; offline.Visible = false;
            offline.FlatAppearance.MouseOverBackColor = Color.FromArgb(200, 70, 10);
            offline.Click += (s, e) => StartOffline();
            card.Controls.Add(result); card.Controls.Add(offline); card.Controls.Add(steps);

            body.Controls.Add(card); body.Controls.Add(gap); body.Controls.Add(pair); body.Controls.Add(main);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Theme.Bg };
            var where = new Label { Text = "ไฟล์กักกันและบันทึกอยู่ในเครื่องนี้ที่ " + Scanner.DataDir, AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Muted, Font = new Font(uiFont, 8.75f),
                TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, Height = 22 };
            var links = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, BackColor = Theme.Bg, Padding = new Padding(20, 0, 0, 0) };
            links.Controls.Add(LinkBtn("", "เปิดโฟลเดอร์กักกัน", (s, e) => { Directory.CreateDirectory(Scanner.QuarantineDir); Process.Start("explorer.exe", Scanner.QuarantineDir); }));
            links.Controls.Add(LinkBtn("", "ข้อจำกัด", (s, e) => MessageBox.Show(this, Limits, "ข้อจำกัด", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            var credit = new Label { AutoSize = true, Margin = new Padding(8, 9, 0, 0), ForeColor = Theme.Muted, Font = new Font(uiFont, 8.5f),
                Text = "USB Guard v" + AppInfo.Version + " พกพา  ·  Credit by " + AppInfo.Credit };
            links.Controls.Add(credit);
            footer.Controls.Add(links); footer.Controls.Add(where);
            Controls.Add(body); Controls.Add(footer); Controls.Add(header);

            DriveBusy.Changed = RefreshLockWindow;
            Load += (s, e) => { if (!preview) Log("USB Guard แบบพกพา เปิดจาก " + Portable.Root.TrimEnd('\\')); };
            Shown += (s, e) => { if (Portable.AutoClean) StartClean(); };
            FormClosing += (s, e) =>
            {
                if (e.CloseReason != CloseReason.UserClosing || (!cleaning && !DriveBusy.AnyChanging)) return;
                e.Cancel = true;
                MessageBox.Show(this, "กำลังทำงานอยู่ กด \"ยกเลิก\" หรือรอให้เสร็จก่อนแล้วค่อยปิด", "USB Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
        }

        Button BigButton(string text, bool primary, Action click)
        {
            var b = PrimaryButton(text);
            b.Font = new Font(uiFont, primary ? 16f : 12f, FontStyle.Bold);
            if (!primary)
            {
                b.BackColor = Color.White; b.ForeColor = Theme.Primary;
                b.FlatAppearance.BorderSize = 1; b.FlatAppearance.BorderColor = Theme.Border; b.FlatAppearance.MouseOverBackColor = Theme.PrimarySoft;
            }
            b.Click += (s, e) => click();
            actions.Add(b);
            return b;
        }

        void MarkStep(int i, CleanRun.State state)
        {
            string[] mark = { "○", "▶", "✔", "✖", "—" };
            stepLabels[i].Text = mark[(int)state] + "  " + (i + 1) + ". " + CleanRun.Steps[i];
            stepLabels[i].ForeColor = state == CleanRun.State.Running ? Theme.Primary : state == CleanRun.State.Done ? Theme.Safe
                : state == CleanRun.State.Failed ? Theme.Warn : Theme.Muted;
        }

        // ปุ่มหลักใช้ไม่ได้ระหว่างล้าง (ตัวยกเลิกใช้ร่วมกับงานสแกน จึงห้ามทำซ้อนกัน)
        void SetCleaning(bool on)
        {
            cleaning = on;
            foreach (var b in actions) b.Enabled = !on;
            if (on && lockForm != null && !lockForm.IsDisposed) lockForm.Close();
        }

        bool DriveWorking() { return DriveBusy.Get(Portable.Root) != null; }

        void ScanThisDrive()
        {
            if (cleaning || DriveWorking()) return;
            Async(() =>
            {
                if (!Directory.Exists(Portable.Root)) { Say("ไม่พบแฟลชไดรฟ์ " + Portable.Root.TrimEnd('\\') + " เสียบใหม่แล้วลองอีกครั้ง"); return; }
                ScanOne(Portable.Root);
            });
        }

        void StartClean()
        {
            if (cleaning) return;
            if (DriveWorking()) { MessageBox.Show(this, "กำลังทำงานกับแฟลชไดรฟ์อยู่ รอให้เสร็จก่อน", "USB Guard", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!Portable.AutoClean && MessageBox.Show(this,
                "จะทำสิ่งเหล่านี้กับเครื่องนี้:\n\n" +
                "• หยุด script ไวรัส โปรแกรมที่รันจากแฟลชไดรฟ์ และโปรแกรมแอบขุดเหมือง\n" +
                "• เอารายการเปิดอัตโนมัติที่น่าสงสัยออก และปิดงานตั้งเวลาที่น่าสงสัย (จดค่าเดิมไว้ กู้คืนได้)\n" +
                "• แก้ shortcut เบราว์เซอร์ที่ถูกแอบใส่ลิงก์\n" +
                "• อัปเดตและสแกนด้วย Windows Defender\n\n" +
                "ไฟล์ที่จับได้จะถูกย้ายไปกักกัน ไม่ได้ลบ\nควรบันทึกงานที่เปิดค้างไว้ก่อน เริ่มเลยไหม?",
                "ล้างไวรัสในเครื่องนี้", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            SetCleaning(true);
            offline.Visible = false; result.Clear(); pcCleaned = false;
            for (int i = 0; i < stepLabels.Length; i++) MarkStep(i, CleanRun.State.Waiting);
            SetStatus(Status.Busy, "กำลังล้างเครื่อง...", "อาจใช้เวลาหลายนาที อย่าเพิ่งถอดปลั๊กเครื่อง");
            Async(() =>
            {
                var run = new CleanRun(Log, (i, st) => BeginInvoke(new Action(() => MarkStep(i, st))));
                try { run.Execute(); }
                finally { BeginInvoke(new Action(() => ShowCleanResult(run))); }
            });
        }

        void ShowCleanResult(CleanRun run)
        {
            SetCleaning(false);
            pcCleaned = run.PcCleaned;
            SetStatus(run.Warn ? Status.Warn : Status.Safe, run.Title ?? "ล้างไม่สำเร็จ", run.Sub ?? "ดูบันทึกใน " + Scanner.DataDir);
            result.Text = string.Join("\n", run.Lines.ToArray());
            result.Select(0, 0);
            offline.Visible = run.OfferOffline;
            if (Portable.AutoClean) Close();
        }

        void StartOffline()
        {
            if (MessageBox.Show(this, "Windows Defender จะสแกนก่อนเข้า Windows เครื่องจะรีบูตทันที และใช้เวลาประมาณ 15 นาที\n\nบันทึกงานและปิดโปรแกรมทั้งหมดแล้วใช่ไหม?",
                "สแกนแบบออฟไลน์", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            offline.Enabled = false;
            Async(() =>
            {
                bool ok = false;
                try { ok = Defender.StartOfflineScan(); }
                finally
                {
                    BeginInvoke(new Action(() =>
                    {
                        offline.Enabled = true;
                        Log(ok ? "สั่งสแกนแบบออฟไลน์แล้ว" : "สั่งสแกนแบบออฟไลน์ไม่สำเร็จ");
                        if (ok) { Close(); return; }   // ปิดตัวเองก่อนรีบูต จะได้ลบโฟลเดอร์ชั่วคราว
                        MessageBox.Show(this, "สั่งสแกนแบบออฟไลน์ไม่สำเร็จ\nเปิด Windows Security > Virus & threat protection > Scan options แล้วเลือก Offline scan เอง", "สแกนแบบออฟไลน์", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                }
            });
        }

        // ภาพตัวอย่างผลลัพธ์สำหรับ /uipreview (ข้อมูลสมมติ)
        public void PreviewResult()
        {
            MarkStep(0, CleanRun.State.Done); MarkStep(1, CleanRun.State.Done); MarkStep(2, CleanRun.State.Failed); MarkStep(3, CleanRun.State.Done);
            SetStatus(Status.Warn, "ยังมีไวรัสที่จัดการไม่ได้", "แนะนำให้สแกนแบบออฟไลน์");
            result.Text = "แก้ให้แล้ว 3 รายการ\n  • ปิดงานตั้งเวลาที่น่าสงสัย: Updater\n! อัปเดตฐานข้อมูลไวรัสไม่ได้ (ไม่มีเน็ต?) ใช้ฐานข้อมูลเดิม 2026-01-01\n! ภัยที่ยังจัดการไม่ได้:\n  • ตัวอย่างภัยคุกคาม\nต้องทำเอง:\n  • กด \"สแกนแบบออฟไลน์\" (เครื่องจะรีบูต)";
            offline.Visible = true;
        }
    }
}
