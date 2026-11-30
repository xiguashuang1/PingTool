using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PingTool
{
    /// <summary>
    /// 简易图形界面：选文件 / 粘贴列表 → 开始检测 → 表格实时显示 → 导出 / 回写原表。
    /// 所有耗时操作都在后台线程执行，界面不卡死。
    /// 布局用 TableLayoutPanel，由布局引擎分配空间，不会出现文字压住输入框。
    /// </summary>
    public class GuiMainForm : Form
    {
        private TextBox _txtFile;
        private Button _btnPickFile;
        private Button _btnPaste;
        private ComboBox _cboSheet;
        private TextBox _txtCol;
        private NumericUpDown _numCount;
        private NumericUpDown _numTimeout;
        private NumericUpDown _numConcurrency;
        private TextBox _txtPorts;
        private CheckBox _chkFallback;
        private CheckBox _chkWriteBack;
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnExport;
        private DataGridView _grid;
        private Label _lblStatus;
        private ProgressBar _progress;
        private Label _lblSummary;

        private readonly ConcurrentQueue<ProbeResultRow> _pending = new ConcurrentQueue<ProbeResultRow>();
        private readonly List<ProbeResultRow> _allRows = new List<ProbeResultRow>();
        private readonly List<string> _remarks = new List<string>();
        private System.Windows.Forms.Timer _timer;
        private CancellationTokenSource _cts;
        private Thread _worker;
        private volatile bool _running;
        private string _currentFile;
        private int _detectedColumn = -1;
        private int _lastTargetCount = 0;
        private volatile int _doneCount;
        private volatile bool _runDone;
        private bool _concurrencyManual;
        private string _lastPasteText = "";

        // ---- 网段扫描 ----
        private TextBox _txtScanRange;
        private NumericUpDown _numScanCount;
        private NumericUpDown _numScanTimeout;
        private NumericUpDown _numScanConcurrency;
        private Button _btnScanStart;
        private Button _btnScanStop;
        private Button _btnScanExport;
        private DataGridView _gridScan;
        private Label _lblScanSummary;
        private readonly ConcurrentQueue<ProbeResultRow> _scanPending = new ConcurrentQueue<ProbeResultRow>();
        private readonly List<ProbeResultRow> _scanLive = new List<ProbeResultRow>();
        private CancellationTokenSource _scanCts;
        private Thread _scanWorker;
        private volatile bool _scanRunning;
        private volatile bool _scanDone;
        private volatile int _scanDoneCount;
        private bool _scanConcurrencyManual;
        private int _scanTotal;

        // ---- ARP 发现 ----
        private TextBox _txtArpRange;
        private NumericUpDown _numArpConcurrency;
        private Button _btnArpStart;
        private Button _btnArpExport;
        private DataGridView _gridArp;
        private Label _lblArpSummary;
        private List<ArpEntry> _arpResults = new List<ArpEntry>();
        private volatile bool _arpRunning;
        private volatile bool _arpDone;
        private readonly object _arpLock = new object();
        private volatile bool _sniffDone;
        private string _sniffLog = "";
        private SniffResult _sniffResult;

        // ---- 全局网卡选择（所有页签共用）----
        private ComboBox _cboAdapter;
        private List<string> _adapterNames = new List<string>();

        // ---- 单 IP 测试 ----
        private TextBox _txtSingleIp;
        private NumericUpDown _numSingleCount;
        private NumericUpDown _numSingleTimeout;
        private Button _btnSingleStart;
        private Button _btnSingleStop;
        private Button _btnSingleTrace;
        private NumericUpDown _numTraceHops;
        private DataGridView _gridTrace;
        private Thread _traceWorker;
        private volatile bool _traceRunning;
        private volatile bool _traceDone;
        private TraceResult _traceResult;
        private readonly object _traceLock = new object();
        private DataGridView _gridSingle;
        private Label _lblSingleSummary;
        private Label _lblTraceSummary;
        private CancellationTokenSource _singleCts;
        private Thread _singleWorker;
        private volatile bool _singleRunning;
        private volatile bool _singleDone;
        private volatile int _singleTotal;
        private int _singleOk;
        private int _singleFail;
        private List<ProbeResultRow> _singleRows = new List<ProbeResultRow>();
        private readonly object _singleLock = new object();

        // ---- 网卡配置 ----
        private ComboBox _cboNic;
        private Button _btnNicRefresh;
        private Button _btnNicElevate;
        private Label _lblNicPerm;
        private TextBox _txtNicInfo;
        private RadioButton _rdoNicStatic;
        private RadioButton _rdoNicDhcp;
        private TextBox _txtNicIp;
        private TextBox _txtNicMask;
        private TextBox _txtNicGw;
        private TextBox _txtNicDns;
        private CheckBox _chkNicDnsDhcp;
        private ComboBox _cboNicIp;
        private Button _btnNicAddIp;
        private Button _btnNicDelIp;
        private Button _btnNicApply;
        private Button _btnNicRestore;
        private Label _lblNicMsg;

        // ---- 被动嗅探 ----
        private Label _lblSniffNic;
        private NumericUpDown _numSniffSeconds;
        private Button _btnSniffStart;
        private Button _btnSniffExport;
        private DataGridView _gridSniff;
        private Label _lblSniffSummary;
        private List<SniffFlow> _sniffResults = new List<SniffFlow>();

        public GuiMainForm()
        {
            BuildUi();
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 150;
            _timer.Tick += OnTimerTick;
            _timer.Start();

            try { LoadNicList(); } catch { }
        }

        // ------------------------------------------------------------------
        // 界面
        // ------------------------------------------------------------------
        private void BuildUi()
        {
            Text = "Ping 批量检测工具";
            ClientSize = new Size(1000, 640);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(840, 520);
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(12, 10, 12, 8),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // 0 页签
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));    // 1 状态行

            var tabs = new TabControl { Dock = DockStyle.Fill };
            root.Controls.Add(tabs, 0, 0);

            // ===== 页签：单 IP 测试 =====
            var pageSingle = MakePage(5);
            pageSingle.RowStyles[3] = new RowStyle(SizeType.Absolute, 215);   // 连通性结果表（固定小）
            pageSingle.RowStyles[4] = new RowStyle(SizeType.Percent, 100F);   // 路由追踪结果表（占剩余）

            var rowSingle = MakeRow(4);
            rowSingle.Controls.Add(MakeLabel("IP 地址："), 0, 0);
            _txtSingleIp = new TextBox { Width = 220, Margin = new Padding(3, 3, 12, 3), Anchor = AnchorStyles.Left };
            rowSingle.Controls.Add(_txtSingleIp, 1, 0);
            Label fmtHint = MakeLabel("格式：192.168.1.10 或 www.baidu.com（多个地址用逗号分隔）");
            fmtHint.ForeColor = Color.Gray;
            rowSingle.Controls.Add(fmtHint, 2, 0);
            rowSingle.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100F);
            pageSingle.Controls.Add(rowSingle, 0, 0);

            var grpSingle = new GroupBox { Text = "测试参数", Dock = DockStyle.Fill, Height = 62, Padding = new Padding(8, 4, 8, 4) };
            var g1 = MakeRow(6);
            g1.Controls.Add(MakeLabel("发包次数："), 0, 0);
            _numSingleCount = MakeNumber(4, 1, 100);
            g1.Controls.Add(_numSingleCount, 1, 0);
            g1.Controls.Add(MakeLabel("超时(ms)："), 2, 0);
            _numSingleTimeout = MakeNumber(1000, 1, 60000);
            g1.Controls.Add(_numSingleTimeout, 3, 0);
            g1.Controls.Add(MakeLabel("路由追踪跳数："), 4, 0);
            _numTraceHops = MakeNumber(20, 1, 64);
            g1.Controls.Add(_numTraceHops, 5, 0);
            grpSingle.Controls.Add(g1);
            pageSingle.Controls.Add(grpSingle, 0, 1);

            var rowSingleBtn = MakeRow(6);
            _btnSingleStart = MakeButton("开始测试");
            _btnSingleStart.Click += OnSingleStart;
            rowSingleBtn.Controls.Add(_btnSingleStart, 0, 0);
            _btnSingleStop = MakeButton("停止");
            _btnSingleStop.Enabled = false;
            _btnSingleStop.Click += OnSingleStop;
            rowSingleBtn.Controls.Add(_btnSingleStop, 1, 0);
            _btnSingleTrace = MakeButton("路由追踪");
            _btnSingleTrace.Click += OnSingleTrace;
            rowSingleBtn.Controls.Add(_btnSingleTrace, 2, 0);
            rowSingleBtn.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100F);   // 弹性留白，把汇总推到最右
            _lblSingleSummary = MakeSummaryLabel();
            rowSingleBtn.Controls.Add(_lblSingleSummary, 4, 0);
            _lblTraceSummary = MakeSummaryLabel();
            rowSingleBtn.Controls.Add(_lblTraceSummary, 5, 0);
            pageSingle.Controls.Add(rowSingleBtn, 0, 2);

            _gridSingle = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4)
            };
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", Name = "C1", Width = 70 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "IP地址", Name = "C2", Width = 170 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "结果", Name = "C3", Width = 110 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "最小(ms)", Name = "C4", Width = 90 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "平均(ms)", Name = "C5", Width = 95 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "最大(ms)", Name = "C6", Width = 90 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "丢包(%)", Name = "C7", Width = 85 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "耗时(ms)", Name = "C7b", Width = 90 });
            _gridSingle.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "备注", Name = "C8", Width = 220 });
            _gridSingle.Columns["C8"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            StyleGrid(_gridSingle);
            var grpSingleResult = MakeGroup("连通性测试", _gridSingle, 215);
            pageSingle.Controls.Add(grpSingleResult, 0, 3);

            // 路由追踪结果表格（先建表格，再包进分组框）
            _gridTrace = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            _gridTrace.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "跃点", Name = "D1", Width = 70 });
            _gridTrace.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "节点IP", Name = "D2", Width = 180 });
            _gridTrace.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "延迟(ms)", Name = "D3", Width = 100 });
            _gridTrace.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明", Name = "D4", Width = 300 });
            _gridTrace.Columns["D4"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            StyleGrid(_gridTrace);
            var grpTrace = MakeGroup("路由追踪", _gridTrace, 999);
            pageSingle.Controls.Add(grpTrace, 0, 4);

            tabs.TabPages.Add(MakeTabPage("单IP测试", pageSingle));

            // ===== 页签一：批量检测 =====
            var pageDetect = MakePage(5);
            tabs.TabPages.Add(MakeTabPage("批量检测", pageDetect));

            // ---------- 第 1 行：文件 ----------
            var rowFile = MakeRow(4);
            rowFile.Controls.Add(MakeLabel("IP 列表文件："), 0, 0);
            _txtFile = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, Margin = new Padding(3, 3, 8, 3) };
            rowFile.Controls.Add(_txtFile, 1, 0);
            _btnPickFile = MakeButton("选择文件…");
            _btnPickFile.Click += OnPickFile;
            rowFile.Controls.Add(_btnPickFile, 2, 0);
            _btnPaste = MakeButton("粘贴列表…");
            _btnPaste.Click += OnPaste;
            rowFile.Controls.Add(_btnPaste, 3, 0);
            rowFile.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100F);
            pageDetect.Controls.Add(rowFile, 0, 0);

            // ---------- 第 2 行：工作表 / 列号 ----------
            var rowSheet = MakeRow(5);
            rowSheet.Controls.Add(MakeLabel("工作表："), 0, 0);
            _cboSheet = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 12, 3) };
            _cboSheet.SelectedIndexChanged += OnSheetChanged;
            rowSheet.Controls.Add(_cboSheet, 1, 0);
            rowSheet.Controls.Add(MakeLabel("列号："), 2, 0);
            _txtCol = new TextBox { Width = 64, Margin = new Padding(3, 3, 12, 3), Anchor = AnchorStyles.Left };
            rowSheet.Controls.Add(_txtCol, 3, 0);
            Label tip = MakeLabel("留空 = 自动识别 IP 列（支持多列）");
            tip.ForeColor = Color.Gray;
            rowSheet.Controls.Add(tip, 4, 0);
            rowSheet.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100F);
            pageDetect.Controls.Add(rowSheet, 0, 1);

            // ---------- 第 3 行：探测参数 ----------
            var grp = new GroupBox { Text = "探测参数", Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4) };
            var gp = MakeRow(10);
            gp.Controls.Add(MakeLabel("发包次数："), 0, 0);
            _numCount = MakeNumber(4, 1, 100);
            gp.Controls.Add(_numCount, 1, 0);
            gp.Controls.Add(MakeLabel("超时(ms)："), 2, 0);
            _numTimeout = MakeNumber(1000, 1, 60000);
            gp.Controls.Add(_numTimeout, 3, 0);
            gp.Controls.Add(MakeLabel("并发数："), 4, 0);
            _numConcurrency = MakeNumber(50, 1, 500);
            _numConcurrency.ValueChanged += delegate { _concurrencyManual = true; };
            gp.Controls.Add(_numConcurrency, 5, 0);
            gp.Controls.Add(MakeLabel("TCP端口："), 6, 0);
            _txtPorts = new TextBox { Width = 96, Margin = new Padding(3, 3, 12, 3), Anchor = AnchorStyles.Left };
            gp.Controls.Add(_txtPorts, 7, 0);
            _chkFallback = new CheckBox { Text = "ICMP 失败回退 TCP", AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
            gp.Controls.Add(_chkFallback, 8, 0);
            gp.ColumnStyles[9] = new ColumnStyle(SizeType.Percent, 100F);
            grp.Controls.Add(gp);
            pageDetect.Controls.Add(grp, 0, 2);

            // ---------- 第 4 行：按钮 ----------
            var rowBtn = MakeRow(5);
            _btnStart = MakeButton("开始检测");
            _btnStart.Click += OnStart;
            rowBtn.Controls.Add(_btnStart, 0, 0);
            _btnStop = MakeButton("停止");
            _btnStop.Enabled = false;
            _btnStop.Click += OnStop;
            rowBtn.Controls.Add(_btnStop, 1, 0);
            _btnExport = MakeButton("导出结果…");
            _btnExport.Enabled = false;
            _btnExport.Click += OnExport;
            rowBtn.Controls.Add(_btnExport, 2, 0);
            _chkWriteBack = new CheckBox { Text = "检测后回写到原表（自动备份）", AutoSize = true, Margin = new Padding(14, 6, 3, 6) };
            rowBtn.Controls.Add(_chkWriteBack, 3, 0);
            _lblSummary = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(6, 7, 3, 6) };
            rowBtn.Controls.Add(_lblSummary, 4, 0);
            rowBtn.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100F);
            pageDetect.Controls.Add(rowBtn, 0, 3);

            // ---------- 第 5 行：结果表格 ----------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4)
            };
            AddColumn("序号", 60);
            AddColumn("IP地址", 150);
            AddColumn("结果", 100);
            AddColumn("最小(ms)", 80);
            AddColumn("平均(ms)", 85);
            AddColumn("最大(ms)", 80);
            AddColumn("丢包(%)", 80);
            AddColumn("备注", 300);
            _grid.Columns["备注"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            StyleGrid(_grid);
            pageDetect.Controls.Add(_grid, 0, 4);

            // ===== 页签二：网段扫描 =====
            var pageScan = MakePage(4);

            var rowRange = MakeRow(3);
            rowRange.Controls.Add(MakeLabel("网段 / IP 段："), 0, 0);
            _txtScanRange = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 8, 3) };
            rowRange.Controls.Add(_txtScanRange, 1, 0);
            Label scanTip = MakeLabel("如 192.168.1.0/24 或 192.168.1.1-50；不写掩码按 /24 处理，多个用逗号分隔");
            scanTip.ForeColor = Color.Gray;
            rowRange.Controls.Add(scanTip, 2, 0);
            rowRange.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100F);
            pageScan.Controls.Add(rowRange, 0, 0);

            var grpScan = new GroupBox { Text = "扫描参数", Dock = DockStyle.Fill, Height = 62, Padding = new Padding(8, 4, 8, 4) };
            var gs = MakeRow(6);
            gs.Controls.Add(MakeLabel("每地址发包："), 0, 0);
            _numScanCount = MakeNumber(1, 1, 10);
            gs.Controls.Add(_numScanCount, 1, 0);
            gs.Controls.Add(MakeLabel("超时(ms)："), 2, 0);
            _numScanTimeout = MakeNumber(1000, 1, 60000);
            gs.Controls.Add(_numScanTimeout, 3, 0);
            gs.Controls.Add(MakeLabel("并发数："), 4, 0);
            _numScanConcurrency = MakeNumber(100, 1, 1000);
            _numScanConcurrency.ValueChanged += delegate { _scanConcurrencyManual = true; };
            gs.Controls.Add(_numScanConcurrency, 5, 0);
            grpScan.Controls.Add(gs);
            pageScan.Controls.Add(grpScan, 0, 1);

            var rowScanBtn = MakeRow(4);
            _btnScanStart = MakeButton("开始扫描");
            _btnScanStart.Click += OnScanStart;
            rowScanBtn.Controls.Add(_btnScanStart, 0, 0);
            _btnScanStop = MakeButton("停止");
            _btnScanStop.Enabled = false;
            _btnScanStop.Click += OnScanStop;
            rowScanBtn.Controls.Add(_btnScanStop, 1, 0);
            _btnScanExport = MakeButton("导出结果…");
            _btnScanExport.Enabled = false;
            _btnScanExport.Click += OnScanExport;
            rowScanBtn.Controls.Add(_btnScanExport, 2, 0);
            _lblScanSummary = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(6, 7, 3, 6) };
            rowScanBtn.Controls.Add(_lblScanSummary, 3, 0);
            rowScanBtn.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100F);
            pageScan.Controls.Add(rowScanBtn, 0, 2);

            _gridScan = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4)
            };
            AddScanColumn("序号", 70);
            AddScanColumn("IP地址", 180);
            AddScanColumn("响应时间(ms)", 110);
            AddScanColumn("状态", 100);
            StyleGrid(_gridScan);
            pageScan.Controls.Add(_gridScan, 0, 3);

            tabs.TabPages.Add(MakeTabPage("网段扫描", pageScan));

            // ===== 页签三：ARP 发现 =====
            var pageArp = MakePage(4);

            var rowArp = MakeRow(3);
            rowArp.Controls.Add(MakeLabel("网段 / IP 段："), 0, 0);
            _txtArpRange = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 8, 3) };
            rowArp.Controls.Add(_txtArpRange, 1, 0);
            Label arpTip = MakeLabel("仅对与本机同一网段的地址有效，如 192.168.1.0/24");
            arpTip.ForeColor = Color.Gray;
            rowArp.Controls.Add(arpTip, 2, 0);
            rowArp.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100F);
            pageArp.Controls.Add(rowArp, 0, 0);

            var grpArp = new GroupBox { Text = "ARP 参数", Dock = DockStyle.Fill, Height = 62, Padding = new Padding(8, 4, 8, 4) };
            var ga = MakeRow(4);
            ga.Controls.Add(MakeLabel("并发数："), 0, 0);
            _numArpConcurrency = MakeNumber(50, 1, 200);
            ga.Controls.Add(_numArpConcurrency, 1, 0);
            ga.Controls.Add(MakeLabel("只扫本机同一网段"), 2, 0);
            grpArp.Controls.Add(ga);
            pageArp.Controls.Add(grpArp, 0, 1);

            var rowArpBtn = MakeRow(4);
            _btnArpStart = MakeButton("开始ARP扫描");
            _btnArpStart.Click += OnArpStart;
            rowArpBtn.Controls.Add(_btnArpStart, 0, 0);
            _btnArpExport = MakeButton("导出结果…");
            _btnArpExport.Enabled = false;
            _btnArpExport.Click += OnArpExport;
            rowArpBtn.Controls.Add(_btnArpExport, 1, 0);
            _lblArpSummary = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(6, 7, 3, 6) };
            rowArpBtn.Controls.Add(_lblArpSummary, 2, 0);
            rowArpBtn.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100F);
            pageArp.Controls.Add(rowArpBtn, 0, 2);

            _gridArp = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4)
            };
            _gridArp.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", Name = "A1", Width = 70 });
            _gridArp.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "IP地址", Name = "A2", Width = 180 });
            _gridArp.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "MAC地址", Name = "A3", Width = 200 });
            _gridArp.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "厂商", Name = "A4", Width = 200 });
            _gridArp.Columns["A4"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            StyleGrid(_gridArp);
            pageArp.Controls.Add(_gridArp, 0, 3);

            tabs.TabPages.Add(MakeTabPage("ARP 发现", pageArp));


            // ===== 页签四：被动嗅探 =====
            var pageSniff = MakePage(3);

            var rowSniff = MakeRow(5);
            rowSniff.Controls.Add(MakeLabel("网卡："), 0, 0);
            _lblSniffNic = MakeLabel("(用顶部状态栏的网卡选择)");
            _lblSniffNic.Margin = new Padding(3, 6, 12, 6);
            rowSniff.Controls.Add(_lblSniffNic, 1, 0);
            rowSniff.Controls.Add(MakeLabel("时长(秒)："), 2, 0);
            _numSniffSeconds = MakeNumber(15, 1, 3600);
            rowSniff.Controls.Add(_numSniffSeconds, 3, 0);
            rowSniff.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100F);
            pageSniff.Controls.Add(rowSniff, 0, 0);

            var rowSniffBtn = MakeRow(4);
            _btnSniffStart = MakeButton("开始监听");
            _btnSniffStart.Click += OnSniffStart;
            rowSniffBtn.Controls.Add(_btnSniffStart, 0, 0);
            _btnSniffExport = MakeButton("导出结果…");
            _btnSniffExport.Enabled = false;
            _btnSniffExport.Click += OnSniffExport;
            rowSniffBtn.Controls.Add(_btnSniffExport, 1, 0);
            _lblSniffSummary = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(6, 7, 3, 6) };
            rowSniffBtn.Controls.Add(_lblSniffSummary, 2, 0);
            rowSniffBtn.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100F);
            pageSniff.Controls.Add(rowSniffBtn, 0, 1);

            _gridSniff = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 4, 0, 4)
            };
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "源MAC", Name = "B1", Width = 160 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "目的MAC", Name = "B2", Width = 160 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "源IP", Name = "B3", Width = 140 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "目的IP", Name = "B4", Width = 140 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "协议", Name = "B5", Width = 90 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "包数", Name = "B6", Width = 70 });
            _gridSniff.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "字节", Name = "B7", Width = 90 });
            _gridSniff.Columns["B7"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            StyleGrid(_gridSniff);
            pageSniff.Controls.Add(_gridSniff, 0, 2);

            tabs.TabPages.Add(MakeTabPage("被动嗅探", pageSniff));

            // ===== 页签：网卡配置 =====
            var pageNic = MakePage(3);
            pageNic.RowStyles[1] = new RowStyle(SizeType.Absolute, 185);   // 当前配置
            pageNic.RowStyles[2] = new RowStyle(SizeType.Percent, 100F);   // 修改配置

            var rowNicTop = MakeRow(6);
            rowNicTop.Controls.Add(MakeLabel("网卡："), 0, 0);
            _cboNic = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            _cboNic.SelectedIndexChanged += delegate { OnNicSelected(); };
            rowNicTop.Controls.Add(_cboNic, 1, 0);
            _btnNicRefresh = MakeButton("刷新");
            _btnNicRefresh.Click += delegate { LoadNicList(); };
            rowNicTop.Controls.Add(_btnNicRefresh, 2, 0);
            _btnNicElevate = MakeButton("以管理员身份运行");
            _btnNicElevate.Click += OnElevateClick;
            rowNicTop.Controls.Add(_btnNicElevate, 3, 0);
            _lblNicPerm = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(10, 7, 3, 6), Anchor = AnchorStyles.Left };
            rowNicTop.Controls.Add(_lblNicPerm, 4, 0);
            rowNicTop.ColumnStyles[5] = new ColumnStyle(SizeType.Percent, 100F);
            pageNic.Controls.Add(rowNicTop, 0, 0);

            // 当前配置
            var grpNicInfo = MakeGroup("当前配置", null, 185);
            _txtNicInfo = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10F),
                Margin = new Padding(0)
            };
            grpNicInfo.Controls.Add(_txtNicInfo);
            pageNic.Controls.Add(grpNicInfo, 0, 1);

            // 修改配置
            var grpNicEdit = MakeGroup("修改配置", null, 999);
            // 修改区内部容器：2 列 5 行（每行一组参数）
            var ge = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                AutoSize = true,
                Margin = new Padding(0)
            };
            ge.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ge.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++) ge.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var geLeft = MakeRow(4);
            geLeft.Controls.Add(MakeLabel("IP："), 0, 0);
            _txtNicIp = new TextBox { Width = 150, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            geLeft.Controls.Add(_txtNicIp, 1, 0);
            geLeft.Controls.Add(MakeLabel("掩码："), 2, 0);
            _txtNicMask = new TextBox { Text = "255.255.255.0", Width = 110, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            geLeft.Controls.Add(_txtNicMask, 3, 0);
            ge.Controls.Add(geLeft, 0, 0);

            var geLeft2 = MakeRow(4);
            geLeft2.Controls.Add(MakeLabel("网关："), 0, 0);
            _txtNicGw = new TextBox { Width = 150, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            geLeft2.Controls.Add(_txtNicGw, 1, 0);
            geLeft2.Controls.Add(MakeLabel("DNS："), 2, 0);
            _txtNicDns = new TextBox { Width = 150, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            geLeft2.Controls.Add(_txtNicDns, 3, 0);
            ge.Controls.Add(geLeft2, 0, 1);

            var geLeft3 = MakeRow(4);
            _rdoNicStatic = new RadioButton { Text = "静态IP", AutoSize = true, Margin = new Padding(3, 7, 10, 6), Anchor = AnchorStyles.Left };
            geLeft3.Controls.Add(_rdoNicStatic, 0, 0);
            _rdoNicDhcp = new RadioButton { Text = "自动获取(DHCP)", AutoSize = true, Margin = new Padding(3, 7, 14, 6), Anchor = AnchorStyles.Left };
            geLeft3.Controls.Add(_rdoNicDhcp, 1, 0);
            _chkNicDnsDhcp = new CheckBox { Text = "DNS跟随DHCP", AutoSize = true, Margin = new Padding(3, 7, 10, 6), Anchor = AnchorStyles.Left };
            geLeft3.Controls.Add(_chkNicDnsDhcp, 2, 0);
            ge.Controls.Add(geLeft3, 0, 2);

            var geLeft4 = MakeRow(4);
            geLeft4.Controls.Add(MakeLabel("已有IP："), 0, 0);
            _cboNicIp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 10, 3), Anchor = AnchorStyles.Left };
            geLeft4.Controls.Add(_cboNicIp, 1, 0);
            _btnNicAddIp = MakeButton("添加为新IP");
            _btnNicAddIp.Click += OnNicAddIp;
            geLeft4.Controls.Add(_btnNicAddIp, 2, 0);
            _btnNicDelIp = MakeButton("删除该IP");
            _btnNicDelIp.Click += OnNicDelIp;
            geLeft4.Controls.Add(_btnNicDelIp, 3, 0);
            ge.Controls.Add(geLeft4, 0, 3);

            var geLeft5 = MakeRow(4);
            _btnNicApply = MakeButton("应用到该网卡");
            _btnNicApply.Click += OnNicApply;
            geLeft5.Controls.Add(_btnNicApply, 0, 0);
            _btnNicRestore = MakeButton("恢复原配置");
            _btnNicRestore.Click += OnNicRestore;
            geLeft5.Controls.Add(_btnNicRestore, 1, 0);
            _lblNicMsg = new Label { Text = "", AutoSize = true, ForeColor = Color.DarkSlateGray, Margin = new Padding(10, 7, 3, 6), Anchor = AnchorStyles.Left };
            geLeft5.Controls.Add(_lblNicMsg, 2, 0);
            ge.Controls.Add(geLeft5, 0, 4);

            grpNicEdit.Controls.Add(ge);
            pageNic.Controls.Add(grpNicEdit, 0, 2);

            tabs.TabPages.Add(MakeTabPage("网卡配置", pageNic));

            // ===== 页签：使用说明 =====
            var pageHelp = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Padding = new Padding(12, 10, 12, 8)
            };
            pageHelp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pageHelp.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var boxHelp = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = RichTextBoxScrollBars.Both,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10F),
                Margin = new Padding(0),
                Text = HelpText.Get()
            };
            pageHelp.Controls.Add(boxHelp, 0, 0);
            tabs.TabPages.Add(MakeTabPage("使用说明", pageHelp));

            // ===== 页签：赞赏（收款码在编译时嵌入，源码里不含图片）=====
            tabs.TabPages.Add(SponsorTab.Create());

            // ---------- 第 6 行：状态栏（网卡选择 + 进度条）----------
            // 用 TableLayoutPanel 分配空间，避免控件互相遮挡
            var rowStatus = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            rowStatus.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rowStatus.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // 0 状态文字
            rowStatus.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); // 1 弹性留白
            rowStatus.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // 2 "网卡："
            rowStatus.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // 3 下拉 + 进度条

            _lblStatus = new Label { Text = "就绪", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2, 6, 2, 2) };
            rowStatus.Controls.Add(_lblStatus, 0, 0);

            Label lblAdapter = MakeLabel("网卡：");
            lblAdapter.Margin = new Padding(6, 6, 3, 2);
            rowStatus.Controls.Add(lblAdapter, 2, 0);

            var rightBox = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0)
            };
            rightBox.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rightBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rightBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _cboAdapter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 230,
                Margin = new Padding(3, 3, 8, 3),
                Anchor = AnchorStyles.Left
            };
            _cboAdapter.SelectedIndexChanged += delegate { OnAdapterChanged(); };
            rightBox.Controls.Add(_cboAdapter, 0, 0);

            _progress = new ProgressBar { Minimum = 0, Maximum = 100, Width = 180, Height = 16, Visible = false, Margin = new Padding(3, 6, 3, 3) };
            rightBox.Controls.Add(_progress, 1, 0);
            rowStatus.Controls.Add(rightBox, 3, 0);

            root.Controls.Add(rowStatus, 0, 1);

            Controls.Add(root);
            AcceptButton = _btnStart;

            // 填充网卡列表（全局选择 + 嗅探页签共用）
            try
            {
                List<string> nics = Sniffer.ListAdapters();
                for (int i = 0; i < nics.Count; i++)
                {
                    string label = nics[i];
                    string ip4 = Sniffer.GetAdapterIPv4(nics[i]);
                    string mac = Sniffer.GetAdapterMac(nics[i]);
                    string item = label + (ip4 != null ? "  [" + ip4 + "]" : "  [无IP]") +
                                          (Sniffer.IsConnected(nics[i]) ? "" : "  (未连接)");
                    _cboAdapter.Items.Add(item);
                    _adapterNames.Add(nics[i]);
                }
                if (_cboAdapter.Items.Count > 0) _cboAdapter.SelectedIndex = 0;
            }
            catch { }
        }

        /// <summary>页签内容容器</summary>
        private static TableLayoutPanel MakePage(int rows)
        {
            var t = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = rows,
                Padding = new Padding(12, 10, 12, 8)
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < rows; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            // 最后一行（主表格）占满剩余空间
            t.RowStyles[rows - 1] = new RowStyle(SizeType.Percent, 100F);
            return t;
        }

        private static TabPage MakeTabPage(string title, Control content)
        {
            var page = new TabPage(title);
            content.Dock = DockStyle.Fill;
            page.Controls.Add(content);
            page.Padding = new Padding(0);
            return page;
        }

        private void AddScanColumn(string title, int width)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = title, Name = "S" + title, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            _gridScan.Columns.Add(col);
        }

        /// <summary>一行控件的容器：第 0 列自适应，其余列按需要设置</summary>
        private static TableLayoutPanel MakeRow(int cols)
        {
            var t = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = cols,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 2)
            };
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int i = 0; i < cols; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return t;
        }

        private static Label MakeLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 6) };
        }

        private static Button MakeButton(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(14, 4, 14, 4), Margin = new Padding(3, 2, 3, 2), Anchor = AnchorStyles.Left };
        }

        private static NumericUpDown MakeNumber(int val, int min, int max)
        {
            var n = new NumericUpDown { Width = 66, Margin = new Padding(3, 3, 12, 3), Anchor = AnchorStyles.Left };
            n.Minimum = min;
            n.Maximum = max;
            n.Value = val;
            return n;
        }

        /// <summary>结果汇总标签（右对齐、加大加粗）</summary>
        private static Label MakeSummaryLabel()
        {
            return new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = Color.DarkSlateGray,
                Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight,
                Margin = new Padding(6, 5, 10, 3),
                Anchor = AnchorStyles.Right
            };
        }

        /// <summary>统一的表格外观（所有结果表保持一致）</summary>
        private static void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.FixedSingle;
            g.BackgroundColor = Color.White;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 26;
            g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 243, 248);
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(40, 55, 75);
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(3, 0, 3, 0);
            g.DefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F);
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(216, 232, 248);
            g.DefaultCellStyle.SelectionForeColor = Color.Black;
            g.RowTemplate.Height = 22;
            g.GridColor = Color.FromArgb(222, 228, 235);
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        }

        /// <summary>带标题的分组框（用于结果区）</summary>
        private static GroupBox MakeGroup(string title, Control content, int height)
        {
            var g = new GroupBox
            {
                Text = title,
                Dock = DockStyle.Fill,
                Height = height,
                Padding = new Padding(8, 4, 8, 6),
                Margin = new Padding(0, 4, 0, 4)
            };
            if (content != null)
            {
                content.Dock = DockStyle.Fill;
                g.Controls.Add(content);
            }
            return g;
        }

        /// <summary>带标题的分组框（内容可稍后添加）</summary>
        private static GroupBox MakeEmptyGroup(string title, int height)
        {
            return MakeGroup(title, null, height);
        }

        private void AddColumn(string title, int width)
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = title, Name = title, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.Add(col);
        }

        // ------------------------------------------------------------------
        // 事件
        // ------------------------------------------------------------------
        private void OnPickFile(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 IP 列表文件";
                dlg.Filter = "支持的列表文件 (*.xlsx;*.csv;*.txt)|*.xlsx;*.csv;*.txt|Excel 工作簿 (*.xlsx)|*.xlsx|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    LoadFile(dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "读取失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        internal void LoadFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".xlsx")
            {
                List<XlsxSheetData> sheets = XlsxReader.ReadAll(path);
                _cboSheet.Items.Clear();
                for (int i = 0; i < sheets.Count; i++) _cboSheet.Items.Add(sheets[i].Name);
                // 自动选中"地址最多"的工作表，避免 IP 在第 2、3 个表时识别不到
                int best = 0;
                long bestCount = -1;
                for (int i = 0; i < sheets.Count; i++)
                {
                    long c = IpListLoader.CountTargets(sheets[i], 300);
                    if (c > bestCount) { bestCount = c; best = i; }
                }
                if (_cboSheet.Items.Count > 0) _cboSheet.SelectedIndex = best;
            }
            else
            {
                _cboSheet.Items.Clear();
                _cboSheet.Items.Add("(文本文件)");
                if (_cboSheet.Items.Count > 0) _cboSheet.SelectedIndex = 0;
            }

            _currentFile = path;
            _txtFile.Text = path;
            _txtCol.Text = "";
            RefreshDetectInfo();
        }

        private string SelectedSheetSpec()
        {
            if (_cboSheet.Items.Count == 0) return null;
            if (_cboSheet.SelectedIndex < 0) return null;
            return _cboSheet.SelectedItem.ToString();
        }

        private int SelectedColumn()
        {
            if (_txtCol.Text == null) return -1;
            string t = _txtCol.Text.Trim();
            if (t.Length == 0) return -1;
            int v;
            if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 1)
                return -1;
            return v - 1;   // 转成 0 基
        }

        private void OnSheetChanged(object sender, EventArgs e)
        {
            if (_running) return;
            RefreshDetectInfo();
        }

        private void RefreshDetectInfo()
        {
            if (string.IsNullOrEmpty(_currentFile) || !File.Exists(_currentFile)) return;
            try
            {
                LoadedTargets t = IpListLoader.FromFile(_currentFile, SelectedSheetSpec(), SelectedColumn());
                _detectedColumn = t.ColumnIndex;
                _lblSummary.Text = string.Format("已识别 {0} 个地址（工作表：{1}，IP 列：{2}）",
                    t.Count, string.IsNullOrEmpty(t.SheetName) ? "-" : t.SheetName, t.ColumnName);
            }
            catch (Exception ex)
            {
                _lblSummary.Text = "识别失败：" + ex.Message;
            }
        }

        private void OnPaste(object sender, EventArgs e)
        {
            using (PasteForm dlg = new PasteForm())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (string.IsNullOrEmpty(dlg.Content)) return;
                _lastPasteText = dlg.Content;
                try
                {
                    LoadedTargets t = IpListLoader.FromText(dlg.Content);
                    if (t.Count == 0)
                    {
                        MessageBox.Show(this, "没有解析到有效地址。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    _currentFile = null;
                    _txtFile.Text = "(来自粘贴，共 " + t.Count + " 个地址)";
                    _cboSheet.Items.Clear();
                    _cboSheet.Items.Add("(粘贴内容)");
                    _cboSheet.SelectedIndex = 0;
                    _txtCol.Text = "";
                    _lblSummary.Text = "已载入 " + t.Count + " 个地址";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "解析失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OnStart(object sender, EventArgs e)
        {
            StartRun();
        }

        /// <summary>执行一次完整的检测流程，返回是否成功启动</summary>
        internal bool StartRun()
        {
            if (_running) return false;

            var opt = new PingOptions();
            opt.Count = (int)_numCount.Value;
            opt.TimeoutMs = (int)_numTimeout.Value;
            opt.Concurrency = (int)_numConcurrency.Value;

            string ports = _txtPorts.Text.Trim();
            if (ports.Length > 0)
            {
                try
                {
                    opt.TcpPorts = CliRunner.ParsePortsPublic(ports);
                }
                catch (Exception ex)
                {
                    Warn("端口格式错误：" + ex.Message, MessageBoxIcon.Error);
                    return false;
                }
            }
            opt.TcpFallback = _chkFallback.Checked && opt.TcpPorts.Length > 0;

            LoadedTargets loaded;
            try
            {
                if (_currentFile != null && File.Exists(_currentFile))
                    loaded = IpListLoader.FromFile(_currentFile, SelectedSheetSpec(), SelectedColumn());
                else if (_currentFile == null && _txtFile.Text.StartsWith("(来自粘贴"))
                    loaded = IpListLoader.FromText(_lastPasteText);
                else
                {
                    Warn("请先选择文件或粘贴列表。", MessageBoxIcon.Information);
                    return false;
                }
            }
            catch (Exception ex)
            {
                Warn("读取失败：\n" + ex.Message, MessageBoxIcon.Error);
                return false;
            }

            if (loaded.Count == 0)
            {
                Warn("没有解析到任何有效地址。", MessageBoxIcon.Information);
                return false;
            }

            _allRows.Clear();
            _remarks.Clear();
            _lastTargetCount = loaded.Count;
            for (int i = 0; i < loaded.Remarks.Count; i++) _remarks.Add(loaded.Remarks[i]);
            _grid.Rows.Clear();

            // 用户没手动改并发时，按地址数自动放大
            // （Windows 的 ICMP 等待粒度是 500ms，并发太小大列表会慢得离谱）
            if (!_concurrencyManual && loaded.Count > 0)
            {
                int auto = loaded.Count / 4;
                if (auto < 50) auto = 50;
                if (auto > 300) auto = 300;
                bool saved = _concurrencyManual;
                _numConcurrency.Value = auto;
                _concurrencyManual = saved;
                opt.Concurrency = auto;
            }

            _loaded = loaded;
            _cts = new CancellationTokenSource();
            _doneCount = 0;
            _runDone = false;
            _running = true;
            _btnStart.Enabled = false;
            _btnStop.Enabled = true;
            _btnExport.Enabled = false;
            _btnPickFile.Enabled = false;
            _btnPaste.Enabled = false;
            _cboSheet.Enabled = false;
            _txtCol.Enabled = false;
            _progress.Visible = true;
            _progress.Maximum = Math.Max(1, loaded.Count);
            _progress.Value = 0;
            _lblSummary.Text = "";
            _lblStatus.Text = "正在检测…";

            var engine = new PingEngine();
            _worker = new Thread(delegate()
            {
                try
                {
                    engine.Run(loaded.Addresses, opt, _cts.Token,
                        delegate(ProbeResultRow row) { _pending.Enqueue(row); },
                        delegate(int done) { _doneCount = done; });
                }
                finally
                {
                    // 后台线程只改状态，绝不碰界面控件（界面统一由定时器刷新）
                    _runDone = true;
                }
            });
            _worker.IsBackground = true;
            _worker.Start();
            return true;
        }

        private LoadedTargets _loaded;

        /// <summary>
        /// 滚动到表格底部。
        /// 表格没有显示空间时（窗口最小化 / 未显示）直接赋值会抛异常并打断整个定时器回调，
        /// 这里必须兜住，否则收尾逻辑不会执行。
        /// </summary>
        private static void ScrollToBottom(DataGridView grid)
        {
            try
            {
                if (grid.RowCount > 0 && grid.DisplayRectangle.Height > 0)
                    grid.FirstDisplayedScrollingRowIndex = grid.RowCount - 1;
            }
            catch { }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_scanRunning || _scanDone) OnScanTick();
            if (_arpDone) OnArpTick();
            if (_sniffDone) OnSniffTick();
            if (_singleRunning || _singleDone) OnSingleTick();
            if (_traceDone) OnTraceTick();

            ProbeResultRow row;
            int added = 0;
            while (_pending.TryDequeue(out row))
            {
                _allRows.Add(row);
                int idx = _grid.Rows.Add(
                    row.Index.ToString(CultureInfo.InvariantCulture),
                    row.Address,
                    row.Success ? row.StatusText : "✘ " + row.StatusText,
                    row.MinMsText,
                    row.AvgMsText,
                    row.MaxMsText,
                    row.LossText,
                    row.Detail);
                if (_grid.Rows.Count > 0 && idx >= 0)
                {
                    DataGridViewRow gr = _grid.Rows[idx];
                    gr.DefaultCellStyle.ForeColor = row.Success ? Color.DarkGreen : Color.Firebrick;
                }
                added++;
                if (added > 2000) break;
            }
            if (added > 0 && _grid.Rows.Count > 0)
                ScrollToBottom(_grid);

            if (!_running) return;

            if (_progress.Maximum > 0)
                _progress.Value = Math.Min(_doneCount, _progress.Maximum);

            if (_runDone)
            {
                OnTimerTickFlush();   // 收尾前再把队列里剩余的结果补进表格
                OnRunFinished();
            }
        }

        private void OnTimerTickFlush()
        {
            ProbeResultRow row;
            while (_pending.TryDequeue(out row))
            {
                _allRows.Add(row);
                _grid.Rows.Add(
                    row.Index.ToString(CultureInfo.InvariantCulture),
                    row.Address,
                    row.Success ? row.StatusText : "✘ " + row.StatusText,
                    row.MinMsText,
                    row.AvgMsText,
                    row.MaxMsText,
                    row.LossText,
                    row.Detail);
            }
        }

        private void OnRunFinished()
        {
            if (!_running) return;
            _running = false;
            _btnStart.Enabled = true;
            _btnStop.Enabled = false;
            _btnExport.Enabled = _allRows.Count > 0;
            _btnPickFile.Enabled = true;
            _btnPaste.Enabled = true;
            _cboSheet.Enabled = true;
            _txtCol.Enabled = true;
            _progress.Visible = false;

            int ok = 0;
            for (int i = 0; i < _allRows.Count; i++) if (_allRows[i].Success) ok++;
            int fail = _allRows.Count - ok;
            _lblSummary.Text = string.Format("完成 {0} 个：连通 {1}，失败 {2}", _allRows.Count, ok, fail);
            _lblStatus.Text = "检测完成";

            // 回写到原表
            if (_chkWriteBack.Checked && _currentFile != null &&
                Path.GetExtension(_currentFile).ToLowerInvariant() == ".xlsx" && _loaded != null)
            {
                DoWriteBack();
            }
        }

        private void DoWriteBack()
        {
            _lblStatus.Text = "正在回写到原表…";
            string file = _currentFile;
            string sheet = _loaded.SheetName;
            LoadedTargets loaded = _loaded;
            var batch = new BatchResult();
            batch.Rows.AddRange(_allRows);

            var th = new Thread(delegate()
            {
                string err;
                WriteBackReport rep = WriteBack.ApplyToFile(file, sheet, batch, loaded, out err);
                try
                {
                    BeginInvoke(new Action(delegate()
                    {
                        if (rep == null)
                        {
                            _lblStatus.Text = "回写失败：" + err;
                            Warn("回写失败：\n" + err, MessageBoxIcon.Error);
                            return;
                        }
                        _lblStatus.Text = string.Format("已回写 {0} 行到 {1}（状态列 {2}，检测时间列 {3}）",
                            rep.UpdatedRows, Path.GetFileName(file), rep.ResultColumn, rep.TimeColumn);
                        MessageBox.Show(this,
                            "已回写到原表：\n" + Path.GetFullPath(file) + "\n\n" +
                            "状态列：" + rep.ResultColumn + " 列\n" +
                            "延迟列：" + rep.LatencyColumn + " 列\n" +
                            "检测时间列：" + rep.TimeColumn + " 列\n" +
                            "检测时间：" + rep.Timestamp + "\n" +
                            "已写入行数：" + rep.UpdatedRows + "\n" +
                            "原文件备份：" + rep.BackupPath,
                            "回写完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        private void OnStop(object sender, EventArgs e)
        {
            if (!_running) return;
            if (_cts != null) _cts.Cancel();
            _lblStatus.Text = "正在停止…";
        }

        private void OnExport(object sender, EventArgs e)
        {
            if (_allRows.Count == 0) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出结果";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx|CSV 文件 (*.csv)|*.csv";
                dlg.FileName = "ping结果_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    DoExportTo(dlg.FileName);
                    MessageBox.Show(this, "已导出到：\n" + Path.GetFullPath(dlg.FileName), "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        internal void DoExportTo(string path)
        {
            var batch = new BatchResult();
            batch.Rows.AddRange(_allRows);
            batch.Rows.Sort(delegate(ProbeResultRow a, ProbeResultRow b) { return a.Index.CompareTo(b.Index); });
            Exporter.Export(path, batch, _remarks, false, false);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running && _cts != null)
            {
                _cts.Cancel();
                try { if (_worker != null) _worker.Join(2000); } catch { }
            }
            if (_scanRunning && _scanCts != null)
            {
                _scanCts.Cancel();
                try { if (_scanWorker != null) _scanWorker.Join(2000); } catch { }
            }
            base.OnFormClosing(e);
        }

        // ------------------------------------------------------------------
        // 网段扫描
        // ------------------------------------------------------------------
        private void OnScanStart(object sender, EventArgs e)
        {
            StartScan();
        }

        /// <summary>执行一次网段扫描</summary>
        internal bool StartScan()
        {
            if (_scanRunning) return false;

            string spec = _txtScanRange.Text.Trim();
            if (spec.Length == 0)
            {
                Warn("请填写要扫描的网段，例如 192.168.1.0/24", MessageBoxIcon.Information);
                return false;
            }

            string err;
            List<string> targets = ScanRunner.BuildTargets(spec, out err);
            if (err != null)
            {
                Warn(err, MessageBoxIcon.Error);
                return false;
            }
            if (targets.Count == 0)
            {
                Warn("没有解析出任何有效地址。", MessageBoxIcon.Information);
                return false;
            }

            var opt = new PingOptions();
            opt.Count = (int)_numScanCount.Value;
            opt.TimeoutMs = (int)_numScanTimeout.Value;
            opt.Concurrency = (int)_numScanConcurrency.Value;

            // 并发按地址数自动放大（上限 300，避免太猛触发网络侧限速）
            if (!_scanConcurrencyManual && targets.Count > 0)
            {
                int auto = targets.Count / 4;
                if (auto < 50) auto = 50;
                if (auto > 300) auto = 300;
                bool saved = _scanConcurrencyManual;
                _numScanConcurrency.Value = auto;
                _scanConcurrencyManual = saved;
                opt.Concurrency = auto;
            }

            _scanLive.Clear();
            _gridScan.Rows.Clear();
            _scanTotal = targets.Count;

            _scanCts = new CancellationTokenSource();
            _scanDone = false;
            _scanDoneCount = 0;
            _scanRunning = true;
            _btnScanStart.Enabled = false;
            _btnScanStop.Enabled = true;
            _btnScanExport.Enabled = false;
            _txtScanRange.Enabled = false;
            _lblStatus.Text = "正在扫描 " + spec + " …";
            _lblScanSummary.Text = "共 " + targets.Count + " 个地址待扫描";
            _progress.Visible = true;
            _progress.Maximum = Math.Max(1, targets.Count);
            _progress.Value = 0;

            var worker = new Thread(delegate()
            {
                try
                {
                    ScanRunner.Run(targets, opt, _scanCts.Token,
                        delegate(int done) { _scanDoneCount = done; },
                        delegate(ProbeResultRow row)
                        {
                            if (row.Received > 0) _scanPending.Enqueue(row);
                        });
                }
                finally
                {
                    _scanDone = true;
                }
            });
            worker.IsBackground = true;
            _scanWorker = worker;
            worker.Start();
            return true;
        }

        private void OnScanStop(object sender, EventArgs e)
        {
            if (!_scanRunning) return;
            if (_scanCts != null) _scanCts.Cancel();
            _lblStatus.Text = "正在停止扫描…";
        }

        private void OnScanExport(object sender, EventArgs e)
        {
            if (_scanLive.Count == 0) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出扫描结果";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx|CSV 文件 (*.csv)|*.csv";
                dlg.FileName = "扫描结果_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    DoExportScanTo(dlg.FileName);
                    MessageBox.Show(this, "已导出到：\n" + Path.GetFullPath(dlg.FileName), "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        internal void DoExportScanTo(string path)
        {
            Exporter.ExportScan(path, _scanLive);
        }

        private void OnScanTick()
        {
            ProbeResultRow row;
            int added = 0;
            while (_scanPending.TryDequeue(out row))
            {
                _scanLive.Add(row);
                _gridScan.Rows.Add(
                    (_scanLive.Count).ToString(CultureInfo.InvariantCulture),
                    row.Address,
                    row.AvgMs >= 0 ? row.AvgMs.ToString("0", CultureInfo.InvariantCulture) : "-",
                    "在线");
                added++;
                if (added > 500) break;
            }
            if (added > 0 && _gridScan.Rows.Count > 0)
                ScrollToBottom(_gridScan);

            if (!_scanRunning) return;
            if (_progress.Maximum > 0)
                _progress.Value = Math.Min(_scanDoneCount, _progress.Maximum);

            if (_scanDone)
            {
                // 收尾前把队列里剩下的补进来
                while (_scanPending.TryDequeue(out row))
                {
                    _scanLive.Add(row);
                    _gridScan.Rows.Add(
                        (_scanLive.Count).ToString(CultureInfo.InvariantCulture),
                        row.Address,
                        row.AvgMs >= 0 ? row.AvgMs.ToString("0", CultureInfo.InvariantCulture) : "-",
                        "在线");
                }
                _scanRunning = false;
                _btnScanStart.Enabled = true;
                _btnScanStop.Enabled = false;
                _btnScanExport.Enabled = _scanLive.Count > 0;
                _txtScanRange.Enabled = true;
                _progress.Visible = false;
                _lblScanSummary.Text = string.Format("扫描 {0} 个地址，发现在线 {1} 个", _scanTotal, _scanLive.Count);
                _lblStatus.Text = "扫描完成";
            }
        }

        private void OnArpTick()
        {
            List<ArpEntry> entries;
            lock (_arpLock) { entries = _arpResults; _arpDone = false; }

            _gridArp.Rows.Clear();
            for (int i = 0; i < entries.Count; i++)
            {
                _gridArp.Rows.Add((i + 1).ToString(CultureInfo.InvariantCulture),
                    entries[i].Ip, entries[i].Mac, entries[i].Vendor);
            }
            _btnArpStart.Enabled = true;
            _btnArpExport.Enabled = entries.Count > 0;
            _lblArpSummary.Text = string.Format("发现 {0} 个设备（网卡 {1}）", entries.Count, SelectedAdapterName());
            _lblStatus.Text = "ARP 扫描完成";
        }

        private void OnSniffTick()
        {
            SniffResult res;
            lock (_arpLock) { res = _sniffResult; _sniffDone = false; }

            _btnSniffStart.Enabled = true;
            if (res == null) return;
            if (res.Note.Length > 0)
            {
                _lblStatus.Text = res.Note;
                _lblSniffSummary.Text = res.Note;
                Warn(res.Note, MessageBoxIcon.Warning);
                return;
            }
            _sniffResults = res.Flows;
            _gridSniff.Rows.Clear();
            for (int i = 0; i < res.Flows.Count; i++)
            {
                SniffFlow f = res.Flows[i];
                _gridSniff.Rows.Add(f.SrcMac, f.DstMac, f.SrcIp, f.DstIp, f.Proto,
                    f.Count.ToString(CultureInfo.InvariantCulture),
                    f.Bytes.ToString(CultureInfo.InvariantCulture));
            }
            _btnSniffExport.Enabled = res.Flows.Count > 0;
            _lblSniffSummary.Text = string.Format("网卡 {0}：抓到 {1} 个包，{2} 组通信", res.AdapterName, res.TotalPackets, res.Flows.Count);
            _lblStatus.Text = "抓包完成";
        }

        // ------------------------------------------------------------------
        // 网卡选择
        // ------------------------------------------------------------------
        /// <summary>当前选中的网卡名称</summary>
        internal string SelectedAdapterName()
        {
            int i = _cboAdapter.SelectedIndex;
            if (i < 0 || i >= _adapterNames.Count) return null;
            return _adapterNames[i];
        }

        /// <summary>当前选中网卡的 IPv4 地址（没有则 null）</summary>
        internal string SelectedAdapterIPv4()
        {
            string name = SelectedAdapterName();
            if (name == null) return null;
            return Sniffer.GetAdapterIPv4(name);
        }

        private void OnAdapterChanged()
        {
            string name = SelectedAdapterName();
            if (name == null) return;

            string ip4 = Sniffer.GetAdapterIPv4(name);
            if (_lblSniffNic != null)
                _lblSniffNic.Text = name + (ip4 != null ? "  [" + ip4 + "]" : "  (无 IPv4 地址)");
            _lblStatus.Text = "当前网卡: " + name + (ip4 != null ? "  地址 " + ip4 : "  (无 IPv4 地址)");
        }

        // ------------------------------------------------------------------
        // 单 IP 测试
        // ------------------------------------------------------------------
        private void OnSingleStart(object sender, EventArgs e)
        {
            StartSingleTest();
        }

        internal bool StartSingleTest()
        {
            if (_singleRunning) return false;

            string text = _txtSingleIp.Text.Trim();
            if (text.Length == 0)
            {
                Warn("请输入要测试的 IP 地址。", MessageBoxIcon.Information);
                return false;
            }

            string[] parts = text.Split(new char[] { ',', '，', ';', '；', ' ', (char)9, (char)13, (char)10 },
                StringSplitOptions.RemoveEmptyEntries);
            var targets = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                if (!TextParser.IsValidTarget(p))
                {
                    Warn("地址格式非法: " + p, MessageBoxIcon.Error);
                    return false;
                }
                targets.Add(p);
            }
            if (targets.Count == 0)
            {
                Warn("请输入要测试的 IP 地址。", MessageBoxIcon.Information);
                return false;
            }

            var opt = new PingOptions();
            opt.Count = (int)_numSingleCount.Value;
            opt.TimeoutMs = (int)_numSingleTimeout.Value;
            opt.Concurrency = Math.Max(1, targets.Count);

            _singleTotal = targets.Count;
            _singleOk = 0;
            _singleFail = 0;
            _singleRows = new List<ProbeResultRow>();
            _singleDone = false;
            _singleRunning = true;
            _gridSingle.Rows.Clear();
            _btnSingleStart.Enabled = false;
            _btnSingleStop.Enabled = true;
            _lblStatus.Text = "正在测试…";

            var cts = new CancellationTokenSource();
            _singleCts = cts;
            var th = new Thread(delegate()
            {
                var engine = new PingEngine();
                engine.Run(targets, opt, cts.Token,
                    delegate(ProbeResultRow row)
                    {
                        lock (_singleLock)
                        {
                            _singleRows.Add(row);
                            if (row.Success) _singleOk++; else _singleFail++;
                        }
                    },
                    null);
                _singleDone = true;
                _singleRunning = false;
            });
            th.IsBackground = true;
            _singleWorker = th;
            th.Start();
            return true;
        }

        private void OnSingleTrace(object sender, EventArgs e)
        {
            StartTrace();
        }

        /// <summary>对输入框里的地址做路由追踪</summary>
        internal bool StartTrace()
        {
            if (_traceRunning) return false;

            string text = _txtSingleIp.Text.Trim();
            if (text.Length == 0)
            {
                Warn("请输入要追踪的目标地址。", MessageBoxIcon.Information);
                return false;
            }
            // 只取第一个地址做追踪（多个地址时逐个追踪）
            string[] parts = text.Split(new char[] { ',', '，', ';', '；', ' ', (char)9, (char)13, (char)10 },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                Warn("请输入要追踪的目标地址。", MessageBoxIcon.Information);
                return false;
            }

            string target = parts[0].Trim();
            if (!TextParser.IsValidTarget(target))
            {
                Warn("地址格式非法: " + target, MessageBoxIcon.Error);
                return false;
            }

            int hops = (int)_numTraceHops.Value;
            _traceRunning = true;
            _gridTrace.Rows.Clear();
            _btnSingleTrace.Enabled = false;
            _lblStatus.Text = "正在追踪路由 " + target + " …";

            var th = new Thread(delegate()
            {
                // 后台线程只写状态，界面由定时器统一刷新（不依赖句柄）
                TraceResult res = Traceroute.Run(target, hops, 1500, null);
                lock (_traceLock) { _traceResult = res; _traceDone = true; _traceRunning = false; }
            });
            th.IsBackground = true;
            _traceWorker = th;
            th.Start();
            return true;
        }

        private void OnTraceTick()
        {
            TraceResult res;
            lock (_traceLock) { res = _traceResult; _traceDone = false; }
            if (res == null) return;

            _btnSingleTrace.Enabled = true;
            if (res.Error.Length > 0)
            {
                _lblStatus.Text = res.Error;
                _lblTraceSummary.Text = res.Error;
                return;
            }

            for (int i = 0; i < res.Hops.Count; i++)
            {
                TraceHop h = res.Hops[i];
                int idx = _gridTrace.Rows.Add(
                    h.Index.ToString(CultureInfo.InvariantCulture),
                    h.Ip,
                    h.Rtt,
                    h.Note);
                if (idx >= 0)
                    _gridTrace.Rows[idx].DefaultCellStyle.ForeColor =
                        (h.Note.Length > 0 && h.Note.StartsWith("无回应")) ? Color.Firebrick : Color.DarkGreen;
            }
            int reached = res.Hops.Count;
            for (int i = 0; i < res.Hops.Count; i++)
                if (res.Hops[i].Note == "到达目标") reached = i + 1;
            _lblTraceSummary.Text = string.Format("路由追踪 {0}：共 {1} 跳{2}", res.Target, res.Hops.Count,
                reached < res.Hops.Count ? "（未到达目标）" : "（已到达）");
            _lblStatus.Text = "路由追踪完成";
        }

        private void OnSingleStop(object sender, EventArgs e)
        {
            if (_traceRunning)
            {
                Traceroute.Kill();          // 中止 tracert
                _lblStatus.Text = "正在停止路由追踪…";
                return;
            }
            if (!_singleRunning) return;
            if (_singleCts != null) _singleCts.Cancel();
            _lblStatus.Text = "正在停止…";
        }

        private void OnSingleTick()
        {
            List<ProbeResultRow> rows;
            lock (_singleLock) { rows = new List<ProbeResultRow>(_singleRows); _singleRows.Clear(); }

            foreach (ProbeResultRow r in rows)
            {
                int idx = _gridSingle.Rows.Add(
                    r.Index.ToString(CultureInfo.InvariantCulture),
                    r.Address,
                    r.Success ? r.StatusText : "✘ " + r.StatusText,
                    r.MinMsText, r.AvgMsText, r.MaxMsText, r.LossText,
                    r.ElapsedMs.ToString(CultureInfo.InvariantCulture));
                if (idx >= 0)
                    _gridSingle.Rows[idx].DefaultCellStyle.ForeColor = r.Success ? Color.DarkGreen : Color.Firebrick;
            }

            if (_singleDone && !_singleRunning)
            {
                // 用累加计数而不是读表格：避免"结果刚到、表格还没刷新"的竞态导致统计为 0
                int ok, fail;
                lock (_singleLock) { ok = _singleOk; fail = _singleFail; }
                _btnSingleStart.Enabled = true;
                _btnSingleStop.Enabled = false;
                _lblSingleSummary.Text = string.Format("测试 {0} 个地址：连通 {1}，失败 {2}",
                    _singleTotal, ok, fail);
                _lblStatus.Text = "测试完成";
            }
        }

        // ------------------------------------------------------------------
        // ARP 发现
        // ------------------------------------------------------------------
        /// <summary>ARP 扫描前的警告确认框（默认选"否"）</summary>
        private bool ConfirmArpScan(string spec, int count)
        {
            // 自动化测试：AutoConfirmArp 为真直接放行；SuppressDialogs 打开时视为用户选择"否"
            if (AutoConfirmArp) return true;
            if (SuppressDialogs) return false;

            string msg =
                "即将进行 ARP 扫描，请确认以下事项：\n\n" +
                "扫描范围：" + spec + "（" + count + " 个地址）\n\n" +
                "1) ARP 只能在「与本机同一网段（二层直连）」内生效，\n" +
                "   跨网段扫描不会有任何结果。\n\n" +
                "2) 扫描期间会产生大量广播流量，\n" +
                "   可能被交换机或 IDS/IPS 记录、告警。\n\n" +
                "3) 请确认你对所扫描的网段有合法的扫描授权。\n\n" +
                "4) 建议先扫小网段（如 /29、/30）验证效果，再扩大范围。\n\n" +
                "是否继续？";

            DialogResult r = MessageBox.Show(this, msg, "ARP 扫描警告",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            return r == DialogResult.Yes;
        }

        private void OnArpStart(object sender, EventArgs e)
        {
            StartArpScan();
        }

        internal bool StartArpScan()
        {
            string spec = _txtArpRange.Text.Trim();
            if (spec.Length == 0)
            {
                Warn("请填写要扫描的网段，例如 192.168.1.0/24", MessageBoxIcon.Information);
                return false;
            }

            string err;
            List<string> targets = ScanRunner.BuildTargets(spec, out err);
            if (err != null) { Warn(err, MessageBoxIcon.Error); return false; }
            if (targets.Count == 0) { Warn("没有解析出任何有效地址。", MessageBoxIcon.Information); return false; }

            // 前提检查（限定在用户选定的网卡上）
            string adapter = SelectedAdapterName();
            string local = ArpScanner.FindLocalAddressFor(targets[0], adapter);
            if (local == null)
            {
                Warn("无法进行 ARP 扫描：\n\n" +
                     "本机没有与 " + targets[0] + " 同网段的 IP 地址。\n\n" +
                     "ARP 只能在同一网段内生效。请先给网卡加一个同网段的地址，例如：\n\n" +
                     "    netsh interface ip add address \"以太网\" 192.168.1.140 255.255.255.0",
                     MessageBoxIcon.Error);
                return false;
            }

            // ★ 警告提示：必须先确认
            if (!ConfirmArpScan(spec, targets.Count)) return false;

            int concurrency = (int)_numArpConcurrency.Value;
            _arpResults.Clear();
            _gridArp.Rows.Clear();
            _btnArpStart.Enabled = false;
            _btnArpExport.Enabled = false;
            _arpRunning = true;
            _lblStatus.Text = "ARP 扫描中…";
            _lblArpSummary.Text = "本机同段地址：" + local + "，正在扫描 " + targets.Count + " 个地址…";

            var cts = new CancellationTokenSource();
            var th = new Thread(delegate()
            {
                // 后台线程只写状态，界面由定时器统一刷新（不依赖句柄，避免窗口未创建时回调丢失）
                string srcIp = SelectedAdapterIPv4();
                List<ArpEntry> entries = ArpScanner.Scan(targets, srcIp, concurrency, cts.Token, null);
                lock (_arpLock) { _arpResults = entries; _arpDone = true; _arpRunning = false; }
            });
            th.IsBackground = true;
            th.Start();
            return true;
        }

        private void OnArpExport(object sender, EventArgs e)
        {
            if (_arpResults.Count == 0) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出 ARP 扫描结果";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx|CSV 文件 (*.csv)|*.csv";
                dlg.FileName = "ARP扫描_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Exporter.ExportArp(dlg.FileName, _arpResults);
                    MessageBox.Show(this, "已导出到：\n" + Path.GetFullPath(dlg.FileName), "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ------------------------------------------------------------------
        // 被动嗅探
        // ------------------------------------------------------------------
        private void OnSniffStart(object sender, EventArgs e)
        {
            StartSniff();
        }

        internal bool StartSniff()
        {
            if (!Sniffer.IsElevated())
            {
                Warn("抓包需要管理员权限。\n\n请右键以管理员身份运行本程序。", MessageBoxIcon.Warning);
                return false;
            }
            string adapter = SelectedAdapterName();
            if (string.IsNullOrEmpty(adapter))
            {
                Warn("请先在底部状态栏选择要监听的网卡。", MessageBoxIcon.Information);
                return false;
            }
            int seconds = (int)_numSniffSeconds.Value;
            _sniffResults.Clear();
            _gridSniff.Rows.Clear();
            _btnSniffStart.Enabled = false;
            _btnSniffExport.Enabled = false;
            _lblStatus.Text = "正在抓包 " + seconds + " 秒…";
            _lblSniffSummary.Text = "监听 " + adapter + " …";

            var th = new Thread(delegate()
            {
                SniffResult res = Sniffer.Capture(adapter, seconds, delegate(string msg)
                {
                    lock (_arpLock) { _sniffLog = msg; }
                });
                lock (_arpLock) { _sniffResult = res; _sniffDone = true; }
            });
            th.IsBackground = true;
            th.Start();
            return true;
        }

        private void OnSniffExport(object sender, EventArgs e)
        {
            if (_sniffResults.Count == 0) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "导出嗅探结果";
                dlg.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx|CSV 文件 (*.csv)|*.csv";
                dlg.FileName = "嗅探结果_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Exporter.ExportSniff(dlg.FileName, _sniffResults);
                    MessageBox.Show(this, "已导出到：\n" + Path.GetFullPath(dlg.FileName), "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出失败：\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ------------------------------------------------------------------
        // 网卡配置
        // ------------------------------------------------------------------
        private void LoadNicList()
        {
            int keep = _cboNic.SelectedIndex;
            string keepName = (keep >= 0 && keep < _cboNic.Items.Count) ? _cboNic.Items[keep].ToString() : null;

            _cboNic.Items.Clear();
            List<NicInfo> nics = NicConfig.ReadAll();
            for (int i = 0; i < nics.Count; i++) _cboNic.Items.Add(nics[i].Name);

            int sel = -1;
            if (keepName != null)
                for (int i = 0; i < nics.Count; i++)
                    if (string.Equals(nics[i].Name, keepName, StringComparison.OrdinalIgnoreCase)) { sel = i; break; }
            if (sel < 0)
            {
                // 默认选中第一张已连接的网卡
                for (int i = 0; i < nics.Count; i++) if (nics[i].IsUp) { sel = i; break; }
                if (sel < 0 && nics.Count > 0) sel = 0;
            }
            if (sel >= 0) _cboNic.SelectedIndex = sel;

            bool elevated = Elevation.IsElevated;
            _lblNicPerm.Text = elevated ? "当前：管理员权限，可直接修改" : "当前：普通用户权限，修改时将自动请求提权（UAC）";
            _lblNicPerm.ForeColor = elevated ? Color.DarkGreen : Color.DarkOrange;
            _btnNicElevate.Enabled = !elevated;
        }

        private void OnNicSelected()
        {
            if (_cboNic.SelectedIndex < 0) return;
            string name = _cboNic.SelectedItem.ToString();
            NicInfo info = NicConfig.Read(name);
            if (info == null) return;

            var sb = new StringBuilder();
            sb.AppendLine("网卡名称  : " + info.Name);
            sb.AppendLine("描述      : " + info.Description);
            sb.AppendLine("MAC 地址  : " + info.Mac);
            sb.AppendLine("类型/状态 : " + (info.IsWireless ? "无线" : "有线") + " / " +
                          (info.IsUp ? "已连接" : "未连接") + "  速率 " + NicFormat.Speed(info.Speed));
            sb.AppendLine("获取方式  : " + (info.DhcpEnabled ? "DHCP 自动获取" : "静态配置"));
            sb.AppendLine();
            sb.AppendLine("IPv4 地址 :");
            for (int i = 0; i < info.Ips.Count; i++)
                sb.AppendLine("   " + info.Ips[i].Address + "   掩码 " + info.Ips[i].Mask + (info.Ips[i].IsApipa ? "   (自动私有地址)" : ""));
            sb.AppendLine("网关      : " + (info.Gateway.Length > 0 ? info.Gateway : "(无)"));
            sb.AppendLine("DNS       : " + (info.Dns.Count > 0 ? string.Join(", ", info.Dns.ToArray()) : "(无)") +
                          (info.DhcpDns ? "   [跟随DHCP]" : ""));
            _txtNicInfo.Text = sb.ToString();

            // 填入修改表单
            List<NicIp> real = info.RealIps;
            _rdoNicStatic.Checked = !info.DhcpEnabled;
            _rdoNicDhcp.Checked = info.DhcpEnabled;
            if (real.Count > 0)
            {
                _txtNicIp.Text = real[0].Address;
                _txtNicMask.Text = real[0].Mask;
            }
            else
            {
                _txtNicIp.Text = "";
                _txtNicMask.Text = "255.255.255.0";
            }
            _txtNicGw.Text = info.Gateway;
            _txtNicDns.Text = info.Dns.Count > 0 ? info.Dns[0] : "";
            _chkNicDnsDhcp.Checked = info.DhcpDns;

            _cboNicIp.Items.Clear();
            for (int i = 0; i < info.Ips.Count; i++) _cboNicIp.Items.Add(info.Ips[i].Address);
            if (_cboNicIp.Items.Count > 0) _cboNicIp.SelectedIndex = 0;
        }

        private void OnElevateClick(object sender, EventArgs e)
        {
            if (Elevation.RelaunchElevated(""))
                MessageBox.Show(this, "已启动管理员版本，本窗口即将关闭。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, "提权被拒绝或被系统策略拦截。\n\n也可以直接点【应用到该网卡】，程序会自动弹出 UAC 请求。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>执行前的统一确认：改前改后对比 + 断网警告 + IP 冲突检查</summary>
        private bool ConfirmNicChange(NicInfo info, string newDesc, string changeDesc)
        {
            // IP 冲突检查
            string ip = _txtNicIp.Text.Trim();
            if (ip.Length > 0 && !_rdoNicDhcp.Checked)
            {
                try
                {
                    var reply = new System.Net.NetworkInformation.Ping().Send(ip, 800);
                    if (reply.Status == System.Net.NetworkInformation.IPStatus.Success)
                    {
                        DialogResult dr = MessageBox.Show(this,
                            "警告：新 IP " + ip + " 已经有设备在回应（延迟 " + reply.RoundtripTime + " ms），\n" +
                            "可能与现有设备冲突。\n\n仍然要继续吗？",
                            "IP 可能已被占用", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                        if (dr != DialogResult.Yes) return false;
                    }
                }
                catch { }
            }

            string warn = info.IsUp
                ? "\n\n【重要】该网卡当前处于连接状态，修改 IP/网关会立即中断你现在的网络连接。\n" +
                  "如果这台机器你是靠它远程操作的，请确保有办法恢复，否则可能再也连不上。"
                : "";

            DialogResult r = MessageBox.Show(this,
                "网卡：" + info.Name + "\n\n" +
                "【修改前】\n" + DescribeNic(info) + "\n\n" +
                "【将改为】\n" + newDesc + "\n\n" +
                "操作：" + changeDesc + warn + "\n\n确定要执行吗？",
                "确认修改网卡配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            return r == DialogResult.Yes;
        }

        private static string DescribeNic(NicInfo info)
        {
            var sb = new StringBuilder();
            sb.Append("获取方式：").Append(info.DhcpEnabled ? "DHCP" : "静态").Append("\n");
            for (int i = 0; i < info.Ips.Count; i++)
                sb.Append("IP：").Append(info.Ips[i].Address).Append(" / ").Append(info.Ips[i].Mask).Append("\n");
            sb.Append("网关：").Append(info.Gateway.Length > 0 ? info.Gateway : "(无)").Append("\n");
            sb.Append("DNS ：").Append(info.Dns.Count > 0 ? string.Join(", ", info.Dns.ToArray()) : "(无)");
            return sb.ToString();
        }

        private static string DescribeNic(NicConfigData d)
        {
            var sb = new StringBuilder();
            sb.Append("获取方式：").Append(d.Dhcp ? "DHCP" : "静态").Append("\n");
            for (int i = 0; i < d.Ips.Count; i++)
                sb.Append("IP：").Append(d.Ips[i].Address).Append(" / ").Append(d.Ips[i].Mask).Append("\n");
            sb.Append("网关：").Append(d.Gateway.Length > 0 ? d.Gateway : "(无)").Append("\n");
            sb.Append("DNS ：").Append(d.Dns.Count > 0 ? string.Join(", ", d.Dns.ToArray()) : "(无)");
            return sb.ToString();
        }

        private void OnNicApply(object sender, EventArgs e)
        {
            if (_cboNic.SelectedIndex < 0) { Warn("请先选择网卡。", MessageBoxIcon.Information); return; }
            string name = _cboNic.SelectedItem.ToString();
            NicInfo info = NicConfig.Read(name);
            if (info == null) { Warn("读取网卡信息失败。", MessageBoxIcon.Error); return; }

            var op = new NicPendingOp();
            op.Adapter = name;

            string newDesc;
            if (_rdoNicDhcp.Checked)
            {
                op.Action = "dhcp";
                newDesc = "获取方式：DHCP 自动获取（原有静态地址将被清除）";
            }
            else
            {
                string ip = _txtNicIp.Text.Trim();
                string mask = _txtNicMask.Text.Trim();
                string gw = _txtNicGw.Text.Trim();
                if (ip.Length == 0) { Warn("请填写 IP 地址。", MessageBoxIcon.Information); return; }
                if (mask.Length == 0) { Warn("请填写子网掩码。", MessageBoxIcon.Information); return; }
                System.Net.IPAddress ipObj;
                if (!System.Net.IPAddress.TryParse(ip, out ipObj)) { Warn("IP 地址格式非法。", MessageBoxIcon.Error); return; }
                op.Action = "static";
                op.Ip = ip;
                op.Mask = mask;
                op.Gateway = gw;
                newDesc = "IP：" + ip + " / " + mask + "\n网关：" + (gw.Length > 0 ? gw : "(无)") +
                           "\n（原有其它地址将被清除）";
            }

            if (!ConfirmNicChange(info, newDesc, "应用新配置")) return;

            // 先备份
            string backup = NicConfig.SaveBackup(info);
            if (backup != null) _lblNicMsg.Text = "已备份原配置: " + Path.GetFileName(backup);

            // DNS 单独执行
            string dns = _txtNicDns.Text.Trim();
            if (dns.Length > 0 || _chkNicDnsDhcp.Checked)
            {
                var dnsOp = new NicPendingOp();
                dnsOp.Action = "dns";
                dnsOp.Adapter = name;
                dnsOp.DhcpDns = _chkNicDnsDhcp.Checked;
                if (dns.Length > 0) dnsOp.Dns.Add(dns);
                string e1 = Elevation.ApplyWithElevation(dnsOp, null);
                if (e1 != null && e1 != "__ELEVATED__") _lblNicMsg.Text = "DNS 设置失败: " + e1;
            }

            string err = Elevation.ApplyWithElevation(op, null);
            if (err == "__ELEVATED__")
            {
                _lblNicMsg.Text = "正在提权执行，请在新弹出的 UAC 窗口选择“是”";
                MessageBox.Show(this, "需要管理员权限，已弹出 UAC 提权窗口。\n请在弹窗中选择“是”，修改会在提权后的窗口中完成。",
                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (err != null)
            {
                Warn("修改失败：\n" + err, MessageBoxIcon.Error);
                LoadNicList();
                return;
            }
            _lblNicMsg.Text = "修改成功";
            MessageBox.Show(this, "修改成功。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadNicList();
        }

        private void OnNicAddIp(object sender, EventArgs e)
        {
            if (_cboNic.SelectedIndex < 0) { Warn("请先选择网卡。", MessageBoxIcon.Information); return; }
            string name = _cboNic.SelectedItem.ToString();
            NicInfo info = NicConfig.Read(name);
            if (info == null) { Warn("读取网卡信息失败。", MessageBoxIcon.Error); return; }

            string ip = _txtNicIp.Text.Trim();
            string mask = _txtNicMask.Text.Trim();
            if (ip.Length == 0) { Warn("请先在上面填写要添加的 IP 地址。", MessageBoxIcon.Information); return; }
            if (mask.Length == 0) { Warn("请填写子网掩码。", MessageBoxIcon.Information); return; }

            for (int i = 0; i < info.Ips.Count; i++)
                if (info.Ips[i].Address == ip)
                {
                    Warn("该网卡上已经有这个 IP 了。", MessageBoxIcon.Information);
                    return;
                }

            if (!ConfirmNicChange(info, "新增 IP：" + ip + " / " + mask + "（其它地址保持不变）", "添加一个 IP")) return;

            string backup = NicConfig.SaveBackup(info);
            if (backup != null) _lblNicMsg.Text = "已备份原配置: " + Path.GetFileName(backup);

            var op = new NicPendingOp();
            op.Action = "addip";
            op.Adapter = name;
            op.Ip = ip;
            op.Mask = mask;

            string err = Elevation.ApplyWithElevation(op, null);
            if (err == "__ELEVATED__")
            {
                MessageBox.Show(this, "需要管理员权限，已弹出 UAC 提权窗口，请选择“是”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (err != null) { Warn("添加失败：\n" + err, MessageBoxIcon.Error); LoadNicList(); return; }
            _lblNicMsg.Text = "已添加 IP " + ip;
            LoadNicList();
        }

        private void OnNicDelIp(object sender, EventArgs e)
        {
            if (_cboNic.SelectedIndex < 0) { Warn("请先选择网卡。", MessageBoxIcon.Information); return; }
            string name = _cboNic.SelectedItem.ToString();
            if (_cboNicIp.SelectedIndex < 0) { Warn("请先在下拉框里选择要删除的 IP。", MessageBoxIcon.Information); return; }
            string ip = _cboNicIp.SelectedItem.ToString();

            NicInfo info = NicConfig.Read(name);
            if (info == null) { Warn("读取网卡信息失败。", MessageBoxIcon.Error); return; }

            if (!ConfirmNicChange(info, "删除 IP：" + ip, "删除一个 IP")) return;

            string backup = NicConfig.SaveBackup(info);
            if (backup != null) _lblNicMsg.Text = "已备份原配置: " + Path.GetFileName(backup);

            var op = new NicPendingOp();
            op.Action = "delip";
            op.Adapter = name;
            op.Ip = ip;

            string err = Elevation.ApplyWithElevation(op, null);
            if (err == "__ELEVATED__")
            {
                MessageBox.Show(this, "需要管理员权限，已弹出 UAC 提权窗口，请选择“是”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (err != null) { Warn("删除失败：\n" + err, MessageBoxIcon.Error); LoadNicList(); return; }
            _lblNicMsg.Text = "已删除 IP " + ip;
            LoadNicList();
        }

        private void OnNicRestore(object sender, EventArgs e)
        {
            if (_cboNic.SelectedIndex < 0) { Warn("请先选择网卡。", MessageBoxIcon.Information); return; }
            string name = _cboNic.SelectedItem.ToString();
            List<string> backups = NicConfig.ListBackups(name);
            if (backups.Count == 0)
            {
                Warn("没有找到该网卡的备份记录。\n\n备份会在每次修改前自动生成。", MessageBoxIcon.Information);
                return;
            }

            string newest = backups[0];
            NicConfigData d = NicConfig.LoadBackup(newest);
            NicInfo info = NicConfig.Read(name);

            DialogResult r = MessageBox.Show(this,
                "将用最近的备份恢复配置：\n\n" +
                "备份文件：" + Path.GetFileName(newest) + "\n\n" +
                "备份内容：\n" + DescribeNic(d) + "\n\n" +
                (info != null ? "当前配置：\n" + DescribeNic(info) : "") +
                "\n\n确定要恢复吗？",
                "恢复原配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            var op = new NicPendingOp();
            op.Action = "restore";
            op.Adapter = name;
            op.BackupPath = newest;

            string err = Elevation.ApplyWithElevation(op, null);
            if (err == "__ELEVATED__")
            {
                MessageBox.Show(this, "需要管理员权限，已弹出 UAC 提权窗口，请选择“是”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (err != null) { Warn("恢复失败：\n" + err, MessageBoxIcon.Error); LoadNicList(); return; }
            _lblNicMsg.Text = "已恢复原配置";
            MessageBox.Show(this, "已恢复为备份中的配置。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadNicList();
        }

        // ------------------------------------------------------------------
        // 内部测试入口（不影响正常使用的界面）
        // ------------------------------------------------------------------
        internal bool SuppressDialogs = false;      // 自动化测试用：抑制模态提示框
        internal bool AutoConfirmArp = false;       // 自动化测试用：自动确认 ARP 扫描
        internal bool IsRunning { get { return _running; } }
        internal int GridRowCount { get { return _grid.Rows.Count; } }
        internal List<ProbeResultRow> AllRows { get { return _allRows; } }
        internal string SummaryText { get { return _lblSummary.Text; } }
        internal int SheetCount() { return _cboSheet.Items.Count; }
        internal int DetectedColumn() { return _detectedColumn; }
        internal int TargetCount() { return _lastTargetCount; }

        // 扫描相关（供自动化测试）
        internal bool ScanIsRunning { get { return _scanRunning; } }
        internal int ScanGridRowCount { get { return _gridScan.Rows.Count; } }
        internal int ScanLiveCount { get { return _scanLive.Count; } }
        internal string ScanSummary { get { return _lblScanSummary.Text; } }
        internal void SetScanRange(string range) { _txtScanRange.Text = range; }

        // ARP / 嗅探（供自动化测试）
        internal void SetArpRange(string range) { _txtArpRange.Text = range; }
        /// <summary>仅用于生成截图时显示中性路径（不改动真实文件路径）</summary>
        internal void SetDisplayedFilePath(string shown) { _txtFile.Text = shown; }
        internal bool ArpRunning { get { return _arpRunning; } }
        internal int ArpResultCount { get { return _arpResults.Count; } }
        internal string ArpSummary { get { return _lblArpSummary.Text; } }
        // 单 IP 测试 / 网卡选择（供自动化测试）
        internal void SetSingleIp(string ip) { _txtSingleIp.Text = ip; }
        internal bool SingleRunning { get { return _singleRunning; } }
        internal int SingleRowCount { get { return _gridSingle.Rows.Count; } }
        internal string SingleResultText()
        {
            if (_gridSingle.Rows.Count == 0) return "";
            return _gridSingle.Rows[0].Cells[2].Value == null ? "" : _gridSingle.Rows[0].Cells[2].Value.ToString();
        }
        internal int AdapterCount() { return _cboAdapter.Items.Count; }
        internal int NicCount() { return _cboNic.Items.Count; }
        internal string NicInfoText() { return _txtNicInfo.Text; }
        internal bool TraceRunning { get { return _traceRunning; } }
        internal int TraceRowCount { get { return _gridTrace.Rows.Count; } }
        internal string TraceFirstIp()
        {
            if (_gridTrace.Rows.Count == 0) return "";
            return _gridTrace.Rows[0].Cells[1].Value == null ? "" : _gridTrace.Rows[0].Cells[1].Value.ToString();
        }

        internal void SetSniffAdapter(string name)
        {
            int i = _adapterNames.IndexOf(name);
            if (i >= 0 && _cboAdapter.SelectedIndex != i) _cboAdapter.SelectedIndex = i;
        }

        internal void SetAdapter(string name)
        {
            SetSniffAdapter(name);
        }

        private bool Warn(string msg, MessageBoxIcon icon)
        {
            if (!SuppressDialogs)
                MessageBox.Show(this, msg, "提示", MessageBoxButtons.OK, icon);
            return false;
        }

        /// <summary>粘贴列表的小窗口</summary>
        private class PasteForm : Form
        {
            public string Content { get { return _box.Text; } }
            private TextBox _box;

            public PasteForm()
            {
                Text = "粘贴 IP 列表";
                ClientSize = new Size(560, 360);
                StartPosition = FormStartPosition.CenterParent;
                MinimumSize = new Size(420, 280);
                Font = new Font("Microsoft YaHei UI", 9F);

                var tip = new Label
                {
                    Text = "每行一个 IP，或用逗号分隔。也支持 192.168.1.0/24、192.168.1.1-192.168.1.50",
                    Location = new Point(12, 10),
                    AutoSize = true,
                    ForeColor = Color.Gray
                };
                Controls.Add(tip);

                _box = new TextBox
                {
                    Location = new Point(12, 34),
                    Size = new Size(536, 268),
                    Multiline = true,
                    ScrollBars = ScrollBars.Both,
                    WordWrap = false,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
                };
                Controls.Add(_box);

                var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Location = new Point(388, 312), Width = 76, Height = 28 };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(472, 312), Width = 76, Height = 28 };
                Controls.Add(ok);
                Controls.Add(cancel);
                AcceptButton = ok;
                CancelButton = cancel;
            }
        }
    }
}
