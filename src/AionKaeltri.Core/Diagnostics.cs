using System.IO.Compression;

namespace AionKaeltri.Core;

public static class Diagnostics
{
    /// <summary>ZIP с логами и настройками лаунчера для поддержки.</summary>
    public static string CreateReport(string destDir)
    {
        Directory.CreateDirectory(destDir);
        var path = Path.Combine(destDir, $"AionKaeltri-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var files = new List<string> { Path.Combine(AppPaths.DataDir, "settings.json"), Path.Combine(AppPaths.CacheDir, "config.json") };
        if (Directory.Exists(AppPaths.LogDir)) files.AddRange(Directory.GetFiles(AppPaths.LogDir, "*.log"));
        foreach (var f in files.Where(File.Exists))
        {
            using var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var dst = zip.CreateEntry(Path.GetFileName(f)).Open();
            src.CopyTo(dst);
        }
        return path;
    }
}
