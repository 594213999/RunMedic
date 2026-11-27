using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using RunMedic.Core;

namespace RunMedic.Ui
{
    /// <summary>
    /// 测试用访问器。单独放在 partial 里，避免测试代码污染主窗体逻辑。
    /// 生产构建同样包含，但不被任何 UI 路径引用。
    /// </summary>
    public sealed partial class MainForm
    {
        internal bool TestIsBusy { get { return _busy; } }
        internal string TestStatus { get { return _lblStatus == null ? "" : _lblStatus.Text; } }

        internal void TestStartScan()
        {
            BeginScan();
        }

        internal void TestSelectModule(int index)
        {
            SelectModule(index);
        }

        // ---------------- 逐项勾选测试访问器 ----------------

        /// <summary>当前页已勾选数量 / 可勾选数量。</summary>
        internal void TestSelectionCounts(out int selectedHere, out int selectableHere)
        {
            selectedHere = 0;
            selectableHere = 0;
            if (_selectedIndex < 0 || _selectedIndex >= _modules.Count) return;
            var m = _modules[_selectedIndex];
            if (m.Result == null) return;
            foreach (var it in m.Result.Items)
            {
                if (!it.Selectable) continue;
                selectableHere++;
                if (it.Selected) selectedHere++;
            }
        }

        /// <summary>全局已勾选数量。</summary>
        internal int TestSelectedTotal()
        {
            int n = 0;
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                    if (it.Selected && it.Selectable) n++;
            }
            return n;
        }

        /// <summary>点击某行的复选框（模拟用户操作，走完整的编辑提交链路）。</summary>
        internal bool TestToggleRow(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return false;
            var cell = _grid.Rows[rowIndex].Cells[0] as DataGridViewCheckBoxCell;
            if (cell == null || cell.ReadOnly) return false;

            bool cur = cell.Value is bool && (bool)cell.Value;
            cell.Value = !cur;
            // 直接触发脏状态提交，等价于用户点击后的行为
            _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            return true;
        }

        /// <summary>第一行是否对应可勾选项（用于断言"缺失项置顶"）。</summary>
        internal bool TestFirstRowSelectable()
        {
            if (_grid.Rows.Count == 0) return false;
            var item = _grid.Rows[0].Tag as CheckItem;
            return item != null && item.Selectable;
        }

        /// <summary>取第 N 行的 CheckItem（用于核对状态）。</summary>
        internal CheckItem TestRowItem(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return null;
            return _grid.Rows[rowIndex].Tag as CheckItem;
        }

        internal int TestRowCount() { return _grid == null ? 0 : _grid.Rows.Count; }

        /// <summary>点击"全选可修复项"。</summary>
        internal void TestClickSelectAll(bool value)
        {
            SetAllSelectable(value);
        }

