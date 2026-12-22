namespace AionKaeltri.Core;

public sealed class LauncherSettings
{
    public string InstallDir { get; set; } = "";
    /// <summary>Папка, выбранная для установки, пока установка не завершена (чтобы продолжить после сбоя).</summary>
    public string PendingInstallDir { get; set; } = "";
    public string Language { get; set; } = "ru";
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Ограничение скорости в КБ/с, 0 — без ограничения.</summary>
    public int SpeedLimitKBps { get; set; }

    private static string FilePath => System.IO.Path.Combine(AppPaths.DataDir, "settings.json");

    public static LauncherSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return Json.Parse<LauncherSettings>(File.ReadAllText(FilePath)) ?? new LauncherSettings();
        }
        catch (Exception ex) { Log.Error("Не удалось прочитать настройки", ex); }
        return new LauncherSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Json.Stringify(this));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Error("Не удалось сохранить настройки", ex); }
    }
}

public static class AppPaths
{
    /// <summary>Переопределяется в тестах.</summary>
    public static string DataDir { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AionKaeltri");
    public static string LogDir => System.IO.Path.Combine(DataDir, "logs");
    public static string CacheDir => System.IO.Path.Combine(DataDir, "cache");
}
