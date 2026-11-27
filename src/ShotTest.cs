using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;
using RunMedic.Ui;

namespace RunMedic
{
    /// <summary>
    /// 把主窗体渲染成 PNG，用于人工/自动核对视觉呈现。
    /// 不依赖桌面截图（headless 也能出图）。
    /// </summary>
    internal static class ShotTest
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        private const uint PW_RENDERFULLCONTENT = 0x00000002;

        private static bool PrintWindowCapture(Form form, Bitmap bmp)
        {
            try
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    bool ok = PrintWindow(form.Handle, hdc, PW_RENDERFULLCONTENT);
                    g.ReleaseHdc(hdc);
                    return ok;
                }
            }
            catch { return false; }
        }
        public static int Run(string outPath)
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };
            int rc = 0;

            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    var form = new MainForm(false);
                    form.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(500);
                    form.TestStartScan();

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (form.TestIsBusy && sw.Elapsed.TotalSeconds < 90)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(100);
                    }
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(600);
                    Application.DoEvents();

                    // 切到「运行库修复」页，那里有缺失项，能验证已勾选样式
                    form.TestSelectModule(0);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(300);
                    Application.DoEvents();

                    var size = form.ClientSize;
                    if (size.Width < 100 || size.Height < 100)
                    {
                        // 窗体可能被最小化或尚未布局完成，退回设计尺寸
                        size = new Size(1120, 720);
                        form.ClientSize = size;
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(300);
                        Application.DoEvents();
                    }
                    using (var bmp = new Bitmap(Math.Max(100, size.Width), Math.Max(100, size.Height)))
                    {
                        // DrawToBitmap 对 DataGridView 等复杂控件渲染不可靠（复选框会缺失），
                        // 改用 PrintWindow 抓真实窗口内容。
                        form.Refresh();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(200);
                        bool ok = PrintWindowCapture(form, bmp);
                        if (!ok)
                            form.DrawToBitmap(bmp, new Rectangle(0, 0, size.Width, size.Height));
                        var dir = Path.GetDirectoryName(outPath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        bmp.Save(outPath, ImageFormat.Png);
                        p("已保存: " + outPath + "  (" + size.Width + "x" + size.Height + ")");
                    }
                    form.Close();
                    form.Dispose();
                }
                catch (Exception ex)
                {
                    rc = 2;
                    p("渲染失败: " + ex.GetType().Name + " " + ex.Message);
                    p(ex.StackTrace ?? "");
                }
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(120));
            return rc;
        }
    }
}
