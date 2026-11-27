using System;
using System.Collections.Generic;

namespace RunMedic.Core
{
    /// <summary>一个运行库组件的静态定义。</summary>
    public sealed class ComponentDef
    {
        public string Id;
        /// <summary>显示名，例如 "Visual C++ 2015-2022 (x64)"</summary>
        public string Name;
        /// <summary>用于在卸载表里匹配的 DisplayName 片段（全部小写，AND 关系）</summary>
        public string[] MatchTokens;
        /// <summary>官方下载地址（按顺序尝试）</summary>
        public string[] Urls;
        /// <summary>静默安装参数</summary>
        public string SilentArgs;
        /// <summary>是否为 32 位组件</summary>
        public bool IsX86;
    }

    /// <summary>
    /// 组件目录。所有下载地址均为 Microsoft / OpenAL 官方域名，
    /// 与逆向分析得到的证据一致（见 docs/SPEC.md §5）。
    /// </summary>
    public static class Catalog
    {
        private const string MS = "https://download.microsoft.com/download/";

        /// <summary>VC++ 运行库全系列（2005 - 2022）。</summary>
        public static readonly ComponentDef[] VCRedist =
        {
            new ComponentDef {
                Id = "vc2005_x64",
                Name = "Visual C++ 2005 (x64)",
                MatchTokens = new[] { "visual c++ 2005", "x64" },
                Urls = new[] { MS + "8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/vcredist_x64.EXE" },
                // 这是 WEXTRACT 自解压包，内部是 vcredist.msi。
                // 引擎会先静默解压，再用 msiexec /qn 安装（不能直接传 /q）。
                SilentArgs = "/q"
            },
            new ComponentDef {
                Id = "vc2005_x86",
                Name = "Visual C++ 2005 (x86)",
                MatchTokens = new[] { "visual c++ 2005", "x86" },
                Urls = new[] { MS + "8/B/4/8B42259F-5D70-43F4-AC2E-4B208FD8D66A/vcredist_x86.EXE" },
                SilentArgs = "/q",   // 同上：自解压包，引擎内部转 msiexec /qn
                IsX86 = true
            },
            new ComponentDef {
                Id = "vc2008_x64",
                Name = "Visual C++ 2008 (x64)",
                MatchTokens = new[] { "visual c++ 2008", "x64" },
                Urls = new[] { MS + "5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/vcredist_x64.exe" },
                SilentArgs = "/qb"
            },
            new ComponentDef {
                Id = "vc2008_x86",
                Name = "Visual C++ 2008 (x86)",
                MatchTokens = new[] { "visual c++ 2008", "x86" },
                Urls = new[] { MS + "5/D/8/5D8C65CB-C849-4025-8E95-C3966CAFD8AE/vcredist_x86.exe" },
                SilentArgs = "/qb",
                IsX86 = true
            },
            new ComponentDef {
                Id = "vc2010_x64",
                Name = "Visual C++ 2010 (x64)",
                MatchTokens = new[] { "visual c++ 2010", "x64" },
                Urls = new[] { MS + "1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/vcredist_x64.exe" },
                SilentArgs = "/q /norestart"
            },
            new ComponentDef {
                Id = "vc2010_x86",
                Name = "Visual C++ 2010 (x86)",
                MatchTokens = new[] { "visual c++ 2010", "x86" },
                Urls = new[] { MS + "1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/vcredist_x86.exe" },
                SilentArgs = "/q /norestart",
                IsX86 = true
            },
            new ComponentDef {
                Id = "vc2012_x64",
                Name = "Visual C++ 2012 (x64)",
                MatchTokens = new[] { "visual c++ 2012", "x64" },
                Urls = new[] { MS + "1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe" },
                SilentArgs = "/quiet /norestart"
            },
            new ComponentDef {
                Id = "vc2012_x86",
                Name = "Visual C++ 2012 (x86)",
                MatchTokens = new[] { "visual c++ 2012", "x86" },
                Urls = new[] { MS + "1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x86.exe" },
                SilentArgs = "/quiet /norestart",
                IsX86 = true
            },
            new ComponentDef {
                Id = "vc2013_x64",
                Name = "Visual C++ 2013 (x64)",
                MatchTokens = new[] { "visual c++ 2013", "x64" },
                Urls = new[] { "https://aka.ms/highdpimfc2013x64enu" },
                SilentArgs = "/quiet /norestart"
            },
            new ComponentDef {
                Id = "vc2013_x86",
                Name = "Visual C++ 2013 (x86)",
                MatchTokens = new[] { "visual c++ 2013", "x86" },
                Urls = new[] { "https://aka.ms/highdpimfc2013x86enu" },
                SilentArgs = "/quiet /norestart",
                IsX86 = true
            },
            new ComponentDef {
                Id = "vc2015_2022_x64",
                Name = "Visual C++ 2015-2022 (x64)",
                MatchTokens = new[] { "visual c++ 2015", "x64" },
                Urls = new[] { "https://aka.ms/vs/17/release/vc_redist.x64.exe" },
                SilentArgs = "/install /quiet /norestart"
            },
            new ComponentDef {
                Id = "vc2015_2022_x86",
                Name = "Visual C++ 2015-2022 (x86)",
                MatchTokens = new[] { "visual c++ 2015", "x86" },
                Urls = new[] { "https://aka.ms/vs/17/release/vc_redist.x86.exe" },
                SilentArgs = "/install /quiet /norestart",
                IsX86 = true
            }
        };

