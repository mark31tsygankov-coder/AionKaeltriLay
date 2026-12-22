namespace AionKaeltri.Core;

/// <summary>Простой потокобезопасный файловый лог. Ошибки логирования никогда не ломают программу.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _dir;

    public static void Init(string directory)
    {
        _dir = directory;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var f in Directory.GetFiles(directory, "launcher-*.log"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-14)) File.Delete(f);
        }
        catch { /* ignore */ }
    }

    public static void Info(string msg) => Write("INFO ", msg);
    public static void Warn(string msg) => Write("WARN ", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}";
        System.Diagnostics.Debug.WriteLine(line);
        if (_dir == null) return;
        try
        {
            lock (Gate)
                File.AppendAllText(System.IO.Path.Combine(_dir, $"launcher-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine);
        }
        catch { /* ignore */ }
    }
}
