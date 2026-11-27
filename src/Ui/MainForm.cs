using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using RunMedic.Core;
using RunMedic.Modules;

namespace RunMedic.Ui
{
    /// <summary>
    /// 主窗体。纯代码构建，无 XAML / 无设计器文件。
    /// 布局：
    ///   ┌──────────────────────────────────────────────┐
    ///   │ 工具栏：一键检测 | 一键修复 | 取消 | 管理员状态  │
    ///   ├────────────┬─────────────────────────────────┤
    ///   │ 模块列表    │ 详情表格（缺失项置顶）            │
    ///   ├────────────┴─────────────────────────────────┤
    ///   │ 日志面板                                     │
    ///   └──────────────────────────────────────────────┘
    /// </summary>
    public sealed partial class MainForm : Form
    {
        // ---- 配色（独立的视觉语言，不使用原软件的任何素材） ----
        private static readonly Color BgDeep = Color.FromArgb(18, 24, 38);
        private static readonly Color BgPanel = Color.FromArgb(26, 34, 52);
        private static readonly Color BgCard = Color.FromArgb(32, 42, 62);
        private static readonly Color Accent = Color.FromArgb(64, 156, 255);
        private static readonly Color AccentGreen = Color.FromArgb(46, 190, 130);
        private static readonly Color AccentRed = Color.FromArgb(232, 88, 96);
        private static readonly Color AccentAmber = Color.FromArgb(240, 176, 64);
        private static readonly Color FgMain = Color.FromArgb(226, 232, 240);
        private static readonly Color FgDim = Color.FromArgb(140, 152, 172);

        // ---- 模块定义 ----
        private sealed class ModuleEntry
        {
            public string Id;
            public string Title;
            public string Subtitle;
            public ModuleResult Result;
        }

        private readonly List<ModuleEntry> _modules = new List<ModuleEntry>();
        private int _selectedIndex = 0;
        private bool _busy;
        private CancellationTokenSource _cts;

        // ---- 控件 ----
        private Panel _topBar;
        private Button _btnScan, _btnFix, _btnCancel, _btnElevate;
        private Label _lblAdmin, _lblStatus;
        private Label _lblAppTitle, _lblAppSub;
        private ListView _listModules;
        private ImageList _rowImages;
        private Font _rowTitleFont, _rowSubFont;
        private int _rowTitleH, _rowSubH;
        /// <summary>模块列表的每行高度（由两行文字实测得出）。</summary>
        internal int ListRowHeight;
        private DataGridView _grid;
        private CheckBox _chkSelectAll;
        private Label _lblSelection;
        private CheckBox _chkAutoSelect;
        private Button _btnClearAll;
        private FlowLayoutPanel _selBar;
        private int _detailTitleH, _detailSubH, _detailCtlH;
        private RichTextBox _logBox;
        private Panel _detailHeader;
        private Label _lblDetailTitle, _lblDetailSummary;
        private ProgressBar _progress;
        private SplitContainer _splitMain, _splitOuter;

        public MainForm(bool consoleMode)
        {
            BuildModules();
            BuildUi();
            HookLog();

            if (consoleMode)
            {
                // --console：启动后自动执行一次检测
                Shown += (s, e) => BeginScan();
            }
            Shown += (s, e) =>
            {
                Log.Info("RunMedic " + Program.AppVersion + " 已启动");
                Log.Info("日志目录：" + Log.LogDirectory);
                if (!Win32.IsElevated())
                    Log.Warn("当前不是管理员。检测可正常进行，修复系统文件/驱动时需要提权。");
                else
                    Log.Ok("已以管理员身份运行");
            };
        }

        private void BuildModules()
        {
            _modules.Add(new ModuleEntry { Id = VCRuntimeModule.Id, Title = VCRuntimeModule.DisplayName, Subtitle = VCRuntimeModule.Subtitle });
            _modules.Add(new ModuleEntry { Id = DotNetModule.Id, Title = DotNetModule.DisplayName, Subtitle = DotNetModule.Subtitle });
            _modules.Add(new ModuleEntry { Id = SystemFileModule.Id, Title = SystemFileModule.DisplayName, Subtitle = SystemFileModule.Subtitle });
            _modules.Add(new ModuleEntry { Id = GameComponentModule.Id, Title = GameComponentModule.DisplayName, Subtitle = GameComponentModule.Subtitle });
            _modules.Add(new ModuleEntry { Id = SystemDllModule.Id, Title = SystemDllModule.DisplayName, Subtitle = SystemDllModule.Subtitle });
            _modules.Add(new ModuleEntry { Id = DriverModule.Id, Title = DriverModule.DisplayName, Subtitle = DriverModule.Subtitle });
        }

        // ================================================================= UI 构建

        private void BuildUi()
        {
            Text = "RunMedic · 运行库与系统修复";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1120, 720);
            MinimumSize = new Size(920, 600);
            BackColor = BgDeep;
            ForeColor = FgMain;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ---------- 顶栏 ----------
            // 顶栏高度按内容实测计算：标题高 + 间距 + 副标题高 + 上下留白。
            // 原先硬编码 Height=76 且标题固定 y=10，而 17pt 标题实测高 45px，
            // 会压到 y=44 的副标题上（中文雅黑的行高远大于 em 尺寸）。
            var fTitle = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            var fSub = new Font("Microsoft YaHei UI", 8.5F);
            const string titleText = "RunMedic";
            const string subText = "运行库 · 系统文件 · 游戏组件 · 驱动  |  全部修复源来自厂商官方地址";

            int titleH = TextRenderer.MeasureText(titleText, fTitle).Height;
            int subH = TextRenderer.MeasureText(subText, fSub).Height;
            const int padTop = 10;
            const int gapTitleSub = 2;          // 标题与副标题之间的呼吸
            const int padBottom = 10;

