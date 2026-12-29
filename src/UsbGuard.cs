// USB Guard - ป้องกันและล้างไวรัสจาก Flash Drive (Windows)
// Build: build.bat  (ใช้ csc.exe ที่มากับ Windows, ไม่ต้องลงอะไรเพิ่ม)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("USB Guard")]
[assembly: System.Reflection.AssemblyProduct("USB Guard")]
[assembly: System.Reflection.AssemblyCompany("Win and the Gank")]
[assembly: System.Reflection.AssemblyCopyright("Credit by Win and the Gank")]
[assembly: System.Reflection.AssemblyVersion(UsbGuard.AppInfo.Version)]
[assembly: System.Reflection.AssemblyFileVersion(UsbGuard.AppInfo.Version)]

namespace UsbGuard
{
    static class AppInfo
    {
        public const string Version = "1.4.0";
        public const string Credit = "Win and the Gank";
        public static Icon GetIcon(int size)
        {
            try { using (var s = typeof(AppInfo).Assembly.GetManifestResourceStream("UsbGuard.app.ico")) return new Icon(s, size, size); }
            catch { return SystemIcons.Shield; }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            DriveLock.EnableLongPaths();
            // ล็อก/ปลดล็อกจาก command line (ดู LockCli)
            if (args.Length >= 2 && (args[0].Equals("/lock", StringComparison.OrdinalIgnoreCase) || args[0].Equals("/unlock", StringComparison.OrdinalIgnoreCase) || args[0].Equals("/lockstatus", StringComparison.OrdinalIgnoreCase)))
                return LockCli(args);
            if (args.Length >= 3 && args[0].Equals("/restore", StringComparison.OrdinalIgnoreCase))
                return RestoreCli(args);

            // โหมดบรรทัดคำสั่ง: UsbGuard.exe /scan <path>  (ใช้ทดสอบ/สแกนโฟลเดอร์ใดก็ได้)
            if (args.Length >= 2 && args[0].Equals("/scan", StringComparison.OrdinalIgnoreCase))
            {
                if (DriveLock.IsLocked(Path.GetPathRoot(Path.GetFullPath(args[1])))) { Console.WriteLine("ไดรฟ์นี้ล็อกอยู่ ปลดล็อกก่อนสแกน (locked)"); return 2; }
                var s = new Scanner(Console.WriteLine);
                var r = s.ScanDrive(args[1], args.Length > 2 && args[2].Equals("/defender", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine("Threats: " + r.Threats + ", Restored: " + r.Restored);
                return r.Threats > 0 ? 1 : 0;
            }

            // ตรวจอัปเดตจาก command line:  UsbGuard.exe /checkupdate
            if (args.Length >= 1 && args[0].Equals("/checkupdate", StringComparison.OrdinalIgnoreCase))
            {
                var u = Updater.Check();
                Console.WriteLine(u == null ? "up to date (v" + AppInfo.Version + ")" : "update " + u.Tag + " exe=" + u.ExeUrl + " sha256=" + u.Sha256);
                return u == null ? 0 : 2;
            }

            // โหมดนักพัฒนา: เก็บภาพหน้าจอ UI โดยไม่เริ่มระบบป้องกัน  UsbGuard.exe /uipreview out.png
            if (args.Length >= 2 && args[0].Equals("/uipreview", StringComparison.OrdinalIgnoreCase))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);   // ให้เหมือนตอนใช้งานจริง
                var f = new MainForm(false, true);
                f.Show(); f.Activate(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(f.Location, Point.Empty, f.Size); // จับภาพจากจอจริง
                    bmp.Save(args[1]);
                }
                var hf = f.ShowHelp(); hf.Activate(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var hb = new Bitmap(hf.Width, hf.Height)) { using (var g = Graphics.FromImage(hb)) g.CopyFromScreen(hf.Location, Point.Empty, hf.Size); hb.Save(Path.ChangeExtension(args[1], ".help.png")); }
                hf.Close();
                var lf = f.ShowLockWindow(); lf.Activate(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var lb = new Bitmap(lf.Width, lf.Height)) { using (var g = Graphics.FromImage(lb)) g.CopyFromScreen(lf.Location, Point.Empty, lf.Size); lb.Save(Path.ChangeExtension(args[1], ".lock.png")); }
                lf.Close();
                f.PreviewReformat(args[1]);
                f.ShowUpdate(new UpdateInfo { Version = new Version(1, 2, 0), Tag = "v1.2.0", Notes = "- เพิ่มระบบอัปเดตอัตโนมัติ\n- แก้ Defender แจ้งไวรัสผิด\n- ไม่จับโปรแกรมที่มีลายเซ็นดิจิทัลถูกต้อง", ExeUrl = "x", Sha256 = "x", PageUrl = "x" });
                Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                var uf = Application.OpenForms.Cast<Form>().Last();
                using (var ub = new Bitmap(uf.Width, uf.Height)) { using (var g = Graphics.FromImage(ub)) g.CopyFromScreen(uf.Location, Point.Empty, uf.Size); ub.Save(Path.ChangeExtension(args[1], ".update.png")); }
                uf.Close();
                f.Dispose();
                Portable.Root = "E:\\";
                var pf = new MainForm(false, true, true);
                pf.Show(); pf.Activate(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var pb = new Bitmap(pf.Width, pf.Height)) { using (var g = Graphics.FromImage(pb)) g.CopyFromScreen(pf.Location, Point.Empty, pf.Size); pb.Save(Path.ChangeExtension(args[1], ".portable.png")); }
                pf.PreviewResult(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var pb = new Bitmap(pf.Width, pf.Height)) { using (var g = Graphics.FromImage(pb)) g.CopyFromScreen(pf.Location, Point.Empty, pf.Size); pb.Save(Path.ChangeExtension(args[1], ".portable-result.png")); }
                pf.Dispose();
                Toast.Show("เจอไวรัสในแฟลชไดรฟ์ E: แต่ไม่ต้องห่วง!", "เราจัดการให้เรียบร้อยแล้ว กักไวรัสไว้ 6 ไฟล์ และกู้ไฟล์ที่โดนซ่อนกลับมาให้ 3 รายการ\nเปิดใช้งานแฟลชไดรฟ์ต่อได้เลย", 2, "Leelawadee UI", () => { });
                Application.DoEvents(); Thread.Sleep(300); Application.DoEvents();
                foreach (Form tf in Application.OpenForms.Cast<Form>().ToList())
                    using (var bmp = new Bitmap(tf.Width, tf.Height)) { tf.DrawToBitmap(bmp, new Rectangle(0, 0, tf.Width, tf.Height)); bmp.Save(Path.ChangeExtension(args[1], ".toast.png")); }
                return 0;
            }

            // เปิดจากแฟลชไดรฟ์ หรือ /portable X:  (ดู Portable.cs)
            if (Portable.Wanted(args)) return Portable.Start(args);

            bool created;
            using (var m = new Mutex(true, "UsbGuard_SingleInstance", out created))
            {
                if (!created) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool hidden = args.Any(a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));
                Application.Run(new MainForm(hidden));
            }
            return 0;
        }

        // /lock X: [/convert] [/reformat]   /unlock X:   /lockstatus X:   /restore X: <โฟลเดอร์ชุดสำรอง>   (exit 0 = สำเร็จ)
        // /reformat = ยอมให้สำรอง แล้ว format ไดรฟ์ exFAT เป็น NTFS; /backup <โฟลเดอร์> และ /hold <โฟลเดอร์> ใช้ทดสอบ (ต้องมี /allowfixed)
        // /allowfixed ใช้ทดสอบกับ VHD เท่านั้น (ยังไม่ยอมแตะไดรฟ์ Windows)
        static int LockCli(string[] args)
        {
            Func<string, bool> has = flag => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
            bool allowFixed = has("/allowfixed");
            Action<string> say = Console.WriteLine;
            try
            {
                string root = DriveLock.RequireUsable(args[1], allowFixed);
                if (args[0].Equals("/lockstatus", StringComparison.OrdinalIgnoreCase))
                {
                    say(DriveLock.IsLocked(root) ? "locked" : "unlocked");
                    return 0;
                }
                if (args[0].Equals("/unlock", StringComparison.OrdinalIgnoreCase))
                {
                    DriveLock.Unlock(root, allowFixed, say, say);
                    say("unlocked");
                    return 0;
                }
                if (DriveLock.IsLocked(root)) { say("locked"); return 0; }
                var fs = DriveLock.Decide(new DriveInfo(root).DriveFormat);
                if (fs == FsAction.Convert && !has("/convert")) { say("ไดรฟ์เป็น FAT/FAT32 ต้องแปลงเป็น NTFS ก่อน: ใส่ /convert ถ้ายอมให้แปลง (FAT32, use /convert)"); return 1; }
                if (fs == FsAction.Unsupported) { say("ล็อกไดรฟ์ชนิดนี้ไม่ได้ ต้อง format เป็น NTFS เอง (unsupported file system)"); return 1; }
                if (fs == FsAction.ExFat)
                {
                    if (!has("/reformat")) { say("ไดรฟ์เป็น exFAT ต้องสำรองไฟล์แล้ว format เป็น NTFS: ใส่ /reformat ถ้ายอม (exFAT, use /reformat)"); return 1; }
                    if (Portable.Wanted(args)) { say("แบบพกพา format ไม่ได้ ใช้โปรแกรมที่ติดตั้งในเครื่องของคุณ (not available in portable mode)"); return 1; }
                    say = Utf8Out();
                    var cancel = new CancelFlag();
                    Hold(args, allowFixed, cancel);
                    var id = DriveReformat.Identify(root, allowFixed);
                    new Scanner(say).ScanDrive(root, false);
                    string store = allowFixed ? Option(args, "/backup") : null;
                    var b = DriveReformat.Prepare(id, store ?? DriveReformat.DefaultBackupRoot, say, say, cancel);
                    say("backup: " + b.Folder);
                    DriveReformat.EraseAndRestore(id, b, allowFixed, cancel, () => { }, say, say);
                    DriveLock.Lock(root, allowFixed, say, say);
                    say("locked");
                    return 0;
                }
                new Scanner(say).ScanDrive(root, false);
                if (fs == FsAction.Convert) DriveLock.Convert(root, allowFixed, say, say);
                DriveLock.Lock(root, allowFixed, say, say);
                say("locked");
                return 0;
            }
            catch (Exception ex) { say("error: " + ex.Message); return 1; }
        }

        // ข้อความภาษาไทยที่ดักด้วยสคริปต์ต้องไม่เพี้ยน
        static Action<string> Utf8Out()
        {
            var o = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(o);
            return o.WriteLine;
        }

        static string Option(string[] args, string name)
        {
            int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        // ให้สคริปต์ทดสอบหยุดโปรแกรมระหว่างขั้นตอนได้: <dir>\<ขั้น>.hold = รอ, <dir>\cancel = กดยกเลิก
        static void Hold(string[] args, bool allowFixed, CancelFlag cancel)
        {
            string dir = allowFixed ? Option(args, "/hold") : null;
            if (dir == null) return;
            DriveReformat.Stage = stage =>
            {
                string hold = Path.Combine(dir, stage + ".hold");
                if (File.Exists(hold))
                {
                    File.WriteAllText(Path.Combine(dir, stage + ".at"), "");
                    while (File.Exists(hold)) Thread.Sleep(200);
                }
                if (File.Exists(Path.Combine(dir, "cancel"))) cancel.Requested = true;
            };
        }

        static int RestoreCli(string[] args)
        {
            bool allowFixed = args.Any(a => a.Equals("/allowfixed", StringComparison.OrdinalIgnoreCase));
            Action<string> say = Utf8Out();
            try
            {
                if (Portable.Wanted(args)) { say("แบบพกพาคืนไฟล์ไม่ได้ (not available in portable mode)"); return 1; }
                var b = Backup.Load(Path.GetFullPath(args[2]));
                if (b == null) { say("error: ไม่พบชุดสำรอง"); return 1; }
                Hold(args, allowFixed, new CancelFlag());
                string root = DriveLock.RequireUsable(args[1], allowFixed);
                DriveReformat.Resume(b, root, allowFixed, say, say);
                DriveLock.Lock(root, allowFixed, say, say);
                say("locked");
                return 0;
            }
            catch (Exception ex) { say("error: " + ex.Message); return 1; }
        }
    }

    // ไดรฟ์ที่กำลังทำงานอยู่: ห้าม สแกน / ล็อก / ปลดล็อก ไดรฟ์เดียวกันซ้อนกัน
    static class DriveBusy
    {
        public const string Locking = "กำลังล็อก...", Unlocking = "กำลังปลดล็อก...", Scanning = "กำลังสแกน...";
        public class Job { public string Action; public string Detail; }
        static readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        public static Action Changed;

        public static bool TryEnter(string root, string action)
        {
            lock (jobs) { if (jobs.ContainsKey(root)) return false; jobs[root] = new Job { Action = action, Detail = action }; }
            Raise(); return true;
        }
        public static void Update(string root, string action, string detail)
        {
            lock (jobs) jobs[root] = new Job { Action = action, Detail = detail };
            Raise();
        }
        public static void Leave(string root) { lock (jobs) jobs.Remove(root); Raise(); }
        public static Job Get(string root) { lock (jobs) { Job j; return jobs.TryGetValue(root, out j) ? j : null; } }
        public static bool AnyChanging { get { lock (jobs) return jobs.Values.Any(j => j.Action != Scanning); } }
        static void Raise() { if (Changed != null) Changed(); }
    }

