using System;
using System.Collections.Generic;
using System.IO;
using RunMedic.Core;

namespace RunMedic.Modules
{
    /// <summary>
    /// 游戏组件模块：检测 DirectX 9/10/11 运行时、XInput、XAudio、PhysX、XNA、OpenAL
    /// 等游戏依赖的 DLL 是否存在于 System32 / SysWOW64。
    /// </summary>
    public static class GameComponentModule
    {
        public const string Id = "game";
        public const string DisplayName = "游戏组件修复";
        public const string Subtitle = "检测 DirectX、OpenAL 等游戏组件状态";

        /// <summary>把 DLL 归到"组件组"，同组内任一存在即认为该组可用。</summary>
        private static readonly Dictionary<string, string[]> Groups = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "DirectX 9 (d3dx9)", new[] { "d3dx9_43.dll", "d3dx9_42.dll", "d3dx9_41.dll", "d3dx9_40.dll",
                                          "d3dx9_39.dll", "d3dx9_38.dll", "d3dx9_37.dll", "d3dx9_36.dll",
                                          "d3dx9_35.dll", "d3dx9_34.dll", "d3dx9_33.dll", "d3dx9_32.dll",
                                          "d3dx9_31.dll", "d3dx9_30.dll", "d3dx9_29.dll", "d3dx9_28.dll",
                                          "d3dx9_27.dll", "d3dx9_26.dll", "d3dx9_25.dll", "d3dx9_24.dll" } },
            { "DirectX 10 (d3dx10)", new[] { "d3dx10_43.dll" } },
            { "DirectX 11 (d3dx11)", new[] { "d3dx11_43.dll" } },
            { "D3D 编译器", new[] { "d3dcompiler_47.dll", "d3dcompiler_46.dll", "d3dcompiler_43.dll" } },
            { "XInput 手柄支持", new[] { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" } },
            { "XAudio2 音频", new[] { "xaudio2_9.dll", "xaudio2_8.dll", "xaudio2_7.dll" } },
            { "XACT 音频引擎", new[] { "xactengine3_7.dll", "x3daudio1_7.dll", "xapofx1_5.dll" } },
            { "DirectSound / DirectInput", new[] { "dsound.dll", "dinput8.dll", "dinput.dll" } },
            { "DirectPlay 联机", new[] { "dplayx.dll", "dpnet.dll", "dpvoice.dll" } },
            { "OpenAL 音频", new[] { "openal32.dll", "wrap_oal.dll" } },
            { "PhysX 物理引擎", new[] { "physxloader.dll", "PhysXCore.dll" } },
            { "XNA Framework", new[] { "xnafx40_redist.dll" } },
            { "DirectDraw 旧版", new[] { "ddraw.dll", "d3drm.dll" } },
            { "MSXML 解析器", new[] { "msxml6.dll", "msxml4.dll", "msxml3.dll" } },
        };

        public static List<CheckItem> Detect()
        {
            var items = new List<CheckItem>();
            var dirs = new[] { Core.Win32.System32Dir, Core.Win32.SysWow64Dir };

            foreach (var kv in Groups)
            {
                var groupName = kv.Key;
                var dlls = kv.Value;
                var foundDir = -1;
                string foundDll = null;

                for (int d = 0; d < dirs.Length && foundDir < 0; d++)
                {
                    foreach (var dll in dlls)
                    {
                        var p = Path.Combine(dirs[d], dll);
                        if (Core.Win32.FileExists(p))
                        {
                            foundDir = d;
                            foundDll = dll;
                            break;
                        }
                    }
                }

                var item = new CheckItem
                {
                    Id = "game_" + Sanitize(groupName),
                    ModuleId = Id,
                    Name = groupName
                };

                if (foundDir >= 0)
                {
                    item.Status = CheckStatus.Ok;
                    item.Detail = "存在 " + foundDll + "（" + (foundDir == 0 ? "System32" : "SysWOW64") + "）";
                }
                else
                {
                    item.Status = CheckStatus.Missing;
                    var preview = dlls.Length > 3
                        ? string.Join(", ", dlls, 0, 3) + " 等 " + dlls.Length + " 个"
                        : string.Join(", ", dlls);
                    item.Detail = "全部缺失（" + preview + "）";

                    // 按组分配修复来源
                    if (groupName.IndexOf("OpenAL", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        item.DownloadUrls.Add("https://www.openal.org/downloads/oalinst.zip");
                        item.SilentArgs = "/S";
                    }
                    else
                    {
                        item.DownloadUrls.Add("https://download.microsoft.com/download/8/4/a/84a35bf1-dafe-4ae8-82af-ad2ae20b6b14/directx_Jun2010_redist.exe");
                    }
                }
                items.Add(item);
            }
            return items;
        }

        private static string Sanitize(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in s)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            return sb.ToString().Trim('_');
        }
    }
}
