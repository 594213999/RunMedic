using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace RunMedic
{
    /// <summary>实测 ListView 行高与 SmallImageList.ImageSize 的映射关系。</summary>
    internal static class RowHeightProbe
    {
        public static int Run()
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> p = s => { try { stdout.WriteLine(s); } catch { } };

            var t = new System.Threading.Thread(() =>
            {
                Application.EnableVisualStyles();
                var form = new Form { Width = 400, Height = 300, ShowInTaskbar = false };
                var lv = new ListView
                {
                    View = View.Details,
                    Dock = DockStyle.Fill,
                    OwnerDraw = true,
                    HeaderStyle = ColumnHeaderStyle.None
                };
                lv.Columns.Add("c", 380);
                form.Controls.Add(lv);
                form.Show();

                p("ImageSize.Height -> 实际行高");
                foreach (var h in new[] { 1, 20, 24, 26, 28, 32, 36, 40, 44, 48, 52 })
                {
                    var il = new ImageList { ImageSize = new Size(1, h), ColorDepth = ColorDepth.Depth32Bit };
                    il.Images.Add(new Bitmap(1, h));
                    lv.SmallImageList = il;
                    lv.Items.Clear();
                    lv.Items.Add("row");
                    Application.DoEvents();
                    int actual = lv.GetItemRect(0).Height;
                    p(string.Format("  {0,3} -> {1,3}   (delta {2})", h, actual, actual - h));
                }

                form.Close();
                form.Dispose();
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(30));
            return 0;
        }
    }
}