            int topBarH = padTop + titleH + gapTitleSub + subH + padBottom;
            _topBar = new Panel { Dock = DockStyle.Top, Height = topBarH, BackColor = BgPanel, Padding = new Padding(18, 0, 18, 0) };

            _lblAppTitle = new Label
            {
                Text = titleText,
                Font = fTitle,
                ForeColor = FgMain,
                AutoSize = false,
                AutoEllipsis = false,
                Location = new Point(18, padTop),
                Size = new Size(TextRenderer.MeasureText(titleText, fTitle).Width + 4, titleH)
            };
            _lblAppSub = new Label
            {
                Text = subText,
                Font = fSub,
                ForeColor = FgDim,
                AutoSize = false,
                Location = new Point(20, padTop + titleH + gapTitleSub),
                Size = new Size(TextRenderer.MeasureText(subText, fSub).Width + 4, subH)
            };
            _topBar.Controls.Add(_lblAppTitle);
            _topBar.Controls.Add(_lblAppSub);

            _btnScan = MakeButton("一键检测", 640, Accent);
            _btnScan.Click += (s, e) => BeginScan();

            _btnFix = MakeButton("一键修复", 760, AccentGreen);
            _btnFix.Enabled = false;
            _btnFix.Click += (s, e) => BeginFix();

            _btnCancel = MakeButton("取消", 880, Color.FromArgb(70, 80, 100));
            _btnCancel.Enabled = false;
            _btnCancel.Click += (s, e) => CancelWork();

            _btnElevate = MakeButton("管理员身份运行", 900, AccentAmber);
            _btnElevate.Width = TextRenderer.MeasureText("管理员身份运行", _btnElevate.Font).Width + 28;
            _btnElevate.Click += (s, e) => RestartElevated();

            _lblAdmin = new Label
            {
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                ForeColor = FgDim,
                Location = new Point(640, 14),
                Text = Win32.IsElevated() ? "管理员模式" : "普通权限"
            };
            _lblAdmin.ForeColor = Win32.IsElevated() ? AccentGreen : AccentAmber;

            _topBar.Controls.Add(_btnScan);
            _topBar.Controls.Add(_btnFix);
            _topBar.Controls.Add(_btnCancel);
            _topBar.Controls.Add(_btnElevate);
            _topBar.Controls.Add(_lblAdmin);
            _topBar.Resize += (s, e) => LayoutTopBar();

