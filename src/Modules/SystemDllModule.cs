using System;
using System.Collections.Generic;
using System.IO;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// 系统 DLL 模块：检测 Windows 核心 DLL 是否缺失或版本异常。
    ///
    /// 设计要点：系统 DLL 缺失**不应该**用"下载同名文件覆盖"的方式修，
    /// 那正是很多流氓修复工具做的事情，会把系统搞得更糟。
    /// 这里的正确修复手段只有一个：DISM + SFC。所以本模块的缺失项
    /// 一律指向系统文件修复，而不是下载。
    /// </summary>
    public static class SystemDllModule
    {
        public const string Id = "sysdll";
        public const string DisplayName = "系统 DLL 修复";
        public const string Subtitle = "检测常见 DLL 文件是否缺失";

        public static List<CheckItem> Detect()
        {
            var items = new List<CheckItem>();
            var sys32 = Core.Win32.System32Dir;

            foreach (var dll in Core.Catalog.CoreSystemDlls)
            {
                var p = Path.Combine(sys32, dll);
                var item = new CheckItem
                {
                    Id = "sysdll_" + dll.Replace(".dll", ""),
                    ModuleId = Id,
                    Name = dll
                };

                if (Core.Win32.FileExists(p))
                {
                    item.Status = CheckStatus.Ok;
                    try
                    {
                        var fi = new FileInfo(p);
                        item.Detail = "存在（" + (fi.Length / 1024) + " KB）";
                    }
                    catch { item.Detail = "存在"; }
                }
                else
                {
                    // 先看 SysWOW64（某些 DLL 只在 32 位视图存在）
                    var wow = Path.Combine(Core.Win32.SysWow64Dir, dll);
                    if (Core.Win32.FileExists(wow))
                    {
                        item.Status = CheckStatus.Ok;
                        item.Detail = "存在（仅 SysWOW64）";
                    }
                    else
                    {
                        item.Status = CheckStatus.Missing;
                        item.Detail = "System32 与 SysWOW64 均缺失";
                        // 系统 DLL 不给下载地址，给 SFC 修复指令
                        item.FixCommand = "sfc_dism";
                    }
                }
                items.Add(item);
            }
            return items;
        }
    }
}
