// ล็อกแฟลชไดรฟ์: กันเครื่องอื่นเขียนลงไดรฟ์ ด้วย NTFS deny ACE ที่เก็บอยู่ "ในตัวไดรฟ์" (ไม่มี UI ในไฟล์นี้)
// เป็นการป้องกันด้วยซอฟต์แวร์: โปรแกรมที่มีสิทธิ์ admin และตั้งใจแก้สิทธิ์ หรือการ format ยังผ่านได้
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace UsbGuard
{
    enum FsAction { Direct, Convert, ExFat, Unsupported }

    class LockException : Exception
    {
        public LockException(string message) : base(message) { }
    }

    static class DriveLock
    {
        public const FileSystemRights Mask =
            FileSystemRights.WriteData | FileSystemRights.AppendData |
            FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes |
            FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

        const InheritanceFlags DirInherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        const string TempPrefix = "~usbguard_test_";

        // ใช้ SID เสมอ ชื่อ "Everyone" เปลี่ยนตามภาษาของ Windows
        static SecurityIdentifier Everyone { get { return new SecurityIdentifier(WellKnownSidType.WorldSid, null); } }

        // ---------- ตรรกะล้วน (ไม่แตะดิสก์) ----------
        public static FsAction Decide(string fileSystem)
        {
            string f = (fileSystem ?? "").ToUpperInvariant();
            if (f == "NTFS") return FsAction.Direct;
            if (f == "FAT32" || f == "FAT") return FsAction.Convert;
            if (f == "EXFAT") return FsAction.ExFat;
            return FsAction.Unsupported;
        }

        // ต้องใส่ deny แบบ explicit ไหม: deny ที่สืบทอดแพ้ allow แบบ explicit
        public static bool NeedsExplicit(bool hasExplicitRules, bool protectedDacl, bool hasDeny)
        {
            return hasExplicitRules || protectedDacl || !hasDeny;
        }

        // ---------- ไดรฟ์ ----------
        // รับ "E", "E:", "E:\" -> "E:\" (อย่างอื่นไม่รับ)
        public static string NormalizeRoot(string drive)
        {
            string d = (drive ?? "").Trim().TrimEnd('\\', '/', '"').TrimEnd(':');
            if (d.Length != 1 || !(char.ToUpperInvariant(d[0]) >= 'A' && char.ToUpperInvariant(d[0]) <= 'Z'))
                throw new LockException("ระบุไดรฟ์ให้ถูก เช่น E:");
            return char.ToUpperInvariant(d[0]) + ":\\";
        }

        // allowFixed ใช้เฉพาะทดสอบด้วย VHD จาก command line เท่านั้น
        public static string RequireUsable(string drive, bool allowFixed)
        {
            string root = NormalizeRoot(drive);
            string system = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.System));
            if (root.Equals(system, StringComparison.OrdinalIgnoreCase) || root == "C:\\")
                throw new LockException("ล็อกไดรฟ์ของ Windows ไม่ได้");
            var info = new DriveInfo(root);
            if (info.DriveType != DriveType.Removable && !(allowFixed && info.DriveType == DriveType.Fixed))
                throw new LockException("ล็อกได้เฉพาะแฟลชไดรฟ์เท่านั้น");
            if (!info.IsReady) throw new LockException("อ่านไดรฟ์ " + root.TrimEnd('\\') + " ไม่ได้ ลองถอดแล้วเสียบใหม่");
            return root;
        }

        // สถานะอ่านจากตัวไดรฟ์เสมอ (ACE ที่ root)
        public static bool IsLocked(string root)
        {
            try
            {
                if (Decide(new DriveInfo(root).DriveFormat) != FsAction.Direct) return false;
                var sec = Directory.GetAccessControl(root, AccessControlSections.Access);
                return HasDeny(sec, false);
            }
            catch { return false; }
        }

        // เปิดให้ใช้ path ยาวเกิน 260 ตัวอักษร (.NET 4.6.2+) ต้องเรียกก่อนแตะไฟล์ใดๆ; ใช้ reflection เพราะ .NET 4.0 ไม่มี AppContext
        public static void EnableLongPaths()
        {
            var ctx = typeof(object).Assembly.GetType("System.AppContext");
            var set = ctx == null ? null : ctx.GetMethod("SetSwitch");
            if (set == null) return;
            set.Invoke(null, new object[] { "Switch.System.IO.UseLegacyPathHandling", false });
            set.Invoke(null, new object[] { "Switch.System.IO.BlockLongPaths", false });
        }

        // "E:\" -> "\\?\E:\" ถ้าระบบรองรับ จะได้ล็อกโฟลเดอร์ลึกๆ ได้ครบ
        static string LongRoot(string root)
        {
            try { Path.GetFullPath("\\\\?\\" + root); return "\\\\?\\" + root; }
            catch (ArgumentException) { return root; }
            catch (NotSupportedException) { return root; }
        }

        // ---------- ล็อก / ปลดล็อก ----------
        public static void Lock(string drive, bool allowFixed, Action<string> step, Action<string> log)
        {
            string root = RequireUsable(drive, allowFixed);
            if (Decide(new DriveInfo(root).DriveFormat) != FsAction.Direct)
                throw new LockException("ต้องเป็นไดรฟ์แบบ NTFS ถึงจะล็อกได้");

            step("กำลังล็อก...");
            string shortRoot = root; root = LongRoot(root);
            try
            {
                var skipped = new int[1];
                // 1) ลูกก่อนแม่: ใส่ให้รายการที่มีสิทธิ์ของตัวเอง ตอนที่ยังไม่มีอะไรถูกปิด
                Walk(root, false, skipped, (path, isDir) => Apply(path, isDir, sec =>
                    (sec.AreAccessRulesProtected || HasExplicitRules(sec)) && AddDeny(sec, isDir)));
                // 2) root ทำท้ายสุด: ถ้าถูกขัดกลางทาง ไดรฟ์จะยังไม่ขึ้นว่า "ล็อก"
                Apply(root, true, sec => AddDeny(sec, true));
                // 3) เก็บตกรายการที่ Windows ส่งสิทธิ์ลงไปไม่ถึง (เช่น เจ้าของเป็นบัญชีจากเครื่องอื่น)
                Walk(root, true, new int[1], (path, isDir) =>
                {
                    if (NeedsExplicit(false, false, HasDeny(Read(path, isDir), true))) Apply(path, isDir, sec => AddDeny(sec, isDir));
                });
                if (skipped[0] > 0) log("มี " + skipped[0] + " โฟลเดอร์ที่ชื่อยาวเกินไป ตรวจสิทธิ์ทีละไฟล์ไม่ได้ (ยังได้สิทธิ์ล็อกจากโฟลเดอร์บนสุด)");

                step("กำลังตรวจสอบ...");
                VerifyLocked(root);
            }
            catch (Exception ex)
            {
                log("ล็อก " + shortRoot + " ไม่สำเร็จ: " + ex.Message);
                bool undone = true;
                try { Remove(root, log); }
                catch (Exception ex2) { undone = false; log("ย้อนการล็อกไม่สำเร็จ: " + ex2.Message); }
                throw new LockException("ล็อกไม่สำเร็จ" + (undone ? " ไดรฟ์กลับเป็นไม่ล็อกเหมือนเดิม" : " และย้อนกลับได้ไม่ครบ ให้กด \"ล็อก\" แล้ว \"ปลดล็อก\" อีกครั้ง")
                    + "\nอย่าถอดไดรฟ์ระหว่างทำงาน ปิดโปรแกรมที่เปิดไฟล์ในไดรฟ์อยู่ แล้วลองใหม่\n\n(" + ex.Message + ")");
            }
        }

        public static void Unlock(string drive, bool allowFixed, Action<string> step, Action<string> log)
        {
            string root = RequireUsable(drive, allowFixed);
            if (Decide(new DriveInfo(root).DriveFormat) != FsAction.Direct) return;   // FAT / exFAT ไม่มีสิทธิ์ไฟล์ ไม่เคยถูกล็อก

            step("กำลังปลดล็อก...");
            try
            {
                Remove(root, log);
                step("กำลังตรวจสอบ...");
                string tmp = Path.Combine(root, TempPrefix + Guid.NewGuid().ToString("N"));
                File.WriteAllText(tmp, "ok");
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                log("ปลดล็อก " + root + " ไม่สำเร็จ: " + ex.Message);
                throw new LockException("ปลดล็อกไม่สำเร็จ อย่าถอดไดรฟ์ระหว่างทำงาน แล้วลองใหม่\nถ้าปุ่มกลายเป็น \"ล็อก\" แล้ว แต่ยังแก้บางไฟล์ไม่ได้ ให้กด \"ล็อก\" แล้ว \"ปลดล็อก\" อีกครั้ง\n\n(" + ex.Message + ")");
            }
        }

        // ถอดเฉพาะ deny ของเรา: ลูกก่อน แล้ว root ท้ายสุด ถ้าถูกขัดกลางทางไดรฟ์ยังขึ้นว่า "ล็อก" ให้กดปลดล็อกซ้ำได้
        static void Remove(string root, Action<string> log)
        {
            if (!root.StartsWith("\\\\?\\")) root = LongRoot(root);
            var skipped = new int[1];
            Walk(root, true, skipped, (path, isDir) => Apply(path, isDir, sec => RemoveDeny(sec, isDir)));
            Apply(root, true, sec => RemoveDeny(sec, true));
            // Windows ถอนสิทธิ์ที่สืบทอดจากรายการที่เราไม่ใช่เจ้าของไม่ได้ -> สั่งให้คำนวณการสืบทอดใหม่
            Walk(root, true, new int[1], (path, isDir) =>
            {
                if (HasDeny(Read(path, isDir), true)) Apply(path, isDir, sec => { sec.SetAccessRuleProtection(false, true); return true; });
            });
            if (skipped[0] > 0) log("มี " + skipped[0] + " โฟลเดอร์ที่ชื่อยาวเกินไป ตรวจสิทธิ์ทีละไฟล์ไม่ได้");
        }

        // ลองเขียนจริง: ต้องถูกปฏิเสธเท่านั้นถึงจะถือว่าล็อกแล้ว
        static void VerifyLocked(string root)
        {
            string tmp = Path.Combine(root, TempPrefix + Guid.NewGuid().ToString("N"));
            try
            {
                using (new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) { }
                try { File.Delete(tmp); } catch { }
                throw new LockException("ยังสร้างไฟล์ในไดรฟ์ได้");
            }
            catch (UnauthorizedAccessException) { }

            string existing = FindFile(root, 0);
            if (existing == null) return;
            try
            {
                using (new FileStream(existing, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { }
                throw new LockException("ยังแก้ไฟล์เดิมได้: " + existing);
            }
            catch (UnauthorizedAccessException) { }
        }

        static string FindFile(string dir, int depth)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                    // ไฟล์ read-only เปิดเขียนไม่ได้อยู่แล้ว ใช้ตรวจไม่ได้
                    if ((File.GetAttributes(f) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) == 0) return f;
                if (depth > 8) return null;
                foreach (var d in Directory.GetDirectories(dir))
                {
                    if (Skip(d)) continue;
                    string found = FindFile(d, depth + 1);
                    if (found != null) return found;
                }
            }
            catch (PathTooLongException) { }
            catch (UnauthorizedAccessException) { }   // เปิดดูโฟลเดอร์ไม่ได้ ข้ามไปหาไฟล์อื่น
            return null;
        }

        static bool Skip(string dir)
        {
            return Path.GetFileName(dir).Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
                || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0;
        }

        // เดินทุกไฟล์/โฟลเดอร์ใต้ dir (ไม่รวม dir เอง) ไม่ตาม junction/symlink
        static void Walk(string dir, bool parentFirst, int[] skipped, Action<string, bool> visit)
        {
            string[] files, dirs;
            try
            {
                try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
                catch (UnauthorizedAccessException)
                {
                    TakeOwnership(dir, true);
                    files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir);
                }
            }
            catch (PathTooLongException) { skipped[0]++; return; }

            foreach (var f in files)
            {
                try { if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) visit(f, false); }
                catch (PathTooLongException) { skipped[0]++; }
            }
            foreach (var d in dirs)
            {
                try
                {
                    if (Skip(d)) continue;
                    if (parentFirst) visit(d, true);
                    Walk(d, parentFirst, skipped, visit);
                    if (!parentFirst) visit(d, true);
                }
                catch (PathTooLongException) { skipped[0]++; }
            }
        }

        // ---------- สิทธิ์ ----------
        static FileSystemSecurity Get(string path, bool isDir)
        {
            if (isDir) return Directory.GetAccessControl(path, AccessControlSections.Access);
            return File.GetAccessControl(path, AccessControlSections.Access);
        }

        static void Set(string path, bool isDir, FileSystemSecurity sec)
        {
            if (isDir) Directory.SetAccessControl(path, (DirectorySecurity)sec);
            else File.SetAccessControl(path, (FileSecurity)sec);
        }

        static FileSystemSecurity Read(string path, bool isDir)
        {
            try { return Get(path, isDir); }
            catch (UnauthorizedAccessException) { TakeOwnership(path, isDir); return Get(path, isDir); }
        }

        // change คืน true ถ้ามีอะไรต้องบันทึก
        static void Apply(string path, bool isDir, Func<FileSystemSecurity, bool> change)
        {
            try
            {
                var sec = Get(path, isDir);
                if (change(sec)) Set(path, isDir, sec);
            }
            catch (UnauthorizedAccessException)
            {
                // ไดรฟ์ที่เจ้าของเป็นบัญชีเครื่องอื่น หรือโดน deny ของเราเอง: ยึดสิทธิ์เจ้าของแล้วลองใหม่
                TakeOwnership(path, isDir);
                var sec = Get(path, isDir);
                if (change(sec)) Set(path, isDir, sec);
            }
        }

        static bool HasExplicitRules(FileSystemSecurity sec)
        {
            return sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Count > 0;
        }

        static bool HasDeny(FileSystemSecurity sec, bool includeInherited)
        {
            var world = Everyone;
            return sec.GetAccessRules(true, includeInherited, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r =>
                r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(world) && (r.FileSystemRights & Mask) == Mask);
        }

        static FileSystemAccessRule Rule(bool isDir)
        {
            return new FileSystemAccessRule(Everyone, Mask, isDir ? DirInherit : InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
        }

        static bool AddDeny(FileSystemSecurity sec, bool isDir)
        {
            if (HasDeny(sec, false)) return false;
            sec.AddAccessRule(Rule(isDir));
            return true;
        }

        static bool RemoveDeny(FileSystemSecurity sec, bool isDir)
        {
            if (!HasDeny(sec, false)) return false;
            sec.RemoveAccessRule(Rule(isDir));
            return true;
        }

        static void TakeOwnership(string path, bool isDir)
        {
            EnablePrivilege("SeTakeOwnershipPrivilege");
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            if (isDir) { var s = new DirectorySecurity(); s.SetOwner(admins); Directory.SetAccessControl(path, s); }
            else { var s = new FileSecurity(); s.SetOwner(admins); File.SetAccessControl(path, s); }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct TokenPrivileges { public uint Count; public long Luid; public uint Attributes; }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state, uint length, IntPtr previous, IntPtr returnLength);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static void EnablePrivilege(string name)
        {
            IntPtr token;
            if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out token)) return;
            try
            {
                var tp = new TokenPrivileges { Count = 1, Attributes = 2 /* SE_PRIVILEGE_ENABLED */ };
                if (LookupPrivilegeValue(null, name, out tp.Luid)) AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
            finally { CloseHandle(token); }
        }

        // ---------- แปลง FAT / FAT32 -> NTFS (ไฟล์ไม่หาย, ไม่มีการ format) ----------
        public static void Convert(string drive, bool allowFixed, Action<string> step, Action<string> log)
        {
            string root = RequireUsable(drive, allowFixed);
            var info = new DriveInfo(root);
            if (Decide(info.DriveFormat) != FsAction.Convert) throw new LockException("แปลงได้เฉพาะไดรฟ์แบบ FAT / FAT32");
            string label = info.VolumeLabel ?? "";
            long free = info.AvailableFreeSpace, total = info.TotalSize;

            step("กำลังแปลงเป็น NTFS... ห้ามถอดแฟลชไดรฟ์");
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var psi = new ProcessStartInfo(Path.Combine(system, "convert.exe"), root.TrimEnd('\\') + " /FS:NTFS /NoSecurity")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            var output = new StringBuilder();
            DataReceivedEventHandler collect = (s, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
            using (var p = Process.Start(psi))
            {
                p.OutputDataReceived += collect; p.ErrorDataReceived += collect;
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try
                {
                    // convert อาจถามชื่อไดรฟ์ (label) ก่อน แล้วถามว่าจะบังคับ dismount / ทำตอนรีบูตไหม -> ตอบ N
                    if (label.Length > 0) p.StandardInput.WriteLine(label);
                    p.StandardInput.WriteLine("N");
                    p.StandardInput.WriteLine("N");
                    p.StandardInput.Close();
                }
                catch (IOException) { }   // convert จบไปก่อนแล้ว
                // ไม่ kill ถ้าเกินเวลา: ตัดกลางการแปลงเสี่ยงไฟล์เสีย
                if (!p.WaitForExit(2 * 60 * 60 * 1000))
                    throw new LockException("Windows ยังแปลงไดรฟ์อยู่ อย่าเพิ่งถอด รอจนไฟไดรฟ์หยุดกะพริบ แล้วค่อยกด \"ล็อก\" อีกครั้ง");
                p.WaitForExit();
                string o; lock (output) o = output.ToString();
                log("convert " + root + " จบด้วยรหัส " + p.ExitCode + ": " + o.Trim().Replace("\r", "").Replace("\n", " | "));
            }

            // เชื่อเฉพาะชนิดไดรฟ์ที่อ่านใหม่ (ข้อความของ convert เปลี่ยนตามภาษา)
            string now = "";
            for (int i = 0; i < 40; i++)
            {
                try { now = new DriveInfo(root).DriveFormat; break; }
                catch (IOException) { System.Threading.Thread.Sleep(500); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(500); }
            }
            if (Decide(now) == FsAction.Direct) return;

            bool lowSpace = free < total / 50 + 16L * 1024 * 1024;
            throw new LockException("แปลงเป็น NTFS ไม่สำเร็จ ไดรฟ์ยังไม่ได้ล็อก ไฟล์ยังอยู่เหมือนเดิม\n\n"
                + (lowSpace ? "พื้นที่ว่างในไดรฟ์น่าจะไม่พอ: ลบหรือย้ายไฟล์ออกบางส่วน แล้วลองใหม่"
                            : "ลองตามนี้:\n1. ปิดหน้าต่างและโปรแกรมที่เปิดไฟล์ในไดรฟ์อยู่ แล้วกดล็อกใหม่\n2. ถ้ายังไม่ได้ คลิกขวาที่ไดรฟ์ > Properties > Tools > Check เพื่อซ่อมไดรฟ์\n3. เช็กว่ามีพื้นที่ว่างเหลือพอ"));
        }
    }
}
