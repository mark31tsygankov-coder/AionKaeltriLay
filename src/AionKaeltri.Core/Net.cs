using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace AionKaeltri.Core;

public static class Net
{
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var h = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,   // докачка Range требует сырых байт
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
        };
        var c = new HttpClient(h) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AionKaeltriLauncher", "1.0"));
        return c;
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct, int timeoutSec = 20)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await GetOnceAsync(url, ct, timeoutSec); }
            catch (Exception ex) when (attempt < 3 && !ct.IsCancellationRequested
                && (ex is OperationCanceledException || ex is HttpRequestException { StatusCode: null } || ex is HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError }))
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            }
        }
    }

    private static async Task<string> GetOnceAsync(string url, CancellationToken ct, int timeoutSec)
    {
        PathSafety.EnsureSecureUrl(url);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        using var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(cts.Token);
    }
}

/// <summary>Ограничитель скорости (байт/с). Лимит можно менять на лету.</summary>
public sealed class SpeedLimiter
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private long _bytes, _lastLimit;
    public Func<long> LimitBytesPerSec { get; set; } = () => 0;

    public async Task ThrottleAsync(int n, CancellationToken ct)
    {
        var limit = LimitBytesPerSec();
        if (limit <= 0) { _lastLimit = 0; return; }
        if (limit != _lastLimit) { _sw.Restart(); _bytes = 0; _lastLimit = limit; }
        _bytes += n;
        while (true)
        {
            var delay = _bytes * 1000.0 / limit - _sw.ElapsedMilliseconds;
            if (delay <= 5) break;
            await Task.Delay((int)Math.Min(delay, 250), ct);
        }
        if (_sw.ElapsedMilliseconds > 4000) { _sw.Restart(); _bytes = 0; }
    }
}

/// <summary>Скорость по скользящему окну (3 с).</summary>
public sealed class SpeedMeter
{
    private readonly Queue<(long t, long b)> _s = new();
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private long _total;

    public void Add(long bytes)
    {
        _total += bytes;
        var now = _sw.ElapsedMilliseconds;
        _s.Enqueue((now, _total));
        while (_s.Count > 1 && now - _s.Peek().t > 3000) _s.Dequeue();
    }

    public double BytesPerSecond
    {
        get
        {
            if (_s.Count < 2) return 0;
            var first = _s.Peek(); var last = _s.Last();
            var dt = (last.t - first.t) / 1000.0;
            // если давно нет данных — скорость падает до нуля
            if (_sw.ElapsedMilliseconds - last.t > 2500) return 0;
            return dt <= 0.05 ? 0 : (last.b - first.b) / dt;
        }
    }
}
