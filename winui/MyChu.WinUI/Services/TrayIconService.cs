using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace MyChu_WinUI.Services;

/// <summary>
/// Owns a native notification-area icon on the existing WinUI window's UI thread.
/// Only hide/cancel closing when <see cref="IsAvailable"/> is true.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const uint TrayMessage = 0x8000 + 73; // WM_APP + 73
    private const uint WmNull = 0x0000;
    private const uint WmNcDestroy = 0x0082;
    private const uint WmContextMenu = 0x007B;
    private const uint WmLeftButtonUp = 0x0202;
    private const uint WmLeftButtonDoubleClick = 0x0203;
    private const uint WmRightButtonUp = 0x0205;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x0001;
    private const uint NifIcon = 0x0002;
    private const uint NifTip = 0x0004;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;
    private const uint LrDefaultSize = 0x0040;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCommand = 0x0100;
    private const uint OpenCommand = 1;
    private const uint ExitCommand = 2;
    private static readonly nuint SubclassId = 0x4D594348; // MYCH

    private readonly Action _showWindow;
    private readonly Action _exitApplication;
    private readonly SubclassProc _subclassProc;
    private readonly DispatcherQueue? _dispatcherQueue;
    private GCHandle _callbackRoot;
    private nint _hwnd;
    private nint _icon;
    private uint _taskbarCreatedMessage;
    private bool _subclassInstalled;
    private bool _iconAdded;
    private bool _disposed;
    private bool _menuOpen;
    private int _disposeRequested;

    /// <summary>Whether the icon currently provides a usable way back to the window.</summary>
    public bool IsAvailable => !_disposed && Volatile.Read(ref _disposeRequested) == 0 && _iconAdded;

    /// <summary>Create on the window's UI thread; native initialization failure leaves IsAvailable false.</summary>
    public TrayIconService(MainWindow window, Action showWindow, Action exitApplication)
    {
        _showWindow = showWindow;
        _exitApplication = exitApplication;
        _subclassProc = WindowSubclassProc;

        try
        {
            if (window is null || showWindow is null || exitApplication is null) return;
            _dispatcherQueue = window.DispatcherQueue;
            if (!_dispatcherQueue.HasThreadAccess) return;

            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (_hwnd == 0) return;
            _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
            if (_taskbarCreatedMessage == 0) return;

            _icon = LoadImageW(0, System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
                ImageIcon, 0, 0, LrLoadFromFile | LrDefaultSize);
            if (_icon == 0) return;

            // Native subclassing does not root a managed delegate (or its target).
            _callbackRoot = GCHandle.Alloc(_subclassProc);
            _subclassInstalled = SetWindowSubclass(_hwnd, _subclassProc, SubclassId, 0);
            if (!_subclassInstalled || !TryAddIcon()) DisposeCore(windowDestroyed: false);
        }
        catch
        {
            // A missing icon, unavailable shell, or interop failure must never prevent launch.
            DisposeCore(windowDestroyed: false);
        }
    }

    private NotifyIconData CreateIconData() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _hwnd,
        Id = 1,
        Flags = NifMessage | NifIcon | NifTip,
        CallbackMessage = TrayMessage,
        Icon = _icon,
        Tip = "MyCHU",
        Info = string.Empty,
        InfoTitle = string.Empty
    };

    private bool TryAddIcon()
    {
        var data = CreateIconData();
        // Keep the legacy callback contract: wParam = icon ID, lParam = mouse message.
        // In particular, do not set NOTIFYICON_VERSION_4 and misinterpret packed coordinates.
        _iconAdded = Shell_NotifyIconW(NimAdd, ref data) || Shell_NotifyIconW(NimModify, ref data);
        return _iconAdded;
    }

    private nint WindowSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam,
        nuint subclassId, nuint referenceData)
    {
        try
        {
            if (message == WmNcDestroy)
            {
                DisposeCore(windowDestroyed: true);
            }
            else if (!_disposed && Volatile.Read(ref _disposeRequested) == 0)
            {
                if (message == _taskbarCreatedMessage)
                {
                    _iconAdded = false;
                    // Explorer forgot our icon. If restoration fails, make sure a hidden
                    // application is not left running without any visible entry point.
                    if (!TryAddIcon()) _showWindow();
                    return 0;
                }

                if (message == TrayMessage && wParam == 1)
                {
                    switch (unchecked((uint)lParam.ToInt64()))
                    {
                        case WmLeftButtonUp:
                        case WmLeftButtonDoubleClick:
                            _showWindow();
                            break;
                        case WmRightButtonUp:
                        case WmContextMenu:
                            ShowContextMenu();
                            break;
                    }
                    return 0;
                }
            }
        }
        catch
        {
            // This includes exceptions from application callbacks. No managed exception
            // may unwind through comctl32's unmanaged window-procedure boundary.
        }

        try
        {
            return DefSubclassProc(hwnd, message, wParam, lParam);
        }
        catch
        {
            return 0;
        }
    }

    private void ShowContextMenu()
    {
        // TrackPopupMenu runs a nested message loop, so guard against reentrant callbacks.
        if (_menuOpen || !IsAvailable) return;
        _menuOpen = true;
        nint menu = 0;
        uint command = 0;
        var owner = _hwnd;
        try
        {
            menu = CreatePopupMenu();
            if (menu == 0) return;
            if (!AppendMenuW(menu, 0, OpenCommand, "打开 MyCHU") ||
                !AppendMenuW(menu, 0, ExitCommand, "退出") ||
                !GetCursorPos(out var position)) return;

            SetForegroundWindow(owner);
            try
            {
                command = TrackPopupMenu(menu, TpmReturnCommand | TpmRightButton,
                    position.X, position.Y, 0, owner, 0);
            }
            finally
            {
                // Required by the shell context-menu pattern to dismiss reliably on
                // outside clicks and allow a second popup to receive input correctly.
                PostMessageW(owner, WmNull, 0, 0);
            }
        }
        finally
        {
            if (menu != 0) DestroyMenu(menu);
            _menuOpen = false;
        }

        // Menu callbacks execute synchronously on the existing HWND's UI thread.
        if (!IsAvailable) return;
        if (command == OpenCommand) _showWindow();
        else if (command == ExitCommand) _exitApplication();
    }

    /// <summary>
    /// Idempotent. Off-thread calls schedule native cleanup on the window's UI thread;
    /// the icon immediately stops reporting itself as available.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0) return;
        if (_dispatcherQueue is not null && !_dispatcherQueue.HasThreadAccess)
        {
            // If the dispatcher has stopped accepting work, WM_NCDESTROY remains the
            // cleanup path. Never remove a subclass from a different thread.
            _dispatcherQueue.TryEnqueue(() => DisposeCore(windowDestroyed: false));
            return;
        }
        DisposeCore(windowDestroyed: false);
    }

    private void DisposeCore(bool windowDestroyed)
    {
        _disposed = true;
        Interlocked.Exchange(ref _disposeRequested, 1);
        if (_iconAdded)
        {
            _iconAdded = false;
            try
            {
                var data = CreateIconData();
                Shell_NotifyIconW(NimDelete, ref data);
            }
            catch { }
        }

        if (_subclassInstalled)
        {
            try
            {
                if (RemoveWindowSubclass(_hwnd, _subclassProc, SubclassId) || windowDestroyed)
                    _subclassInstalled = false;
            }
            catch
            {
                if (windowDestroyed) _subclassInstalled = false;
            }
        }
        // If removal unexpectedly fails, retain the callback until WM_NCDESTROY.
        // Releasing it earlier would leave native code holding a dangling function pointer.
        if (!_subclassInstalled && _callbackRoot.IsAllocated) _callbackRoot.Free();

        if (_icon != 0)
        {
            var icon = _icon;
            _icon = 0;
            try { DestroyIcon(icon); }
            catch { }
        }
        if (!_subclassInstalled) _hwnd = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam,
        nuint subclassId, nuint referenceData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string text);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
}
