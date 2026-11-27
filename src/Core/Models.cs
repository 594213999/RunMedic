using System;
using System.Collections.Generic;

namespace RunMedic.Core
{
    public enum CheckStatus
    {
        /// <summary>已安装 / 存在</summary>
        Ok = 0,
        /// <summary>确认缺失，可修复</summary>
        Missing = 1,
        /// <summary>无法判定：既不算正常也不算缺失，不进入修复队列</summary>
        Unknown = 2,
        /// <summary>存在但版本过旧，建议升级</summary>
        Outdated = 3
    }

    /// <summary>一个可检测、可修复的最小单元（一个 VC++ 版本、一个 DLL、一个驱动…）。</summary>
    public sealed class CheckItem
    {
        public string Id { get; set; }
        public string ModuleId { get; set; }
        public string Name { get; set; }
        /// <summary>判定依据的可读描述，例如 "注册表 14.44.35211" 或 "C:\Windows\System32\d3dx9_43.dll 缺失"</summary>
        public string Detail { get; set; }
        public CheckStatus Status { get; set; }
        /// <summary>修复时下载的官方 URL（可为空：表示由外部命令修复，如 DISM/SFC）</summary>
        public List<string> DownloadUrls { get; set; }
        /// <summary>非下载型修复要执行的命令（DISM/SFC/WUA），可为空</summary>
        public string FixCommand { get; set; }
        /// <summary>静默安装参数</summary>
        public string SilentArgs { get; set; }

        /// <summary>
        /// 用户在逐项面板中的勾选状态。由 UI 维护，检测层不设置。
        /// 必须挂在 CheckItem 上而不是 DataGridView 行上：
        /// 切换模块会重建表格行，勾选状态要能跨重建保留。
        /// </summary>
        public bool Selected { get; set; }

        public CheckItem()
        {
            DownloadUrls = new List<string>();
        }

        /// <summary>是否存在自动修复路径（下载源或修复命令）。</summary>
        public bool HasFixPath
        {
            get
            {
                return (DownloadUrls != null && DownloadUrls.Count > 0)
                    || !string.IsNullOrEmpty(FixCommand);
            }
        }

        /// <summary>
        /// 是否允许用户勾选。只有"缺失"与"可更新"且具备修复路径的项才可勾选；
        /// "正常" 无需修复，"无法判定" 一律不允许进入修复队列（安全边界）。
        /// </summary>
        public bool Selectable
        {
            get
            {
                return (Status == CheckStatus.Missing || Status == CheckStatus.Outdated)
                    && HasFixPath;
            }
        }

        public bool CanAutoFix
        {
            get
            {
                return Status == CheckStatus.Missing
                    && ((DownloadUrls != null && DownloadUrls.Count > 0)
                        || !string.IsNullOrEmpty(FixCommand));
            }
        }

        public override string ToString()
        {
            return string.Format("[{0}] {1} - {2}", Status, Name, Detail);
        }
    }

    /// <summary>一个功能模块（五模块 + 驱动）的检测结果。</summary>
    public sealed class ModuleResult
    {
        public string ModuleId { get; set; }
        public string Name { get; set; }
        public List<CheckItem> Items { get; set; }
        public string Error { get; set; }
        public TimeSpan Elapsed { get; set; }

        public ModuleResult()
        {
            Items = new List<CheckItem>();
        }

        public int CountOf(CheckStatus s)
        {
            int n = 0;
            foreach (var i in Items) if (i.Status == s) n++;
            return n;
        }

        public int OkCount { get { return CountOf(CheckStatus.Ok); } }
        public int MissingCount { get { return CountOf(CheckStatus.Missing); } }
        public int UnknownCount { get { return CountOf(CheckStatus.Unknown); } }
        public int OutdatedCount { get { return CountOf(CheckStatus.Outdated); } }

        public string Summary
        {
            get
            {
                if (!string.IsNullOrEmpty(Error)) return "检测失败：" + Error;
                if (Items.Count == 0) return "无可检测项";
                var parts = new List<string>();
                if (MissingCount > 0) parts.Add(MissingCount + " 项缺失");
                if (OutdatedCount > 0) parts.Add(OutdatedCount + " 项过旧");
                if (UnknownCount > 0) parts.Add(UnknownCount + " 项无法判定");
                parts.Add(OkCount + " 项正常");
                return string.Join("，", parts.ToArray());
            }
        }
    }
}
