using System.Runtime.InteropServices;
using Synora.Configuration;
using Synora.Logging;

namespace Synora.Services;

/// <summary>
/// Manages the Windows system tray (notification area) icon, dynamic operational tooltip,
/// and context menu for Synora using native Win32 Shell_NotifyIconW APIs with zero third-party dependencies.
/// </summary>
public sealed class SystemTrayService : ITrayStatusSink, IDisposable
{
    private const uint TrayIconId = 1;
    private const uint WmApp = 0x8000;
    private const uint WmTrayIcon = WmApp + 1;
    private const uint WmNull = 0x0000;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x00000010;
    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;
    private static readonly IntPtr IdiApplication = new(32512);

    private const uint MfString = 0x00000000;
    private const uint MfGrayed = 0x00000001;
    private const uint MfDisabled = 0x00000002;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmNoNotify = 0x0080;
    private const uint TpmReturnCmd = 0x0100;

    private const uint MenuIdShow = 1001;
    private const uint MenuIdExit = 1002;

    private readonly AppLogger _logger;
    private readonly string _iconPath;
    private readonly string _windowClassName;
    private readonly Lock _stateLock = new();

    // Rooted delegate prevents garbage collection while the Win32 window class is registered.
    private readonly WndProcDelegate _wndProcDelegate;

    private Action<Action> _uiDispatcher = static action => action();
    private string _tooltip;
    private string _captureMenuText = "Capture: Stopped";
    private string _forwardingMenuText = "Forwarding: Disabled";
    private IntPtr _hInstance;
    private IntPtr _hwnd;
    private IntPtr _hIcon;
    private bool _ownsIconHandle;
    private bool _classRegistered;
    private bool _iconAdded;
    private uint _taskbarCreatedMessage;
    private bool _disposed;

    public bool IsInitialized => _iconAdded && !_disposed;

    public string CurrentTooltip
    {
        get
        {
            lock (_stateLock)
            {
                return _tooltip;
            }
        }
    }

    public event EventHandler? ShowRequested;
    public event EventHandler? ExitRequested;

    public SystemTrayService(AppLogger logger, string? iconPath = null, string? tooltip = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _iconPath = string.IsNullOrWhiteSpace(iconPath)
            ? Path.Combine(AppContext.BaseDirectory, "Assets", "SynoraAppIcon.ico")
            : iconPath;
        _tooltip = TruncateTooltip(string.IsNullOrWhiteSpace(tooltip)
            ? $"{AppMetadata.AppName} | Capture: Stopped | Forwarding: Disabled"
            : tooltip);
        _windowClassName = $"SynoraTrayMessageWindow_{Guid.NewGuid():N}";
        _wndProcDelegate = WindowProc;
    }

    public void SetDispatcher(Action<Action> dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        lock (_stateLock)
        {
            _uiDispatcher = dispatcher;
        }
    }

    /// <summary>
    /// Updates the system tray tooltip and context-menu diagnostic lines when operational state changes.
    /// Safe to call from any thread; ignores calls after disposal and avoids redundant Shell_NotifyIconW updates.
    /// </summary>
    public void UpdateStatus(TrayOperationalStatus status)
    {
        if (status is null)
        {
            return;
        }

        string normalizedTooltip = TruncateTooltip(status.TooltipText);
        bool tooltipChanged;
        Action<Action> dispatcher;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _captureMenuText = string.IsNullOrWhiteSpace(status.CaptureMenuText)
                ? "Capture: Stopped"
                : status.CaptureMenuText;
            _forwardingMenuText = string.IsNullOrWhiteSpace(status.ForwardingMenuText)
                ? "Forwarding: Disabled"
                : status.ForwardingMenuText;

            tooltipChanged = !string.Equals(_tooltip, normalizedTooltip, StringComparison.Ordinal);
            _tooltip = normalizedTooltip;
            dispatcher = _uiDispatcher;
        }

