using System;
using System.IO;
using System.Text;
using RunMedic.Core;

namespace RunMedic
{
    /// <summary>
    /// 临时验证入口：真实下载一个官方安装包，走完整 Downloader + Signer 链路。
    /// 只验证"能否下载并验签"，不执行安装（不碰系统状态）。
    /// </summary>
    internal static class VerifyTest
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };
            int fail = 0;

            p("=== 1) URL 安全校验 ===");
            string[] badUrls =
            {
                "http://example.com/x.exe",
                "file:///C:/Windows/System32/calc.exe",
                "https://127.0.0.1/x.exe",
                "https://192.168.1.1/x.exe",
                "https://localhost/x.exe",
                "ftp://example.com/x.exe",
            };
            foreach (var u in badUrls)
            {
                string reason;
                bool ok = Downloader.IsAllowedUrl(u, out reason);
                if (ok) { fail++; p("  [FAIL] 应拒绝却通过了: " + u); }
                else p("  [OK]   拒绝 " + u + "  (" + reason + ")");
            }
            string okReason;
            p("  [OK]   放行 https://aka.ms/vs/17/release/vc_redist.x64.exe -> " +
              Downloader.IsAllowedUrl("https://aka.ms/vs/17/release/vc_redist.x64.exe", out okReason));

            p("");
            p("=== 2) 真实下载 + Authenticode 验签 ===");
            const string url = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
            p("  下载: " + url);
            long lastPct = -1;
            var dl = Downloader.Fetch(url, null, (got, total, phase) =>
            {
                if (total <= 0) return;
                long pct = got * 100 / total;
                if (pct >= lastPct + 25)
                {
                    lastPct = pct;
                    p(string.Format("    {0}% ({1:0.0}/{2:0.0} MB)", pct, got / 1048576.0, total / 1048576.0));
                }
            });

            if (!dl.Ok)
            {
                fail++;
                p("  [FAIL] 下载失败: " + dl.Error);
                return Report(fail, p);
            }
            p(string.Format("  [OK]   下载完成 {0:0.0} MB", dl.Bytes / 1048576.0));
            p("         sha256 = " + dl.Sha256);

            if (!Signer.LooksLikePe(dl.Path))
            {
                fail++;
                p("  [FAIL] 不是 PE 文件");
                return Report(fail, p);
            }

            string detail;
            bool verified = Signer.Verify(dl.Path, out detail);
            p((verified ? "  [OK]   " : "  [FAIL] ") + "验签: " + detail);
            if (!verified) fail++;

            p("");
            p("=== 3) 验签负例：未签名的自建 exe ===");
            var tmp = Path.Combine(Path.GetTempPath(), "RunMedic", "unsigned-probe.exe");
            try
            {
                var self = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Directory.CreateDirectory(Path.GetDirectoryName(tmp));
                File.Copy(self, tmp, true);
                string d2;
                bool v2 = Signer.Verify(tmp, out d2);
                if (v2) { fail++; p("  [FAIL] 自建 exe 竟然验签通过: " + d2); }
                else p("  [OK]   正确拒绝未签名文件: " + d2);
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                p("  [SKIP] 无法准备负例: " + ex.Message);
            }

            p("");
            p("=== 4) SHA256 不匹配必须失败（用小文件，避免重复下载）===");
            const string smallUrl = "https://aka.ms/vs/17/release/channel";
            var wrong = Downloader.Fetch(smallUrl, new string('a', 64));
            if (wrong.Ok) { fail++; p("  [FAIL] 哈希不匹配却判定成功"); }
            else p("  [OK]   正确拒绝: " + wrong.Error);

            p("");
            p("=== 5) 缓存复用 ===");
            var again = Downloader.Fetch(url, null);
            if (again.Ok) p("  [OK]   二次取用成功: " + Path.GetFileName(again.Path));
            else { fail++; p("  [FAIL] 二次取用失败: " + again.Error); }

            return Report(fail, p);
        }

        private static int Report(int fail, Action<string> p)
        {
            p("");
            p(new string('-', 60));
            if (fail == 0)
            {
                p("验证通过：下载与验签链路可用。");
                return 0;
            }
            p("验证失败：" + fail + " 项。");
            return 2;
        }
    }
}
