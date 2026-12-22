using System.IO.Compression;

namespace AionKaeltri.Core;

public sealed class BuildOptions
{
    public string ClientDir { get; set; } = "";
    public string Version { get; set; } = "";
    public bool Gzip { get; set; }
    /// <summary>Маски путей (например "bin32/config.ini"), для которых ставится Keep.</summary>
    public List<string> Keep { get; set; } = new() { "bin32/config.ini" };
    /// <summary>Минимальная экономия, при которой .gz вообще используется (0.1 = 10%).</summary>
    public double MinGzipGain { get; set; } = 0.10;
}

/// <summary>Строит manifest.json по папке клиента: размеры, SHA-256, опционально .gz рядом с файлами.</summary>
public static class ManifestBuilder
{
    public static async Task<ClientManifest> BuildAsync(BuildOptions o, Action<string>? say = null, CancellationToken ct = default)
    {
        var root = System.IO.Path.GetFullPath(o.ClientDir);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var all = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var set = new HashSet<string>(all, StringComparer.Ordinal);
        var m = new ClientManifest { Version = o.Version, Generated = DateTime.UtcNow };

        foreach (var f in all)
        {
            ct.ThrowIfCancellationRequested();
            var rel = System.IO.Path.GetRelativePath(root, f).Replace('\\', '/');
            // пропускаем наши же .gz-копии и служебные файлы
            if (f.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && set.Contains(f[..^3])) continue;
            if (rel.EndsWith(PathSafety.PartExt) || rel.EndsWith(PathSafety.TmpExt)) continue;

            var fi = new FileInfo(f);
            say?.Invoke($"{rel} ({fi.Length / 1048576.0:F1} МБ)");
            var mf = new ManifestFile
            {
                Path = rel, Size = fi.Length, Sha256 = await Hashing.Sha256FileAsync(f, null, ct),
                Keep = o.Keep.Any(k => string.Equals(k, rel, StringComparison.OrdinalIgnoreCase)),
            };
            var gzPath = f + ".gz";
            if (o.Gzip && fi.Length > 0)
            {
                await using (var fin = File.OpenRead(f))
                await using (var fout = new FileStream(gzPath, FileMode.Create, FileAccess.Write))
                await using (var gz = new GZipStream(fout, CompressionLevel.Optimal))
                    await fin.CopyToAsync(gz, ct);
                var gzLen = new FileInfo(gzPath).Length;
                if (gzLen < fi.Length * (1 - o.MinGzipGain)) { mf.Gz = true; mf.GzSize = gzLen; }
                else File.Delete(gzPath);   // не сжимается (например .pak) — отдаём как есть
            }
            else if (File.Exists(gzPath) && !set.Contains(gzPath)) { /* ничего */ }
            m.Files.Add(mf);
        }
        return m;
    }
}
