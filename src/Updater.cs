// ตรวจและติดตั้งอัปเดตจาก GitHub Releases (repo public ไม่ต้องใช้ token)
// ความปลอดภัย: ไฟล์ที่โหลดมาต้องมี SHA-256 ตรงกับที่ประกาศใน release ไม่งั้นไม่ติดตั้ง
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace UsbGuard
{
    class UpdateInfo
    {
        public Version Version;
        public string Tag, Notes, PageUrl, ExeUrl, Sha256;   // Sha256 อาจเป็น null ถ้า release ไม่ได้ประกาศ
    }

    static class Updater
    {
        public const string Repo = "ThanasornLim/UsbGuard";
        const string AssetName = "UsbGuard.exe";
        public static string ReleasesPage { get { return "https://github.com/" + Repo + "/releases/latest"; } }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "UsbGuard-Updater";
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            return wc;
        }

        public static Version Current { get { return new Version(AppInfo.Version); } }

        // คืนค่า null ถ้าไม่มีเวอร์ชันใหม่กว่า
        public static UpdateInfo Check()
        {
            string json;
            try { using (var wc = Client()) json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest"); }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null && resp.StatusCode == HttpStatusCode.NotFound) return null;   // ยังไม่มี release เลย
                throw;
            }
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

            string tag = Str(root, "tag_name");
            Version v;
            if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out v)) return null;
            if (v <= Current) return null;

            var info = new UpdateInfo { Version = v, Tag = tag, Notes = Str(root, "body") ?? "", PageUrl = Str(root, "html_url") ?? ReleasesPage };
            string shaFileUrl = null;
            var assets = root.ContainsKey("assets") ? root["assets"] as IEnumerable : null;
            if (assets != null)
                foreach (var o in assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = Str(a, "name") ?? "";
                    if (name.Equals(AssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        info.ExeUrl = Str(a, "browser_download_url");
                        string digest = Str(a, "digest");                  // GitHub ใส่ให้เอง: "sha256:..."
                        if (digest != null && digest.StartsWith("sha256:")) info.Sha256 = digest.Substring(7);
                    }
                    else if (name.Equals(AssetName + ".sha256", StringComparison.OrdinalIgnoreCase))
                        shaFileUrl = Str(a, "browser_download_url");
                }
            if (info.Sha256 == null && shaFileUrl != null)
                using (var wc = Client()) info.Sha256 = wc.DownloadString(shaFileUrl).Trim().Split(' ', '\t', '\r', '\n')[0];
            if (info.Sha256 != null) info.Sha256 = info.Sha256.ToLowerInvariant();
            return info;
        }

        static string Str(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o as string : null; }

        // โหลด exe ใหม่ ตรวจ SHA-256 แล้วคืน path ของไฟล์ที่พร้อมติดตั้ง
        public static string Download(UpdateInfo info, Action<int> progress)
        {
            if (info.ExeUrl == null) throw new Exception("release นี้ไม่มีไฟล์ " + AssetName);
            if (info.Sha256 == null) throw new Exception("release นี้ไม่ได้ประกาศ SHA-256 จึงไม่ติดตั้งให้อัตโนมัติ");
            string dir = Path.Combine(Scanner.DataDir, "update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "UsbGuard_" + info.Version + ".exe");
            if (File.Exists(file)) File.Delete(file);

            using (var wc = Client())
            {
                var done = new System.Threading.ManualResetEvent(false);
                Exception err = null;
                wc.DownloadProgressChanged += (s, e) => { if (progress != null) progress(e.ProgressPercentage); };
                wc.DownloadFileCompleted += (s, e) => { err = e.Error; done.Set(); };
                wc.DownloadFileAsync(new Uri(info.ExeUrl), file);
                done.WaitOne();
                if (err != null) throw err;
            }

            string actual;
            using (var sha = SHA256.Create()) using (var fs = File.OpenRead(file))
                actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            if (actual != info.Sha256)
            {
                File.Delete(file);
                throw new Exception("ไฟล์ที่โหลดมาไม่ตรงกับ SHA-256 ที่ประกาศไว้ (อาจเสียหายหรือถูกแก้ไข) ยกเลิกการอัปเดต");
            }
            return file;
        }

        // สลับไฟล์: รอโปรแกรมนี้ปิด -> แทนที่ exe -> เปิดตัวใหม่
        public static void ApplyAndRestart(string newExe)
        {
            string target = System.Windows.Forms.Application.ExecutablePath;
            int pid = Process.GetCurrentProcess().Id;
            string bat = Path.Combine(Path.GetDirectoryName(newExe), "apply_update.cmd");
            File.WriteAllText(bat,
                "@echo off\r\nchcp 65001 >nul\r\n" +
                ":wait\r\n" +
                "tasklist /FI \"PID eq " + pid + "\" | find \"" + pid + "\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                "copy /y \"" + target + "\" \"" + target + ".old\" >nul\r\n" +
                "move /y \"" + newExe + "\" \"" + target + "\" >nul || (copy /y \"" + target + ".old\" \"" + target + "\" >nul)\r\n" +
                "start \"\" \"" + target + "\" /updated\r\n" +
                "del \"" + target + ".old\" >nul 2>&1\r\n" +
                "del \"%~f0\"\r\n", new UTF8Encoding(false));   // รองรับ path ภาษาไทย
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + bat + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
    }
}
