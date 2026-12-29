using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Screenshooter.Services;

/// <summary>エクスプローラーの「プログラムから開く」への登録。候補に加えるだけで、既定のアプリは変えない。</summary>
internal static class OpenWithEntry
{
    // installer/Screenshooter.iss でも、同じ名前と拡張子を使う
    private const string ProgId = "Screenshooter.Image";
    internal static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];

    /// <summary>登録先（HKEY_CURRENT_USER の下）。テストで差し替える。</summary>
    internal static string Root { get; set; } = @"Software\Classes";

    private static string Command => $"\"{Environment.ProcessPath}\" \"%1\"";

    /// <summary>このアプリが登録されているか。別の場所に置いた Screenshooter の登録は数えない。</summary>
    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{Root}\{ProgId}\shell\open\command");
            return string.Equals(key?.GetValue(null) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        if (on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey($@"{Root}\{ProgId}"))
            {
                key.SetValue(null, "画像");
                using var icon = key.CreateSubKey("DefaultIcon");
                icon.SetValue(null, $"\"{Environment.ProcessPath}\",0");
                using var command = key.CreateSubKey(@"shell\open\command");
                command.SetValue(null, Command);
            }
            foreach (var x in Extensions)
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"{Root}\{x}\OpenWithProgids");
                key.SetValue(ProgId, "");
            }
        }
        else
        {
            foreach (var x in Extensions)
            {
                using var key = Registry.CurrentUser.OpenSubKey($@"{Root}\{x}\OpenWithProgids", true);
                key?.DeleteValue(ProgId, false);
            }
            Registry.CurrentUser.DeleteSubKeyTree($@"{Root}\{ProgId}", false);
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED: エクスプローラーに読み直させる
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int e, uint flags, IntPtr item1, IntPtr item2);
}
