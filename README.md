# aTrust AutoLogin (Windows)

一个轻量级、**零第三方依赖**的 Windows 系统托盘工具，用于在使用 **深信服 aTrust 桌面客户端** 接入时，自动填写账号密码并触发登录。

> 使用 Windows 内置 .NET Framework 4.x 编译，调用原生 **COM UIA3 (`CUIAutomation8`)** 与 **Win32 DPAPI**，无需安装 Python、Node.js 或任何额外运行时。

---

## 核心特性

- **系统托盘后台自动监听**：打开 aTrust 登录弹窗时，自动识别用户名框、密码框与登录按钮并完成填写。
- **Chromium/CEF 渲染树自动唤醒**：针对 `Chrome_WidgetWin_1` 内置网页窗口自动发送 `WM_GETOBJECT` 唤醒辅助功能树，并支持子渲染窗口直接扫描。
- **坐标回退模式（兜底兼容）**：如果部分深信服定制版本彻底关闭了内置浏览器的 UIA 控件树，可通过内置的 **3 秒倒计时相对坐标校准** 自动填充（按窗口比例记录坐标，拖动窗口位置仍有效，且每个窗口生命周期内最多触发一次）。
- **二次认证 / 验证码友好**：
  - 自动识别**短信验证码 / 动态口令**页面，进入二次认证后立即停止自动干预并提示手动输入，绝不会把密码误填进验证码框。
  - 支持针对凌晨时段（00:00–06:00）单独配置是否自动点击登录。
  - 检测到图形/滑块验证码时，仅自动填密码、不自动提交。
- **防 AD 账号锁定保护**：页面出现“密码错误 / 认证失败 / 锁定”等提示时立即暂停自动重试并提醒核对密码，避免反复尝试锁号。
- **本地加密存储（DPAPI）**：账号密码经 Windows `ProtectedData (CurrentUser)` 加密后存放在 `%LOCALAPPDATA%\ATrustAutoLogin\config.dat`，不保存任何明文密码。
- **底层 Unicode 安全输入**：基于 Win32 `SendInput (KEYEVENTF_UNICODE)`，完全不受中文输入法影响、支持复杂特殊字符，且**不占用剪贴板**。
- **高分屏 DPI 自适应界面 + 全局快捷键**：原生 `AutoScaleMode.Dpi` 布局，支持 `Ctrl + Alt + L` 随时手动触发一次填写，支持一键设置开机自启。

---

## 快速使用

### 方式一：直接从源码一键编译并运行（推荐）

系统自带 Windows 10 / 11（含 .NET Framework 4.x）即可，无需安装 Visual Studio：

1. 克隆或下载本仓库。
2. 双击 **`启动助手.bat`**（首次运行会自动调用 `build.ps1` 编译生成 `aTrustAutoLogin.exe` 并启动）。
3. 在弹出的设置界面中：
   - 填写你的 aTrust 接入地址（如 `https://your-atrust-server:4430`）。
   - 填写登录密码（如果 aTrust 已记住用户名，用户名可留空）。
   - 按需勾选“随 Windows 开机自动启动”。
   - 点击右下角 **保存配置**，然后关闭窗口隐藏到系统托盘。

### 方式二：命令行编译与自检

```powershell
# 编译生成 aTrustAutoLogin.exe 与 Interop.UIAutomationClient.dll
.\build.ps1

# 运行内置单元测试（验证 DPAPI 加密、UIA3 初始化及各类页面识别逻辑）
.\aTrustAutoLogin.exe --selftest
```

---

## 常见问题排查

### 1. 提示“需要管理员权限”或自动输入无反应
部分企业环境下 `aTrust` 客户端以管理员身份运行，Windows 的 UIPI 安全隔离会拦截普通权限程序发送的键鼠事件。
- **解决方法**：退出托盘图标，改用 **`以管理员身份启动.bat`** 运行即可。

### 2. 打开 aTrust 后未自动填充（或提示未检测到可填写窗口）
1. 保持 aTrust 停留在密码登录页面。
2. 右键右下角系统托盘图标 -> **探测当前 aTrust 窗口...**。
3. 根据探测报告处理：
   - **未匹配到窗口**：在报告底部的可见窗口列表中找到 aTrust 的进程名或标题，补充到“账号与常规设置 -> 进程名关键词 / 窗口标题关键词”后保存。
   - **已匹配到窗口，但 `UIA3 识别结果: Edit=0`**：说明该版本 aTrust 内置浏览器裁掉了辅助功能树。直接在当前“窗口探测与回退校准”标签页：
     1. 点击 **3秒捕获: 密码框**，3 秒内把鼠标悬停在 aTrust 密码输入框上（无需点击）；
     2. 点击 **3秒捕获: 登录按钮**，3 秒内把鼠标悬停在登录按钮上；
     3. （可选）捕获 **用户名框**；
     4. 勾选 **启用坐标回退模式** 并点击右下角 **保存配置**。

---

## 目录结构

```text
.
├── src/
│   ├── Config.cs           # 配置模型、DPAPI 本地加密存储、开机自启
│   ├── NativeMethods.cs    # Win32 P/Invoke、Unicode 模拟输入、Chromium UIA 唤醒
│   ├── AutoLoginEngine.cs  # UIA3 控件识别、二次认证/锁号保护、坐标回退引擎
│   ├── SettingsForm.cs     # 高 DPI 自适应设置窗体、窗口探测器与坐标校准
│   └── Program.cs          # 系统托盘主程序、全局快捷键与自检测试
├── build.ps1               # 零依赖 .NET Framework 编译脚本
├── 启动助手.bat             # 普通权限一键启动（自动按需编译）
├── 以管理员身份启动.bat      # 管理员权限一键启动（适配提权版 aTrust）
├── .gitignore
└── LICENSE
```

---

## 安全说明

- 本工具完全在本地运行，**不发起任何网络请求**，不收集任何数据。
- 凭据使用 Windows 当前登录用户的 DPAPI 密钥加密存储于本地 `%LOCALAPPDATA%\ATrustAutoLogin\config.dat`，仅当前 Windows 账户可解密。
- 本工具仅用于个人合法账号的本地辅助填充，不会也无法绕过图形验证码、短信二次认证（MFA）或其他企业安全策略。

## License

[MIT](LICENSE)