        /// <summary>.NET 运行时组件。</summary>
        public static readonly ComponentDef[] DotNet =
        {
            new ComponentDef {
                Id = "netfx48",
                Name = ".NET Framework 4.8",
                // 通过注册表 Release 值判定，不走 MatchTokens
                MatchTokens = new string[0],
                Urls = new[] { "https://go.microsoft.com/fwlink/?linkid=2088631" },
                SilentArgs = "/q /norestart"
            },
            new ComponentDef {
                Id = "dotnet_desktop_6",
                Name = ".NET Desktop Runtime 6.0",
                MatchTokens = new string[0],
                Urls = new[] { "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/6.0.36/windowsdesktop-runtime-6.0.36-win-x64.exe" },
                SilentArgs = "/install /quiet /norestart"
            }
        };

        /// <summary>DirectX 与游戏组件（按文件存在性 + 注册表判定）。</summary>
        public static readonly ComponentDef[] DirectX =
        {
            new ComponentDef {
                Id = "directx_jun2010",
                Name = "DirectX 9.0c (June 2010)",
                MatchTokens = new string[0],
                Urls = new[] { MS + "8/4/a/84a35bf1-dafe-4ae8-82af-ad2ae20b6b14/directx_Jun2010_redist.exe" },
                // WEXTRACT 自解压包：引擎先解压（/Q /T:dir /C），
                // 再在解出目录里执行 DXSETUP.exe /silent。
                SilentArgs = "/silent"
            },
            new ComponentDef {
                Id = "openal",
                Name = "OpenAL 1.1",
                MatchTokens = new string[0],
                Urls = new[] { "https://www.openal.org/downloads/oalinst.zip" },
                SilentArgs = "/S"
            }
        };

