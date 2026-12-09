using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ATrustAutoLogin
{
    public class SettingsForm : Form
    {
        private readonly AutoLoginEngine _engine;
        private readonly Func<AppConfig> _getConfig;
        private readonly Action<AppConfig> _saveConfig;
        private readonly Func<IList<string>> _getLogs;
        private readonly Action _clearLogs;
        private readonly string _exePath;

        private TabControl _tabs;

        // Tab 1 controls
        private TextBox _txtTargetUrl;
        private TextBox _txtUsername;
        private TextBox _txtPassword;
        private CheckBox _chkShowPwd;
        private CheckBox _chkEnabled;
        private CheckBox _chkFillUser;
        private CheckBox _chkOverwriteUser;
        private CheckBox _chkAutoClick;
        private CheckBox _chkMidnightAutoClick;
        private CheckBox _chkEnterFallback;
        private CheckBox _chkHotkey;
        private CheckBox _chkAutoStart;
        private NumericUpDown _numPollMs;
        private NumericUpDown _numCooldownSec;
        private TextBox _txtProcKeywords;
        private TextBox _txtTitleKeywords;
        private Label _lblStatus;

        // Tab 2 controls
        private TextBox _txtInspectOutput;
        private CheckBox _chkEnableCoordFallback;
        private Label _lblCoordSummary;
        private double _fbUserX, _fbUserY;
        private double _fbPwdX, _fbPwdY;
        private double _fbLoginX, _fbLoginY;

        // Tab 3 controls
        private TextBox _txtLogs;

        public SettingsForm(
            AutoLoginEngine engine,
            Func<AppConfig> getConfig,
            Action<AppConfig> saveConfig,
            Func<IList<string>> getLogs,
            Action clearLogs,
            string exePath)
        {
            _engine = engine;
            _getConfig = getConfig;
            _saveConfig = saveConfig;
            _getLogs = getLogs;
            _clearLogs = clearLogs;
            _exePath = exePath;

            InitializeUi();
            LoadFromConfig(_getConfig());
            RefreshLogs();
        }

        public void SelectTab(int index)
        {
            if (index >= 0 && index < _tabs.TabPages.Count)
            {
                _tabs.SelectedIndex = index;
            }
        }

        public void RunInspectionNow()
        {
            SelectTab(1);
            DoInspect();
        }

        public void AppendLogLine(string line)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (_txtLogs != null && !_txtLogs.IsDisposed)
                    {
                        _txtLogs.AppendText(line + Environment.NewLine);
                    }
                }));
            }
            catch { }
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "aTrust 自动登录助手 - 设置";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterScreen;

            // Scale initial size sensibly with current screen DPI
            float dpiScale = 1.0f;
            using (Graphics g = CreateGraphics())
            {
                dpiScale = g.DpiX / 96.0f;
            }
            Size = new Size((int)(760 * dpiScale), (int)(680 * dpiScale));
            MinimumSize = new Size((int)(660 * dpiScale), (int)(560 * dpiScale));

            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6)
            };

            var tabMain = new TabPage("账号与常规设置") { BackColor = SystemColors.Control };
            var tabInspect = new TabPage("窗口探测与回退校准") { BackColor = SystemColors.Control };
            var tabLogs = new TabPage("运行日志") { BackColor = SystemColors.Control };

            BuildMainTab(tabMain);
            BuildInspectTab(tabInspect);
            BuildLogsTab(tabLogs);

            _tabs.TabPages.Add(tabMain);
            _tabs.TabPages.Add(tabInspect);
            _tabs.TabPages.Add(tabLogs);

            // Bottom action bar using TableLayoutPanel so buttons NEVER clip at any DPI
            var bottomBar = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(12, 8, 12, 10),
                BackColor = SystemColors.Control
            };
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblStatus = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.FromArgb(40, 100, 160),
                Text = "密码使用 Windows DPAPI 本地加密保存",
                Margin = new Padding(0, 6, 12, 6)
            };

            var btnFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0)
            };

            var btnTrigger = new Button
            {
                Text = "立即登录一次",
                AutoSize = true,
                Padding = new Padding(10, 5, 10, 5),
                Margin = new Padding(0, 0, 8, 0)
            };
            btnTrigger.Click += (s, e) =>
            {
                if (SaveCurrentToStore(showSavedPopup: false))
                {
                    _engine.TriggerManualLogin();
                }
            };

            var btnSave = new Button
            {
                Text = "保存配置",
                AutoSize = true,
                Padding = new Padding(14, 5, 14, 5),
                Margin = new Padding(0, 0, 8, 0),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += (s, e) => SaveCurrentToStore(showSavedPopup: true);

            var btnClose = new Button
            {
                Text = "隐藏到托盘",
                AutoSize = true,
                Padding = new Padding(10, 5, 10, 5),
                Margin = new Padding(0)
            };
            btnClose.Click += (s, e) => Hide();

            btnFlow.Controls.Add(btnTrigger);
            btnFlow.Controls.Add(btnSave);
            btnFlow.Controls.Add(btnClose);

            bottomBar.Controls.Add(_lblStatus, 0, 0);
            bottomBar.Controls.Add(btnFlow, 1, 0);

            var sepLine = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 1,
                BackColor = Color.LightGray
            };

            Controls.Add(_tabs);
            Controls.Add(sepLine);
            Controls.Add(bottomBar);
        }

        private void BuildMainTab(TabPage tab)
        {
            var scrollHost = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(10)
            };

            var rootStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 0, 6, 8)
            };
            rootStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // ===== Group 1: Credentials =====
            var grpCred = new GroupBox
            {
                Text = "登录凭据（Windows DPAPI 加密存储，不存明文）",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 0, 10)
            };

            var credGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 4
            };
            credGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            credGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            credGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            // Row 0: Target URL
            credGrid.Controls.Add(MakeFieldLabel("接入地址："), 0, 0);
            _txtTargetUrl = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            credGrid.Controls.Add(_txtTargetUrl, 1, 0);
            credGrid.SetColumnSpan(_txtTargetUrl, 2);

            // Row 1: Username + checkboxes
            credGrid.Controls.Add(MakeFieldLabel("用户名(可选)："), 0, 1);
            _txtUsername = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 8, 4) };
            credGrid.Controls.Add(_txtUsername, 1, 1);

            var userOpts = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 3, 0, 0)
            };
            _chkFillUser = new CheckBox { Text = "自动填用户名", AutoSize = true, Margin = new Padding(0, 2, 10, 2) };
            _chkOverwriteUser = new CheckBox { Text = "覆盖已有内容", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
            userOpts.Controls.Add(_chkFillUser);
            userOpts.Controls.Add(_chkOverwriteUser);
            credGrid.Controls.Add(userOpts, 2, 1);

            // Row 2: Password + show password
            credGrid.Controls.Add(MakeFieldLabel("登录密码："), 0, 2);
            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true, Margin = new Padding(4, 4, 8, 4) };
            credGrid.Controls.Add(_txtPassword, 1, 2);

            _chkShowPwd = new CheckBox { Text = "显示密码", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 0, 0) };
            _chkShowPwd.CheckedChanged += (s, e) => _txtPassword.UseSystemPasswordChar = !_chkShowPwd.Checked;
            credGrid.Controls.Add(_chkShowPwd, 2, 2);

            // Row 3: Tip
            var lblCredTip = new Label
            {
                Text = "说明：如果 aTrust 已记住用户名，只填密码即可；本工具采用 Unicode 底层按键输入，不受中文输入法影响且不占用剪贴板。",
                AutoSize = true,
                MaximumSize = new Size(0, 0),
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray,
                Margin = new Padding(4, 6, 4, 2)
            };
            credGrid.Controls.Add(lblCredTip, 0, 3);
            credGrid.SetColumnSpan(lblCredTip, 3);

            grpCred.Controls.Add(credGrid);

            // ===== Group 2: Behavior & 2FA =====
            var grpBehavior = new GroupBox
            {
                Text = "自动登录与凌晨短信二次验证策略",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0, 0, 0, 10)
            };

            var behaviorStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1
            };
            behaviorStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            _chkEnabled = MakeOptionCheckBox("启用后台自动监控（打开 aTrust 登录框时自动填充）");
            _chkAutoClick = MakeOptionCheckBox("填写密码后自动点击“登录”按钮");
            _chkMidnightAutoClick = MakeOptionCheckBox("凌晨 00:00-06:00 自动点击登录以进入短信验证页（进入短信页后自动停止，由您手动输验证码）");
            _chkEnterFallback = MakeOptionCheckBox("未识别到登录按钮时，自动按回车键（Enter）提交");
            _chkHotkey = MakeOptionCheckBox("启用全局快捷键 Ctrl+Alt+L 手动立即触发填写");
            _chkAutoStart = MakeOptionCheckBox("随 Windows 开机自动启动（最小化到系统托盘）");

            behaviorStack.Controls.Add(_chkEnabled);
            behaviorStack.Controls.Add(_chkAutoClick);
            behaviorStack.Controls.Add(_chkMidnightAutoClick);
            behaviorStack.Controls.Add(_chkEnterFallback);
            behaviorStack.Controls.Add(_chkHotkey);
            behaviorStack.Controls.Add(_chkAutoStart);

            grpBehavior.Controls.Add(behaviorStack);

            // ===== Group 3: Window matching & protection =====
            var grpMatch = new GroupBox
            {
                Text = "窗口匹配与防锁定保护（通常保持默认即可）",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 8, 10, 10),
                Margin = new Padding(0)
            };

            var matchGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 3
            };
            matchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            matchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            matchGrid.Controls.Add(MakeFieldLabel("进程名关键词："), 0, 0);
            _txtProcKeywords = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            matchGrid.Controls.Add(_txtProcKeywords, 1, 0);

            matchGrid.Controls.Add(MakeFieldLabel("窗口标题关键词："), 0, 1);
            _txtTitleKeywords = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            matchGrid.Controls.Add(_txtTitleKeywords, 1, 1);

            var timingFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0, 6, 0, 0)
            };

            timingFlow.Controls.Add(new Label { Text = "扫描间隔(ms)：", AutoSize = true, Margin = new Padding(4, 6, 4, 4) });
            _numPollMs = new NumericUpDown { Width = 86, Minimum = 300, Maximum = 10000, Increment = 100, Margin = new Padding(0, 3, 18, 3) };
            timingFlow.Controls.Add(_numPollMs);

            timingFlow.Controls.Add(new Label { Text = "冷却时间(秒)：", AutoSize = true, Margin = new Padding(0, 6, 4, 4) });
            _numCooldownSec = new NumericUpDown { Width = 76, Minimum = 5, Maximum = 300, Increment = 5, Margin = new Padding(0, 3, 18, 3) };
            timingFlow.Controls.Add(_numCooldownSec);

            var btnResetGuard = new Button
            {
                Text = "解除防锁定保护",
                AutoSize = true,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0, 1, 0, 1)
            };
            btnResetGuard.Click += (s, e) =>
            {
                _engine.ResetGuard();
                _lblStatus.Text = "已解除防锁定与冷却保护";
            };
            timingFlow.Controls.Add(btnResetGuard);

            matchGrid.Controls.Add(timingFlow, 0, 2);
            matchGrid.SetColumnSpan(timingFlow, 2);

            grpMatch.Controls.Add(matchGrid);

            rootStack.Controls.Add(grpCred, 0, 0);
            rootStack.Controls.Add(grpBehavior, 0, 1);
            rootStack.Controls.Add(grpMatch, 0, 2);

            scrollHost.Controls.Add(rootStack);
            tab.Controls.Add(scrollHost);
        }

        private void BuildInspectTab(TabPage tab)
        {
            var topStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Padding = new Padding(10, 10, 10, 6)
            };
            topStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var lblTip = new Label
            {
                Text = "使用方法：请先打开 aTrust 并停留在密码登录页面，点击“探测当前 aTrust 窗口”验证控件识别结果。\r\n" +
                       "如果 UIA3 显示 Edit=0（少数旧版内置网页未开放辅助功能树），可启用下方“坐标回退模式”做一次 3 秒校准。",
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 8)
            };

            var row1 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 0, 0, 6)
            };

            var btnInspect = new Button
            {
                Text = "探测当前 aTrust 窗口",
                AutoSize = true,
                Padding = new Padding(10, 5, 10, 5),
                Margin = new Padding(0, 0, 12, 4),
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnInspect.FlatAppearance.BorderSize = 0;
            btnInspect.Click += (s, e) => DoInspect();

            _chkEnableCoordFallback = new CheckBox
            {
                Text = "启用坐标回退模式（仅当 UIA3 识别不到输入框时生效）",
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 4)
            };

            row1.Controls.Add(btnInspect);
            row1.Controls.Add(_chkEnableCoordFallback);

            var row2 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 0, 0, 4)
            };

            var btnCapUser = new Button { Text = "3秒捕获: 用户名框", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 8, 4) };
            btnCapUser.Click += (s, e) => CaptureRelativePoint("用户名框", (rx, ry) => { _fbUserX = rx; _fbUserY = ry; });

            var btnCapPwd = new Button { Text = "3秒捕获: 密码框", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 8, 4) };
            btnCapPwd.Click += (s, e) => CaptureRelativePoint("密码框", (rx, ry) => { _fbPwdX = rx; _fbPwdY = ry; });

            var btnCapLogin = new Button { Text = "3秒捕获: 登录按钮", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 8, 4) };
            btnCapLogin.Click += (s, e) => CaptureRelativePoint("登录按钮", (rx, ry) => { _fbLoginX = rx; _fbLoginY = ry; });

            var btnClearCoord = new Button { Text = "清空坐标", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 0, 4) };
            btnClearCoord.Click += (s, e) =>
            {
                _fbUserX = _fbUserY = _fbPwdX = _fbPwdY = _fbLoginX = _fbLoginY = 0;
                UpdateCoordSummaryLabel();
            };

            row2.Controls.AddRange(new Control[] { btnCapUser, btnCapPwd, btnCapLogin, btnClearCoord });

            _lblCoordSummary = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 2, 0, 4)
            };

            topStack.Controls.Add(lblTip);
            topStack.Controls.Add(row1);
            topStack.Controls.Add(row2);
            topStack.Controls.Add(_lblCoordSummary);

            _txtInspectOutput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White
            };

            tab.Controls.Add(_txtInspectOutput);
            tab.Controls.Add(topStack);
        }

        private void BuildLogsTab(TabPage tab)
        {
            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 8, 10, 6)
            };
            var btnClear = new Button
            {
                Text = "清空日志",
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4)
            };
            btnClear.Click += (s, e) =>
            {
                _clearLogs();
                _txtLogs.Clear();
            };
            topBar.Controls.Add(btnClear);

            _txtLogs = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White
            };

            tab.Controls.Add(_txtLogs);
            tab.Controls.Add(topBar);
        }

        private static Label MakeFieldLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(4, 7, 6, 4)
            };
        }

        private static CheckBox MakeOptionCheckBox(string text)
        {
            return new CheckBox
            {
                Text = text,
                AutoSize = true,
                Margin = new Padding(4, 3, 4, 3)
            };
        }

        private void LoadFromConfig(AppConfig cfg)
        {
            _txtTargetUrl.Text = cfg.TargetUrl;
            _txtUsername.Text = cfg.Username;
            _txtPassword.Text = cfg.Password;
            _chkEnabled.Checked = cfg.Enabled;
            _chkFillUser.Checked = cfg.FillUsername;
            _chkOverwriteUser.Checked = cfg.OverwriteUsername;
            _chkAutoClick.Checked = cfg.AutoClickLogin;
            _chkMidnightAutoClick.Checked = cfg.MidnightAutoClickLogin;
            _chkEnterFallback.Checked = cfg.PressEnterFallback;
            _chkHotkey.Checked = cfg.EnableHotkey;
            _chkAutoStart.Checked = ConfigStore.IsAutoStartEnabled();
            _numPollMs.Value = Math.Max(300, Math.Min(10000, cfg.PollIntervalMs));
            _numCooldownSec.Value = Math.Max(5, Math.Min(300, cfg.CooldownSeconds));
            _txtProcKeywords.Text = cfg.ProcessKeywords;
            _txtTitleKeywords.Text = cfg.TitleKeywords;

            _chkEnableCoordFallback.Checked = cfg.EnableCoordinateFallback;
            _fbUserX = cfg.FallbackUsernameRelX;
            _fbUserY = cfg.FallbackUsernameRelY;
            _fbPwdX = cfg.FallbackPasswordRelX;
            _fbPwdY = cfg.FallbackPasswordRelY;
            _fbLoginX = cfg.FallbackLoginRelX;
            _fbLoginY = cfg.FallbackLoginRelY;
            UpdateCoordSummaryLabel();
        }

        private AppConfig CollectConfigFromUi()
        {
            return new AppConfig
            {
                Enabled = _chkEnabled.Checked,
                TargetUrl = _txtTargetUrl.Text.Trim(),
                Username = _txtUsername.Text.Trim(),
                Password = _txtPassword.Text,
                FillUsername = _chkFillUser.Checked,
                OverwriteUsername = _chkOverwriteUser.Checked,
                AutoClickLogin = _chkAutoClick.Checked,
                MidnightAutoClickLogin = _chkMidnightAutoClick.Checked,
                PressEnterFallback = _chkEnterFallback.Checked,
                EnableHotkey = _chkHotkey.Checked,
                PollIntervalMs = (int)_numPollMs.Value,
                CooldownSeconds = (int)_numCooldownSec.Value,
                ProcessKeywords = _txtProcKeywords.Text.Trim(),
                TitleKeywords = _txtTitleKeywords.Text.Trim(),
                EnableCoordinateFallback = _chkEnableCoordFallback.Checked,
                FallbackUsernameRelX = _fbUserX,
                FallbackUsernameRelY = _fbUserY,
                FallbackPasswordRelX = _fbPwdX,
                FallbackPasswordRelY = _fbPwdY,
                FallbackLoginRelX = _fbLoginX,
                FallbackLoginRelY = _fbLoginY
            };
        }

        private bool SaveCurrentToStore(bool showSavedPopup)
        {
            var cfg = CollectConfigFromUi();
            if (string.IsNullOrEmpty(cfg.Password))
            {
                MessageBox.Show(this, "请先填写登录密码。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            try
            {
                _saveConfig(cfg);
                ConfigStore.SetAutoStart(_chkAutoStart.Checked, _exePath);
                _lblStatus.Text = "已加密保存 (" + DateTime.Now.ToString("HH:mm:ss") + ")";
                if (showSavedPopup)
                {
                    MessageBox.Show(this, "配置已使用 Windows DPAPI 加密保存并立即生效！\n你可以关闭此窗口，助手将在右下角系统托盘持续运行。", "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存配置失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void DoInspect()
        {
            var cfg = CollectConfigFromUi();
            _txtInspectOutput.Text = "正在扫描窗口和 UIA3 控件树，请稍候...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string report = _engine.BuildInspectionReport(cfg);
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke((Action)(() => _txtInspectOutput.Text = report));
                }
            });
        }

        private void CaptureRelativePoint(string targetLabel, Action<double, double> onCaptured)
        {
            var cfg = CollectConfigFromUi();
            _lblStatus.Text = "请在 3 秒内将鼠标停留在 aTrust 窗口的【" + targetLabel + "】上...";
            _txtInspectOutput.Text = "倒计时开始：请在 3 秒内将鼠标悬停在 aTrust 窗口内的【" + targetLabel + "】位置（无需点击）...";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                for (int sec = 3; sec >= 1; sec--)
                {
                    int s = sec;
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(() => _lblStatus.Text = string.Format("倒计时 {0} 秒：请将鼠标悬停在【{1}】...", s, targetLabel)));
                    }
                    Thread.Sleep(1000);
                }

                NativeMethods.POINT pt;
                NativeMethods.GetCursorPos(out pt);
                var candidates = _engine.FindCandidateWindows(cfg);

                WindowInfo hit = candidates.FirstOrDefault(w =>
                    pt.X >= w.Rect.Left && pt.X <= w.Rect.Right &&
                    pt.Y >= w.Rect.Top && pt.Y <= w.Rect.Bottom);

                if (hit == null && candidates.Count > 0)
                {
                    hit = candidates[0];
                }

                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (hit == null || hit.Rect.Width <= 0 || hit.Rect.Height <= 0)
                        {
                            _lblStatus.Text = "捕获失败：未找到匹配的 aTrust 窗口";
                            _txtInspectOutput.Text = "捕获失败：当前未检测到匹配的 aTrust 窗口，请先打开 aTrust 并确认进程/标题关键词。";
                            return;
                        }

                        double rx = Math.Max(0.01, Math.Min(0.99, (double)(pt.X - hit.Rect.Left) / hit.Rect.Width));
                        double ry = Math.Max(0.01, Math.Min(0.99, (double)(pt.Y - hit.Rect.Top) / hit.Rect.Height));
                        onCaptured(rx, ry);
                        _chkEnableCoordFallback.Checked = true;
                        UpdateCoordSummaryLabel();
                        _lblStatus.Text = string.Format("已捕获【{0}】相对坐标 ({1:P1}, {2:P1})，请记得点“保存配置”", targetLabel, rx, ry);
                        _txtInspectOutput.Text = string.Format(
                            "捕获成功！\r\n目标窗口: \"{0}\" ({1})\r\n鼠标屏幕坐标: ({2}, {3})\r\n相对窗口比例: ({4:F4}, {5:F4})\r\n请点击右下角“保存配置”使其生效。",
                            hit.Title, hit.ProcessName, pt.X, pt.Y, rx, ry);
                    }));
                }
            });
        }

        private void UpdateCoordSummaryLabel()
        {
            _lblCoordSummary.Text = string.Format(
                "已校准相对坐标 -> 用户名:({0:P0},{1:P0})  密码:({2:P0},{3:P0})  登录按钮:({4:P0},{5:P0})",
                _fbUserX, _fbUserY, _fbPwdX, _fbPwdY, _fbLoginX, _fbLoginY);
        }

        private void RefreshLogs()
        {
            var lines = _getLogs();
            _txtLogs.Text = string.Join(Environment.NewLine, lines) + (lines.Count > 0 ? Environment.NewLine : "");
            _txtLogs.SelectionStart = _txtLogs.Text.Length;
            _txtLogs.ScrollToCaret();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
