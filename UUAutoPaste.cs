using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UUAutoPaste
{
    static class Program
    {
        private static Mutex _singleInstanceMutex;

        [STAThread]
        static void Main()
        {
            EnableHighDpi();

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\UUAutoPaste_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("UU远程自动粘贴助手已经在运行中，请查看任务栏右下角托盘图标。", "UU远程自动粘贴", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayAppContext());

            GC.KeepAlive(_singleInstanceMutex);
        }

        private static void EnableHighDpi()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    return;
            }
            catch { }
            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch { }
        }
    }

    public class TrayAppContext : ApplicationContext
    {
        private const string TargetProcessName = "GameViewer";
        private const string RunRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunRegValueName = "UUAutoPaste";

        private readonly NotifyIcon _trayIcon;
        private readonly ListenerForm _listenerForm;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _strictModeItem;
        private readonly ToolStripMenuItem _autoStartItem;
        private readonly Dictionary<int, ToolStripMenuItem> _delayItems = new Dictionary<int, ToolStripMenuItem>();

        private readonly List<string> _logs = new List<string>();
        private readonly object _logLock = new object();
        private LogForm _logForm;

        private bool _enabled = true;
        private bool _strictImeOnly = false;
        private int _delayMs = 250;

        private uint _lastSeqNum = 0;
        private string _lastPastedText = null;
        private long _lastPastedTick = 0;
        private long _lastCopyCutTick = 0;
        private string _pendingText = null;
        private string _pendingOwner = null;
        private System.Windows.Forms.Timer _pasteTimer;

        private IntPtr _kbHookId = IntPtr.Zero;
        private NativeMethods.LowLevelKeyboardProc _kbProc;

        private Icon _activeIcon;
        private Icon _pausedIcon;

        public TrayAppContext()
        {
            _activeIcon = CreateTrayIcon(true);
            _pausedIcon = CreateTrayIcon(false);

            var menu = new ContextMenuStrip
            {
                Font = SystemFonts.MessageBoxFont
            };

            _toggleItem = new ToolStripMenuItem("状态：已开启（点击暂停）", null, OnToggleEnabled);
            menu.Items.Add(_toggleItem);
            menu.Items.Add(new ToolStripSeparator());

            var delayMenu = new ToolStripMenuItem("同步等待延迟");
            AddDelayOption(delayMenu, 150, "150 ms（局域网极速）");
            AddDelayOption(delayMenu, 250, "250 ms（推荐）");
            AddDelayOption(delayMenu, 400, "400 ms（跨网稳定）");
            AddDelayOption(delayMenu, 600, "600 ms（高延迟网络）");
            menu.Items.Add(delayMenu);

            _strictModeItem = new ToolStripMenuItem("严格模式（仅已知输入法进程写入）", null, OnToggleStrictMode);
            _strictModeItem.Checked = _strictImeOnly;
            menu.Items.Add(_strictModeItem);

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add(new ToolStripMenuItem("查看实时日志", null, OnShowLog));

            _autoStartItem = new ToolStripMenuItem("开机自启动", null, OnToggleAutoStart);
            _autoStartItem.Checked = IsAutoStartEnabled();
            menu.Items.Add(_autoStartItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("退出", null, OnExit));

            _trayIcon = new NotifyIcon
            {
                Icon = _activeIcon,
                Text = "UU远程自动粘贴：已开启",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += OnShowLog;

            _pasteTimer = new System.Windows.Forms.Timer();
            _pasteTimer.Tick += OnPasteTimerTick;

            _listenerForm = new ListenerForm(OnClipboardUpdate);
            _lastSeqNum = NativeMethods.GetClipboardSequenceNumber();

            InstallKeyboardHook();

            Log("启动成功。目标窗口进程: " + TargetProcessName + "，默认延迟: " + _delayMs + "ms");
            _trayIcon.ShowBalloonTip(2500, "UU远程自动粘贴已启动", "在 UU远程窗口内用微信/豆包语音输入后，将自动发送 Ctrl+V 粘贴到 Mac。", ToolTipIcon.Info);
        }

        private void AddDelayOption(ToolStripMenuItem parent, int ms, string label)
        {
            var item = new ToolStripMenuItem(label, null, (s, e) => SetDelay(ms));
            item.Checked = (ms == _delayMs);
            _delayItems[ms] = item;
            parent.DropDownItems.Add(item);
        }

        private void SetDelay(int ms)
        {
            _delayMs = ms;
            foreach (var kv in _delayItems)
            {
                kv.Value.Checked = (kv.Key == ms);
            }
            Log("同步等待延迟已调整为 " + ms + "ms");
        }

        private void OnToggleEnabled(object sender, EventArgs e)
        {
            _enabled = !_enabled;
            _toggleItem.Text = _enabled ? "状态：已开启（点击暂停）" : "状态：已暂停（点击开启）";
            _trayIcon.Icon = _enabled ? _activeIcon : _pausedIcon;
            _trayIcon.Text = _enabled ? "UU远程自动粘贴：已开启" : "UU远程自动粘贴：已暂停";
            Log(_enabled ? "已恢复自动粘贴" : "已暂停自动粘贴");
        }

        private void OnToggleStrictMode(object sender, EventArgs e)
        {
            _strictImeOnly = !_strictImeOnly;
            _strictModeItem.Checked = _strictImeOnly;
            Log("严格模式已" + (_strictImeOnly ? "开启（仅微信/豆包输入法进程）" : "关闭（所有非 UU远程写入均触发）"));
        }

        private bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKeyPath, false))
                {
                    if (key == null) return false;
                    var val = key.GetValue(RunRegValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        private void OnToggleAutoStart(object sender, EventArgs e)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKeyPath, true))
                {
                    if (key == null) return;
                    if (IsAutoStartEnabled())
                    {
                        key.DeleteValue(RunRegValueName, false);
                        _autoStartItem.Checked = false;
                        Log("已取消开机自启动");
                    }
                    else
                    {
                        key.SetValue(RunRegValueName, "\"" + Application.ExecutablePath + "\"");
                        _autoStartItem.Checked = true;
                        Log("已开启开机自启动");
                    }
                }
            }
            catch (Exception ex)
            {
                Log("设置开机自启动失败: " + ex.Message);
            }
        }

        private void OnShowLog(object sender, EventArgs e)
        {
            if (_logForm == null || _logForm.IsDisposed)
            {
                _logForm = new LogForm();
                lock (_logLock)
                {
                    _logForm.SetLogs(_logs);
                }
                _logForm.Show();
            }
            else
            {
                _logForm.BringToFront();
                _logForm.Activate();
            }
        }

        private void OnExit(object sender, EventArgs e)
        {
            _pasteTimer.Stop();
            _pasteTimer.Dispose();
            UninstallKeyboardHook();
            _listenerForm.Close();
            _listenerForm.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            if (_activeIcon != null) _activeIcon.Dispose();
            if (_pausedIcon != null) _pausedIcon.Dispose();
            ExitThread();
        }

        private void InstallKeyboardHook()
        {
            _kbProc = KeyboardHookCallback;
            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                _kbHookId = NativeMethods.SetWindowsHookEx(
                    NativeMethods.WH_KEYBOARD_LL,
                    _kbProc,
                    NativeMethods.GetModuleHandle(curModule.ModuleName),
                    0);
            }
        }

        private void UninstallKeyboardHook()
        {
            if (_kbHookId != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_kbHookId);
                _kbHookId = IntPtr.Zero;
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
            {
                int vkCode = Marshal.ReadInt32(lParam);
                // Detect Ctrl+C (0x43) or Ctrl+X (0x58) or Win+C / Win+X
                if (vkCode == 0x43 || vkCode == 0x58)
                {
                    bool ctrlDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
                    bool winDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
                    if (ctrlDown || winDown)
                    {
                        _lastCopyCutTick = Environment.TickCount;
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_kbHookId, nCode, wParam, lParam);
        }

        private void OnClipboardUpdate()
        {
            if (!_enabled) return;

            uint seq = NativeMethods.GetClipboardSequenceNumber();
            if (seq == _lastSeqNum) return;
            _lastSeqNum = seq;

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            string fgProc = GetProcessNameFromHwnd(fgHwnd);

            // Only care when UU Remote (or a transient IME popup) is foreground
            bool isTargetFg = string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase);
            bool isImeFg = IsKnownImeProcess(fgProc);
            if (!isTargetFg && !isImeFg)
            {
                return;
            }

            IntPtr ownerHwnd = NativeMethods.GetClipboardOwner();
            string ownerProc = GetProcessNameFromHwnd(ownerHwnd);

            // Never trigger when GameViewer itself updated the clipboard (synced from Mac)
            if (string.Equals(ownerProc, TargetProcessName, StringComparison.OrdinalIgnoreCase))
            {
                Log("[跳过] 剪贴板来源为 GameViewer（来自远端 Mac 复制同步）");
                return;
            }

            // Ignore right after user pressed Ctrl+C / Ctrl+X
            long elapsedSinceCopy = unchecked((uint)(Environment.TickCount - _lastCopyCutTick));
            if (_lastCopyCutTick != 0 && elapsedSinceCopy < 1500)
            {
                Log("[跳过] 刚刚按下复制/剪切键 (" + elapsedSinceCopy + "ms 前)，owner=" + (ownerProc ?? "null"));
                return;
            }

            if (_strictImeOnly && !IsKnownImeProcess(ownerProc))
            {
                Log("[跳过-严格模式] 来源进程非输入法: " + (ownerProc ?? "null"));
                return;
            }

            string text = TryGetClipboardText();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            // Dedup identical text within 1.5s
            long elapsedSincePaste = unchecked((uint)(Environment.TickCount - _lastPastedTick));
            if (_lastPastedText == text && _lastPastedTick != 0 && elapsedSincePaste < 1500)
            {
                Log("[跳过] 1.5 秒内重复内容，owner=" + (ownerProc ?? "null"));
                return;
            }

            _pendingText = text;
            _pendingOwner = ownerProc ?? "unknown";
            _pasteTimer.Stop();
            _pasteTimer.Interval = _delayMs;
            _pasteTimer.Start();
            Log("[检测到文本] 准备在 " + _delayMs + "ms 后粘贴 | fg=" + fgProc + " | owner=" + _pendingOwner + " | 预览=\"" + Truncate(text, 24) + "\"");
        }

        private void OnPasteTimerTick(object sender, EventArgs e)
        {
            _pasteTimer.Stop();
            if (!_enabled) return;

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            string fgProc = GetProcessNameFromHwnd(fgHwnd);
            if (!string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase))
            {
                Log("[取消粘贴] 当前前台窗口已变为 " + (fgProc ?? "unknown") + "，不是 UU远程");
                return;
            }

            // Wait briefly if user is still holding a modifier key
            int waited = 0;
            while (waited < 400 && IsAnyModifierHeld())
            {
                Thread.Sleep(25);
                waited += 25;
            }

            bool ok = SendCtrlV();
            if (ok)
            {
                _lastPastedText = _pendingText;
                _lastPastedTick = Environment.TickCount;
                Log("[已自动粘贴] Ctrl+V 发送成功 | 长度=" + (_pendingText != null ? _pendingText.Length : 0) + " | owner=" + _pendingOwner);
            }
            else
            {
                Log("[粘贴失败] SendInput 返回 0，Win32Error=" + Marshal.GetLastWin32Error());
            }
        }

        private static bool IsAnyModifierHeld()
        {
            return (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
        }

        private static bool SendCtrlV()
        {
            // Send hardware scan codes + virtual key codes so GameViewer reliably forwards to Mac
            var ctrlDown = CreateKeyInput(NativeMethods.VK_LCONTROL, 0x1D, false);
            var vDown = CreateKeyInput(NativeMethods.VK_V, 0x2F, false);
            var vUp = CreateKeyInput(NativeMethods.VK_V, 0x2F, true);
            var ctrlUp = CreateKeyInput(NativeMethods.VK_LCONTROL, 0x1D, true);

            uint r1 = NativeMethods.SendInput(1, new[] { ctrlDown }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(25);
            uint r2 = NativeMethods.SendInput(1, new[] { vDown }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(25);
            uint r3 = NativeMethods.SendInput(1, new[] { vUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(25);
            uint r4 = NativeMethods.SendInput(1, new[] { ctrlUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));

            return r1 > 0 && r2 > 0 && r3 > 0 && r4 > 0;
        }

        private static NativeMethods.INPUT CreateKeyInput(ushort vk, ushort scan, bool keyUp)
        {
            var input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = scan;
            input.u.ki.dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }

        private static string TryGetClipboardText()
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        return Clipboard.GetText();
                    }
                    return null;
                }
                catch
                {
                    Thread.Sleep(15);
                }
            }
            return null;
        }

        private static bool IsKnownImeProcess(string procName)
        {
            if (string.IsNullOrEmpty(procName)) return false;
            string lower = procName.ToLowerInvariant();
            return lower.Contains("wetype") || lower.Contains("doubao") || lower.Contains("imeservice") || lower.Contains("voicekey");
        }

        private static string GetProcessNameFromHwnd(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            try
            {
                uint pid;
                NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return null;
                using (var proc = Process.GetProcessById((int)pid))
                {
                    return proc.ProcessName;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }

        private void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message;
            lock (_logLock)
            {
                _logs.Add(line);
                if (_logs.Count > 200) _logs.RemoveAt(0);
            }
            if (_logForm != null && !_logForm.IsDisposed)
            {
                _logForm.AppendLine(line);
            }
        }

        private static Icon CreateTrayIcon(bool active)
        {
            int size = Math.Max(32, SystemInformation.SmallIconSize.Width * 2);
            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                int pad = Math.Max(2, size / 16);
                using (var bg = new SolidBrush(active ? Color.FromArgb(16, 163, 127) : Color.FromArgb(130, 130, 130)))
                {
                    g.FillEllipse(bg, pad, pad, size - pad * 2, size - pad * 2);
                }
                using (var font = new Font("Segoe UI", size * 0.38f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(Color.White))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("UU", font, fg, new RectangleF(0, size * 0.03f, size, size), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
                NativeMethods.DestroyIcon(hIcon);
                return icon;
            }
        }
    }

    public class ListenerForm : Form
    {
        private readonly Action _onClipboardUpdate;

        public ListenerForm(Action onClipboardUpdate)
        {
            _onClipboardUpdate = onClipboardUpdate;
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            Opacity = 0;
            FormBorderStyle = FormBorderStyle.None;
            CreateHandle();
            NativeMethods.AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                if (_onClipboardUpdate != null) _onClipboardUpdate();
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (IsHandleCreated)
            {
                NativeMethods.RemoveClipboardFormatListener(Handle);
            }
            base.Dispose(disposing);
        }
    }

    public class LogForm : Form
    {
        private readonly TextBox _box;

        public LogForm()
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "UU远程自动粘贴 - 实时日志";
            Width = 860;
            Height = 480;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);

            _box = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            Controls.Add(_box);
        }

        public void SetLogs(List<string> lines)
        {
            _box.Text = string.Join(Environment.NewLine, lines.ToArray());
            _box.SelectionStart = _box.Text.Length;
            _box.ScrollToCaret();
        }

        public void AppendLine(string line)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLine), line);
                return;
            }
            if (_box.TextLength > 0) _box.AppendText(Environment.NewLine);
            _box.AppendText(line);
        }
    }

    internal static class NativeMethods
    {
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_SYSKEYDOWN = 0x0104;

        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_LCONTROL = 0xA2;
        public const ushort VK_MENU = 0x12;
        public const ushort VK_SHIFT = 0x10;
        public const ushort VK_LWIN = 0x5B;
        public const ushort VK_RWIN = 0x5C;
        public const ushort VK_V = 0x56;

        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        public static extern IntPtr GetClipboardOwner();

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamR;
        }
    }
}
