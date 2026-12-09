using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using UIAutomationClient;

namespace ATrustAutoLogin
{
    public class UiNodeSnapshot
    {
        public IUIAutomationElement Element { get; set; }
        public int ControlTypeId { get; set; }
        public string Name { get; set; }
        public string HelpText { get; set; }
        public string AutomationId { get; set; }
        public string AriaRole { get; set; }
        public string Value { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsPassword { get; set; }
        public bool IsOffscreen { get; set; }
        public NativeMethods.RECT Bounds { get; set; }

        public bool HasValidRect
        {
            get { return Bounds.Width > 1 && Bounds.Height > 1; }
        }
    }

    public class LoginPageAnalysis
    {
        public WindowInfo Window { get; set; }
        public UiNodeSnapshot UsernameNode { get; set; }
        public string ExistingUsername { get; set; }
        public UiNodeSnapshot PasswordNode { get; set; }
        public UiNodeSnapshot LoginButtonNode { get; set; }
        public int TotalEditCount { get; set; }
        public int TotalButtonCount { get; set; }
        public bool HasErrorText { get; set; }
        public string DetectedErrorText { get; set; }
        public bool HasSms2Fa { get; set; }
        public string DetectedSmsText { get; set; }
        public bool HasCaptcha { get; set; }
        public bool HasTargetHostMention { get; set; }
        public List<string> DebugControlSummaries { get; set; }

        public LoginPageAnalysis()
        {
            DebugControlSummaries = new List<string>();
        }
    }

    public class AutoLoginEngine : IDisposable
    {
        // Standard Windows UIA3 IDs (UIAutomationClient.h)
        public const int UIA_ControlTypePropertyId = 30003;
        public const int UIA_ButtonControlTypeId = 50000;
        public const int UIA_EditControlTypeId = 50004;
        public const int UIA_HyperlinkControlTypeId = 50005;
        public const int UIA_TextControlTypeId = 50020;
        public const int UIA_InvokePatternId = 10000;
        public const int UIA_ValuePatternId = 10002;

        private static readonly string[] IgnoredProcesses = new[]
        {
            "explorer", "devenv", "code", "notepad", "notepad++", "cmd", "powershell",
            "pwsh", "windowsterminal", "conhost", "taskmgr", "mmc", "regedit",
            "applicationframehost", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
            "textinputhost", "antigravity"
        };

        private static readonly string[] ErrorKeywords = new[]
        {
            "密码错误", "用户名或密码", "账号或密码", "帐号或密码", "认证失败", "登录失败",
            "账号已锁定", "帐号已锁定", "账户已锁定", "已被锁定", "错误次数", "密码不正确",
            "incorrect password", "invalid password", "authentication failed", "account locked"
        };

        private static readonly string[] Sms2FaKeywords = new[]
        {
            "短信验证码", "手机验证码", "获取验证码", "重新获取", "发送验证码",
            "二次认证", "动态口令", "动态验证码", "手机短信", "短信认证",
            "sms verification", "verification code", "send code"
        };

        private static readonly string[] CaptchaKeywords = new[]
        {
            "图形验证码", "图片验证码", "滑动验证", "向右滑动", "安全验证", "拼图验证", "captcha"
        };

        private static readonly string[] PasswordHints = new[]
        {
            "密码", "口令", "password", "passwd", "pwd"
        };

        private static readonly string[] UsernameHints = new[]
        {
            "用户名", "账号", "帐号", "工号", "邮箱", "手机号", "登录名", "username", "account", "user"
        };

        private static readonly string[] NonUsernameHints = new[]
        {
            "验证码", "captcha", "sms", "服务器", "接入地址", "地址", "url", "host", "搜索", "search", "端口", "port"
        };

        private static readonly string[] LoginButtonInclude = new[]
        {
            "登录", "登 录", "登　录", "立即登录", "安全登录", "login", "log in", "sign in"
        };

        private static readonly string[] LoginButtonExclude = new[]
        {
            "扫码", "二维码", "微信", "企微", "企业微信", "钉钉", "飞书", "短信", "切换",
            "取消", "忘记", "注册", "退出", "第三方", "sso", "免密", "帮助", "设置", "返回"
        };

        private readonly object _stateLock = new object();
        private readonly object _uiaLock = new object();
        private IUIAutomation _uia;
        private AppConfig _config;
        private Thread _workerThread;
        private volatile bool _running;
        private volatile bool _disposed;

        private bool _lockedOut;
        private readonly Dictionary<IntPtr, DateTime> _lastAttemptByWindow = new Dictionary<IntPtr, DateTime>();
        private readonly HashSet<IntPtr> _waitingForPasswordDisappear = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> _coordFallbackHandledWindows = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> _chromiumWokenWindows = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> _smsNotifiedWindows = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> _elevationNotifiedWindows = new HashSet<IntPtr>();

