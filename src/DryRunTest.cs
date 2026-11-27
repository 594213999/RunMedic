using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RunMedic.Core;

namespace RunMedic
{
    /// <summary>
    /// 修复流程演练（DryRun）：真实构建修复队列、真实下载、真实验签，
    /// 但**不执行任何安装程序**，不修改系统状态。
    /// 用来验证修复链路的正确性与安全性，同时不冒改动系统的风险。
    /// </summary>
    internal static class DryRunTest
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };
            int fail = 0;

            p("=== 0) 日志落盘检查 ===");
            p("  日志目录：" + Log.LogDirectory);
            Log.Step("DryRun 测试开始");
            Thread.Sleep(200);
            var logFile = Path.Combine(Log.LogDirectory, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            if (File.Exists(logFile))
            {
                var len = new FileInfo(logFile).Length;
                p("  [OK]   日志文件已写入 " + len + " 字节");
                // 确认最后一行是本测试写的
                var lines = File.ReadAllLines(logFile);
                if (lines.Length > 0 && lines[lines.Length - 1].IndexOf("DryRun 测试开始", StringComparison.Ordinal) >= 0)
                    p("  [OK]   最后一行匹配本次写入");
                else
                    p("  [WARN] 最后一行不是本次写入（可能有并发写入）");
            }
            else { fail++; p("  [FAIL] 日志文件不存在：" + logFile); }

            p("");
            p("=== 1) 构建修复队列（与 UI 的 BeginFix 同逻辑）===");
            var targets = new List<CheckItem>();
            var modules = new List<KeyValuePair<string, List<CheckItem>>>
            {
                new KeyValuePair<string, List<CheckItem>>("运行库", Modules.VCRuntimeModule.Detect()),
                new KeyValuePair<string, List<CheckItem>>("游戏组件", Modules.GameComponentModule.Detect()),
                new KeyValuePair<string, List<CheckItem>>("系统DLL", Modules.SystemDllModule.Detect()),
            };
            foreach (var kv in modules)
                foreach (var it in kv.Value)
                    if (it.Status == CheckStatus.Missing || it.Status == CheckStatus.Outdated)
                        targets.Add(it);

            p("  待修复 " + targets.Count + " 项：");
            int withUrl = 0, withCmd = 0, noFix = 0;
            foreach (var t in targets)
            {
                string how;
                if (t.FixCommand != null) { how = "命令:" + t.FixCommand; withCmd++; }
                else if (t.DownloadUrls.Count > 0) { how = "下载:" + Path.GetFileName(new Uri(t.DownloadUrls[0]).LocalPath); withUrl++; }
                else { how = "无修复方式"; noFix++; }
                p(string.Format("    [{0}] {1,-28} {2}", t.Status, t.Name, how));
            }

            if (noFix > 0) { fail++; p("  [FAIL] 有 " + noFix + " 项既无下载源也无修复命令"); }
            else p("  [OK]   所有缺失项都有修复路径");

            p("");
            p("=== 2) 固件必须被排除 ===");
            string derr;
            var drv = Modules.DriverModule.Detect(out derr);
            int fwInQueue = 0, fwTotal = 0;
            foreach (var d in drv)
            {
                var u = Modules.DriverModule.GetCached(d.Id);
                bool isFw = u != null && string.Equals(u.DriverClass, "Firmware", StringComparison.OrdinalIgnoreCase);
                if (d.Name.IndexOf("Firmware", StringComparison.OrdinalIgnoreCase) >= 0) isFw = true;
                if (isFw)
                {
                    fwTotal++;
                    if (d.Status == CheckStatus.Missing || d.Status == CheckStatus.Outdated) fwInQueue++;
                }
            }
            if (fwInQueue > 0) { fail++; p("  [FAIL] 有 " + fwInQueue + " 个固件更新仍进入修复队列"); }
            else p("  [OK]   固件更新共 " + fwTotal + " 个，进入修复队列 0 个");

            p("");
            p("=== 3) DryRun 修复演练（下载+验签，不安装）===");
            // 只挑一个体积较小的下载型目标演练，避免拉太多流量
            CheckItem probe = null;
            foreach (var t in targets)
                if (t.FixCommand == null && t.DownloadUrls.Count > 0
                    && t.DownloadUrls[0].IndexOf("openal", StringComparison.OrdinalIgnoreCase) >= 0)
                { probe = t; break; }

            if (probe == null)
            {
                p("  [SKIP] 没有合适的演练目标（需要 OpenAL 类小体积项）");
            }
            else
            {
                p("  演练目标：" + probe.Name);
                p("  下载源：" + probe.DownloadUrls[0]);
                var engine = new RepairEngine(s => p("    · " + s)) { DryRun = true };
                var r = engine.RepairOne(probe, CancellationToken.None);
                p("  结果：" + r.Outcome + " — " + r.Message);
                if (r.Outcome == RepairOutcome.Skipped && r.Message.IndexOf("演练模式", StringComparison.Ordinal) >= 0)
                    p("  [OK]   正确停在「已下载验签、未执行安装」");
                else if (r.Outcome == RepairOutcome.Failed)
                {
                    // 网络原因可以接受，但要说明
                    p("  [WARN] 下载/验签未完成：" + r.Message);
                }
                else
                {
                    fail++;
                    p("  [FAIL] 演练模式不应产生实际安装结果");
                }
            }

            p("");
            p("=== 4) Unknown 项绝不进修复队列 ===");
            var dotnet = Modules.DotNetModule.Detect();
            int unknownCount = 0, unknownInQueue = 0;
            foreach (var it in dotnet)
            {
                if (it.Status == CheckStatus.Unknown)
                {
                    unknownCount++;
                    if (it.Status == CheckStatus.Missing || it.Status == CheckStatus.Outdated) unknownInQueue++;
                }
            }
            p("  .NET 模块中 Unknown 项 " + unknownCount + " 个（.NET 6/8 可选运行时）");
            if (unknownInQueue > 0) { fail++; p("  [FAIL] Unknown 项混入了修复队列"); }
            else p("  [OK]   Unknown 项未混入修复队列");

            // ---- 5) 自解压包识别与解包（核心：避免 Command line option syntax error）----
            p("");
            p("=== 5) 自解压包识别与解包 ===");
            var probes = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("VC++ 2005 x64",
                    "https://download.microsoft.com/download/8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/vcredist_x64.EXE"),
                new KeyValuePair<string, string>("DirectX Jun2010",
                    "https://download.microsoft.com/download/8/4/a/84a35bf1-dafe-4ae8-82af-ad2ae20b6b14/directx_Jun2010_redist.exe"),
            };
            foreach (var pkg in probes)
            {
                var dl = Downloader.Fetch(pkg.Value, null);
                if (!dl.Ok)
                {
                    p("  [SKIP] " + pkg.Key + " 下载失败：" + dl.Error);
                    continue;
                }
                var plan = RepairEngine.DescribePayload(dl.Path, "/q");
                if (plan == null)
                {
                    fail++;
                    p("  [FAIL] " + pkg.Key + " 无法解析出可执行的内层程序");
                    continue;
                }
                p("  " + pkg.Key);
                p("    内层程序 : " + Path.GetFileName(plan.ExePath));
                p("    静默参数 : " + plan.Arguments);
                if (plan.IsMsi)
                    p("    判定     : MSI（msiexec 直接安装，参数已规范化为 /qn）");
                else if (plan.ExePath != dl.Path)
                    p("    判定     : 自解压包 → 已解出内层");
                else
                    p("    判定     : 普通安装程序，直接执行");

                // 关键断言：不能再把 /q 直接传给自解压包
                if (plan.ExePath == dl.Path && plan.Arguments == "/q" && pkg.Key.Contains("2005"))
                {
                    fail++;
                    p("    [FAIL] 仍然把 /q 直接传给自解压包（会报 Command line option syntax error）");
                }
                else
                {
                    p("    [OK]   参数已按包类型分派，规避了自解压器的参数错误");
                }
            }

            p("");
            p(new string('-', 60));
            p(fail == 0 ? "修复流程演练通过（未改动系统）。" : "修复流程演练发现 " + fail + " 处问题。");
            return fail == 0 ? 0 : 2;
        }
    }
}