            // ---------- 状态行 ----------
            var statusPanel = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = BgPanel };
            _lblStatus = new Label
            {
                Text = "就绪。点击「一键检测」开始。",
                ForeColor = FgDim,
                AutoSize = true,
                Location = new Point(18, 6)
            };
            _progress = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30,
                Visible = false,
                Width = 160,
                Height = 14,
                Anchor = AnchorStyles.Right | AnchorStyles.Top
            };
            statusPanel.Controls.Add(_lblStatus);
            statusPanel.Controls.Add(_progress);
            statusPanel.Resize += (s, e) =>
            {
                _progress.Left = statusPanel.Width - _progress.Width - 18;
                _progress.Top = 8;
            };

            // ---------- 左侧模块列表 ----------
            _listModules = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HeaderStyle = ColumnHeaderStyle.None,
                BackColor = BgPanel,
                ForeColor = FgMain,
                BorderStyle = BorderStyle.None,
                OwnerDraw = true,
                MultiSelect = false
            };
            _listModules.Columns.Add("模块", 300);

            // ListView 的行高只能通过一个 1xH 的 ImageList 间接设定。
            // 每行要放两行文字（模块名 + 副标题），28px 装不下会造成覆盖，
            // 所以按实测高度算出行高，并留出上下内边距。
            _rowTitleFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _rowSubFont = new Font("Microsoft YaHei UI", 8F);
            _rowTitleH = TextRenderer.MeasureText("运行库修复", _rowTitleFont).Height;
            _rowSubH = TextRenderer.MeasureText("检测系统是否缺少 VC++ 运行库", _rowSubFont).Height;

            // 内容高度 = 标题 + 2px 间隙 + 副标题（本机实测 19 + 2 + 16 = 37）
            int contentH = _rowTitleH + 2 + _rowSubH;
            // ListView 实际行高 = ImageSize.Height + 1（已实测验证）。
            // contentH 在 PerMonitorV2 下实测为 48（27+2+21），
            // 上下各留 5px 内边距，再补 1px 抵消 +1 的膨胀。
            ListRowHeight = contentH + 10;

            _rowImages = new ImageList { ImageSize = new Size(1, ListRowHeight), ColorDepth = ColorDepth.Depth32Bit };
            _rowImages.Images.Add(new Bitmap(1, ListRowHeight));
            _listModules.SmallImageList = _rowImages;
            _listModules.DrawColumnHeader += (s, e) => { };
            _listModules.DrawItem += (s, e) => { };
            _listModules.DrawSubItem += ListModules_DrawSubItem;
            _listModules.SelectedIndexChanged += (s, e) =>
            {
                if (_listModules.SelectedIndices.Count > 0)
                {
                    _selectedIndex = _listModules.SelectedIndices[0];
                    RefreshDetail();
                }
            };

            // ---------- 右侧详情 ----------
            // 详情头高度 = 标题 + 摘要 + 勾选工具条，均按实测高度累加。
            var fDetailTitle = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            var fDetailSub = new Font("Microsoft YaHei UI", 8.5F);
            _detailTitleH = TextRenderer.MeasureText("运行库修复", fDetailTitle).Height;
            _detailSubH = TextRenderer.MeasureText("尚未检测 — 检测系统是否缺少 VC++ 运行库", fDetailSub).Height;
            _detailCtlH = TextRenderer.MeasureText("检测后自动勾选缺失项", fDetailSub).Height + 8;

            int detailHeaderH = 8 + _detailTitleH + 2 + _detailSubH + 8 + _detailCtlH + 6;
            _detailHeader = new Panel { Dock = DockStyle.Top, Height = detailHeaderH, BackColor = BgDeep, Padding = new Padding(14, 8, 14, 6) };
            _lblDetailTitle = new Label
            {
                Text = "选择一个模块",
                Font = fDetailTitle,
                ForeColor = FgMain,
                AutoSize = true,
                Location = new Point(14, 8)
            };
            _lblDetailSummary = new Label
            {
                Text = "",
                Font = fDetailSub,
                ForeColor = FgDim,
                AutoSize = true,
                Location = new Point(16, 8 + _detailTitleH + 2)
            };
            // 逐项勾选工具条：用 FlowLayoutPanel 横向排列，
            // 每个控件宽度由 AutoSize 按文字实测决定，不再手算 x 坐标。
            var selBarTop = 8 + _detailTitleH + 2 + _detailSubH + 8;
            _selBar = new FlowLayoutPanel
            {
                Left = 10,
                Top = selBarTop,
                Height = _detailCtlH,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            _selBar.Resize += (s2, e2) => { if (s2 != null) ((FlowLayoutPanel)s2).Width = Math.Max(50, _detailHeader.ClientSize.Width - 20); };
            _detailHeader.Resize += (s2, e2) =>
            {
                if (_selBar != null && _detailHeader != null)
                    _selBar.Width = Math.Max(50, _detailHeader.ClientSize.Width - 20);
            };

            _chkSelectAll = new CheckBox
            {
                Text = "本页全选",
                AutoSize = true,
                ForeColor = FgMain,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Cursor = Cursors.Hand,
                ThreeState = false,
                Margin = new Padding(0, 0, 18, 0)
            };
            _chkSelectAll.CheckedChanged += (s2, e2) =>
            {
                if (_suppressSelectAll) return;
                SetAllSelectable(_chkSelectAll.Checked);
            };

            _chkAutoSelect = new CheckBox
            {
                Text = "检测后自动勾选缺失项",
                AutoSize = true,
                ForeColor = FgDim,
                BackColor = Color.Transparent,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Checked = true,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 18, 0)
            };

            _btnClearAll = new Button
            {
                Text = "清空全部选择",
                AutoSize = false,
                Width = TextRenderer.MeasureText("清空全部选择", new Font("Microsoft YaHei UI", 8F)).Width + 24,
                Height = _detailCtlH - 4,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(44, 56, 78),
                ForeColor = FgDim,
                Font = new Font("Microsoft YaHei UI", 8F),
                Margin = new Padding(0, 2, 18, 0),
                Cursor = Cursors.Hand
            };
            _btnClearAll.FlatAppearance.BorderSize = 0;
            _btnClearAll.Click += (s2, e2) => ClearAllSelections();

            _lblSelection = new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = FgDim,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                Margin = new Padding(0, Math.Max(0, (_detailCtlH - _detailSubH) / 2), 0, 0)
            };

            _detailHeader.Controls.Add(_lblDetailTitle);
            _detailHeader.Controls.Add(_lblDetailSummary);
            _selBar.Controls.Add(_chkSelectAll);
            _selBar.Controls.Add(_chkAutoSelect);
            _selBar.Controls.Add(_btnClearAll);
            _selBar.Controls.Add(_lblSelection);
            _detailHeader.Controls.Add(_selBar);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgDeep,
                BorderStyle = BorderStyle.None,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = false,          // 复选框列需要可写，其余列单独设 ReadOnly
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                GridColor = Color.FromArgb(44, 56, 78),
                EnableHeadersVisualStyles = false
            };
            _grid.ColumnHeadersDefaultCellStyle.BackColor = BgPanel;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = FgDim;
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = BgPanel;
            _grid.ColumnHeadersHeight = 30;
            _grid.DefaultCellStyle.BackColor = BgCard;
            _grid.DefaultCellStyle.ForeColor = FgMain;
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(44, 62, 92);
            _grid.DefaultCellStyle.SelectionForeColor = FgMain;
            _grid.DefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
            _grid.RowTemplate.Height = 28;
            var colCheck = new DataGridViewCheckBoxColumn
            {
                HeaderText = "修复",
                Width = 44,
                ReadOnly = false,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Resizable = DataGridViewTriState.False
            };
            _grid.Columns.Add(colCheck);
            _grid.Columns.Add(MakeColumn("状态", 70));
            _grid.Columns.Add(MakeColumn("项目", 240));
            _grid.Columns.Add(MakeColumn("详情", 520));
            _grid.CellFormatting += Grid_CellFormatting;
            _grid.CellPainting += Grid_CellPainting;
            _grid.CurrentCellDirtyStateChanged += (s2, e2) =>
            {
                // 复选框改动立即提交，否则要等离开单元格才触发 CellValueChanged
                if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell)
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellValueChanged += Grid_CellValueChanged;
            _grid.CellBeginEdit += Grid_CellBeginEdit;

            var detailPanel = new Panel { Dock = DockStyle.Fill, BackColor = BgDeep };
            detailPanel.Controls.Add(_grid);
            detailPanel.Controls.Add(_detailHeader);

            // ---------- 日志 ----------
            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(14, 19, 30),
                ForeColor = FgDim,
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                Font = new Font("Consolas", 9F),
                DetectUrls = false,
                WordWrap = true
            };

            // ---------- 布局 ----------
            _splitMain = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 1,
                BackColor = Color.FromArgb(44, 56, 78),
                Panel1MinSize = 220
            };
            _splitMain.Panel1.Controls.Add(_listModules);
            _splitMain.Panel2.Controls.Add(detailPanel);

            _splitOuter = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 1,
                BackColor = Color.FromArgb(44, 56, 78),
                Panel2MinSize = 110
            };
            _splitOuter.Panel1.Controls.Add(_splitMain);
            _splitOuter.Panel2.Controls.Add(_logBox);

            Controls.Add(_splitOuter);
            Controls.Add(statusPanel);
            Controls.Add(_topBar);

            LayoutTopBar();

            // SplitterDistance 必须在容器已有真实尺寸后设置，否则抛
            // InvalidOperationException。统一在 Load 与 Resize 时钳位设置。
            Load += (s2, e2) => ApplySplitterLayout();
            Resize += (s2, e2) => ApplySplitterLayout();

            _listModules.Items.Add(new ListViewItem(new[] { "" }));
            RefreshModuleList();
            SelectModule(0);
        }

        /// <summary>
        /// 安全设置两个分割条的位置：按比例分配，并钳制在合法区间内。
        /// SplitContainer 在未获得真实尺寸前调用 SplitterDistance 会抛异常。
        /// </summary>
        private void ApplySplitterLayout()
        {
            SafeSetSplitter(_splitMain, 0.31, 240, 240);
            SafeSetSplitter(_splitOuter, 0.72, 200, 110);
        }

        private static void SafeSetSplitter(SplitContainer sc, double ratio, int min1, int min2)
        {
            if (sc == null || sc.IsDisposed) return;
            bool vertical = sc.Orientation == Orientation.Vertical;
            int extent = vertical ? sc.Width : sc.Height;
            if (extent <= 0) return;

            int lower = min1;
            int upper = extent - min2 - sc.SplitterWidth;
            if (upper <= lower) return;      // 空间还不够，等下一次 Resize

            int want = (int)(extent * ratio);
            if (want < lower) want = lower;
            if (want > upper) want = upper;

            try { sc.SplitterDistance = want; }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
        }

        private void LayoutTopBar()
        {
            if (_topBar == null || _btnElevate == null) return;

            // 顶栏宽度在构造期可能尚未确定（此时 ClientSize 还是默认值），
            // 用 width <= 0 判断会得到错误布局，所以退回到窗体宽度。
            int barW = _topBar.Width;
            if (barW <= 0) barW = ClientSize.Width;
            if (barW <= 0) return;

            int right = barW - 24;      // 右侧留白，避免按钮贴边被裁

            // 按钮在顶栏内垂直居中，权限标签放在按钮正下方
            const int contentH = 34;    // 按钮高
            int adminH = _lblAdmin == null ? 16
                : TextRenderer.MeasureText(_lblAdmin.Text, _lblAdmin.Font).Height;
            int blockH = contentH + 2 + adminH;
            int top = Math.Max(6, (_topBar.Height - blockH) / 2);

            // 从左往右算会累积误差，改为从右往左定位最右侧按钮，其余依次左移
            int x = right - _btnElevate.Width;
            _btnElevate.Left = x;
            _btnElevate.Top = top;

            x -= _btnCancel.Width + 10;
            _btnCancel.Left = x;
            _btnCancel.Top = top;

            x -= _btnFix.Width + 10;
            _btnFix.Left = x;
            _btnFix.Top = top;

            x -= _btnScan.Width + 10;
            _btnScan.Left = x;
            _btnScan.Top = top;

            _lblAdmin.Left = _btnScan.Left;
            _lblAdmin.Top = top + contentH + 2;
        }

        private static Button MakeButton(string text, int x, Color color)
        {
            var b = new Button
            {
                Text = text,
                Width = 96,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = color,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Location = new Point(x, 22)
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private static DataGridViewTextBoxColumn MakeColumn(string header, int width)
        {
            var c = new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                Width = width,
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            return c;
        }

        // ================================================================= 模块列表绘制

        private void RefreshModuleList()
        {
            _listModules.BeginUpdate();
            _listModules.Items.Clear();
            foreach (var m in _modules)
            {
                var it = new ListViewItem(new[] { "" });
                it.Tag = m;
                _listModules.Items.Add(it);
            }
            _listModules.EndUpdate();
            if (_selectedIndex >= 0 && _selectedIndex < _listModules.Items.Count)
                _listModules.Items[_selectedIndex].Selected = true;
        }

        private void ListModules_DrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var m = e.Item.Tag as ModuleEntry;
            if (m == null) return;

            bool selected = (e.ItemState & ListViewItemStates.Selected) != 0;
            var bounds = new Rectangle(0, e.Bounds.Top, _listModules.ClientSize.Width, e.Bounds.Height);

            using (var bg = new SolidBrush(selected ? Color.FromArgb(44, 62, 92) : BgPanel))
                e.Graphics.FillRectangle(bg, bounds);

            if (selected)
            {
                using (var bar = new SolidBrush(Accent))
                    e.Graphics.FillRectangle(bar, new Rectangle(0, bounds.Top + 6, 3, bounds.Height - 12));
            }

            using (var bTitle = new SolidBrush(FgMain))
            using (var bSub = new SolidBrush(FgDim))
            {
                // 两行文字在行内垂直居中后上下排布，间距固定 2px。
                int blockH = _rowTitleH + 2 + _rowSubH;
                int y0 = bounds.Top + Math.Max(2, (bounds.Height - blockH) / 2);

                // 右侧留给状态圆点（直径 10）与边距，文字区宽度要扣掉这部分
                int textW = Math.Max(10, bounds.Width - 46);
                var titleRect = new Rectangle(16, y0, textW, _rowTitleH);
                var subRect = new Rectangle(16, y0 + _rowTitleH + 2, textW, _rowSubH);

                TextRenderer.DrawText(e.Graphics, m.Title, _rowTitleFont, titleRect, FgMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.EndEllipsis);

                var sub = m.Result == null ? m.Subtitle : m.Result.Summary;
                TextRenderer.DrawText(e.Graphics, sub, _rowSubFont, subRect, FgDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.EndEllipsis);
            }

            // 右侧状态圆点
            if (m.Result != null)
            {
                Color dot;
                if (m.Result.MissingCount > 0) dot = AccentRed;
                else if (m.Result.OutdatedCount > 0) dot = AccentAmber;
                else if (m.Result.UnknownCount == m.Result.Items.Count) dot = FgDim;
                else dot = AccentGreen;

                using (var b = new SolidBrush(dot))
                    e.Graphics.FillEllipse(b, new Rectangle(bounds.Right - 26, bounds.Top + bounds.Height / 2 - 5, 10, 10));
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(60, 72, 94)))
                    e.Graphics.FillEllipse(b, new Rectangle(bounds.Right - 26, bounds.Top + bounds.Height / 2 - 5, 10, 10));
            }
        }

        // ================================================================= 详情展示

        private void SelectModule(int index)
        {
            if (index < 0 || index >= _listModules.Items.Count) return;
            _selectedIndex = index;
            _listModules.Items[index].Selected = true;
            _listModules.EnsureVisible(index);
            RefreshDetail();
        }

        private void RefreshDetail()
        {
            // 防御：表格列由 BuildUi 建立。若在窗体尚未完成构建时被间接调用
            // （例如 ClearAllSelections → RefreshSelectionLabel → 全选框赋值 的链路），
            // Rows.Add 会抛「不能向没有列的 DataGridView 添加行」。
            // 这种情况直接跳过重绘，待下一次正常刷新即可。
            if (_grid == null || _grid.IsDisposed || _grid.Columns.Count == 0) return;

            if (_selectedIndex < 0 || _selectedIndex >= _modules.Count) return;
            var m = _modules[_selectedIndex];

            _lblDetailTitle.Text = m.Title;
            _lblDetailSummary.Text = m.Result == null
                ? "尚未检测 — " + m.Subtitle
                : m.Result.Summary + "    （耗时 " + m.Result.Elapsed.TotalSeconds.ToString("0.0") + " 秒）";
            _lblDetailSummary.ForeColor = m.Result == null ? FgDim
                : (m.Result.MissingCount > 0 ? AccentRed : FgDim);

            _grid.Rows.Clear();
            if (m.Result == null)
            {
                RefreshSelectionLabel();
                return;
            }

            // 缺失置顶，其次过旧，然后无法判定，最后正常
            var ordered = new List<CheckItem>(m.Result.Items);
            ordered.Sort((a, b) => Rank(a.Status).CompareTo(Rank(b.Status)));

            _suppressCheckEvents = true;
            try
            {
                foreach (var item in ordered)
                {
                    int i = _grid.Rows.Add(item.Selected, StatusText(item.Status), item.Name, item.Detail);
                    var row = _grid.Rows[i];
                    row.Tag = item;
                    // 不可修复的项：格里画灰、禁用勾选
                    if (!item.Selectable)
                    {
                        row.Cells[0].ReadOnly = true;
                        row.Cells[0].Style.ForeColor = Color.FromArgb(70, 82, 102);
                        row.DefaultCellStyle.ForeColor = FgDim;
                    }
                }
            }
            finally
            {
                _suppressCheckEvents = false;
            }
            RefreshSelectionLabel();
        }

        // =================== 逐项勾选 ===================

        /// <summary>正在以代码方式刷新复选框时，抑制 CellValueChanged 回写。</summary>
        private bool _suppressCheckEvents;

        /// <summary>以代码方式设置"全选"框时，抑制其 CheckedChanged 递归。</summary>
        private bool _suppressSelectAll;

        private void Grid_CellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
        {
            // 只有"可修复"的行允许编辑复选框
            if (e.ColumnIndex == 0)
            {
                var item = _grid.Rows[e.RowIndex].Tag as CheckItem;
                if (item == null || !item.Selectable) e.Cancel = true;
            }
        }

        private void Grid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_suppressCheckEvents) return;
            if (e.RowIndex < 0 || e.ColumnIndex != 0) return;

            var row = _grid.Rows[e.RowIndex];
            var item = row.Tag as CheckItem;
            if (item == null) return;

            bool want = false;
            var v = row.Cells[0].Value;
            if (v is bool) want = (bool)v;
            else if (v != null) want = v.ToString() == "True";

            // 双保险：不可修复的项即使被程序改动也强制回落
            if (want && !item.Selectable)
            {
                _suppressCheckEvents = true;
                try { row.Cells[0].Value = false; }
                finally { _suppressCheckEvents = false; }
                Log.Warn("「" + item.Name + "」不可自动修复，已取消勾选");
                return;
            }

            item.Selected = want;
            RefreshSelectionLabel();
            UpdateFixButton();
        }

        /// <summary>
        /// 清空**所有模块**的勾选。
        /// 因为"一键修复"是全局作用域（会修复所有模块里被勾选的项），
        /// 只提供一个"本页全选"会让用户误以为修复也只作用于本页，
        /// 所以必须同时给出一个明确的全局清空入口。
        /// </summary>
        private void ClearAllSelections()
        {
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items) it.Selected = false;
            }
            RefreshDetail();       // 会重绘当前页的复选框
            RefreshSelectionLabel();
            UpdateFixButton();
            // 本页全选框也要跟着复位
            if (_chkSelectAll != null && _chkSelectAll.Checked)
            {
                _suppressSelectAll = true;
                try { _chkSelectAll.Checked = false; }
                finally { _suppressSelectAll = false; }
            }
            Log.Info("已清空全部勾选");
        }

        /// <summary>把当前模块里所有"可修复"项设为选中/取消。</summary>
        private void SetAllSelectable(bool selected)
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                var item = _grid.Rows[i].Tag as CheckItem;
                if (item == null || !item.Selectable) continue;
                item.Selected = selected;
            }
            _suppressCheckEvents = true;
            try
            {
                for (int i = 0; i < _grid.Rows.Count; i++)
                {
                    var item = _grid.Rows[i].Tag as CheckItem;
                    if (item == null || !item.Selectable) continue;
                    _grid.Rows[i].Cells[0].Value = selected;
                }
            }
            finally { _suppressCheckEvents = false; }

            RefreshSelectionLabel();
            UpdateFixButton();
        }

        /// <summary>
        /// 检测刚完成时按用户开关决定默认勾选：
        ///   开启（默认）→ 自动勾选所有"缺失"项（不含"可更新"，避免擅自升级驱动）
        ///   关闭        → 全部不勾，由用户自己挑
        /// "无法判定"无论开关如何都不勾。
        /// </summary>
        private void ApplyAutoSelection()
        {
            bool auto = _chkAutoSelect == null || _chkAutoSelect.Checked;
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                {
                    if (!it.Selectable) { it.Selected = false; continue; }
                    it.Selected = auto && it.Status == CheckStatus.Missing;
                }
            }
        }

        /// <summary>刷新"已选 N 项 / 可修 M 项"标签与全选框的三态外观。</summary>
        private void RefreshSelectionLabel()
        {
            int selectedTotal = 0, selectableTotal = 0, selectedHere = 0, selectableHere = 0;

            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                {
                    if (!it.Selectable) continue;
                    selectableTotal++;
                    if (it.Selected) selectedTotal++;
                    if (_modules.IndexOf(m) == _selectedIndex)
                    {
                        selectableHere++;
                        if (it.Selected) selectedHere++;
                    }
                }
            }

            if (_selectedIndex >= 0 && _selectedIndex < _modules.Count
                && _modules[_selectedIndex].Result != null)
            {
                _lblSelection.Text = string.Format("本页已选 {0}/{1}    全部已选 {2}/{3}",
                    selectedHere, selectableHere, selectedTotal, selectableTotal);
            }
            else
            {
                _lblSelection.Text = string.Format("全部已选 {0}/{1}", selectedTotal, selectableTotal);
            }
            _lblSelection.ForeColor = selectedTotal > 0 ? AccentGreen : FgDim;

            // 全选框外观：以代码改动时用抑制标志防止递归
            if (_chkSelectAll != null)
            {
                _chkSelectAll.Enabled = selectableHere > 0;
                bool all = selectableHere > 0 && selectedHere == selectableHere;
                if (_chkSelectAll.Checked != all)
                {
                    _suppressSelectAll = true;
                    try { _chkSelectAll.Checked = all; }
                    finally { _suppressSelectAll = false; }
                }
            }
        }

        private static int Rank(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Missing: return 0;
                case CheckStatus.Outdated: return 1;
                case CheckStatus.Unknown: return 2;
                default: return 3;
            }
        }

        private static string StatusText(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Missing: return "缺失";
                case CheckStatus.Outdated: return "可更新";
                case CheckStatus.Unknown: return "无法判定";
                default: return "正常";
            }
        }

        /// <summary>
        /// 自绘复选框。
        /// 原因：DataGridViewCheckBoxColumn 用系统主题绘制（白底 + 深色勾），
        /// 在深色表格背景上对比度极低，用户几乎看不见 —— 用户的截图证实了这一点。
        /// 这里用 GDI+ 直接画：可勾选画方框，已勾选填充强调色并画对勾，
        /// 不可勾选画灰色禁用框。视觉完全可控，不依赖系统主题。
        /// </summary>
        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
            if (e.Graphics == null) return;

            var item = _grid.Rows[e.RowIndex].Tag as CheckItem;
            if (item == null) return;

            e.PaintBackground(e.CellBounds, true);

            bool selectable = item.Selectable;
            bool isChecked = item.Selected;

            // 方框尺寸固定 16x16，在单元格内居中
            const int boxSize = 16;
            int cx = e.CellBounds.Left + (e.CellBounds.Width - boxSize) / 2;
            int cy = e.CellBounds.Top + (e.CellBounds.Height - boxSize) / 2;
            var box = new Rectangle(cx, cy, boxSize, boxSize);

            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            if (!selectable)
            {
                // 禁用：灰色空心框
                using (var pen = new Pen(Color.FromArgb(72, 86, 108), 1f))
                    g.DrawRectangle(pen, box);
                e.Handled = true;
                return;
            }

            if (isChecked)
            {
                // 选中：填充强调色 + 白色对勾
                using (var brush = new SolidBrush(Accent))
                    g.FillRectangle(brush, box);
                using (var pen = new Pen(Color.White, 2f))
                {
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    g.DrawLines(pen, new[]
                    {
                        new Point(box.Left + 4, box.Top + 8),
                        new Point(box.Left + 7, box.Top + 11),
                        new Point(box.Left + 12, box.Top + 5)
                    });
                }
            }
            else
            {
                // 未选中：浅色描边空心框
                using (var brush = new SolidBrush(Color.FromArgb(40, 52, 72)))
                    g.FillRectangle(brush, box);
                using (var pen = new Pen(Color.FromArgb(130, 148, 176), 1.4f))
                    g.DrawRectangle(pen, box);
            }

            e.Handled = true;
        }

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
            var row = _grid.Rows[e.RowIndex];
            var item = row.Tag as CheckItem;
            if (item == null) return;
            switch (item.Status)
            {
                case CheckStatus.Missing: e.CellStyle.ForeColor = AccentRed; e.CellStyle.Font = new Font(Font, FontStyle.Bold); break;
                case CheckStatus.Outdated: e.CellStyle.ForeColor = AccentAmber; break;
                case CheckStatus.Unknown: e.CellStyle.ForeColor = FgDim; break;
                default: e.CellStyle.ForeColor = AccentGreen; break;
            }
        }

        // ================================================================= 日志

        private void HookLog()
        {
            Log.Written += entry =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)(() => AppendLog(entry)));
                }
                catch (InvalidOperationException) { /* 窗体正在关闭 */ }
            };
        }

        private void AppendLog(LogEntry e)
        {
            if (_logBox.IsDisposed) return;
            Color c;
            switch (e.Level)
            {
                case LogLevel.Ok: c = AccentGreen; break;
                case LogLevel.Warn: c = AccentAmber; break;
                case LogLevel.Error: c = AccentRed; break;
                case LogLevel.Step: c = Accent; break;
                default: c = FgDim; break;
            }
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = Color.FromArgb(110, 122, 142);
            _logBox.AppendText(e.Time.ToString("HH:mm:ss") + "  ");
            _logBox.SelectionColor = c;
            _logBox.AppendText(e.Text + Environment.NewLine);
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }

        // ================================================================= 检测

        private void BeginScan()
        {
            if (_busy) return;
            SetBusy(true, "正在检测…");

            // 重置结果
            foreach (var m in _modules) m.Result = null;
            RefreshModuleList();
            RefreshDetail();

            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            Task.Factory.StartNew(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    RunAllDetections(token);
                }
                catch (Exception ex)
                {
                    Log.Error("检测过程异常：" + ex);
                }
                finally
                {
                    sw.Stop();
                    var totalMissing = 0;
                    foreach (var m in _modules)
                        if (m.Result != null) totalMissing += m.Result.MissingCount;

                    SafeUi(() =>
                    {
                        ApplyAutoSelection();
                        RefreshModuleList();
                        RefreshDetail();
                        RefreshSelectionLabel();
                        SetBusy(false, totalMissing > 0
                            ? string.Format("检测完成：共 {0} 项需要修复，已按设置自动勾选", totalMissing)
                            : "检测完成：未发现需要修复的项目");
                        UpdateFixButton();
                    });
                    Log.Step("检测总耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                }
            }, token);
        }

        private void RunAllDetections(CancellationToken token)
        {
            var steps = new List<KeyValuePair<string, Func<ModuleResult>>>
            {
                new KeyValuePair<string, Func<ModuleResult>>(VCRuntimeModule.Id, () => Wrap(VCRuntimeModule.Id, VCRuntimeModule.Detect())),
                new KeyValuePair<string, Func<ModuleResult>>(DotNetModule.Id, () => Wrap(DotNetModule.Id, DotNetModule.Detect())),
                new KeyValuePair<string, Func<ModuleResult>>(SystemFileModule.Id, () => Wrap(SystemFileModule.Id, SystemFileModule.Detect())),
                new KeyValuePair<string, Func<ModuleResult>>(GameComponentModule.Id, () => Wrap(GameComponentModule.Id, GameComponentModule.Detect())),
                new KeyValuePair<string, Func<ModuleResult>>(SystemDllModule.Id, () => Wrap(SystemDllModule.Id, SystemDllModule.Detect())),
                new KeyValuePair<string, Func<ModuleResult>>(DriverModule.Id, () =>
                {
                    string err;
                    var items = DriverModule.Detect(out err);
                    var mr = new ModuleResult { ModuleId = DriverModule.Id, Items = items, Error = err };
                    return mr;
                }),
            };

            foreach (var step in steps)
            {
                if (token.IsCancellationRequested) return;
                var entry = _modules.Find(x => x.Id == step.Key);
                if (entry == null) continue;

                SafeUi(() =>
                {
                    _selectedIndex = _modules.IndexOf(entry);
                    RefreshDetail();
                });

                Log.Step("检测：" + entry.Title);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ModuleResult res;
                try
                {
                    res = step.Value();
                }
                catch (Exception ex)
                {
                    res = new ModuleResult { ModuleId = step.Key, Error = ex.Message };
                }
                sw.Stop();
                res.Elapsed = sw.Elapsed;

                if (!string.IsNullOrEmpty(res.Error)) Log.Warn(entry.Title + "：" + res.Error);
                else Log.Info(entry.Title + " → " + res.Summary);

                entry.Result = res;
                SafeUi(RefreshModuleList);
                if (_selectedIndex == _modules.IndexOf(entry))
                    SafeUi(RefreshDetail);
            }
        }

        private static ModuleResult Wrap(string id, List<CheckItem> items)
        {
            return new ModuleResult { ModuleId = id, Items = items };
        }

        // ================================================================= 修复

        private void BeginFix()
        {
            if (_busy) return;

            // 只修复用户在逐项面板中勾选的项
            var targets = new List<CheckItem>();
            int fixableButUnselected = 0;
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                {
                    if (it.Selected && it.Selectable) targets.Add(it);
                    else if (it.Selectable) fixableButUnselected++;
                }
            }
            if (targets.Count == 0)
            {
                var hint = fixableButUnselected > 0
                    ? "当前没有勾选任何项目。" + Environment.NewLine + Environment.NewLine +
                      "有 " + fixableButUnselected + " 项可修复但未勾选，请在右侧列表中勾选后再修复。"
                    : "没有需要修复的项目。";
                MessageBox.Show(this, hint, "RunMedic", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool needElevate = false;
            foreach (var t in targets)
            {
                if (!string.IsNullOrEmpty(t.FixCommand)) { needElevate = true; break; }
                // 下载型修复（运行库/游戏组件安装包）的壳普遍要求管理员权限，
                // 非提权进程连解包都会失败，所以同样需要提权。
                if (t.DownloadUrls != null && t.DownloadUrls.Count > 0) { needElevate = true; break; }
            }

            if (needElevate && !Win32.IsElevated())
            {
                var r = MessageBox.Show(this,
                    "本次修复包含系统文件、驱动或运行库安装操作，需要管理员权限。" + Environment.NewLine + Environment.NewLine +
                    "是否以管理员身份重新启动 RunMedic？",
                    "需要提权", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r == DialogResult.Yes) RestartElevated();
                return;
            }

            // 确认 + 还原点：按模块分组列出即将修复的清单
            var list = new System.Text.StringBuilder();
            var byModule = new List<string>();
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                var names = new List<string>();
                foreach (var t in targets)
                    if (t.ModuleId == m.Id) names.Add(t.Name);
                if (names.Count == 0) continue;

                var head = "  [" + m.Title + "] " + names.Count + " 项";
                list.AppendLine(head);
                int shown = 0;
                foreach (var n in names)
                {
                    if (shown >= 4)
                    {
                        list.AppendLine("      … 及另外 " + (names.Count - 4) + " 项");
                        break;
                    }
                    list.AppendLine("      · " + n);
                    shown++;
                }
                byModule.Add(m.Title);
            }

            var msg = string.Format(
                "即将修复 {0} 项：" + Environment.NewLine + Environment.NewLine +
                "{1}" + Environment.NewLine +
                "· 所有安装包均从厂商官方地址下载" + Environment.NewLine +
                "· 下载后先做 Authenticode 签名校验，校验失败一律不执行" + Environment.NewLine +
                "· 不会覆盖系统目录中的 DLL 文件" + Environment.NewLine + Environment.NewLine +
                "建议先创建系统还原点。是否创建后继续？",
                targets.Count, list.ToString());
            var confirm = MessageBox.Show(this, msg, "确认修复",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (confirm == DialogResult.Cancel) return;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            var engine = new RepairEngine(s => SafeUi(() => _lblStatus.Text = s));

            SetBusy(true, "正在修复…");
            Task.Factory.StartNew(() =>
            {
                try
                {
                    if (confirm == DialogResult.Yes)
                    {
                        SafeUi(() => _lblStatus.Text = "正在创建系统还原点…");
                        RepairEngine.TryCreateRestorePoint("RunMedic 修复前自动还原点");
                    }

                    var results = engine.RepairBatch(targets, token);
                    int ok = 0, fail = 0, reboot = 0;
                    foreach (var r in results)
                    {
                        if (r.Outcome == RepairOutcome.Success) ok++;
                        else if (r.Outcome == RepairOutcome.NeedsReboot) { ok++; reboot++; }
                        else if (r.Outcome == RepairOutcome.Failed) fail++;
                    }
                    Log.Step(string.Format("修复结束：成功 {0}，失败 {1}，需重启 {2}", ok, fail, reboot));

                    SafeUi(() =>
                    {
                        SetBusy(false, string.Format("修复结束：成功 {0}，失败 {1}", ok, fail));
                        if (reboot > 0)
                        {
                            var rr = MessageBox.Show(this,
                                "部分修复需要重启才能生效。现在重启吗？",
                                "需要重启", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                            if (rr == DialogResult.Yes) RestartElevatedShutdown();
                        }
                        MessageBox.Show(this,
                            string.Format("修复完成。{0}成功 {1} 项，失败 {2} 项。{0}{0}建议重新检测以确认结果。",
                                Environment.NewLine, ok, fail),
                            "RunMedic", MessageBoxButtons.OK,
                            fail > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                        BeginScan();
                    });
                }
                catch (Exception ex)
                {
                    Log.Error("修复过程异常：" + ex);
                    SafeUi(() => SetBusy(false, "修复异常终止"));
                }
            }, token);
        }

        private void CancelWork()
        {
            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            Log.Warn("用户请求取消，正在等待当前步骤结束…");
            _lblStatus.Text = "正在取消…";
        }

        // ================================================================= 状态与工具

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            _btnScan.Enabled = !busy;
            _btnFix.Enabled = !busy && HasSelectedFixable();
            _btnCancel.Enabled = busy;
            _progress.Visible = busy;
            _lblStatus.Text = status;
            Cursor = busy ? Cursors.AppStarting : Cursors.Default;
        }

        /// <summary>是否存在"已勾选且可修复"的项目。</summary>
        private bool HasSelectedFixable()
        {
            foreach (var m in _modules)
            {
                if (m.Result == null) continue;
                foreach (var it in m.Result.Items)
                    if (it.Selected && it.Selectable) return true;
            }
            return false;
        }

        /// <summary>刷新"一键修复"按钮可用性（勾选变化时调用）。</summary>
        private void UpdateFixButton()
        {
            if (_btnFix == null) return;
            _btnFix.Enabled = !_busy && HasSelectedFixable();
        }

        private void SafeUi(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch (InvalidOperationException) { }   // 含 ObjectDisposedException
        }

        private void RestartElevated()
        {
            try
            {
                var exe = Application.ExecutablePath;
                var psi = new System.Diagnostics.ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(psi);
                Close();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "提权被取消，继续保持普通权限运行。", "RunMedic",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法重启：" + ex.Message, "RunMedic",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RestartElevatedShutdown()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("shutdown", "/r /t 30 /c \"RunMedic：驱动/运行库修复需要重启\"")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法安排重启：" + ex.Message, "RunMedic",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy)
            {
                var r = MessageBox.Show(this,
                    "还有任务在运行，确定要退出吗？" + Environment.NewLine +
                    "（正在执行的 DISM/SFC 不会被中断，但界面会关闭）",
                    "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.No) { e.Cancel = true; return; }
            }
            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            base.OnFormClosing(e);
        }
    }
}
