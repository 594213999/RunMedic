using System;
using System.Collections.Generic;
using System.IO;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// 驱动模块：通过 Windows Update Agent 查询官方驱动更新。
    ///
    /// 为什么不用自建驱动库：
    ///   - 自建库需要硬件 ID → 驱动的映射，维护成本极高且必然过期
    ///   - 第三方驱动站的文件无法验证签名，装错驱动可导致蓝屏
    ///   - Windows Update 本身就是微软官方驱动分发渠道，签名由微软校验
    ///
    /// 安全设计：
    ///   1. 只列出与**本机实际硬件 ID 精确匹配**的更新（避免推荐无关驱动）
    ///   2. 固件类（Firmware）默认不勾选，风险高
    ///   3. 安装前必须管理员，且建议先建还原点
    /// </summary>
    public static class DriverModule
    {
        public const string Id = "driver";
        public const string DisplayName = "驱动更新";
        public const string Subtitle = "通过 Windows Update 官方源检测驱动更新";

        /// <summary>缓存的 COM 更新对象，修复时复用，避免重复搜索。</summary>
        private static readonly Dictionary<string, Core.WindowsUpdate.DriverUpdate> Cache =
            new Dictionary<string, Core.WindowsUpdate.DriverUpdate>(StringComparer.OrdinalIgnoreCase);

        public static List<CheckItem> Detect(out string error)
        {
            error = null;
            var items = new List<CheckItem>();
            Cache.Clear();

            string err;
            var updates = Core.WindowsUpdate.SearchDriverUpdates(out err);
            if (updates == null)
            {
                error = err;
                return items;
            }

            var localIds = Core.WindowsUpdate.GetLocalHardwareIds(out err);
            if (localIds == null)
            {
                error = "读取本机硬件 ID 失败：" + err;
                return items;
            }

            var idx = 0;
            foreach (var u in updates)
            {
                var id = "drv_" + (idx++);
                var item = new CheckItem
                {
                    Id = id,
                    ModuleId = Id,
                    Name = u.Title
                };

                var hwMatch = Core.WindowsUpdate.MatchesLocal(u.HardwareId, localIds);
                var isFirmware = string.Equals(u.DriverClass, "Firmware", StringComparison.OrdinalIgnoreCase);

                if (!hwMatch)
                {
                    // 与本机硬件不匹配 → 不推荐，标 Unknown 且不进入修复队列
                    item.Status = CheckStatus.Unknown;
                    item.Detail = string.Format("与本机硬件不匹配（{0}）", u.HardwareId);
                }
                else if (isFirmware)
                {
                    // 固件更新（BIOS/UEFI/EC）与普通驱动是完全不同量级的风险：
                    // 刷写中途断电或强制重启可能导致设备无法启动。
                    // 因此固件**不进**一键修复队列，只作为信息展示，
                    // 并且不设置 FixCommand（CanAutoFix 为 false）。
                    item.Status = CheckStatus.Unknown;
                    var fwParts = new List<string>();
                    fwParts.Add("固件");
                    if (!string.IsNullOrEmpty(u.Manufacturer)) fwParts.Add(u.Manufacturer);
                    fwParts.Add(FormatSize(u.SizeBytes));
                    fwParts.Add("需接电源、不可中断，请到厂商官网手动更新");
                    item.Detail = string.Join(" · ", fwParts.ToArray());
                }
                else
                {
                    item.Status = CheckStatus.Outdated;
                    var parts = new List<string>();
                    parts.Add(u.DriverClass ?? "驱动");
                    if (!string.IsNullOrEmpty(u.Manufacturer)) parts.Add(u.Manufacturer);
                    parts.Add(FormatSize(u.SizeBytes));
                    if (u.Date > DateTime.MinValue) parts.Add(u.Date.ToString("yyyy-MM-dd"));
                    item.Detail = string.Join(" · ", parts.ToArray());
                    item.FixCommand = "wua_install";
                    Cache[id] = u;
                }
                items.Add(item);
            }

            if (items.Count == 0)
            {
                // 没有更新也是正常结果，给一条 Ok 说明
                items.Add(new CheckItem
                {
                    Id = "drv_none",
                    ModuleId = Id,
                    Name = "驱动状态",
                    Status = CheckStatus.Ok,
                    Detail = "Windows Update 未提供适用于本机的驱动更新"
                });
            }
            return items;
        }

        /// <summary>按 Id 取回缓存的 COM 更新对象，供修复引擎调用。</summary>
        public static Core.WindowsUpdate.DriverUpdate GetCached(string itemId)
        {
            Core.WindowsUpdate.DriverUpdate u;
            return Cache.TryGetValue(itemId, out u) ? u : null;
        }

        public static bool IsFirmware(string itemId)
        {
            var u = GetCached(itemId);
            return u != null && string.Equals(u.DriverClass, "Firmware", StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "大小未知";
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
        }
    }
}
