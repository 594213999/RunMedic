using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;

namespace RunMedic.Core
{
    /// <summary>
    /// 下载器：只允许 https，禁止跟随到 file/UNC，带进度、超时、SHA256 校验。
    /// 下载到 %TEMP%\RunMedic\downloads\ 并保留原始文件名。
    /// </summary>
    public static class Downloader
    {
        // .NET Framework 4.x 默认不启用 TLS 1.2，WebClient 直连 https 会抛
        // "未能创建 SSL/TLS 安全通道"。必须在首次请求前显式打开。
        // 用数值常量而不是 SecurityProtocolType.Tls12，以兼容 .NET 4.0 的枚举定义。
        private const int Tls12 = 3072;
        private const int Tls13 = 12288;

        static Downloader()
        {
            try
            {
                var current = (int)ServicePointManager.SecurityProtocol;
                int want = current | Tls12;
                try { want |= Tls13; } catch { }
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)want;
            }
            catch
            {
                // 极端情况下（受限环境）忽略，后续请求会给出明确错误
            }
            try
            {
                // aka.ms 是 301 跳转，必须允许自动跟随
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.DefaultConnectionLimit = 8;
            }
            catch { }
        }

        public static string CacheDirectory
        {
            get
            {
                var d = Path.Combine(Path.GetTempPath(), "RunMedic", "downloads");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        /// <summary>校验 URL 是否安全可下载（https 且非私网）。</summary>
        public static bool IsAllowedUrl(string url, out string reason)
        {
            reason = null;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u))
            {
                reason = "URL 格式无效";
                return false;
            }
            if (u.Scheme != Uri.UriSchemeHttps)
            {
                reason = "只允许 https，拒绝 " + u.Scheme;
                return false;
            }
            if (IsPrivateHost(u.Host))
            {
                reason = "拒绝私有地址或本机地址：" + u.Host;
                return false;
            }
            return true;
        }

        private static bool IsPrivateHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return true;
            var h = host.ToLowerInvariant();
            if (h == "localhost" || h == "127.0.0.1" || h == "::1") return true;
            IPAddress ip;
            if (IPAddress.TryParse(h, out ip))
            {
                var b = ip.GetAddressBytes();
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    if (b[0] == 10) return true;
                    if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                    if (b[0] == 192 && b[1] == 168) return true;
                    if (b[0] == 169 && b[1] == 254) return true;
                    if (b[0] == 127) return true;
                }
            }
            return false;
        }

        public sealed class Result
        {
            public bool Ok;
            public string Path;
            public string Sha256;
            public string Error;
            public long Bytes;
        }

        /// <summary>
        /// 下载到本地缓存。expectedSha256 非空时强制校验，不匹配则删除并报错。
        /// progress 回调参数：(已下载字节, 总字节或 -1, 说明)
        /// </summary>
        public static Result Fetch(string url, string expectedSha256, Action<long, long, string> progress = null)
        {
            var r = new Result();
            string reason;
            if (!IsAllowedUrl(url, out reason))
            {
                r.Error = reason;
                return r;
            }

            string fileName;
            try
            {
                var u = new Uri(url);
                fileName = Path.GetFileName(u.LocalPath);
                if (string.IsNullOrEmpty(fileName)) fileName = "download.bin";
                foreach (var c in Path.GetInvalidFileNameChars())
                    fileName = fileName.Replace(c, '_');

                // aka.ms 这类短链重定向后，文件名可能没有扩展名
                // （如 highdpimfc2013x64enu）。Process.Start 对无扩展名的
                // PE 文件可能拒绝执行，所以这里统一补 .exe。
                if (string.IsNullOrEmpty(Path.GetExtension(fileName)))
                    fileName += ".exe";
            }
            catch { fileName = "download.bin"; }

            // 缓存键 = URL 指纹 + 文件名。
            // 只用文件名会碰撞：VC++ 2005/2008/2010/2012 的 x64 包 URL 末段
            // 全叫 vcredist_x64.exe（Windows 文件名大小写不敏感），且调用方
            // 不传期望哈希，缓存命中即复用——修复队列连续装多个版本时，
            // 后面的版本会拿到前面版本的安装包（验签能过，但装错版本）。
            // 加 URL 的 SHA256 前 8 位作前缀：同一 URL 仍命中同一缓存，不同 URL 不再碰撞。
            string urlKey;
            using (var sha = SHA256.Create())
            {
                var hb = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url));
                var sb = new System.Text.StringBuilder(8);
                for (int i = 0; i < 4; i++) sb.Append(hb[i].ToString("x2"));
                urlKey = sb.ToString();
            }

            var dest = Path.Combine(CacheDirectory, urlKey + "_" + fileName);
            try
            {
                // 已缓存且哈希匹配则直接复用
                if (File.Exists(dest))
                {
                    var existing = Sha256Of(dest);
                    if (string.IsNullOrEmpty(expectedSha256) || string.Equals(existing, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        r.Ok = true; r.Path = dest; r.Sha256 = existing;
                        r.Bytes = new FileInfo(dest).Length;
                        if (progress != null) progress(r.Bytes, r.Bytes, "已缓存，跳过下载");
                        return r;
                    }
                    try { File.Delete(dest); } catch { }
                }

                var tmp = dest + ".part";
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RunMedic/1.0");
                    wc.Headers.Add("Accept", "*/*");
                    // 节流：WebClient 的回调频率很高（每几十 KB 一次），
                    // 直接透传会把 UI 状态栏和日志刷爆。只在百分比跨过 2% 或完成时回调。
                    int lastPct = -1;
                    wc.DownloadProgressChanged += (s, e) =>
                    {
                        if (progress == null) return;
                        int pct = e.TotalBytesToReceive > 0
                            ? (int)(e.BytesReceived * 100L / e.TotalBytesToReceive)
                            : -1;
                        if (pct == lastPct) return;
                        if (pct >= 0 && lastPct >= 0 && pct - lastPct < 2) return;
                        lastPct = pct;
                        progress(e.BytesReceived, e.TotalBytesToReceive, "下载中");
                    };
                    var done = new System.Threading.ManualResetEvent(false);
                    Exception err = null;
                    wc.DownloadFileCompleted += (s, e) =>
                    {
                        if (e.Error != null) err = e.Error;
                        done.Set();
                    };
                    wc.DownloadFileAsync(new Uri(url), tmp);
                    if (!done.WaitOne(TimeSpan.FromMinutes(30)))
                    {
                        try { wc.CancelAsync(); } catch { }
                        r.Error = "下载超时（30 分钟）";
                        TryDelete(tmp);
                        return r;
                    }
                    if (err != null)
                    {
                        r.Error = "下载失败：" + err.Message;
                        TryDelete(tmp);
                        return r;
                    }
                }

                var hash = Sha256Of(tmp);
                if (!string.IsNullOrEmpty(expectedSha256) &&
                    !string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    r.Error = string.Format("SHA256 不匹配：期望 {0}，实际 {1}", expectedSha256, hash);
                    TryDelete(tmp);
                    return r;
                }

                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
                r.Ok = true; r.Path = dest; r.Sha256 = hash; r.Bytes = new FileInfo(dest).Length;
                return r;
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                return r;
            }
        }

        public static string Sha256Of(string path)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(path))
                {
                    var hash = sha.ComputeHash(fs);
                    var sb = new System.Text.StringBuilder(hash.Length * 2);
                    foreach (var b in hash) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        private static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }
}
