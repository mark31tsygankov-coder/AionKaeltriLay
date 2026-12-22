using System.Diagnostics;

namespace AionKaeltri.Core;

public enum Phase { Idle, Scanning, Downloading, Unpacking, Verifying, Finalizing, Done }
public enum ScanMode { Quick, Full }

public sealed class UpdateProgress
{
    public Phase Phase { get; init; }
    public string CurrentFile { get; init; } = "";
    public int FileIndex { get; init; }
    public int FileCount { get; init; }
    public long DoneBytes { get; init; }
    public long TotalBytes { get; init; }
    public double SpeedBps { get; init; }
    public TimeSpan? Eta { get; init; }
    public double Fraction => TotalBytes <= 0 ? 0 : Math.Clamp((double)DoneBytes / TotalBytes, 0, 1);
}

public sealed class UpdatePlan
{
    public List<ManifestFile> ToDownload { get; } = new();
    public List<string> Reasons { get; } = new();
    public long DownloadBytes => ToDownload.Sum(f => f.DownloadSize);
    public bool IsEmpty => ToDownload.Count == 0;
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Сверка клиента с манифестом, скачивание только изменённых файлов, ремонт, докачка.</summary>
public sealed class ClientUpdater
{
    private sealed class StateEntry { public long Size { get; set; } public long MTimeTicks { get; set; } public string Sha256 { get; set; } = ""; }

    private readonly string _root;
    private readonly string _stateDir;
    private readonly string _stateFile;
    private Dictionary<string, StateEntry> _state = new(StringComparer.OrdinalIgnoreCase);

    public SpeedLimiter Limiter { get; } = new();
    public IProgress<UpdateProgress>? Progress { get; set; }

    public ClientUpdater(string installDir)
    {
        _root = System.IO.Path.GetFullPath(installDir);
        _stateDir = System.IO.Path.Combine(_root, ".launcher");
        _stateFile = System.IO.Path.Combine(_stateDir, "state.json");
        LoadState();
    }

    // ---------- состояние проверенных файлов ----------
    private void LoadState()
    {
        try
        {
            if (File.Exists(_stateFile))
                _state = Json.Parse<Dictionary<string, StateEntry>>(File.ReadAllText(_stateFile)) ?? new();
            _state = new Dictionary<string, StateEntry>(_state, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { Log.Warn($"state.json повреждён, будет создан заново: {ex.Message}"); _state = new(StringComparer.OrdinalIgnoreCase); }
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(_stateDir);
            var tmp = _stateFile + ".tmp";
            File.WriteAllText(tmp, Json.Stringify(_state));
            File.Move(tmp, _stateFile, true);
        }
        catch (Exception ex) { Log.Warn($"Не удалось сохранить state.json: {ex.Message}"); }
    }

    private void Remember(ManifestFile f, string full)
    {
        var fi = new FileInfo(full);
        _state[f.Path] = new StateEntry { Size = fi.Length, MTimeTicks = fi.LastWriteTimeUtc.Ticks, Sha256 = f.Sha256 };
    }

    public void SaveInstalledVersion(string version)
    {
        try { Directory.CreateDirectory(_stateDir); File.WriteAllText(System.IO.Path.Combine(_stateDir, "version.txt"), version); }
        catch { /* не критично */ }
    }

    public static string? ReadInstalledVersion(string installDir)
    {
        try { var p = System.IO.Path.Combine(installDir, ".launcher", "version.txt"); return File.Exists(p) ? File.ReadAllText(p).Trim() : null; }
        catch { return null; }
    }

    // ---------- проверка ----------
    public async Task<UpdatePlan> ScanAsync(ClientManifest m, ScanMode mode, CancellationToken ct)
    {
        var plan = new UpdatePlan();
        var files = m.Files;
        long totalBytes = mode == ScanMode.Full ? files.Sum(f => f.Size) : 0, hashed = 0;
        var meter = new SpeedMeter();
        var lastReport = Stopwatch.StartNew();

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var f = files[i];
            var full = PathSafety.Resolve(_root, f.Path);
            Report(Phase.Scanning, f.Path, i + 1, files.Count, hashed, totalBytes, meter, force: lastReport.ElapsedMilliseconds > 100, lastReport);

            if (!File.Exists(full)) { plan.ToDownload.Add(f); plan.Reasons.Add($"нет файла: {f.Path}"); continue; }
            if (f.Keep) continue;
            var fi = new FileInfo(full);
            if (fi.Length != f.Size) { plan.ToDownload.Add(f); plan.Reasons.Add($"размер: {f.Path}"); continue; }

            if (mode == ScanMode.Quick && _state.TryGetValue(f.Path, out var st)
                && st.Size == fi.Length && st.MTimeTicks == fi.LastWriteTimeUtc.Ticks && Hashing.Eq(st.Sha256, f.Sha256))
                continue;

            var h = await Hashing.Sha256FileAsync(full, n => { hashed += n; meter.Add(n); Report(Phase.Scanning, f.Path, i + 1, files.Count, hashed, totalBytes, meter, false, lastReport); }, ct);
            if (Hashing.Eq(h, f.Sha256)) Remember(f, full);
            else { plan.ToDownload.Add(f); plan.Reasons.Add($"повреждён: {f.Path}"); _state.Remove(f.Path); }
        }
        SaveState();
        Log.Info($"Проверка завершена ({mode}): к загрузке {plan.ToDownload.Count} из {files.Count} файлов, {plan.DownloadBytes} байт");
        return plan;
    }

