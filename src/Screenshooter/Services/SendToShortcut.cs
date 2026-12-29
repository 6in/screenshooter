using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Screenshooter.Services;

/// <summary>エクスプローラーの「送る」への登録。「送る」のフォルダに置いたショートカットが、そのままメニューに出る。</summary>
internal static class SendToShortcut
{
    /// <summary>「送る」のフォルダ。テストで差し替える。</summary>
    internal static string Folder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);

    private static string FilePath => Path.Combine(Folder, "Screenshooter.lnk"); // installer/Screenshooter.iss でも同じ名前を使う

    /// <summary>このアプリが登録されているか。別の場所に置いた Screenshooter の登録は数えない。</summary>
    public static bool IsRegistered
    {
        get
        {
            if (!File.Exists(FilePath)) return false;
            try
            {
                var link = (IShellLink)new ShellLink();
                ((IPersistFile)link).Load(FilePath, 0);
                var target = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                return string.Equals(target.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { return false; }
        }
    }

    public static void Set(bool on)
    {
        if (!on) { File.Delete(FilePath); return; }
        var link = (IShellLink)new ShellLink();
        link.SetPath(Environment.ProcessPath!);
        link.SetDescription("画像を Screenshooter に追加する");
        ((IPersistFile)link).Save(FilePath, true);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    /// <summary>使わないものも、並び順を合わせるために必要。</summary>
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
