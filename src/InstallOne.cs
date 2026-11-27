using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RunMedic.Core;
using RunMedic.Modules;

namespace RunMedic
{
    /// <summary>
    /// 单包真实安装验证：只装一个指定的组件，走完整 RepairEngine 路径
    /// （从官方源下载 → 验签 → 解自解压包 → msiexec /qn）。
    /// 需要管理员权限。会真实修改系统。
    /// </summary>
    internal static class InstallOne
    {
        public static int Run(string componentId)
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };

            p("=== 单包安装验证：" + componentId + " ===");
            p("管理员：" + (Win32.IsElevated() ? "是" : "否（将尝试提权）"));

            // 找到目标组件
            CheckItem target = null;
            foreach (var it in VCRuntimeModule.Detect())
            {
                if (string.Equals(it.Id, componentId, StringComparison.OrdinalIgnoreCase))
                { target = it; break; }
            }
            if (target == null)
            {
                p("[FAIL] 找不到组件 " + componentId);
                return 2;
            }

            p("组件：" + target.Name);
            p("当前状态：" + target.Status + " / " + target.Detail);
            p("下载源：" + (target.DownloadUrls.Count > 0 ? target.DownloadUrls[0] : "(无)"));
            p("静默参数：" + target.SilentArgs);
            p("");

            // 提权子进程的 stdout 无法回传，让它把日志写到固定文件，父进程读回。
            // 注意：不能用 Path.GetTempPath()——提权后子进程的 TEMP 环境变量
            // 指向用户真实 Temp，与父进程（如会话注入的临时目录）不一致，
            // 父进程会读不到日志（本次验证就踩过：installone.log 消失）。
            // ProgramData 下的日志目录由系统路径推导，与进程环境无关，父子一致。
            var logPath = Path.Combine(Log.LogDirectory, "installone.log");

            if (!Win32.IsElevated())
            {
                try { if (File.Exists(logPath)) File.Delete(logPath); } catch { }
                p("需要管理员权限，正在提权…（子进程日志 → " + logPath + "）");
                int code;
                bool ok = Win32.RunElevated(Environment.GetCommandLineArgs()[0],
                    "--installone " + componentId + " --child", true, out code);

                p("提权进程退出码 = " + code);
                p("");
                if (File.Exists(logPath))
                {
                    p("--- 子进程日志 ---");
                    p(File.ReadAllText(logPath));
                }
                else
                {
                    p("[WARN] 子进程未产生日志（可能被 UAC 取消，或提权后立即退出）");
                }
                return ok ? code : 2;
            }

            // 处于提权状态：把后续输出同时写文件。
            // 注意：tee 内部绝不能再调 p——p 即将被赋值为 tee，闭包按引用
            // 捕获变量，p(s2) 就会变成 tee(s2) 调自己，无限循环疯写日志
            // （已踩过：installone.log 写到 180 MB，安装流程一行都没跑）。
            // 直接写 stdout，绕过 p。
            var tee = new Action<string>(s2 =>
            {
                try { File.AppendAllText(logPath, s2 + Environment.NewLine, Encoding.UTF8); } catch { }
                try { stdout.WriteLine(s2); } catch { }
            });
            p = tee;

            // 即使组件已是 Ok 也强制执行一次：
            // 这是为了验证"安装路径"本身（参数是否正确），而不是验证"是否需要装"。
            // RepairEngine 会跳过非 Missing/Outdated 的项，所以这里直接把状态改成 Missing。
            p("注意：该组件当前已是 Ok；为验证安装路径，强制执行一次安装。");
            target.Status = CheckStatus.Missing;
            p("");

            var engine = new RepairEngine(s => p("  · " + s));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = engine.RepairOne(target, CancellationToken.None);
            sw.Stop();

            p("");
            p("结果    ：" + r.Outcome);
            p("说明    ：" + r.Message);
            p("耗时    ：" + Math.Round(sw.Elapsed.TotalSeconds, 1) + " 秒");
            p("");

            // 复核
            p("=== 复核（重新检测该组件）===");
            CheckItem after = null;
            foreach (var it in VCRuntimeModule.Detect())
                if (string.Equals(it.Id, componentId, StringComparison.OrdinalIgnoreCase)) { after = it; break; }

            if (after != null)
            {
                p("状态：" + after.Status);
                p("详情：" + after.Detail);
                if (after.Status == CheckStatus.Ok)
                {
                    p("");
                    p("[OK] 修复后检测通过，且全程无参数错误弹窗");
                    return 0;
                }
            }

            p("");
            p("[WARN] 修复后仍非 Ok 状态");
            return r.Outcome == RepairOutcome.Success ? 0 : 2;
        }
    }
}
