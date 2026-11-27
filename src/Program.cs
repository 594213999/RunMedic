using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

using RunMedic.Core;

namespace RunMedic
{
    internal static class Program
    {
        public const string AppName = "RunMedic";
        public const string AppVersion = "1.0.0";

        [STAThread]
        private static int Main(string[] args)
        {
            bool selfTest = args.Length > 0 && IsFlag(args[0], "--selftest");
            bool consoleMode = selfTest || (args.Length > 0 && IsFlag(args[0], "--console"));

            if (selfTest)
            {
                return RunSelfTest();
            }

            if (args.Length > 0 && IsFlag(args[0], "--diag"))
            {
                return Diag.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--verifytest"))
            {
                return VerifyTest.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--uitest"))
            {
                return UiTest.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--dryrun"))
            {
                return DryRunTest.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--layout"))
            {
                return LayoutDiag.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--rowprobe"))
            {
                return RowHeightProbe.Run();
            }

            if (args.Length > 0 && IsFlag(args[0], "--payload"))
            {
                return PayloadDiag.Run();
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (IsFlag(args[i], "--installone") && i + 1 < args.Length)
                {
                    return InstallOne.Run(args[i + 1]);
                }
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (IsFlag(args[i], "--shot"))
                {
                    var outPath = (i + 1 < args.Length)
                        ? args[i + 1]
                        : Path.Combine(Path.GetTempPath(), "RunMedic-shot.png");
                    return ShotTest.Run(outPath);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new Ui.MainForm(consoleMode));
                return 0;
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(Path.GetTempPath(), "RunMedic-crash.log"),
                        DateTime.Now.ToString("s") + "  " + ex + Environment.NewLine);
                }
                catch { }
                MessageBox.Show(
                    "RunMedic 启动失败：" + Environment.NewLine + Environment.NewLine + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static bool IsFlag(string a, string flag)
        {
            return string.Equals(a, flag, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 无界面自检：验证各检测原语在当前机器上能正常工作。
        /// 用于构建后冒烟测试，不修改系统任何状态。
        /// </summary>
        private static int RunSelfTest()
        {
            int failures = 0;
            // winexe 不保证有控制台句柄，直接设置 OutputEncoding 会抛 IOException。
            // 用 StreamWriter 显式包一层 UTF-8 输出。
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
            {
                AutoFlush = true
            };
            Action<string> print = s => { try { stdout.WriteLine(s); } catch { } };

            print("RunMedic " + AppVersion + " 自检");
            print(new string('-', 60));

            void Check(string name, Func<string> f)
            {
                try
                {
                    var r = f();
                    print("  [OK]   " + name + " -> " + r);
                }
                catch (Exception ex)
                {
                    failures++;
                    print("  [FAIL] " + name + " -> " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            Check("管理员权限", () => Win32.IsElevated() ? "是" : "否（检测无需）");

            Check("卸载表条目数", () =>
            {
                var e = Win32.ReadUninstallEntries();
                return e.Count + " 条";
            });

            Check("VC++ 检出", () =>
            {
                var items = Modules.VCRuntimeModule.Detect();
                return string.Format("{0} 项，其中缺失 {1} 项", items.Count, CountMissing(items));
            });

            Check(".NET 检测", () =>
            {
                var items = Modules.DotNetModule.Detect();
                return string.Format("{0} 项，其中缺失 {1} 项", items.Count, CountMissing(items));
            });

            Check("DirectX/游戏组件", () =>
            {
                var items = Modules.GameComponentModule.Detect();
                return string.Format("{0} 项，其中缺失 {1} 项", items.Count, CountMissing(items));
            });

            Check("系统 DLL", () =>
            {
                var items = Modules.SystemDllModule.Detect();
                return string.Format("{0} 项，其中缺失 {1} 项", items.Count, CountMissing(items));
            });

            Check("DISM 可用性", () =>
            {
                var p = Path.Combine(Win32.System32Dir, "Dism.exe");
                return Win32.FileExists(p) ? "存在" : "缺失";
            });

            Check("SFC 可用性", () =>
            {
                var p = Path.Combine(Win32.System32Dir, "sfc.exe");
                return Win32.FileExists(p) ? "存在" : "缺失";
            });

            Check("WUA 驱动搜索", () =>
            {
                string err;
                var list = WindowsUpdate.SearchDriverUpdates(out err);
                if (list == null) return "失败：" + err;
                return list.Count + " 个可用驱动更新";
            });

            Check("本机硬件 ID 数", () =>
            {
                string err;
                var ids = WindowsUpdate.GetLocalHardwareIds(out err);
                if (ids == null) return "失败：" + err;
                return ids.Count + " 个";
            });

            Check("日志目录", () => Core.Log.LogDirectory);

            print(new string('-', 60));
            if (failures == 0)
            {
                print("自检通过：全部检测原语可用。");
                return 0;
            }
            print("自检失败：" + failures + " 项异常。");
            return 2;
        }

        private static int CountMissing(List<CheckItem> items)
        {
            int n = 0;
            foreach (var i in items) if (i.Status == CheckStatus.Missing) n++;
            return n;
        }
    }
}
