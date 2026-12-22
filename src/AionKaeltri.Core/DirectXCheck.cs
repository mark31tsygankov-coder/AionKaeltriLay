namespace AionKaeltri.Core;

/// <summary>XRenderD3D9.dll клиента импортирует d3dx9_38.dll (проверено по бинарнику) —
/// на чистой Windows 10/11 её нет, нужен DirectX End-User Runtime.</summary>
public static class DirectXCheck
{
    public const string RequiredDll = "d3dx9_38.dll";

    public static bool IsInstalled()
    {
        if (!OperatingSystem.IsWindows()) return true;
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // 32-битный клиент на x64 Windows берёт библиотеку из SysWOW64
        var dir = Environment.Is64BitOperatingSystem ? "SysWOW64" : "System32";
        return File.Exists(System.IO.Path.Combine(win, dir, RequiredDll));
    }
}
