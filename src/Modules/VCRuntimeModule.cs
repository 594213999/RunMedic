using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// 运行库模块：检测 VC++ Redistributable 全系列（2005-2022）。
    ///
    /// 判定策略（经本机实测修正）：
    ///   1) 架构（x64/x86）从 DisplayName 判定
    ///   2) 年份**不**从 DisplayName 判定，而是从 DisplayVersion 主版本号判定：
    ///        8.x -&gt; 2005, 9.x -&gt; 2008, 10.x -&gt; 2010,
    ///        11.x -&gt; 2012, 12.x -&gt; 2013, 14.x -&gt; 2015-2022（v14 家族，二进制兼容）
    ///      原因：微软的 DisplayName 并不统一。同一套 v14 运行库会同时出现
    ///      "Visual C++ 2022 X64 Minimum Runtime" 与 "Visual C++ v14 Redistributable (x64)"
    ///      两种写法，靠名称匹配 "2015" 会全部漏判。
    ///      这与此前逆向分析观察到的原程序行为一致（以 "14." 前缀判定 v14 系列）。
    /// </summary>
    public static class VCRuntimeModule
    {
        public const string Id = "vcredist";
        public const string DisplayName = "运行库修复";
        public const string Subtitle = "检测系统是否缺少 VC++ 运行库";

        private static readonly Dictionary<int, string> MajorToYear = new Dictionary<int, string>
        {
            { 8,  "2005" }, { 9, "2008" }, { 10, "2010" },
            { 11, "2012" }, { 12, "2013" }, { 14, "2015-2022" },
        };

        public static List<CheckItem> Detect()
        {
            return Detect(Win32.ReadUninstallEntries());
        }

        public static List<CheckItem> Detect(List<string[]> entries)
        {
            var found = new List<InstalledVc>();
            foreach (var e in entries)
            {
                if (e.Length < 2) continue;
                var rec = Classify(e[0], e[1]);
                if (rec != null) found.Add(rec);
            }

            var items = new List<CheckItem>();
            foreach (var def in Catalog.VCRedist)
            {
                var item = new CheckItem
                {
                    Id = def.Id,
                    ModuleId = Id,
                    Name = def.Name,
                    SilentArgs = def.SilentArgs
                };
                foreach (var u in def.Urls) item.DownloadUrls.Add(u);

                var year = YearOf(def.Id);
                var want64 = !def.IsX86;

                string best = null;
                foreach (var r in found)
                {
                    if (r.Year != year) continue;
                    if (r.Is64 != want64) continue;
                    if (best == null || CompareVersion(r.Version, best) > 0) best = r.Version;
                }

                if (best == null)
                {
                    item.Status = CheckStatus.Missing;
                    item.Detail = "卸载表中未找到";
                }
                else
                {
                    item.Status = CheckStatus.Ok;
                    item.Detail = "已安装 " + best;
                }
                items.Add(item);
            }
            return items;
        }

        private sealed class InstalledVc
        {
            public string Year;
            public bool Is64;
            public string Version;
            public string RawName;
        }

        private static InstalledVc Classify(string displayName, string version)
        {
            if (string.IsNullOrEmpty(displayName)) return null;
            var n = displayName.ToLowerInvariant();
            if (n.IndexOf("visual c++", StringComparison.Ordinal) < 0) return null;
            if (n.IndexOf("build tools", StringComparison.Ordinal) >= 0) return null;

            int major = Win32.MajorOf(version);
            string year;
            if (!MajorToYear.TryGetValue(major, out year))
            {
                year = YearFromName(n);
                if (year == null) return null;
            }

            bool is64;
            if (HasWord(n, "x64") || HasWord(n, "amd64") || HasWord(n, "64-bit"))
                is64 = true;
            else if (HasWord(n, "x86") || HasWord(n, "32-bit"))
                is64 = false;
            else
                return null;   // 名称里没有架构信息，无法归类

            return new InstalledVc { Year = year, Is64 = is64, Version = version ?? "", RawName = displayName };
        }


        /// <summary>判断词 tok 是否作为独立词出现在 n 中（避免 \b 在不同编码下出问题）。</summary>
        private static bool HasWord(string n, string tok)
        {
            int i = 0;
            while (true)
            {
                i = n.IndexOf(tok, i, StringComparison.Ordinal);
                if (i < 0) return false;
                bool leftOk = i == 0 || !char.IsLetterOrDigit(n[i - 1]);
                int end = i + tok.Length;
                bool rightOk = end >= n.Length || !char.IsLetterOrDigit(n[end]);
                if (leftOk && rightOk) return true;
                i = end;
            }
        }

        private static string YearFromName(string lowerName)
        {
            if (lowerName.IndexOf("2005", StringComparison.Ordinal) >= 0) return "2005";
            if (lowerName.IndexOf("2008", StringComparison.Ordinal) >= 0) return "2008";
            if (lowerName.IndexOf("2010", StringComparison.Ordinal) >= 0) return "2010";
            if (lowerName.IndexOf("2012", StringComparison.Ordinal) >= 0) return "2012";
            if (lowerName.IndexOf("2013", StringComparison.Ordinal) >= 0) return "2013";
            foreach (var tok in new[] { "2015", "2017", "2019", "2022", "v14" })
                if (lowerName.IndexOf(tok, StringComparison.Ordinal) >= 0) return "2015-2022";
            return null;
        }

        private static string YearOf(string componentId)
        {
            if (componentId.StartsWith("vc2015_2022", StringComparison.Ordinal)) return "2015-2022";
            if (componentId.StartsWith("vc2005", StringComparison.Ordinal)) return "2005";
            if (componentId.StartsWith("vc2008", StringComparison.Ordinal)) return "2008";
            if (componentId.StartsWith("vc2010", StringComparison.Ordinal)) return "2010";
            if (componentId.StartsWith("vc2012", StringComparison.Ordinal)) return "2012";
            if (componentId.StartsWith("vc2013", StringComparison.Ordinal)) return "2013";
            return "";
        }

        internal static int CompareVersion(string a, string b)
        {
            var pa = (a ?? "").Split('.');
            var pb = (b ?? "").Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va < vb ? -1 : 1;
            }
            return 0;
        }

        public static Dictionary<string, string> InstalledSummary(List<string[]> entries)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (e.Length < 2) continue;
                var r = Classify(e[0], e[1]);
                if (r == null) continue;
                string cur;
                if (!map.TryGetValue(r.Year, out cur) || CompareVersion(r.Version, cur) > 0)
                    map[r.Year] = r.Version;
            }
            return map;
        }
    }
}