    private void Report(Phase ph, string file, int idx, int cnt, long done, long total, SpeedMeter meter, bool force, Stopwatch sw)
    {
        if (Progress == null) return;
        if (!force && sw.ElapsedMilliseconds < 100) return;
        sw.Restart();
        var speed = meter.BytesPerSecond;
        TimeSpan? eta = speed > 1 && total > done ? TimeSpan.FromSeconds((total - done) / speed) : null;
        Progress.Report(new UpdateProgress { Phase = ph, CurrentFile = file, FileIndex = idx, FileCount = cnt, DoneBytes = done, TotalBytes = total, SpeedBps = speed, Eta = eta });
    }

    /// <summary>Свободное место на диске, где лежит папка установки.</summary>
    public static long FreeSpace(string dir)
    {
        var full = System.IO.Path.GetFullPath(dir);
        var root = System.IO.Path.GetPathRoot(full)!;
        return new DriveInfo(root).AvailableFreeSpace;
    }

    // ---------- применение ----------
    public async Task ApplyAsync(UpdatePlan plan, ServerConfig cfg, CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        if (plan.IsEmpty) { Report(Phase.Done, "", 0, 0, 0, 0, new SpeedMeter(), true, new Stopwatch()); return; }

        // уже лежащие докачиваемые части
        long already = 0;
        foreach (var f in plan.ToDownload)
        {
            var part = PathSafety.Resolve(_root, f.Path) + PathSafety.PartExt;
            if (File.Exists(part)) already += Math.Min(new FileInfo(part).Length, f.DownloadSize);
        }
        var total = plan.DownloadBytes;
        var need = total - already + plan.ToDownload.Max(f => f.Size) + (64L << 20);   // запас под распаковку/замену
        var free = FreeSpace(_root);
        if (free < need)
            throw new UpdateException($"Недостаточно места на диске: нужно ещё около {need / 1048576} МБ, свободно {free / 1048576} МБ");

        long done = already;
        var meter = new SpeedMeter();
        var sw = Stopwatch.StartNew();
        var count = plan.ToDownload.Count;
        var downloader = new FileDownloader(Limiter);
        var idx = 0;

        foreach (var f in plan.ToDownload)
        {
            ct.ThrowIfCancellationRequested();
            idx++;
            var dest = PathSafety.Resolve(_root, f.Path);
            var part = dest + PathSafety.PartExt;
            var url = PathSafety.CombineUrl(cfg.FilesBaseUrl, f.Path) + (f.Gz ? ".gz" : "");
            Log.Info($"Загрузка {f.Path} ({f.DownloadSize} байт){(f.Gz ? " gzip" : "")}");

            for (var attempt = 1; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var curIdx = idx;
                    await downloader.DownloadAsync(url, part, f.DownloadSize, n =>
                    {
                        done += n; if (n > 0) meter.Add(n);
                        Report(Phase.Downloading, f.Path, curIdx, count, done, total, meter, false, sw);
                    }, ct);

                    string actual;
                    string toMove;
                    if (f.Gz)
                    {
                        Report(Phase.Unpacking, f.Path, idx, count, done, total, meter, true, sw);
                        var tmp = dest + PathSafety.TmpExt;
                        actual = await FileDownloader.GunzipWithHashAsync(part, tmp, ct);
                        toMove = tmp;
                    }
                    else
                    {
                        Report(Phase.Verifying, f.Path, idx, count, done, total, meter, true, sw);
                        actual = await Hashing.Sha256FileAsync(part, null, ct);
                        toMove = part;
                    }

                    if (!Hashing.Eq(actual, f.Sha256))
                    {
                        // повреждённая загрузка: удаляем и пробуем заново с нуля
                        done -= SafeLen(part); SafeDelete(part); SafeDelete(dest + PathSafety.TmpExt);
                        throw new InvalidDataException($"Контрольная сумма {f.Path} не совпала");
                    }

                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
                    try { File.Move(toMove, dest, true); }
                    catch (IOException ex) { throw new UpdateException($"Не удалось записать {f.Path}. Закройте игру и антивирусные проверки файла и повторите.", ex); }
                    if (f.Gz) SafeDelete(part);
                    Remember(f, dest);
                    break;
                }
                catch (InvalidDataException ex) when (attempt < 3)
                {
                    Log.Warn($"{ex.Message}; повтор {attempt}/3");
                }
                catch (InvalidDataException ex)
                {
                    throw new UpdateException($"Файл {f.Path} повреждён на сервере или при передаче (SHA-256 не совпал).", ex);
                }
            }
            SaveState();
        }
        Report(Phase.Done, "", count, count, total, total, meter, true, sw);
    }

    private static long SafeLen(string p) { try { return File.Exists(p) ? new FileInfo(p).Length : 0; } catch { return 0; } }
    private static void SafeDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

    /// <summary>Удаляет временные файлы лаунчера (.akpart/.aktmp) из папки игры. Возвращает освобождённые байты.</summary>
    public static long CleanTemp(string installDir)
    {
        long freed = 0;
        if (!Directory.Exists(installDir)) return 0;
        foreach (var ext in new[] { "*" + PathSafety.PartExt, "*" + PathSafety.TmpExt })
            foreach (var f in Directory.EnumerateFiles(installDir, ext, SearchOption.AllDirectories))
                try { freed += new FileInfo(f).Length; File.Delete(f); } catch { }
        return freed;
    }
}