        /// <summary>
        /// 游戏/系统组件 DLL 清单（文件名 + 所属组件 + 修复来源）。
        /// 来源：逆向分析中发现的受检 DLL 列表（docs/SPEC.md §4.2）。
        /// </summary>
        public static readonly string[] GameDlls =
        {
            "d3dx9_43.dll", "d3dx9_42.dll", "d3dx9_41.dll", "d3dx9_40.dll", "d3dx9_39.dll",
            "d3dx9_38.dll", "d3dx9_37.dll", "d3dx9_36.dll", "d3dx9_35.dll", "d3dx9_34.dll",
            "d3dx9_33.dll", "d3dx9_32.dll", "d3dx9_31.dll", "d3dx9_30.dll", "d3dx9_29.dll",
            "d3dx9_28.dll", "d3dx9_27.dll", "d3dx9_26.dll", "d3dx9_25.dll", "d3dx9_24.dll",
            "d3dx10_43.dll", "d3dx11_43.dll",
            "d3dcompiler_43.dll", "d3dcompiler_46.dll", "d3dcompiler_47.dll",
            "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll",
            "xactengine3_7.dll", "x3daudio1_7.dll", "xapofx1_5.dll",
            "xaudio2_7.dll", "xaudio2_8.dll", "xaudio2_9.dll",
            "dsound.dll", "dinput8.dll", "dinput.dll",
            "dplayx.dll", "dpnet.dll", "dpvoice.dll", "dplaysvr.exe",
            "d3drm.dll", "ddraw.dll",
            "msvcp80.dll", "msvcr80.dll",
            "msvcp90.dll", "msvcr90.dll",
            "msvcp100.dll", "msvcr100.dll",
            "msvcp110.dll", "msvcr110.dll",
            "msvcp120.dll", "msvcr120.dll",
            "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll",
            "concrt140.dll", "vccorlib140.dll", "vcomp140.dll",
            "mfc140.dll", "mfc140u.dll",
            "physxloader.dll", "PhysXCore.dll",
            "openal32.dll", "wrap_oal.dll",
            "xnafx40_redist.dll",
            "libeay32.dll", "ssleay32.dll",
            "msxml3.dll", "msxml4.dll", "msxml6.dll"
        };

        /// <summary>系统核心 DLL（缺失意味着系统受损，应走 DISM/SFC 而非覆盖）。</summary>
        public static readonly string[] CoreSystemDlls =
        {
            "kernel32.dll", "ntdll.dll", "user32.dll", "gdi32.dll", "advapi32.dll",
            "shell32.dll", "ole32.dll", "oleaut32.dll", "comctl32.dll", "comdlg32.dll",
            "ws2_32.dll", "crypt32.dll", "bcrypt.dll", "sechost.dll", "rpcrt4.dll",
            // 注意：不要检测 api-ms-win-*.dll —— 它们是 API Set 虚拟 DLL，
            // 由 ntdll 在加载时解析，Windows 10/11 上本来就没有同名实体文件。
            // 把它们列为"缺失"是纯误报（很多劣质修复工具正是靠这个虚报问题）。
            // UCRT 的真实存在性看 ucrtbase.dll。
            "ucrtbase.dll",
            "msvcrt.dll", "shcore.dll", "dwmapi.dll", "uxtheme.dll",
            "winhttp.dll", "wininet.dll", "urlmon.dll", "netapi32.dll",
            "setupapi.dll", "cfgmgr32.dll", "powrprof.dll", "psapi.dll"
        };

        /// <summary>把 DLL 名映射回负责提供它的组件 Id（用于修复建议）。</summary>
        public static string ResolveOwnerComponent(string dllName)
        {
            var d = dllName.ToLowerInvariant();
            if (d.StartsWith("d3dx9") || d.StartsWith("d3dx10") || d.StartsWith("d3dx11")
                || d.StartsWith("d3dcompiler") || d == "d3drm.dll" || d == "ddraw.dll"
                || d.StartsWith("xinput") || d.StartsWith("xactengine")
                || d.StartsWith("x3daudio") || d.StartsWith("xapofx")
                || d.StartsWith("xaudio") || d == "dsound.dll" || d == "dinput8.dll"
                || d == "dinput.dll" || d.StartsWith("dplay") || d.StartsWith("dpnet")
                || d.StartsWith("dpvoice"))
                return "directx";

            if (d == "openal32.dll" || d == "wrap_oal.dll") return "openal";

            if (d.StartsWith("msvcp") || d.StartsWith("msvcr") || d.StartsWith("vcruntime")
                || d.StartsWith("concrt") || d.StartsWith("vccorlib") || d.StartsWith("vcomp")
                || d.StartsWith("mfc140"))
                return "vcredist";

            if (d.StartsWith("physx")) return "directx";
            if (d.StartsWith("xna")) return "directx";
            if (d == "libeay32.dll" || d == "ssleay32.dll") return "";
            if (d.StartsWith("msxml")) return "";
            return "";
        }
    }
}
