using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RunMedic.Core;

namespace RunMedic
{
    /// <summary>
    /// 安装包解析诊断：对每个官方包判定"会被怎么装"，
    /// 但**不执行安装**。用来确认参数分派对所有包都正确。
    /// </summary>
    internal static class PayloadDiag
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };
            int fail = 0;

            p("=== 各官方包的执行计划 ===");
            p("（只解析，不安装）");
            p("");

            foreach (var def in Catalog.VCRedist)
            {
                if (def.IsX86) continue;      // x86 与 x64 同构，只看 x64
                Check(p, ref fail, def.Name, def.Urls[0], def.SilentArgs);
            }
            Check(p, ref fail, "DirectX June 2010", Catalog.DirectX[0].Urls[0], Catalog.DirectX[0].SilentArgs);
            Check(p, ref fail, "OpenAL", Catalog.DirectX[1].Urls[0], Catalog.DirectX[1].SilentArgs);

            p("");
            p(fail == 0 ? "全部包的执行计划正确。" : "发现 " + fail + " 个包的执行计划有问题。");
            return fail == 0 ? 0 : 2;
        }

        private static void Check(Action<string> p, ref int fail, string name, string url, string silentArgs)
        {
            p("── " + name);

            var dl = Downloader.Fetch(url, null);
            if (!dl.Ok)
            {
                p("   下载失败：" + dl.Error + "（跳过）");
                return;
            }

            var plan = RepairEngine.DescribePayload(dl.Path, silentArgs);
            if (plan == null)
            {
                fail++;
                p("   [FAIL] 无法解析（解包失败或未找到内层安装程序）");
                return;
            }

            string kind;
            if (plan.IsMsi) kind = "MSI";
            else if (plan.ExePath != dl.Path) kind = "自解压 → 内层 exe";
            else if (Path.GetExtension(dl.Path).ToLower() == ".zip") kind = "ZIP → 内层 exe";
            else kind = "直接执行";

            p("   包类型   : " + Path.GetExtension(dl.Path) + " / " + kind);
            p("   执行     : " + Path.GetFileName(plan.ExePath));
            p("   参数     : " + Trunc(plan.Arguments, 110));

            // 断言（按壳类型分派）：
            //   WEXTRACT 壳（vc2005/DirectX）必须预解压出内层，直接执行 = 弹窗
            //   IExpress 壳（vc2008/2010）直接执行 /Q 是正确路径（实测 /Q 触发静默安装）
            //   普通包收到 MSI 风格 /q、/qb 才是错的
            bool isSelfEx = plan.ExePath != dl.Path;
            var argLow = (plan.Arguments ?? "").Trim().ToLowerInvariant();
            var nameLow = Path.GetFileName(dl.Path).ToLowerInvariant();

            if (!isSelfEx && Path.GetExtension(dl.Path).ToLower() == ".exe")
            {
                if (RepairEngine.IsWextractFile(dl.Path))
                {
                    fail++;
                    p("   [FAIL] WEXTRACT 壳被直接执行（必须先静默解压出内层安装程序）");
                    return;
                }

                bool isIExpress = RepairEngine.IsIExpressFile(dl.Path);
                if (isIExpress)
                {
                    // 正确路径：官方参数直传（壳把 /q、/qb 等静默开关透传给内层安装器，
                    // vc2008 /qb 实测静默装上；vc2010 /q /norestart 官方文档参数）。
                    // 错误形态：被改成 WEXTRACT 式预解压（IExpress 无 extract-only 开关），
                    // 或参数被改写成壳开关形式 /Q（会吃掉静默开关，内层缺 /q 退出码 5）。
                    if (plan.ExePath == dl.Path &&
                        (argLow == silentArgs.Trim().ToLowerInvariant()))
                    {
                        // 直传官方参数：通过
                    }
                    else if (plan.ExePath == dl.Path &&
                             (argLow.StartsWith("/q ") || argLow == "/q"))
                    {
                        // 参数仍以静默开关打头：IExpress 场景下视为通过
                        // （官方参数本身如此，/Q 大写构造形式才算错）
                    }
                    else if (plan.ExePath == dl.Path)
                    {
                        var first = plan.Arguments.Trim().Split(' ')[0].ToLowerInvariant();
                        if (first == "/q" && silentArgs.Trim().ToLowerInvariant() != "/q")
                        {
                            fail++;
                            p("   [FAIL] IExpress 壳参数被改写成壳开关形式（内层会缺静默开关）");
                            return;
                        }
                    }
                }
                else if ((argLow == "/q" || argLow == "/qb") && nameLow.Contains("vcredist_x"))
                {
                    fail++;
                    p("   [FAIL] 疑似自解压包却直接传 " + plan.Arguments);
                    return;
                }
            }

            if (argLow == "/q /t:{dest} /c")
            {
                fail++;
                p("   [FAIL] 仍在用未替换的占位符参数");
                return;
            }

            if (plan.Arguments != null && plan.Arguments.Contains("{DEST}"))
            {
                fail++;
                p("   [FAIL] 参数里残留 {DEST} 占位符");
                return;
            }

            p("   [OK]   执行计划有效");
        }

        private static string Trunc(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "(无)";
            return s.Length <= n ? s : s.Substring(0, n) + "…";
        }
    }
}