        public event Action<string> LogMessage;
        public event Action<string, string, bool> NotifyUser; // title, message, isWarning

        public AutoLoginEngine(AppConfig initialConfig)
        {
            _config = initialConfig.Clone();
        }

        public bool IsLockedOut
        {
            get { lock (_stateLock) return _lockedOut; }
        }

        private IUIAutomation GetUia()
        {
            lock (_uiaLock)
            {
                if (_uia == null)
                {
                    try
                    {
                        _uia = new CUIAutomation8();
                    }
                    catch
                    {
                        _uia = new CUIAutomation();
                    }
                }
                return _uia;
            }
        }

        public bool VerifyUiaAvailable()
        {
            try
            {
                var uia = GetUia();
                return uia != null && uia.CreateTrueCondition() != null;
            }
            catch
            {
                return false;
            }
        }

        public void UpdateConfig(AppConfig newConfig)
        {
            lock (_stateLock)
            {
                _config = newConfig.Clone();
                _lockedOut = false;
                _lastAttemptByWindow.Clear();
                _waitingForPasswordDisappear.Clear();
                _coordFallbackHandledWindows.Clear();
                _chromiumWokenWindows.Clear();
                _smsNotifiedWindows.Clear();
                _elevationNotifiedWindows.Clear();
            }
            Log("配置已更新，自动登录状态已重置。");
        }

        public void ResetGuard()
        {
            lock (_stateLock)
            {
                _lockedOut = false;
                _lastAttemptByWindow.Clear();
                _waitingForPasswordDisappear.Clear();
                _coordFallbackHandledWindows.Clear();
                _smsNotifiedWindows.Clear();
            }
            Log("已解除防锁定保护和冷却限制。");
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _workerThread = new Thread(MonitorLoop)
            {
                IsBackground = true,
                Name = "ATrustMonitorThread"
            };
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();
            Log("后台监控线程已启动（使用 Windows 原生 UIA3 引擎）。");
        }

        public void Stop()
        {
            _running = false;
            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(1500);
            }
        }

        public void TriggerManualLogin()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                AppConfig cfg;
                lock (_stateLock)
                {
                    _lockedOut = false;
                    cfg = _config.Clone();
                }

