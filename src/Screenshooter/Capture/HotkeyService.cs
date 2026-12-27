using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Screenshooter.Capture;

public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        parts.Add(Key switch
        {
            Key.Snapshot => "PrintScreen",
            >= Key.D0 and <= Key.D9 => ((int)(Key - Key.D0)).ToString(),
            _ => Key.ToString(),
        });
        return string.Join("+", parts);
    }

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var mods = ModifierKeys.None;
        Key? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": mods |= ModifierKeys.Control; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "win": mods |= ModifierKeys.Windows; break;
                case "printscreen": key = Key.Snapshot; break;
                default:
                    if (part.Length == 1 && char.IsAsciiDigit(part[0])) key = Key.D0 + (part[0] - '0');
                    else if (Enum.TryParse<Key>(part, true, out var k)) key = k;
                    else return false;
                    break;
            }
        }
        if (key is null or Key.None) return false;
        hotkey = new Hotkey(mods, key.Value);
        return true;
    }

    /// <summary>通常の入力を奪わないか（文字キー単独などは不可）。Win+L は Windows が必ず処理するので使えない。</summary>
    public bool IsUsable =>
        this != new Hotkey(ModifierKeys.Windows, Key.L) &&
        (Key is Key.Snapshot or (>= Key.F1 and <= Key.F24)
        || (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0);

    /// <summary>Win キーの組み合わせは Windows が使用中のことが多く、通常の登録ではなくフックで受け取る。</summary>
    public bool NeedsHook => Modifiers.HasFlag(ModifierKeys.Windows);
}

/// <summary>アプリが前面になくても効くホットキー。</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private volatile Dictionary<Hotkey, Action> _hooked = [];
    private KeyboardHook? _hook;

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("ScreenshooterHotkeys") { WindowStyle = 0, Width = 0, Height = 0 });
        _source.AddHook(WndProc);
    }

    public bool Register(int id, Hotkey hotkey, Action action)
    {
        if (hotkey.NeedsHook)
        {
            _hooked = new Dictionary<Hotkey, Action>(_hooked) { [hotkey] = action };
            _hook ??= new KeyboardHook(OnHooked);
            return _hook.IsActive;
        }

        const uint noRepeat = 0x4000; // 修飾キーの値は ModifierKeys と Win32 で同じ
        if (!NativeMethods.RegisterHotKey(_source.Handle, id, (uint)hotkey.Modifiers | noRepeat, (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key)))
            return false;
        _actions[id] = action;
        return true;
    }

    public void Clear()
    {
        foreach (var id in _actions.Keys) NativeMethods.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
        _hook?.Dispose();
        _hook = null;
        _hooked = [];
    }

    private bool OnHooked(Hotkey pressed)
    {
        if (!_hooked.TryGetValue(pressed, out var action)) return false;
        _dispatcher.BeginInvoke(action);
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    /// <summary>Windows の「PrintScreen キーで画面キャプチャを開く」が明示的に無効になっているか。</summary>
    public static bool IsSnippingToolKeyDisabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        return key?.GetValue("PrintScreenKeyForSnippingEnabled") is 0;
    }

    public void Dispose()
    {
        Clear();
        _source.Dispose();
    }
}
