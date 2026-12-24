using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace AionKaeltri.Core;

/// <summary>Скачивание одного файла: докачка (Range), повторы, таймаут на чтение, лимит скорости.</summary>
public sealed class FileDownloader
{
    private readonly SpeedLimiter _limiter;
    public int MaxAttempts { get; set; } = 5;
    public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public Func<int, TimeSpan> Backoff { get; set; } = a => TimeSpan.FromSeconds(Math.Min(2 * a, 10));

    public FileDownloader(SpeedLimiter limiter) => _limiter = limiter;

    /// <param name="onBytes">Приращение скачанных байт (может быть отрицательным, если докачка невозможна и файл начат заново).</param>
    public async Task DownloadAsync(string url, string partPath, long expectedLength, Action<long> onBytes, CancellationToken ct)
    {
        PathSafety.EnsureSecureUrl(url);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(partPath)!);
        Exception? last = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadOnceAsync(url, partPath, expectedLength, onBytes, ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
            {
                last = ex;
                Log.Warn($"Загрузка {url}: попытка {attempt}/{MaxAttempts} не удалась: {ex.Message}");
                if (ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Forbidden }) break;
                if (attempt < MaxAttempts) await Task.Delay(Backoff(attempt), ct);
            }
        }
        throw new IOException($"Не удалось скачать {url}: {last?.Message}", last);
    }

    private async Task DownloadOnceAsync(string url, string part, long expected, Action<long> onBytes, CancellationToken ct)
    {
        long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (expected > 0 && existing > expected) { File.Delete(part); onBytes(-existing); existing = 0; }
        if (expected > 0 && existing == expected) return;   // уже докачан

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0) req.Headers.Range = new RangeHeaderValue(existing, null);
        using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // кусок не совпадает с файлом на сервере — начинаем заново
            File.Delete(part); onBytes(-existing);
            throw new IOException("Сервер отклонил докачку (416), файл будет скачан заново");
        }
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentType?.MediaType == "text/html")
            throw new IOException("Вместо файла пришла веб-страница. Проверьте доступ по ссылке или лимит скачиваний Google Drive.");

        FileMode mode;
        if (existing > 0 && resp.StatusCode == HttpStatusCode.PartialContent) mode = FileMode.Append;
        else
        {
            if (existing > 0) onBytes(-existing);       // сервер не поддерживает Range
            mode = FileMode.Create;
        }

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(part, mode, FileAccess.Write, FileShare.None, 1 << 16, true);
        var buf = new byte[1 << 16];
        while (true)
        {
            int n;
            using (var rcts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                rcts.CancelAfter(ReadTimeout);
                try { n = await src.ReadAsync(buf, rcts.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                { throw new TimeoutException("Сервер не отвечает (таймаут чтения)"); }
            }
            if (n == 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            onBytes(n);
            await _limiter.ThrottleAsync(n, ct);
        }
        await dst.FlushAsync(ct);
        if (expected > 0 && dst.Length != expected)
            throw new IOException($"Размер файла {dst.Length} не совпадает с ожидаемым {expected} (соединение оборвано)");
    }

    /// <summary>Распаковывает .gz в outPath и возвращает SHA-256 распакованного содержимого.</summary>
    public static async Task<string> GunzipWithHashAsync(string gzPath, string outPath, CancellationToken ct)
    {
        await using var fin = new FileStream(gzPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        await using var gz = new GZipStream(fin, CompressionMode.Decompress);
        await using var fout = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
        using var h = SHA256.Create();
        var buf = new byte[1 << 20]; int n;
        while ((n = await gz.ReadAsync(buf, ct)) > 0)
        {
            h.TransformBlock(buf, 0, n, null, 0);
            await fout.WriteAsync(buf.AsMemory(0, n), ct);
        }
        h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(h.Hash!).ToLowerInvariant();
    }
}