                Log("收到手动触发指令，开始检测 aTrust 登录窗口...");
                bool acted = ScanAndProcessOnce(cfg, isManualTrigger: true);
                if (!acted)
                {
                    EmitNotify("未检测到可填写的登录窗口", "请先打开 aTrust 登录界面，或在设置中点击“探测当前 aTrust 窗口”排查。", true);
                }
            });
        }

        private void MonitorLoop()
        {
            while (_running && !_disposed)
            {
                int sleepMs = 1000;
                try
                {
                    AppConfig cfg;
                    bool lockedOut;
                    lock (_stateLock)
                    {
                        cfg = _config.Clone();
                        lockedOut = _lockedOut;
                    }
                    sleepMs = cfg.PollIntervalMs;

                    if (cfg.Enabled && !lockedOut && !string.IsNullOrEmpty(cfg.Password))
                    {
                        ScanAndProcessOnce(cfg, isManualTrigger: false);
                    }
                }
                catch (Exception ex)
                {
                    Log("监控循环异常: " + ex.Message);
                }

                int waited = 0;
                while (_running && waited < sleepMs)
                {
                    int step = Math.Min(200, sleepMs - waited);
                    Thread.Sleep(step);
                    waited += step;
                }
            }
        }

        private bool ScanAndProcessOnce(AppConfig cfg, bool isManualTrigger)
        {
            var candidates = FindCandidateWindows(cfg);
            var activeHandles = new HashSet<IntPtr>(candidates.Select(c => c.Handle));

            lock (_stateLock)
            {
                var closed = _waitingForPasswordDisappear.Where(h => !activeHandles.Contains(h)).ToList();
                foreach (var h in closed)
                {
                    _waitingForPasswordDisappear.Remove(h);
                    _smsNotifiedWindows.Remove(h);
                    _lastAttemptByWindow.Remove(h);
                }
                var closedFallback = _coordFallbackHandledWindows.Where(h => !activeHandles.Contains(h)).ToList();
                foreach (var h in closedFallback)
                {
                    _coordFallbackHandledWindows.Remove(h);
                }
                var closedWoken = _chromiumWokenWindows.Where(h => !activeHandles.Contains(h)).ToList();
                foreach (var h in closedWoken)
                {
                    _chromiumWokenWindows.Remove(h);
                }
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            foreach (var win in candidates)
            {
                if (win.IsTargetElevated && !NativeMethods.IsCurrentProcessElevated())
                {
                    bool shouldNotify;
                    lock (_stateLock)
                    {
                        shouldNotify = isManualTrigger || _elevationNotifiedWindows.Add(win.Handle);
                    }
                    if (shouldNotify)
                    {
                        Log(string.Format("检测到管理员权限窗口 [{0}] ({1})，当前助手权限不足。", win.Title, win.ProcessName));
                        EmitNotify(
                            "需要管理员权限",
                            "aTrust 正在以管理员身份运行，Windows 会拦截普通权限的自动输入。请关闭本助手并用“以管理员身份启动.bat”运行。",
                            true);
                    }
                    continue;
                }

                var analysis = AnalyzeWindow(win, cfg);

                // 1. Account lockout / error protection FIRST
                if (analysis.HasErrorText)
                {
                    if (!isManualTrigger)
                    {
                        lock (_stateLock)
                        {
                            _lockedOut = true;
                        }
                        Log("检测到登录错误提示，已暂停自动登录以防止账号被锁定: " + analysis.DetectedErrorText);
                        EmitNotify(
                            "检测到登录异常，已暂停自动登录",
                            "页面提示：" + analysis.DetectedErrorText + "\n为防止 AD 账号锁定，请核对密码后在设置中保存以恢复。",
                            true);
                        return false;
                    }
                    else
                    {
                        Log("手动触发模式下忽略历史错误文本: " + analysis.DetectedErrorText);
                    }
                }

                // 2. Midnight SMS 2FA stage detection
                if (analysis.HasSms2Fa && analysis.PasswordNode == null)
                {
                    bool notifySms;
                    lock (_stateLock)
                    {
                        _waitingForPasswordDisappear.Remove(win.Handle);
                        notifySms = isManualTrigger || _smsNotifiedWindows.Add(win.Handle);
                    }
                    if (notifySms)
                    {
                        Log("检测到短信二次验证页面 (" + analysis.DetectedSmsText + ")，停止自动填写，交由用户手动验证。");
                        EmitNotify(
                            "请完成短信二次验证",
                            "已进入短信验证码页面，请手动输入手机收到的验证码完成登录。",
                            false);
                    }
                    continue;
                }

                // 3. UIA3 detected a Password field
                if (analysis.PasswordNode != null)
                {
                    if (!CanActOnWindow(win.Handle, cfg, isManualTrigger))
                    {
                        continue;
                    }

                    bool isMidnight = DateTime.Now.Hour >= 0 && DateTime.Now.Hour < 6;
                    bool shouldClickLogin = cfg.AutoClickLogin && !analysis.HasCaptcha;
                    if (isMidnight && !cfg.MidnightAutoClickLogin)
                    {
                        shouldClickLogin = false;
                    }

                    Log(string.Format(
                        "识别到 aTrust 登录窗口 [{0}] (进程: {1})，开始自动填写{2}...",
                        win.Title, win.ProcessName, shouldClickLogin ? "并登录" : "（仅填密码）"));

                    bool ok = PerformUiaFillAndLogin(analysis, cfg, shouldClickLogin);
                    if (ok)
                    {
                        MarkWindowHandled(win.Handle);
                        if (analysis.HasCaptcha)
                        {
                            EmitNotify("已自动填写密码", "检测到图形/滑块验证码，请手动完成验证并点击登录。", false);
                        }
                        else if (isMidnight && !shouldClickLogin)
                        {
                            EmitNotify("已自动填写密码（凌晨时段）", "当前为 00:00-06:00 时段，已填入密码，请确认后手动点击登录并进行短信验证。", false);
                        }
                        else
                        {
                            EmitNotify("aTrust 自动登录已执行", isMidnight ? "已自动填入密码并提交；如弹出短信二次验证请手动输入验证码。" : "已自动填入密码并触发登录。", false);
                        }
                        return true;
                    }
                }
                else
                {
                    lock (_stateLock)
                    {
                        _waitingForPasswordDisappear.Remove(win.Handle);
                    }

                    // 4. Coordinate Fallback Mode (when UIA3 sees 0 Edit controls and user calibrated coordinates)
                    // Fires at most ONCE per window lifetime (until window closes/hides or manual trigger) so it never
                    // re-triggers on the midnight SMS 2FA page or after login succeeds!
                    if (cfg.EnableCoordinateFallback &&
                        analysis.TotalEditCount == 0 &&
                        cfg.FallbackPasswordRelX > 0.01 &&
                        cfg.FallbackPasswordRelY > 0.01)
                    {
                        bool alreadyHandledFallback;
                        lock (_stateLock)
                        {
                            alreadyHandledFallback = !isManualTrigger && _coordFallbackHandledWindows.Contains(win.Handle);
                        }
                        if (alreadyHandledFallback)
                        {
                            continue;
                        }

                        bool isMidnight = DateTime.Now.Hour >= 0 && DateTime.Now.Hour < 6;
                        bool shouldClickLogin = cfg.AutoClickLogin && (!isMidnight || cfg.MidnightAutoClickLogin);

                        Log(string.Format("UIA3 未识别到内部控件，启用坐标回退模式填写窗口 [{0}]...", win.Title));
                        bool ok = PerformCoordinateFallback(win, cfg, shouldClickLogin);
                        if (ok)
                        {
                            lock (_stateLock)
                            {
                                _coordFallbackHandledWindows.Add(win.Handle);
                                _lastAttemptByWindow[win.Handle] = DateTime.UtcNow;
                            }
                            EmitNotify("aTrust 自动填充已执行（坐标模式）", "已按校准位置自动填写密码。", false);
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private bool CanActOnWindow(IntPtr hWnd, AppConfig cfg, bool isManualTrigger)
        {
            if (isManualTrigger) return true;

            lock (_stateLock)
            {
                if (_waitingForPasswordDisappear.Contains(hWnd))
                {
                    return false;
                }
                DateTime last;
                if (_lastAttemptByWindow.TryGetValue(hWnd, out last))
                {
                    if ((DateTime.UtcNow - last).TotalSeconds < cfg.CooldownSeconds)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private void MarkWindowHandled(IntPtr hWnd)
        {
            lock (_stateLock)
            {
                _lastAttemptByWindow[hWnd] = DateTime.UtcNow;
                _waitingForPasswordDisappear.Add(hWnd);
                _smsNotifiedWindows.Remove(hWnd);
            }
        }

        private bool PerformUiaFillAndLogin(LoginPageAnalysis analysis, AppConfig cfg, bool shouldClickLogin)
        {
            try
            {
                NativeMethods.ForceForeground(analysis.Window.Handle);
                Thread.Sleep(100);

                if (cfg.FillUsername && !string.IsNullOrEmpty(cfg.Username) && analysis.UsernameNode != null)
                {
                    bool needFillUser = cfg.OverwriteUsername || string.IsNullOrWhiteSpace(analysis.ExistingUsername);
                    if (needFillUser)
                    {
                        Log("正在填写用户名...");
                        if (!FocusAndTypeNode(analysis.UsernameNode, cfg.Username))
                        {
                            Log("警告：用户名输入可能未完全成功。");
                        }
                        Thread.Sleep(100);
                    }
                    else
                    {
                        Log("用户名输入框已有内容，跳过覆盖。");
                    }
                }

                Log("正在填写密码...");
                if (!FocusAndTypeNode(analysis.PasswordNode, cfg.Password))
                {
                    Log("错误：密码输入被拦截（请检查是否需要管理员权限）。");
                    return false;
                }
                Thread.Sleep(150);

                if (shouldClickLogin)
                {
                    if (analysis.LoginButtonNode != null)
                    {
                        Log("正在点击登录按钮...");
                        if (!ClickOrInvokeNode(analysis.LoginButtonNode))
                        {
                            if (cfg.PressEnterFallback)
                            {
                                Log("按钮点击未生效，回退发送回车键...");
                                NativeMethods.SendVirtualKey(NativeMethods.VK_RETURN);
                            }
                        }
                    }
                    else if (cfg.PressEnterFallback)
                    {
                        Log("未定位到登录按钮，发送回车键提交...");
                        NativeMethods.SendVirtualKey(NativeMethods.VK_RETURN);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Log("执行自动登录失败: " + ex.Message);
                return false;
            }
        }

        private bool PerformCoordinateFallback(WindowInfo win, AppConfig cfg, bool shouldClickLogin)
        {
            try
            {
                NativeMethods.RECT rect;
                if (!NativeMethods.GetWindowRect(win.Handle, out rect) || rect.Width <= 0 || rect.Height <= 0)
                {
                    return false;
                }

                NativeMethods.ForceForeground(win.Handle);
                Thread.Sleep(120);

                if (cfg.FillUsername && !string.IsNullOrEmpty(cfg.Username) &&
                    cfg.FallbackUsernameRelX > 0.01 && cfg.FallbackUsernameRelY > 0.01)
                {
                    int ux = rect.Left + (int)Math.Round(rect.Width * cfg.FallbackUsernameRelX);
                    int uy = rect.Top + (int)Math.Round(rect.Height * cfg.FallbackUsernameRelY);
                    NativeMethods.ClickAt(ux, uy);
                    NativeMethods.SendCtrlAAndBackspace();
                    NativeMethods.SendUnicodeText(cfg.Username, 10);
                    Thread.Sleep(100);
                }

                int px = rect.Left + (int)Math.Round(rect.Width * cfg.FallbackPasswordRelX);
                int py = rect.Top + (int)Math.Round(rect.Height * cfg.FallbackPasswordRelY);
                NativeMethods.ClickAt(px, py);
                NativeMethods.SendCtrlAAndBackspace();
                if (!NativeMethods.SendUnicodeText(cfg.Password, 10))
                {
                    return false;
                }
                Thread.Sleep(150);

                if (shouldClickLogin)
                {
                    if (cfg.FallbackLoginRelX > 0.01 && cfg.FallbackLoginRelY > 0.01)
                    {
                        int bx = rect.Left + (int)Math.Round(rect.Width * cfg.FallbackLoginRelX);
                        int by = rect.Top + (int)Math.Round(rect.Height * cfg.FallbackLoginRelY);
                        NativeMethods.ClickAt(bx, by);
                    }
                    else if (cfg.PressEnterFallback)
                    {
                        NativeMethods.SendVirtualKey(NativeMethods.VK_RETURN);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Log("坐标回退模式执行异常: " + ex.Message);
                return false;
            }
        }

        private static bool FocusAndTypeNode(UiNodeSnapshot node, string text)
        {
            if (node.Element != null)
            {
                try { node.Element.SetFocus(); }
                catch { }
            }

            if (node.HasValidRect)
            {
                int cx = node.Bounds.Left + node.Bounds.Width / 2;
                int cy = node.Bounds.Top + node.Bounds.Height / 2;
                NativeMethods.ClickAt(cx, cy);
            }

            NativeMethods.SendCtrlAAndBackspace();
            return NativeMethods.SendUnicodeText(text, 10);
        }

        private static bool ClickOrInvokeNode(UiNodeSnapshot node)
        {
            if (node.HasValidRect)
            {
                int cx = node.Bounds.Left + node.Bounds.Width / 2;
                int cy = node.Bounds.Top + node.Bounds.Height / 2;
                NativeMethods.ClickAt(cx, cy);
                return true;
            }

            if (node.Element != null)
            {
                try
                {
                    var pat = node.Element.GetCurrentPattern(UIA_InvokePatternId) as IUIAutomationInvokePattern;
                    if (pat != null)
                    {
                        pat.Invoke();
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }

        public List<WindowInfo> FindCandidateWindows(AppConfig cfg)
        {
            var procKws = SplitKeywords(cfg.ProcessKeywords);
            var titleKws = SplitKeywords(cfg.TitleKeywords);
            var all = NativeMethods.EnumerateVisibleWindows();
            var matches = new List<WindowInfo>();

            foreach (var w in all)
            {
                string procLower = (w.ProcessName ?? "").ToLowerInvariant();
                string titleLower = (w.Title ?? "").ToLowerInvariant();

                bool procMatched = procKws.Any(k => procLower.Contains(k));
                bool titleMatched = titleKws.Any(k => titleLower.Contains(k));

                if (!procMatched && IgnoredProcesses.Contains(procLower))
                {
                    continue;
                }

                if (procLower == "msedgewebview2" && !titleMatched)
                {
                    continue;
                }

                if (procMatched || titleMatched)
                {
                    matches.Add(w);
                }
            }

            return matches;
        }

        public LoginPageAnalysis AnalyzeWindow(WindowInfo win, AppConfig cfg)
        {
            var nodes = new List<UiNodeSnapshot>();
            string uiaError = null;

            try
            {
                var uia = GetUia();
                bool isChromium = (win.ClassName ?? "").IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  (win.ClassName ?? "").IndexOf("Cef", StringComparison.OrdinalIgnoreCase) >= 0;

                // Wake up Chromium/Electron/CEF lazy accessibility tree once per window
                bool needWake = false;
                lock (_stateLock)
                {
                    if (isChromium && _chromiumWokenWindows.Add(win.Handle))
                    {
                        needWake = true;
                    }
                }
                if (needWake)
                {
                    NativeMethods.WakeUpChromiumAccessibility(win.Handle);
                    Thread.Sleep(350);
                }

                CollectUiaNodesFromHandle(uia, win.Handle, nodes);

                // If top-level Chrome_WidgetWin_1 still returned no Edit/Button controls, wake & query child render HWNDs directly
                bool foundInteractive = nodes.Any(n =>
                    n.ControlTypeId == UIA_EditControlTypeId ||
                    n.ControlTypeId == UIA_ButtonControlTypeId ||
                    string.Equals(n.AriaRole, "textbox", StringComparison.OrdinalIgnoreCase));

                if (!foundInteractive)
                {
                    var children = NativeMethods.EnumerateChildWindows(win.Handle);
                    var renderChildren = children.Where(c =>
                        c.Item2.IndexOf("RenderWidget", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        c.Item2.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        c.Item2.IndexOf("Cef", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        c.Item2.IndexOf("WebView", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        c.Item2.IndexOf("Internet Explorer", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

                    if (renderChildren.Count > 0)
                    {
                        NativeMethods.WakeUpChromiumAccessibility(win.Handle);
                        Thread.Sleep(350);
                        nodes.Clear();
                        CollectUiaNodesFromHandle(uia, win.Handle, nodes);

                        if (!nodes.Any(n => n.ControlTypeId == UIA_EditControlTypeId))
                        {
                            foreach (var rc in renderChildren)
                            {
                                CollectUiaNodesFromHandle(uia, rc.Item1, nodes);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                uiaError = ex.Message;
            }

            var analysis = ClassifyNodes(win, nodes, cfg.TargetUrl);
            if (!string.IsNullOrEmpty(uiaError))
            {
                analysis.DebugControlSummaries.Add("[UIA3 Error] " + uiaError);
            }
            return analysis;
        }

        private static void CollectUiaNodesFromHandle(IUIAutomation uia, IntPtr hwnd, List<UiNodeSnapshot> nodes)
        {
            IUIAutomationElement root = uia.ElementFromHandle(hwnd);
            if (root == null) return;

            var cond = uia.CreateOrConditionFromArray(new IUIAutomationCondition[]
            {
                uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_EditControlTypeId),
                uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_ButtonControlTypeId),
                uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_TextControlTypeId),
                uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_HyperlinkControlTypeId)
            });

            IUIAutomationElementArray arr = root.FindAll(TreeScope.TreeScope_Descendants, cond);
            if (arr == null) return;

            int count = Math.Min(arr.Length, 250);
            for (int i = 0; i < count; i++)
            {
                try
                {
                    IUIAutomationElement el = arr.GetElement(i);
                    if (el == null) continue;

                    tagRECT tr = el.CurrentBoundingRectangle;
                    var snap = new UiNodeSnapshot
                    {
                        Element = el,
                        ControlTypeId = el.CurrentControlType,
                        Name = el.CurrentName ?? "",
                        HelpText = el.CurrentHelpText ?? "",
                        AutomationId = el.CurrentAutomationId ?? "",
                        AriaRole = el.CurrentAriaRole ?? "",
                        IsEnabled = el.CurrentIsEnabled != 0,
                        IsPassword = el.CurrentIsPassword != 0,
                        IsOffscreen = el.CurrentIsOffscreen != 0,
                        Bounds = new NativeMethods.RECT
                        {
                            Left = tr.left,
                            Top = tr.top,
                            Right = tr.right,
                            Bottom = tr.bottom
                        }
                    };

                    if (snap.ControlTypeId == UIA_EditControlTypeId && !snap.IsPassword)
                    {
                        snap.Value = SafeGetValue(el);
                    }

                    nodes.Add(snap);
                }
                catch
                {
                    // Element may vanish during dynamic DOM updates
                }
            }
        }

        public static LoginPageAnalysis ClassifyNodes(WindowInfo win, IList<UiNodeSnapshot> nodes, string targetUrl)
        {
            var result = new LoginPageAnalysis { Window = win };
            string targetHost = ExtractHost(targetUrl);

            var editCandidates = new List<UiNodeSnapshot>();
            var buttonCandidates = new List<UiNodeSnapshot>();

            foreach (var node in nodes)
            {
                bool hasValidRect = node.HasValidRect;
                if (node.IsOffscreen && !hasValidRect) continue;

                if (hasValidRect && win != null && win.Rect.Width > 0 && win.Rect.Height > 0)
                {
                    bool outsideWindow = node.Bounds.Right < win.Rect.Left - 5 || node.Bounds.Left > win.Rect.Right + 5 ||
                                         node.Bounds.Bottom < win.Rect.Top - 5 || node.Bounds.Top > win.Rect.Bottom + 5;
                    if (outsideWindow) continue;
                }

                string name = node.Name ?? "";
                string help = node.HelpText ?? "";
                string autoId = node.AutomationId ?? "";
                string aria = (node.AriaRole ?? "").ToLowerInvariant();
                string combinedText = (name + " " + help).Trim();
                string combinedLower = (combinedText + " " + autoId).ToLowerInvariant();

                if (!string.IsNullOrEmpty(targetHost) && combinedLower.Contains(targetHost))
                {
                    result.HasTargetHostMention = true;
                }

                if (!string.IsNullOrEmpty(combinedText))
                {
                    if (!result.HasErrorText && MatchesAny(combinedLower, ErrorKeywords))
                    {
                        result.HasErrorText = true;
                        result.DetectedErrorText = combinedText;
                    }
                    if (!result.HasSms2Fa && MatchesAny(combinedLower, Sms2FaKeywords))
                    {
                        result.HasSms2Fa = true;
                        result.DetectedSmsText = combinedText;
                    }
                    if (!result.HasCaptcha && MatchesAny(combinedLower, CaptchaKeywords))
                    {
                        result.HasCaptcha = true;
                    }
                }

                bool isEdit = node.ControlTypeId == UIA_EditControlTypeId || aria == "textbox";
                bool isButton = node.ControlTypeId == UIA_ButtonControlTypeId ||
                                node.ControlTypeId == UIA_HyperlinkControlTypeId ||
                                aria == "button";

                if (isEdit && node.IsEnabled && hasValidRect)
                {
                    result.TotalEditCount++;
                    editCandidates.Add(node);
                    result.DebugControlSummaries.Add(string.Format(
                        "[Edit] Name=\"{0}\" Help=\"{1}\" IsPwd={2} Rect=({3},{4},{5}x{6})",
                        name, help, node.IsPassword, node.Bounds.Left, node.Bounds.Top, node.Bounds.Width, node.Bounds.Height));
                }
                else if (isButton && node.IsEnabled && hasValidRect)
                {
                    if (node.ControlTypeId == UIA_ButtonControlTypeId || aria == "button") result.TotalButtonCount++;
                    buttonCandidates.Add(node);
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        result.DebugControlSummaries.Add(string.Format(
                            "[{0}] Name=\"{1}\" Rect=({2},{3},{4}x{5})",
                            node.ControlTypeId == UIA_HyperlinkControlTypeId ? "Link" : "Button",
                            name, node.Bounds.Left, node.Bounds.Top, node.Bounds.Width, node.Bounds.Height));
                    }
                }
            }

            // 1. Identify Password Edit
            UiNodeSnapshot pwdNode = editCandidates.FirstOrDefault(e => e.IsPassword);
            if (pwdNode == null)
            {
                pwdNode = editCandidates.FirstOrDefault(e =>
                {
                    string desc = ((e.Name ?? "") + " " + (e.HelpText ?? "") + " " + (e.AutomationId ?? "")).ToLowerInvariant();
                    return MatchesAny(desc, PasswordHints) &&
                           !desc.Contains("验证码") && !desc.Contains("captcha") && !desc.Contains("sms");
                });
            }
            result.PasswordNode = pwdNode;

            // 2. Identify Username Edit & Login Button (only when Password Edit exists)
            if (pwdNode != null)
            {
                UiNodeSnapshot bestUser = null;
                int bestUserScore = int.MinValue;

                foreach (var el in editCandidates)
                {
                    if (ReferenceEquals(el, pwdNode) || el.IsPassword) continue;
                    string desc = ((el.Name ?? "") + " " + (el.HelpText ?? "") + " " + (el.AutomationId ?? "")).ToLowerInvariant();
                    if (MatchesAny(desc, NonUsernameHints)) continue;

                    int score = 0;
                    if (MatchesAny(desc, UsernameHints)) score += 50;

                    if (el.HasValidRect && pwdNode.HasValidRect)
                    {
                        if (el.Bounds.Bottom <= pwdNode.Bounds.Top + 15)
                        {
                            score += 30;
                            int dy = pwdNode.Bounds.Top - el.Bounds.Bottom;
                            if (dy >= 0 && dy < 160) score += 20;
                        }
                        if (Math.Abs(el.Bounds.Left - pwdNode.Bounds.Left) < 60)
                        {
                            score += 20;
                        }
                    }

                    if (score > bestUserScore)
                    {
                        bestUserScore = score;
                        bestUser = el;
                    }
                }

                if (bestUser != null && bestUserScore >= 20)
                {
                    result.UsernameNode = bestUser;
                    result.ExistingUsername = bestUser.Value ?? "";
                }

                UiNodeSnapshot bestBtn = null;
                int bestBtnScore = int.MinValue;

                foreach (var btn in buttonCandidates)
                {
                    string name = (btn.Name ?? "").Trim();
                    string lower = name.ToLowerInvariant();
                    if (string.IsNullOrEmpty(lower)) continue;
                    if (MatchesAny(lower, LoginButtonExclude)) continue;
                    if (!MatchesAny(lower, LoginButtonInclude)) continue;

                    int score = 0;
                    if (btn.ControlTypeId == UIA_ButtonControlTypeId || (btn.AriaRole ?? "").ToLowerInvariant() == "button") score += 40;
                    if (lower == "登录" || lower == "登 录" || lower == "login" || lower == "sign in") score += 40;
                    else score += 20;

                    if (btn.HasValidRect && pwdNode.HasValidRect && btn.Bounds.Top >= pwdNode.Bounds.Bottom - 10)
                    {
                        score += 30;
                    }

                    if (score > bestBtnScore)
                    {
                        bestBtnScore = score;
                        bestBtn = btn;
                    }
                }

                result.LoginButtonNode = bestBtn;
            }

            return result;
        }

        public string BuildInspectionReport(AppConfig cfg)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== aTrust 窗口探测报告 (" + DateTime.Now.ToString("HH:mm:ss") + ") ===");
            sb.AppendLine("UI 自动化引擎: Windows 原生 COM UIA3 (CUIAutomation8)");
            sb.AppendLine("当前助手是否管理员权限: " + (NativeMethods.IsCurrentProcessElevated() ? "是" : "否"));
            sb.AppendLine("目标接入地址: " + cfg.TargetUrl);
            sb.AppendLine();

            var candidates = FindCandidateWindows(cfg);
            if (candidates.Count == 0)
            {
                sb.AppendLine("未匹配到符合关键词的 aTrust 窗口！");
                sb.AppendLine("当前可见窗口列表（供核对进程名与标题）：");
                foreach (var w in NativeMethods.EnumerateVisibleWindows().Take(25))
                {
                    sb.AppendLine(string.Format("  - 进程: {0,-20} 标题: \"{1}\"  尺寸: {2}x{3}  管理员: {4}",
                        w.ProcessName, w.Title, w.Rect.Width, w.Rect.Height, w.IsTargetElevated ? "是" : "否"));
                }
                return sb.ToString();
            }

            foreach (var win in candidates)
            {
                sb.AppendLine(string.Format("匹配窗口: \"{0}\"", win.Title));
                sb.AppendLine(string.Format("  进程: {0} (PID: {1}) | 类名: {2}", win.ProcessName, win.ProcessId, win.ClassName));
                sb.AppendLine(string.Format("  位置尺寸: ({0},{1}) {2}x{3} | 目标是否管理员: {4}",
                    win.Rect.Left, win.Rect.Top, win.Rect.Width, win.Rect.Height, win.IsTargetElevated ? "是" : "否"));

                if (win.IsTargetElevated && !NativeMethods.IsCurrentProcessElevated())
                {
                    sb.AppendLine("  [警告] 目标窗口为管理员权限，请使用“以管理员身份启动.bat”重启助手！");
                }

                var childHwnds = NativeMethods.EnumerateChildWindows(win.Handle);
                if (childHwnds.Count > 0)
                {
                    sb.AppendLine("  子窗口类名: " + string.Join(", ", childHwnds.Take(8).Select(c => c.Item2)));
                }

                var a = AnalyzeWindow(win, cfg);
                sb.AppendLine(string.Format("  UIA3 识别结果: Edit={0}, Button={1}", a.TotalEditCount, a.TotalButtonCount));
                sb.AppendLine("  用户名框: " + (a.UsernameNode != null ? "已识别 (当前值长度=" + (a.ExistingUsername ?? "").Length + ")" : "未识别"));
                sb.AppendLine("  密码框:   " + (a.PasswordNode != null ? "已识别 ✓" : "未识别 ✗"));
                sb.AppendLine("  登录按钮: " + (a.LoginButtonNode != null ? "已识别 ✓ (\"" + (a.LoginButtonNode.Name ?? "") + "\")" : "未识别（将回退回车键）"));
                sb.AppendLine("  短信验证页: " + (a.HasSms2Fa ? "是 (" + a.DetectedSmsText + ")" : "否"));
                sb.AppendLine("  图形/滑块验证: " + (a.HasCaptcha ? "是" : "否"));
                sb.AppendLine("  错误提示: " + (a.HasErrorText ? a.DetectedErrorText : "无"));

                if (a.TotalEditCount == 0)
                {
                    sb.AppendLine("  [提示] UIA3 未读取到该窗口内部输入框。请确认正处于密码输入页；如果仍为 0，可在上方启用“坐标回退模式”做一次性校准。");
                }

                if (a.DebugControlSummaries.Count > 0)
                {
                    sb.AppendLine("  检测到的关键控件（最多前 25 个）:");
                    foreach (var item in a.DebugControlSummaries.Take(25))
                    {
                        sb.AppendLine("    " + item);
                    }
                }
                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static string SafeGetValue(IUIAutomationElement el)
        {
            try
            {
                var pat = el.GetCurrentPattern(UIA_ValuePatternId) as IUIAutomationValuePattern;
                if (pat != null) return pat.CurrentValue ?? "";
            }
            catch { }
            return "";
        }

        private static string ExtractHost(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            try
            {
                Uri uri;
                if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
                {
                    return (uri.Host ?? "").ToLowerInvariant();
                }
            }
            catch { }
            return url.Trim().ToLowerInvariant();
        }

        private static List<string> SplitKeywords(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
            return raw.Split(new[] { ',', ';', '，', '；', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                      .Select(s => s.Trim().ToLowerInvariant())
                      .Where(s => s.Length > 0)
                      .Distinct()
                      .ToList();
        }

        private static bool MatchesAny(string textLower, string[] keywords)
        {
            foreach (var kw in keywords)
            {
                if (textLower.Contains(kw)) return true;
            }
            return false;
        }

        private void Log(string msg)
        {
            var handler = LogMessage;
            if (handler != null)
            {
                handler("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
            }
        }

        private void EmitNotify(string title, string message, bool isWarning)
        {
            var handler = NotifyUser;
            if (handler != null)
            {
                handler(title, message, isWarning);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Stop();
        }
    }
}
