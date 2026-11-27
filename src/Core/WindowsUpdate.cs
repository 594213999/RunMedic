using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Management;

namespace RunMedic.Core
{
    /// <summary>
    /// Windows Update Agent (WUA) 封装：查询官方驱动更新、下载、安装。
    /// 只用 Microsoft.Update.Session 的官方 COM 接口，不依赖任何第三方驱动库。
    /// </summary>
    public static class WindowsUpdate
    {
        private const string UpdateServiceId = "7971f918-a847-4430-9279-4a52d1efe18d"; // Microsoft Update

        public sealed class DriverUpdate
        {
            public string Title { get; set; }
            public string DriverClass { get; set; }
            public string Manufacturer { get; set; }
            public string HardwareId { get; set; }
            public DateTime Date { get; set; }
            public long SizeBytes { get; set; }
            public bool RebootRequired { get; set; }
            public object ComUpdate { get; set; }   // 保留 IUpdate，用于下载安装
        }

        /// <summary>
        /// 搜索所有"未安装"的驱动类更新。非管理员可调用（只读）。
        /// 返回 null 表示失败，err 给出原因。
        /// </summary>
        public static List<DriverUpdate> SearchDriverUpdates(out string err)
        {
            err = null;
            var list = new List<DriverUpdate>();
            object sessionObj = null, searcherObj = null, resultObj = null;
            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType == null)
                {
                    err = "WUA 不可用：无法创建 Microsoft.Update.Session";
                    return null;
                }
                sessionObj = Activator.CreateInstance(sessionType);
                dynamic session = sessionObj;
                searcherObj = session.CreateUpdateSearcher();
                dynamic searcher = searcherObj;
                // 2 = ssWindowsUpdate，本机实测可用；ssOthers+MicrosoftUpdate 在部分环境报 0x80248014
                try { searcher.ServerSelection = 2; } catch { }

