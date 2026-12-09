using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ATrustAutoLogin
{
    internal class HotkeyMessageWindow : NativeWindow, IDisposable
    {
        private const int HotkeyId = 0x4154; // "AT"
        private bool _registered;
        public event Action HotkeyPressed;

        public HotkeyMessageWindow()
        {
            CreateHandle(new CreateParams());
        }

        public void SetEnabled(bool enabled)
        {
            if (enabled && !_registered)
            {
                // Ctrl + Alt + L
                _registered = NativeMethods.RegisterHotKey(
                    Handle,
                    HotkeyId,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                    (uint)Keys.L);
            }
            else if (!enabled && _registered)
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyId);
                _registered = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                var h = HotkeyPressed;
                if (h != null) h();
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            SetEnabled(false);
            DestroyHandle();
        }
    }

    internal class TrayAppContext : ApplicationContext
    {
        private readonly object _logLock = new object();
        private readonly List<string> _logs = new List<string>();
        private AppConfig _config;
        private readonly AutoLoginEngine _engine;
        private readonly NotifyIcon _trayIcon;
        private readonly HotkeyMessageWindow _hotkeyWindow;
        private readonly ToolStripMenuItem _menuToggle;
        private SettingsForm _settingsForm;
        private readonly string _exePath;

        public TrayAppContext()
        {
            _exePath = Assembly.GetExecutingAssembly().Location;
            _config = ConfigStore.Load();
            _engine = new AutoLoginEngine(_config);
            _engine.LogMessage += OnLogMessage;
            _engine.NotifyUser += OnNotifyUser;

            _hotkeyWindow = new HotkeyMessageWindow();
            _hotkeyWindow.HotkeyPressed += () => _engine.TriggerManualLogin();
            _hotkeyWindow.SetEnabled(_config.EnableHotkey);

            var menu = new ContextMenuStrip();
            _menuToggle = new ToolStripMenuItem("启用自动登录")
            {
                Checked = _config.Enabled,
                CheckOnClick = true
            };
            _menuToggle.CheckedChanged += (s, e) =>
            {
                _config.Enabled = _menuToggle.Checked;
                ConfigStore.Save(_config);
                _engine.UpdateConfig(_config);
                UpdateTrayVisual();
            };

            var menuTrigger = new ToolStripMenuItem("立即执行一次登录 (Ctrl+Alt+L)");
            menuTrigger.Click += (s, e) => _engine.TriggerManualLogin();

            var menuInspect = new ToolStripMenuItem("探测当前 aTrust 窗口...");
            menuInspect.Click += (s, e) => OpenSettingsAndInspect();

            var menuSettings = new ToolStripMenuItem("打开设置...");
            menuSettings.Click += (s, e) => OpenSettings(0);

            var menuLogs = new ToolStripMenuItem("查看运行日志...");
            menuLogs.Click += (s, e) => OpenSettings(2);

            var menuExit = new ToolStripMenuItem("退出");
            menuExit.Click += (s, e) => ExitApplication();

            menu.Items.Add(_menuToggle);
            menu.Items.Add(menuTrigger);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(menuInspect);
            menu.Items.Add(menuSettings);
            menu.Items.Add(menuLogs);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(menuExit);

            _trayIcon = new NotifyIcon
            {
                Icon = CreateTrayIcon(_config.Enabled),
                ContextMenuStrip = menu,
                Visible = true,
                Text = "aTrust 自动登录助手"
            };
            _trayIcon.DoubleClick += (s, e) => OpenSettings(0);

            UpdateTrayVisual();
            _engine.Start();

            if (string.IsNullOrEmpty(_config.Password))
            {
                OnLogMessage("[" + DateTime.Now.ToString("HH:mm:ss") + "] 首次运行，请配置密码后点击保存。");
                OpenSettings(0);
            }
            else
            {
                _trayIcon.ShowBalloonTip(
                    2500,
                    "aTrust 自动登录助手已就绪",
                    "后台正在监听 aTrust 登录窗口（快捷键 Ctrl+Alt+L 可手动触发）。",
                    ToolTipIcon.Info);
            }
        }

        private void OnLogMessage(string line)
        {
            lock (_logLock)
            {
                _logs.Add(line);
                if (_logs.Count > 500)
                {
                    _logs.RemoveRange(0, _logs.Count - 500);
                }
            }
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.AppendLogLine(line);
            }
        }

        private void OnNotifyUser(string title, string message, bool isWarning)
        {
            try
            {
                _trayIcon.ShowBalloonTip(
                    4000,
                    title,
                    message,
                    isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            catch { }
        }

        private void OpenSettings(int tabIndex)
        {
            if (_settingsForm == null || _settingsForm.IsDisposed)
            {
                _settingsForm = new SettingsForm(
                    _engine,
                    () => _config.Clone(),
                    SaveUpdatedConfig,
                    () => { lock (_logLock) return new List<string>(_logs); },
                    () => { lock (_logLock) _logs.Clear(); },
                    _exePath);
            }

            _settingsForm.SelectTab(tabIndex);
            _settingsForm.Show();
            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }
            _settingsForm.Activate();
        }

        private void OpenSettingsAndInspect()
        {
            OpenSettings(1);
            _settingsForm.RunInspectionNow();
        }

        private void SaveUpdatedConfig(AppConfig updated)
        {
            _config = updated.Clone();
            ConfigStore.Save(_config);
            _engine.UpdateConfig(_config);
            _hotkeyWindow.SetEnabled(_config.EnableHotkey);
            _menuToggle.Checked = _config.Enabled;
            UpdateTrayVisual();
        }

        private void UpdateTrayVisual()
        {
            var old = _trayIcon.Icon;
            _trayIcon.Icon = CreateTrayIcon(_config.Enabled);
            if (old != null) old.Dispose();

            string state = _config.Enabled ? "运行中" : "已暂停";
            string admin = NativeMethods.IsCurrentProcessElevated() ? " [管理员]" : "";
            _trayIcon.Text = "aTrust 自动登录助手 - " + state + admin;
        }

        private static Icon CreateTrayIcon(bool enabled)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color bg = enabled ? Color.FromArgb(0, 120, 215) : Color.FromArgb(130, 130, 130);
                using (var brush = new SolidBrush(bg))
                {
                    Point[] shield = new[]
                    {
                        new Point(16, 2),
                        new Point(29, 7),
                        new Point(27, 19),
                        new Point(16, 30),
                        new Point(5, 19),
                        new Point(3, 7)
                    };
                    g.FillPolygon(brush, shield);
                }

                using (var pen = new Pen(Color.White, 2.5f))
                {
                    // Simple key / lock glyph inside the shield
                    g.DrawEllipse(pen, 11, 9, 10, 10);
                    g.DrawLine(pen, 16, 19, 16, 25);
                    g.DrawLine(pen, 16, 22, 20, 22);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        private void ExitApplication()
        {
            _trayIcon.Visible = false;
            _engine.Dispose();
            _hotkeyWindow.Dispose();
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Dispose();
            }
            _trayIcon.Dispose();
            ExitThread();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }

            if (args != null && args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                string outFile = args.Length > 1 ? args[1] : null;
                return RunSelfTest(outFile);
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\ATrustAutoLogin_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("aTrust 自动登录助手已经在后台运行，请查看任务栏右下角系统托盘图标。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayAppContext());
                return 0;
            }
        }

        private static int RunSelfTest(string outFile)
        {
            var sb = new System.Text.StringBuilder();
            Action<string> writeLine = line =>
            {
                sb.AppendLine(line);
                Console.WriteLine(line);
            };
            Action flush = () =>
            {
                if (!string.IsNullOrEmpty(outFile))
                {
                    File.WriteAllText(outFile, sb.ToString(), System.Text.Encoding.UTF8);
                }
            };

            try
            {
                // 1. Test DPAPI encrypted save/load round-trip in a temp file
                string tmpFile = Path.Combine(Path.GetTempPath(), "atrust_selftest_" + Guid.NewGuid().ToString("N") + ".dat");
                try
                {
                    var cfg = AppConfig.CreateDefault();
                    cfg.Username = "test.user@example.com";
                    cfg.Password = "P@ss!w0rd#2026_测试";
                    ConfigStore.Save(cfg, tmpFile);

                    byte[] raw = File.ReadAllBytes(tmpFile);
                    string rawText = System.Text.Encoding.UTF8.GetString(raw);
                    if (rawText.Contains(cfg.Password))
                    {
                        writeLine("FAIL: Password found in plaintext!");
                        flush();
                        return 1;
                    }

                    var loaded = ConfigStore.Load(tmpFile);
                    if (loaded.Username != cfg.Username || loaded.Password != cfg.Password)
                    {
                        writeLine("FAIL: DPAPI roundtrip mismatch!");
                        flush();
                        return 2;
                    }
                    writeLine("PASS: DPAPI encryption & config persistence verified.");
                }
                finally
                {
                    if (File.Exists(tmpFile)) File.Delete(tmpFile);
                }

                // 2. Verify native COM UIA3 (CUIAutomation8) initializes cleanly
                using (var engine = new AutoLoginEngine(AppConfig.CreateDefault()))
                {
                    if (!engine.VerifyUiaAvailable())
                    {
                        writeLine("FAIL: Native COM UIA3 engine failed to initialize!");
                        flush();
                        return 3;
                    }
                    writeLine("PASS: Native COM UIA3 (CUIAutomation8) initialized cleanly.");
                }

                // 3. Test LoginPageAnalysis classification logic across all key scenarios
                var mockWin = new WindowInfo
                {
                    Handle = IntPtr.Zero,
                    Title = "aTrust 零信任客户端",
                    ProcessName = "aTrustTray",
                    Rect = new NativeMethods.RECT { Left = 100, Top = 100, Right = 600, Bottom = 500 }
                };

                // Case A: Standard aTrust login page with extra decoy buttons ("扫码登录", "忘记密码")
                var loginNodes = new List<UiNodeSnapshot>
                {
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_TextControlTypeId, Name = "atrust.example.com:4430", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 130, Right = 450, Bottom = 155 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_EditControlTypeId, Name = "用户名", Value = "zhangsan", IsEnabled = true, IsPassword = false, Bounds = new NativeMethods.RECT { Left = 150, Top = 180, Right = 450, Bottom = 215 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_EditControlTypeId, Name = "密码", IsEnabled = true, IsPassword = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 230, Right = 450, Bottom = 265 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_ButtonControlTypeId, Name = "忘记密码", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 380, Top = 270, Right = 450, Bottom = 290 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_ButtonControlTypeId, Name = "登录", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 300, Right = 450, Bottom = 340 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_ButtonControlTypeId, Name = "扫码登录", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 360, Right = 260, Bottom = 390 } }
                };
                var resA = AutoLoginEngine.ClassifyNodes(mockWin, loginNodes, "https://atrust.example.com:4430");
                if (resA.UsernameNode == null || resA.ExistingUsername != "zhangsan" ||
                    resA.PasswordNode == null || resA.LoginButtonNode == null || resA.LoginButtonNode.Name != "登录" ||
                    !resA.HasTargetHostMention || resA.HasErrorText || resA.HasSms2Fa)
                {
                    writeLine("FAIL: Standard login page classification mismatch!");
                    flush();
                    return 4;
                }
                writeLine("PASS: Standard aTrust login page classification verified (username, password, login button, host match).");

                // Case B: Account lockout / wrong password error message detection
                var errNodes = new List<UiNodeSnapshot>(loginNodes)
                {
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_TextControlTypeId, Name = "用户名或密码错误，剩余3次机会", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 272, Right = 450, Bottom = 295 } }
                };
                var resB = AutoLoginEngine.ClassifyNodes(mockWin, errNodes, "https://atrust.example.com:4430");
                if (!resB.HasErrorText)
                {
                    writeLine("FAIL: Account lockout error protection failed!");
                    flush();
                    return 5;
                }
                writeLine("PASS: Account lockout error protection verified.");

                // Case C: Midnight SMS 2FA page (must detect SMS 2FA and MUST NOT confuse SMS box with password!)
                var smsNodes = new List<UiNodeSnapshot>
                {
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_TextControlTypeId, Name = "短信二次认证", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 140, Right = 450, Bottom = 165 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_EditControlTypeId, Name = "请输入短信验证码", IsEnabled = true, IsPassword = false, Bounds = new NativeMethods.RECT { Left = 150, Top = 200, Right = 340, Bottom = 235 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_ButtonControlTypeId, Name = "获取验证码", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 350, Top = 200, Right = 450, Bottom = 235 } },
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_ButtonControlTypeId, Name = "登录", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 280, Right = 450, Bottom = 320 } }
                };
                var resC = AutoLoginEngine.ClassifyNodes(mockWin, smsNodes, "https://atrust.example.com:4430");
                if (!resC.HasSms2Fa || resC.PasswordNode != null)
                {
                    writeLine("FAIL: Midnight SMS 2FA detection failed!");
                    flush();
                    return 6;
                }
                writeLine("PASS: Midnight SMS 2FA screen detection verified.");

                // Case D: Captcha guard (must detect captcha so auto-submit is suppressed)
                var captchaNodes = new List<UiNodeSnapshot>(loginNodes)
                {
                    new UiNodeSnapshot { ControlTypeId = AutoLoginEngine.UIA_TextControlTypeId, Name = "请完成图形验证码", IsEnabled = true, Bounds = new NativeMethods.RECT { Left = 150, Top = 270, Right = 300, Bottom = 295 } }
                };
                var resD = AutoLoginEngine.ClassifyNodes(mockWin, captchaNodes, "https://atrust.example.com:4430");
                if (!resD.HasCaptcha || resD.PasswordNode == null)
                {
                    writeLine("FAIL: Captcha guard detection failed!");
                    flush();
                    return 7;
                }
                writeLine("PASS: Captcha guard detection verified.");

                writeLine("ALL SELF-TESTS PASSED.");
                flush();
                return 0;
            }
            catch (Exception ex)
            {
                writeLine("SELFTEST EXCEPTION: " + ex);
                flush();
                return 99;
            }
        }
    }
}
