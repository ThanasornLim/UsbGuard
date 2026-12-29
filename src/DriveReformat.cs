// exFAT: สำรองไฟล์ลงเครื่อง > ตรวจสอบ > format เป็น NTFS > คืนไฟล์ > ตรวจสอบ (ไม่มี UI ในไฟล์นี้)
// กฎหลัก: ห้ามลบอะไรก่อนชุดสำรองผ่านการตรวจ และไม่ลบชุดสำรองเองเด็ดขาด
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace UsbGuard
{
    class CancelFlag { public volatile bool Requested; }

    // ตัวตนของไดรฟ์ตอนเริ่มงาน ต้องตรงทุกข้อก่อน format
    class DriveIdentity
    {
        public string Root, Label, Volume, DiskId;
        public uint Serial;
        public long Size;
        public int Disk;

        public bool Same(DriveIdentity o)
        {
            return o != null && Root == o.Root && Serial == o.Serial && Size == o.Size && Disk == o.Disk && DiskId == o.DiskId && Volume == o.Volume && Label == o.Label;
        }
    }

    class BackupEntry
    {
        public bool IsDir;
        public string Rel, Sha;
        public long Size, Created, Written;
        public FileAttributes Attr;
    }

    // ชุดสำรองหนึ่งชุด = โฟลเดอร์ที่มี files\, manifest.txt และ state.txt
    class Backup
    {
        // copying = ยังก๊อปไม่ครบ, verified = ตรวจแล้ว ยังไม่ format, formatting / formatted = ไดรฟ์อาจถูกลบแล้ว ยังคืนไม่ครบ, restored = คืนครบและตรวจแล้ว
        public const string Copying = "copying", Verified = "verified", Formatting = "formatting", Formatted = "formatted", Restored = "restored";

        public string Folder, Phase = Copying, Label = "", DiskId = "", ManifestSha = "";
        public uint SourceSerial, NewSerial;
        public long DriveSize, Bytes;
        public int Files;

        public string FilesDir { get { return Path.Combine(Folder, "files"); } }
        public string ManifestPath { get { return Path.Combine(Folder, "manifest.txt"); } }
        public bool Unfinished { get { return Phase == Formatting || Phase == Formatted; } }

        public void Save()
        {
            var lines = new[] {
                "phase=" + Phase, "label=" + Label.Replace("\r", " ").Replace("\n", " "), "diskid=" + DiskId,
                "manifest=" + ManifestSha, "sourceserial=" + SourceSerial, "newserial=" + NewSerial,
                "drivesize=" + DriveSize, "bytes=" + Bytes, "files=" + Files };
            string path = Path.Combine(Folder, "state.txt"), tmp = path + ".new";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                var data = Encoding.UTF8.GetBytes(string.Join("\n", lines));
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static Backup Load(string folder)
        {
            string path = Path.Combine(folder, "state.txt");
            if (!File.Exists(path)) return null;
            var d = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
            }
            Func<string, string> get = k => d.ContainsKey(k) ? d[k] : "";
            Func<string, long> num = k => { long v; return long.TryParse(get(k), out v) ? v : 0; };
            return new Backup
            {
                Folder = folder, Phase = get("phase"), Label = get("label"), DiskId = get("diskid"), ManifestSha = get("manifest"),
                SourceSerial = (uint)num("sourceserial"), NewSerial = (uint)num("newserial"),
                DriveSize = num("drivesize"), Bytes = num("bytes"), Files = (int)num("files")
            };
        }
    }

    static class DriveReformat
    {
        const string PartPrefix = "~usbguard_part_";
        const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;
        static readonly string[] SkipAtRoot = { "System Volume Information", "$RECYCLE.BIN" };
        // ชื่อที่ NTFS จองไว้ที่ root: ถ้ามีใน exFAT จะคืนกลับไม่ได้
        static readonly string[] NtfsReserved = { "$MFT", "$MFTMirr", "$LogFile", "$Volume", "$AttrDef", "$Bitmap", "$Boot", "$BadClus", "$Secure", "$UpCase", "$Extend" };

        // จุดหยุดสำหรับทดสอบจาก command line เท่านั้น (ดู LockCli /hold)
        public static Action<string> Stage = s => { };

        static readonly HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static bool IsActive(string folder) { lock (active) return active.Contains(folder); }
        static void SetActive(string folder, bool on) { lock (active) { if (on) active.Add(folder); else active.Remove(folder); } }

        public static string DefaultBackupRoot { get { return Path.Combine(Scanner.DataDir, "Backup"); } }

        static string Long(string path) { return path.StartsWith("\\\\?\\") ? path : "\\\\?\\" + path; }

        public static string Gb(long bytes)
        {
            if (bytes < 1048576) return (bytes / 1024.0).ToString("0") + " KB";
            if (bytes < 1073741824) return (bytes / 1048576.0).ToString("0") + " MB";
            return (bytes / 1073741824.0).ToString("0.0") + " GB";
        }

        // ---------- 1) ตรวจว่าไดรฟ์นี้ทำได้ ----------
        public static DriveIdentity Identify(string drive, bool allowFixed, bool anyFileSystem)
        {
            string root = DriveLock.RequireUsable(drive, allowFixed);
            return anyFileSystem ? Read(root) : Identify(drive, allowFixed);
        }

        public static DriveIdentity Identify(string drive, bool allowFixed)
        {
            string root = DriveLock.RequireUsable(drive, allowFixed);
            var info = new DriveInfo(root);
            if (DriveLock.Decide(info.DriveFormat) != FsAction.ExFat) throw new LockException("ขั้นตอนนี้ใช้กับไดรฟ์ exFAT เท่านั้น");
            var id = Read(root);
            uint flags = VolumeFlags(root);
            if ((flags & 0x00080000) != 0) throw new LockException("ไดรฟ์นี้เขียนไม่ได้ (write protected) ตรวจสวิตช์ล็อกที่ตัวไดรฟ์");

            var disk = Query(@"root\Microsoft\Windows\Storage", "SELECT IsBoot, IsSystem FROM MSFT_Disk WHERE Number = " + id.Disk).FirstOrDefault();
            if (disk == null) throw new LockException("อ่านข้อมูลดิสก์ของไดรฟ์นี้ไม่ได้ จึงไม่ format ให้");
            if (Convert.ToBoolean(disk["IsBoot"]) || Convert.ToBoolean(disk["IsSystem"])) throw new LockException("เป็นดิสก์ของ Windows format ไม่ได้");
            int partitions = Query(@"root\Microsoft\Windows\Storage", "SELECT Size FROM MSFT_Partition WHERE DiskNumber = " + id.Disk).Count;
            if (partitions > 1) throw new LockException("ดิสก์นี้มีหลายพาร์ทิชัน โปรแกรมจะไม่ format ให้ ต้องจัดการเอง");
            if (IsEncrypted(root)) throw new LockException("ไดรฟ์นี้เข้ารหัส BitLocker อยู่ การ format จะทำให้การเข้ารหัสหายไป โปรแกรมจึงไม่ทำให้");
            return id;
        }

        static DriveIdentity Read(string root)
        {
            var label = new StringBuilder(261); var fs = new StringBuilder(261);
            uint serial, max, flags;
            if (!GetVolumeInformation(root, label, label.Capacity, out serial, out max, out flags, fs, fs.Capacity))
                throw new LockException("อ่านไดรฟ์ " + root.TrimEnd('\\') + " ไม่ได้");
            var volume = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPoint(root, volume, volume.Capacity)) throw new LockException("อ่านตัวตนของไดรฟ์ไม่ได้");
            int number = DiskNumber(root);
            var disk = Query(@"root\Microsoft\Windows\Storage", "SELECT UniqueId, SerialNumber, Size FROM MSFT_Disk WHERE Number = " + number).FirstOrDefault();
            if (disk == null) throw new LockException("อ่านข้อมูลดิสก์ของไดรฟ์นี้ไม่ได้");
            return new DriveIdentity
            {
                Root = root, Label = label.ToString(), Volume = volume.ToString(), Serial = serial, Size = new DriveInfo(root).TotalSize, Disk = number,
                DiskId = string.Join("|", new[] { "UniqueId", "SerialNumber", "Size" }.Select(k => Convert.ToString(disk[k], CultureInfo.InvariantCulture)).ToArray())
                    .Replace("\r", "").Replace("\n", "")
            };
        }

        static List<ManagementBaseObject> Query(string scope, string query)
        {
            using (var s = new ManagementObjectSearcher(scope, query))
            using (var r = s.Get()) return r.Cast<ManagementBaseObject>().ToList();
        }

        static bool IsEncrypted(string root)
        {
            try
            {
                return Query(@"root\cimv2\Security\MicrosoftVolumeEncryption", "SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter = '" + root.Substring(0, 2) + "'")
                    .Any(v => Convert.ToUInt32(v["ProtectionStatus"]) != 0);
            }
            catch (ManagementException) { return false; }   // Windows รุ่นที่ไม่มี BitLocker
        }

        // ---------- 2) สำรองและตรวจชุดสำรอง ----------
        public static Backup Prepare(DriveIdentity id, string backupRoot, Action<string> step, Action<string> log, CancelFlag cancel)
        {
            Stage("preflight");
            step("ขั้น 1/4 ตรวจไฟล์ในไดรฟ์...");
            var entries = Enumerate(id.Root, cancel);
            var unreadable = new List<string>();
            foreach (var e in entries.Where(x => !x.IsDir))
            {
                CheckCancel(cancel);
                try { using (new FileStream(Long(id.Root + e.Rel), FileMode.Open, FileAccess.Read, FileShare.Read)) { } }
                catch (Exception ex) { unreadable.Add(e.Rel + " (" + ex.Message + ")"); }
            }
            if (unreadable.Count > 0)
                throw new LockException("อ่านไฟล์ไม่ได้ " + unreadable.Count + " รายการ จึงยังไม่ทำอะไรกับไดรฟ์\nปิดโปรแกรมที่เปิดไฟล์อยู่ หรือซ่อมไดรฟ์ แล้วลองใหม่\n\n"
                    + string.Join("\n", unreadable.Take(8).ToArray()));
            var reserved = entries.FirstOrDefault(e => NtfsReserved.Contains(e.Rel, StringComparer.OrdinalIgnoreCase));
            if (reserved != null) throw new LockException("มีไฟล์ชื่อ " + reserved.Rel + " ซึ่งใช้บน NTFS ไม่ได้ เปลี่ยนชื่อก่อน");

            long bytes = entries.Sum(e => e.Size);
            int files = entries.Count(e => !e.IsDir);
            // NTFS กินพื้นที่ของตัวเอง: ถ้าไดรฟ์เกือบเต็ม คืนไฟล์จะไม่พอ ต้องรู้ก่อน format
            long needOnDrive = entries.Sum(e => (e.Size + 4095) / 4096 * 4096) + entries.Count * 4096L + Math.Max(80L * 1048576, id.Size / 100);
            if (needOnDrive > id.Size)
                throw new LockException("ไดรฟ์เต็มเกินไป หลัง format เป็น NTFS อาจคืนไฟล์ได้ไม่ครบ\nย้ายไฟล์ออกบางส่วน (ประมาณ " + Gb(needOnDrive - id.Size) + " ขึ้นไป) แล้วลองใหม่");

            backupRoot = Path.GetFullPath(backupRoot);
            var backupDrive = new DriveInfo(Path.GetPathRoot(backupRoot));
            if (DriveNumberOrFail(backupDrive.Name) == id.Disk) throw new LockException("ที่เก็บชุดสำรองอยู่บนดิสก์เดียวกับไดรฟ์ต้นทาง");
            if (backupDrive.DriveFormat != "NTFS") throw new LockException("ที่เก็บชุดสำรองต้องเป็นไดรฟ์ NTFS");
            long need = bytes + entries.Count * 4096L + Math.Max(200L * 1048576, bytes / 20);
            if (backupDrive.AvailableFreeSpace < need)
                throw new LockException("พื้นที่ว่างในเครื่องไม่พอสำหรับชุดสำรอง ต้องมีว่าง " + Gb(need) + " แต่ว่างอยู่ " + Gb(backupDrive.AvailableFreeSpace));

            var b = new Backup
            {
                Folder = CreateBackupFolder(backupRoot, id), Label = id.Label, SourceSerial = id.Serial, DiskId = id.DiskId,
                DriveSize = id.Size, Bytes = bytes, Files = files
            };
            b.Save();
            log("สำรอง " + id.Root + " (" + files + " ไฟล์, " + Gb(bytes) + ") ไปที่ " + b.Folder + " (ไม่รวมถังขยะและ System Volume Information)");

            var progress = new Progress(step, "ขั้น 2/4 สำรองไฟล์", files, bytes);
            Directory.CreateDirectory(Long(b.FilesDir));
            foreach (var e in entries)
            {
                CheckCancel(cancel);
                string to = Path.Combine(b.FilesDir, e.Rel);
                if (e.IsDir) { Directory.CreateDirectory(Long(to)); continue; }
                try { e.Sha = Copy(Long(id.Root + e.Rel), Long(to), FileMode.CreateNew, cancel, progress); }
                catch (Exception ex) { if (ex is LockException || ex is OperationCanceledException) throw; throw new LockException("สำรองไฟล์ไม่สำเร็จ: " + e.Rel + "\n(" + ex.Message + ")"); }
                SetInfo(Long(to), e, log);
            }
            foreach (var e in entries.Where(x => x.IsDir).Reverse()) SetInfo(Long(Path.Combine(b.FilesDir, e.Rel)), e, log);
            WriteManifest(b, entries);

            Stage("copied");
            VerifyBackup(b, entries, cancel, new Progress(step, "ขั้น 2/4 ตรวจชุดสำรอง", files, bytes));
            CheckUnchanged(id.Root, entries, cancel);
            b.Phase = Backup.Verified; b.Save();
            log("ชุดสำรองผ่านการตรวจแล้ว");
            return b;
        }

        static void VerifyBackup(Backup b, List<BackupEntry> entries, CancelFlag cancel, Progress progress)
        {
            foreach (var e in entries)
            {
                CheckCancel(cancel);
                string copy = Long(Path.Combine(b.FilesDir, e.Rel));
                if (e.IsDir ? !Directory.Exists(copy) : !File.Exists(copy) || HashFromDisk(copy, cancel, progress) != e.Sha)
                    throw new LockException("ชุดสำรองไม่ตรงกับต้นฉบับ: " + e.Rel);
            }
        }

        static void CheckCancel(CancelFlag cancel)
        {
            if (cancel.Requested) throw new OperationCanceledException("ยกเลิกแล้ว");
        }

        // ทุกไฟล์และโฟลเดอร์ (โฟลเดอร์แม่มาก่อนลูกเสมอ) อ่านไม่ได้แม้จุดเดียว = หยุด
        static List<BackupEntry> Enumerate(string root, CancelFlag cancel)
        {
            var list = new List<BackupEntry>();
            var pending = new Queue<string>();
            pending.Enqueue("");
            string prefix = Long(root);
            while (pending.Count > 0)
            {
                CheckCancel(cancel);
                string rel = pending.Dequeue();
                FileSystemInfo[] items;
                try { items = new DirectoryInfo(prefix + rel).GetFileSystemInfos(); }
                catch (Exception ex) { throw new LockException("อ่านโฟลเดอร์ไม่ได้: " + root + rel + "\nจึงยังไม่ทำอะไรกับไดรฟ์\n(" + ex.Message + ")"); }
                foreach (var i in items.OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    if (rel.Length == 0 && SkipAtRoot.Contains(i.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    string path = rel.Length == 0 ? i.Name : rel + "\\" + i.Name;
                    if ((i.Attributes & FileAttributes.ReparsePoint) != 0) throw new LockException("มีทางลัดระดับระบบ (junction) ในไดรฟ์ สำรองไม่ได้: " + path);
                    bool dir = (i.Attributes & FileAttributes.Directory) != 0;
                    list.Add(new BackupEntry
                    {
                        IsDir = dir, Rel = path, Sha = "", Size = dir ? 0 : ((FileInfo)i).Length, Attr = i.Attributes & Kept,
                        Created = Ticks(() => i.CreationTimeUtc), Written = Ticks(() => i.LastWriteTimeUtc)
                    });
                    if (dir) pending.Enqueue(path);
                }
            }
            return list;
        }

        static long Ticks(Func<DateTime> time)
        {
            try { return time().Ticks; }
            catch (ArgumentOutOfRangeException) { return 0; }   // เวลาเสียบนไดรฟ์
        }

        // ต้นทางต้องเหมือนตอนที่ก๊อปมาทุกอย่าง (เวลาของโฟลเดอร์ไม่นับ)
        static void CheckUnchanged(string root, List<BackupEntry> entries, CancelFlag cancel)
        {
            var now = Enumerate(root, cancel).ToDictionary(e => e.Rel, StringComparer.Ordinal);
            string changed = null;
            foreach (var e in entries)
            {
                BackupEntry n;
                if (!now.TryGetValue(e.Rel, out n) || n.IsDir != e.IsDir || n.Size != e.Size || n.Attr != e.Attr || (!e.IsDir && n.Written != e.Written)) { changed = e.Rel; break; }
            }
            if (changed == null && now.Count != entries.Count)
                changed = now.Keys.Except(entries.Select(e => e.Rel), StringComparer.Ordinal).FirstOrDefault();
            if (changed != null) throw new LockException("ไฟล์ในไดรฟ์เปลี่ยนไประหว่างสำรอง (" + changed + ") จึงยังไม่ format\nอย่าเพิ่งใช้ไฟล์ในไดรฟ์ แล้วลองใหม่");
        }

        static string CreateBackupFolder(string backupRoot, DriveIdentity id)
        {
            RefuseReparse(backupRoot);
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(true, false);
            foreach (var sid in new[] {
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                WindowsIdentity.GetCurrent().User })
                sec.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(backupRoot);
            Directory.SetAccessControl(backupRoot, sec);

            var safe = new string(id.Label.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ').ToArray()).Trim();
            if (safe.Length == 0) safe = "USB";
            string folder = Path.Combine(backupRoot, safe + "-" + id.Serial.ToString("X8") + "-" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
            if (Directory.Exists(folder)) folder += "_" + Guid.NewGuid().ToString("N").Substring(0, 4);
            Directory.CreateDirectory(folder, sec);
            RefuseReparse(folder);
            return folder;
        }

        static void RefuseReparse(string path)
        {
            for (var d = new DirectoryInfo(path); d != null && d.Parent != null; d = d.Parent)
                if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new LockException("โฟลเดอร์ " + d.FullName + " ผิดปกติ (เป็นทางลัดไปที่อื่น) จึงไม่เก็บชุดสำรองไว้ที่นั่น");
        }

        static void WriteManifest(Backup b, List<BackupEntry> entries)
        {
            var sb = new StringBuilder();
            foreach (var e in entries)
                sb.Append(e.IsDir ? "D" : "F").Append('\t').Append(e.Size).Append('\t').Append(e.Sha).Append('\t')
                  .Append((int)e.Attr).Append('\t').Append(e.Created).Append('\t').Append(e.Written).Append('\t').Append(e.Rel).Append('\n');
            var data = Encoding.UTF8.GetBytes(sb.ToString());
            using (var f = new FileStream(b.ManifestPath, FileMode.Create, FileAccess.Write)) { f.Write(data, 0, data.Length); f.Flush(true); }
            using (var sha = SHA256.Create()) b.ManifestSha = Hex(sha.ComputeHash(data));
            b.Save();
        }

        static List<BackupEntry> ReadManifest(Backup b)
        {
            var data = File.ReadAllBytes(b.ManifestPath);
            using (var sha = SHA256.Create())
                if (Hex(sha.ComputeHash(data)) != b.ManifestSha) throw new LockException("รายการไฟล์ของชุดสำรองเสียหาย เปิดโฟลเดอร์ชุดสำรองแล้วก๊อปไฟล์เองได้\n" + b.FilesDir);
            var list = new List<BackupEntry>();
            foreach (var line in Encoding.UTF8.GetString(data).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = line.Split(new[] { '\t' }, 7);
                var e = new BackupEntry { IsDir = p[0] == "D", Size = long.Parse(p[1]), Sha = p[2], Attr = (FileAttributes)int.Parse(p[3]), Created = long.Parse(p[4]), Written = long.Parse(p[5]), Rel = p[6] };
                if (e.Rel.Split('\\').Any(x => x.Length == 0 || x == "." || x == "..") || e.Rel.IndexOf(':') >= 0) throw new LockException("รายการไฟล์ของชุดสำรองผิดปกติ");
                list.Add(e);
            }
            return list;
        }

        // ---------- 3) format แล้วคืนไฟล์ ----------
        // เรียกหลังผู้ใช้ยืนยันครั้งสุดท้ายเท่านั้น; formatting = จุดที่ยกเลิกไม่ได้แล้ว
        public static void EraseAndRestore(DriveIdentity id, Backup b, bool allowFixed, CancelFlag cancel, Action formatting, Action<string> step, Action<string> log)
        {
            SetActive(b.Folder, true);
            try
            {
                Stage("confirm");
                step("ขั้น 3/4 ตรวจไดรฟ์อีกครั้งก่อน format...");
                if (b.Phase != Backup.Verified) throw new LockException("ชุดสำรองยังไม่ผ่านการตรวจ");
                var entries = ReadManifest(b);
                DriveIdentity now;
                try { now = Identify(id.Root, allowFixed); }
                catch (Exception ex) { throw new LockException("ไดรฟ์ไม่เหมือนตอนเริ่ม จึงไม่ format\n(" + ex.Message + ")"); }
                if (!id.Same(now)) throw new LockException("ไดรฟ์ที่ " + id.Root.TrimEnd('\\') + " ไม่ใช่ตัวเดิม จึงไม่ format");
                // หน้าต่างยืนยันอาจเปิดค้างนาน: ชุดสำรองต้องยังครบก่อนลบต้นฉบับ
                VerifyBackup(b, entries, cancel, new Progress(step, "ขั้น 3/4 ตรวจชุดสำรองอีกครั้ง", b.Files, b.Bytes));
                CheckUnchanged(id.Root, entries, cancel);

                var volume = Volume(id);
                EnsureNotInUse(id.Root);
                // โปรแกรมที่เพิ่งปิดไฟล์ระหว่างรออาจเขียนเพิ่ม
                CheckUnchanged(id.Root, entries, cancel);
                if (!id.Same(Read(id.Root))) throw new LockException("ไดรฟ์ที่ " + id.Root.TrimEnd('\\') + " ไม่ใช่ตัวเดิม จึงไม่ format");

                formatting();
                CheckCancel(cancel);
                b.Phase = Backup.Formatting; b.Save();
                step("ขั้น 3/4 กำลัง format เป็น NTFS... ห้ามถอดแฟลชไดรฟ์");
                uint code; string error = null;
                try
                {
                    var args = volume.GetMethodParameters("Format");
                    args["FileSystem"] = "NTFS"; args["QuickFormat"] = true; args["Label"] = id.Label;
                    code = Convert.ToUInt32(volume.InvokeMethod("Format", args, null)["ReturnValue"]);
                }
                catch (Exception ex) { code = uint.MaxValue; error = ex.Message; }

                string fs = WaitFormat(id.Root);
                if (code != 0 || fs != "NTFS")
                {
                    // ถือว่าไม่มีอะไรถูกลบ เฉพาะรหัสที่แปลว่า format ไม่เคยเริ่ม และไฟล์ยังครบเหมือนเดิม
                    bool untouched = false;
                    if (error == null && new uint[] { 1, 2, 3, 6, 7, 8, 10 }.Contains(code) && fs == "exFAT")
                        try { untouched = Read(id.Root).Serial == id.Serial; if (untouched) CheckUnchanged(id.Root, entries, cancel); }
                        catch (Exception) { untouched = false; }
                    if (untouched) { b.Phase = Backup.Verified; b.Save(); }
                    throw new LockException("format ไม่สำเร็จ (" + (error ?? "รหัส " + code) + ")\n\n"
                        + (untouched ? "ไดรฟ์ยังเป็น exFAT เหมือนเดิม ปิดโปรแกรมที่เปิดไฟล์อยู่ แล้วลองใหม่" : "ไฟล์ของคุณอยู่ครบในชุดสำรอง: format ไดรฟ์เป็น NTFS ใน Windows แล้วกด \"คืนไฟล์อีกครั้ง\"")
                        + "\n\nชุดสำรอง: " + b.Folder);
                }
                var after = Read(id.Root);
                if (after.Disk != id.Disk || after.DiskId != id.DiskId)
                    throw new LockException("ไดรฟ์ถูกเปลี่ยนระหว่าง format จึงยังไม่คืนไฟล์\n\nชุดสำรอง: " + b.Folder);
                b.NewSerial = after.Serial; b.Phase = Backup.Formatted; b.Save();
                log("format " + id.Root + " เป็น NTFS แล้ว");
                RestoreFiles(b, entries, id.Root, step, log);
            }
            finally { SetActive(b.Folder, false); }
        }

        static ManagementObject Volume(DriveIdentity id)
        {
            foreach (var o in Query(@"root\cimv2", "SELECT * FROM Win32_Volume WHERE DriveLetter = '" + id.Root.Substring(0, 2) + "'").Cast<ManagementObject>())
                if (string.Equals(o["DeviceID"] as string, id.Volume, StringComparison.OrdinalIgnoreCase)) return o;
            throw new LockException("Windows ไม่พบ volume ของไดรฟ์นี้ จึงไม่ format");
        }

        // ล็อก volume ได้ = ไม่มีใครเปิดไฟล์ค้าง (ไม่มีการบังคับ dismount)
        static void EnsureNotInUse(string root)
        {
            using (var h = CreateFile("\\\\.\\" + root.Substring(0, 2), 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new LockException("เปิดไดรฟ์เพื่อ format ไม่ได้");
                uint n;
                for (int i = 0; i < 20; i++)
                {
                    if (DeviceIoControl(h, 0x00090018 /* FSCTL_LOCK_VOLUME */, IntPtr.Zero, 0, IntPtr.Zero, 0, out n, IntPtr.Zero))
                    {
                        DeviceIoControl(h, 0x0009001C /* FSCTL_UNLOCK_VOLUME */, IntPtr.Zero, 0, IntPtr.Zero, 0, out n, IntPtr.Zero);
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
            }
            throw new LockException("มีโปรแกรมเปิดไฟล์ในไดรฟ์อยู่ จึงยังไม่ format\nปิดหน้าต่างและโปรแกรมที่ใช้ไดรฟ์นี้ แล้วลองใหม่");
        }

        static string WaitFormat(string root)
        {
            for (int i = 0; i < 60; i++)
            {
                try { return new DriveInfo(root).DriveFormat; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                System.Threading.Thread.Sleep(500);
            }
            return "";
        }

        // คืนไฟล์ชุดสำรองลงไดรฟ์ NTFS (ครั้งแรก หรือทำต่อหลังถูกขัด) ไม่ format และไม่เขียนทับไฟล์ที่ต่างกัน
        public static void Resume(Backup b, string drive, bool allowFixed, Action<string> step, Action<string> log)
        {
            string root = DriveLock.RequireUsable(drive, allowFixed);
            if (new DriveInfo(root).DriveFormat == "exFAT") throw new LockException("ไดรฟ์นี้ยังเป็น exFAT ถ้าไฟล์ยังอยู่ครบ ไม่ต้องคืน กด \"ล็อก\" ใหม่ได้เลย\nถ้าจะคืนจากชุดสำรอง ให้ก๊อปไฟล์ใหม่ในไดรฟ์ออกก่อน แล้ว format เป็น NTFS ใน Windows");
            if (new DriveInfo(root).DriveFormat != "NTFS") throw new LockException("ไดรฟ์ปลายทางต้องเป็น NTFS: format เป็น NTFS ใน Windows ก่อน แล้วกด \"คืนไฟล์อีกครั้ง\"");
            if (DriveLock.IsLocked(root)) throw new LockException("ไดรฟ์ปลายทางล็อกอยู่ ปลดล็อกก่อน");
            if (DriveNumberOrFail(Path.GetPathRoot(b.Folder)) == DriveNumberOrFail(root)) throw new LockException("ไดรฟ์ปลายทางเป็นดิสก์เดียวกับที่เก็บชุดสำรอง");
            if (!b.Unfinished) throw new LockException("ชุดสำรองนี้ไม่ได้ค้างอยู่");
            SetActive(b.Folder, true);
            try
            {
                var entries = ReadManifest(b);
                b.NewSerial = Read(root).Serial; b.Phase = Backup.Formatted; b.Save();
                RestoreFiles(b, entries, root, step, log);
            }
            finally { SetActive(b.Folder, false); }
        }

        static void RestoreFiles(Backup b, List<BackupEntry> entries, string root, Action<string> step, Action<string> log)
        {
            var cancel = new CancelFlag();   // ยกเลิกไม่ได้แล้ว
            uint serial = Read(root).Serial;
            string id = Path.GetFileName(b.Folder).GetHashCode().ToString("X8") + b.ManifestSha.Substring(0, 8);
            try
            {
                Stage("restore");
                var progress = new Progress(step, "ขั้น 4/4 คืนไฟล์และตรวจสอบ", b.Files, b.Bytes);
                int n = 0;
                foreach (var e in entries)
                {
                    string to = Long(root + e.Rel);
                    if (e.IsDir)
                    {
                        if (File.Exists(to)) throw new LockException("มีไฟล์ชื่อเดียวกับโฟลเดอร์อยู่แล้ว: " + e.Rel);
                        Directory.CreateDirectory(to);
                        continue;
                    }
                    if (Directory.Exists(to)) throw new LockException("มีโฟลเดอร์ชื่อเดียวกับไฟล์อยู่แล้ว: " + e.Rel);
                    if (File.Exists(to))
                    {
                        if (HashFromDisk(to, cancel, progress) != e.Sha) throw new LockException("มีไฟล์เดิมที่เนื้อหาต่างกันอยู่ในไดรฟ์ โปรแกรมไม่เขียนทับ: " + e.Rel);
                        SetInfo(to, e, log);
                    }
                    else
                    {
                        // ก๊อปเป็นไฟล์ชั่วคราวก่อน ตรวจผ่านแล้วค่อยเปลี่ยนชื่อ: ถูกขัดกลางทางจะไม่เหลือไฟล์ครึ่งเดียวในชื่อจริง
                        string part = Long(root + e.Rel.Substring(0, e.Rel.LastIndexOf('\\') + 1) + PartPrefix + id + "_" + n);
                        if (File.Exists(part)) { File.SetAttributes(part, FileAttributes.Normal); File.Delete(part); }
                        if (Copy(Long(Path.Combine(b.FilesDir, e.Rel)), part, FileMode.CreateNew, cancel, null) != e.Sha) throw new LockException("ไฟล์ในชุดสำรองเสียหาย: " + e.Rel);
                        if (HashFromDisk(part, cancel, progress) != e.Sha) throw new LockException("เขียนลงแฟลชไดรฟ์แล้วอ่านกลับไม่ตรง: " + e.Rel);
                        SetInfo(part, e, log);
                        File.Move(part, to);
                    }
                    if (++n == 1) Stage("restored-1");
                }
                foreach (var e in entries.Where(x => x.IsDir).Reverse()) SetInfo(Long(root + e.Rel), e, log);

                // อ่านตรวจอีกรอบหลังเขียนครบ: แฟลชไดรฟ์ปลอมความจุ/ใกล้เสีย ไฟล์ที่เขียนทีหลังอาจทับไฟล์ก่อนหน้า
                progress = new Progress(step, "ขั้น 4/4 ตรวจรอบสุดท้าย", b.Files, b.Bytes);
                foreach (var e in entries)
                {
                    string to = Long(root + e.Rel);
                    if (e.IsDir ? !Directory.Exists(to) : !File.Exists(to) || HashFromDisk(to, cancel, progress) != e.Sha)
                        throw new LockException("ตรวจแล้วคืนไฟล์ไม่ครบ: " + e.Rel);
                }
                if (Read(root).Serial != serial) throw new LockException("ไดรฟ์ถูกเปลี่ยนระหว่างคืนไฟล์");
                b.Phase = Backup.Restored; b.Save();
                log("คืนไฟล์ครบและตรวจแล้ว " + b.Files + " ไฟล์");
            }
            catch (Exception ex)
            {
                throw new LockException("คืนไฟล์ไม่สำเร็จ ยังไม่ได้ล็อก\nไฟล์ของคุณอยู่ครบในชุดสำรอง อย่าเพิ่งลบ\n" + b.Folder
                    + "\n\nแก้สาเหตุแล้วกด \"คืนไฟล์อีกครั้ง\"\n\n(" + ex.Message + ")");
            }
        }

        static void SetInfo(string path, BackupEntry e, Action<string> log)
        {
            try
            {
                File.SetAttributes(path, FileAttributes.Normal);
                if (e.IsDir)
                {
                    if (e.Created > 0) Directory.SetCreationTimeUtc(path, new DateTime(e.Created, DateTimeKind.Utc));
                    if (e.Written > 0) Directory.SetLastWriteTimeUtc(path, new DateTime(e.Written, DateTimeKind.Utc));
                }
                else
                {
                    if (e.Created > 0) File.SetCreationTimeUtc(path, new DateTime(e.Created, DateTimeKind.Utc));
                    if (e.Written > 0) File.SetLastWriteTimeUtc(path, new DateTime(e.Written, DateTimeKind.Utc));
                }
            }
            catch (ArgumentOutOfRangeException) { log("ตั้งเวลาเดิมไม่ได้: " + e.Rel); }
            if (e.Attr != 0) File.SetAttributes(path, e.Attr);
        }

        // ---------- ชุดสำรองที่เก็บอยู่ ----------
        public static List<Backup> List(string backupRoot)
        {
            var list = new List<Backup>();
            try
            {
                if (!Directory.Exists(backupRoot)) return list;
                foreach (var d in Directory.GetDirectories(backupRoot))
                {
                    try { var b = Backup.Load(d); if (b != null) list.Add(b); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return list;
        }

        // ผู้ใช้กดลบเอง: เฉพาะชุดที่คืนครบและตรวจผ่านแล้ว และเฉพาะโฟลเดอร์ลูกของที่เก็บชุดสำรอง
        public static void Delete(Backup b, string backupRoot)
        {
            string folder = Path.GetFullPath(b.Folder).TrimEnd('\\');
            var now = Backup.Load(folder);
            if (now == null || now.Phase != Backup.Restored || IsActive(folder)
                || !string.Equals(Path.GetDirectoryName(folder), Path.GetFullPath(backupRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new LockException("ลบชุดสำรองนี้ไม่ได้");
            RefuseReparse(folder);
            DeleteTree(new DirectoryInfo(Long(folder)));
        }

        static void DeleteTree(DirectoryInfo dir)
        {
            if ((dir.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                foreach (var f in dir.GetFiles()) { f.Attributes = FileAttributes.Normal; f.Delete(); }
                foreach (var d in dir.GetDirectories()) DeleteTree(d);
            }
            dir.Attributes = FileAttributes.Directory;
            dir.Delete();
        }

        // ---------- ก๊อปและตรวจ ----------
        class Progress
        {
            readonly Action<string> step; readonly string title; readonly int files; readonly long bytes;
            readonly Stopwatch clock = Stopwatch.StartNew();
            int done; long read;
            public Progress(Action<string> step, string title, int files, long bytes) { this.step = step; this.title = title; this.files = files; this.bytes = bytes; Show(); }
            public void Add(long n) { read += n; if (clock.ElapsedMilliseconds > 1000) Show(); }
            public void FileDone() { done++; if (clock.ElapsedMilliseconds > 1000 || done == files) Show(); }
            void Show() { clock.Restart(); step(title + " " + done + "/" + files + " ไฟล์ · " + Gb(read) + " / " + Gb(bytes)); }
        }

        // ก๊อปและคืน SHA-256 ของข้อมูลที่อ่านจากต้นทาง เขียนลงดิสก์จริงก่อนจบ
        static string Copy(string from, string to, FileMode mode, CancelFlag cancel, Progress progress)
        {
            var buffer = new byte[1 << 20];
            using (var sha = SHA256.Create())
            {
                using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan))
                using (var output = new FileStream(to, mode, FileAccess.Write, FileShare.None))
                {
                    long length = input.Length, total = 0;
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        CheckCancel(cancel);
                        output.Write(buffer, 0, n);
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        total += n;
                        if (progress != null) progress.Add(n);
                    }
                    if (total != length) throw new IOException("อ่านไฟล์ได้ไม่ครบ");
                    output.Flush(true);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                if (progress != null) progress.FileDone();
                return Hex(sha.Hash);
            }
        }

        // อ่านแบบไม่ผ่าน cache ของ Windows เพื่อให้ได้สิ่งที่อยู่บนดิสก์จริง
        static string HashFromDisk(string path, CancelFlag cancel, Progress progress)
        {
            const int chunk = 1 << 20;
            using (var h = CreateFile(path, 0x80000000, 1 /* share read */, IntPtr.Zero, 3, 0x20000000 | 0x08000000 /* NO_BUFFERING | SEQUENTIAL */, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new IOException("เปิดไฟล์เพื่อตรวจไม่ได้ (รหัส " + Marshal.GetLastWin32Error() + ")");
                IntPtr aligned = VirtualAlloc(IntPtr.Zero, (UIntPtr)chunk, 0x3000, 0x04);
                if (aligned == IntPtr.Zero) throw new IOException("หน่วยความจำไม่พอ");
                try
                {
                    var buffer = new byte[chunk];
                    using (var sha = SHA256.Create())
                    {
                        uint n;
                        do
                        {
                            CheckCancel(cancel);
                            if (!ReadFile(h, aligned, chunk, out n, IntPtr.Zero)) throw new IOException("อ่านไฟล์เพื่อตรวจไม่ได้ (รหัส " + Marshal.GetLastWin32Error() + ")");
                            Marshal.Copy(aligned, buffer, 0, (int)n);
                            sha.TransformBlock(buffer, 0, (int)n, null, 0);
                            if (progress != null) progress.Add(n);
                        } while (n == chunk);
                        sha.TransformFinalBlock(buffer, 0, 0);
                        if (progress != null) progress.FileDone();
                        return Hex(sha.Hash);
                    }
                }
                finally { VirtualFree(aligned, UIntPtr.Zero, 0x8000); }
            }
        }

        static string Hex(byte[] data) { return BitConverter.ToString(data).Replace("-", ""); }

        // ---------- Win32 ----------
        static int DriveNumberOrFail(string root)
        {
            return DiskNumber(Path.GetPathRoot(root.StartsWith("\\\\?\\") ? root.Substring(4) : root));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DeviceNumber { public int Type, Number, Partition; }

        static int DiskNumber(string root)
        {
            using (var h = CreateFile("\\\\.\\" + root.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                DeviceNumber d; uint n;
                if (h.IsInvalid || !DeviceIoControl(h, 0x002D1080 /* IOCTL_STORAGE_GET_DEVICE_NUMBER */, IntPtr.Zero, 0, out d, 12, out n, IntPtr.Zero))
                    throw new LockException("หาดิสก์ของไดรฟ์ " + root.TrimEnd('\\') + " ไม่ได้ จึงไม่ทำต่อ");
                return d.Number;
            }
        }

        static uint VolumeFlags(string root)
        {
            var label = new StringBuilder(261); var fs = new StringBuilder(261);
            uint serial, max, flags;
            if (!GetVolumeInformation(root, label, label.Capacity, out serial, out max, out flags, fs, fs.Capacity))
                throw new LockException("อ่านไดรฟ์ " + root.TrimEnd('\\') + " ไม่ได้");
            return flags;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, uint inputSize, IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, uint inputSize, out DeviceNumber output, uint outputSize, out uint returned, IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformation(string root, StringBuilder label, int labelSize, out uint serial, out uint maxLength, out uint flags, StringBuilder fs, int fsSize);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder name, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle h, IntPtr buffer, int count, out uint read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll")]
        static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);
    }
}