    // ======================================================================
    //  Scanner: ตรวจ/ล้าง USB
    // ======================================================================
    // ตรวจลายเซ็นดิจิทัล (Authenticode) ของไฟล์ผ่าน WinVerifyTrust - แบบออฟไลน์ ไม่ต่อเน็ต
    static class Signature
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct FileInfo { public uint cbStruct; [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] public string path; public IntPtr hFile; public IntPtr known; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct Data
        {
            public uint cbStruct; public IntPtr policy; public IntPtr sip; public uint uiChoice; public uint revocation; public uint unionChoice;
            public IntPtr pFile; public uint stateAction; public IntPtr state; public IntPtr url; public uint provFlags; public uint uiContext; public IntPtr sigSettings;
        }
        [System.Runtime.InteropServices.DllImport("wintrust.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref Data data);
        static Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        static readonly string[] PeExt = { ".exe", ".dll", ".msi", ".scr", ".cpl", ".sys", ".ocx" };

        public static bool IsTrusted(string path)
        {
            if (!PeExt.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return false;
            IntPtr pFile = IntPtr.Zero;
            try
            {
                var fi = new FileInfo { cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(FileInfo)), path = path };
                pFile = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(typeof(FileInfo)));
                System.Runtime.InteropServices.Marshal.StructureToPtr(fi, pFile, false);
                var d = new Data
                {
                    cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Data)),
                    uiChoice = 2,          // WTD_UI_NONE
                    revocation = 0,        // WTD_REVOKE_NONE
                    unionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = pFile,
                    provFlags = 0x1000     // WTD_CACHE_ONLY_URL_RETRIEVAL (ไม่ออกเน็ต)
                };
                return WinVerifyTrust(IntPtr.Zero, ref GenericVerifyV2, ref d) == 0;
            }
            catch { return false; }
            finally
            {
                if (pFile != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.DestroyStructure(pFile, typeof(FileInfo));
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(pFile);
                }
            }
        }
    }

    class ScanResult { public bool Cancelled; public int Threats; public int Restored; public List<string> Items = new List<string>(); }

    class Scanner
    {
        readonly Action<string> log;
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "UsbGuard");
        public static string QuarantineDir { get { return Path.Combine(DataDir, "Quarantine"); } }

        static readonly HashSet<string> ScriptExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".scr", ".pif", ".com" };
        static readonly HashSet<string> RootOnlyExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".bat", ".cmd", ".ps1", ".exe", ".dll", ".cpl", ".msi", ".jar" };
        static readonly HashSet<string> ExecExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".exe", ".scr", ".pif", ".com", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".ps1", ".dll", ".cpl" };
        static readonly string[] DocExt = { ".jpg", ".jpeg", ".png", ".gif", ".pdf", ".doc", ".docx", ".xls", ".xlsx",
            ".ppt", ".pptx", ".txt", ".mp3", ".mp4", ".avi", ".zip", ".rar" };
        static readonly string[] LnkBadWords = { "cmd.exe", "cmd /", "cmd  /", "wscript", "cscript", "rundll32",
            "powershell", "mshta", "regsvr32", ".vbs", ".js", ".bat", "start ", "%comspec%" };
        static readonly string[] SkipDirs = { "System Volume Information" };

        public Scanner(Action<string> log) { this.log = log; }
        public Action<int, string> Progress;   // (จำนวนไฟล์ที่ตรวจแล้ว, ไฟล์ล่าสุด)
        int seen;

        public ScanResult ScanDrive(string root, bool runDefender)
        {
            var r = new ScanResult();
            root = Path.GetFullPath(root);
            if (!root.EndsWith("\\")) root += "\\";
            log("=== เริ่มสแกน " + root + " ===");
            string qdir = Path.Combine(QuarantineDir, DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "_" + SafeName(root));

            // 1) autorun.inf -> กักและสร้าง "วัคซีน"
            string ar = Path.Combine(root, "autorun.inf");
            if (File.Exists(ar)) { Quarantine(ar, qdir, "autorun.inf (Autorun worm)", r); }
            VaccinateAutorun(root);

            // 2) เดินทุกไฟล์ (จำกัดความลึก)
            var hiddenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Walk(root, root, 0, qdir, r, hiddenDirs, false);

            // 3) กู้ไฟล์/โฟลเดอร์ที่โดนซ่อน
            if (Cancel.Requested) { r.Cancelled = true; log("=== ยกเลิกการสแกน " + root + " (ไฟล์ที่กักไปแล้วยังอยู่ในที่กักกัน) ==="); return r; }
            r.Restored = Unhide(root, 0);
            if (r.Restored > 0) log("กู้ไฟล์/โฟลเดอร์ที่ถูกซ่อน: " + r.Restored + " รายการ");

            // 4) Windows Defender
            if (runDefender && !Cancel.Requested) DefenderScan(root, r);
            if (Cancel.Requested) { r.Cancelled = true; log("=== ยกเลิกการสแกน " + root + " ==="); return r; }

            log("=== สแกนเสร็จ " + root + " : พบภัย " + r.Threats + " รายการ ===");
            return r;
        }

        void Walk(string dir, string root, int depth, string qdir, ScanResult r, HashSet<string> hiddenDirs, bool inHidden)
        {
            if (depth > 12 || Cancel.Requested) return;
            string[] files, dirs;
            try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
            catch (Exception) { return; }

            bool isRoot = depth == 0;
            var dirNames = new HashSet<string>(dirs.Select(d => Path.GetFileName(d)), StringComparer.OrdinalIgnoreCase);

            foreach (var f in files)
            {
                if (Cancel.Requested) return;
                seen++;
                if (Progress != null && seen % 20 == 0) Progress(seen, f);
                string reason = Classify(f, isRoot, inHidden, dirNames);
                if (reason != null) Quarantine(f, qdir, reason, r);
            }

            foreach (var d in dirs)
            {
                string name = Path.GetFileName(d);
                if (SkipDirs.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (isRoot && name.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase)) continue;
                bool h = false;
                try { var a = File.GetAttributes(d); h = (a & FileAttributes.Hidden) != 0 || (a & FileAttributes.System) != 0; }
                catch { }
                // RECYCLER / $RECYCLE.BIN บน USB มักเป็นที่ซ่อนไวรัส ให้ถือว่า "ซ่อน"
                bool recycler = name.StartsWith("RECYCLER", StringComparison.OrdinalIgnoreCase) || name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase);
                Walk(d, root, depth + 1, qdir, r, hiddenDirs, inHidden || h || recycler);
            }
        }

        string Classify(string f, bool isRoot, bool inHidden, HashSet<string> dirNames)
        {
            string name = Path.GetFileName(f);
            string ext = Path.GetExtension(f);
            string noExt = Path.GetFileNameWithoutExtension(f);
            FileAttributes attr = 0;
            try { attr = File.GetAttributes(f); } catch { }
            bool hidden = (attr & (FileAttributes.Hidden | FileAttributes.System)) != 0;

            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                string bad = LnkSuspicious(f);
                if (bad != null) return "Shortcut virus (.lnk สั่งรัน " + bad + ")";
                if (isRoot && dirNames.Contains(noExt)) return "Shortcut ปลอมชื่อเหมือนโฟลเดอร์";
                return null;
            }
            if (ExecExt.Contains(ext))
            {
                // ตัว USB Guard เองที่ใส่ไว้ในไดรฟ์: เทียบด้วย SHA-256 ไม่ใช่ชื่อไฟล์
                if (Portable.IsSelf(f)) return null;
                // นามสกุลซ้อน เช่น photo.jpg.exe
                string inner = Path.GetExtension(noExt);
                if (DocExt.Contains(inner, StringComparer.OrdinalIgnoreCase)) return "ไฟล์ปลอมนามสกุล (" + name + ")";
                // โปรแกรมที่มีลายเซ็นดิจิทัลถูกต้อง (เช่น โปรแกรมที่ผู้ผลิต USB แถมมา) -> ไม่แตะ
                if (Signature.IsTrusted(f)) { log("[ข้าม] โปรแกรมมีลายเซ็นดิจิทัลถูกต้อง: " + f); return null; }
                // exe ชื่อเหมือนโฟลเดอร์ (ปลอมเป็นโฟลเดอร์)
                if (dirNames.Contains(noExt)) return "โปรแกรมปลอมชื่อเหมือนโฟลเดอร์";
                if (hidden) return "ไฟล์โปรแกรม/สคริปต์ที่ถูกซ่อน";
                if (inHidden) return "ไฟล์โปรแกรม/สคริปต์ในโฟลเดอร์ซ่อน";
                if (ScriptExt.Contains(ext)) return "ไฟล์สคริปต์อันตราย (" + ext + ")";
                if (isRoot && RootOnlyExt.Contains(ext) && LooksLikeInstaller(name)) return "ไฟล์ install ปลอมที่ root ของ USB";
                if (isRoot && (ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase)))
                    return "สคริปต์ที่ root ของ USB (" + ext + ")";
            }
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && isRoot && FileContains(f, "shellclassinfo", "clsid"))
                return "desktop.ini ที่ root (ใช้หลอกให้ไดรฟ์เปิดโปรแกรม)";
            return null;
        }

        static bool LooksLikeInstaller(string name)
        {
            string n = name.ToLowerInvariant();
            string[] w = { "install", "setup", "autorun", "usb", "drive", "removable", "open", "folder", "recycle", "flash", "disk", "data" };
            if (w.Any(x => n.Contains(x))) return true;
            // ชื่อแปลก: ว่าง, ช่องว่างล้วน, ขีดล่าง
            string b = Path.GetFileNameWithoutExtension(name).Trim('_', ' ', ' ', '.');
            return b.Length == 0;
        }

        static string LnkSuspicious(string f)
        {
            try
            {
                var info = new FileInfo(f);
                if (info.Length > 1024 * 1024) return null;
                byte[] b = File.ReadAllBytes(f);
                string a = Encoding.ASCII.GetString(b).ToLowerInvariant();
                string u = Encoding.Unicode.GetString(b).ToLowerInvariant();
                foreach (var w in LnkBadWords)
                    if (a.Contains(w) || u.Contains(w)) return w.Trim();
            }
            catch { }
            return null;
        }

        static bool FileContains(string f, params string[] words)
        {
            try
            {
                if (new FileInfo(f).Length > 64 * 1024) return false;
                string t = File.ReadAllText(f).ToLowerInvariant();
                return words.All(w => t.Contains(w));
            }
            catch { return false; }
        }

        void Quarantine(string f, string qdir, string reason, ScanResult r)
        {
            try
            {
                Directory.CreateDirectory(qdir);
                File.SetAttributes(f, FileAttributes.Normal);
                string dest = Path.Combine(qdir, SafeName(Path.GetFileName(f)) + "_" + r.Threats + ".quarantine");
                File.Copy(f, dest, true);
                File.Delete(f);
                File.AppendAllText(Path.Combine(qdir, "index.txt"), dest + "\t<- " + f + "\t" + reason + Environment.NewLine);
                r.Threats++;
                r.Items.Add(reason + ": " + f);
                log("[กักกัน] " + reason + " : " + f);
            }
            catch (Exception ex) { log("[ผิดพลาด] กักไม่ได้ " + f + " : " + ex.Message); }
        }

        void VaccinateAutorun(string root)
        {
            // สร้างโฟลเดอร์ชื่อ autorun.inf กันไม่ให้ไวรัสสร้างไฟล์ autorun.inf ได้อีก
            try
            {
                string p = Path.Combine(root, "autorun.inf");
                if (!Directory.Exists(p) && !File.Exists(p))
                {
                    Directory.CreateDirectory(p);
                    Directory.CreateDirectory(Path.Combine(p, "UsbGuard_Protected"));
                    File.SetAttributes(p, FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Directory);
                    log("ฉีดวัคซีน autorun.inf ให้ " + root);
                }
            }
            catch { }
        }

        int Unhide(string dir, int depth)
        {
            int n = 0;
            if (depth > 12) return 0;
            IEnumerable<string> entries;
            try { entries = Directory.GetFileSystemEntries(dir); } catch { return 0; }
            foreach (var e in entries)
            {
                string name = Path.GetFileName(e);
                if (SkipDirs.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)) continue;
                if (depth == 0 && name.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase)) continue; // วัคซีน
                try
                {
                    var a = File.GetAttributes(e);
                    bool isDir = (a & FileAttributes.Directory) != 0;
                    if ((a & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                    {
                        File.SetAttributes(e, a & ~(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly));
                        n++;
                    }
                    if (isDir) n += Unhide(e, depth + 1);
                }
                catch { }
            }
            return n;
        }

        void DefenderScan(string root, ScanResult r)
        {
            string mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
            if (!File.Exists(mp)) { log("ไม่พบ Windows Defender ข้ามขั้นตอนนี้"); return; }
            log("กำลังสแกนด้วย Windows Defender ...");
            try
            {
                // หมายเหตุ: path ที่ลงท้ายด้วย \ ก่อนเครื่องหมายคำพูด ต้องเป็น \\ ไม่งั้น \" จะกลายเป็นตัวอักษร " แล้ว Defender error
                var psi = new ProcessStartInfo(mp, "-Scan -ScanType 3 -File \"" + root.TrimEnd('\\') + "\\\\\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                var outText = new StringBuilder();
                using (var p = Process.Start(psi))
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outText) outText.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    var sw = Stopwatch.StartNew();
                    while (!p.WaitForExit(300))
                        if (Cancel.Requested || sw.Elapsed.TotalMinutes > 30) { try { p.Kill(); } catch { } log("[Defender] หยุดการสแกนแล้ว"); return; }
                    p.WaitForExit();
                    string o; lock (outText) o = outText.ToString();
                    // exit code 2 ใช้ทั้งตอน "เจอภัย" และตอน "error" ต้องดูข้อความประกอบด้วย
                    if (o.Contains("CmdTool: Failed")) log("[Defender] ตรวจซ้ำไม่สำเร็จ (ข้ามขั้นนี้)");
                    else if (p.ExitCode == 2 && !o.Contains("found no threats")) { r.Threats++; log("[Defender] พบและจัดการภัยคุกคามแล้ว (ดูใน Windows Security > Protection history)"); }
                    else log("[Defender] ไม่พบภัยเพิ่มเติม");
                }
            }
            catch (Exception ex) { log("[Defender] ผิดพลาด: " + ex.Message); }
        }

        static string SafeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '_' : c);
            return sb.ToString();
        }
    }

    // ======================================================================
    //  PcGuard: ป้องกัน/ล้างฝั่งเครื่อง (ไวรัสที่ติดเครื่องแล้ว)
    // ======================================================================
    class PcGuard
    {
        readonly Action<string> log;
        public PcGuard(Action<string> log) { this.log = log; }
        public readonly List<string> Failed = new List<string>();   // สิ่งที่พยายามจัดการแล้วไม่สำเร็จ

        static readonly string[] BadCmd = { "wscript", "cscript", ".vbs", ".vbe", ".js ", ".js\"", ".jse", ".wsf", "mshta" };

        public void Harden(bool blockWsh)
        {
            // ปิด AutoRun / AutoPlay ทุกไดรฟ์
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 0xFF);
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1);
            SetDword(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 0xFF);
            SetDword(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoAutorun", 1);
            // แสดงนามสกุลไฟล์ (กันโดนหลอกด้วย photo.jpg.exe)
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0);
            // ปิด Windows Script Host (ตัดตระกูล VBS/JS worm ทั้งหมด)
            SetDword(Registry.CurrentUser, @"Software\Microsoft\Windows Script Host\Settings", "Enabled", blockWsh ? 0 : 1);
            SetDword(Registry.LocalMachine, @"Software\Microsoft\Windows Script Host\Settings", "Enabled", blockWsh ? 0 : 1);
            log("ตั้งค่าป้องกันเครื่องแล้ว: ปิด AutoRun/AutoPlay, แสดงนามสกุลไฟล์" + (blockWsh ? ", บล็อก VBScript/JScript" : ""));
        }

        void SetDword(RegistryKey hive, string path, string name, int val)
        {
            try { using (var k = hive.CreateSubKey(path)) k.SetValue(name, val, RegistryValueKind.DWord); }
            catch { /* HKLM ต้องใช้สิทธิ์ admin - ข้ามถ้าไม่มี */ }
        }

        public int CleanPc()
        {
            int n = 0;
            log("=== ล้างเครื่อง: ตรวจ process / startup ===");
            n += KillBadProcesses();
            n += CleanRunKey(Registry.CurrentUser);
            n += CleanRunKey(Registry.LocalMachine);
            n += CleanStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup));
            n += CleanStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
            log("=== ล้างเครื่องเสร็จ: จัดการ " + n + " รายการ ===");
            return n;
        }

        static bool IsRemovable(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':') return false;
                return new DriveInfo(path.Substring(0, 1)).DriveType == DriveType.Removable;
            }
            catch { return false; }
        }

        static bool CmdIsBad(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return false;
            string c = cmd.ToLowerInvariant() + " ";
            if (BadCmd.Any(w => c.Contains(w))) return true;
            string exe = c.Trim().TrimStart('"');
            return IsRemovable(exe);
        }

        int KillBadProcesses()
        {
            int n = 0;
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CommandLine FROM Win32_Process"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        string name = (o["Name"] as string ?? "").ToLowerInvariant();
                        string exe = o["ExecutablePath"] as string ?? "";
                        string cmd = o["CommandLine"] as string ?? "";
                        bool bad = false;
                        if (name == "wscript.exe" || name == "cscript.exe" || name == "mshta.exe") bad = true;
                        else if (IsRemovable(exe)) bad = true;
                        else if ((name == "cmd.exe" || name == "powershell.exe") && cmd.Length > 2 && IsRemovableInText(cmd)) bad = true;
                        if (!bad) continue;
                        try
                        {
                            Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill();
                            log("[หยุด process] " + name + " : " + cmd);
                            n++;
                        }
                        catch (ArgumentException) { }   // จบไปเองแล้ว
                        catch (Exception ex) { Failed.Add("หยุดโปรแกรม " + name + " ไม่ได้: " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { log("ตรวจ process ไม่ได้: " + ex.Message); Failed.Add("ตรวจโปรแกรมที่กำลังทำงานไม่ได้"); }
            return n;
        }

        static bool IsRemovableInText(string t)
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try { if (d.DriveType == DriveType.Removable && t.IndexOf(d.Name, StringComparison.OrdinalIgnoreCase) >= 0) return true; }
                catch { }
            }
            return false;
        }

        int CleanRunKey(RegistryKey hive)
        {
            int n = 0;
            foreach (var path in new[] { @"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\RunOnce" })
            {
                try
                {
                    using (var k = hive.OpenSubKey(path, true))
                    {
                        if (k == null) continue;
                        foreach (var v in k.GetValueNames())
                        {
                            string cmd = Convert.ToString(k.GetValue(v));
                            if (v == "UsbGuard" || !CmdIsBad(cmd)) continue;
                            File.AppendAllText(Path.Combine(Scanner.DataDir, "removed_startup.txt"),
                                DateTime.Now + "\t" + hive.Name + "\\" + path + "\t" + v + "\t" + cmd + Environment.NewLine);
                            k.DeleteValue(v);
                            log("[ลบ startup] " + v + " = " + cmd);
                            n++;
                            QuarantineTargetOf(cmd);
                        }
                    }
                }
                catch (Exception ex) { Failed.Add("ล้าง " + hive.Name + "\\" + path + " ไม่ได้: " + ex.Message); }
            }
            return n;
        }

        int CleanStartupFolder(string dir)
        {
            int n = 0;
            if (!Directory.Exists(dir)) return 0;
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    bool bad = new[] { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".bat", ".cmd", ".scr", ".pif" }.Contains(ext);
                    if (ext == ".lnk")
                    {
                        string t = Encoding.Unicode.GetString(File.ReadAllBytes(f)).ToLowerInvariant() + Encoding.ASCII.GetString(File.ReadAllBytes(f)).ToLowerInvariant();
                        bad = BadCmd.Any(w => t.Contains(w.Trim('"', ' ')));
                    }
                    if (!bad) continue;
                    if (!MoveToQuarantine(f)) continue;
                    log("[ลบ startup] " + f);
                    n++;
                }
            }
            catch (Exception ex) { Failed.Add("ตรวจโฟลเดอร์เปิดอัตโนมัติ " + dir + " ไม่ได้: " + ex.Message); }
            return n;
        }

        void QuarantineTargetOf(string cmd)
        {
            // ดึง path ของไฟล์ .vbs/.js ที่ถูกเรียก แล้วกักไว้
            foreach (var part in cmd.Split('"'))
            {
                string p = Environment.ExpandEnvironmentVariables(part.Trim());
                foreach (var token in new[] { p }.Concat(p.Split(' ')))
                {
                    string ext = Path.GetExtension(token).ToLowerInvariant();
                    if ((ext == ".vbs" || ext == ".js" || ext == ".vbe" || ext == ".jse" || ext == ".wsf" || ext == ".hta") && File.Exists(token))
                    { if (MoveToQuarantine(token)) log("[กักกัน] " + token); }
                }
            }
        }

        bool MoveToQuarantine(string f)
        {
            try
            {
                string q = Path.Combine(Scanner.QuarantineDir, "PC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(q);
                File.SetAttributes(f, FileAttributes.Normal);
                string dest = Path.Combine(q, Path.GetFileName(f) + ".quarantine");
                // ชื่อซ้ำในวินาทีเดียวกันห้ามเขียนทับของเดิม
                for (int i = 1; File.Exists(dest); i++) dest = Path.Combine(q, Path.GetFileName(f) + "_" + i + ".quarantine");
                File.Copy(f, dest); File.Delete(f);
                File.AppendAllText(Path.Combine(q, "index.txt"), dest + "\t<- " + f + Environment.NewLine);
                return true;
            }
            catch (Exception ex)
            {
                log("ผิดพลาด: กักไม่ได้ " + f + " : " + ex.Message);
                Failed.Add("กักไฟล์ไม่ได้: " + f);
                return false;
            }
        }
    }

    // ======================================================================
    //  UI: หน้าต่างหลัก + System tray + ดักการเสียบ USB
    // ======================================================================
    partial class MainForm : Form
    {
        const int WM_DEVICECHANGE = 0x0219, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVTYP_VOLUME = 2;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly RichTextBox logBox = new RichTextBox();
        readonly Toggle chkStartup = new Toggle(), chkWsh = new Toggle(), chkDefender = new Toggle();
        // ---- สถานะด้านบน ----
        readonly Panel header = new Panel();
        readonly ShieldBadge badge = new ShieldBadge();
        readonly Label lblStatus = new Label(), lblSub = new Label(), lblCount = new Label();
        readonly Button btnCancel = new Button();
        readonly Label lblStep = new Label();           // บรรทัดเล็ก: ตอนนี้ทำอะไรอยู่
        readonly MarqueeBar marquee = new MarqueeBar(); // แถบวิ่ง
        bool busy;
        string uiFont, iconFont;
        readonly PcGuard pc;
        readonly bool startHidden;
        readonly string logFile;
        bool reallyExit;

        readonly bool preview, portable;
        public MainForm(bool startHidden) : this(startHidden, false) { }
        public MainForm(bool startHidden, bool preview) : this(startHidden, preview, false) { }
        public MainForm(bool startHidden, bool preview, bool portable)
        {
            this.portable = portable;
            this.preview = preview;
            this.startHidden = startHidden;
            Directory.CreateDirectory(Scanner.DataDir);
            logFile = Path.Combine(Scanner.DataDir, "UsbGuard.log");
            pc = new PcGuard(Log);

            uiFont = FontExists("Leelawadee UI") ? "Leelawadee UI" : "Tahoma";
            iconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : (FontExists("Segoe MDL2 Assets") ? "Segoe MDL2 Assets" : null);

            Text = "USB Guard";
            ClientSize = new Size(980, 680);
            MinimumSize = new Size(900, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font(uiFont, 10f);
            Icon = AppInfo.GetIcon(32);
            BackColor = Theme.Bg;
            DoubleBuffered = true;

            // ---------- ส่วนหัว: สถานะ ----------
            header.Dock = DockStyle.Top; header.Height = 132; header.Padding = Padding.Empty;
            badge.Bounds = new Rectangle(28, 26, 80, 80);
            lblStatus.Font = new Font(uiFont, 20f, FontStyle.Bold); lblStatus.ForeColor = Color.White; lblStatus.AutoSize = true; lblStatus.Location = new Point(126, 28); lblStatus.BackColor = Color.Transparent;
            lblSub.Font = new Font(uiFont, 11f); lblSub.ForeColor = Color.FromArgb(235, 255, 255, 255); lblSub.AutoSize = true; lblSub.Location = new Point(129, 74); lblSub.BackColor = Color.Transparent;
            lblCount.Font = new Font(uiFont, 10f); lblCount.ForeColor = Color.White; lblCount.AutoSize = true; lblCount.BackColor = Color.Transparent;
            lblCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            // ปุ่มยกเลิก (แสดงเฉพาะตอนกำลังสแกน/ตรวจ)
            btnCancel.Text = "ยกเลิก"; btnCancel.Size = new Size(110, 38); btnCancel.FlatStyle = FlatStyle.Flat; btnCancel.Visible = false;
            btnCancel.BackColor = Color.White; btnCancel.ForeColor = Theme.Primary; btnCancel.Font = new Font(uiFont, 10.5f, FontStyle.Bold); btnCancel.Cursor = Cursors.Hand;
            btnCancel.FlatAppearance.BorderSize = 0; btnCancel.FlatAppearance.MouseOverBackColor = Color.FromArgb(225, 235, 255);
            btnCancel.Click += (s, e) => { Cancel.Requested = true; btnCancel.Enabled = false; btnCancel.Text = "กำลังหยุด..."; Log("ผู้ใช้กดยกเลิก"); };
            // คลิกตัวนับเพื่อรีเซ็ต
            lblCount.Cursor = Cursors.Hand;
            new ToolTip().SetToolTip(lblCount, "นับรวมไฟล์ไวรัสที่กักไว้ และสิ่งที่แก้ในเครื่อง ตั้งแต่เริ่มใช้โปรแกรม\nคลิกเพื่อรีเซ็ตเป็น 0");
            lblCount.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "รีเซ็ตตัวนับ \"จับไวรัสได้ทั้งหมด\" กลับเป็น 0 ไหม?\n\n(ไม่กระทบไฟล์ที่กักกันไว้ และบันทึกการทำงาน)", "รีเซ็ตตัวนับ",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                SaveSetting("TotalThreats", 0);
                lblCount.Text = "จับไวรัสได้ทั้งหมด  0  ไฟล์";
                lblCount.Location = new Point(header.Width - lblCount.Width - 28, 20);
                Log("รีเซ็ตตัวนับเป็น 0");
            };
            lblStep.Font = new Font(uiFont, 9.5f); lblStep.ForeColor = Color.FromArgb(200, 225, 235, 255); lblStep.AutoSize = false; lblStep.AutoEllipsis = true;
            lblStep.Location = new Point(129, 100); lblStep.Size = new Size(560, 22); lblStep.BackColor = Color.Transparent; lblStep.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            marquee.Dock = DockStyle.Bottom;
            header.Controls.AddRange(new Control[] { badge, lblStatus, lblSub, lblCount, btnCancel, lblStep, marquee });
            header.Resize += (s, e) => { lblCount.Location = new Point(header.Width - lblCount.Width - 28, 20); btnCancel.Location = new Point(header.Width - btnCancel.Width - 28, 66); };
            SetStatus(Status.Safe, null, null);

            if (portable) { BuildPortable(); return; }

            // ---------- เนื้อหา ----------
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 20, 24, 12), BackColor = Theme.Bg };

            // การ์ดปุ่มหลัก 5 ใบ
            var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = 144, ColumnCount = 5, RowCount = 1, BackColor = Theme.Bg };
            for (int i = 0; i < 5; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
            cards.Controls.Add(Card("", "สแกนแฟลชไดรฟ์", "ตรวจและล้าง ทุกตัวที่เสียบอยู่", Theme.Primary, (s, e) => ScanAllAsync()), 0, 0);
            cards.Controls.Add(Card("", "เลือกโฟลเดอร์สแกน", "เลือกไดรฟ์ หรือโฟลเดอร์เอง", Theme.Primary, (s, e) => PickAndScan()), 1, 0);
            cards.Controls.Add(Card("", "ตรวจและล้างเครื่อง", "ไวรัส โฆษณา โปรแกรมแปลกๆ", Theme.Primary, (s, e) => CheckPcAsync()), 2, 0);
            cards.Controls.Add(Card("", "ไฟล์ที่ถูกกักกัน", "ดู/กู้คืนไฟล์ที่จับได้", Theme.Primary, (s, e) => { Directory.CreateDirectory(Scanner.QuarantineDir); Process.Start("explorer.exe", Scanner.QuarantineDir); }), 3, 0);
            cards.Controls.Add(Card("\uE72E", "ล็อกแฟลชไดรฟ์", "กันไวรัสเขียนลงไดรฟ์", Theme.Primary, (s, e) => ShowLockWindow()), 4, 0);

            // แถวล่าง: ตั้งค่า (ซ้าย) + กิจกรรม (ขวา)
            var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Bg, Padding = new Padding(0, 14, 0, 0) };
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));

            var settings = new RoundPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Padding = new Padding(20, 16, 20, 12) };
            var setFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
            setFlow.Controls.Add(SectionTitle("การตั้งค่า"));
            chkStartup.Checked = IsStartup();
            chkStartup.CheckedChanged += (s, e) => SetStartup(chkStartup.Checked);
            setFlow.Controls.Add(SettingRow(chkStartup, "เปิดเองตอนเปิดเครื่อง", "ป้องกันตลอดเวลาโดยไม่ต้องเปิดเอง"));
            chkWsh.Checked = GetSetting("BlockWsh", 1) == 1;
            chkWsh.CheckedChanged += (s, e) => { SaveSetting("BlockWsh", chkWsh.Checked ? 1 : 0); pc.Harden(chkWsh.Checked); };
            setFlow.Controls.Add(SettingRow(chkWsh, "บล็อกไฟล์สคริปต์ .vbs / .js", "ตัวการหลักของไวรัสซ่อนไฟล์ (แนะนำ)"));
            chkDefender.Checked = GetSetting("Defender", 1) == 1;
            chkDefender.CheckedChanged += (s, e) => SaveSetting("Defender", chkDefender.Checked ? 1 : 0);
            setFlow.Controls.Add(SettingRow(chkDefender, "ตรวจซ้ำด้วย Windows Defender", "จับไวรัสชนิดอื่นเพิ่ม แต่ช้าลงเล็กน้อย"));
            var links = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 0), BackColor = Color.White };
            links.Controls.Add(LinkBtn("", "วิธีใช้", (s, e) => ShowHelp()));
            links.Controls.Add(LinkBtn("", "เกี่ยวกับ", (s, e) => ShowAbout()));
            setFlow.Controls.Add(links);
            // ให้ทุกแถวกว้างเท่าการ์ดเสมอ (สวิตช์ชิดขวา ไม่ถูกตัด)
            setFlow.Resize += (s, e) =>
            {
                int w = setFlow.ClientSize.Width - setFlow.Padding.Horizontal - 10;
                foreach (Control row in setFlow.Controls) if (!(row is FlowLayoutPanel)) row.Width = w;
            };
            settings.Controls.Add(setFlow);

            var logCard = new RoundPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Padding = new Padding(20, 16, 12, 12) };
            logBox.Dock = DockStyle.Fill; logBox.ReadOnly = true; logBox.BorderStyle = BorderStyle.None; logBox.BackColor = Color.White;
            logBox.Font = new Font(uiFont, 9.5f); logBox.ForeColor = Theme.Text; logBox.DetectUrls = false;
            var logTitle = SectionTitle("กิจกรรมล่าสุด"); logTitle.Dock = DockStyle.Top;
            logCard.Controls.Add(logBox); logCard.Controls.Add(logTitle);

            lower.Controls.Add(settings, 0, 0); lower.Controls.Add(logCard, 1, 0);
            body.Controls.Add(lower); body.Controls.Add(cards);

            var footer = new Label { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
                Font = new Font(uiFont, 8.5f), Text = "USB Guard v" + AppInfo.Version + "  ·  Credit by " + AppInfo.Credit };
            Controls.Add(body); Controls.Add(footer); Controls.Add(header);

            var menu = new ContextMenuStrip();
            menu.Items.Add("เปิดหน้าต่าง", null, (s, e) => ShowMain());
            menu.Items.Add("สแกนและล้างแฟลชไดรฟ์ทั้งหมด", null, (s, e) => ScanAllAsync());
            menu.Items.Add("ตรวจและล้างเครื่อง", null, (s, e) => { ShowMain(); CheckPcAsync(); });
            menu.Items.Add("ล็อก / ปลดล็อกแฟลชไดรฟ์", null, (s, e) => ShowLockWindow());
            menu.Items.Add("วิธีใช้", null, (s, e) => ShowHelp());
            menu.Items.Add("เกี่ยวกับ", null, (s, e) => ShowAbout());
            menu.Items.Add("-");
            menu.Items.Add("ปิดโปรแกรม (หยุดป้องกัน)", null, (s, e) =>
            {
                if (DriveBusy.AnyChanging) { MessageBox.Show("กำลังล็อก/ปลดล็อกแฟลชไดรฟ์อยู่ รอให้เสร็จก่อนแล้วค่อยปิด", "USB Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                reallyExit = true; Close();
            });
            tray.Icon = AppInfo.GetIcon(SystemInformation.SmallIconSize.Width); tray.Text = "USB Guard - กำลังป้องกันอยู่"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += (s, e) => ShowMain();

            DriveBusy.Changed = RefreshLockWindow;

            Load += (s, e) =>
            {
                if (preview) { tray.Visible = false; Log("USB Guard เริ่มทำงาน - เฝ้าดูการเสียบ USB"); Log("[กักกัน] Shortcut virus (.lnk สั่งรัน cmd.exe) : E:\\USB Drive.lnk"); Log("=== สแกนเสร็จ E:\\ : พบภัย 1 รายการ ==="); SetStatus(Status.Busy, "กำลังตรวจเครื่อง...", "ใช้เวลาไม่กี่วินาที ใช้งานเครื่องต่อได้ตามปกติ"); return; }
                if (this.startHidden) BeginInvoke(new Action(Hide));
                Log("USB Guard เริ่มทำงาน - เฝ้าดูการเสียบ USB");
                if (Environment.GetCommandLineArgs().Any(a => a.Equals("/updated", StringComparison.OrdinalIgnoreCase)))
                    Notify("อัปเดตเป็น v" + AppInfo.Version + " เรียบร้อย", "USB Guard พร้อมป้องกันแล้ว", false);
                else
                    Notify("USB Guard พร้อมป้องกันแล้ว", "เสียบแฟลชไดรฟ์ได้เลย เราจะตรวจให้อัตโนมัติ", false);  // แจ้งครั้งเดียวตอนเปิดโปรแกรม
                // ตรวจอัปเดตอัตโนมัติ วันละครั้ง (รอ 20 วิหลังเปิด ไม่ให้แย่งตอนบูตเครื่อง)
                var upTimer = new System.Windows.Forms.Timer { Interval = 20000 };
                upTimer.Tick += (s2, e2) => { upTimer.Stop(); upTimer.Dispose();
                    int today = (int)(DateTime.UtcNow - new DateTime(2020, 1, 1)).TotalDays;
                    if (GetSetting("AutoUpdate", 1) == 1 && GetSetting("LastUpdateCheck", 0) != today) { SaveSetting("LastUpdateCheck", today); CheckUpdateAsync(false, null); } };
                upTimer.Start();
                WarnUnfinishedBackup();
                pc.Harden(chkWsh.Checked);
                if (HasOldRunKey() || IsStartup()) { SetStartup(true); chkStartup.Checked = IsStartup(); }  // ย้ายจากเวอร์ชันเก่า + อัปเดต path ถ้าย้าย/เปลี่ยนชื่อไฟล์
                if (!IsStartup() && GetSetting("FirstRun", 1) == 1) { SetStartup(true); chkStartup.Checked = true; SaveSetting("FirstRun", 0); }
                ScanAllAsync();
            };
            FormClosing += (s, e) =>
            {
                if (!reallyExit && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
                else tray.Visible = false;
            };
        }

        static bool FontExists(string name)
        {
            using (var f = new Font(name, 10f)) return f.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
        }

        // ---------- หน้าวิธีใช้: แท็บ + การ์ด ----------
        // แต่ละรายการ: ไอคอน, หัวข้อ, บรรทัดที่ 1 (อาการ/ใช้เมื่อ), บรรทัดที่ 2 (เราจัดการ/ผลลัพธ์)
        static readonly string[][] HelpCatch = {
            new[] { "\uE8B7", "ไวรัสซ่อนไฟล์ (Shortcut virus)", "ไฟล์ในแฟลชไดรฟ์หายหมด เหลือแต่ shortcut ชื่อเหมือนโฟลเดอร์", "กักไวรัสไว้ แล้วกู้ไฟล์งานกลับมาให้เห็นเหมือนเดิม" },
            new[] { "\uE896", "ไฟล์ install / setup ปลอม", "มีไฟล์ install.exe หรือชื่อแปลกๆ โผล่มาในแฟลชไดรฟ์", "กักไฟล์ไว้ ไม่ให้เผลอกดเปิด" },
            new[] { "\uE7BA", "ไวรัส autorun.inf", "ไวรัสรุ่นเก่าที่รันเองทันทีที่เสียบแฟลชไดรฟ์", "ปิด AutoRun ทั้งเครื่อง และใส่วัคซีนกันไวรัสสร้างไฟล์นี้อีก" },
            new[] { "\uE7C3", "ไฟล์ปลอมนามสกุล", "ไฟล์ชื่อแบบ รูป.jpg.exe หรือโปรแกรมที่ทำไอคอนเหมือนโฟลเดอร์", "กักไฟล์ไว้ และตั้งให้ Windows แสดงนามสกุลไฟล์เสมอ" },
            new[] { "\uE756", "สคริปต์อันตราย .vbs .js .bat", "ตัวการหลักของไวรัสซ่อนไฟล์เกือบทุกตัว", "กักไฟล์ไว้ และบล็อกไม่ให้ Windows รันไฟล์ .vbs/.js ได้เลย" },
            new[] { "\uE7F4", "ไวรัสที่ฝังอยู่ในเครื่องแล้ว", "เสียบแฟลชไดรฟ์ตัวไหน ก็ติดไวรัสกลับมาทุกครั้ง", "หยุดไวรัสที่กำลังทำงาน และลบออกจากการเปิดอัตโนมัติ" },
            new[] { "\uE774", "เบราว์เซอร์ถูกแอบเปลี่ยน", "เปิด Chrome / Edge แล้วเด้งไปเว็บโฆษณาหรือเว็บค้นหาแปลกๆ", "แก้ shortcut ของเบราว์เซอร์กลับเป็นปกติ" },
            new[] { "\uE71B", "โปรแกรมโฆษณา / โปรแกรมพ่วง", "มีโปรแกรมที่ไม่ได้ตั้งใจลง ติดมากับตัวติดตั้งฟรี", "เอาออกจากการเปิดอัตโนมัติ และบอกรายชื่อให้กดถอนได้ง่ายๆ" },
            new[] { "\uE9D9", "โปรแกรมแอบขุดเหมือง", "เครื่องช้า พัดลมดัง CPU ทำงานเต็มตลอด", "หยุดโปรแกรมและกักไฟล์ไว้" },
        };
        static readonly string[][] HelpButtons = {
            new[] { "\uE88E", "สแกนแฟลชไดรฟ์", "ปกติไม่ต้องกด เพราะโปรแกรมสแกนให้เองทันทีที่เสียบ", "ใช้เมื่ออยากตรวจซ้ำแฟลชไดรฟ์ที่เสียบอยู่" },
            new[] { "\uE72E", "ล็อกแฟลชไดรฟ์", "กด \"ล็อก\" ก่อนเอาไปเสียบเครื่องอื่น ไวรัสจะเขียนลงไดรฟ์ไม่ได้ (เปิดอ่านและก๊อปออกได้ปกติ)", "กลับมาแล้วกด \"ปลดล็อก\" โปรแกรมจะสแกนให้อีกรอบ" },
            new[] { "\uE838", "เลือกโฟลเดอร์สแกน", "เลือกไดรฟ์หรือโฟลเดอร์ใดก็ได้มาตรวจเอง", "เช่น ไฟล์ที่ก๊อปจากแฟลชไดรฟ์มาไว้ในเครื่องแล้ว" },
            new[] { "\uE7F4", "ตรวจและล้างเครื่อง", "กดเมื่อเครื่องดูแปลกๆ: โฆษณาเด้ง หน้าแรกเปลี่ยน เครื่องช้า", "ใช้เวลาไม่ถึง 10 วินาที แล้วสรุปผลให้ดู" },
            new[] { "\uE7B8", "ไฟล์ที่ถูกกักกัน", "ไฟล์ที่จับได้ไม่ได้ถูกลบทิ้ง แต่ย้ายมาเก็บไว้ที่นี่", "ถ้าจับผิด ก๊อปกลับไปแล้วลบ .quarantine ท้ายชื่อออก" },
            new[] { "\uE7E8", "เปิดเองตอนเปิดเครื่อง", "ป้องกันตลอดเวลาโดยไม่ต้องเปิดเอง", "แนะนำให้เปิดไว้" },
            new[] { "\uE756", "บล็อกไฟล์สคริปต์ .vbs / .js", "ต่อให้เผลอกดไฟล์ไวรัส ก็รันไม่ได้", "คนทั่วไปแทบไม่ได้ใช้ไฟล์ประเภทนี้ แนะนำให้เปิดไว้" },
            new[] { "\uE83D", "ตรวจซ้ำด้วย Windows Defender", "ให้ Defender ตรวจอีกรอบ เพื่อจับไวรัสชนิดอื่นเพิ่ม", "ช้าลงเล็กน้อยถ้าแฟลชไดรฟ์มีไฟล์เยอะ" },
        };
        static readonly string[][] HelpTips = {
            new[] { "\uE72E", "การล็อกไดรฟ์กันได้แค่ไหน", "กันไวรัสทั่วไปได้ แต่โปรแกรมสิทธิ์ admin ที่ตั้งใจแก้สิทธิ์ หรือการ format ยังผ่านได้ และ Mac / Linux อาจไม่สนใจการล็อก", "ถ้าต้องกันแบบเด็ดขาด ต้องใช้แฟลชไดรฟ์ที่มีสวิตช์ป้องกันการเขียน" },
            new[] { "\uE8A7", "กด X = ย่อเก็บ ยังป้องกันอยู่", "โปรแกรมจะไปอยู่ที่ไอคอนโล่มุมขวาล่าง", "ถ้าจะปิดจริง คลิกขวาที่ไอคอนโล่ แล้วเลือก \"ปิดโปรแกรม\"" },
            new[] { "\uE916", "ตอนสแกน อย่าเพิ่งเปิดไฟล์ในแฟลชไดรฟ์", "รอแจ้งเตือนมุมขวาล่างก่อน ใช้เวลาไม่กี่วินาที", "" },
            new[] { "\uE7BA", "โปรแกรม portable จะถูกหยุด", "โปรแกรมที่รันจากแฟลชไดรฟ์โดยตรงจะถูกหยุด เพราะไวรัสก็รันแบบนี้", "ให้ก๊อปมาไว้ในเครื่องก่อน แล้วค่อยเปิด" },
            new[] { "\uE83D", "ไวรัสร้ายแรง ให้ Windows Defender ดูแล", "เช่น ตัวขโมยรหัส หรือ ransomware", "USB Guard เน้นตัวน่ารำคาญ ส่วนตัวร้ายแรงให้ Defender (ฟรี มีในเครื่องอยู่แล้ว)" },
            new[] { "\uE9F9", "บันทึกการทำงาน", "ดูย้อนหลังได้ที่ C:\\ProgramData\\UsbGuard\\UsbGuard.log", "" },
        };

        public Form ShowHelp()
        {
            var f = new Form { Text = "วิธีใช้ USB Guard", ClientSize = new Size(760, 680), MinimumSize = new Size(620, 500), StartPosition = FormStartPosition.CenterScreen, Font = Font, Icon = Icon, BackColor = Theme.Bg };

            var list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(20, 6, 20, 16) };

            // แท็บด้านบน
            var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 64, BackColor = Theme.Bg, Padding = new Padding(20, 16, 20, 0) };
            var tabDefs = new[] {
                new { Name = "จับไวรัสอะไรได้บ้าง", Intro = "USB Guard ตรวจจับและจัดการสิ่งเหล่านี้ให้อัตโนมัติ", Items = HelpCatch, Green = true },
                new { Name = "ปุ่มและการตั้งค่า", Intro = "แต่ละปุ่มในหน้าหลักทำอะไร", Items = HelpButtons, Green = false },
                new { Name = "ข้อควรรู้", Intro = "เรื่องเล็กๆ ที่ช่วยให้ใช้งานได้ราบรื่น", Items = HelpTips, Green = false },
            };
            var tabButtons = new List<Button>();
            Action<int> select = null;
            select = idx =>
            {
                for (int i = 0; i < tabButtons.Count; i++)
                {
                    bool on = i == idx;
                    tabButtons[i].BackColor = on ? Theme.Primary : Color.White;
                    tabButtons[i].ForeColor = on ? Color.White : Theme.Text;
                    tabButtons[i].FlatAppearance.MouseOverBackColor = on ? Theme.Primary : Theme.PrimarySoft;
                }
                var def = tabDefs[idx];
                list.SuspendLayout();
                foreach (Control c in list.Controls.Cast<Control>().ToList()) { list.Controls.Remove(c); c.Dispose(); }
                int w = list.ClientSize.Width - list.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth;
                list.Controls.Add(new Label { Text = def.Intro, AutoSize = true, ForeColor = Theme.Muted, Font = new Font(uiFont, 10f), Margin = new Padding(2, 4, 0, 10) });
                foreach (var it in def.Items) list.Controls.Add(InfoCard(it, w, def.Green));
                list.ResumeLayout();
                list.AutoScrollPosition = Point.Empty;
            };
            for (int i = 0; i < tabDefs.Length; i++)
            {
                int idx = i;
                var b = new Button { Text = tabDefs[i].Name, AutoSize = true, Height = 38, FlatStyle = FlatStyle.Flat, Font = new Font(uiFont, 10f, FontStyle.Bold),
                    Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 0), Padding = new Padding(12, 0, 12, 0) };
                b.FlatAppearance.BorderSize = 1; b.FlatAppearance.BorderColor = Theme.Border;
                b.Click += (s, e) => select(idx);
                tabButtons.Add(b); tabs.Controls.Add(b);
            }

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Theme.Bg };
            var ok = PrimaryButton("เข้าใจแล้ว"); ok.Size = new Size(140, 40);
            bar.Resize += (s, e) => ok.Location = new Point(bar.Width - ok.Width - 20, 12);
            ok.Click += (s, e) => f.Close();
            bar.Controls.Add(ok);

            f.Controls.Add(list); f.Controls.Add(bar); f.Controls.Add(tabs);
            int current = 0;
            f.Shown += (s, e) => select(0);
            f.ResizeEnd += (s, e) => { int k = tabButtons.FindIndex(b => b.BackColor == Theme.Primary); select(k < 0 ? current : k); };
            f.Show();
            return f;
        }

        // ---------- อัปเดต ----------
        bool updateBusy;
        // manual = ผู้ใช้กดเอง (บอกผลเสมอ), ไม่งั้นเงียบถ้าไม่มีอะไรใหม่/เน็ตไม่มี
        void CheckUpdateAsync(bool manual, Button btn)
        {
            if (updateBusy) return;
            updateBusy = true;
            if (btn != null) { btn.Enabled = false; btn.Text = "กำลังตรวจ..."; }
            Async(() =>
            {
                UpdateInfo info = null; string err = null;
                try { info = Updater.Check(); } catch (Exception ex) { err = ex.Message; }
                finally { updateBusy = false; }
                BeginInvoke(new Action(() =>
                {
                    if (btn != null && !btn.IsDisposed) { btn.Enabled = true; btn.Text = "ตรวจหาอัปเดต"; }
                    if (err != null)
                    {
                        Log("ตรวจหาอัปเดตไม่สำเร็จ: " + err);
                        if (manual) MessageBox.Show(this, "ตรวจหาอัปเดตไม่สำเร็จ\nกรุณาเช็กอินเทอร์เน็ตแล้วลองใหม่", "ตรวจหาอัปเดต", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (info == null)
                    {
                        if (manual) MessageBox.Show(this, "คุณใช้เวอร์ชันล่าสุดแล้ว (v" + AppInfo.Version + ")", "ตรวจหาอัปเดต", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    Log("มีเวอร์ชันใหม่: " + info.Tag);
                    if (!manual && GetSettingStr("SkipVersion") == info.Tag) return;   // ผู้ใช้เลือกข้ามเวอร์ชันนี้
                    if (manual) ShowUpdate(info);
                    else Toast.Show("มีเวอร์ชันใหม่ " + info.Tag, "คลิกที่นี่เพื่อดูว่ามีอะไรใหม่และอัปเดต", 0, uiFont, () => ShowUpdate(info));
                }));
            });
        }

        const string UpdateWait = "กำลังล็อก/ปลดล็อกแฟลชไดรฟ์อยู่ รอให้เสร็จก่อนแล้วค่อยกดอัปเดต";
        public void ShowUpdate(UpdateInfo info)
        {
            var f = new Form { Text = "อัปเดต USB Guard", ClientSize = new Size(560, 480), StartPosition = FormStartPosition.CenterScreen, Font = Font, Icon = Icon,
                BackColor = Theme.Bg, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog };
            var head = new Label { Text = "มีเวอร์ชันใหม่  " + info.Tag, Font = new Font(uiFont, 16f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = true, Location = new Point(24, 20) };
            var sub = new Label { Text = "ตอนนี้คุณใช้ v" + AppInfo.Version + "  ·  อัปเดตแล้วโปรแกรมจะเปิดใหม่เอง (ใช้เวลาไม่กี่วินาที)", ForeColor = Theme.Muted, AutoSize = true, Location = new Point(26, 58) };
            var card = new RoundPanel { Bounds = new Rectangle(20, 90, 520, 290), Padding = new Padding(16, 12, 8, 12) };
            var notes = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Text, Font = new Font(uiFont, 10f), DetectUrls = false,
                Text = string.IsNullOrWhiteSpace(info.Notes) ? "(ไม่มีรายละเอียด)" : "มีอะไรใหม่\r\n\r\n" + info.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n") };
            card.Controls.Add(notes);
            var status = new Label { ForeColor = Theme.Muted, AutoSize = true, Location = new Point(24, 392) };
            var go = PrimaryButton("อัปเดตเลย"); go.Bounds = new Rectangle(396, 420, 144, 40);
            var later = new Button { Text = "ไว้ทีหลัง", Bounds = new Rectangle(280, 420, 106, 40), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Theme.Text, Cursor = Cursors.Hand };
            later.FlatAppearance.BorderColor = Theme.Border;
            var skip = new LinkLabel { Text = "ข้ามเวอร์ชันนี้", AutoSize = true, Location = new Point(24, 431), LinkColor = Theme.Muted };
            later.Click += (s, e) => f.Close();
            skip.Click += (s, e) => { SaveSettingStr("SkipVersion", info.Tag); f.Close(); };

            if (info.ExeUrl == null || info.Sha256 == null)
            {
                // ไม่มีไฟล์หรือไม่มี hash ให้ตรวจ -> ไม่ติดตั้งให้อัตโนมัติ ให้ไปโหลดเองจากหน้า GitHub
                status.Text = "เวอร์ชันนี้ต้องดาวน์โหลดเองจากหน้า GitHub";
                go.Text = "เปิดหน้าดาวน์โหลด";
                go.Click += (s, e) => { Process.Start(info.PageUrl); f.Close(); };
            }
            else go.Click += (s, e) =>
            {
                if (DriveBusy.AnyChanging) { MessageBox.Show(f, UpdateWait, "อัปเดต", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                go.Enabled = later.Enabled = false; skip.Enabled = false; f.ControlBox = false;
                status.Text = "กำลังดาวน์โหลด... 0%";
                Async(() =>
                {
                    try
                    {
                        string file = Updater.Download(info, p => BeginInvoke(new Action(() => { status.Text = "กำลังดาวน์โหลด... " + p + "%"; })));
                        if (DriveBusy.AnyChanging) throw new Exception(UpdateWait);   // เริ่มล็อกระหว่างดาวน์โหลด: ห้ามปิดโปรแกรมกลางคัน
                        BeginInvoke(new Action(() => { status.Text = "ตรวจไฟล์ผ่านแล้ว กำลังติดตั้ง..."; }));
                        Log("ดาวน์โหลด " + info.Tag + " และตรวจ SHA-256 ผ่านแล้ว กำลังติดตั้ง");
                        Updater.ApplyAndRestart(file);
                        BeginInvoke(new Action(() => { reallyExit = true; Close(); }));   // ปิดตัวเองให้สคริปต์สลับไฟล์
                    }
                    catch (Exception ex)
                    {
                        Log("อัปเดตไม่สำเร็จ: " + ex.Message);
                        BeginInvoke(new Action(() =>
                        {
                            status.Text = ""; go.Enabled = later.Enabled = skip.Enabled = true; f.ControlBox = true;
                            MessageBox.Show(f, "อัปเดตไม่สำเร็จ\n" + ex.Message, "อัปเดต", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }));
                    }
                });
            };
            f.Controls.AddRange(new Control[] { head, sub, card, status, go, later, skip });
            f.Show(); f.Activate();
        }

        void ShowAbout()
        {
            var f = new Form { Text = "เกี่ยวกับ", ClientSize = new Size(420, 420), StartPosition = FormStartPosition.CenterScreen,
                Font = Font, Icon = Icon, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, BackColor = Color.White };
            var b = new PictureBox { Image = AppInfo.GetIcon(128).ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(170, 28, 80, 80) };
            var title = new Label { Text = "USB Guard", Font = new Font(uiFont, 18f, FontStyle.Bold), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 118, 420, 40) };
            var ver = new Label { Text = "เวอร์ชัน " + AppInfo.Version, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 158, 420, 24) };
            var desc = new Label { Text = "โปรแกรมป้องกันและล้างไวรัสจากแฟลชไดรฟ์ สำหรับ Windows", ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 194, 420, 24) };
            var credit = new Label { Text = "Credit by " + AppInfo.Credit, Font = new Font(uiFont, 10.5f, FontStyle.Bold), ForeColor = Theme.Primary, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 228, 420, 26) };
            var upd = new Button { Text = "ตรวจหาอัปเดต", Bounds = new Rectangle(110, 272, 200, 38), FlatStyle = FlatStyle.Flat, BackColor = Theme.PrimarySoft, ForeColor = Theme.Primary, Font = new Font(uiFont, 10f, FontStyle.Bold), Cursor = Cursors.Hand };
            upd.FlatAppearance.BorderSize = 0;
            upd.Click += (s, e) => CheckUpdateAsync(true, upd);
            var auto = new CheckBox { Text = "ตรวจหาอัปเดตอัตโนมัติวันละครั้ง", AutoSize = true, ForeColor = Theme.Muted, Checked = GetSetting("AutoUpdate", 1) == 1 };
            auto.Location = new Point((420 - auto.PreferredSize.Width) / 2, 318);
            auto.CheckedChanged += (s, e) => SaveSetting("AutoUpdate", auto.Checked ? 1 : 0);
            var ok = PrimaryButton("ปิด"); ok.Bounds = new Rectangle(150, 362, 120, 38);
            ok.Click += (s, e) => f.Close();
            f.AcceptButton = ok; f.CancelButton = ok;
            f.Controls.AddRange(new Control[] { b, title, ver, desc, credit, upd, auto, ok });
            f.Show();
        }

        // การ์ด 1 รายการ: ไอคอนในวงกลม + หัวข้อ + 2 บรรทัด
        Control InfoCard(string[] it, int width, bool catchStyle)
        {
            var p = new RoundPanel { Width = width, Margin = new Padding(0, 0, 0, 10) };
            Color accent = catchStyle ? Theme.Safe : Theme.Primary;
            var ic = new Label { Text = iconFont != null ? it[0] : "●", Font = new Font(iconFont ?? uiFont, 15f), ForeColor = accent, BackColor = catchStyle ? Color.FromArgb(232, 247, 237) : Theme.PrimarySoft,
                TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(16, 16, 44, 44) };
            using (var gp = new System.Drawing.Drawing2D.GraphicsPath()) { gp.AddEllipse(0, 0, 44, 44); ic.Region = new Region(gp); }
            int tx = 76, tw = width - tx - 18;
            var t = new Label { Text = it[1], Font = new Font(uiFont, 11f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = true, MaximumSize = new Size(tw, 0), Location = new Point(tx, 14), BackColor = Color.White };
            p.Controls.Add(ic); p.Controls.Add(t);
            int y = t.Top + t.PreferredHeight + 4;
            if (it[2].Length > 0)
            {
                var a = new Label { Text = (catchStyle ? "อาการ:  " : "") + it[2], Font = new Font(uiFont, 9.5f), ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(tw, 0), Location = new Point(tx + 1, y), BackColor = Color.White };
                p.Controls.Add(a); y += a.PreferredHeight + 3;
            }
            if (it[3].Length > 0)
            {
                var b = new Label { Text = (catchStyle ? "✓  " : "") + it[3], Font = new Font(uiFont, 9.5f, catchStyle ? FontStyle.Bold : FontStyle.Regular), ForeColor = catchStyle ? Theme.Safe : Theme.Text,
                    AutoSize = true, MaximumSize = new Size(tw, 0), Location = new Point(tx + 1, y), BackColor = Color.White };
                p.Controls.Add(b); y += b.PreferredHeight + 3;
            }
            p.Height = Math.Max(76, y + 14);
            return p;
        }

        Button PrimaryButton(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Theme.Primary, ForeColor = Color.White, Font = new Font(uiFont, 10.5f, FontStyle.Bold), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 90, 200);
            return b;
        }

        // ---------- ตัวช่วยสร้าง UI ----------
        enum Status { Safe, Busy, Warn }

        System.Windows.Forms.Timer revertTimer;
        void SetStatus(Status st, string title, string sub)
        {
            Action a = () =>
            {
                // ผลลัพธ์ (ไม่ใช่สถานะปกติ) แสดงสักพักแล้วกลับเป็นหน้าปกติเอง: เจอไวรัส 1 นาที, ปลอดภัย 15 วิ
                if (revertTimer == null)
                {
                    revertTimer = new System.Windows.Forms.Timer();
                    revertTimer.Tick += (s2, e2) => { revertTimer.Stop(); SetStatus(Status.Safe, null, null); };
                }
                revertTimer.Stop();
                // แบบพกพา: ผลลัพธ์ค้างไว้ให้อ่าน และสถานะว่างต้องไม่บอกว่าเครื่องปลอดภัย
                bool idle = portable && st == Status.Safe && title == null;
                if (!portable && st != Status.Busy && title != null) { revertTimer.Interval = st == Status.Warn ? 60000 : 15000; revertTimer.Start(); }
                Color c = idle ? Theme.Primary : st == Status.Safe ? Theme.Safe : st == Status.Busy ? Theme.Primary : Theme.Warn;
                header.BackColor = c; badge.Color = c; badge.Mode = (int)st; badge.Invalidate();
                lblStatus.Text = title ?? (idle ? "USB Guard แบบพกพา" : st == Status.Safe ? "เครื่องของคุณปลอดภัย" : st == Status.Busy ? "กำลังสแกน..." : "พบไวรัสและล้างเรียบร้อย");
                lblSub.Text = sub ?? (idle ? PortableIdle : st == Status.Safe ? "กำลังป้องกันอยู่ · เสียบแฟลชไดรฟ์ได้เลย ระบบจะสแกนให้อัตโนมัติ"
                                    : st == Status.Busy ? "อย่าเพิ่งเปิดไฟล์ในแฟลชไดรฟ์จนกว่าจะสแกนเสร็จ"
                                    : "ไฟล์อันตรายถูกย้ายไปกักกันแล้ว ไฟล์งานของคุณถูกกู้กลับมา");
                lblCount.Text = "จับไวรัสได้ทั้งหมด  " + GetSetting("TotalThreats", 0) + "  ไฟล์";
                lblCount.Location = new Point(header.Width - lblCount.Width - 28, 20);
                btnCancel.Location = new Point(header.Width - btnCancel.Width - 28, 66);
                btnCancel.Visible = st == Status.Busy;
                busy = st == Status.Busy;
                marquee.Running = busy;
                lblStep.Visible = busy; if (busy) lblStep.Text = "กำลังเริ่ม...";
                if (st == Status.Busy) { btnCancel.Enabled = true; btnCancel.Text = "ยกเลิก"; btnCancel.BringToFront(); }
            };
            if (IsHandleCreated && InvokeRequired) BeginInvoke(a); else a();
        }

        public string DebugLayout()
        {
            var sb = new StringBuilder();
            Action<Control, int> walk = null;
            walk = (c, d) => { sb.AppendLine(new string(' ', d * 2) + c.GetType().Name + " " + c.Bounds + " client=" + c.ClientSize + " '" + (c.Text.Length > 15 ? c.Text.Substring(0, 15) : c.Text) + "'"); foreach (Control k in c.Controls) walk(k, d + 1); };
            walk(chkStartup.Parent.Parent, 0);
            return sb.ToString();
        }

        bool checking;
        void CheckPcAsync()
        {
            if (checking) return;
            checking = true;
            Async(() =>
            {
                try
                {
                    Cancel.Requested = false;
                    SetStatus(Status.Busy, "กำลังตรวจเครื่อง...", "ใช้เวลาไม่กี่วินาที ใช้งานเครื่องต่อได้ตามปกติ");
                    int n = pc.CleanPc();
                    var r = new PcCheck(Log).Run();
                    int total = n + r.Fixed.Count;
                    AddCount(total);
                    if (Cancel.Requested)
                    {
                        SetStatus(Status.Safe, "ยกเลิกการตรวจเครื่องแล้ว", total > 0 ? "แก้ไปแล้ว " + total + " รายการก่อนกดยกเลิก · กดตรวจใหม่ได้ทุกเมื่อ" : "กดตรวจใหม่ได้ทุกเมื่อ");
                        return;
                    }
                    bool issue = total > 0 || r.Apps.Count > 0;
                    SetStatus(issue ? Status.Warn : Status.Safe,
                        issue ? "ตรวจเครื่องเสร็จ แก้ไปแล้ว " + total + " รายการ" : "ตรวจเครื่องแล้ว ไม่พบสิ่งผิดปกติ",
                        r.Apps.Count > 0 ? "มีโปรแกรมน่ารำคาญ " + r.Apps.Count + " ตัวที่ควรถอนออก" : null);
                    BeginInvoke(new Action(() => ShowCheckResult(n, r)));
                }
                finally { checking = false; }
            });
        }

        void ShowCheckResult(int virusFixed, CheckReport r)
        {
            var f = new Form { Text = "ผลการตรวจเครื่อง", ClientSize = new Size(560, 520), StartPosition = FormStartPosition.CenterScreen, Font = Font, Icon = Icon, BackColor = Theme.Bg, MinimizeBox = false };
            var card = new RoundPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 12, 14) };
            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 20, 20, 0), BackColor = Theme.Bg };
            var t = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Text, DetectUrls = false };
            Action<string, Color, float, FontStyle> add = (s, c, size, st) => { t.SelectionFont = new Font(uiFont, size, st); t.SelectionColor = c; t.AppendText(s + "\n"); };

            int total = virusFixed + r.Fixed.Count;
            if (total == 0 && r.Apps.Count == 0) add("✔  เครื่องสะอาด ไม่พบอะไรผิดปกติ", Theme.Safe, 14f, FontStyle.Bold);
            if (total > 0)
            {
                add("✔  แก้ให้แล้ว " + total + " รายการ", Theme.Safe, 13f, FontStyle.Bold);
                if (virusFixed > 0) add("   •  หยุด/ลบไวรัสสคริปต์ที่ฝังในเครื่อง " + virusFixed + " รายการ", Theme.Text, 10.5f, FontStyle.Regular);
                foreach (var x in r.Fixed) add("   •  " + x, Theme.Text, 10.5f, FontStyle.Regular);
                add("", Theme.Text, 6f, FontStyle.Regular);
            }
            if (r.Apps.Count > 0)
            {
                add("⚠  โปรแกรมน่ารำคาญที่ควรถอนออก", Theme.Warn, 13f, FontStyle.Bold);
                add("   โปรแกรมพวกนี้มักติดมากับตัวติดตั้งฟรี ทำให้มีโฆษณาหรือเครื่องช้า", Theme.Muted, 9.5f, FontStyle.Regular);
                foreach (var x in r.Apps) add("   •  " + x, Theme.Text, 10.5f, FontStyle.Regular);
                add("   กดปุ่ม \"ไปหน้าถอนโปรแกรม\" แล้วค้นหาชื่อด้านบน กด Uninstall", Theme.Muted, 9.5f, FontStyle.Regular);
                add("", Theme.Text, 6f, FontStyle.Regular);
            }
            add("ไฟล์ที่ลบจะถูกเก็บไว้ในโฟลเดอร์กักกัน กู้คืนได้เสมอ", Theme.Muted, 9f, FontStyle.Regular);
            card.Controls.Add(t); wrap.Controls.Add(card);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 70, BackColor = Theme.Bg, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(14, 15, 14, 0) };
            var ok = PrimaryButton("ปิด"); ok.Size = new Size(110, 40); ok.Click += (s, e) => f.Close();
            bar.Controls.Add(ok);
            if (r.Apps.Count > 0)
            {
                var un = PrimaryButton("ไปหน้าถอนโปรแกรม"); un.Size = new Size(190, 40); un.BackColor = Theme.Warn;
                un.FlatAppearance.MouseOverBackColor = Color.FromArgb(200, 70, 10);
                un.Click += (s, e) => { try { Process.Start("ms-settings:appsfeatures"); } catch { Process.Start("appwiz.cpl"); } };
                bar.Controls.Add(un);
            }
            f.Controls.Add(wrap); f.Controls.Add(bar);
            f.Shown += (s, e) => t.Select(0, 0);
            f.Show(); f.Activate();
        }

        void AddCount(int n) { if (n > 0) SaveSetting("TotalThreats", GetSetting("TotalThreats", 0) + n); }

        Control Card(string glyph, string title, string desc, Color accent, EventHandler click)
        {
            var p = new RoundPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Cursor = Cursors.Hand, Padding = new Padding(18, 16, 12, 12) };
            var ic = new Label { Text = iconFont != null ? glyph : "●", Font = new Font(iconFont ?? uiFont, 20f), ForeColor = accent, AutoSize = true, Location = new Point(18, 16), BackColor = Color.White };
            var t = new Label { Text = title, Font = new Font(uiFont, 11f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = true, Location = new Point(14, 56), BackColor = Color.White };
            var d = new Label { Text = desc, Font = new Font(uiFont, 9f), ForeColor = Theme.Muted, AutoSize = false, Location = new Point(15, 84), BackColor = Color.White };
            p.Resize += (s, e) => d.Size = new Size(Math.Max(10, p.Width - 24), Math.Max(10, p.Height - 90));   // ให้ข้อความตัดบรรทัด ไม่โดนตัดหาย
            p.Controls.AddRange(new Control[] { ic, t, d });
            EventHandler enter = (s, e) => { p.Hover = true; p.Invalidate(); };
            EventHandler leave = (s, e) => { if (!p.ClientRectangle.Contains(p.PointToClient(Cursor.Position))) { p.Hover = false; p.Invalidate(); } };
            foreach (Control c in new Control[] { p, ic, t, d }) { c.Click += click; c.MouseEnter += enter; c.MouseLeave += leave; c.Cursor = Cursors.Hand; }
            return p;
        }

        Label SectionTitle(string s)
        {
            return new Label { Text = s, Font = new Font(uiFont, 12f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = false, Height = 34, Width = 320, BackColor = Color.White };
        }

        Control SettingRow(Toggle tg, string title, string desc)
        {
            var row = new Panel { Width = 336, Height = 64, Margin = new Padding(0, 4, 0, 4), BackColor = Color.White };
            var t = new Label { Text = title, Font = new Font(uiFont, 10f, FontStyle.Bold), ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 6) };
            var d = new Label { Text = desc, Font = new Font(uiFont, 8.75f), ForeColor = Theme.Muted, AutoSize = true, Location = new Point(1, 32) };
            tg.Location = new Point(row.Width - tg.Width - 6, 16);
            tg.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            d.AutoSize = false; d.Height = 24; d.AutoEllipsis = true;
            t.AutoSize = false; t.Height = 24; t.AutoEllipsis = true;
            EventHandler fit = (s, e) => { int w = row.Width - tg.Width - 16; d.Width = w; t.Width = w; };
            row.Resize += fit; fit(null, null);
            EventHandler flip = (s, e) => tg.Checked = !tg.Checked;
            t.Click += flip; d.Click += flip;
            row.Controls.AddRange(new Control[] { t, d, tg });
            tg.BringToFront();
            return row;
        }

        Control LinkBtn(string glyph, string text, EventHandler click)
        {
            var b = new Button { Text = (iconFont != null ? "" : "") + text, AutoSize = true, Height = 36, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Primary,
                BackColor = Theme.PrimarySoft, Font = new Font(uiFont, 10f), Cursor = Cursors.Hand, Margin = new Padding(0, 0, 10, 0), Padding = new Padding(10, 2, 10, 2) };
            b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(214, 228, 255);
            b.Click += click;
            return b;
        }
        void ShowMain() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DEVICECHANGE && m.WParam.ToInt32() == DBT_DEVICEREMOVECOMPLETE) RefreshLockWindow();
            if (portable && m.Msg == WM_DEVICECHANGE && m.WParam.ToInt32() == DBT_DEVICEARRIVAL) RefreshLockWindow();   // ไม่สแกนไดรฟ์อื่นเอง
            else if (m.Msg == WM_DEVICECHANGE && m.WParam.ToInt32() == DBT_DEVICEARRIVAL && m.LParam != IntPtr.Zero)
            {
                int type = System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 4);
                if (type == DBT_DEVTYP_VOLUME)
                {
                    int mask = System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 12);
                    for (int i = 0; i < 26; i++)
                        if ((mask & (1 << i)) != 0)
                        {
                            string drive = ((char)('A' + i)) + ":\\";
                            Async(() => OnArrival(drive));
                        }
                }
            }
            base.WndProc(ref m);
        }

        void ScanAllAsync()
        {
            Async(() =>
            {
                var drives = DriveInfo.GetDrives().Where(d => { try { return d.DriveType == DriveType.Removable && d.IsReady; } catch { return false; } }).ToList();
                if (drives.Count == 0) { Log("ไม่พบ USB ที่เสียบอยู่"); return; }
                foreach (var d in drives) ScanOne(d.Name);
            });
        }

        static void WaitReady(string root)
        {
            for (int i = 0; i < 20; i++) { try { if (new DriveInfo(root).IsReady) break; } catch { } Thread.Sleep(250); }
        }

        void OnArrival(string drive)
        {
            if (DriveBusy.Get(drive) != null) return;   // การแปลงเป็น NTFS ทำให้ไดรฟ์ "เสียบใหม่" ได้
            WaitReady(drive);
            if (!DriveLock.IsLocked(drive)) Notify("กำลังตรวจแฟลชไดรฟ์ " + drive.TrimEnd('\\') + " ...", "รอสักครู่ อย่าเพิ่งเปิดไฟล์ในแฟลชไดรฟ์", false);
            ScanOne(drive);
            RefreshLockWindow();
        }

        // ไดรฟ์ล็อกอยู่สแกนไม่ได้ (ย้ายไฟล์ไปกักกันไม่ได้) -> บอกสถานะแทน
        void ShowLocked(string root)
        {
            string dn = root.TrimEnd('\\');
            Log(dn + " ล็อกอยู่ ไม่ต้องสแกน");
            SetStatus(Status.Safe, dn + " ล็อกอยู่", "ไวรัสเขียนลงไดรฟ์ไม่ได้ · กด \"ล็อกแฟลชไดรฟ์\" ถ้าจะปลดล็อก");
            if (IsHandleCreated) BeginInvoke(new Action(() => Toast.Show("แฟลชไดรฟ์ " + dn + " ล็อกอยู่", "กดตรงนี้ถ้าจะปลดล็อก", 0, uiFont, () => ShowLockWindow())));
        }

        void ScanOne(string root)
        {
            WaitReady(root);
            if (!DriveBusy.TryEnter(root, DriveBusy.Scanning)) return;
            try
            {
                if (DriveLock.IsLocked(root)) ShowLocked(root);
                else ScanCore(root);
            }
            finally { DriveBusy.Leave(root); }
        }

        // ผู้เรียกต้องจอง DriveBusy ของไดรฟ์นี้ไว้แล้ว
        ScanResult ScanCore(string root, bool quietWhenClean = false)
        {
            Cancel.Requested = false;
            SetStatus(Status.Busy, "กำลังสแกน " + root.TrimEnd('\\') + " ...", null);
            // หยุดไวรัสที่อาจรันอยู่ก่อน (แบบพกพาจะแก้เครื่องเฉพาะตอนกด "ล้างไวรัส" และยืนยันแล้ว)
            if (!portable) AddCount(pc.CleanPc());
            var sc = new Scanner(Log);
            sc.Progress = (n, file) => { if (IsHandleCreated) BeginInvoke(new Action(() => { if (busy) lblStep.Text = "▸ ตรวจไปแล้ว " + n.ToString("N0") + " ไฟล์  ·  " + Path.GetFileName(file); })); };
            var r = sc.ScanDrive(root, chkDefender.Checked);
            AddCount(r.Threats);
            if (r.Cancelled)
            {
                SetStatus(Status.Warn, "ยกเลิกการสแกน " + root.TrimEnd('\\') + " แล้ว", "ยังตรวจไม่ครบ แนะนำให้กด \"สแกนแฟลชไดรฟ์\" ใหม่ก่อนเปิดไฟล์");
                return r;
            }
            // แบบพกพา: เครื่องที่ไม่มี Defender พร้อมใช้ ห้ามขึ้นว่าปลอดภัย
            string weak = portable && chkDefender.Checked ? Defender.Read().Problem : null;
            if (r.Threats == 0 && weak != null)
            {
                SetStatus(Status.Warn, "ไม่พบภัยตามกฎของ USB Guard", "ยืนยันไม่ได้ว่าปลอดภัย: " + weak);
                return r;
            }
            if (r.Threats > 0) SetStatus(Status.Warn, "พบไวรัสใน " + root.TrimEnd('\\') + " และล้างแล้ว", "กักกัน " + r.Threats + " ไฟล์ · กู้ไฟล์ที่ถูกซ่อนกลับมา " + r.Restored + " รายการ");
            else SetStatus(Status.Safe, root.TrimEnd('\\') + " ปลอดภัย", r.Restored > 0 ? "กู้ไฟล์ที่ถูกซ่อนกลับมา " + r.Restored + " รายการ" : portable ? "ไม่พบสิ่งผิดปกติในแฟลชไดรฟ์" : "ไม่พบสิ่งผิดปกติ · กำลังป้องกันอยู่");
            string dn = root.TrimEnd('\\');
            if (r.Threats > 0) Notify("เจอไวรัสในแฟลชไดรฟ์ " + dn + " แต่ไม่ต้องห่วง!",
                "เราจัดการให้เรียบร้อยแล้ว กักไวรัสไว้ " + r.Threats + " ไฟล์" + (r.Restored > 0 ? " และกู้ไฟล์ที่โดนซ่อนกลับมาให้ " + r.Restored + " รายการ" : "") + "\nเปิดใช้งานแฟลชไดรฟ์ต่อได้เลย", true);
            else if (!quietWhenClean && !portable) Notify("แฟลชไดรฟ์ " + dn + " ปลอดภัย ใช้งานได้เลย", r.Restored > 0 ? "กู้ไฟล์ที่โดนซ่อนกลับมาให้ " + r.Restored + " รายการ" : "ตรวจแล้ว ไม่พบไวรัส", false);
            return r;
        }

        void PickAndScan()
        {
            using (var d = new FolderBrowserDialog { Description = "เลือกไดรฟ์หรือโฟลเดอร์ที่จะสแกน" })
                if (d.ShowDialog(this) == DialogResult.OK) { string p = d.SelectedPath; Async(() => ScanPicked(p)); }
        }

        void ScanPicked(string path)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path));
            if (DriveLock.IsLocked(root))
            {
                BeginInvoke(new Action(() => MessageBox.Show(this, "ไดรฟ์ " + root.TrimEnd('\\') + " ล็อกอยู่ จึงสแกนไม่ได้\nถ้าจะสแกน ให้ปลดล็อกก่อน", "USB Guard", MessageBoxButtons.OK, MessageBoxIcon.Information)));
                return;
            }
            bool removable = false;
            try { removable = new DriveInfo(root).DriveType == DriveType.Removable; } catch (ArgumentException) { }   // โฟลเดอร์ในเครือข่าย
            if (removable && !DriveBusy.TryEnter(root, DriveBusy.Scanning)) { Log("ไดรฟ์ " + root.TrimEnd('\\') + " กำลังทำงานอยู่ รอให้เสร็จก่อน"); return; }
            try { new Scanner(Log).ScanDrive(path, chkDefender.Checked); }
            finally { if (removable) DriveBusy.Leave(root); }
        }

        // ---------- ล็อก / ปลดล็อกแฟลชไดรฟ์ ----------
        class DriveRow { public string Root, Name, Size, Fs; public bool Locked; }
        const string PreLockScan = "กำลังสแกนหาไวรัสก่อนล็อก...";
        Form lockForm;
        FlowLayoutPanel lockList;
        List<DriveRow> lockRows = new List<DriveRow>();                  // ใช้บน UI thread เท่านั้น
        readonly Dictionary<string, string> lockNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int lockSeq;

        public Form ShowLockWindow()
        {
            if (lockForm != null && !lockForm.IsDisposed)
            {
                lockForm.Show(); lockForm.WindowState = FormWindowState.Normal; lockForm.Activate();
                RefreshLockWindow(); return lockForm;
            }
            var f = new Form { Text = "ล็อกแฟลชไดรฟ์", ClientSize = new Size(620, 480), MinimumSize = new Size(560, 380), StartPosition = FormStartPosition.CenterScreen,
                Font = Font, Icon = Icon, BackColor = Theme.Bg, MaximizeBox = false };
            var intro = new Label { Dock = DockStyle.Top, Height = 72, Padding = new Padding(22, 16, 22, 0), ForeColor = Theme.Text, Font = new Font(uiFont, 10.5f),
                Text = "กด \"ล็อก\" ก่อนออกจากบ้าน ไวรัสในเครื่องอื่นจะเขียนลงแฟลชไดรฟ์ไม่ได้ กลับมาแล้วกด \"ปลดล็อก\"" };
            var limit = new Label { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(22, 4, 22, 8), ForeColor = Theme.Muted, Font = new Font(uiFont, 8.75f),
                Text = "กันไวรัสทั่วไปได้ แต่ไม่ใช่การป้องกันเด็ดขาด: โปรแกรมที่ตั้งใจแก้สิทธิ์ หรือการ format ยังทำได้ และ Mac / Linux อาจไม่สนใจการล็อก" };
            lockList = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(20, 4, 20, 4) };
            f.Controls.Add(lockList); f.Controls.Add(limit); f.Controls.Add(intro);
            f.Resize += (s, e) => RenderLockRows();
            lockForm = f;
            f.Show(); f.Activate();
            RefreshLockWindow();
            return f;
        }

        void RefreshLockWindow()
        {
            if (!IsHandleCreated) return;
            if (InvokeRequired) { BeginInvoke(new Action(RefreshLockWindow)); return; }
            if (lockForm == null || lockForm.IsDisposed) return;
            if (preview)
            {
                // ข้อมูลตัวอย่างสำหรับ /uipreview ไม่อ่านไดรฟ์จริง
                lockRows = new List<DriveRow> {
                    new DriveRow { Root = "E:\\", Name = "WORK", Size = "14.9 GB", Fs = "FAT32" },
                    new DriveRow { Root = "F:\\", Name = "BACKUP", Size = "58.6 GB", Fs = "NTFS", Locked = true } };
                if (portable) lockRows.RemoveAt(1);
                RenderLockRows(); return;
            }
            int seq = ++lockSeq;
            var cached = lockRows.ToList();
            var busyRoots = ReformatRoots();
            Async(() =>
            {
                var rows = ReadDriveRows(cached, busyRoots);
                var backups = portable ? new List<Backup>() : DriveReformat.List(DriveReformat.DefaultBackupRoot);
                if (portable) rows = rows.Where(r => r.Root.Equals(Portable.Root, StringComparison.OrdinalIgnoreCase)).ToList();
                BeginInvoke(new Action(() =>
                {
                    if (seq != lockSeq) return;
                    lockRows = rows;
                    lockBackups = backups;
                    foreach (var k in lockNotes.Keys.ToList())
                        if (!rows.Any(r => r.Root.Equals(k, StringComparison.OrdinalIgnoreCase))) lockNotes.Remove(k);
                    RenderLockRows();
                }));
            });
        }

        static List<DriveRow> ReadDriveRows(List<DriveRow> cached, List<string> untouchable)
        {
            var rows = new List<DriveRow>();
            foreach (var d in DriveInfo.GetDrives())
            {
                var job = DriveBusy.Get(d.Name);
                var old = cached.FirstOrDefault(r => r.Root == d.Name);
                // ระหว่างสำรอง/format ห้ามแตะไดรฟ์จากหน้าต่าง (จะทำให้ format ไม่ได้)
                if (old != null && untouchable.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) { rows.Add(old); continue; }
                try
                {
                    if (d.DriveType != DriveType.Removable) continue;
                    if (d.IsReady)
                    {
                        // ระหว่างล็อกยังไม่ตรวจผ่าน จึงยังไม่ขึ้นว่า "ล็อกอยู่"
                        rows.Add(new DriveRow { Root = d.Name, Name = d.VolumeLabel, Size = (d.TotalSize / 1073741824.0).ToString("0.0") + " GB", Fs = d.DriveFormat,
                            Locked = (job == null || job.Action != DriveBusy.Locking) && DriveLock.IsLocked(d.Name) });
                        continue;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (job != null && old != null) rows.Add(old);   // กำลังแปลงไดรฟ์ หายไปชั่วคราว
            }
            return rows;
        }

        void RenderLockRows()
        {
            if (lockForm == null || lockForm.IsDisposed) return;
            lockList.SuspendLayout();
            foreach (Control c in lockList.Controls.Cast<Control>().ToList()) { lockList.Controls.Remove(c); c.Dispose(); }
            int w = lockList.ClientSize.Width - lockList.Padding.Horizontal - 4;
            var backups = lockBackups.Where(b => (b.Unfinished || b.Phase == Backup.Restored) && !DriveReformat.IsActive(b.Folder)).ToList();
            if (lockRows.Count == 0 && backups.Count == 0)
                lockList.Controls.Add(new Label { Text = "เสียบแฟลชไดรฟ์ก่อน", Font = new Font(uiFont, 14f, FontStyle.Bold), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Size = new Size(w, 160) });
            foreach (var row in lockRows) lockList.Controls.Add(LockRow(row, w));
            foreach (var b in backups.OrderByDescending(x => x.Unfinished)) lockList.Controls.Add(BackupRow(b, w));
            lockList.ResumeLayout();
        }

        Control LockRow(DriveRow row, int width)
        {
            var job = DriveBusy.Get(row.Root);
            string root = row.Root; bool locked = row.Locked;
            var p = new RoundPanel { Width = width, Height = 112, Margin = new Padding(0, 0, 0, 10) };
            int tw = width - 196;
            var title = new Label { Text = row.Root.TrimEnd('\\') + "  " + (string.IsNullOrEmpty(row.Name) ? "แฟลชไดรฟ์" : row.Name), Font = new Font(uiFont, 12.5f, FontStyle.Bold), ForeColor = Theme.Text,
                Bounds = new Rectangle(16, 10, tw, 28), AutoEllipsis = true, BackColor = Color.White };
            var state = new Label { Text = (row.Locked ? "ล็อกอยู่" : "ปลดล็อกอยู่") + "  ·  " + row.Size + "  ·  " + row.Fs, ForeColor = row.Locked ? Theme.Safe : Theme.Muted,
                Font = new Font(uiFont, 9.5f, row.Locked ? FontStyle.Bold : FontStyle.Regular), Bounds = new Rectangle(17, 40, tw, 22), BackColor = Color.White };
            string note;
            if (job != null) note = job.Detail;
            else if (!lockNotes.TryGetValue(row.Root, out note)) note = "";
            var info = new Label { Text = note, Font = new Font(uiFont, 9f), ForeColor = Theme.Primary, Bounds = new Rectangle(17, 64, tw, 40), BackColor = Color.White };
            var go = PrimaryButton(job != null ? job.Action : row.Locked ? "ปลดล็อก" : "ล็อก");
            go.Font = new Font(uiFont, job != null ? 10f : 14f, FontStyle.Bold);
            go.Bounds = new Rectangle(width - 166, 24, 150, 56);
            go.Enabled = job == null;
            if (job != null) go.BackColor = Theme.Border;
            go.Click += (s, e) => StartLockJob(root, !locked);
            p.Controls.AddRange(new Control[] { title, state, info, go });
            if (!portable && job == null && !row.Locked)
            {
                var put = new LinkLabel { Text = "ใส่ USB Guard ลงไดรฟ์นี้", AutoSize = true, Location = new Point(width - 166, 86), LinkColor = Theme.Primary, BackColor = Color.White, Font = new Font(uiFont, 8.75f) };
                put.Click += (s, e) => PutOnDrive(root);
                p.Controls.Add(put);
            }
            if (job != null && (job.Action == DriveBusy.Scanning || job.Detail == PreLockScan))
            {
                var cancel = new LinkLabel { Text = "ยกเลิกการสแกน", AutoSize = true, Location = new Point(width - 140, 86), LinkColor = Theme.Muted, BackColor = Color.White, Font = new Font(uiFont, 8.75f) };
                cancel.Click += (s, e) => { Cancel.Requested = true; cancel.Enabled = false; };
                p.Controls.Add(cancel);
            }
            CancelFlag flag = job != null ? ReformatCancel(root) : null;
            if (flag != null && job.Detail != PreLockScan)
            {
                var stop = new LinkLabel { Text = flag.Requested ? "กำลังยกเลิก..." : "ยกเลิก", Enabled = !flag.Requested, AutoSize = true, Location = new Point(width - 116, 86), LinkColor = Theme.Muted, BackColor = Color.White, Font = new Font(uiFont, 8.75f) };
                stop.Click += (s, e) => { flag.Requested = true; stop.Enabled = false; stop.Text = "กำลังยกเลิก..."; };
                p.Controls.Add(stop);
            }
            return p;
        }

        void PutOnDrive(string root)
        {
            if (!DriveBusy.TryEnter(root, DriveBusy.Locking)) return;   // กันล็อก/สแกนซ้อน และกันปิดโปรแกรมกลางคัน
            DriveBusy.Update(root, DriveBusy.Locking, "กำลังก๊อป USB Guard...");
            lockNotes.Remove(root);
            Async(() =>
            {
                string note = "ใส่ USB Guard ไม่สำเร็จ";
                try
                {
                    if (DriveLock.IsLocked(root)) { note = "ล็อกอยู่ ปลดล็อกก่อน"; return; }
                    Log("ใส่ USB Guard ลง " + Portable.CopyToDrive(root));
                    note = "ใส่แล้ว: เปิด " + root + "UsbGuard\\UsbGuard.exe";
                }
                catch (Exception ex) { Log("ผิดพลาด: ใส่ USB Guard ไม่สำเร็จ: " + ex.Message); Say("ใส่ USB Guard ลงไดรฟ์ไม่สำเร็จ\n\n" + ex.Message); }
                finally { BeginInvoke(new Action(() => { lockNotes[root] = note; DriveBusy.Leave(root); })); }
            });
        }

        void StartLockJob(string root, bool locking)
        {
            if (cleaning) return;
            if (portable && !locking && !pcCleaned && MessageBox.Show(Owner4Dialog(),
                "ยังไม่ได้ล้างเครื่องนี้ ถ้าเครื่องมีไวรัส มันอาจเขียนลงแฟลชไดรฟ์ทันทีที่ปลดล็อก\n\nแนะนำให้กด \"ล้างไวรัสในเครื่องนี้\" ก่อน ยืนยันจะปลดล็อกเลยไหม?",
                "ปลดล็อก", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (!DriveBusy.TryEnter(root, locking ? DriveBusy.Locking : DriveBusy.Unlocking)) return;
            lockNotes.Remove(root);
            Async(() =>
            {
                string note = null;
                try { note = locking ? DoLock(root) : DoUnlock(root); }
                catch (Exception ex)
                {
                    string dn = root.TrimEnd('\\'), what = locking ? "ล็อก " : "ปลดล็อก ";
                    note = what + "ไม่สำเร็จ";
                    Log("ผิดพลาด: " + what + dn + " ไม่สำเร็จ: " + ex.Message);
                    SetStatus(Status.Warn, what + dn + " ไม่สำเร็จ", "ดูรายละเอียดในหน้าต่างที่ขึ้นมา");
                    Say(ex.Message);
                }
                finally
                {
                    BeginInvoke(new Action(() => { if (note != null) lockNotes[root] = note; DriveBusy.Leave(root); }));
                }
            });
        }

        // ---------- exFAT: สำรอง > format NTFS > คืนไฟล์ > ล็อก ----------
        List<Backup> lockBackups = new List<Backup>();                   // ใช้บน UI thread เท่านั้น
        readonly Dictionary<string, CancelFlag> reformats = new Dictionary<string, CancelFlag>(StringComparer.OrdinalIgnoreCase);

        CancelFlag ReformatCancel(string root) { lock (reformats) { CancelFlag f; return reformats.TryGetValue(root, out f) ? f : null; } }
        List<string> ReformatRoots() { lock (reformats) return reformats.Keys.ToList(); }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        static string IntroText(string dn, long used)
        {
            return "แฟลชไดรฟ์ " + dn + " เป็นแบบ exFAT ต้อง format เป็น NTFS ก่อนถึงจะล็อกได้\n\n" +
                "โปรแกรมจะ: สแกน > สำรองไฟล์ลงเครื่องนี้ > ตรวจสอบ > format > คืนไฟล์ > ล็อก\n\n" +
                "• ใช้เวลานาน ต้องมีพื้นที่ว่างในเครื่องประมาณ " + DriveReformat.Gb(used + Math.Max(200L * 1048576, used / 20)) + "\n" +
                "• ทุกอย่างในไดรฟ์จะถูกลบแล้วใส่กลับ (ไม่รวมถังขยะของไดรฟ์ และ System Volume Information)\n" +
                "• หลังจากนั้น Mac อ่านได้แต่เขียนไม่ได้ ทีวีหรือเครื่องเสียงรถบางรุ่นอ่าน NTFS ไม่ได้\n" +
                "• ห้ามถอดแฟลชไดรฟ์จนกว่าจะเสร็จ\n\nเริ่มเลยไหม?";
        }

        static string EraseText(string dn, string label, string size, int files, string folder)
        {
            return "สำรองไฟล์และตรวจแล้ว ขั้นต่อไปจะลบทุกอย่างในไดรฟ์นี้ (format)\n\n" +
                "ไดรฟ์: " + dn + "  " + (label.Length == 0 ? "(ไม่มีชื่อ)" : label) + "  ·  " + size + "\n" +
                "ไฟล์: " + files.ToString("N0") + " ไฟล์\n" +
                "ชุดสำรอง: " + folder + "\n\nformat แล้วคืนไฟล์เลยไหม? เริ่มแล้วยกเลิกไม่ได้";
        }

        // หน้าต่างถาม ปุ่มเริ่มต้นคือ "ไม่"
        Form AskForm(string title, string text, string yesText)
        {
            var f = new Form { Text = title, ClientSize = new Size(540, 330), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White, Font = Font, Icon = Icon };
            var body = new Label { Text = text, Bounds = new Rectangle(22, 18, 496, 240), ForeColor = Theme.Text, Font = new Font(uiFont, 10.5f) };
            var yes = PrimaryButton(yesText); yes.Bounds = new Rectangle(228, 272, 170, 40); yes.DialogResult = DialogResult.Yes;
            var no = new Button { Text = "ไม่", Bounds = new Rectangle(410, 272, 108, 40), DialogResult = DialogResult.No, FlatStyle = FlatStyle.Flat, ForeColor = Theme.Text, TabIndex = 0 };
            yes.TabIndex = 1;
            f.Controls.AddRange(new Control[] { body, yes, no });
            f.AcceptButton = no; f.CancelButton = no; f.ActiveControl = no;
            return f;
        }

        bool Ask(string title, string text, string yesText)
        {
            return (bool)Invoke(new Func<bool>(() => { using (var f = AskForm(title, text, yesText)) return f.ShowDialog(Owner4Dialog()) == DialogResult.Yes; }));
        }

        string DoReformat(string root)
        {
            string dn = root.TrimEnd('\\'), title = "ล็อกแฟลชไดรฟ์ " + root.TrimEnd('\\');
            var id = DriveReformat.Identify(root, false);
            var info = new DriveInfo(root);
            if (!Ask(title, IntroText(dn, info.TotalSize - info.TotalFreeSpace), "เริ่ม")) return "ยังไม่ได้ล็อก";

            var cancel = new CancelFlag();
            lock (reformats) reformats[root] = cancel;
            SetThreadExecutionState(0x80000001);   // ไม่ให้เครื่อง sleep ระหว่างทำงาน
            try
            {
                DriveBusy.Update(root, DriveBusy.Locking, PreLockScan);
                var scan = ScanCore(root, true);
                if (scan.Cancelled) return "ยกเลิกการสแกนแล้ว ยังไม่ได้ล็อก";

                SetStatus(Status.Busy, "กำลังล็อก " + dn + " ...", "อย่าถอดแฟลชไดรฟ์จนกว่าจะเสร็จ");
                Action<string> step = text => Step(root, DriveBusy.Locking, text);
                var b = DriveReformat.Prepare(id, DriveReformat.DefaultBackupRoot, step, Log, cancel);
                step("รอยืนยันก่อน format...");
                if (!Ask(title, EraseText(dn, id.Label, DriveReformat.Gb(id.Size), b.Files, b.Folder), "ลบและคืนไฟล์"))
                {
                    SetStatus(Status.Safe, null, null);
                    Say("ยังไม่ได้ format ไฟล์ในไดรฟ์อยู่เหมือนเดิม\n\nชุดสำรองยังอยู่ที่ (ลบเองได้ถ้าไม่ต้องการ)\n" + b.Folder);
                    return "ยังไม่ได้ล็อก";
                }
                DriveReformat.EraseAndRestore(id, b, false, cancel, () => { lock (reformats) reformats[root] = null; }, step, Log);
                DriveLock.Lock(root, false, step, Log);

                Log(dn + " ล็อกแล้ว (ชุดสำรองอยู่ที่ " + b.Folder + ")");
                SetStatus(Status.Safe, dn + " ล็อกแล้ว", "ไฟล์กลับครบแล้ว ชุดสำรองยังอยู่ในเครื่อง ลบได้ในหน้าต่างล็อก");
                return "ล็อกแล้ว ถอดไปใช้ข้างนอกได้เลย";
            }
            catch (OperationCanceledException)
            {
                SetStatus(Status.Safe, null, null);
                Say("ยกเลิกแล้ว ยังไม่ได้ format ไฟล์ในไดรฟ์อยู่เหมือนเดิม");
                return "ยกเลิกแล้ว ยังไม่ได้ล็อก";
            }
            finally
            {
                lock (reformats) reformats.Remove(root);
                SetThreadExecutionState(0x80000000);
            }
        }

        Control BackupRow(Backup b, int width)
        {
            var p = new RoundPanel { Width = width, Height = 112, Margin = new Padding(0, 0, 0, 10) };
            int tw = width - 196;
            var title = new Label { Text = "ชุดสำรอง " + (b.Label.Length == 0 ? "แฟลชไดรฟ์" : b.Label) + "  ·  " + DriveReformat.Gb(b.Bytes), Font = new Font(uiFont, 12f, FontStyle.Bold), ForeColor = Theme.Text,
                Bounds = new Rectangle(16, 10, tw, 28), AutoEllipsis = true, BackColor = Color.White };
            var state = new Label { Text = b.Unfinished ? "คืนไฟล์ยังไม่ครบ อย่าลบชุดนี้" : "คืนไฟล์ครบและตรวจแล้ว", ForeColor = b.Unfinished ? Theme.Warn : Theme.Safe,
                Font = new Font(uiFont, 9.5f, FontStyle.Bold), Bounds = new Rectangle(17, 40, tw, 22), BackColor = Color.White };
            var path = new Label { Text = b.Folder, Font = new Font(uiFont, 8.5f), ForeColor = Theme.Muted, Bounds = new Rectangle(17, 64, tw, 40), BackColor = Color.White };
            var go = PrimaryButton(b.Unfinished ? "คืนไฟล์อีกครั้ง" : "ลบชุดสำรอง");
            go.Bounds = new Rectangle(width - 166, 24, 150, 56);
            go.Click += (s, e) => { if (b.Unfinished) ResumeRestore(b); else DeleteBackup(b); };
            var open = new LinkLabel { Text = "เปิดโฟลเดอร์", AutoSize = true, Location = new Point(width - 130, 86), LinkColor = Theme.Primary, BackColor = Color.White, Font = new Font(uiFont, 8.75f) };
            open.Click += (s, e) => Process.Start("explorer.exe", "\"" + b.Folder + "\"");
            p.Controls.AddRange(new Control[] { title, state, path, go, open });
            return p;
        }

        void DeleteBackup(Backup b)
        {
            using (var f = AskForm("ลบชุดสำรอง", "ลบชุดสำรองนี้ถาวรไหม? กู้คืนไม่ได้\nเปิดดูไฟล์ในแฟลชไดรฟ์ให้แน่ใจก่อน\n\n" + b.Folder + "\n" + b.Files.ToString("N0") + " ไฟล์  ·  " + DriveReformat.Gb(b.Bytes), "ลบชุดสำรอง"))
                if (f.ShowDialog(Owner4Dialog()) != DialogResult.Yes) return;
            Async(() =>
            {
                try { DriveReformat.Delete(b, DriveReformat.DefaultBackupRoot); Log("ลบชุดสำรอง " + b.Folder); }
                catch (Exception ex) { Log("ผิดพลาด: ลบชุดสำรองไม่สำเร็จ: " + ex.Message); Say("ลบชุดสำรองไม่สำเร็จ\n\n" + ex.Message); }
                RefreshLockWindow();
            });
        }

        // ไดรฟ์ตัวเดิม (serial หลัง format) เลือกให้เลย ถ้าพิสูจน์ไม่ได้ให้ผู้ใช้เลือกเอง
        void ResumeRestore(Backup b)
        {
            var drives = DriveInfo.GetDrives().Where(d => { try { return d.DriveType == DriveType.Removable && d.IsReady; } catch (IOException) { return false; } }).ToList();
            if (drives.Count == 0) { Say("เสียบแฟลชไดรฟ์ที่จะคืนไฟล์ก่อน"); return; }
            string root = null;
            foreach (var d in drives)
            {
                try { var id = DriveReformat.Identify(d.Name, false, true); if (id.Serial == b.NewSerial && id.DiskId == b.DiskId) root = d.Name; }
                catch (LockException) { }
            }
            var f = AskForm("คืนไฟล์", "", "คืนไฟล์");
            var body = f.Controls.OfType<Label>().First();
            var pick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(22, 190, 496, 28) };
            foreach (var d in drives)
                pick.Items.Add(d.Name.TrimEnd('\\') + "  " + d.VolumeLabel + "  ·  " + DriveReformat.Gb(d.TotalSize) + "  ·  " + d.DriveFormat);
            pick.SelectedIndex = root == null ? -1 : drives.FindIndex(d => d.Name == root);
            body.Height = 160;
            body.Text = "คืนไฟล์ " + b.Files.ToString("N0") + " ไฟล์ จากชุดสำรอง " + b.Label + " ลงแฟลชไดรฟ์ แล้วล็อก\nไม่ format และไม่เขียนทับไฟล์ที่ต่างกัน\n\n"
                + (root == null ? "ยืนยันไม่ได้ว่าเป็นตัวเดิม เลือกไดรฟ์ปลายทางเอง:" : "พบไดรฟ์ตัวเดิม ตรวจอีกครั้งว่าถูกต้อง:");
            f.Controls.Add(pick);
            using (f)
                if (f.ShowDialog(Owner4Dialog()) != DialogResult.Yes || pick.SelectedIndex < 0) return;
            StartResume(b, drives[pick.SelectedIndex].Name);
        }

        void StartResume(Backup b, string root)
        {
            if (!DriveBusy.TryEnter(root, DriveBusy.Locking)) return;
            lockNotes.Remove(root);
            Async(() =>
            {
                string note = "คืนไฟล์ไม่สำเร็จ";
                SetThreadExecutionState(0x80000001);
                try
                {
                    Action<string> step = text => Step(root, DriveBusy.Locking, text);
                    DriveReformat.Resume(b, root, false, step, Log);
                    DriveLock.Lock(root, false, step, Log);
                    note = "คืนไฟล์ครบและล็อกแล้ว";
                    Log(root.TrimEnd('\\') + " " + note);
                }
                catch (Exception ex) { Log("ผิดพลาด: คืนไฟล์ไม่สำเร็จ: " + ex.Message); Say(ex.Message); }
                finally
                {
                    SetThreadExecutionState(0x80000000);
                    BeginInvoke(new Action(() => { lockNotes[root] = note; DriveBusy.Leave(root); }));
                }
            });
        }

        void WarnUnfinishedBackup()
        {
            if (!DriveReformat.List(DriveReformat.DefaultBackupRoot).Any(b => b.Unfinished)) return;
            Notify("มีไฟล์ที่ยังคืนลงแฟลชไดรฟ์ไม่ครบ", "เปิดหน้าต่างล็อกแฟลชไดรฟ์ แล้วกด \"คืนไฟล์อีกครั้ง\"", true);
            ShowLockWindow();
        }

        // ภาพหน้าจอของขั้นตอน exFAT สำหรับ /uipreview (ข้อมูลตัวอย่าง)
        public void PreviewReformat(string path)
        {
            Action<Form, string> shot = (form, suffix) =>
            {
                form.Show(); form.Activate(); Application.DoEvents(); Thread.Sleep(600); Application.DoEvents();
                using (var bmp = new Bitmap(form.Width, form.Height))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(form.Location, Point.Empty, form.Size);
                    bmp.Save(Path.ChangeExtension(path, suffix));
                }
            };
            using (var f = AskForm("ล็อกแฟลชไดรฟ์ E:", IntroText("E:", 3L << 30), "เริ่ม")) shot(f, ".exfat-intro.png");
            string folder = Path.Combine(DriveReformat.DefaultBackupRoot, "WORK-1A2B3C4D-20261229_101500");
            using (var f = AskForm("ล็อกแฟลชไดรฟ์ E:", EraseText("E:", "WORK", "14.9 GB", 1234, folder), "ลบและคืนไฟล์")) shot(f, ".exfat-erase.png");

            var lf = ShowLockWindow();
            var sample = new List<DriveRow> { new DriveRow { Root = "E:\\", Name = "WORK", Size = "14.9 GB", Fs = "exFAT" } };
            lockRows = sample;
            lockBackups = new List<Backup>(); RenderLockRows();
            shot(lf, ".exfat-row.png");
            lock (reformats) reformats["E:\\"] = new CancelFlag();
            DriveBusy.TryEnter("E:\\", DriveBusy.Locking);
            DriveBusy.Update("E:\\", DriveBusy.Locking, "ขั้น 2/4 สำรองไฟล์ 412/1,234 ไฟล์ · 1.1 GB / 3.0 GB");
            lockRows = sample; RenderLockRows(); shot(lf, ".exfat-progress.png");
            DriveBusy.Leave("E:\\"); lock (reformats) reformats.Clear();
            lockNotes["E:\\"] = "ล็อกแล้ว ถอดไปใช้ข้างนอกได้เลย";
            sample[0].Fs = "NTFS"; sample[0].Locked = true; lockRows = sample;
            lockBackups = new List<Backup> {
                new Backup { Folder = folder, Label = "WORK", Bytes = 3L << 30, Files = 1234, Phase = Backup.Restored },
                new Backup { Folder = folder + "_2", Label = "PHOTOS", Bytes = 700L << 20, Files = 88, Phase = Backup.Formatted } };
            RenderLockRows(); shot(lf, ".exfat-done.png");
            lockNotes.Clear(); lockBackups = new List<Backup>(); lf.Close();
        }

        // ข้อความในหน้าต่าง (เรียกจาก thread ไหนก็ได้)
        void Say(string text)
        {
            BeginInvoke(new Action(() => MessageBox.Show(Owner4Dialog(), text, "ล็อกแฟลชไดรฟ์", MessageBoxButtons.OK, MessageBoxIcon.Information)));
        }
        IWin32Window Owner4Dialog() { return lockForm != null && !lockForm.IsDisposed ? (IWin32Window)lockForm : this; }

        // เปลี่ยนขั้นตอนที่โชว์ ทั้งในหน้าต่างล็อกและหน้าหลัก
        void Step(string root, string action, string detail)
        {
            DriveBusy.Update(root, action, detail);
            BeginInvoke(new Action(() => { if (busy) { lblStep.Text = "▸ " + detail; btnCancel.Visible = false; } }));
        }

        string DoLock(string root)
        {
            string dn = root.TrimEnd('\\');
            if (DriveLock.IsLocked(root)) return "ล็อกอยู่แล้ว";
            var fs = DriveLock.Decide(new DriveInfo(root).DriveFormat);
            if (fs == FsAction.ExFat)
            {
                if (portable)
                {
                    Say("แฟลชไดรฟ์ " + dn + " เป็นแบบ exFAT ต้อง format เป็น NTFS ก่อนล็อก\nแบบพกพาทำให้ไม่ได้ ให้ล็อกจากโปรแกรมที่ติดตั้งในเครื่องของคุณ");
                    return "ล็อกจากโปรแกรมที่ติดตั้งในเครื่องของคุณ";
                }
                return DoReformat(root);
            }
            if (fs == FsAction.Unsupported)
            {
                Say("แฟลชไดรฟ์ " + dn + " เป็นระบบไฟล์ที่ล็อกไม่ได้ (ต้องเป็น NTFS, FAT32 หรือ FAT)");
                return "ยังไม่ได้ล็อก";
            }

            DriveBusy.Update(root, DriveBusy.Locking, PreLockScan);
            var scan = ScanCore(root, true);
            if (scan.Cancelled) return "ยกเลิกการสแกนแล้ว ยังไม่ได้ล็อก";

            if (fs == FsAction.Convert)
            {
                bool yes = (bool)Invoke(new Func<bool>(() => MessageBox.Show(Owner4Dialog(),
                    "แฟลชไดรฟ์ " + dn + " ต้องแปลงเป็น NTFS ก่อนถึงจะล็อกได้ (ไม่ใช่การ format ไฟล์ไม่ถูกลบ)\n\n" +
                    "• ควรมีสำรองไฟล์สำคัญไว้ก่อน\n• ห้ามถอดแฟลชไดรฟ์ระหว่างแปลง\n• แปลงแล้วย้อนกลับไม่ได้ ปลดล็อกแล้วก็ยังเป็น NTFS\n" +
                    "• ทีวี เครื่องเสียงรถ กล้อง บางรุ่นจะใช้ไม่ได้ และเครื่อง Mac จะเขียนไฟล์ลงไดรฟ์ไม่ได้\n\nแปลงแล้วล็อกเลยไหม?",
                    "ล็อกแฟลชไดรฟ์ " + dn, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes));
                if (!yes) { SetStatus(Status.Safe, null, null); return "ยังไม่ได้ล็อก"; }
            }

            SetStatus(Status.Busy, "กำลังล็อก " + dn + " ...", "อย่าถอดแฟลชไดรฟ์จนกว่าจะเสร็จ");
            Action<string> step = text => Step(root, DriveBusy.Locking, text);
            step("กำลังล็อก...");
            if (fs == FsAction.Convert) DriveLock.Convert(root, false, step, Log);
            DriveLock.Lock(root, false, step, Log);

            Log(dn + " ล็อกแล้ว (ตรวจแล้วว่าเขียนไม่ได้)");
            SetStatus(Status.Safe, dn + " ล็อกแล้ว", "ถอดไปใช้ข้างนอกได้เลย กลับมาแล้วกดปลดล็อก");
            return "ล็อกแล้ว ถอดไปใช้ข้างนอกได้เลย";
        }

        string DoUnlock(string root)
        {
            string dn = root.TrimEnd('\\');
            SetStatus(Status.Busy, "กำลังปลดล็อก " + dn + " ...", "อย่าถอดแฟลชไดรฟ์จนกว่าจะเสร็จ");
            DriveLock.Unlock(root, false, text => Step(root, DriveBusy.Unlocking, text), Log);
            Log(dn + " ปลดล็อกแล้ว");
            DriveBusy.Update(root, DriveBusy.Scanning, "ปลดล็อกแล้ว กำลังสแกนหาไวรัส...");
            var r = ScanCore(root);
            if (r.Cancelled) return "ปลดล็อกแล้ว แต่ยังสแกนไม่ครบ";
            return r.Threats > 0 ? "ปลดล็อกแล้ว เจอไวรัส " + r.Threats + " ไฟล์ และกักไว้ให้แล้ว" : "ปลดล็อกแล้ว ใช้งานได้ตามปกติ";
        }

        void Async(Action a) { ThreadPool.QueueUserWorkItem(_ => { try { a(); } catch (Exception ex) { Log("ผิดพลาด: " + ex.Message); } }); }

        void Log(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
            // โหมด preview ไม่เขียนลงไฟล์ log จริง, ใช้ปี ค.ศ. เสมอ
            if (!preview) try { File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd ", System.Globalization.CultureInfo.InvariantCulture) + line + Environment.NewLine); } catch { }
            if (!IsHandleCreated) return;
            if (portable) { BeginInvoke(new Action(() => { if (busy) lblStep.Text = "▸ " + s.Trim('=', ' '); })); return; }
            Color c = s.Contains("[กักกัน]") || s.Contains("[ลบ startup]") || s.Contains("[หยุด process]") || s.Contains("พบภัย") && !s.Contains("พบภัย 0") ? Theme.Warn
                    : s.Contains("ผิดพลาด") ? Color.FromArgb(200, 40, 40)
                    : s.StartsWith("===") ? Theme.Primary : Theme.Text;
            BeginInvoke(new Action(() =>
            {
                logBox.SelectionStart = logBox.TextLength;
                logBox.SelectionColor = Theme.Muted; logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "   ");
                logBox.SelectionColor = c; logBox.AppendText(s.Trim('=', ' ') + Environment.NewLine);
                logBox.ScrollToCaret();
                if (busy) lblStep.Text = "▸ " + s.Trim('=', ' ');   // โชว์ขั้นตอนล่าสุดใต้หัวข้อ
            }));
        }

        void Notify(string title, string text, bool warn)
        {
            if (!IsHandleCreated) return;
            BeginInvoke(new Action(() => Toast.Show(title, text, warn ? 2 : 0, uiFont, ShowMain)));
        }

        // ---- settings / startup ----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", CfgKey = @"Software\UsbGuard";
        // เปิดเองตอน logon ผ่าน Task Scheduler แบบสิทธิ์สูงสุด
        // (โปรแกรมที่ต้องใช้ admin จะถูก Windows บล็อกถ้าเปิดจาก Run key จึงต้องใช้ Task แทน)
        const string TaskName = "UsbGuard";
        static int Schtasks(string args)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode; }
        }
        static bool HasOldRunKey() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("UsbGuard") != null; }
        bool IsStartup() { return Schtasks("/Query /TN " + TaskName) == 0; }
        void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue("UsbGuard", false); // ล้างแบบเก่า
            int rc = on
                ? Schtasks("/Create /F /TN " + TaskName + " /SC ONLOGON /RL HIGHEST /TR \"\\\"" + Application.ExecutablePath + "\\\" /tray\"")
                : Schtasks("/Delete /F /TN " + TaskName);
            if (on && rc != 0) Log("ตั้งให้เปิดเองตอนเปิดเครื่องไม่สำเร็จ (schtasks รหัส " + rc + ")");
        }
        // แบบพกพาไม่เก็บการตั้งค่าลง registry ของเครื่องที่ไปเสียบ
        string GetSettingStr(string n) { if (portable) return null; using (var k = Registry.CurrentUser.CreateSubKey(CfgKey)) return k.GetValue(n) as string; }
        void SaveSettingStr(string n, string v) { if (portable) return; using (var k = Registry.CurrentUser.CreateSubKey(CfgKey)) k.SetValue(n, v); }
        int GetSetting(string n, int def) { if (portable) return def; using (var k = Registry.CurrentUser.CreateSubKey(CfgKey)) return Convert.ToInt32(k.GetValue(n, def)); }
        void SaveSetting(string n, int v) { if (portable) return; using (var k = Registry.CurrentUser.CreateSubKey(CfgKey)) k.SetValue(n, v, RegistryValueKind.DWord); }
    }

    // ======================================================================
    //  ชุดสี + คอนโทรลแบบ modern
    // ======================================================================
    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(243, 245, 249);
        public static readonly Color Text = Color.FromArgb(30, 36, 48);
        public static readonly Color Muted = Color.FromArgb(110, 118, 135);
        public static readonly Color Border = Color.FromArgb(226, 230, 238);
        public static readonly Color Primary = Color.FromArgb(37, 99, 235);
        public static readonly Color PrimarySoft = Color.FromArgb(232, 240, 254);
        public static readonly Color Safe = Color.FromArgb(22, 163, 74);
        public static readonly Color Warn = Color.FromArgb(234, 88, 12);

        public static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // การ์ดพื้นขาว มุมมน มีขอบบาง (ไฮไลต์ตอนเอาเมาส์ชี้)
    class RoundPanel : Panel
    {
        public bool Hover;
        public RoundPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.White;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var bg = Parent != null ? Parent.BackColor : Theme.Bg;
            e.Graphics.Clear(bg);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, 12))
            using (var fill = new SolidBrush(Color.White))
            using (var pen = new Pen(Hover ? Theme.Primary : Theme.Border, Hover ? 2f : 1f))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    // ป๊อปอัปแจ้งเตือนมุมขวาล่าง (แทนบอลลูนของ Windows ที่มักถูกซ่อน)
    class Toast : Form
    {
        static Toast current;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        public static void Show(string title, string text, int mode, string font, Action onClick)
        {
            if (current != null && !current.IsDisposed) current.Close();
            current = new Toast(title, text, mode, font, onClick);
            current.Show();
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/; cp.ClassStyle |= 0x20000 /*DROPSHADOW*/; return cp; }
        }

        Toast(string title, string text, int mode, string font, Action onClick)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Color.White; ClientSize = new Size(400, 128);
            Color accent = mode == 2 ? Theme.Warn : Theme.Safe;
            var strip = new Panel { Dock = DockStyle.Left, Width = 6, BackColor = accent };
            var badge = new ShieldBadge { Color = accent, Mode = mode == 2 ? 0 : 0, Bounds = new Rectangle(20, 22, 56, 56), BackColor = Color.White };
            var lt = new Label { Text = title, Font = new Font(font, 11.5f, FontStyle.Bold), ForeColor = mode == 2 ? Theme.Warn : Theme.Text, Bounds = new Rectangle(88, 16, 296, 48) };
            var lx = new Label { Text = text, Font = new Font(font, 9.5f), ForeColor = Theme.Muted, Bounds = new Rectangle(89, 64, 296, 54) };
            var close = new Label { Text = "✕", Font = new Font(font, 10f), ForeColor = Theme.Muted, Bounds = new Rectangle(376, 6, 20, 20), Cursor = Cursors.Hand };
            close.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { close, strip, badge, lt, lx });
            foreach (Control c in new Control[] { this, badge, lt, lx }) { c.Cursor = Cursors.Hand; c.Click += (s, e) => { Close(); onClick(); }; }
            using (var g = CreateGraphics())
            {
                int need = (int)g.MeasureString(text, lx.Font, lx.Width).Height + 4;
                if (need > lx.Height) { lx.Height = need; ClientSize = new Size(ClientSize.Width, lx.Bottom + 14); }
            }
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            timer.Interval = 5000;   // แสดง 5 วินาที (เอาเมาส์ชี้ค้างไว้ได้)
            timer.Tick += (s, e) => Close();
            MouseEnter += (s, e) => timer.Stop();
            timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
        protected override void OnFormClosed(FormClosedEventArgs e) { timer.Dispose(); base.OnFormClosed(e); }
    }

    // สวิตช์เปิด/ปิด แบบมือถือ
    class Toggle : Control
    {
        bool isChecked;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return isChecked; }
            set { if (isChecked == value) return; isChecked = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        public Toggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(48, 26); Cursor = Cursors.Hand; BackColor = Color.White;
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Round(r, r.Height / 2))
            using (var b = new SolidBrush(Checked ? Theme.Primary : Color.FromArgb(203, 208, 218)))
                g.FillPath(b, path);
            int k = Height - 9;
            int x = Checked ? Width - k - 5 : 4;
            using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, x, 4, k, k);
        }
    }

    // วงกลมโล่ + เครื่องหมาย (ถูก / ... / !)
    class ShieldBadge : Control
    {
        public Color Color = Theme.Safe;
        int mode;                 // 0=safe 1=busy 2=warn
        float angle, phase;       // สำหรับ animation ตอน busy
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 30 };
        public int Mode
        {
            get { return mode; }
            set { mode = value; if (mode == 1) anim.Start(); else anim.Stop(); Invalidate(); }
        }
        public ShieldBadge()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            anim.Tick += (s, e) => { angle = (angle + 9) % 360; phase += 0.18f; Invalidate(); };
        }
        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float w = Width, h = Height;
            using (var ring = new SolidBrush(Color.FromArgb(60, 255, 255, 255))) g.FillEllipse(ring, 0, 0, w - 1, h - 1);
            if (mode == 1)   // วงแหวนหมุน
                using (var arc = new Pen(Color.White, w * 0.06f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                    g.DrawArc(arc, w * 0.04f, h * 0.04f, w * 0.92f - 1, h * 0.92f - 1, angle, 100);
            using (var disc = new SolidBrush(Color.White)) g.FillEllipse(disc, w * 0.12f, h * 0.12f, w * 0.76f, h * 0.76f);
            // โล่
            var s = new System.Drawing.Drawing2D.GraphicsPath();
            float cx = w / 2, top = h * 0.26f, bot = h * 0.76f, half = w * 0.2f;
            s.AddLine(cx, top, cx + half, top + h * 0.08f);
            s.AddBezier(cx + half, top + h * 0.08f, cx + half, bot - h * 0.18f, cx + half * 0.6f, bot - h * 0.06f, cx, bot);
            s.AddBezier(cx, bot, cx - half * 0.6f, bot - h * 0.06f, cx - half, bot - h * 0.18f, cx - half, top + h * 0.08f);
            s.CloseFigure();
            using (var b = new SolidBrush(Color)) g.FillPath(b, s);
            using (var p = new Pen(Color.White, w * 0.045f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
            {
                float my = h * 0.5f;
                if (Mode == 0) g.DrawLines(p, new[] { new PointF(cx - w * 0.08f, my), new PointF(cx - w * 0.015f, my + h * 0.07f), new PointF(cx + w * 0.09f, my - h * 0.07f) });
                else if (Mode == 2) { g.DrawLine(p, cx, my - h * 0.1f, cx, my + h * 0.02f); g.DrawLine(p, cx, my + h * 0.1f, cx, my + h * 0.1f); }
                else using (var wb = new SolidBrush(Color.White))
                    for (int i = -1; i <= 1; i++)
                    {
                        // จุด 3 จุดเด้งขึ้นลงทีละจุด
                        float bounce = mode == 1 ? (float)Math.Max(0, Math.Sin(phase - (i + 1) * 0.9)) * h * 0.05f : 0;
                        g.FillEllipse(wb, cx + i * w * 0.07f - w * 0.025f, my - w * 0.025f - bounce, w * 0.05f, w * 0.05f);
                    }
            }
        }
    }

    // แถบวิ่งด้านล่างส่วนหัว: บอกว่ายังทำงานอยู่
    class MarqueeBar : Control
    {
        float pos;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 16 };
        public MarqueeBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 4; Visible = false;
            anim.Tick += (s, e) => { pos += 0.012f; if (pos > 1.4f) pos = -0.4f; Invalidate(); };
        }
        public bool Running
        {
            get { return anim.Enabled; }
            set { Visible = value; if (value) { pos = -0.4f; anim.Start(); } else anim.Stop(); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? ControlPaint.Dark(Parent.BackColor, 0.05f) : Theme.Primary);
            float bw = Width * 0.35f, x = pos * Width;
            using (var b = new SolidBrush(Color.FromArgb(220, 255, 255, 255))) e.Graphics.FillRectangle(b, x, 0, bw, Height);
        }
        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
    }
}

