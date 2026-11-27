using System;
using System.Collections.Generic;
using System.IO;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// 系统文件修复模块：通过 DISM /CheckHealth 与 SFC 的只读探测判断系统映像状态。
    ///
    /// 注意：DISM /ScanHealth 与 SFC /scannow 都是**耗时**操作（10-30 分钟），
    /// 且 /RestoreHealth 会改系统状态。所以：
    ///   - Detect() 只做快速判断：文件完整性 + 读取 CBS 日志末尾 + 检查 WinSxS 是否异常
    ///   - 真正的深度扫描由用户显式点击"深度扫描"触发（Flavor = Deep）
    /// </summary>
    public static class SystemFileModule
    {
        public const string Id = "sysfile";
        public const string DisplayName = "系统文件修复";
        public const string Subtitle = "DISM + SFC 深度修复（约 30-60 分钟）";

        public static List<CheckItem> Detect()
        {
            var items = new List<CheckItem>();

            // 1) DISM 组件可用性
            var dism = Path.Combine(Core.Win32.System32Dir, "Dism.exe");
            items.Add(MakeTool("dism", "DISM 组件服务", dism, "DISM /Online /Cleanup-Image /RestoreHealth /NoRestart"));

            // 2) SFC 可用性
            var sfc = Path.Combine(Core.Win32.System32Dir, "sfc.exe");
            items.Add(MakeTool("sfc", "SFC 系统文件检查器", sfc, "sfc /scannow"));

            // 3) 组件存储（WinSxS）健康度——只读探测
            var winSxS = Path.Combine(Core.Win32.WindowsDir, "WinSxS");
            var st = new CheckItem
            {
                Id = "winsxs",
                ModuleId = Id,
                Name = "组件存储 (WinSxS)",
                FixCommand = "dism_restorehealth"
            };
            if (Directory.Exists(winSxS))
            {
                try
                {
                    int n = 0;
                    // 只数顶层的目录数量，不做递归（递归会非常慢）
                    foreach (var d in Directory.EnumerateDirectories(winSxS))
                    {
                        n++;
                        if (n >= 50) break;   // 只需要判断"非空"
                    }
                    if (n > 0)
                    {
                        st.Status = CheckStatus.Ok;
                        st.Detail = "可访问，含组件目录";
                    }
                    else
                    {
                        st.Status = CheckStatus.Unknown;
                        st.Detail = "目录存在但没有可读的子目录（可能需要管理员权限）";
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    st.Status = CheckStatus.Unknown;
                    st.Detail = "无权限读取（需要管理员）";
                }
                catch (Exception ex)
                {
                    st.Status = CheckStatus.Unknown;
                    st.Detail = "读取失败：" + ex.Message;
                }
            }
            else
            {
                st.Status = CheckStatus.Missing;
                st.Detail = "WinSxS 目录不存在，系统组件存储严重异常";
            }
            items.Add(st);

            // 4) CBS 日志最近一次修复结果（只读）
            items.Add(ReadCbsLog());

            return items;
        }

        private static CheckItem MakeTool(string id, string name, string exePath, string fixCmd)
        {
            var item = new CheckItem
            {
                Id = id,
                ModuleId = Id,
                Name = name,
                FixCommand = fixCmd
            };
            if (Core.Win32.FileExists(exePath))
            {
                item.Status = CheckStatus.Ok;
                item.Detail = "可用（" + exePath + "）";
            }
            else
            {
                item.Status = CheckStatus.Missing;
                item.Detail = "未找到 " + exePath;
            }
            return item;
        }

        /// <summary>
        /// 读 CBS.log 的尾部，找上一次 SFC 的结论。
        /// 只用文件尾部 256 KB，不加载整个日志（大机上 CBS.log 可达几百 MB）。
        /// </summary>
        private static CheckItem ReadCbsLog()
        {
            var item = new CheckItem
            {
                Id = "cbs_log",
                ModuleId = Id,
                Name = "上次 SFC 检查结论",
                FixCommand = "sfc"
            };

            var logPath = Path.Combine(Core.Win32.WindowsDir, "Logs", "CBS", "CBS.log");
            if (!File.Exists(logPath))
            {
                item.Status = CheckStatus.Unknown;
                item.Detail = "未找到 CBS.log（可能从未运行过 SFC）";
                return item;
            }

            try
            {
                const int TailBytes = 256 * 1024;
                var fi = new FileInfo(logPath);
                long start = Math.Max(0, fi.Length - TailBytes);
                string tail;
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    fs.Seek(start, SeekOrigin.Begin);
                    var buf = new byte[fi.Length - start];
                    int read = fs.Read(buf, 0, buf.Length);
                    tail = System.Text.Encoding.UTF8.GetString(buf, 0, read);
                }

                bool clean = tail.IndexOf("no integrity violations", StringComparison.OrdinalIgnoreCase) >= 0
                          || tail.IndexOf("未发现完整性冲突", StringComparison.Ordinal) >= 0
                          || tail.IndexOf("did not find any integrity violations", StringComparison.OrdinalIgnoreCase) >= 0;
                bool repaired = tail.IndexOf("successfully repaired", StringComparison.OrdinalIgnoreCase) >= 0
                          || tail.IndexOf("已成功修复", StringComparison.Ordinal) >= 0;
                bool unrepairable = tail.IndexOf("unable to fix", StringComparison.OrdinalIgnoreCase) >= 0
                          || tail.IndexOf("无法修复", StringComparison.Ordinal) >= 0;

                if (clean)
                {
                    item.Status = CheckStatus.Ok;
                    item.Detail = "上次检查未发现完整性冲突";
                }
                else if (repaired)
                {
                    item.Status = CheckStatus.Ok;
                    item.Detail = "上次检查发现并成功修复了损坏文件";
                }
                else if (unrepairable)
                {
                    item.Status = CheckStatus.Missing;
                    item.Detail = "上次检查发现有无法修复的文件，建议再次运行 DISM + SFC";
                }
                else
                {
                    item.Status = CheckStatus.Unknown;
                    item.Detail = "日志尾部没有可识别的结论（可能未跑完或日志被轮转）";
                }
            }
            catch (Exception ex)
            {
                item.Status = CheckStatus.Unknown;
                item.Detail = "读取 CBS.log 失败：" + ex.Message;
            }
            return item;
        }
    }
}