        if (tooltipChanged && _iconAdded && !_disposed)
        {
            dispatcher(ModifyNotifyIconTooltip);
        }
    }

    /// <summary>
    /// Creates the hidden Win32 message window, loads the Synora tray icon, and registers it with the Windows taskbar.
    /// Idempotent: subsequent calls return true without creating duplicate tray icons.
    /// </summary>
    public bool Initialize()
    {
        if (_disposed)
        {
            _logger.Warning("Tray", "Initialize called on a disposed SystemTrayService.");
            return false;
        }

        if (_iconAdded)
        {
            return true;
        }

        try
        {
            _hInstance = GetModuleHandleW(null);
            _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

            var wndClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
                hInstance = _hInstance,
                lpszClassName = _windowClassName
            };

            ushort atom = RegisterClassExW(ref wndClass);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                _logger.Error("Tray", $"RegisterClassExW failed with Win32 error {err}.");
                return false;
            }

            _classRegistered = true;

            // Use a normal hidden top-level window (not HWND_MESSAGE) so TaskbarCreated broadcasts are received.
            _hwnd = CreateWindowExW(
                0,
                _windowClassName,
                "SynoraTrayHost",
                0,
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                _hInstance,
                IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                _logger.Error("Tray", $"CreateWindowExW failed with Win32 error {err}.");
                CleanupNativeResources();
                return false;
            }

            LoadTrayIcon();

            if (!AddNotifyIcon())
            {
                _logger.Error("Tray", "Shell_NotifyIconW(NIM_ADD) failed; system tray icon could not be created.");
                CleanupNativeResources();
                return false;
            }

            _logger.Info("Tray", $"System tray icon initialized successfully. CustomIconLoaded={_ownsIconHandle}.");
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Tray", "Unexpected error while initializing system tray icon.", ex);
            CleanupNativeResources();
            return false;
        }
    }

    private void LoadTrayIcon()
    {
        int iconWidth = GetSystemMetrics(SmCxSmIcon);
        int iconHeight = GetSystemMetrics(SmCySmIcon);
        if (iconWidth <= 0) iconWidth = 16;
        if (iconHeight <= 0) iconHeight = 16;

        if (File.Exists(_iconPath))
        {
            IntPtr loaded = LoadImageW(IntPtr.Zero, _iconPath, ImageIcon, iconWidth, iconHeight, LrLoadFromFile);
            if (loaded != IntPtr.Zero)
            {
                _hIcon = loaded;
                _ownsIconHandle = true;
                return;
            }

            int err = Marshal.GetLastWin32Error();
            _logger.Warning("Tray", $"LoadImageW failed for '{_iconPath}' (Win32 error {err}); falling back to default application icon.");
        }
        else
        {
            _logger.Warning("Tray", $"Tray icon asset not found at '{_iconPath}'; falling back to default application icon.");
        }

        _hIcon = LoadIconW(IntPtr.Zero, IdiApplication);
        _ownsIconHandle = false;
    }

    private bool AddNotifyIcon()
    {
        NOTIFYICONDATAW nid = CreateNotifyIconData();
        bool added = Shell_NotifyIconW(NimAdd, ref nid);
        _iconAdded = added;
        return added;
    }

    private void RemoveNotifyIcon()
    {
        if (!_iconAdded || _hwnd == IntPtr.Zero)
        {
            return;
        }

        NOTIFYICONDATAW nid = new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId
        };

        bool removed = Shell_NotifyIconW(NimDelete, ref nid);
        _iconAdded = false;
        _logger.Info("Tray", $"System tray icon removed. Shell_NotifyIconW(NIM_DELETE)={removed}.");
    }

    private void ModifyNotifyIconTooltip()
    {
        string tooltipSnapshot;
        lock (_stateLock)
        {
            if (_disposed || !_iconAdded || _hwnd == IntPtr.Zero)
            {
                return;
            }

            tooltipSnapshot = _tooltip;
        }

        NOTIFYICONDATAW nid = new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NifTip,
            szTip = tooltipSnapshot
        };

        Shell_NotifyIconW(NimModify, ref nid);
    }

    private NOTIFYICONDATAW CreateNotifyIconData()
    {
        string tooltipSnapshot;
        lock (_stateLock)
        {
            tooltipSnapshot = _tooltip;
        }

        return new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayIcon,
            hIcon = _hIcon,
            szTip = tooltipSnapshot
        };
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmTrayIcon)
        {
            uint mouseMsg = unchecked((uint)(lParam.ToInt64() & 0xFFFF));
            switch (mouseMsg)
            {
                case WmLButtonDblClk:
                    _logger.Info("Tray", "Tray icon double-clicked; requesting main window restore.");
                    ShowRequested?.Invoke(this, EventArgs.Empty);
                    return IntPtr.Zero;

                case WmRButtonUp:
                case WmContextMenu:
                    ShowContextMenu();
                    return IntPtr.Zero;
            }
        }
        else if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage && !_disposed)
        {
            _logger.Info("Tray", "Windows Explorer TaskbarCreated broadcast received; re-adding tray icon.");
            AddNotifyIcon();
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        if (_disposed || _hwnd == IntPtr.Zero)
        {
            return;
        }

        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            string captureLine;
            string forwardingLine;
            lock (_stateLock)
            {
                captureLine = _captureMenuText;
                forwardingLine = _forwardingMenuText;
            }

            AppendMenuW(hMenu, MfString | MfDisabled | MfGrayed, 0, captureLine);
            AppendMenuW(hMenu, MfString | MfDisabled | MfGrayed, 0, forwardingLine);
            AppendMenuW(hMenu, MfSeparator, 0, null);
            AppendMenuW(hMenu, MfString, MenuIdShow, "Show Synora");
            AppendMenuW(hMenu, MfSeparator, 0, null);
            AppendMenuW(hMenu, MfString, MenuIdExit, "Exit");
            SetMenuDefaultItem(hMenu, MenuIdShow, 0);

            if (!GetCursorPos(out POINT pt))
            {
                return;
            }

            // Required by Win32 Shell_NotifyIcon guidelines so clicking outside dismisses the menu cleanly.
            SetForegroundWindow(_hwnd);

            uint selectedCommand = TrackPopupMenuEx(
                hMenu,
                TpmReturnCmd | TpmRightButton | TpmNoNotify,
                pt.X,
                pt.Y,
                _hwnd,
                IntPtr.Zero);

            PostMessageW(_hwnd, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (selectedCommand == MenuIdShow)
            {
                _logger.Info("Tray", "Tray menu item selected: Show Synora.");
                ShowRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selectedCommand == MenuIdExit)
            {
                _logger.Info("Tray", "Tray menu item selected: Exit.");
                ExitRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        CleanupNativeResources();
    }

    private void CleanupNativeResources()
    {
        RemoveNotifyIcon();

        if (_ownsIconHandle && _hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
            _ownsIconHandle = false;
        }
        else
        {
            _hIcon = IntPtr.Zero;
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (_classRegistered)
        {
            UnregisterClassW(_windowClassName, _hInstance);
            _classRegistered = false;
        }
    }

    private static string TruncateTooltip(string value)
    {
        const int maxChars = 127;
        return value.Length <= maxChars ? value : value[..maxChars];
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImageW(
        IntPtr hInst,
        string name,
        uint type,
        int cx,
        int cy,
        uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, uint fByPos);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenuEx(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        IntPtr hwnd,
        IntPtr lptpm);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
