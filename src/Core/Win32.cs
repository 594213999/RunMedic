using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace RunMedic.Core
{
    /// <summary>Windows 平台检测原语：注册表、文件系统、进程、提权。全部只读，除非显式调用 RunXxx。</summary>
    public static class Win32
    {
        public const int KEY_READ_64 = 0x00020019;      // KEY_READ | KEY_WOW64_64KEY
        public const int KEY_READ_32 = 0x00020119;      // KEY_READ | KEY_WOW64_32KEY

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegOpenKeyExW")]
        private static extern int RegOpenKeyExW(IntPtr hKey, string subKey, int options, int samDesired, out IntPtr phkResult);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegQueryValueExW")]
        private static extern int RegQueryValueExW(IntPtr hKey, string lpValueName, IntPtr lpReserved, out int lpType, byte[] lpData, ref int lpcbData);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "RegEnumKeyExW")]
        private static extern int RegEnumKeyExW(IntPtr hKey, int dwIndex, StringBuilder lpName, ref int lpcchName,
            IntPtr lpReserved, IntPtr lpClass, IntPtr lpcchClass, IntPtr lpftLastWriteTime);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern int RegCloseKey(IntPtr hKey);

        private static readonly IntPtr HKEY_LOCAL_MACHINE = new IntPtr(unchecked((int)0x80000002));

        /// <summary>判断当前进程是否以管理员运行。</summary>
        public static bool IsElevated()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        /// <summary>枚举某个 HKLM 子键下的所有子键名（不递归）。失败返回空数组，不抛异常。</summary>
        public static string[] EnumSubKeys(string subKey, bool view32)
        {
            var result = new List<string>();
            IntPtr hk;
            int rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, subKey, 0, view32 ? KEY_READ_32 : KEY_READ_64, out hk);
            if (rc != 0) return result.ToArray();
            try
            {
                int index = 0;
                while (index < 4096)
                {
                    var sb = new StringBuilder(512);
                    int len = sb.Capacity;
                    int r = RegEnumKeyExW(hk, index, sb, ref len, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (r != 0) break;
                    result.Add(sb.ToString());
                    index++;
                }
            }
            finally { RegCloseKey(hk); }
            return result.ToArray();
        }

        /// <summary>读取 HKLM 下某个键的字符串值。读取失败返回 null。</summary>
        public static string ReadString(string subKey, string valueName, bool view32)
        {
            IntPtr hk;
            int rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, subKey, 0, view32 ? KEY_READ_32 : KEY_READ_64, out hk);
            if (rc != 0) return null;
            try
            {
                int type;
                int size = 0;
                rc = RegQueryValueExW(hk, valueName, IntPtr.Zero, out type, null, ref size);
                if (rc != 0 || size <= 0 || size > 1024 * 1024) return null;
                var buf = new byte[size];
                rc = RegQueryValueExW(hk, valueName, IntPtr.Zero, out type, buf, ref size);
                if (rc != 0) return null;
                if (type == 1) // REG_SZ
                {
                    var s = Encoding.Unicode.GetString(buf, 0, size);
                    int z = s.IndexOf('\0');
                    return z >= 0 ? s.Substring(0, z) : s;
                }
                if (type == 4) // REG_DWORD
                {
                    if (size >= 4) return BitConverter.ToUInt32(buf, 0).ToString();
                    return null;
                }
                if (type == 7) // REG_MULTI_SZ
                {
                    var s = Encoding.Unicode.GetString(buf, 0, size);
                    return s.Replace("\0", ";").TrimEnd(';');
                }
                return null;
            }
            finally { RegCloseKey(hk); }
        }

        /// <summary>
        /// 读取卸载表（Uninstall 项）中的 DisplayName / DisplayVersion 对。
        /// 同时读 64 位与 32 位视图，去重。
        /// </summary>
        public static List<string[]> ReadUninstallEntries()
        {
            var list = new List<string[]>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] roots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (var root in roots)
            {
                foreach (bool view32 in new[] { false, true })
                {
                    string[] subs;
                    try { subs = EnumSubKeys(root, view32); }
                    catch { continue; }
                    foreach (var s in subs)
                    {
                        try
                        {
                            var path = root + "\\" + s;
                            var name = ReadString(path, "DisplayName", view32);
                            if (string.IsNullOrEmpty(name)) continue;
                            var ver = ReadString(path, "DisplayVersion", view32) ?? "";
                            var key = name + "\u0001" + ver;
                            if (!seen.Add(key)) continue;
                            list.Add(new[] { name, ver });
                        }
                        catch { /* 单项失败不影响整体 */ }
                    }
                }
            }
            return list;
        }

        /// <summary>返回 Windows 目录（System32 的父目录）。</summary>
        public static string WindowsDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); }
        }

        public static string System32Dir { get { return System.IO.Path.Combine(WindowsDir, "System32"); } }
        public static string SysWow64Dir { get { return System.IO.Path.Combine(WindowsDir, "SysWOW64"); } }

        /// <summary>文件是否存在（吞掉所有异常，含路径过长）。</summary>
        public static bool FileExists(string path)
        {
            try { return System.IO.File.Exists(path); }
            catch { return false; }
        }

        /// <summary>
        /// 运行外部程序并收集输出。返回 exitCode；output 为合并的 stdout+stderr。
        /// timeout 超时会 Kill 进程并返回 -1。
        /// </summary>
        public static int Run(string fileName, string arguments, int timeoutMs,
            out string output, bool hiddenWindow = true)
        {
            output = "";
            var sb = new StringBuilder();
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = hiddenWindow,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) output = sb.ToString();
                        return -1;
                    }
                    // 给异步读取一点时间收尾
                    p.WaitForExit(3000);
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = "启动失败：" + ex.Message;
                return -2;
            }
        }

        /// <summary>
        /// 在指定工作目录下运行外部程序。
        /// 内层安装程序（如 DirectX 的 DXSETUP.exe、VC++ 2010 的 Setup.exe）
        /// 需要在自己所在目录运行才能找到同目录的 .cab / .dll 依赖。
        /// </summary>
        public static int RunInDirectory(string fileName, string arguments, string workingDir,
            int timeoutMs, out string output)
        {
            output = "";
            var sb = new StringBuilder();
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (!string.IsNullOrEmpty(workingDir) && System.IO.Directory.Exists(workingDir))
                psi.WorkingDirectory = workingDir;

            try
            {
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) output = sb.ToString();
                        return -1;
                    }
                    p.WaitForExit(3000);
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = "启动失败：" + ex.Message;
                return -2;
            }
        }

        /// <summary>
        /// 以管理员身份启动（UAC）。返回 false 表示用户取消或启动失败。
        /// </summary>
        public static bool RunElevated(string fileName, string arguments, bool wait, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(fileName, arguments) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(psi))
                {
                    if (!wait) { exitCode = 0; return true; }
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                    return true;
                }
            }
            catch (Win32Exception)
            {
                // 1223 = 用户取消 UAC
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>解析 "14.44.35211" 形式的版本号，取主版本。失败返回 -1。</summary>
        public static int MajorOf(string version)
        {
            if (string.IsNullOrEmpty(version)) return -1;
            int dot = version.IndexOf('.');
            var head = dot > 0 ? version.Substring(0, dot) : version;
            int v;
            return int.TryParse(head.Trim(), out v) ? v : -1;
        }

        /// <summary>"14.44.35211" -> "14.44.35211" 规范化，失败返回原串。</summary>
        public static string NormalizeVersion(string version)
        {
            return string.IsNullOrEmpty(version) ? "" : version.Trim();
        }
    }
}