                resultObj = searcher.Search("IsInstalled=0 and Type='Driver'");
                dynamic result = resultObj;
                int count = (int)result.Updates.Count;
                for (int i = 0; i < count; i++)
                {
                    dynamic u = result.Updates.Item(i);
                    var d = new DriverUpdate();
                    d.Title = SafeStr(() => (string)u.Title);
                    d.DriverClass = SafeStr(() => (string)u.DriverClass);
                    d.Manufacturer = SafeStr(() => (string)u.DriverManufacturer);
                    d.HardwareId = SafeStr(() => (string)u.DriverHardwareID);
                    d.Date = SafeDate(() => (DateTime)u.LastDeploymentChangeTime);
                    d.SizeBytes = SafeLong(() => (long)u.MaxDownloadSize);
                    d.RebootRequired = SafeBool(() => (bool)u.RebootRequired);
                    d.ComUpdate = u;
                    list.Add(d);
                }
                return list;
            }
            catch (Exception ex)
            {
                err = DescribeWuaError(ex);
                return null;
            }
            finally
            {
                Release(resultObj); Release(searcherObj); Release(sessionObj);
            }
        }

        /// <summary>
        /// 枚举本机所有 PnP 设备的 HardwareID（小写），用于与驱动更新的 DriverHardwareID 精确匹配。
        /// </summary>
        public static HashSet<string> GetLocalHardwareIds(out string err)
        {
            err = null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, HardwareID FROM Win32_PnPEntity"))
                using (var col = searcher.Get())
                {
                    foreach (ManagementObject mo in col)
                    {
                        try
                        {
                            var devId = mo["DeviceID"] as string;
                            if (!string.IsNullOrEmpty(devId)) set.Add(devId.Trim());
                            var hw = mo["HardwareID"] as string[];
                            if (hw != null)
                                foreach (var h in hw)
                                    if (!string.IsNullOrEmpty(h)) set.Add(h.Trim());
                        }
                        catch { }
                        finally { mo.Dispose(); }
                    }
                }
                return set;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 判断一条驱动更新的 HardwareID 是否与本机某个设备匹配。
        /// 更新侧的 ID 形如 "acpi\ven_len&amp;dev_0130"，本机侧也有同样的形式（去掉了结尾的 &amp;REV_xx）。
        /// </summary>
        public static bool MatchesLocal(string driverHwId, HashSet<string> localIds)
        {
            if (string.IsNullOrEmpty(driverHwId) || localIds == null) return false;
            var target = driverHwId.Trim().ToLowerInvariant();
            if (target.Length == 0) return false;

            foreach (var id in localIds)
            {
                var local = id.ToLowerInvariant();
                if (local == target) return true;
                // 本机 ID 常带 &REV_01 / &SUBSYS_xxx 后缀，前缀匹配即可
                if (local.StartsWith(target, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>下载并安装指定更新。需要管理员权限。</summary>
        public static bool DownloadAndInstall(DriverUpdate d, out string err, Action<string> progress = null)
        {
            err = null;
            object downloaderObj = null, collObj = null, installObj = null, installCollObj = null;
            try
            {
                var sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType == null) { err = "WUA 不可用"; return false; }
                dynamic session = Activator.CreateInstance(sessionType);
                downloaderObj = session.CreateUpdateDownloader();
                dynamic downloader = downloaderObj;

                var updatesType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
                collObj = Activator.CreateInstance(updatesType);
                dynamic coll = collObj;
                coll.Add(d.ComUpdate);

                downloader.Updates = coll;
                if (progress != null) progress("正在下载驱动包…");
                dynamic dlResult = downloader.Download();
                int dlCode = (int)dlResult.ResultCode;
                // 2 = orcSucceeded
                if (dlCode != 2)
                {
                    err = "下载失败，ResultCode=" + dlCode;
                    return false;
                }

                if (progress != null) progress("正在安装驱动…");
                installObj = session.CreateUpdateInstaller();
                dynamic installer = installObj;
                installer.Updates = coll;
                dynamic instResult = installer.Install();
                int rc = (int)instResult.ResultCode;
                if (rc != 2)
                {
                    err = "安装未成功，ResultCode=" + rc;
                    return false;
                }
                bool reboot = false;
                try { reboot = (bool)instResult.RebootRequired; } catch { }
                if (reboot && progress != null) progress("安装完成，需要重启才能生效");
                return true;
            }
            catch (Exception ex)
            {
                err = DescribeWuaError(ex);
                return false;
            }
            finally
            {
                Release(installCollObj); Release(installObj); Release(collObj); Release(downloaderObj);
            }
        }

        /// <summary>把 WUA 的 HRESULT 翻译成可读提示。</summary>
        public static string DescribeWuaError(Exception ex)
        {
            int hr = ex.HResult;
            switch (hr)
            {
                case unchecked((int)0x80248014):
                    return "Windows Update 服务未就绪（0x80248014），请确认 wuauserv 正在运行";
                case unchecked((int)0x80244011):
                    return "该更新源不可用（0x80244011），已回退到 Windows Update";
                case unchecked((int)0x8024402C):
                    return "无法连接 Windows Update（0x8024402C），请检查网络或代理";
                case unchecked((int)0x80240044):
                    return "需要管理员权限才能查询该更新源（0x80240044）";
                default:
                    return string.Format("{0} (0x{1:X8})", ex.Message, hr);
            }
        }

        private static void Release(object o)
        {
            try
            {
                if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
            }
            catch { }
        }

        private static string SafeStr(Func<string> f) { try { return f() ?? ""; } catch { return ""; } }
        private static bool SafeBool(Func<bool> f) { try { return f(); } catch { return false; } }
        private static long SafeLong(Func<long> f) { try { return f(); } catch { return 0; } }
        private static DateTime SafeDate(Func<DateTime> f) { try { return f(); } catch { return DateTime.MinValue; } }
    }
}
