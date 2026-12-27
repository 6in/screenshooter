using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Screenshooter.Capture;

/// <summary>
/// キー入力を Windows より先に受け取る。Win+Shift+S のように、Windows が使用中で登録できないキーのために使う。
/// 入力は指定のキーかどうかの判定だけに使い、記録しない。
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const byte VK_UNASSIGNED = 0xE8;

    private readonly Func<Hotkey, bool> _filter;
    private readonly HookProc _proc; // GC に回収されないよう保持する
    private readonly HashSet<int> _swallowed = [];
    private readonly Thread _thread;
    private uint _threadId;
    private IntPtr _hook;

    public bool IsActive => _hook != IntPtr.Zero;

    /// <param name="filter">押されたキーを受け取り、ほかへ渡さない場合に true を返す。専用スレッドから呼ばれ、すぐに戻る必要がある。</param>
    public KeyboardHook(Func<Hotkey, bool> filter)
    {
        _filter = filter;
        _proc = OnKey;
        // 画面の処理が重いときにキー入力全体を遅らせないよう、専用のスレッドで受け取る
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // メッセージの受け口を作ってから準備完了とする
            ready.Set();
            if (_hook == IntPtr.Zero) return;
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(_hook);
        })
        { IsBackground = true, Name = "KeyboardHook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait();
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(lParam);
            switch ((int)wParam)
            {
                case WM_KEYDOWN or WM_SYSKEYDOWN:
                    if (_swallowed.Contains(vk)) return 1; // 押しっぱなしの繰り返し
                    if (!IsModifier(vk) && vk != VK_UNASSIGNED && _filter(new Hotkey(CurrentModifiers(), KeyInterop.KeyFromVirtualKey(vk))))
                    {
                        _swallowed.Add(vk);
                        // Win キーが単独で押されたとみなされてスタートメニューが開くのを防ぐ
                        keybd_event(VK_UNASSIGNED, 0, 0, UIntPtr.Zero);
                        keybd_event(VK_UNASSIGNED, 0, 2, UIntPtr.Zero);
                        return 1;
                    }
                    break;
                case WM_KEYUP or WM_SYSKEYUP:
                    if (_swallowed.Remove(vk)) return 1;
                    break;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static bool IsModifier(int vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xA5);

    private static ModifierKeys CurrentModifiers()
    {
        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        var m = ModifierKeys.None;
        if (Down(VK_CONTROL)) m |= ModifierKeys.Control;
        if (Down(VK_SHIFT)) m |= ModifierKeys.Shift;
        if (Down(VK_MENU)) m |= ModifierKeys.Alt;
        if (Down(VK_LWIN) || Down(VK_RWIN)) m |= ModifierKeys.Windows;
        return m;
    }

    public void Dispose()
    {
        if (_thread.IsAlive) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
        _hook = IntPtr.Zero;
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