        /// <summary>模拟修复队列构建（不执行修复）：返回会被修复的项。</summary>
        internal List<CheckItem> TestBuildFixTargets()
        {
            var targets = new List<CheckItem>();
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                    if (it.Selected && it.Selectable) targets.Add(it);
            }
            return targets;
        }

        internal string TestTopBarBounds() { return _topBar == null ? "null" : _topBar.Bounds.ToString(); }
        internal string TestBtnScanBounds() { return _btnScan == null ? "null" : _btnScan.Bounds.ToString(); }

        internal string TestBtnElevateBounds() { return _btnElevate == null ? "null" : _btnElevate.Bounds.ToString(); }
        internal string TestTopBarClientSize() { return _topBar == null ? "null" : _topBar.ClientSize.ToString(); }
        /// <summary>
        /// 把「修复」列头下方的前若干行渲染成位图，统计明显不同于背景的像素数。
        /// 复选框画出来就会有描边/填充/对勾，像素数会明显大于 0；
        /// 若为 0 说明根本没画（历史上出现过：系统主题复选框在深色背景下不可见）。
        /// 返回 -1 表示无法渲染。
        /// </summary>
        internal int TestRenderCheckboxColumn()
        {
            try
            {
                if (_grid == null || _grid.Rows.Count == 0) return -1;
                var col = _grid.Columns[0];
                var cellRect = _grid.GetCellDisplayRectangle(0, 0, false);
                if (cellRect.Width <= 0 || cellRect.Height <= 0) return -1;

                int w = Math.Min(col.Width, 60);
                int h = Math.Max(1, cellRect.Height) * Math.Min(3, _grid.Rows.Count);

                using (var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h)))
                {
                    _grid.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));

                    // 取左上角像素作为背景基准色
                    var bg = bmp.GetPixel(0, 0);
                    int ink = 0;
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            var c = bmp.GetPixel(x, y);
                            int diff = Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B);
                            if (diff > 40) ink++;
                        }
                    }
                    return ink;
                }
            }
            catch { return -1; }
        }

        internal List<string> TestCheckboxCells()
        {
            var outList = new List<string>();
            if (_grid == null) return outList;
            outList.Add("Rows=" + _grid.Rows.Count + " Columns=" + _grid.Columns.Count);
            for (int i = 0; i < _grid.Columns.Count; i++)
            {
                var c = _grid.Columns[i];
                outList.Add(string.Format("col{0} type={1} name='{2}' visible={3} width={4} autosize={5}",
                    i, c.GetType().Name, c.HeaderText, c.Visible, c.Width, c.AutoSizeMode));
            }
            for (int r = 0; r < Math.Min(3, _grid.Rows.Count); r++)
            {
                var cell = _grid.Rows[r].Cells[0];
                outList.Add(string.Format("row{0} cell0 type={1} value={2} readonly={3} visible={4}",
                    r, cell.GetType().Name, cell.Value == null ? "null" : cell.Value.ToString(),
                    cell.ReadOnly, cell.Visible));
            }
            return outList;
        }

        internal Dictionary<string, int> TestGridColumnWidths()
        {
            var d = new Dictionary<string, int>();
            if (_grid == null) return d;
            foreach (DataGridViewColumn c in _grid.Columns) d[c.HeaderText] = c.Width;
            return d;
        }

        internal int TestListRowHeight() { return ListRowHeight; }
        internal int TestRowTitleH() { return _rowTitleH; }
        internal int TestRowSubH() { return _rowSubH; }

        internal string TestSelectionLabel()
        {
            return _lblSelection == null ? "" : _lblSelection.Text;
        }

        /// <summary>触发"清空全部选择"。</summary>
        internal void TestClearAllSelections()
        {
            ClearAllSelections();
        }

        internal void TestSetAutoSelect(bool on)
        {
            if (_chkAutoSelect != null) _chkAutoSelect.Checked = on;
        }

        internal List<ModuleResult> TestModuleResults()
        {
            var list = new List<ModuleResult>();
            foreach (var m in _modules)
            {
                list.Add(new ModuleResult
                {
                    ModuleId = m.Id,
                    Name = m.Title,
                    Items = m.Result == null ? new List<CheckItem>() : m.Result.Items,
                    Error = m.Result == null ? "（未检测）" : m.Result.Error,
                    Elapsed = m.Result == null ? TimeSpan.Zero : m.Result.Elapsed
                });
            }
            return list;
        }
    }

    /// <summary>检查窗体控件树是否完整。</summary>
    internal static class UiProbe
    {
        public static List<string> Inspect(Form form)
        {
            var issues = new List<string>();

            Func<string, Control> find = name =>
            {
                var arr = form.Controls.Find(name, true);
                return arr.Length > 0 ? arr[0] : null;
            };

            // 按类型与文本特征核对关键控件
            int buttons = 0, listViews = 0, dataGrids = 0, richTextBoxes = 0, progressBars = 0, splitContainers = 0;
            Walk(form, c =>
            {
                if (c is Button) buttons++;
                else if (c is ListView) listViews++;
                else if (c is DataGridView) dataGrids++;
                else if (c is RichTextBox) richTextBoxes++;
                else if (c is ProgressBar) progressBars++;
                else if (c is SplitContainer) splitContainers++;
            });

            if (buttons < 4) issues.Add("按钮数量不足（应含 检测/修复/取消/提权），实际 " + buttons);
            if (listViews < 1) issues.Add("缺少模块列表 ListView");
            if (dataGrids < 1) issues.Add("缺少详情表格 DataGridView");
            if (richTextBoxes < 1) issues.Add("缺少日志面板 RichTextBox");
            if (progressBars < 1) issues.Add("缺少进度条");
            if (splitContainers < 2) issues.Add("缺少分割容器（应为左右 + 上下两处）");

            return issues;
        }

        private static void Walk(Control root, Action<Control> visit)
        {
            visit(root);
            foreach (Control c in root.Controls)
                Walk(c, visit);
        }
    }
}
