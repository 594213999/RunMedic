using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using RunMedic.Ui;

namespace RunMedic
{
    /// <summary>
    /// 布局诊断：输出主窗体所有控件的真实 Bounds / 字体 / 文本，
    /// 用来自动检测"文字相互覆盖"的布局缺陷。
    /// 判定方式：两个 Label 的矩形相交且都可见 → 报重叠。
    /// </summary>
    internal static class LayoutDiag
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };
            int issues = 0;

            var t = new System.Threading.Thread(() =>
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new MainForm(false);
                form.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(400);
                Application.DoEvents();

                // 跑一次检测，让表格有真实行（否则复选框列是空的，像素检查无意义）
                form.TestStartScan();
                var swScan = System.Diagnostics.Stopwatch.StartNew();
                while (form.TestIsBusy && swScan.Elapsed.TotalSeconds < 90)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                }
                Application.DoEvents();
                System.Threading.Thread.Sleep(300);
                form.TestSelectModule(0);      // 运行库页：有缺失项（勾选）也有正常项（禁用）
                Application.DoEvents();
                System.Threading.Thread.Sleep(300);

                p("窗体 ClientSize = " + form.ClientSize);
                p("TopBar Bounds   = " + form.TestTopBarBounds());
                p("BtnScan   Bounds= " + form.TestBtnScanBounds());
                p("BtnElevate Bounds= " + form.TestBtnElevateBounds());
                p("TopBar.ClientSize= " + form.TestTopBarClientSize());
                p("");

                // 收集所有可见的 Label / Button / CheckBox
                var textCtrls = new List<Control>();
                Walk(form, c =>
                {
                    if (!c.Visible) return;
                    if (c is Label || c is Button || c is CheckBox) textCtrls.Add(c);
                });

                p("=== 文本控件清单（屏幕坐标） ===");
                foreach (var c in textCtrls)
                {
                    var r = c.RectangleToScreen(c.ClientRectangle);
                    var txt = c.Text == null ? "" : c.Text.Replace("\r", " ").Replace("\n", " ");
                    if (txt.Length > 26) txt = txt.Substring(0, 26) + "…";
                    // 用 PreferredSize 判断文字真实需要的高度
                    var need = TextRenderer.MeasureText(c.Text ?? "", c.Font);
                    p(string.Format("  {0,-12} screen=({1,4},{2,4}) {3,4}x{4,-3} font={5,4}pt need={6,2}px  «{7}»",
                        c.GetType().Name, r.Left, r.Top, r.Width, r.Height,
                        c.Font.Size, need.Height, txt));
                }

                p("");
                p("=== 重叠检测 ===");
                // 逐个父容器内两两比较
                var parents = new HashSet<Control>();
                foreach (var c in textCtrls) parents.Add(c.Parent);
                foreach (var parent in parents)
                {
                    if (parent == null) continue;
                    var group = new List<Control>();
                    foreach (var c in textCtrls) if (c.Parent == parent) group.Add(c);
                    for (int i = 0; i < group.Count; i++)
                    {
                        for (int j = i + 1; j < group.Count; j++)
                        {
                            var ra = group[i].Bounds;
                            var rb = group[j].Bounds;
                            var inter = Rectangle.Intersect(ra, rb);
                            if (inter.Width > 2 && inter.Height > 2)
                            {
                                issues++;
                                p(string.Format("  [重叠] «{0}» 与 «{1}»  相交 {2}x{3}  (A={4}) (B={5})",
                                    Clip(group[i].Text), Clip(group[j].Text),
                                    inter.Width, inter.Height, ra, rb));
                            }
                        }
                    }
                }
                if (issues == 0) p("  未发现控件级重叠");

                // ListView 行高专项检查
                p("");
                p("=== 模块列表行高 ===");
                var lv = FindListView(form);
                if (lv != null)
                {
                    int needBoth = 12 + 19 + 8 + 16;   // 标题偏移 + 标题高 + 间隙 + 副标题高
                    p("  ListView 实际行高 = " + (lv.GetItemRect(0).Height) + " px");
                    p("  设计行高 ListRowHeight = " + form.TestListRowHeight() + " px");
                    p("  标题字高 = " + form.TestRowTitleH() + " px, 副标题字高 = " + form.TestRowSubH() + " px");
                    p("  两行文字所需高度 = " + needBoth + " px");
                    if (lv.GetItemRect(0).Height < needBoth)
                    {
                        issues++;
                        p("  [重叠] 行高不足，第二行会画到下一行区域");
                    }
                    else p("  行高足够");
                }

                // 表格列宽专项
                p("");
                p("=== 详情表格列宽 ===");
                var grid = form.TestGridColumnWidths();
                if (grid != null)
                {
                    foreach (var kv in grid) p(string.Format("  {0,-8} Width={1,4}", kv.Key, kv.Value));
                    if (grid.ContainsKey("修复") && grid["修复"] < 30)
                    {
                        issues++;
                        p("  [缺陷] 修复列过窄（" + grid["修复"] + "px），复选框无法显示");
                    }
                }

                // 复选框单元格实际状态
                p("");
                p("=== 复选框单元格 ===");
                var chk = form.TestCheckboxCells();
                if (chk != null)
                {
                    foreach (var line in chk) p("  " + line);
                }

                // 复选框必须真的画出来：把「修复」列渲染成位图，
                // 统计非背景像素。全空就说明复选框不可见（用户反馈过这个缺陷）。
                p("");
                p("=== 复选框可见性（像素级） ===");
                int inkPixels = form.TestRenderCheckboxColumn();
                if (inkPixels < 0)
                {
                    issues++;
                    p("  [缺陷] 无法渲染复选框列");
                }
                else if (inkPixels < 20)
                {
                    issues++;
                    p("  [缺陷] 复选框几乎未绘制（着色像素仅 " + inkPixels + "）");
                }
                else
                {
                    p("  [OK]   复选框已绘制（着色像素 " + inkPixels + "）");
                }

                form.Close();
                form.Dispose();
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(60));

            p("");
            p(issues == 0 ? "布局诊断：无重叠。" : "布局诊断：发现 " + issues + " 处重叠。");
            return issues == 0 ? 0 : 2;
        }

        private static string Clip(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 18 ? s.Substring(0, 18) + "…" : s;
        }

        private static void Walk(Control root, Action<Control> visit)
        {
            visit(root);
            foreach (Control c in root.Controls) Walk(c, visit);
        }

        private static ListView FindListView(Control root)
        {
            if (root is ListView) return (ListView)root;
            foreach (Control c in root.Controls)
            {
                var r = FindListView(c);
                if (r != null) return r;
            }
            return null;
        }
    }
}
