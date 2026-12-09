using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace ATrustAutoLogin
{
    public class WindowInfo
    {
        public IntPtr Handle { get; set; }
        public string Title { get; set; }
        public string ClassName { get; set; }
        public int ProcessId { get; set; }
        public string ProcessName { get; set; }
        public NativeMethods.RECT Rect { get; set; }
        public bool IsTargetElevated { get; set; }
    }

    public static class NativeMethods
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        public const ushort VK_BACK = 0x08;
        public const ushort VK_TAB = 0x09;
        public const ushort VK_RETURN = 0x0D;
        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_A = 0x41;

        public const int SW_RESTORE = 9;
        public const int WM_GETOBJECT = 0x003D;
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenElevation = 20;

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_ELEVATION
        {
            public int TokenIsElevated;
        }

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint Msg,
            UIntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr TokenHandle,
            int TokenInformationClass,
            IntPtr TokenInformation,
            int TokenInformationLength,
            out int ReturnLength);

        public static bool IsCurrentProcessElevated()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsProcessElevated(int pid)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (hProcess == IntPtr.Zero)
            {
                // Access denied when querying from non-elevated process usually indicates an elevated target.
                return !IsCurrentProcessElevated();
            }

            IntPtr hToken = IntPtr.Zero;
            IntPtr pElevation = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(hProcess, TOKEN_QUERY, out hToken))
                {
                    return !IsCurrentProcessElevated();
                }

                int size = Marshal.SizeOf(typeof(TOKEN_ELEVATION));
                pElevation = Marshal.AllocHGlobal(size);
                int retLen;
                if (GetTokenInformation(hToken, TokenElevation, pElevation, size, out retLen))
                {
                    var elev = (TOKEN_ELEVATION)Marshal.PtrToStructure(pElevation, typeof(TOKEN_ELEVATION));
                    return elev.TokenIsElevated != 0;
                }
                return false;
            }
            finally
            {
                if (pElevation != IntPtr.Zero) Marshal.FreeHGlobal(pElevation);
                if (hToken != IntPtr.Zero) CloseHandle(hToken);
                CloseHandle(hProcess);
            }
        }

        public static List<WindowInfo> EnumerateVisibleWindows()
        {
            var result = new List<WindowInfo>();
            int myPid = Process.GetCurrentProcess().Id;

            EnumWindows((hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd)) return true;

                RECT rect;
                if (!GetWindowRect(hWnd, out rect)) return true;
                if (rect.Width < 120 || rect.Height < 100) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if ((int)pid == myPid) return true;

                string title = GetWindowTitle(hWnd);
                string cls = GetWindowClass(hWnd);
                string procName = "";
                try
                {
                    using (var proc = Process.GetProcessById((int)pid))
                    {
                        procName = proc.ProcessName;
                    }
                }
                catch
                {
                    procName = "";
                }

                result.Add(new WindowInfo
                {
                    Handle = hWnd,
                    Title = title,
                    ClassName = cls,
                    ProcessId = (int)pid,
                    ProcessName = procName,
                    Rect = rect,
                    IsTargetElevated = IsProcessElevated((int)pid)
                });

                return true;
            }, IntPtr.Zero);

            return result;
        }

        public static string GetWindowTitle(IntPtr hWnd)
        {
            int len = GetWindowTextLength(hWnd);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetWindowClass(IntPtr hWnd)
        {
            var sb = new StringBuilder(256);
            GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static List<Tuple<IntPtr, string, RECT>> EnumerateChildWindows(IntPtr parentHwnd)
        {
            var children = new List<Tuple<IntPtr, string, RECT>>();
            EnumChildWindows(parentHwnd, (hChild, lParam) =>
            {
                string cls = GetWindowClass(hChild);
                RECT r;
                GetWindowRect(hChild, out r);
                children.Add(Tuple.Create(hChild, cls, r));
                return true;
            }, IntPtr.Zero);
            return children;
        }

        /// <summary>
        /// Wakes up Chromium / Electron / CEF lazy accessibility tree by sending WM_GETOBJECT
        /// (OBJID_CLIENT and UiaRootObjectId) to the window and its child render widget HWNDs.
        /// </summary>
        public static void WakeUpChromiumAccessibility(IntPtr topHwnd)
        {
            var targets = new List<IntPtr> { topHwnd };
            foreach (var child in EnumerateChildWindows(topHwnd))
            {
                targets.Add(child.Item1);
            }

            // OBJID_CLIENT = -4 (0xFFFFFFFC), UiaRootObjectId = -25 (0xFFFFFFE7)
            IntPtr objIdClient = new IntPtr(-4);
            IntPtr objIdUiaRoot = new IntPtr(-25);

            foreach (IntPtr h in targets)
            {
                UIntPtr res;
                try
                {
                    SendMessageTimeout(h, WM_GETOBJECT, UIntPtr.Zero, objIdClient, SMTO_ABORTIFHUNG, 250, out res);
                    SendMessageTimeout(h, WM_GETOBJECT, UIntPtr.Zero, objIdUiaRoot, SMTO_ABORTIFHUNG, 250, out res);
                }
                catch { }
            }
        }

        public static void ForceForeground(IntPtr hWnd)
        {
            if (IsIconic(hWnd))
            {
                ShowWindow(hWnd, SW_RESTORE);
                Thread.Sleep(120);
            }

            IntPtr fg = GetForegroundWindow();
            if (fg == hWnd) return;

            uint fgPid;
            uint fgThread = GetWindowThreadProcessId(fg, out fgPid);
            uint targetPid;
            uint targetThread = GetWindowThreadProcessId(hWnd, out targetPid);
            uint curThread = GetCurrentThreadId();

            bool attachedFg = false;
            bool attachedTarget = false;
            try
            {
                if (fgThread != 0 && fgThread != curThread)
                    attachedFg = AttachThreadInput(curThread, fgThread, true);
                if (targetThread != 0 && targetThread != curThread && targetThread != fgThread)
                    attachedTarget = AttachThreadInput(curThread, targetThread, true);

                SetForegroundWindow(hWnd);
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(curThread, targetThread, false);
                if (attachedFg) AttachThreadInput(curThread, fgThread, false);
            }

            Thread.Sleep(80);
        }

        public static void ClickAt(int x, int y)
        {
            SetCursorPos(x, y);
            Thread.Sleep(35);

            var inputs = new INPUT[2];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
            inputs[1].type = INPUT_MOUSE;
            inputs[1].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;

            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(50);
        }

        public static void SendCtrlAAndBackspace()
        {
            var selectAll = new INPUT[4];
            selectAll[0].type = INPUT_KEYBOARD;
            selectAll[0].u.ki.wVk = VK_CONTROL;

            selectAll[1].type = INPUT_KEYBOARD;
            selectAll[1].u.ki.wVk = VK_A;

            selectAll[2].type = INPUT_KEYBOARD;
            selectAll[2].u.ki.wVk = VK_A;
            selectAll[2].u.ki.dwFlags = KEYEVENTF_KEYUP;

            selectAll[3].type = INPUT_KEYBOARD;
            selectAll[3].u.ki.wVk = VK_CONTROL;
            selectAll[3].u.ki.dwFlags = KEYEVENTF_KEYUP;

            SendInput(4, selectAll, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(40);

            SendVirtualKey(VK_BACK);
            Thread.Sleep(40);
        }

        public static void SendVirtualKey(ushort vk)
        {
            var inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = vk;

            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = vk;
            inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;

            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// Types Unicode text directly via Win32 SendInput(KEYEVENTF_UNICODE).
        /// Works with React/Vue/CEF/WebView2 controlled inputs, bypasses Chinese IME,
        /// handles all special characters, and never touches the Windows clipboard.
        /// </summary>
        public static bool SendUnicodeText(string text, int charDelayMs = 10)
        {
            if (string.IsNullOrEmpty(text)) return true;
            int inputSize = Marshal.SizeOf(typeof(INPUT));

            foreach (char ch in text)
            {
                var inputs = new INPUT[2];
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].u.ki.wVk = 0;
                inputs[0].u.ki.wScan = ch;
                inputs[0].u.ki.dwFlags = KEYEVENTF_UNICODE;

                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].u.ki.wVk = 0;
                inputs[1].u.ki.wScan = ch;
                inputs[1].u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;

                uint sent = SendInput(2, inputs, inputSize);
                if (sent != 2) return false;
                if (charDelayMs > 0) Thread.Sleep(charDelayMs);
            }
            return true;
        }
    }
}
