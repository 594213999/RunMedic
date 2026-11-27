using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RunMedic.Core;
using RunMedic.Modules;

namespace RunMedic
{
    /// <summary>临时诊断入口：输出每个模块的逐项结果，用于人工核对检测逻辑。</summary>
    internal static class Diag
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };

            p("=== 卸载表中的全部 VC++ 条目 ===");
            var entries = Win32.ReadUninstallEntries();
            foreach (var e in entries)
            {
                if (e[0].IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) >= 0)
                    p("   NAME=[" + e[0] + "]  VER=[" + e[1] + "]");
            }

            p("");
            p("=== VCRuntimeModule.Detect 逐项 ===");
            foreach (var it in VCRuntimeModule.Detect())
                p(string.Format("   [{0,-6}] {1,-30} {2}", it.Status, it.Name, it.Detail));

            p("");
            p("=== DotNetModule.Detect 逐项 ===");
            foreach (var it in DotNetModule.Detect())
                p(string.Format("   [{0,-6}] {1,-30} {2}", it.Status, it.Name, it.Detail));

            p("");
            p("=== GameComponentModule.Detect 逐项 ===");
            foreach (var it in GameComponentModule.Detect())
                p(string.Format("   [{0,-6}] {1,-26} {2}", it.Status, it.Name, it.Detail));

            p("");
            p("=== SystemDllModule 缺失项 ===");
            foreach (var it in SystemDllModule.Detect())
                if (it.Status != CheckStatus.Ok)
                    p(string.Format("   [{0,-6}] {1,-40} {2}", it.Status, it.Name, it.Detail));

            p("");
            p("=== SystemFileModule 逐项 ===");
            foreach (var it in SystemFileModule.Detect())
                p(string.Format("   [{0,-6}] {1,-26} {2}", it.Status, it.Name, it.Detail));

            p("");
            p("=== DriverModule 逐项 ===");
            string err;
            var drv = DriverModule.Detect(out err);
            if (err != null) p("   ERROR: " + err);
            foreach (var it in drv)
                p(string.Format("   [{0,-6}] {1,-46} {2}", it.Status, it.Name, it.Detail));

            return 0;
        }
    }
}
