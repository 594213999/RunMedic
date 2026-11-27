using System;
using System.Collections.Generic;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// .NET 运行库模块。
    /// .NET Framework 4.x 用注册表 Release 值判定（比卸载表可靠）；
    /// .NET (Core) Desktop Runtime 用卸载表判定。
    /// </summary>
    public static class DotNetModule
    {
        public const string Id = "dotnet";
        public const string DisplayName = "NET 运行库修复";
        public const string Subtitle = "检测 .NET 运行环境";

        // .NET Framework 4.8 的 Release 门槛（微软官方文档值）
        private const int Release48 = 528040;
        private const int Release48_Win10_1903 = 528049;

        public static List<CheckItem> Detect()
        {
            var entries = Core.Win32.ReadUninstallEntries();
            var items = new List<CheckItem>();

            // --- .NET Framework 4.8 ---
            var fxItem = new CheckItem
            {
                Id = "netfx48",
                ModuleId = Id,
                Name = ".NET Framework 4.8",
                SilentArgs = "/q /norestart"
            };
            fxItem.DownloadUrls.Add("https://go.microsoft.com/fwlink/?linkid=2088631");

            var relRaw = Core.Win32.ReadString(
                @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release", false);
            var verRaw = Core.Win32.ReadString(
                @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Version", false);

            int release;
            if (relRaw != null && int.TryParse(relRaw, out release))
            {
                if (release >= Release48)
                {
                    fxItem.Status = CheckStatus.Ok;
                    fxItem.Detail = "已安装 " + (verRaw ?? "") + " (Release " + release + ")";
                }
                else if (release >= 533320)
                {
                    fxItem.Status = CheckStatus.Ok;
                    fxItem.Detail = "已安装 4.8.1 (Release " + release + ")";
                }
                else if (release >= 460798)
                {
                    fxItem.Status = CheckStatus.Outdated;
                    fxItem.Detail = "已安装 4.7.x (Release " + release + ")，建议升级到 4.8";
                }
                else
                {
                    fxItem.Status = CheckStatus.Missing;
                    fxItem.Detail = "版本过低 (Release " + release + ")";
                }
            }
            else
            {
                fxItem.Status = CheckStatus.Missing;
                fxItem.Detail = "未检测到 .NET Framework 4.x";
            }
            items.Add(fxItem);

            // --- .NET Desktop Runtime 6/8（卸载表判定） ---
            items.Add(DetectDesktopRuntime(entries, "6", "6.0"));
            items.Add(DetectDesktopRuntime(entries, "8", "8.0"));

            return items;
        }

        private static CheckItem DetectDesktopRuntime(List<string[]> entries, string major, string family)
        {
            var item = new CheckItem
            {
                Id = "dotnet_desktop_" + major,
                ModuleId = Id,
                Name = ".NET Desktop Runtime " + family,
                SilentArgs = "/install /quiet /norestart"
            };

            string found = null;
            foreach (var e in entries)
            {
                if (e.Length < 2) continue;
                var n = e[0];
                if (n.IndexOf("Windows Desktop Runtime", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Microsoft.WindowsDesktop.App", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (n.IndexOf(family, StringComparison.OrdinalIgnoreCase) >= 0
                        || e[1].StartsWith(major + ".", StringComparison.Ordinal))
                    {
                        found = e[1];
                        break;
                    }
                }
            }

            if (found != null)
            {
                item.Status = CheckStatus.Ok;
                item.Detail = "已安装 " + found;
            }
            else
            {
                // .NET 6/8 对普通用户不是必需项，标为 Unknown 而不是 Missing，
                // 避免"一键修复"去装一堆用户并不需要的东西。
                item.Status = CheckStatus.Unknown;
                item.Detail = "未安装（可选组件，仅需 .NET " + major + " 应用时才有必要）";
            }

            if (major == "6")
                item.DownloadUrls.Add("https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/6.0.36/windowsdesktop-runtime-6.0.36-win-x64.exe");
            else
                item.DownloadUrls.Add("https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.11/windowsdesktop-runtime-8.0.11-win-x64.exe");

            return item;
        }
    }
}
