using System;
using System.Runtime.InteropServices;
using System.Threading;
using static ToolPie.Native.Win32;

namespace ToolPie.Native;

/// <summary>
/// 隐藏的原生 Win32 窗口：运行在独立 STA 线程的消息循环里，负责接收 WM_HOTKEY 与托盘回调。
/// 不依赖 XAML 的消息泵，避免 XAML 窗口显隐影响消息投递。
/// </summary>
public sealed class NativeMessageWindow : IDisposable
{
    private const string ClassName = "ToolPie.MessageWindow";
    private static readonly WndProcDelegate WndProcRef = WndProcRouter;

    private readonly IntPtr _hwnd;
    private int _threadId;

    public IntPtr Handle => _hwnd;

    /// <summary>注意：事件在消息线程触发，订阅方需自行切回 UI 线程。</summary>
    public event Action<int>? HotKeyPressed;

    public event Action<uint>? TrayMouseEvent;
    public event Action<int>? MenuItemClicked;

    /// <summary>收到「请在消息线程内重注册热键」的内部消息。</summary>
    public event Action? HotkeyReloadRequested;

    /// <summary>第二实例启动时的「唤出面板」请求（消息线程触发，订阅方需切回 UI 线程）。</summary>
    public event Action? ShowRequested;

    /// <summary>请求在消息线程内重注册热键。</summary>
    public void RequestHotkeyReload() => PostMessage(_hwnd, WM_RELOAD_HOTKEY, IntPtr.Zero, IntPtr.Zero);

    /// <summary>
    /// 单例唤醒：若已有实例正在运行，找到它的消息窗口并投递「唤出面板」消息。
    /// 返回 true 表示已通知到已有实例。
    /// </summary>
    public static bool ActivateExisting()
    {
        var hwnd = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, ClassName, null);
        if (hwnd == IntPtr.Zero) return false;
        return PostMessage(hwnd, WM_ACTIVATE_APP, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>自测用：把 WM_HOTKEY 直接投进消息窗口，走与真实热键完全相同的处理路径。
    /// 合成按键（keybd_event）在锁屏/RDP/某些驱动下投递不到，这条用来稳定验证链路。</summary>
    public void SimulateHotkey() => PostMessage(_hwnd, WM_HOTKEY, (IntPtr)1, IntPtr.Zero);

    public NativeMessageWindow()
    {
        var wc = new WNDCLASS
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcRef),
            lpszClassName = ClassName,
            hInstance = IntPtr.Zero,
            hbrBackground = IntPtr.Zero,
        };
        RegisterClass(ref wc);

        _hwnd = CreateWindowEx(
            0, ClassName, null, 0, 0, 0, 0, 0,
            new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); // HWND_MESSAGE

        if (_hwnd == IntPtr.Zero)
            throw new InvalidOperationException("create native message window failed: " + Marshal.GetLastWin32Error());
    }

    /// <summary>在独立 STA 线程创建窗口并运行消息循环；init 在该线程内执行（用于注册热键/托盘）。</summary>
    public static NativeMessageWindow Start(Action<NativeMessageWindow> init)
    {
        NativeMessageWindow? instance = null;
        var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            NativeMessageWindow window;
            try
            {
                window = new NativeMessageWindow();
            }
            catch (Exception ex)
            {
                Services.Log.Write("create message window failed: " + ex.Message);
                ready.Set();
                return;
            }

            Instance = window;
            instance = window;
            window._threadId = GetCurrentThreadId();

            try
            {
                init(window);
            }
            catch (Exception ex)
            {
                Services.Log.Write("init on message thread failed: " + ex.Message);
            }

            ready.Set();
            window.RunLoop();
        });

        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        ready.Wait(TimeSpan.FromSeconds(5));
        return instance ?? throw new InvalidOperationException("message window thread did not start");
    }

    private void RunLoop()
    {
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    public void Stop()
    {
        if (_threadId != 0) PostThreadMessage((uint)_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        Dispose();
    }

    private static IntPtr WndProcRouter(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var self = Instance;
        if (self == null) return DefWindowProc(hWnd, msg, wParam, lParam);

        switch (msg)
        {
            case WM_HOTKEY:
                self.HotKeyPressed?.Invoke(wParam.ToInt32());
                return IntPtr.Zero;
            case TRAY_CALLBACK:
                self.TrayMouseEvent?.Invoke((uint)(lParam.ToInt64() & 0xFFFF));
                return IntPtr.Zero;
            case WM_COMMAND:
                self.MenuItemClicked?.Invoke(wParam.ToInt32() & 0xFFFF);
                return IntPtr.Zero;
            case WM_RELOAD_HOTKEY:
                self.HotkeyReloadRequested?.Invoke();
                return IntPtr.Zero;
            case WM_ACTIVATE_APP:
                self.ShowRequested?.Invoke();
                return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    public static NativeMessageWindow? Instance { get; private set; }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        GC.SuppressFinalize(this);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
