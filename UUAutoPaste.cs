using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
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
        private const string MutexName = "Local\\UUAutoPaste_SingleInstance_Mutex";
        private const string ShowEventName = "Local\\UUAutoPaste_ShowMainWindow_Event";

        private static Mutex _singleInstanceMutex;

        [STAThread]
        static void Main(string[] args)
        {
            EnableHighDpi();

            bool startMinimized = false;
            if (args != null)
            {
                foreach (var arg in args)
                {
                    if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting(ShowEventName))
                    {
                        ev.Set();
                    }
                }
                catch { }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayAppContext(startMinimized, ShowEventName));

            GC.KeepAlive(_singleInstanceMutex);
        }

        private static void EnableHighDpi()
        {
            try
            {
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

    public enum MiddleKeyTarget
    {
        RightAlt,
        RightCtrl
    }

    public class AppConfig
    {
        public int DelayMs = 250;
        public bool StrictImeOnly = false;
        public bool MiddleKeyEnabled = true;
        public MiddleKeyTarget MiddleKeyTarget = MiddleKeyTarget.RightAlt;
        public bool DisableInGame = true;
        public string CustomGames = "";
        public bool ProtectLocalScreenshot = true;

        private static string ConfigPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UUAutoPaste");
                return Path.Combine(dir, "config.ini");
            }
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                foreach (var raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string key = line.Substring(0, idx).Trim();
                    string val = line.Substring(idx + 1).Trim();
                    if (key == "DelayMs")
                    {
                        int ms;
                        if (int.TryParse(val, out ms) && (ms == 150 || ms == 250 || ms == 400 || ms == 600))
                            cfg.DelayMs = ms;
                    }
                    else if (key == "StrictImeOnly")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) cfg.StrictImeOnly = b;
                    }
                    else if (key == "MiddleKeyEnabled")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) cfg.MiddleKeyEnabled = b;
                    }
                    else if (key == "MiddleKeyTarget")
                    {
                        if (string.Equals(val, "RightCtrl", StringComparison.OrdinalIgnoreCase))
                            cfg.MiddleKeyTarget = MiddleKeyTarget.RightCtrl;
                        else
                            cfg.MiddleKeyTarget = MiddleKeyTarget.RightAlt;
                    }
                    else if (key == "DisableInGame")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) cfg.DisableInGame = b;
                    }
                    else if (key == "CustomGames")
                    {
                        cfg.CustomGames = val;
                    }
                    else if (key == "ProtectLocalScreenshot")
                    {
                        bool b;
                        if (bool.TryParse(val, out b)) cfg.ProtectLocalScreenshot = b;
                    }
                }
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(ConfigPath, new[]
                {
                    "DelayMs=" + DelayMs,
                    "StrictImeOnly=" + StrictImeOnly,
                    "MiddleKeyEnabled=" + MiddleKeyEnabled,
                    "MiddleKeyTarget=" + MiddleKeyTarget,
                    "DisableInGame=" + DisableInGame,
                    "CustomGames=" + (CustomGames ?? ""),
                    "ProtectLocalScreenshot=" + ProtectLocalScreenshot
                }, Encoding.UTF8);
            }
            catch { }
        }

        public HashSet<string> GetCustomGameSet()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(CustomGames)) return set;
            var parts = CustomGames.Split(new[] { ',', ';', '，', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                string name = p.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4);
                if (!string.IsNullOrEmpty(name))
                    set.Add(name);
            }
            return set;
        }
    }

    // ==================== Foreground Game Detector ====================

    public static class GameDetector
    {
        private static readonly HashSet<string> NonGameProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // System & shell
            "explorer", "applicationframehost", "shellexperiencehost", "startmenuexperiencehost",
            "searchhost", "searchapp", "lockapp", "taskmgr", "mmc", "regedit", "systemsettings",
            "textinputhost", "dwm", "csrss", "sihost",
            // Remote desktop & this app
            "gameviewer", "uuautopaste", "mstsc", "todesk", "sunloginclient", "rustdesk", "parsec", "moonlight",
            // Browsers
            "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "arc", "360chrome", "qqbrowser",
            // Chat & productivity
            "weixin", "wechat", "wxwork", "qq", "tim", "telegram", "discord", "slack", "dingtalk", "feishu", "lark",
            "doubao", "doubaoimesettings", "wetype_server", "wetype_renderer", "voicekey",
            // Dev & Office
            "antigravity", "code", "devenv", "idea64", "pycharm64", "webstorm64", "notepad", "notepad++",
            "windowsterminal", "powershell", "pwsh", "cmd", "wt",
            "winword", "excel", "powerpnt", "wps", "et", "wpp", "obsidian", "notion",
            // Media & Steam utilities
            "potplayer", "potplayermini", "potplayermini64", "vlc", "mpv", "bilibili", "cloudmusic", "qqmusic",
            "obs64", "obs32", "wallpaper32", "wallpaper64", "losslessscaling", "soundpad",
            // Game launchers themselves (not games)
            "steam", "steamwebhelper", "epicgameslauncher", "wegame", "battle.net", "hoyoplay",
            "upc", "eadesktop", "riotclientux", "riotclientservices", "goggalaxy"
        };

        private static readonly string[] GamePathMarkers = new[]
        {
            @"\steamapps\common\",
            @"\epic games\",
            @"\wegameapps\",
            @"\riot games\",
            @"\xboxgames\",
            @"\gog galaxy\games\",
            @"\ubisoft game launcher\games\",
            @"\ea games\",
            @"\origin games\",
            @"\mihoyo\",
            @"\hoyoplay\games\",
            @"\genshin impact\",
            @"\star rail\",
            @"\zenlesszonezero\",
            @"\wuthering waves\",
            @"\tencentgames\",
            @"\rockstar games\",
            @"\blizzard\"
        };

        private static readonly string[] ExcludedPathSubstrings = new[]
        {
            @"\wallpaper_engine\",
            @"\lossless scaling\",
            @"\soundpad\",
            @"\steamvr\",
            @"\obs studio\"
        };

        private static readonly HashSet<string> KnownGameProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "yuanshen", "genshinimpact", "starrail", "zenlesszonezero", "bh3", "honkai3rd",
            "league of legends", "valorant-win64-shipping", "cs2", "csgo", "dota2", "tslgame",
            "r5apex", "overwatch", "wow", "wowclassic", "diablo iv", "eldenring", "cyberpunk2077",
            "gta5", "rdr2", "narakabladepoint", "mhworld", "monsterhunterrise", "monsterhunterwilds",
            "palworld-win64-shipping", "helldivers2", "bg3", "bg3_dx11", "crossfire", "dnf",
            "deltaforceclient-win64-shipping", "b1-win64-shipping", "wuthering waves"
        };

        public static bool IsForegroundGame(IntPtr hwnd, HashSet<string> customGames, out string procName, out string reason)
        {
            procName = "";
            reason = "";
            if (hwnd == IntPtr.Zero) return false;

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return false;

            string fullPath = GetProcessImagePath(pid);
            if (!string.IsNullOrEmpty(fullPath))
            {
                procName = Path.GetFileNameWithoutExtension(fullPath);
            }
            else
            {
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                    {
                        procName = p.ProcessName;
                    }
                }
                catch { return false; }
            }

            if (string.IsNullOrEmpty(procName)) return false;

            // 1. User custom game list takes top priority
            if (customGames != null && customGames.Contains(procName))
            {
                reason = "自定义游戏列表";
                return true;
            }

            // 2. Never misclassify desktop, browsers, chat, or UU Remote (GameViewer)
            if (NonGameProcesses.Contains(procName))
            {
                return false;
            }

            string lowerProc = procName.ToLowerInvariant();

            // 3. Known game process names or Unreal Engine shipping binary
            if (KnownGameProcesses.Contains(procName) ||
                lowerProc.EndsWith("-win64-shipping") ||
                lowerProc.EndsWith("-win32-shipping"))
            {
                reason = "游戏引擎/进程特征";
                return true;
            }

            // 4. Executable path in known game platform directory or Unity/Anti-Cheat folder
            if (!string.IsNullOrEmpty(fullPath))
            {
                string lowerPath = fullPath.ToLowerInvariant();
                bool excluded = false;
                foreach (var ex in ExcludedPathSubstrings)
                {
                    if (lowerPath.Contains(ex)) { excluded = true; break; }
                }

                if (!excluded)
                {
                    foreach (var marker in GamePathMarkers)
                    {
                        if (lowerPath.Contains(marker))
                        {
                            reason = "游戏平台目录";
                            return true;
                        }
                    }

                    try
                    {
                        string dir = Path.GetDirectoryName(fullPath);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            if (File.Exists(Path.Combine(dir, "UnityPlayer.dll")) ||
                                Directory.Exists(Path.Combine(dir, "EasyAntiCheat")) ||
                                Directory.Exists(Path.Combine(dir, "BattlEye")))
                            {
                                reason = "Unity/反作弊目录";
                                return true;
                            }
                        }
                    }
                    catch { }
                }
            }

            // 5. Exclusive Direct3D fullscreen check (Windows Shell API)
            try
            {
                int state;
                if (NativeMethods.SHQueryUserNotificationState(out state) == 0 && state == 3) // QUNS_RUNNING_D3D_FULL_SCREEN
                {
                    reason = "全屏 3D 游戏";
                    return true;
                }
            }
            catch { }

            // 6. Borderless fullscreen non-whitelisted app check
            if (IsBorderlessFullscreen(hwnd))
            {
                reason = "无边框全屏应用";
                return true;
            }

            return false;
        }

        private static bool IsBorderlessFullscreen(IntPtr hwnd)
        {
            try
            {
                var sb = new StringBuilder(64);
                NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
                string cls = sb.ToString();
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;

                int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
                bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
                if (hasCaption) return false;

                NativeMethods.RECT wRect;
                if (!NativeMethods.GetWindowRect(hwnd, out wRect)) return false;

                IntPtr mon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                var mi = new NativeMethods.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (!NativeMethods.GetMonitorInfo(mon, ref mi)) return false;

                int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                int winW = wRect.Right - wRect.Left;
                int winH = wRect.Bottom - wRect.Top;

                return winW >= monW && winH >= monH &&
                       Math.Abs(wRect.Left - mi.rcMonitor.Left) <= 2 &&
                       Math.Abs(wRect.Top - mi.rcMonitor.Top) <= 2;
            }
            catch
            {
                return false;
            }
        }

        public static string GetProcessImagePath(uint pid)
        {
            IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                if (NativeMethods.QueryFullProcessImageName(hProc, 0, sb, ref len))
                {
                    return sb.ToString(0, len);
                }
            }
            catch { }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
            return null;
        }
    }

    // ==================== Tray App Controller ====================

    public class TrayAppContext : ApplicationContext
    {
        public const string AppVersion = "v1.3.4";
        private const string TargetProcessName = "GameViewer";
        private const string RunRegKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunRegValueName = "UUAutoPaste";
        private static readonly IntPtr SelfInjectedExtraInfo = new IntPtr(0x55554150);
        private const long ScreenshotCacheTtlMs = 5 * 60 * 1000; // 5 minutes

        private readonly AppConfig _config;
        private readonly NotifyIcon _trayIcon;
        private readonly ListenerForm _listenerForm;
        private readonly MainForm _mainForm;
        private readonly ToolStripMenuItem _togglePasteItem;
        private readonly ToolStripMenuItem _toggleScreenshotProtectItem;
        private readonly ToolStripMenuItem _toggleMiddleItem;
        private readonly ToolStripMenuItem _autoStartItem;
        private readonly Dictionary<int, ToolStripMenuItem> _delayItems = new Dictionary<int, ToolStripMenuItem>();

        private readonly List<string> _logs = new List<string>();
        private readonly object _logLock = new object();

        private bool _pasteEnabled = true;
        private int _pasteCount = 0;

        // Middle-button remap state (shared between UI thread and dedicated hook thread)
        private int _middleRemappedDown = 0; // 0 = up, 1 = down (Interlocked)
        private int _middlePressGeneration = 0; // incremented on every WM_MBUTTONDOWN (Interlocked)
        private volatile int _middleDownTick = 0;
        private volatile int _activeRemappedKey = (int)MiddleKeyTarget.RightAlt;
        private System.Windows.Forms.Timer _rawMiddleUpGraceTimer;
        private int _rawMiddleUpGen = 0;
        private volatile bool _middleKeyEnabled = true;
        private volatile int _middleKeyTargetVal = (int)MiddleKeyTarget.RightAlt;
        private volatile bool _disableInGame = true;
        private HashSet<string> _customGameSet;
        private IntPtr _lastCheckedFgHwnd = IntPtr.Zero;
        private volatile uint _gameViewerPid = 0;
        private volatile bool _foregroundIsGame = false;
        private volatile bool _foregroundIsGameViewer = false;
        private string _foregroundGameProc = "";
        private string _foregroundGameReason = "";
        private System.Windows.Forms.Timer _fgPollTimer;

        // Async key-injection worker (prevents synchronous SendInput re-entrancy inside WH_MOUSE_LL)
        private struct KeyInjectItem
        {
            public MiddleKeyTarget Target;
            public bool KeyUp;
        }
        private readonly Queue<KeyInjectItem> _keyInjectQueue = new Queue<KeyInjectItem>();
        private readonly object _keyInjectLock = new object();
        private readonly AutoResetEvent _keyInjectSignal = new AutoResetEvent(false);
        private Thread _keyInjectThread;

        // Stuck Right-Alt / Right-Ctrl auto-release guard state
        private volatile int _lastPhysicalRAltDownTick = 0;
        private volatile int _physicalRAltReleasedTick = 0;
        private volatile int _lastPhysicalRCtrlDownTick = 0;
        private volatile int _physicalRCtrlReleasedTick = 0;
        private volatile int _lastPhysicalLCtrlDownTick = 0;
        private int _lastAutoReleaseRAltTick = 0;
        private int _lastAutoReleaseRCtrlTick = 0;

        // Clipboard auto-paste state
        private uint _lastSeqNum = 0;
        private string _lastPastedText = null;
        private long _lastPastedTick = 0;
        private volatile int _lastCopyCutTick = 0;
        private volatile int _lastCopyInGameViewerTick = 0;
        private string _pendingText = null;
        private string _pendingOwner = null;
        private System.Windows.Forms.Timer _pasteTimer;

        // Local screenshot protection state (UI thread only, except volatile flags)
        private Bitmap _cachedImage = null;
        private byte[] _cachedPngBytes = null;
        private long _cachedImageTick = 0;
        private string _cachedImageSource = "";
        private volatile bool _hasCachedImage = false;
        private volatile bool _protectLocalScreenshot = true;
        private volatile bool _corruptedByGameViewer = false;
        private bool _selfWritingClipboard = false;
        private volatile bool _restoringPaste = false;
        private volatile bool _screenshotNeedsRestoreOnLocalPaste = false;
        private System.Windows.Forms.Timer _screenshotCaptureRetryTimer;
        private int _screenshotCaptureRetriesLeft = 0;
        private string _screenshotRetrySource = "";
        private readonly uint _cfFileGroupDescriptorW;
        private readonly uint _cfFileContents;
        private readonly uint _cfPng;
        private readonly uint _cfImagePng;

        // Dedicated hook thread & self-healing watchdog state
        private Thread _hookThread;
        private uint _hookThreadId = 0;
        private ManualResetEventSlim _hookThreadReady = new ManualResetEventSlim(false);
        private IntPtr _kbHookId = IntPtr.Zero;
        private NativeMethods.LowLevelKeyboardProc _kbProc;
        private IntPtr _mouseHookId = IntPtr.Zero;
        private NativeMethods.LowLevelMouseProc _mouseProc;
        private volatile int _lastMouseHookTick = 0;
        private volatile int _lastKbHookTick = 0;
        private NativeMethods.POINT _lastWatchCursorPos;
        private int _lastWatchCheckTick = 0;
        private int _missedMouseMoveChecks = 0;
        private int _missedKbHookChecks = 0;
        private int _lastHookReinstallTick = 0;

        private EventWaitHandle _showEvent;
        private Thread _showWatcherThread;
        private volatile bool _exiting = false;

        private Icon _activeIcon;
        private Icon _pausedIcon;

        public bool IsPasteEnabled { get { return _pasteEnabled; } }
        public int DelayMs { get { return _config.DelayMs; } }
        public bool StrictImeOnly { get { return _config.StrictImeOnly; } }
        public bool ProtectLocalScreenshot { get { return _config.ProtectLocalScreenshot; } }
        public int PasteCount { get { return _pasteCount; } }
        public bool MiddleKeyEnabled { get { return _config.MiddleKeyEnabled; } }
        public MiddleKeyTarget MiddleKeyTarget { get { return _config.MiddleKeyTarget; } }
        public bool DisableInGame { get { return _config.DisableInGame; } }
        public string CustomGamesRaw { get { return _config.CustomGames; } }
        public bool ForegroundIsGame { get { return _foregroundIsGame; } }
        public string ForegroundGameProc { get { return _foregroundGameProc; } }

        public TrayAppContext(bool startMinimized, string showEventName)
        {
            _config = AppConfig.Load();
            _middleKeyEnabled = _config.MiddleKeyEnabled;
            _middleKeyTargetVal = (int)_config.MiddleKeyTarget;
            _disableInGame = _config.DisableInGame;
            _protectLocalScreenshot = _config.ProtectLocalScreenshot;
            _customGameSet = _config.GetCustomGameSet();
            _cfFileGroupDescriptorW = NativeMethods.RegisterClipboardFormat("FileGroupDescriptorW");
            _cfFileContents = NativeMethods.RegisterClipboardFormat("FileContents");
            _cfPng = NativeMethods.RegisterClipboardFormat("PNG");
            _cfImagePng = NativeMethods.RegisterClipboardFormat("image/png");
            _activeIcon = CreateTrayIcon(true);
            _pausedIcon = CreateTrayIcon(false);

            var menu = new ContextMenuStrip
            {
                Font = SystemFonts.MessageBoxFont
            };

            var openItem = new ToolStripMenuItem("打开主界面", null, (s, e) => ShowMainWindow());
            openItem.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());

            _togglePasteItem = new ToolStripMenuItem("UU远程自动粘贴", null, (s, e) => SetPasteEnabled(!_pasteEnabled))
            {
                Checked = _pasteEnabled
            };
            menu.Items.Add(_togglePasteItem);

            _toggleScreenshotProtectItem = new ToolStripMenuItem("本机截图防覆写保护", null, (s, e) => SetProtectLocalScreenshot(!_config.ProtectLocalScreenshot))
            {
                Checked = _config.ProtectLocalScreenshot
            };
            menu.Items.Add(_toggleScreenshotProtectItem);

            _toggleMiddleItem = new ToolStripMenuItem("鼠标中键语音映射", null, (s, e) => SetMiddleKeyEnabled(!_config.MiddleKeyEnabled))
            {
                Checked = _config.MiddleKeyEnabled
            };
            menu.Items.Add(_toggleMiddleItem);

            var delayMenu = new ToolStripMenuItem("同步等待延迟");
            AddDelayOption(delayMenu, 150, "150 ms（局域网极速）");
            AddDelayOption(delayMenu, 250, "250 ms（推荐）");
            AddDelayOption(delayMenu, 400, "400 ms（跨网稳定）");
            AddDelayOption(delayMenu, 600, "600 ms（高延迟网络）");
            menu.Items.Add(delayMenu);

            _autoStartItem = new ToolStripMenuItem("开机自启动", null, (s, e) => SetAutoStart(!IsAutoStartEnabled()))
            {
                Checked = IsAutoStartEnabled()
            };
            menu.Items.Add(_autoStartItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("立即重建键鼠钩子", null, (s, e) => RequestHookReinstall("手动触发")));
            menu.Items.Add(new ToolStripMenuItem("完全退出", null, (s, e) => ExitApp()));

            _trayIcon = new NotifyIcon
            {
                Icon = _activeIcon,
                Text = "UU远程语音助手：运行中（左键打开界面）",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowMainWindow();
            };
            _trayIcon.DoubleClick += (s, e) => ShowMainWindow();

            _pasteTimer = new System.Windows.Forms.Timer();
            _pasteTimer.Tick += OnPasteTimerTick;

            _screenshotCaptureRetryTimer = new System.Windows.Forms.Timer { Interval = 80 };
            _screenshotCaptureRetryTimer.Tick += OnScreenshotCaptureRetryTick;

            _rawMiddleUpGraceTimer = new System.Windows.Forms.Timer { Interval = 60 };
            _rawMiddleUpGraceTimer.Tick += OnRawMiddleUpGraceTick;

            _fgPollTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _fgPollTimer.Tick += OnForegroundPollTick;
            _fgPollTimer.Start();

            _listenerForm = new ListenerForm(OnClipboardUpdate, OnRawMiddleButtonUp);
            _lastSeqNum = NativeMethods.GetClipboardSequenceNumber();

            _mainForm = new MainForm(this, _activeIcon);

            NativeMethods.GetCursorPos(out _lastWatchCursorPos);
            _lastWatchCheckTick = Environment.TickCount;
            _lastMouseHookTick = Environment.TickCount;
            _lastKbHookTick = Environment.TickCount;

            StartKeyInjectThread();
            StartHookThread();
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            StartShowEventWatcher(showEventName);

            Log("启动成功 (" + AppVersion + ") · 自动粘贴延迟 " + _config.DelayMs + "ms · 截图保护=" +
                (_config.ProtectLocalScreenshot ? "开" : "关") + " · 中键映射=" +
                (_config.MiddleKeyEnabled ? FormatKeyName(_config.MiddleKeyTarget) : "关"));

            if (!startMinimized)
            {
                ShowMainWindow();
            }
            else
            {
                _trayIcon.ShowBalloonTip(2000, "UU远程语音助手已在后台运行", "单击右下角绿色 UU 图标可打开控制面板。", ToolTipIcon.Info);
            }
        }

        private void StartShowEventWatcher(string showEventName)
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName);
            _showWatcherThread = new Thread(() =>
            {
                while (!_exiting)
                {
                    if (_showEvent.WaitOne(500) && !_exiting)
                    {
                        try { _listenerForm.BeginInvoke(new Action(ShowMainWindow)); }
                        catch { }
                    }
                }
            })
            {
                IsBackground = true
            };
            _showWatcherThread.Start();
        }

        public void ShowMainWindow()
        {
            if (_mainForm == null || _mainForm.IsDisposed) return;
            _mainForm.SyncState();
            if (!_mainForm.Visible) _mainForm.Show();
            if (_mainForm.WindowState == FormWindowState.Minimized) _mainForm.WindowState = FormWindowState.Normal;
            _mainForm.BringToFront();
            _mainForm.Activate();
        }

        private void AddDelayOption(ToolStripMenuItem parent, int ms, string label)
        {
            var item = new ToolStripMenuItem(label, null, (s, e) => SetDelay(ms));
            item.Checked = (ms == _config.DelayMs);
            _delayItems[ms] = item;
            parent.DropDownItems.Add(item);
        }

        private void UpdateTrayAppearance()
        {
            bool anyActive = _pasteEnabled || _config.MiddleKeyEnabled || _config.ProtectLocalScreenshot;
            _trayIcon.Icon = anyActive ? _activeIcon : _pausedIcon;
            _trayIcon.Text = anyActive ? "UU远程语音助手：运行中（左键打开界面）" : "UU远程语音助手：已全部暂停（左键打开界面）";
        }

        public void SetPasteEnabled(bool enabled)
        {
            if (_pasteEnabled == enabled) return;
            _pasteEnabled = enabled;
            _togglePasteItem.Checked = enabled;
            UpdateTrayAppearance();
            Log(enabled ? "已开启 UU远程自动粘贴" : "已暂停 UU远程自动粘贴");
            _mainForm.SyncState();
        }

        public void SetDelay(int ms)
        {
            _config.DelayMs = ms;
            _config.Save();
            foreach (var kv in _delayItems) kv.Value.Checked = (kv.Key == ms);
            Log("剪贴板同步延迟已调整为 " + ms + "ms");
            _mainForm.SyncState();
        }

        public void SetStrictMode(bool strict)
        {
            _config.StrictImeOnly = strict;
            _config.Save();
            Log("严格过滤模式已" + (strict ? "开启" : "关闭"));
            _mainForm.SyncState();
        }

        public void SetProtectLocalScreenshot(bool protect)
        {
            if (_config.ProtectLocalScreenshot == protect) return;
            _config.ProtectLocalScreenshot = protect;
            _protectLocalScreenshot = protect;
            _config.Save();
            _toggleScreenshotProtectItem.Checked = protect;
            if (!protect) ClearCachedScreenshot();
            UpdateTrayAppearance();
            Log("本机截图防覆写保护已" + (protect ? "开启" : "关闭"));
            _mainForm.SyncState();
        }

        public void SetMiddleKeyEnabled(bool enabled)
        {
            if (_config.MiddleKeyEnabled == enabled) return;
            if (!enabled) ReleaseRemappedKeyIfDown();
            _config.MiddleKeyEnabled = enabled;
            _middleKeyEnabled = enabled;
            _config.Save();
            _toggleMiddleItem.Checked = enabled;
            UpdateTrayAppearance();
            Log(enabled ? "已开启鼠标中键映射 (" + FormatKeyName(_config.MiddleKeyTarget) + ")" : "已关闭鼠标中键映射");
            _mainForm.SyncState();
        }

        public void SetMiddleKeyTarget(MiddleKeyTarget target)
        {
            if (_config.MiddleKeyTarget == target) return;
            ReleaseRemappedKeyIfDown();
            _config.MiddleKeyTarget = target;
            _middleKeyTargetVal = (int)target;
            _config.Save();
            Log("鼠标中键映射目标已切换为 " + FormatKeyName(target));
            _mainForm.SyncState();
        }

        public void SetDisableInGame(bool disable)
        {
            if (_config.DisableInGame == disable) return;
            _config.DisableInGame = disable;
            _disableInGame = disable;
            _config.Save();
            Log("游戏前台自动避让已" + (disable ? "开启" : "关闭"));
            _mainForm.SyncState();
        }

        public void SetCustomGames(string raw)
        {
            _config.CustomGames = raw ?? "";
            _config.Save();
            _customGameSet = _config.GetCustomGameSet();
            _lastCheckedFgHwnd = IntPtr.Zero; // force recheck
            Log("已更新自定义游戏列表 (" + _customGameSet.Count + " 项)");
            _mainForm.SyncState();
        }

        public bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKeyPath, false))
                {
                    if (key == null) return false;
                    return !string.IsNullOrEmpty(key.GetValue(RunRegValueName) as string);
                }
            }
            catch { return false; }
        }

        public void SetAutoStart(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegKeyPath, true))
                {
                    if (key == null) return;
                    if (!enable)
                    {
                        key.DeleteValue(RunRegValueName, false);
                        _autoStartItem.Checked = false;
                        Log("已取消开机自启动");
                    }
                    else
                    {
                        key.SetValue(RunRegValueName, "\"" + Application.ExecutablePath + "\" --minimized");
                        _autoStartItem.Checked = true;
                        Log("已开启开机自启动（登录后自动收起至托盘）");
                    }
                }
            }
            catch (Exception ex)
            {
                Log("设置开机自启动失败: " + ex.Message);
            }
            _mainForm.SyncState();
        }

        public List<string> GetLogsSnapshot()
        {
            lock (_logLock) { return new List<string>(_logs); }
        }

        public void ClearLogs()
        {
            lock (_logLock) { _logs.Clear(); }
            _mainForm.ClearLogBox();
        }

        public void ExitApp()
        {
            _exiting = true;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            ReleaseRemappedKeyIfDown(true);
            ClearCachedScreenshot();
            try { if (_showEvent != null) _showEvent.Set(); } catch { }
            _pasteTimer.Stop();
            _pasteTimer.Dispose();
            if (_screenshotCaptureRetryTimer != null)
            {
                _screenshotCaptureRetryTimer.Stop();
                _screenshotCaptureRetryTimer.Dispose();
            }
            if (_rawMiddleUpGraceTimer != null)
            {
                _rawMiddleUpGraceTimer.Stop();
                _rawMiddleUpGraceTimer.Dispose();
            }
            _fgPollTimer.Stop();
            _fgPollTimer.Dispose();
            StopHookThread();
            StopKeyInjectThread();
            if (_hookThreadReady != null) _hookThreadReady.Dispose();
            if (_keyInjectSignal != null) _keyInjectSignal.Dispose();
            if (_mainForm != null && !_mainForm.IsDisposed)
            {
                _mainForm.AllowRealClose = true;
                _mainForm.Close();
                _mainForm.Dispose();
            }
            _listenerForm.Close();
            _listenerForm.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            if (_activeIcon != null) _activeIcon.Dispose();
            if (_pausedIcon != null) _pausedIcon.Dispose();
            if (_showEvent != null) _showEvent.Dispose();
            ExitThread();
        }

        // ---------- Foreground Game Polling & Hook Self-Healing Watchdog ----------

        private void OnForegroundPollTick(object sender, EventArgs e)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            bool justLeftGameViewer = false;

            if (fg != _lastCheckedFgHwnd)
            {
                _lastCheckedFgHwnd = fg;

                string proc;
                string reason;
                bool isGame = GameDetector.IsForegroundGame(fg, _customGameSet, out proc, out reason);

                bool wasGv = _foregroundIsGameViewer;
                bool isGv = string.Equals(proc, TargetProcessName, StringComparison.OrdinalIgnoreCase);
                _foregroundIsGameViewer = isGv;
                justLeftGameViewer = (wasGv && !isGv);

                if (isGv && fg != IntPtr.Zero)
                {
                    uint pid;
                    NativeMethods.GetWindowThreadProcessId(fg, out pid);
                    if (pid != 0) _gameViewerPid = pid;
                }

                bool changed = (isGame != _foregroundIsGame) || (isGame && proc != _foregroundGameProc);
                _foregroundIsGame = isGame;
                _foregroundGameProc = isGame ? proc : "";
                _foregroundGameReason = isGame ? reason : "";

                RefreshScreenshotRestoreFlag();

                if (changed && _config.MiddleKeyEnabled && _config.DisableInGame)
                {
                    if (isGame)
                    {
                        ReleaseRemappedKeyIfDown();
                        Log("[游戏避让] 切入游戏 (" + proc + " · " + reason + ")，鼠标中键映射已临时禁用");
                    }
                    else
                    {
                        Log("[游戏避让] 切回桌面/应用 (" + (string.IsNullOrEmpty(proc) ? "桌面" : proc) + ")，鼠标中键映射已恢复");
                    }
                    _mainForm.SyncState();
                }
            }

            CheckStuckRightModifiers(justLeftGameViewer);
            CheckHookWatchdog();
        }

        private void OnRawMiddleButtonUp()
        {
            // Raw Input (RIDEV_INPUTSINK) receives physical middle-button release even if WH_MOUSE_LL missed it
            // (e.g. due to GameViewer hook preemption, elevated window/UIPI, or transient hook timeout).
            if (Volatile.Read(ref _middleRemappedDown) != 1) return;

            _rawMiddleUpGen = Volatile.Read(ref _middlePressGeneration);
            _rawMiddleUpGraceTimer.Stop();
            _rawMiddleUpGraceTimer.Start();
        }

        private void OnRawMiddleUpGraceTick(object sender, EventArgs e)
        {
            _rawMiddleUpGraceTimer.Stop();
            if (Volatile.Read(ref _middleRemappedDown) != 1) return;
            if (Volatile.Read(ref _middlePressGeneration) != _rawMiddleUpGen) return;

            if (Interlocked.Exchange(ref _middleRemappedDown, 0) == 1)
            {
                var target = (MiddleKeyTarget)_activeRemappedKey;
                EnqueueMappedKey(target, true);
                Log("[防卡键] RawInput 捕获到中键松开（钩子漏报），已立即释放 " + FormatKeyName(target));
            }
        }

        private void CheckStuckRightModifiers(bool justLeftGameViewer)
        {
            int now = Environment.TickCount;

            // Safety timeout: if middle-button remap stays latched down > 65s (e.g. Bluetooth mouse dropped UP packet)
            if (Volatile.Read(ref _middleRemappedDown) == 1)
            {
                int downTick = _middleDownTick;
                if (downTick != 0 && unchecked((uint)(now - downTick)) > 65000)
                {
                    if (Interlocked.Exchange(ref _middleRemappedDown, 0) == 1)
                    {
                        var target = (MiddleKeyTarget)_activeRemappedKey;
                        EnqueueMappedKey(target, true);
                        Log("[防卡键] 中键按住状态超时 (65s)，已自动释放 " + FormatKeyName(target));
                    }
                }
                return;
            }

            CheckSingleStuckRightModifier(
                MiddleKeyTarget.RightAlt,
                NativeMethods.VK_RMENU,
                _lastPhysicalRAltDownTick,
                _physicalRAltReleasedTick,
                ref _lastAutoReleaseRAltTick,
                justLeftGameViewer,
                now);

            CheckSingleStuckRightModifier(
                MiddleKeyTarget.RightCtrl,
                NativeMethods.VK_RCONTROL,
                _lastPhysicalRCtrlDownTick,
                _physicalRCtrlReleasedTick,
                ref _lastAutoReleaseRCtrlTick,
                justLeftGameViewer,
                now);
        }

        private void CheckSingleStuckRightModifier(
            MiddleKeyTarget target,
            ushort vk,
            int lastPhysDownTick,
            int physReleasedTick,
            ref int lastAutoReleaseTick,
            bool justLeftGameViewer,
            int now)
        {
            bool isDown = (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
            if (!isDown) return;

            if (lastAutoReleaseTick != 0 && unchecked((uint)(now - lastAutoReleaseTick)) < 2000)
            {
                return;
            }

            bool physReleaseSwallowed = physReleasedTick != 0 &&
                                        unchecked((uint)(now - physReleasedTick)) >= 120 &&
                                        unchecked((uint)(now - physReleasedTick)) < 5000;

            uint sincePhysDown = lastPhysDownTick == 0 ? uint.MaxValue : unchecked((uint)(now - lastPhysDownTick));
            bool noRecentPhysRepeat = sincePhysDown >= 1500;
            bool stuckAfterLeavingGv = justLeftGameViewer && sincePhysDown >= 400;

            if (physReleaseSwallowed || noRecentPhysRepeat || stuckAfterLeavingGv)
            {
                lastAutoReleaseTick = now;
                if (target == MiddleKeyTarget.RightAlt) _physicalRAltReleasedTick = 0;
                else _physicalRCtrlReleasedTick = 0;

                EnqueueMappedKey(target, true);
                string cause = physReleaseSwallowed ? "抬起事件被吞"
                    : (stuckAfterLeavingGv ? "切出 UU远程后未释放" : "异常卡在按下状态");
                Log("[防卡键] 检测到 " + FormatKeyName(target) + " " + cause + "，已自动补发抬起");
            }
        }

        private void CheckHookWatchdog()
        {
            int now = Environment.TickCount;

            // Fast check (every 150ms tick): detect dead keyboard hook when physical modifier is held
            if (_middleRemappedDown == 0 && IsAnyModifierHeld())
            {
                uint sinceKbHook = unchecked((uint)(now - _lastKbHookTick));
                if (sinceKbHook > 2500)
                {
                    _missedKbHookChecks++;
                    uint sinceReinstall = unchecked((uint)(now - _lastHookReinstallTick));
                    if (_missedKbHookChecks >= 3 && (_lastHookReinstallTick == 0 || sinceReinstall > 8000))
                    {
                        _missedKbHookChecks = 0;
                        RequestHookReinstall("检测到键盘钩子无响应，自动重建恢复");
                        return;
                    }
                }
                else
                {
                    _missedKbHookChecks = 0;
                }
            }
            else
            {
                _missedKbHookChecks = 0;
            }

            if (unchecked((uint)(now - _lastWatchCheckTick)) < 2000) return;
            _lastWatchCheckTick = now;

            if (_hookThread == null || !_hookThread.IsAlive)
            {
                Log("[钩子守护] 钩子线程已退出，正在重新启动");
                StartHookThread();
                return;
            }

            if (_kbHookId == IntPtr.Zero || _mouseHookId == IntPtr.Zero)
            {
                uint sinceReinstall = unchecked((uint)(now - _lastHookReinstallTick));
                if (_lastHookReinstallTick == 0 || sinceReinstall > 8000)
                {
                    RequestHookReinstall("检测到钩子句柄失效，自动重建恢复");
                }
                return;
            }

            NativeMethods.POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return;

            bool cursorMoved = (pt.X != _lastWatchCursorPos.X || pt.Y != _lastWatchCursorPos.Y);
            _lastWatchCursorPos = pt;
            if (!cursorMoved) return;

            uint sinceMouseHook = unchecked((uint)(now - _lastMouseHookTick));
            if (sinceMouseHook > 2500)
            {
                _missedMouseMoveChecks++;
                uint sinceReinstall = unchecked((uint)(now - _lastHookReinstallTick));
                if (_missedMouseMoveChecks >= 2 && (_lastHookReinstallTick == 0 || sinceReinstall > 8000))
                {
                    _missedMouseMoveChecks = 0;
                    RequestHookReinstall("检测到鼠标钩子无响应，自动重建恢复");
                }
            }
            else
            {
                _missedMouseMoveChecks = 0;
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock ||
                e.Reason == SessionSwitchReason.RemoteConnect ||
                e.Reason == SessionSwitchReason.ConsoleConnect)
            {
                try
                {
                    _listenerForm.BeginInvoke(new Action(() => RequestHookReinstall("系统解锁/会话恢复")));
                }
                catch { }
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                try
                {
                    _listenerForm.BeginInvoke(new Action(() => RequestHookReinstall("系统休眠唤醒")));
                }
                catch { }
            }
        }

        // ---------- Async Ordered Key-Injection Worker ----------

        private void StartKeyInjectThread()
        {
            _keyInjectThread = new Thread(KeyInjectThreadMain)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "UUAutoPaste.KeyInjectThread"
            };
            _keyInjectThread.Start();
        }

        private void StopKeyInjectThread()
        {
            try { _keyInjectSignal.Set(); } catch { }
            if (_keyInjectThread != null && _keyInjectThread.IsAlive)
            {
                _keyInjectThread.Join(1000);
            }
            _keyInjectThread = null;
        }

        private void EnqueueMappedKey(MiddleKeyTarget target, bool keyUp)
        {
            lock (_keyInjectLock)
            {
                _keyInjectQueue.Enqueue(new KeyInjectItem { Target = target, KeyUp = keyUp });
            }
            try { _keyInjectSignal.Set(); } catch { }
        }

        private void KeyInjectThreadMain()
        {
            while (!_exiting)
            {
                _keyInjectSignal.WaitOne(500);
                while (!_exiting)
                {
                    KeyInjectItem item;
                    lock (_keyInjectLock)
                    {
                        if (_keyInjectQueue.Count == 0) break;
                        item = _keyInjectQueue.Dequeue();
                    }
                    SendMappedKey(item.Target, item.KeyUp);

                    if (item.KeyUp && !_exiting)
                    {
                        Thread.Sleep(45);
                        bool queueEmpty;
                        lock (_keyInjectLock) { queueEmpty = (_keyInjectQueue.Count == 0); }

                        if (queueEmpty && _middleRemappedDown == 0 && !_exiting)
                        {
                            ushort vk = (item.Target == MiddleKeyTarget.RightCtrl)
                                ? NativeMethods.VK_RCONTROL
                                : NativeMethods.VK_RMENU;
                            int now = Environment.TickCount;
                            int lastPhysDown = (item.Target == MiddleKeyTarget.RightCtrl)
                                ? _lastPhysicalRCtrlDownTick
                                : _lastPhysicalRAltDownTick;
                            bool physHeldRecently = lastPhysDown != 0 && unchecked((uint)(now - lastPhysDown)) < 1500;

                            if (!physHeldRecently && (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0)
                            {
                                SendMappedKey(item.Target, true);
                                try
                                {
                                    var t = item.Target;
                                    _listenerForm.BeginInvoke(new Action(() =>
                                        Log("[防卡键] 松开中键后检测到 " + FormatKeyName(t) + " 仍卡住，已自动补发抬起")));
                                }
                                catch { }
                            }
                        }
                    }
                }
            }
        }

        // ---------- Dedicated High-Priority Hook Thread ----------

        private void StartHookThread()
        {
            _hookThreadReady.Reset();
            _hookThread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Priority = ThreadPriority.Highest,
                Name = "UUAutoPaste.HookThread"
            };
            _hookThread.Start();
            _hookThreadReady.Wait(3000);
        }

        private void StopHookThread()
        {
            if (_hookThreadId != 0)
            {
                NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            if (_hookThread != null && _hookThread.IsAlive)
            {
                _hookThread.Join(1500);
            }
            _hookThread = null;
            _hookThreadId = 0;
        }

        private void RequestHookReinstall(string reason)
        {
            _lastHookReinstallTick = Environment.TickCount;
            _lastMouseHookTick = Environment.TickCount;
            _lastKbHookTick = Environment.TickCount;
            if (_hookThreadId != 0)
            {
                NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WM_APP_REINSTALL_HOOKS, IntPtr.Zero, IntPtr.Zero);
                Log("[钩子守护] " + reason);
            }
        }

        private void HookThreadMain()
        {
            _hookThreadId = NativeMethods.GetCurrentThreadId();
            // Ensure this thread has a Win32 message queue before signaling ready
            NativeMethods.MSG peekMsg;
            NativeMethods.PeekMessage(out peekMsg, IntPtr.Zero, 0, 0, 0);

            _kbProc = KeyboardHookCallback;
            _mouseProc = MouseHookCallback;
            InstallHooksOnCurrentThread();
            _hookThreadReady.Set();

            NativeMethods.MSG msg;
            int ret;
            while ((ret = NativeMethods.GetMessage(out msg, IntPtr.Zero, 0, 0)) > 0)
            {
                if (msg.message == NativeMethods.WM_APP_REINSTALL_HOOKS)
                {
                    ReleaseRemappedKeyIfDown();
                    UninstallHooksOnCurrentThread();
                    InstallHooksOnCurrentThread();
                    continue;
                }
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessage(ref msg);
            }

            ReleaseRemappedKeyIfDown();
            UninstallHooksOnCurrentThread();
        }

        private void InstallHooksOnCurrentThread()
        {
            using (var curProcess = Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                IntPtr hMod = NativeMethods.GetModuleHandle(curModule.ModuleName);
                _kbHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _kbProc, hMod, 0);
                _mouseHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
            }
            _lastMouseHookTick = Environment.TickCount;
            _lastKbHookTick = Environment.TickCount;
        }

        private void UninstallHooksOnCurrentThread()
        {
            if (_kbHookId != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_kbHookId);
                _kbHookId = IntPtr.Zero;
            }
            if (_mouseHookId != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHookId);
                _mouseHookId = IntPtr.Zero;
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            _lastKbHookTick = Environment.TickCount;
            if (nCode >= 0)
            {
                bool isKeyDown = (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN);
                bool isKeyUp = (wParam == (IntPtr)NativeMethods.WM_KEYUP || wParam == (IntPtr)NativeMethods.WM_SYSKEYUP);
                if (isKeyDown || isKeyUp)
                {
                    var kb = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                    if (kb.dwExtraInfo == SelfInjectedExtraInfo || (kb.flags & NativeMethods.LLKHF_INJECTED) != 0)
                    {
                        return NativeMethods.CallNextHookEx(_kbHookId, nCode, wParam, lParam);
                    }

                    uint vkCode = kb.vkCode;
                    if (vkCode == NativeMethods.VK_RMENU)
                    {
                        int now = Environment.TickCount;
                        if (isKeyDown)
                        {
                            _lastPhysicalRAltDownTick = now;
                            _physicalRAltReleasedTick = 0;
                        }
                        else
                        {
                            _physicalRAltReleasedTick = now == 0 ? 1 : now;
                        }
                    }
                    else if (vkCode == NativeMethods.VK_RCONTROL)
                    {
                        int now = Environment.TickCount;
                        if (isKeyDown)
                        {
                            _lastPhysicalRCtrlDownTick = now;
                            _physicalRCtrlReleasedTick = 0;
                        }
                        else
                        {
                            _physicalRCtrlReleasedTick = now == 0 ? 1 : now;
                        }
                    }
                    else if (vkCode == NativeMethods.VK_LCONTROL && isKeyDown)
                    {
                        _lastPhysicalLCtrlDownTick = Environment.TickCount;
                    }

                    if (!isKeyDown)
                    {
                        return NativeMethods.CallNextHookEx(_kbHookId, nCode, wParam, lParam);
                    }

                    if (vkCode == 0x43 || vkCode == 0x58)
                    {
                        bool ctrlDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
                        bool winDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                                       (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
                        if (ctrlDown || winDown)
                        {
                            int now = Environment.TickCount;
                            _lastCopyCutTick = now;
                            if (_foregroundIsGameViewer)
                            {
                                _lastCopyInGameViewerTick = now;
                            }
                        }
                    }
                    else if (vkCode == NativeMethods.VK_V && _protectLocalScreenshot && _hasCachedImage && !_restoringPaste)
                    {
                        bool ctrlDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
                        bool winDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                                       (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
                        bool altDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
                        bool shiftDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
                        if (ctrlDown && !winDown && !altDown && !shiftDown && ShouldInterceptLocalPasteFromHook())
                        {
                            _restoringPaste = true;
                            try
                            {
                                _listenerForm.BeginInvoke(new Action(RestoreScreenshotAndPaste));
                                return (IntPtr)1; // swallow this V keydown until image is restored
                            }
                            catch
                            {
                                _restoringPaste = false;
                            }
                        }
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_kbHookId, nCode, wParam, lParam);
        }

        private bool ShouldInterceptLocalPasteFromHook()
        {
            // Fast live check: if clipboard already has a valid standard image, text, or file drop, never intercept
            if (HasAnyStandardImageFormat() ||
                NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT) ||
                NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP))
            {
                return false;
            }

            // Must look like GameViewer corruption (or empty/virtual-file overwrite)
            bool looksCorrupted = _corruptedByGameViewer ||
                                  _screenshotNeedsRestoreOnLocalPaste ||
                                  HasGameViewerVirtualFileFormat() ||
                                  NativeMethods.CountClipboardFormats() == 0;
            if (!looksCorrupted) return false;

            // Zero-latency foreground check (avoid 150ms polling lag right after switching out of UU Remote)
            IntPtr fg = NativeMethods.GetForegroundWindow();
            bool isFgGv;
            if (fg == _lastCheckedFgHwnd)
            {
                isFgGv = _foregroundIsGameViewer;
            }
            else
            {
                uint fgPid = 0;
                if (fg != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                if (fgPid != 0 && _gameViewerPid != 0 && fgPid == _gameViewerPid)
                {
                    isFgGv = true;
                }
                else
                {
                    string pName = GetProcessNameFromHwnd(fg);
                    isFgGv = string.Equals(pName, TargetProcessName, StringComparison.OrdinalIgnoreCase);
                    if (isFgGv && fgPid != 0) _gameViewerPid = fgPid;
                }
            }

            return !isFgGv;
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            _lastMouseHookTick = Environment.TickCount;
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg != NativeMethods.WM_MBUTTONDOWN && msg != NativeMethods.WM_MBUTTONUP)
                {
                    return NativeMethods.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
                }

                if (msg == NativeMethods.WM_MBUTTONDOWN)
                {
                    if (_middleKeyEnabled && !(_disableInGame && _foregroundIsGame))
                    {
                        int target = _middleKeyTargetVal;
                        _activeRemappedKey = target;
                        _middleDownTick = Environment.TickCount;
                        Interlocked.Increment(ref _middlePressGeneration);
                        Interlocked.Exchange(ref _middleRemappedDown, 1);
                        EnqueueMappedKey((MiddleKeyTarget)target, false);
                        return (IntPtr)1; // swallow middle mouse down
                    }
                }
                else if (msg == NativeMethods.WM_MBUTTONUP)
                {
                    if (Interlocked.Exchange(ref _middleRemappedDown, 0) == 1)
                    {
                        EnqueueMappedKey((MiddleKeyTarget)_activeRemappedKey, true);
                        return (IntPtr)1; // swallow middle mouse up
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }

        private void ReleaseRemappedKeyIfDown(bool synchronous = false)
        {
            if (Interlocked.Exchange(ref _middleRemappedDown, 0) == 1)
            {
                var target = (MiddleKeyTarget)_activeRemappedKey;
                if (synchronous || _exiting)
                    SendMappedKey(target, true);
                else
                    EnqueueMappedKey(target, true);
            }
        }

        private static void SendMappedKey(MiddleKeyTarget target, bool keyUp)
        {
            ushort vk = (target == MiddleKeyTarget.RightCtrl) ? NativeMethods.VK_RCONTROL : NativeMethods.VK_RMENU;
            ushort scan = (target == MiddleKeyTarget.RightCtrl) ? (ushort)0x1D : (ushort)0x38;
            uint flags = NativeMethods.KEYEVENTF_EXTENDEDKEY | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0);

            var input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = scan;
            input.u.ki.dwFlags = flags;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;

            NativeMethods.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        private static string FormatKeyName(MiddleKeyTarget target)
        {
            return target == MiddleKeyTarget.RightCtrl ? "右 Ctrl" : "右 Alt";
        }

        // ---------- Clipboard Auto-Paste & Local Screenshot Protection ----------

        private void OnClipboardUpdate()
        {
            uint seq = NativeMethods.GetClipboardSequenceNumber();
            if (seq == _lastSeqNum) return;
            _lastSeqNum = seq;

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            string fgProc = GetProcessNameFromHwnd(fgHwnd);
            IntPtr ownerHwnd = NativeMethods.GetClipboardOwner();
            string ownerProc = GetProcessNameFromHwnd(ownerHwnd);

            if (_config.ProtectLocalScreenshot && !_selfWritingClipboard)
            {
                HandleScreenshotProtectionOnClipboardUpdate(ownerProc, fgProc);
            }

            if (!_pasteEnabled) return;

            bool isTargetFg = string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase);
            bool isImeFg = IsKnownImeProcess(fgProc);
            if (!isTargetFg && !isImeFg) return;

            if (string.Equals(ownerProc, TargetProcessName, StringComparison.OrdinalIgnoreCase))
            {
                Log("[跳过] 来源为 GameViewer（Mac 远端复制同步）");
                return;
            }

            long elapsedSinceCopy = unchecked((uint)(Environment.TickCount - _lastCopyCutTick));
            if (_lastCopyCutTick != 0 && elapsedSinceCopy < 1500)
            {
                Log("[跳过] 刚按下复制/剪切键 (" + elapsedSinceCopy + "ms 前)");
                return;
            }

            if (_config.StrictImeOnly && !IsKnownImeProcess(ownerProc))
            {
                Log("[跳过-严格模式] 来源非输入法进程: " + (ownerProc ?? "null"));
                return;
            }

            string text = TryGetClipboardText();
            if (string.IsNullOrEmpty(text)) return;

            long elapsedSincePaste = unchecked((uint)(Environment.TickCount - _lastPastedTick));
            if (_lastPastedText == text && _lastPastedTick != 0 && elapsedSincePaste < 1500)
            {
                Log("[跳过] 1.5 秒内重复内容");
                return;
            }

            _pendingText = text;
            _pendingOwner = ownerProc ?? "unknown";
            _pasteTimer.Stop();
            _pasteTimer.Interval = _config.DelayMs;
            _pasteTimer.Start();
            Log("[检测到文本] " + _config.DelayMs + "ms 后粘贴 · 来源=" + _pendingOwner + " · \"" + Truncate(text, 20) + "\"");
        }

        private void OnPasteTimerTick(object sender, EventArgs e)
        {
            _pasteTimer.Stop();
            if (!_pasteEnabled) return;

            IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
            string fgProc = GetProcessNameFromHwnd(fgHwnd);
            if (!string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase))
            {
                Log("[取消粘贴] 当前前台窗口已切至 " + (fgProc ?? "unknown"));
                return;
            }

            string textToPaste = _pendingText;
            string ownerToLog = _pendingOwner;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                int waited = 0;
                while (waited < 400 && IsAnyModifierHeld())
                {
                    Thread.Sleep(25);
                    waited += 25;
                }

                bool ok = SendCtrlV();
                EnsureLeftCtrlReleasedAfterSendCtrlV();
                int err = ok ? 0 : Marshal.GetLastWin32Error();
                try
                {
                    _listenerForm.BeginInvoke(new Action(() =>
                    {
                        if (ok)
                        {
                            _lastPastedText = textToPaste;
                            _lastPastedTick = Environment.TickCount;
                            _pasteCount++;
                            Log("[已自动粘贴] Ctrl+V 成功 · 长度=" + (textToPaste != null ? textToPaste.Length : 0) + " · 来源=" + ownerToLog);
                            _mainForm.SyncState();
                        }
                        else
                        {
                            Log("[粘贴失败] SendInput 返回 0，Win32Error=" + err);
                        }
                    }));
                }
                catch { }
            });
        }

        private static bool IsAnyModifierHeld()
        {
            return (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;
        }

        private void EnsureLeftCtrlReleasedAfterSendCtrlV()
        {
            Thread.Sleep(45);
            int now = Environment.TickCount;
            int lastPhysLCtrl = _lastPhysicalLCtrlDownTick;
            bool physHeldRecently = lastPhysLCtrl != 0 && unchecked((uint)(now - lastPhysLCtrl)) < 1500;
            if (!physHeldRecently && (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LCONTROL) & 0x8000) != 0)
            {
                var ctrlUp = CreateKeyInput(NativeMethods.VK_LCONTROL, 0x1D, true);
                NativeMethods.SendInput(1, new[] { ctrlUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                try
                {
                    _listenerForm.BeginInvoke(new Action(() =>
                        Log("[防卡键] 自动粘贴后检测到 左 Ctrl 未释放，已自动补发抬起")));
                }
                catch { }
            }
        }

        private static bool SendCtrlV()
        {
            var ctrlDown = CreateKeyInput(NativeMethods.VK_LCONTROL, 0x1D, false);
            var vDown = CreateKeyInput(NativeMethods.VK_V, 0x2F, false);
            var vUp = CreateKeyInput(NativeMethods.VK_V, 0x2F, true);
            var ctrlUp = CreateKeyInput(NativeMethods.VK_LCONTROL, 0x1D, true);

            uint r1 = NativeMethods.SendInput(1, new[] { ctrlDown }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(20);
            uint r2 = NativeMethods.SendInput(1, new[] { vDown }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(20);
            uint r3 = NativeMethods.SendInput(1, new[] { vUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(20);
            uint r4 = NativeMethods.SendInput(1, new[] { ctrlUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));

            return r1 > 0 && r2 > 0 && r3 > 0 && r4 > 0;
        }

        private static bool SendVKeyOnly()
        {
            var vDown = CreateKeyInput(NativeMethods.VK_V, 0x2F, false);
            var vUp = CreateKeyInput(NativeMethods.VK_V, 0x2F, true);
            uint r1 = NativeMethods.SendInput(1, new[] { vDown }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(15);
            uint r2 = NativeMethods.SendInput(1, new[] { vUp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            return r1 > 0 && r2 > 0;
        }

        private static NativeMethods.INPUT CreateKeyInput(ushort vk, ushort scan, bool keyUp)
        {
            var input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = scan;
            input.u.ki.dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = SelfInjectedExtraInfo;
            return input;
        }

        private void HandleScreenshotProtectionOnClipboardUpdate(string ownerProc, string fgProc)
        {
            bool isGameViewerOwner = string.Equals(ownerProc, TargetProcessName, StringComparison.OrdinalIgnoreCase);
            bool isSelfOwner = string.Equals(ownerProc, "UUAutoPaste", StringComparison.OrdinalIgnoreCase);
            if (isSelfOwner) return;

            bool hasText = NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT);
            bool hasFileDrop = NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP);
            bool hasImage = HasAnyStandardImageFormat();
            bool hasGvVirtualFile = HasGameViewerVirtualFileFormat();
            bool isEmpty = NativeMethods.CountClipboardFormats() == 0;

            if (hasText || hasFileDrop)
            {
                _screenshotCaptureRetryTimer.Stop();
                _screenshotCaptureRetriesLeft = 0;
                if (_cachedImage != null) ClearCachedScreenshot();
                return;
            }

            if (hasImage)
            {
                if (!isGameViewerOwner)
                {
                    string src = !string.IsNullOrEmpty(ownerProc) ? ownerProc : (fgProc ?? "本机");
                    if (!TryCacheCurrentClipboardImage(src, 3))
                    {
                        // GameViewer may be briefly locking the clipboard while reading the screenshot; retry asynchronously
                        _screenshotRetrySource = src;
                        _screenshotCaptureRetriesLeft = 5;
                        _screenshotCaptureRetryTimer.Stop();
                        _screenshotCaptureRetryTimer.Start();
                    }
                }
                else
                {
                    _corruptedByGameViewer = false;
                    RefreshScreenshotRestoreFlag();
                }
                return;
            }

            // Clipboard has neither standard image nor text nor file drop.
            // Handle both explicit GameViewer owner AND null/unknown owner (e.g. after OleFlushClipboard or EmptyClipboard).
            bool likelyGameViewerOverwrite = isGameViewerOwner || hasGvVirtualFile || (string.IsNullOrEmpty(ownerProc) && isEmpty);
            if (_cachedImage != null && likelyGameViewerOverwrite && (hasGvVirtualFile || isEmpty || isGameViewerOwner))
            {
                long elapsedCache = unchecked((uint)(Environment.TickCount - _cachedImageTick));
                bool copiedInGameViewerRecently = _lastCopyInGameViewerTick != 0 &&
                    unchecked((uint)(Environment.TickCount - _lastCopyInGameViewerTick)) < 4000;
                bool isGameViewerFg = string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase);

                if (copiedInGameViewerRecently && isGameViewerFg)
                {
                    ClearCachedScreenshot();
                    Log("[截图保护] 检测到你在 UU远程内复制了远端文件，已释放旧截图缓存");
                    return;
                }

                if (elapsedCache <= ScreenshotCacheTtlMs)
                {
                    if (!_corruptedByGameViewer)
                    {
                        _corruptedByGameViewer = true;
                        Log("[截图保护] 检测到 UU远程覆写了本机截图剪贴板 (owner=" + (ownerProc ?? "null") + ")，本机按 Ctrl+V 将自动恢复");
                    }
                }
                else
                {
                    ClearCachedScreenshot();
                }
            }
            RefreshScreenshotRestoreFlag();
        }

        private bool TryCacheCurrentClipboardImage(string source, int maxAttempts)
        {
            Bitmap bmp;
            byte[] pngBytes;
            if (TryCaptureClipboardImage(out bmp, out pngBytes, maxAttempts))
            {
                _screenshotCaptureRetryTimer.Stop();
                _screenshotCaptureRetriesLeft = 0;
                ClearCachedScreenshot();
                _cachedImage = bmp;
                _cachedPngBytes = pngBytes;
                _cachedImageTick = Environment.TickCount;
                _cachedImageSource = source;
                _hasCachedImage = true;
                _corruptedByGameViewer = false;
                RefreshScreenshotRestoreFlag();
                Log("[截图保护] 已缓存本机截图 (" + bmp.Width + "x" + bmp.Height + " · 来源=" + _cachedImageSource + ")");
                return true;
            }
            return false;
        }

        private void OnScreenshotCaptureRetryTick(object sender, EventArgs e)
        {
            if (!_config.ProtectLocalScreenshot || _screenshotCaptureRetriesLeft <= 0)
            {
                _screenshotCaptureRetryTimer.Stop();
                return;
            }

            if (NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT) ||
                NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP) ||
                !HasAnyStandardImageFormat())
            {
                _screenshotCaptureRetryTimer.Stop();
                _screenshotCaptureRetriesLeft = 0;
                return;
            }

            _screenshotCaptureRetriesLeft--;
            if (TryCacheCurrentClipboardImage(_screenshotRetrySource, 2))
            {
                return;
            }

            if (_screenshotCaptureRetriesLeft <= 0)
            {
                _screenshotCaptureRetryTimer.Stop();
                Log("[截图保护] 缓存本机截图重试失败（剪贴板持续被占用）");
            }
        }

        private void RefreshScreenshotRestoreFlag()
        {
            if (!_config.ProtectLocalScreenshot || _cachedImage == null || !_corruptedByGameViewer || _foregroundIsGameViewer)
            {
                _screenshotNeedsRestoreOnLocalPaste = false;
                return;
            }
            long elapsedCache = unchecked((uint)(Environment.TickCount - _cachedImageTick));
            _screenshotNeedsRestoreOnLocalPaste = (elapsedCache <= ScreenshotCacheTtlMs);
        }

        private bool ShouldRestoreScreenshotForPaste(bool checkRestoringGuard)
        {
            if (!_config.ProtectLocalScreenshot || (checkRestoringGuard && _restoringPaste) || _cachedImage == null) return false;

            long elapsedCache = unchecked((uint)(Environment.TickCount - _cachedImageTick));
            if (elapsedCache > ScreenshotCacheTtlMs)
            {
                ClearCachedScreenshot();
                return false;
            }

            string fgProc = GetProcessNameFromHwnd(NativeMethods.GetForegroundWindow());
            if (string.Equals(fgProc, TargetProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return false; // inside UU Remote, let GameViewer handle paste directly
            }

            if (HasAnyStandardImageFormat() || NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT) ||
                NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_HDROP))
            {
                return false; // clipboard already has valid image/text/file
            }

            if (_corruptedByGameViewer) return true;

            string ownerProc = GetProcessNameFromHwnd(NativeMethods.GetClipboardOwner());
            bool isGameViewerOwner = string.Equals(ownerProc, TargetProcessName, StringComparison.OrdinalIgnoreCase);
            bool looksOverwritten = HasGameViewerVirtualFileFormat() || NativeMethods.CountClipboardFormats() == 0;
            if ((isGameViewerOwner || string.IsNullOrEmpty(ownerProc) || HasGameViewerVirtualFileFormat()) && looksOverwritten)
            {
                bool copiedInGameViewerRecently = _lastCopyInGameViewerTick != 0 &&
                    unchecked((uint)(Environment.TickCount - _lastCopyInGameViewerTick)) < 4000;
                if (!copiedInGameViewerRecently) return true;
            }

            return false;
        }

        private void RestoreScreenshotAndPaste()
        {
            try
            {
                if (ShouldRestoreScreenshotForPaste(false) && _cachedImage != null)
                {
                    bool restored = TryWriteCachedScreenshotToClipboard();
                    if (restored)
                    {
                        _corruptedByGameViewer = false;
                        RefreshScreenshotRestoreFlag();
                        Log("[截图保护] 已恢复本机截图 (" + _cachedImage.Width + "x" + _cachedImage.Height + ") 并执行粘贴");
                    }
                    else
                    {
                        Log("[截图保护] 恢复剪贴板失败，回退直接发送粘贴");
                    }
                }
                else
                {
                    RefreshScreenshotRestoreFlag();
                }

                // Dispatch key paste asynchronously after waiting briefly for Ctrl release (avoids race where user releases Ctrl mid-paste)
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        SendPasteAfterRestore();
                    }
                    finally
                    {
                        _restoringPaste = false;
                    }
                });
            }
            catch
            {
                _restoringPaste = false;
            }
        }

        private void SendPasteAfterRestore()
        {
            // Wait up to 120ms for a normal fast Ctrl+V release; if user released Ctrl, send an atomic Ctrl+V.
            // If user deliberately keeps holding Ctrl beyond 120ms, Ctrl is firmly held so send V only.
            int waited = 0;
            while (waited < 120 && (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0)
            {
                Thread.Sleep(15);
                waited += 15;
            }

            bool ctrlStillDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
            if (ctrlStillDown)
            {
                SendVKeyOnly();
            }
            else
            {
                SendCtrlV();
                EnsureLeftCtrlReleasedAfterSendCtrlV();
            }
        }

        private bool HasAnyStandardImageFormat()
        {
            return NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIB) ||
                   NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_BITMAP) ||
                   NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_DIBV5) ||
                   (_cfPng != 0 && NativeMethods.IsClipboardFormatAvailable(_cfPng)) ||
                   (_cfImagePng != 0 && NativeMethods.IsClipboardFormatAvailable(_cfImagePng));
        }

        private bool HasGameViewerVirtualFileFormat()
        {
            return (_cfFileGroupDescriptorW != 0 && NativeMethods.IsClipboardFormatAvailable(_cfFileGroupDescriptorW)) ||
                   (_cfFileContents != 0 && NativeMethods.IsClipboardFormatAvailable(_cfFileContents));
        }

        private static bool TryCaptureClipboardImage(out Bitmap bmp, out byte[] pngBytes, int maxAttempts)
        {
            bmp = null;
            pngBytes = null;
            for (int i = 0; i < maxAttempts; i++)
            {
                try
                {
                    using (Image img = Clipboard.GetImage())
                    {
                        if (img != null)
                        {
                            bmp = new Bitmap(img);
                            using (var ms = new MemoryStream())
                            {
                                bmp.Save(ms, ImageFormat.Png);
                                pngBytes = ms.ToArray();
                            }
                            return true;
                        }
                    }

                    // Fallback: read raw PNG / image/png stream directly from IDataObject
                    IDataObject dataObj = Clipboard.GetDataObject();
                    if (dataObj != null)
                    {
                        Stream pngStream = (dataObj.GetData("PNG") as Stream) ?? (dataObj.GetData("image/png") as Stream);
                        if (pngStream != null)
                        {
                            using (pngStream)
                            using (var mem = new MemoryStream())
                            {
                                pngStream.CopyTo(mem);
                                byte[] bytes = mem.ToArray();
                                if (bytes.Length > 0)
                                {
                                    using (var imgMs = new MemoryStream(bytes))
                                    using (Image decoded = Image.FromStream(imgMs))
                                    {
                                        bmp = new Bitmap(decoded);
                                        pngBytes = bytes;
                                        return true;
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    if (bmp != null) { bmp.Dispose(); bmp = null; }
                    pngBytes = null;
                }

                if (i + 1 < maxAttempts) Thread.Sleep(25);
            }
            return false;
        }

        private bool TryWriteCachedScreenshotToClipboard()
        {
            if (_cachedImage == null) return false;
            _selfWritingClipboard = true;
            try
            {
                for (int i = 0; i < 6; i++)
                {
                    try
                    {
                        var dataObj = new DataObject();
                        dataObj.SetData(DataFormats.Bitmap, true, new Bitmap(_cachedImage));
                        if (_cachedPngBytes != null && _cachedPngBytes.Length > 0)
                        {
                            dataObj.SetData("PNG", false, new MemoryStream(_cachedPngBytes));
                            dataObj.SetData("image/png", false, new MemoryStream(_cachedPngBytes));
                        }
                        Clipboard.SetDataObject(dataObj, true, 5, 15);
                        _lastSeqNum = NativeMethods.GetClipboardSequenceNumber();
                        return true;
                    }
                    catch
                    {
                        Thread.Sleep(20);
                    }
                }
                return false;
            }
            finally
            {
                _selfWritingClipboard = false;
            }
        }

        private void ClearCachedScreenshot()
        {
            if (_cachedImage != null)
            {
                try { _cachedImage.Dispose(); } catch { }
                _cachedImage = null;
            }
            _cachedPngBytes = null;
            _cachedImageTick = 0;
            _cachedImageSource = "";
            _hasCachedImage = false;
            _corruptedByGameViewer = false;
            _screenshotNeedsRestoreOnLocalPaste = false;
        }

        private static string TryGetClipboardText()
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (Clipboard.ContainsText()) return Clipboard.GetText();
                    return null;
                }
                catch { Thread.Sleep(15); }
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
            catch { return null; }
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= maxLen ? s : s.Substring(0, maxLen) + "...";
        }

        private void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;
            lock (_logLock)
            {
                _logs.Add(line);
                if (_logs.Count > 200) _logs.RemoveAt(0);
            }
            if (_mainForm != null && !_mainForm.IsDisposed)
            {
                _mainForm.AppendLogLine(line);
            }
        }

        public static Icon CreateTrayIcon(bool active)
        {
            int size = Math.Max(48, SystemInformation.SmallIconSize.Width * 2);
            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                int pad = Math.Max(2, size / 16);
                using (var bg = new LinearGradientBrush(
                    new Rectangle(0, 0, size, size),
                    active ? Color.FromArgb(20, 184, 144) : Color.FromArgb(148, 163, 184),
                    active ? Color.FromArgb(13, 148, 115) : Color.FromArgb(100, 116, 139),
                    45f))
                {
                    g.FillEllipse(bg, pad, pad, size - pad * 2, size - pad * 2);
                }
                using (var font = new Font("Segoe UI", size * 0.37f, FontStyle.Bold, GraphicsUnit.Pixel))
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

    // ==================== Modern Fluent Main Window ====================

    public class MainForm : Form
    {
        private readonly TrayAppContext _app;
        private readonly float _scale;

        private readonly StatusHeroPanel _heroBadge;
        private readonly Label _heroStatusLabel;

        // Card 1: Auto-Paste
        private readonly PillToggle _pasteToggle;
        private readonly SegmentedControl _delayControl;
        private readonly Label _delayHint;
        private readonly PillToggle _strictToggle;
        private readonly PillToggle _screenshotProtectToggle;

        // Card 2: Middle-Click Key Remap
        private readonly PillToggle _middleToggle;
        private readonly SegmentedControl _keyTargetControl;
        private readonly PillToggle _gameAvoidToggle;
        private readonly Label _gameStatusLabel;

        // Card 3: Log & Footer
        private readonly RichTextBox _logBox;
        private readonly PillToggle _autoStartToggle;

        public bool AllowRealClose = false;

        private static readonly Color BgCanvas = Color.FromArgb(244, 246, 250);
        private static readonly Color CardBg = Color.White;
        private static readonly Color CardBorder = Color.FromArgb(228, 233, 242);
        private static readonly Color TextPrimary = Color.FromArgb(24, 32, 48);
        private static readonly Color TextSecondary = Color.FromArgb(104, 116, 138);
        private static readonly Color AccentGreen = Color.FromArgb(16, 163, 127);
        private static readonly Color AccentAmber = Color.FromArgb(217, 119, 6);

        public MainForm(TrayAppContext app, Icon appIcon)
        {
            _app = app;

            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Text = "UU远程语音助手";
            Icon = appIcon;
            BackColor = BgCanvas;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            CreateHandle();
            ApplyModernWindowChrome();

            using (var g = CreateGraphics())
            {
                _scale = g.DpiX / 96f;
            }

            int formW = S(556);
            int formH = S(698);
            ClientSize = new Size(formW, formH);

            int pad = S(16);
            int cardW = formW - pad * 2;
            int y = S(12);

            // --- Header Banner ---
            _heroBadge = new StatusHeroPanel(_scale)
            {
                Bounds = new Rectangle(pad + S(2), y + S(2), S(42), S(42))
            };
            Controls.Add(_heroBadge);

            var titleLabel = new Label
            {
                Text = "UU远程语音助手",
                Font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(pad + S(54), y),
                BackColor = Color.Transparent
            };
            Controls.Add(titleLabel);

            var verPill = new RoundedPillLabel(TrayAppContext.AppVersion, Color.FromArgb(234, 246, 242), AccentGreen, _scale)
            {
                Location = new Point(titleLabel.Left + titleLabel.PreferredWidth + S(8), y + S(3)),
                Size = new Size(S(52), S(20))
            };
            Controls.Add(verPill);

            _heroStatusLabel = new Label
            {
                Text = "运行中 · 本次会话已自动粘贴 0 次",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = AccentGreen,
                AutoSize = true,
                Location = new Point(pad + S(54), y + S(26)),
                BackColor = Color.Transparent
            };
            Controls.Add(_heroStatusLabel);

            y += S(54);

            // --- Card 1: UU远程自动粘贴 ---
            int c1H = S(190);
            var pasteCard = new RoundedCard(S(14), CardBg, CardBorder)
            {
                Bounds = new Rectangle(pad, y, cardW, c1H)
            };

            var c1Title = new Label
            {
                Text = "UU远程自动粘贴",
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(14)),
                BackColor = Color.Transparent
            };
            var c1Sub = new Label
            {
                Text = "在 UU远程窗口内语音输入后，延迟同步并自动发送 Ctrl + V",
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(16), S(35)),
                BackColor = Color.Transparent
            };
            _pasteToggle = new PillToggle(_scale)
            {
                Size = new Size(S(46), S(24)),
                Location = new Point(cardW - S(62), S(16)),
                Checked = _app.IsPasteEnabled
            };
            _pasteToggle.CheckedChanged += (s, e) => _app.SetPasteEnabled(_pasteToggle.Checked);
            pasteCard.Controls.Add(c1Title);
            pasteCard.Controls.Add(c1Sub);
            pasteCard.Controls.Add(_pasteToggle);

            int[] delayValues = new[] { 150, 250, 400, 600 };
            int delayIdx = Array.IndexOf(delayValues, _app.DelayMs);
            if (delayIdx < 0) delayIdx = 1;
            _delayControl = new SegmentedControl(new[] { "150 ms", "250 ms", "400 ms", "600 ms" }, delayIdx, _scale)
            {
                Bounds = new Rectangle(S(16), S(58), cardW - S(32), S(32))
            };
            _delayControl.SelectedIndexChanged += (idx) => _app.SetDelay(delayValues[idx]);
            pasteCard.Controls.Add(_delayControl);

            _delayHint = new Label
            {
                Text = GetDelayHint(_app.DelayMs),
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(16), S(95)),
                BackColor = Color.Transparent
            };
            pasteCard.Controls.Add(_delayHint);

            pasteCard.Controls.Add(new Panel
            {
                BackColor = Color.FromArgb(240, 243, 248),
                Bounds = new Rectangle(S(16), S(116), cardW - S(32), 1)
            });

            var strictLabel = new Label
            {
                Text = "严格过滤模式（仅响应微信 / 豆包等输入法进程写入）",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(126)),
                BackColor = Color.Transparent
            };
            _strictToggle = new PillToggle(_scale)
            {
                Size = new Size(S(40), S(22)),
                Location = new Point(cardW - S(56), S(124)),
                Checked = _app.StrictImeOnly
            };
            _strictToggle.CheckedChanged += (s, e) => _app.SetStrictMode(_strictToggle.Checked);
            pasteCard.Controls.Add(strictLabel);
            pasteCard.Controls.Add(_strictToggle);

            pasteCard.Controls.Add(new Panel
            {
                BackColor = Color.FromArgb(240, 243, 248),
                Bounds = new Rectangle(S(16), S(152), cardW - S(32), 1)
            });

            var screenshotProtectLabel = new Label
            {
                Text = "本机截图防覆写（防 UU远程同步破坏本机截图 Ctrl + V）",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(162)),
                BackColor = Color.Transparent
            };
            _screenshotProtectToggle = new PillToggle(_scale)
            {
                Size = new Size(S(40), S(22)),
                Location = new Point(cardW - S(56), S(160)),
                Checked = _app.ProtectLocalScreenshot
            };
            _screenshotProtectToggle.CheckedChanged += (s, e) => _app.SetProtectLocalScreenshot(_screenshotProtectToggle.Checked);
            pasteCard.Controls.Add(screenshotProtectLabel);
            pasteCard.Controls.Add(_screenshotProtectToggle);

            Controls.Add(pasteCard);
            y += c1H + S(12);

            // --- Card 2: 鼠标中键映射（游戏自动避让） ---
            int c2H = S(170);
            var mouseCard = new RoundedCard(S(14), CardBg, CardBorder)
            {
                Bounds = new Rectangle(pad, y, cardW, c2H)
            };

            var c2Title = new Label
            {
                Text = "鼠标中键按压映射语音键",
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(14)),
                BackColor = Color.Transparent
            };
            var c2Sub = new Label
            {
                Text = "按住鼠标中键模拟键盘右侧修饰键，全局适用（网页 / 微信 / UU远程）",
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(16), S(35)),
                BackColor = Color.Transparent
            };
            _middleToggle = new PillToggle(_scale)
            {
                Size = new Size(S(46), S(24)),
                Location = new Point(cardW - S(62), S(16)),
                Checked = _app.MiddleKeyEnabled
            };
            _middleToggle.CheckedChanged += (s, e) => _app.SetMiddleKeyEnabled(_middleToggle.Checked);
            mouseCard.Controls.Add(c2Title);
            mouseCard.Controls.Add(c2Sub);
            mouseCard.Controls.Add(_middleToggle);

            int keyIdx = _app.MiddleKeyTarget == MiddleKeyTarget.RightCtrl ? 1 : 0;
            _keyTargetControl = new SegmentedControl(new[] { "映射为 右 Alt（Right Alt）", "映射为 右 Ctrl（Right Ctrl）" }, keyIdx, _scale)
            {
                Bounds = new Rectangle(S(16), S(58), cardW - S(32), S(32))
            };
            _keyTargetControl.SelectedIndexChanged += (idx) =>
            {
                _app.SetMiddleKeyTarget(idx == 1 ? MiddleKeyTarget.RightCtrl : MiddleKeyTarget.RightAlt);
            };
            mouseCard.Controls.Add(_keyTargetControl);

            mouseCard.Controls.Add(new Panel
            {
                BackColor = Color.FromArgb(240, 243, 248),
                Bounds = new Rectangle(S(16), S(100), cardW - S(32), 1)
            });

            var gameTitle = new Label
            {
                Text = "游戏前台自动禁用（切到桌面 / 网页 / 微信自动恢复）",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(111)),
                BackColor = Color.Transparent
            };
            _gameAvoidToggle = new PillToggle(_scale)
            {
                Size = new Size(S(40), S(22)),
                Location = new Point(cardW - S(56), S(109)),
                Checked = _app.DisableInGame
            };
            _gameAvoidToggle.CheckedChanged += (s, e) => _app.SetDisableInGame(_gameAvoidToggle.Checked);
            mouseCard.Controls.Add(gameTitle);
            mouseCard.Controls.Add(_gameAvoidToggle);

            _gameStatusLabel = new Label
            {
                Text = "当前状态：中键映射生效中",
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = AccentGreen,
                AutoSize = true,
                Location = new Point(S(16), S(138)),
                BackColor = Color.Transparent
            };
            mouseCard.Controls.Add(_gameStatusLabel);

            var customGamesBtn = new SoftButton("自定义游戏名单", _scale, false)
            {
                Bounds = new Rectangle(cardW - S(122), S(134), S(106), S(25))
            };
            customGamesBtn.Click += OnEditCustomGames;
            mouseCard.Controls.Add(customGamesBtn);

            Controls.Add(mouseCard);
            y += c2H + S(12);

            // --- Card 3: 实时运行日志 ---
            int footerH = S(42);
            int logCardH = formH - y - footerH - S(6);
            var logCard = new RoundedCard(S(14), CardBg, CardBorder)
            {
                Bounds = new Rectangle(pad, y, cardW, logCardH)
            };

            var logHeader = new Label
            {
                Text = "实时运行日志",
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(16), S(12)),
                BackColor = Color.Transparent
            };
            logCard.Controls.Add(logHeader);

            var copyBtn = new SoftButton("复制", _scale, false)
            {
                Bounds = new Rectangle(cardW - S(124), S(9), S(50), S(24))
            };
            copyBtn.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_logBox.Text))
                {
                    try { Clipboard.SetText(_logBox.Text); } catch { }
                }
            };
            logCard.Controls.Add(copyBtn);

            var clearBtn = new SoftButton("清空", _scale, false)
            {
                Bounds = new Rectangle(cardW - S(68), S(9), S(50), S(24))
            };
            clearBtn.Click += (s, e) => _app.ClearLogs();
            logCard.Controls.Add(clearBtn);

            var logInner = new RoundedCard(S(10), Color.FromArgb(248, 250, 252), Color.FromArgb(234, 238, 245))
            {
                Bounds = new Rectangle(S(14), S(40), cardW - S(28), logCardH - S(52))
            };

            _logBox = new RichTextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(248, 250, 252),
                ForeColor = Color.FromArgb(51, 65, 85),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                WordWrap = true,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                Bounds = new Rectangle(S(10), S(7), logInner.Width - S(20), logInner.Height - S(14))
            };
            logInner.Controls.Add(_logBox);
            logCard.Controls.Add(logInner);
            Controls.Add(logCard);

            // --- Footer ---
            int footerY = formH - footerH;
            _autoStartToggle = new PillToggle(_scale)
            {
                Size = new Size(S(38), S(20)),
                Location = new Point(pad + S(2), footerY + S(10)),
                Checked = _app.IsAutoStartEnabled()
            };
            _autoStartToggle.CheckedChanged += (s, e) => _app.SetAutoStart(_autoStartToggle.Checked);
            Controls.Add(_autoStartToggle);

            var autoLabel = new Label
            {
                Text = "开机自启动",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(pad + S(46), footerY + S(11)),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            autoLabel.Click += (s, e) => _autoStartToggle.Checked = !_autoStartToggle.Checked;
            Controls.Add(autoLabel);

            var hideBtn = new SoftButton("收起至托盘", _scale, false)
            {
                Bounds = new Rectangle(formW - pad - S(166), footerY + S(6), S(86), S(28))
            };
            hideBtn.Click += (s, e) => Hide();
            Controls.Add(hideBtn);

            var exitBtn = new SoftButton("完全退出", _scale, true)
            {
                Bounds = new Rectangle(formW - pad - S(74), footerY + S(6), S(74), S(28))
            };
            exitBtn.Click += (s, e) => _app.ExitApp();
            Controls.Add(exitBtn);

            foreach (var line in _app.GetLogsSnapshot())
            {
                AppendStyledLog(line);
            }
            SyncState();
        }

        private void OnEditCustomGames(object sender, EventArgs e)
        {
            using (var dlg = new CustomGamesDialog(_app.CustomGamesRaw, _scale))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _app.SetCustomGames(dlg.GamesText);
                }
            }
        }

        private int S(int px) { return (int)Math.Round(px * _scale); }

        private void ApplyModernWindowChrome()
        {
            try
            {
                int captionColor = 0x00FAF6F4;
                NativeMethods.DwmSetWindowAttribute(Handle, 35, ref captionColor, sizeof(int));
                int cornerPref = 2;
                NativeMethods.DwmSetWindowAttribute(Handle, 33, ref cornerPref, sizeof(int));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!AllowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        public void SyncState()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(SyncState));
                return;
            }

            bool anyOn = _app.IsPasteEnabled || _app.MiddleKeyEnabled || _app.ProtectLocalScreenshot;
            _heroBadge.Active = anyOn;
            _pasteToggle.SetCheckedSilently(_app.IsPasteEnabled);
            _strictToggle.SetCheckedSilently(_app.StrictImeOnly);
            _screenshotProtectToggle.SetCheckedSilently(_app.ProtectLocalScreenshot);
            _middleToggle.SetCheckedSilently(_app.MiddleKeyEnabled);
            _gameAvoidToggle.SetCheckedSilently(_app.DisableInGame);
            _autoStartToggle.SetCheckedSilently(_app.IsAutoStartEnabled());

            int[] delayValues = new[] { 150, 250, 400, 600 };
            int dIdx = Array.IndexOf(delayValues, _app.DelayMs);
            if (dIdx >= 0) _delayControl.SetSelectedIndexSilently(dIdx);
            _delayHint.Text = GetDelayHint(_app.DelayMs);

            _keyTargetControl.SetSelectedIndexSilently(_app.MiddleKeyTarget == MiddleKeyTarget.RightCtrl ? 1 : 0);

            if (anyOn)
            {
                _heroStatusLabel.Text = "运行中 · 本次会话已自动粘贴 " + _app.PasteCount + " 次 · 单击托盘可随时唤出";
                _heroStatusLabel.ForeColor = AccentGreen;
            }
            else
            {
                _heroStatusLabel.Text = "功能已全部暂停 · 打开下方开关即可恢复";
                _heroStatusLabel.ForeColor = TextSecondary;
            }

            if (!_app.MiddleKeyEnabled)
            {
                _gameStatusLabel.Text = "当前状态：鼠标中键映射已关闭";
                _gameStatusLabel.ForeColor = TextSecondary;
            }
            else if (_app.DisableInGame && _app.ForegroundIsGame)
            {
                _gameStatusLabel.Text = "当前状态：游戏中 (" + _app.ForegroundGameProc + ") · 已临时禁用";
                _gameStatusLabel.ForeColor = AccentAmber;
            }
            else
            {
                string keyName = _app.MiddleKeyTarget == MiddleKeyTarget.RightCtrl ? "右 Ctrl" : "右 Alt";
                _gameStatusLabel.Text = "当前状态：生效中（按住中键 = " + keyName + "）";
                _gameStatusLabel.ForeColor = AccentGreen;
            }
        }

        private static string GetDelayHint(int ms)
        {
            if (ms <= 150) return "局域网极速 · 适合同局域网低延迟直连";
            if (ms <= 250) return "推荐档位 · 兼顾速度与剪贴板同步稳定性";
            if (ms <= 400) return "跨网稳定 · 若偶尔贴出上一条旧内容建议选此项";
            return "高延迟网络 · 适合跨城远程或弱网环境";
        }

        public void ClearLogBox()
        {
            if (InvokeRequired) { BeginInvoke(new Action(ClearLogBox)); return; }
            _logBox.Clear();
        }

        public void AppendLogLine(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLogLine), line); return; }
            AppendStyledLog(line);
        }

        private void AppendStyledLog(string line)
        {
            if (_logBox.TextLength > 0) _logBox.AppendText(Environment.NewLine);
            int start = _logBox.TextLength;
            _logBox.AppendText(line);
            _logBox.Select(start, line.Length);
            if (line.Contains("[已自动粘贴]") || line.Contains("[截图保护] 已恢复"))
                _logBox.SelectionColor = AccentGreen;
            else if (line.Contains("[游戏避让]") || line.Contains("[截图保护] 检测到") || line.Contains("[防卡键]"))
                _logBox.SelectionColor = AccentAmber;
            else if (line.Contains("[粘贴失败]") || line.Contains("恢复剪贴板失败"))
                _logBox.SelectionColor = Color.FromArgb(220, 38, 38);
            else if (line.Contains("[跳过") || line.Contains("[取消"))
                _logBox.SelectionColor = Color.FromArgb(148, 163, 184);
            else
                _logBox.SelectionColor = Color.FromArgb(51, 65, 85);

            _logBox.Select(_logBox.TextLength, 0);
            _logBox.ScrollToCaret();
        }
    }

    public class CustomGamesDialog : Form
    {
        private readonly TextBox _input;
        public string GamesText { get { return _input.Text.Trim(); } }

        public CustomGamesDialog(string initial, float scale)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "自定义游戏进程名单";
            BackColor = Color.FromArgb(244, 246, 250);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            int w = (int)Math.Round(420 * scale);
            int h = (int)Math.Round(230 * scale);
            ClientSize = new Size(w, h);

            int p = (int)Math.Round(16 * scale);
            var tip = new Label
            {
                Text = "Steam / Epic / WeGame / Unity / 虚幻引擎 / 全屏游戏已自动识别。\n若某个窗口化小游戏未被识别，可在此填写进程名（逗号分隔，如 mygame, client）：",
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Bounds = new Rectangle(p, p, w - p * 2, (int)Math.Round(48 * scale))
            };
            Controls.Add(tip);

            _input = new TextBox
            {
                Multiline = true,
                Text = initial ?? "",
                Font = new Font("Microsoft YaHei UI", 9.5f),
                Bounds = new Rectangle(p, (int)Math.Round(70 * scale), w - p * 2, (int)Math.Round(96 * scale))
            };
            Controls.Add(_input);

            var okBtn = new SoftButton("保存", scale, false)
            {
                Bounds = new Rectangle(w - p - (int)Math.Round(148 * scale), h - (int)Math.Round(44 * scale), (int)Math.Round(70 * scale), (int)Math.Round(28 * scale))
            };
            okBtn.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(okBtn);

            var cancelBtn = new SoftButton("取消", scale, false)
            {
                Bounds = new Rectangle(w - p - (int)Math.Round(70 * scale), h - (int)Math.Round(44 * scale), (int)Math.Round(70 * scale), (int)Math.Round(28 * scale))
            };
            cancelBtn.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancelBtn);
        }
    }

    // ==================== Custom Crisp GDI+ Controls ====================

    public class RoundedCard : Panel
    {
        private readonly int _radius;
        private readonly Color _fill;
        private readonly Color _border;

        public RoundedCard(int radius, Color fill, Color border)
        {
            _radius = radius;
            _fill = fill;
            _border = border;
            DoubleBuffered = true;
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = CreateRoundRect(rect, _radius))
            using (var brush = new SolidBrush(_fill))
            using (var pen = new Pen(_border, 1f))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(pen, path);
            }
        }

        public static GraphicsPath CreateRoundRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class StatusHeroPanel : Control
    {
        private readonly float _scale;
        private bool _active = true;

        public bool Active
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        public StatusHeroPanel(float scale)
        {
            _scale = scale;
            DoubleBuffered = true;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(1, 1, Width - 2, Height - 2);
            using (var bg = new LinearGradientBrush(
                rect,
                _active ? Color.FromArgb(20, 184, 144) : Color.FromArgb(148, 163, 184),
                _active ? Color.FromArgb(13, 148, 115) : Color.FromArgb(100, 116, 139),
                45f))
            {
                g.FillEllipse(bg, rect);
            }

            using (var font = new Font("Segoe UI", 12.5f * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fg = new SolidBrush(Color.White))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("UU", font, fg, new RectangleF(0, 1 * _scale, Width, Height), sf);
            }
        }
    }

    public class RoundedPillLabel : Control
    {
        private readonly string _text;
        private readonly Color _bg;
        private readonly Color _fg;
        private readonly float _scale;

        public RoundedPillLabel(string text, Color bg, Color fg, float scale)
        {
            _text = text;
            _bg = bg;
            _fg = fg;
            _scale = scale;
            DoubleBuffered = true;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = RoundedCard.CreateRoundRect(rect, rect.Height / 2f))
            using (var brush = new SolidBrush(_bg))
            {
                g.FillPath(brush, path);
            }
            using (var font = new Font("Segoe UI", 10f * _scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fg = new SolidBrush(_fg))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(_text, font, fg, rect, sf);
            }
        }
    }

    public class PillToggle : Control
    {
        private readonly float _scale;
        private bool _checked;
        private bool _hovered;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public void SetCheckedSilently(bool value)
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
        }

        public PillToggle(float scale)
        {
            _scale = scale;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
            Color track = _checked
                ? (_hovered ? Color.FromArgb(13, 148, 115) : Color.FromArgb(16, 163, 127))
                : (_hovered ? Color.FromArgb(186, 196, 212) : Color.FromArgb(203, 213, 225));

            using (var path = RoundedCard.CreateRoundRect(rect, rect.Height / 2f))
            using (var brush = new SolidBrush(track))
            {
                g.FillPath(brush, path);
            }

            float pad = 2.5f * _scale;
            float d = rect.Height - pad * 2f;
            float thumbX = _checked ? (rect.Right - pad - d) : (rect.X + pad);
            var thumbRect = new RectangleF(thumbX, rect.Y + pad, d, d);
            using (var thumbBrush = new SolidBrush(Color.White))
            {
                g.FillEllipse(thumbBrush, thumbRect);
            }
        }
    }

    public class SegmentedControl : Control
    {
        private readonly string[] _labels;
        private readonly float _scale;
        private int _selectedIndex;
        private int _hoverIndex = -1;

        public event Action<int> SelectedIndexChanged;

        public SegmentedControl(string[] labels, int selectedIndex, float scale)
        {
            _labels = labels;
            _selectedIndex = selectedIndex;
            _scale = scale;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public void SetSelectedIndexSilently(int idx)
        {
            if (idx < 0 || idx >= _labels.Length || _selectedIndex == idx) return;
            _selectedIndex = idx;
            Invalidate();
        }

        private int HitTestIndex(Point pt)
        {
            int idx = (int)(pt.X / ((float)Width / _labels.Length));
            if (idx < 0) idx = 0;
            if (idx >= _labels.Length) idx = _labels.Length - 1;
            return idx;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTestIndex(e.Location);
            if (idx != _hoverIndex) { _hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = HitTestIndex(e.Location);
                if (idx != _selectedIndex)
                {
                    _selectedIndex = idx;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(idx);
                }
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var outerPath = RoundedCard.CreateRoundRect(outer, 8f * _scale))
            using (var bg = new SolidBrush(Color.FromArgb(241, 244, 249)))
            {
                g.FillPath(bg, outerPath);
            }

            float pad = 3f * _scale;
            float segW = (Width - pad * 2f) / _labels.Length;
            float segH = Height - pad * 2f;

            for (int i = 0; i < _labels.Length; i++)
            {
                bool isSel = (i == _selectedIndex);
                bool isHover = (i == _hoverIndex);
                var segRect = new RectangleF(pad + i * segW, pad, segW, segH);

                if (isSel)
                {
                    using (var p = RoundedCard.CreateRoundRect(segRect, 6.5f * _scale))
                    using (var b = new SolidBrush(Color.FromArgb(16, 163, 127)))
                    {
                        g.FillPath(b, p);
                    }
                }
                else if (isHover)
                {
                    using (var p = RoundedCard.CreateRoundRect(segRect, 6.5f * _scale))
                    using (var b = new SolidBrush(Color.FromArgb(230, 236, 245)))
                    {
                        g.FillPath(b, p);
                    }
                }

                using (var font = new Font("Microsoft YaHei UI", 11.5f * _scale, isSel ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(isSel ? Color.White : Color.FromArgb(51, 65, 85)))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(_labels[i], font, fg, segRect, sf);
                }
            }
        }
    }

    public class SoftButton : Control
    {
        private readonly string _text;
        private readonly float _scale;
        private readonly bool _danger;
        private bool _hovered;

        public SoftButton(string text, float scale, bool danger)
        {
            _text = text;
            _scale = scale;
            _danger = danger;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill, border, text;
            if (_danger)
            {
                fill = _hovered ? Color.FromArgb(254, 226, 226) : Color.FromArgb(255, 245, 245);
                border = _hovered ? Color.FromArgb(248, 113, 113) : Color.FromArgb(252, 210, 210);
                text = Color.FromArgb(200, 38, 38);
            }
            else
            {
                fill = _hovered ? Color.FromArgb(234, 239, 247) : Color.FromArgb(245, 247, 251);
                border = Color.FromArgb(222, 229, 240);
                text = Color.FromArgb(55, 65, 81);
            }

            using (var path = RoundedCard.CreateRoundRect(rect, 7f * _scale))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }

            using (var font = new Font("Microsoft YaHei UI", 11f * _scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fg = new SolidBrush(text))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(_text, font, fg, rect, sf);
            }
        }
    }

    // ==================== Hidden Clipboard & Raw Input Listener ====================

    public class ListenerForm : Form
    {
        private readonly Action _onClipboardUpdate;
        private readonly Action _onRawMiddleButtonUp;
        private static readonly int RawHeaderSize = Marshal.SizeOf(typeof(NativeMethods.RAWINPUTHEADER));

        public ListenerForm(Action onClipboardUpdate, Action onRawMiddleButtonUp)
        {
            _onClipboardUpdate = onClipboardUpdate;
            _onRawMiddleButtonUp = onRawMiddleButtonUp;
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            Opacity = 0;
            FormBorderStyle = FormBorderStyle.None;
            CreateHandle();
            NativeMethods.AddClipboardFormatListener(Handle);
            RegisterRawMouseInput();
        }

        private void RegisterRawMouseInput()
        {
            try
            {
                var rid = new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = 0x01, // Generic Desktop Controls
                    usUsage = 0x02,     // Mouse
                    dwFlags = NativeMethods.RIDEV_INPUTSINK,
                    hwndTarget = Handle
                };
                NativeMethods.RegisterRawInputDevices(new[] { rid }, 1, (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE)));
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                if (_onClipboardUpdate != null) _onClipboardUpdate();
            }
            else if (m.Msg == NativeMethods.WM_INPUT)
            {
                HandleRawInput(m.LParam);
            }
            base.WndProc(ref m);
        }

        private void HandleRawInput(IntPtr hRawInput)
        {
            try
            {
                uint dwSize = 0;
                NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref dwSize, (uint)RawHeaderSize);
                if (dwSize == 0 || dwSize > 512) return;

                byte[] buf = new byte[dwSize];
                uint read = NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, buf, ref dwSize, (uint)RawHeaderSize);
                if (read < (uint)(RawHeaderSize + 6)) return;

                uint dwType = BitConverter.ToUInt32(buf, 0);
                if (dwType == NativeMethods.RIM_TYPEMOUSE)
                {
                    ushort btnFlags = BitConverter.ToUInt16(buf, RawHeaderSize + 4);
                    if ((btnFlags & NativeMethods.RI_MOUSE_MIDDLE_BUTTON_UP) != 0)
                    {
                        if (_onRawMiddleButtonUp != null) _onRawMiddleButtonUp();
                    }
                }
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (IsHandleCreated) NativeMethods.RemoveClipboardFormatListener(Handle);
            base.Dispose(disposing);
        }
    }

    // ==================== Win32 P/Invoke ====================

    internal static class NativeMethods
    {
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WM_INPUT = 0x00FF;
        public const uint RIDEV_INPUTSINK = 0x00000100;
        public const uint RID_INPUT = 0x10000003;
        public const uint RIM_TYPEMOUSE = 0;
        public const ushort RI_MOUSE_MIDDLE_BUTTON_UP = 0x0020;
        public const int WH_KEYBOARD_LL = 13;
        public const int WH_MOUSE_LL = 14;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MBUTTONUP = 0x0208;
        public const uint WM_QUIT = 0x0012;
        public const uint WM_APP_REINSTALL_HOOKS = 0x8001;

        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_LCONTROL = 0xA2;
        public const ushort VK_RCONTROL = 0xA3;
        public const ushort VK_MENU = 0x12;
        public const ushort VK_RMENU = 0xA5;
        public const ushort VK_SHIFT = 0x10;
        public const ushort VK_LWIN = 0x5B;
        public const ushort VK_RWIN = 0x5C;
        public const ushort VK_V = 0x56;

        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint LLKHF_INJECTED = 0x10;

        public const uint CF_BITMAP = 2;
        public const uint CF_DIB = 8;
        public const uint CF_UNICODETEXT = 13;
        public const uint CF_HDROP = 15;
        public const uint CF_DIBV5 = 17;

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const int GWL_STYLE = -16;
        public const int WS_CAPTION = 0x00C00000;
        public const uint MONITOR_DEFAULTTONEAREST = 2;

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, [Out] byte[] pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        public static extern IntPtr GetClipboardOwner();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("user32.dll")]
        public static extern int CountClipboardFormats();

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
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("shell32.dll")]
        public static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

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
