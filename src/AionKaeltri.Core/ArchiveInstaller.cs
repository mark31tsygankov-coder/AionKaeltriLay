using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace AionKaeltri.Core;

/// <summary>Установка клиента из одного ZIP (свой сервер или Google Drive) с докачкой и проверкой SHA-256.</summary>
public static class ArchiveInstaller
{
    public static string DirectUrl(string url)
    {
        var m = Regex.Match(url, @"drive\.google\.com/(?:file/d/|open\?id=|uc\?(?:[^#]*&)?id=)([\w-]{10,})");
        return m.Success ? $"https://drive.usercontent.google.com/download?id={m.Groups[1].Value}&export=download&confirm=t" : url;
    }

    public static async Task InstallAsync(string root, ServerConfig cfg, SpeedLimiter limiter, IProgress<UpdateProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        var part = Path.Combine(root, "client.zip" + PathSafety.PartExt);
        var mark = part + ".sha";
        // недокачанный архив другой версии докачивать нельзя
        if (File.Exists(part) && (!File.Exists(mark) || !Hashing.Eq(File.ReadAllText(mark), cfg.ArchiveSha256))) File.Delete(part);
        File.WriteAllText(mark, cfg.ArchiveSha256);

        long done = File.Exists(part) ? new FileInfo(part).Length : 0;
        var need = cfg.ArchiveSize - done;
        if (ClientUpdater.FreeSpace(root) < need + (64L << 20))
            throw new UpdateException($"Недостаточно места на диске для архива: нужно ещё {need / 1073741824 + 1} ГБ");

        var meter = new SpeedMeter();
        var sw = Stopwatch.StartNew();
        void Report(Phase p, string file, long d, long t)
        {
            if (p == Phase.Downloading && sw.ElapsedMilliseconds < 150) return;
            sw.Restart();
            var speed = meter.BytesPerSecond;
            progress?.Report(new UpdateProgress { Phase = p, CurrentFile = file, FileIndex = 1, FileCount = 1, DoneBytes = d, TotalBytes = t,
                SpeedBps = speed, Eta = speed > 1 && t > d ? TimeSpan.FromSeconds((t - d) / speed) : null });
        }

        var dl = new FileDownloader(limiter) { MaxAttempts = 40 };
        await dl.DownloadAsync(DirectUrl(cfg.ArchiveUrl), part, cfg.ArchiveSize, n =>
        {
            done += n; if (n > 0) meter.Add(n);
            Report(Phase.Downloading, "client.zip", done, cfg.ArchiveSize);
        }, ct);

        Report(Phase.Verifying, "client.zip", 0, 0);
        if (!Hashing.Eq(await Hashing.Sha256FileAsync(part, null, ct), cfg.ArchiveSha256))
        {
            File.Delete(part);
            throw new UpdateException("Архив повреждён (SHA-256 не совпал). Повторите загрузку.");
        }
        await Task.Run(() => Extract(part, root, (f, d, t) => Report(Phase.Unpacking, f, d, t), ct), ct);
        File.Delete(part); File.Delete(mark);
    }

    public static void Extract(string zipPath, string root, Action<string, long, long>? report, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = zip.Entries.Where(e => e.Name != "").ToList();
        // если всё лежит в одной верхней папке (кроме самой bin32) — убираем её
        var prefix = "";
        if (files.Count > 0)
        {
            var top = files[0].FullName.Replace('\\', '/').Split('/')[0] + "/";
            if (!top.Equals("bin32/", StringComparison.OrdinalIgnoreCase) && files.All(e => e.FullName.Replace('\\', '/').StartsWith(top))) prefix = top;
        }
        var total = files.Sum(e => e.Length);
        if (ClientUpdater.FreeSpace(root) < total + (64L << 20))
            throw new UpdateException($"Для распаковки нужно ещё {total / 1073741824 + 1} ГБ свободного места");
        long done = 0;
        foreach (var e in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = e.FullName.Replace('\\', '/')[prefix.Length..];
            var dest = PathSafety.Resolve(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
            done += e.Length;
            report?.Invoke(rel, done, total);
        }
    }
}
