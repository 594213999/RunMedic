using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using RunMedic.Core;
using RunMedic.Ui;

namespace RunMedic
{
    /// <summary>
    /// UI 冒烟测试：真实创建主窗体、显示、触发一次完整检测、等待完成、
    /// 收集每个模块的结果，然后关闭。用于验证 UI 与检测层的集成。
    /// 不执行任何修复动作，不修改系统状态。
    /// </summary>
    internal static class UiTest
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };

            int result = 0;
            int fail = 0;                    // 逐项勾选断言的失败计数
            var thread = new Thread(() =>
            {
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);

                    p("创建主窗体…");
                    var form = new MainForm(false);

                    p("检查控件树是否完整…");
                    var issues = UiProbe.Inspect(form);
                    if (issues.Count > 0)
                    {
                        result = 2;
                        foreach (var i in issues) p("  [FAIL] " + i);
                    }
                    else
                    {
                        p("  [OK]   控件树完整（工具栏/模块列表/详情表格/日志面板/状态栏）");
                    }

                    p("显示窗体…");
                    form.Show();
                    Application.DoEvents();
                    Thread.Sleep(300);
                    p("  [OK]   窗体已显示，尺寸 " + form.Width + "x" + form.Height + "，标题「" + form.Text + "」");

                    p("触发一键检测…");
                    form.TestStartScan();

                    // 轮询等待检测结束（最多 120 秒）
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (form.TestIsBusy && sw.Elapsed.TotalSeconds < 120)
                    {
                        Application.DoEvents();
                        Thread.Sleep(100);
                    }
                    Application.DoEvents();
                    Thread.Sleep(300);

                    if (form.TestIsBusy)
                    {
                        result = 2;
                        p("  [FAIL] 检测超时（>120 秒）");
                    }
                    else
                    {
                        p(string.Format("  [OK]   检测完成，耗时 {0:0.0} 秒", sw.Elapsed.TotalSeconds));
                        p("        状态栏：" + form.TestStatus);

                        var mods = form.TestModuleResults();
                        p("");
                        p("  各模块结果：");
                        int totalMissing = 0;
                        foreach (var m in mods)
                        {
                            if (m == null) continue;
                            totalMissing += m.MissingCount;
                            p(string.Format("    {0,-16} {1}", m.Name, m.Summary));
                        }
                        p("");
                        p(string.Format("  [OK]   共 {0} 个模块，{1} 项缺失", mods.Count, totalMissing));

                        if (mods.Count != 6)
                        {
                            result = 2;
                            p("  [FAIL] 模块数应为 6，实际 " + mods.Count);
                        }
                    }

                    p("切换模块页签…");
                    for (int i = 0; i < 6; i++)
                    {
                        form.TestSelectModule(i);
                        Application.DoEvents();
                        Thread.Sleep(80);
                    }
                    p("  [OK]   6 个模块均可切换");

                    // ---------------- 逐项勾选 ----------------
                    p("");
                    p("=== 逐项勾选验证 ===");

                    // 回到"运行库修复"（第 0 页），那里必然有缺失项
                    form.TestSelectModule(0);
                    Application.DoEvents();
                    Thread.Sleep(150);

                    int selHere, availHere;
                    form.TestSelectionCounts(out selHere, out availHere);
                    int selTotalAfterScan = form.TestSelectedTotal();
                    p(string.Format("  检测后默认勾选：本页 {0}/{1}，全局 {2} 项",
                        selHere, availHere, selTotalAfterScan));

                    if (availHere == 0)
                    {
                        fail++;
                        p("  [FAIL] 运行库页没有可勾选项（预期有缺失的 VC++）");
                    }
                    else if (selHere != availHere)
                    {
                        fail++;
                        p("  [FAIL] 默认应勾选全部缺失项，实际只勾了 " + selHere + "/" + availHere);
                    }
                    else
                    {
                        p("  [OK]   默认自动勾选全部可修复项");
                    }

                    // 缺失项必须置顶
                    if (form.TestRowCount() > 0 && form.TestFirstRowSelectable())
                        p("  [OK]   缺失项置顶（首行可勾选）");
                    else
                    {
                        fail++;
                        p("  [FAIL] 首行不是可勾选项，缺失项未置顶");
                    }

                    // 本页取消全选：只影响本页，其他模块保持原状（作用域一致性检查）
                    int globalBefore = form.TestSelectedTotal();
                    form.TestClickSelectAll(false);
                    Application.DoEvents();
                    form.TestSelectionCounts(out selHere, out availHere);
                    int globalAfter = form.TestSelectedTotal();

                    if (selHere != 0) { fail++; p("  [FAIL] 本页取消全选后仍有 " + selHere + " 项被勾选"); }
                    else p("  [OK]   本页取消全选生效（本页 0 项）");

                    if (globalAfter != globalBefore - availHere)
                    {
                        fail++;
                        p(string.Format("  [FAIL] 本页全选作用域异常：全局 {0}→{1}，本页可修 {2}",
                            globalBefore, globalAfter, availHere));
                    }
                    else
                    {
                        p(string.Format("  [OK]   本页全选作用域正确（全局 {0}→{1}，仅本页 {2} 项受影响）",
                            globalBefore, globalAfter, availHere));
                    }

                    // 全局清空：修复队列必须归零
                    form.TestClearAllSelections();
                    Application.DoEvents();
                    if (form.TestSelectedTotal() != 0) { fail++; p("  [FAIL] 清空全部后仍有勾选项"); }
                    else p("  [OK]   清空全部选择生效");

                    if (form.TestBuildFixTargets().Count != 0)
                    {
                        fail++;
                        p("  [FAIL] 清空全部后修复队列不为空");
                    }
                    else p("  [OK]   清空全部后修复队列为空");

                    // 勾选第一行
                    if (form.TestToggleRow(0))
                    {
                        Application.DoEvents();
                        form.TestSelectionCounts(out selHere, out availHere);
                        var targets = form.TestBuildFixTargets();
                        if (selHere != 1) { fail++; p("  [FAIL] 勾选一行后本页应为 1，实际 " + selHere); }
                        else if (targets.Count != 1) { fail++; p("  [FAIL] 修复队列应为 1，实际 " + targets.Count); }
                        else p("  [OK]   勾选单行生效，修复队列 = 1 项（" + targets[0].Name + "）");
                    }
                    else { fail++; p("  [FAIL] 首行复选框不可点击"); }

                    // 跨模块保留：切走再切回，勾选不应丢失
                    form.TestSelectModule(3);
                    Application.DoEvents();
                    Thread.Sleep(120);
                    form.TestSelectModule(0);
                    Application.DoEvents();
                    Thread.Sleep(120);
                    form.TestSelectionCounts(out selHere, out availHere);
                    if (selHere != 1) { fail++; p("  [FAIL] 切换模块后勾选丢失（本页应为 1，实际 " + selHere + "）"); }
                    else p("  [OK]   切换模块后勾选状态保留");

                    // 全选回到全部
                    form.TestClickSelectAll(true);
                    Application.DoEvents();
                    form.TestSelectionCounts(out selHere, out availHere);
                    if (selHere != availHere) { fail++; p("  [FAIL] 全选未覆盖全部可修项"); }
                    else p("  [OK]   全选生效（" + selHere + " 项）");

                    // 不可修复项绝不可勾选
                    int unknownSelected = 0;
                    foreach (var m in form.TestModuleResults())
                        foreach (var it in m.Items)
                            if (it.Status == CheckStatus.Unknown && it.Selected) unknownSelected++;
                    if (unknownSelected > 0) { fail++; p("  [FAIL] 有 " + unknownSelected + " 个「无法判定」项被勾选"); }
                    else p("  [OK]   「无法判定」项始终不可勾选");

                    p("  状态标签：" + form.TestSelectionLabel());

                    p("关闭窗体…");
                    form.Close();
                    form.Dispose();
                    p("  [OK]   已正常关闭");
                }
                catch (Exception ex)
                {
                    result = 2;
                    p("  [FAIL] 异常：" + ex.GetType().Name + " " + ex.Message);
                    p(ex.StackTrace ?? "");
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromMinutes(3)))
            {
                p("  [FAIL] UI 线程未能结束");
                return 3;
            }

            p("");
            p(new string('-', 60));
            if (result == 0 && fail > 0) result = 2;
            p(result == 0 ? "UI 冒烟测试通过。" : "UI 冒烟测试失败。");
            return result;
        }
    }
}
