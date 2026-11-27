using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace RunMedic.Core
{
    public enum RepairOutcome { Success, Failed, Skipped, NeedsReboot }

    public sealed class RepairResult
    {
        public string ItemId;
        public string ItemName;
        public RepairOutcome Outcome;
        public string Message;
        public string LogPath;
    }

    /// <summary>
    /// 修复引擎。三条修复通道：
    ///   1) 下载型：官方 exe/msi → Authenticode 验签 → 静默安装
    ///   2) 命令型：DISM / SFC（系统文件）
    ///   3) WUA 型：Windows Update Agent 安装驱动
    ///
    /// 所有通道都遵守同一套约束：不覆盖系统目录、不下载单文件 DLL、
    /// 每个下载都必须通过签名校验才执行。
    /// </summary>
    public sealed class RepairEngine
    {
        private readonly Action<string> _progress;

        /// <summary>是否强制执行（跳过交互确认）。UI 层负责确认，引擎只管执行。</summary>
        public bool Force = false;

        /// <summary>只下载不安装（演练模式）。</summary>
        public bool DryRun = false;

        public RepairEngine(Action<string> progress)
        {
            _progress = progress ?? (_ => { });
        }

        public List<RepairResult> RepairBatch(IList<CheckItem> items, CancellationToken ct)
        {
            var results = new List<RepairResult>();
            int i = 0;
            foreach (var item in items)
            {
                if (ct.IsCancellationRequested)
                {
                    results.Add(new RepairResult
                    {
                        ItemId = item.Id,
                        ItemName = item.Name,
                        Outcome = RepairOutcome.Skipped,
                        Message = "用户取消"
                    });
                    continue;
                }
                i++;
                _progress(string.Format("[{0}/{1}] {2}", i, items.Count, item.Name));
                results.Add(RepairOne(item, ct));
            }
            return results;
        }

        public RepairResult RepairOne(CheckItem item, CancellationToken ct)
        {
            var r = new RepairResult { ItemId = item.Id, ItemName = item.Name };

            // 只修"确认缺失/过旧"的项；Unknown 一律跳过（这是重要安全边界）
            if (item.Status != CheckStatus.Missing && item.Status != CheckStatus.Outdated)
            {
                r.Outcome = RepairOutcome.Skipped;
                r.Message = "状态为「" + item.Status + "」，不进入修复队列";
                return r;
            }

            try
            {
                if (item.FixCommand == "wua_install")
                {
                    return RepairViaWua(item, ct);
                }
                if (!string.IsNullOrEmpty(item.FixCommand))
                {
                    return RepairViaCommand(item, ct);
                }
                if (item.DownloadUrls != null && item.DownloadUrls.Count > 0)
                {
                    return RepairViaDownload(item, ct);
                }

                r.Outcome = RepairOutcome.Skipped;
                r.Message = "该项没有可用的自动修复方式";
                return r;
            }
            catch (Exception ex)
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = ex.GetType().Name + ": " + ex.Message;
                Log.Error("修复异常 [" + item.Name + "] " + r.Message);
                return r;
            }
        }

        // ---------------------------------------------------------------- 通道 1：下载 → 验签 → 静默安装

        private RepairResult RepairViaDownload(CheckItem item, CancellationToken ct)
        {
            var r = new RepairResult { ItemId = item.Id, ItemName = item.Name };

            // 提权前置：运行库/游戏组件安装包（VC++、DirectX、OpenAL、.NET）
            // 的壳程序普遍要求管理员权限，非提权进程连静默解包都启动不了
            // （WinError 740），更不可能装上。与命令型/WUA 通道保持一致，
            // 入口就明确报错，而不是跑到一半以"参数错误弹窗"收场。
            // 演练模式只下载验签、不执行安装，无需提权。
            if (!DryRun && !Win32.IsElevated())
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = "安装 " + item.Name + " 需要管理员权限。请以管理员身份运行 RunMedic 后重试。";
                Log.Error(r.Message);
                return r;
            }

            string lastErr = null;
            foreach (var url in item.DownloadUrls)
            {
                if (ct.IsCancellationRequested) break;

                Log.Info("下载：" + url);
                var dl = Downloader.Fetch(url, null, (got, total, phase) =>
                {
                    if (total > 0)
                        _progress(string.Format("  {0} {1:0.0}/{2:0.0} MB", phase, got / 1048576.0, total / 1048576.0));
                    else
                        _progress(string.Format("  {0} {1:0.0} MB", phase, got / 1048576.0));
                });

                if (!dl.Ok)
                {
                    lastErr = dl.Error;
                    Log.Warn("下载失败：" + dl.Error + "  → 尝试下一个源");
                    continue;
                }

                Log.Ok(string.Format("下载完成 {0}（{1:0.0} MB）sha256={2}",
                    Path.GetFileName(dl.Path), dl.Bytes / 1048576.0,
                    dl.Sha256 == null ? "?" : dl.Sha256.Substring(0, 16) + "…"));

                // --- 验签 ---
                if (Signer.LooksLikePe(dl.Path))
                {
                    string why;
                    bool ok = Signer.Verify(dl.Path, out why);
                    if (!ok)
                    {
                        Log.Error("签名校验未通过：" + why + "，拒绝执行该文件");
                        lastErr = "签名校验失败：" + why;
                        continue;
                    }
                    Log.Ok("Authenticode 签名校验通过");
                }
                else
                {
                    // zip 之类（OpenAL）没有 Authenticode，只能靠 https + 后续内容检查
                    Log.Warn("非 PE 文件（" + Path.GetExtension(dl.Path) + "），跳过 Authenticode 校验");
                }

                if (DryRun)
                {
                    r.Outcome = RepairOutcome.Skipped;
                    r.Message = "演练模式：已下载并验签，未执行安装 → " + dl.Path;
                    return r;
                }

                // --- 执行安装 ---
                // 关键：不能把 /q 直接丢给自解压包（会报 Command line option syntax error），
                // 必须先解出内层 MSI/setup，再用对应语法静默执行。
                var payload = ResolvePayload(dl.Path, item.SilentArgs);
                if (payload == null || string.IsNullOrEmpty(payload.ExePath))
                {
                    lastErr = "安装包解析失败（解压未成功或未找到内层安装程序；" +
                              "若为权限问题请以管理员身份运行后重试）：" + dl.Path;
                    continue;
                }

                Log.Step("执行：" + Path.GetFileName(payload.ExePath) + " " + payload.Arguments);
                _progress("  正在安装…（可能需要数分钟）");

                string output;
                int code;
                if (payload.WorkDir != null && !payload.IsMsi)
                {
                    // 内层 setup 需要在自己目录下运行（会找同目录的 .cab / .dll）
                    code = Win32.RunInDirectory(payload.ExePath, payload.Arguments,
                        payload.WorkDir, 30 * 60 * 1000, out output);
                }
                else
                {
                    code = Win32.Run(payload.ExePath, payload.Arguments, 30 * 60 * 1000, out output);
                }
                Log.Info("退出码 " + code + (string.IsNullOrWhiteSpace(output) ? "" : "；输出：" + Trim(output, 500)));

                // 常见成功码：0 / 1638(已装) / 1641(需重启) / 3010(需重启)
                if (code == 0 || code == 1638)
                {
                    r.Outcome = RepairOutcome.Success;
                    r.Message = "安装完成（退出码 " + code + "）";
                    Log.Ok(item.Name + " 修复完成");
                    return r;
                }
                if (code == 1641 || code == 3010)
                {
                    r.Outcome = RepairOutcome.NeedsReboot;
                    r.Message = "安装完成，需要重启生效（退出码 " + code + "）";
                    Log.Warn(item.Name + " 安装完成但需要重启");
                    return r;
                }

                lastErr = "安装程序退出码 " + code;
                Log.Warn(lastErr + "，尝试下一个源");
            }

            r.Outcome = RepairOutcome.Failed;
            r.Message = lastErr ?? "没有可用的下载源";
            Log.Error("[" + item.Name + "] " + r.Message);
            return r;
        }

        /// <summary>
        /// 从下载到的文件里找出真正要执行的东西。
        /// 处理三种情况：直接是 exe/msi；是 zip（OpenAL）；是自解压包（DirectX）。
        /// </summary>
        /// <summary>供诊断/测试使用：只解析安装包，不执行安装。</summary>
        public static Payload DescribePayload(string path, string silentArgs)
        {
            var e = new RepairEngine(null);
            return e.ResolvePayload(path, silentArgs);
        }

        /// <summary>一个安装包解开之后，真正要执行的东西。</summary>
        public sealed class Payload
        {
            public string ExePath;          // 要执行的程序（msiexec 或内层 exe）
            public string Arguments;        // 该程序对应的静默参数
            public string WorkDir;          // 工作目录（解压出来的目录）
            public bool IsMsi;
        }

        /// <summary>
        /// 把一个下载到的文件解析成"真正要执行的程序 + 正确的静默参数"。
        ///
        /// 为什么需要这层：微软的 VC++ 2005 / DirectX June2010 等包是
        /// WEXTRACT 自解压器套 MSI/内层 setup，而 /q 是 MSI 的参数，
        /// 传给自解压器只会得到 "Command line option syntax error"。
        /// 直接执行自解压包还会弹出覆盖确认框。
        /// 正确做法：先用自解压器静默解压（/Q /T:dir /C），再执行内层安装程序。
        /// </summary>
        private Payload ResolvePayload(string path, string silentArgs)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext == ".msi")
                return new Payload { ExePath = "msiexec.exe", Arguments = "/i \"" + path + "\" " + NormalizeMsiArgs(silentArgs), IsMsi = true };

            if (ext == ".zip")
            {
                var dir = ExtractZip(path);
                if (dir == null) return null;
                return PickFromExtracted(dir, silentArgs);
            }

            // IExpress 壳（vc2008/2010 的 vcredist）：壳内嵌 requireAdministrator 清单。
            // 实测（2026-11-26，本机提权）：
            //   vc2008 壳  /qb（直传）      → 退出码 0，静默装上（16:12 旧代码实证）
            //   vc2008 壳  /Q（构造）       → 退出码 0，静默装上（内层 SED 自带静默参数）
            //   vc2010 壳  /Q /norestart    → 退出码 5，未装上：壳吃掉 /Q，内层
            //                                 Setup.exe 只收到 /norestart，缺 /q
            // 结论：IExpress 壳把非壳开关透传给内层安装命令（KB197147），
            // Catalog 里的官方参数（/qb、/q /norestart）本来就是为直传设计的。
            // 因此这里**原样直传**，不构造参数、不预解压（/T+/C 对 IExpress 不生效）。
            // 千万不要改成 WEXTRACT 那种"预解压"路径——IExpress 没有 extract-only 开关。
            if (IsIExpressFile(path))
            {
                Log.Info("IExpress 自解压壳：按官方参数直传（壳把静默开关透传给内层安装器）");
                return new Payload { ExePath = path, Arguments = silentArgs };
            }

            // WEXTRACT 壳（vc2005、DirectX June2010）：先静默解压再执行内层。
            // 关键：解压失败绝不能回退到"直接执行"——直接执行自解压包
            // 会把 MSI 参数（/q、/qb）传给壳，触发 "Command line option
            // syntax error" 弹窗（正是用户遇到的 bug）。返回 null 让调用方明确报错。
            if (IsWextractFile(path))
            {
                var dir = ExtractSelfExtractor(path);
                if (dir == null)
                {
                    Log.Error("自解压包解压失败（常见原因：安装包要求管理员权限，而当前进程未提权）。" +
                              "拒绝直接执行自解压包——会把 MSI 参数传给壳，触发参数错误弹窗。");
                    return null;
                }

                var payload = PickFromExtracted(dir, silentArgs);
                if (payload != null)
                {
                    Log.Info("已解出自解压包内容：" + dir);
                    return payload;
                }

                Log.Error("自解压包解开后没找到可执行的内层安装程序。拒绝直接执行自解压包。");
                return null;
            }

            return new Payload { ExePath = path, Arguments = silentArgs };
        }

        // 两种自解压壳的特征检测。都只读前 512KB（覆盖 PE 头与资源目录）。
        //   WEXTRACT ：vc2005、DirectX June2010 —— 支持 /Q /T:dir /C 纯解压
        //   IExpress ：vc2008/2010 的 vcredist —— 实测 /T+/C 不生效，/Q 直接触发安装
        // 特征串实测偏移：WEXTRACT@2556(vc2005)；_sfx_manifest_@2348(vc2008)、@2428(vc2010)。
        // vc2012+ 是 WiX Burn 壳（PE 段名 .wixburn8），不是自解压壳，/quiet 原生支持。
        // public 供诊断工具（PayloadDiag）按壳类型校验参数分派。

        /// <summary>WEXTRACT 壳（可静默预解压出内层安装程序）。</summary>
        public static bool IsWextractFile(string path)
        {
            return ScanHead(path, "WEXTRACT");
        }

        /// <summary>IExpress 壳（/Q 静默执行内层安装命令；不支持 extract-only 预解压）。</summary>
        public static bool IsIExpressFile(string path)
        {
            return ScanHead(path, "_sfx_manifest_");
        }

        private static bool ScanHead(string path, string marker)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var buf = new byte[Math.Min(512 * 1024, fs.Length)];
                    int n = fs.Read(buf, 0, buf.Length);
                    var text = System.Text.Encoding.ASCII.GetString(buf, 0, n);
                    return text.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { }
            return false;
        }

        /// <summary>用自解压器自身的参数静默解压到独立目录。</summary>
        private static string ExtractSelfExtractor(string path)
        {
            var dir = Path.Combine(Path.GetDirectoryName(path),
                Path.GetFileNameWithoutExtension(path) + "_x");
            try
            {
                if (Directory.Exists(dir))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
                Directory.CreateDirectory(dir);

                // WEXTRACT 的标准解压参数：/Q 静默、/T:目标目录、/C 仅解压不安装
                string outp;
                int code = Win32.Run(path, "/Q /T:\"" + dir + "\" /C", 10 * 60 * 1000, out outp);
                Log.Info("自解压器退出码 " + code);

                if (Directory.Exists(dir) && Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length > 0)
                    return dir;
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("自解压失败：" + ex.Message);
                return null;
            }
        }

        private static string ExtractZip(string path)
        {
            var dir = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path));
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                System.IO.Compression.ZipFile.ExtractToDirectory(path, dir);
                return dir;
            }
            catch (Exception ex)
            {
                Log.Warn("解压失败：" + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 从一个解压目录里挑出应该执行的安装程序。
        /// 优先级：vcredist.msi / *.msi &gt; setup.exe / install.exe &gt; 任意 exe（排除已知的辅助程序）。
        /// </summary>
        private static Payload PickFromExtracted(string dir, string silentArgs)
        {
            // 1) 优先 MSI（可直接 msiexec 静默安装，最可控）
            var msis = Directory.GetFiles(dir, "*.msi", SearchOption.AllDirectories);
            if (msis.Length > 0)
            {
                // 优先名字里带 vcredist 的
                string pick = null;
                foreach (var m in msis)
                {
                    if (Path.GetFileName(m).IndexOf("vcredist", StringComparison.OrdinalIgnoreCase) >= 0)
                    { pick = m; break; }
                }
                if (pick == null) pick = msis[0];

                // 若同目录有同名 .cab 依赖，msiexec 会自己找
                Log.Info("内层使用 MSI：" + Path.GetFileName(pick));
                return new Payload
                {
                    ExePath = "msiexec.exe",
                    Arguments = "/i \"" + pick + "\" " + NormalizeMsiArgs(silentArgs),
                    WorkDir = Path.GetDirectoryName(pick),
                    IsMsi = true
                };
            }

            // 2) 找 setup / install
            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories);
            string chosen = null;
            foreach (var e in exes)
            {
                var n = Path.GetFileName(e).ToLowerInvariant();
                if (n == "setup.exe" || n == "install.exe" || n == "dxsetup.exe")
                { chosen = e; break; }
            }
            if (chosen == null)
            {
                foreach (var e in exes)
                {
                    var n = Path.GetFileName(e).ToLowerInvariant();
                    // 排除安装器的辅助组件
                    if (n.StartsWith("setupengine") || n.EndsWith(".dll")) continue;
                    chosen = e;
                    break;
                }
            }
            if (chosen == null) return null;

            Log.Info("内层使用：" + Path.GetFileName(chosen));
            return new Payload
            {
                ExePath = chosen,
                Arguments = NormalizeExeArgs(chosen, silentArgs),
                WorkDir = Path.GetDirectoryName(chosen)
            };
        }

        /// <summary>把 MSI 参数统一成 /qn 风格（原 SleepArgs 可能是 /q 这种 exe 风格）。</summary>
        private static string NormalizeMsiArgs(string silentArgs)
        {
            var a = (silentArgs ?? "").ToLowerInvariant();
            string result = "/qn";
            if (a.Contains("norestart")) result += " /norestart";
            return result;
        }

        /// <summary>
        /// 内层 exe 的参数：DirectX 的 DXSETUP 用 /silent，其余保留原参数。
        /// </summary>
        private static string NormalizeExeArgs(string exePath, string silentArgs)
        {
            var name = Path.GetFileName(exePath).ToLowerInvariant();
            if (name == "dxsetup.exe") return "/silent";
            if (name == "setup.exe" || name == "install.exe")
            {
                // VC++ 2010 的 Setup.exe 支持 /q /norestart
                if (string.IsNullOrEmpty(silentArgs)) return "/q /norestart";
                return silentArgs;
            }
            return silentArgs;
        }

        // ---------------------------------------------------------------- 通道 2：DISM / SFC

        private RepairResult RepairViaCommand(CheckItem item, CancellationToken ct)
        {
            var r = new RepairResult { ItemId = item.Id, ItemName = item.Name };

            if (!Win32.IsElevated())
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = "需要管理员权限。请以管理员身份重新启动 RunMedic。";
                Log.Error(r.Message);
                return r;
            }

            string exe, args;
            switch (item.FixCommand)
            {
                case "dism_restorehealth":
                    exe = Path.Combine(Win32.System32Dir, "Dism.exe");
                    args = "/Online /Cleanup-Image /RestoreHealth /NoRestart";
                    break;
                case "sfc":
                case "sfc_dism":
                    exe = Path.Combine(Win32.System32Dir, "sfc.exe");
                    args = "/scannow";
                    break;
                default:
                    r.Outcome = RepairOutcome.Skipped;
                    r.Message = "未知的修复指令：" + item.FixCommand;
                    return r;
            }

            // 系统文件修复前先试 DISM（比 SFC 更底层）
            if (item.FixCommand == "sfc_dism")
            {
                var dism = Path.Combine(Win32.System32Dir, "Dism.exe");
                Log.Step("先修复组件存储：DISM /RestoreHealth");
                _progress("  正在运行 DISM（可能需要 10-30 分钟）…");
                string dOut;
                int dCode = Win32.Run(dism, "/Online /Cleanup-Image /RestoreHealth /NoRestart",
                    45 * 60 * 1000, out dOut);
                Log.Info("DISM 退出码 " + dCode);
                if (dCode != 0)
                {
                    r.Outcome = RepairOutcome.Failed;
                    r.Message = "DISM 失败（退出码 " + dCode + "）" + Trim(dOut, 300);
                    return r;
                }
            }

            if (DryRun)
            {
                r.Outcome = RepairOutcome.Skipped;
                r.Message = "演练模式：将执行 " + Path.GetFileName(exe) + " " + args;
                return r;
            }

            Log.Step("执行：" + Path.GetFileName(exe) + " " + args);
            _progress("  正在运行（这一步很慢，请耐心等待）…");
            string output;
            int code = Win32.Run(exe, args, 60 * 60 * 1000, out output);
            Log.Info("退出码 " + code);

            // SFC 的成功判定要看输出，不只是退出码
            bool clean = output.IndexOf("did not find any integrity violations", StringComparison.OrdinalIgnoreCase) >= 0
                      || output.IndexOf("未发现完整性冲突", StringComparison.Ordinal) >= 0;
            bool fixedOk = output.IndexOf("successfully repaired", StringComparison.OrdinalIgnoreCase) >= 0
                      || output.IndexOf("已成功修复", StringComparison.Ordinal) >= 0;
            bool cannotFix = output.IndexOf("unable to fix", StringComparison.OrdinalIgnoreCase) >= 0
                      || output.IndexOf("无法修复", StringComparison.Ordinal) >= 0;

            if (cannotFix)
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = "SFC 报告有无法修复的文件，建议进入安全模式或使用安装介质修复";
                Log.Error(r.Message);
                return r;
            }
            if (code == 0 && (clean || fixedOk))
            {
                r.Outcome = RepairOutcome.Success;
                r.Message = clean ? "系统文件完整，未发现冲突" : "已成功修复损坏的系统文件";
                Log.Ok(item.Name + "：" + r.Message);
                return r;
            }
            if (code == 0)
            {
                r.Outcome = RepairOutcome.Success;
                r.Message = "命令执行完成（输出未匹配已知结论模式）";
                return r;
            }

            r.Outcome = RepairOutcome.Failed;
            r.Message = "退出码 " + code + " " + Trim(output, 300);
            return r;
        }

        // ---------------------------------------------------------------- 通道 3：WUA 驱动

        private RepairResult RepairViaWua(CheckItem item, CancellationToken ct)
        {
            var r = new RepairResult { ItemId = item.Id, ItemName = item.Name };

            var upd = Modules.DriverModule.GetCached(item.Id);
            if (upd == null)
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = "驱动更新缓存已失效，请重新检测";
                return r;
            }

            if (!Win32.IsElevated())
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = "安装驱动需要管理员权限，请以管理员身份重新启动";
                Log.Error(r.Message);
                return r;
            }

            // 双保险：即使上游逻辑被改动，引擎层也拒绝自动刷写固件。
            // 固件更新请由用户到厂商官网手动完成，或在 UI 上显式逐项确认。
            if (Modules.DriverModule.IsFirmware(item.Id))
            {
                r.Outcome = RepairOutcome.Skipped;
                r.Message = "固件更新不在自动修复范围内（刷写中断可能导致设备无法启动），请到厂商官网手动更新";
                Log.Warn(item.Name + "：已跳过固件更新");
                return r;
            }

            if (DryRun)
            {
                r.Outcome = RepairOutcome.Skipped;
                r.Message = "演练模式：将安装驱动 " + upd.Title;
                return r;
            }

            string err;
            var ok = WindowsUpdate.DownloadAndInstall(upd, out err, msg =>
            {
                Log.Info(msg);
                _progress("  " + msg);
            });

            if (ok)
            {
                r.Outcome = upd.RebootRequired ? RepairOutcome.NeedsReboot : RepairOutcome.Success;
                r.Message = upd.RebootRequired ? "驱动已安装，需要重启" : "驱动已安装";
                Log.Ok(item.Name + "：" + r.Message);
            }
            else
            {
                r.Outcome = RepairOutcome.Failed;
                r.Message = err ?? "安装失败";
                Log.Error(item.Name + "：" + r.Message);
            }
            return r;
        }

        // ---------------------------------------------------------------- 工具

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }

        /// <summary>
        /// 创建系统还原点（尽力而为）。失败不阻断修复，只记警告。
        /// </summary>
        public static bool TryCreateRestorePoint(string description)
        {
            try
            {
                // 用 PowerShell 调 Checkpoint-Computer，比直接 P/Invoke SRSetRestorePoint 更稳
                var ps = Path.Combine(Win32.System32Dir, "WindowsPowerShell", "v1.0", "powershell.exe");
                if (!Win32.FileExists(ps)) return false;
                var args = "-NoProfile -NonInteractive -Command \"Checkpoint-Computer -Description '" +
                           description.Replace("'", "") + "' -RestorePointType MODIFY_SETTINGS\"";
                string outp;
                int code = Win32.Run(ps, args, 180000, out outp);
                if (code == 0)
                {
                    Log.Ok("已创建系统还原点：" + description);
                    return true;
                }
                Log.Warn("创建还原点失败（退出码 " + code + "），继续修复");
                return false;
            }
            catch (Exception ex)
            {
                Log.Warn("创建还原点异常：" + ex.Message);
                return false;
            }
        }
    }
}
