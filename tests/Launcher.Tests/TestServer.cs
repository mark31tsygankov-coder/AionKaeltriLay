using System.Collections.Concurrent;
using System.Net;

namespace AionKaeltri.Tests;

/// <summary>Minimal static server with HTTP Range support, used to exercise the real downloader.</summary>
public sealed class TestServer : IDisposable
{
    private readonly HttpListener _l = new();
    private readonly CancellationTokenSource _cts = new();
    public int Port { get; }
    public string SandboxRoot { get; }
    public Dictionary<string, string> ExtraRoutes { get; } = new();      // url prefix -> local dir
    public Func<string, string>? ManifestTransform { get; set; }
    public string? ManifestOverride { get; set; }
    public ConcurrentDictionary<string, int> Hits { get; } = new();
    public ConcurrentQueue<(string path, string? range)> Requests { get; } = new();
    public ConcurrentDictionary<string, long> DropOnceAfter { get; } = new();
    public ConcurrentDictionary<string, bool> Corrupt { get; } = new();

    public TestServer(string sandboxRoot, int port)
    {
        SandboxRoot = sandboxRoot; Port = port;
        _l.Prefixes.Add($"http://127.0.0.1:{port}/");
        _l.Start();
        _ = Task.Run(Loop);
    }

    public int FileHits(string prefix = "/files/client/") => Hits.Where(k => k.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(k => k.Value);
    public void ResetCounters() { Hits.Clear(); while (Requests.TryDequeue(out _)) { } }

    private async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _l.GetContextAsync(); } catch { return; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private async Task Handle(HttpListenerContext ctx)
    {
        try
        {
            var path = Uri.UnescapeDataString(ctx.Request.Url!.AbsolutePath);
            Hits.AddOrUpdate(path, 1, (_, v) => v + 1);
            Requests.Enqueue((path, ctx.Request.Headers["Range"]));

            if (path == "/api/manifest.php")
            {
                var json = ManifestOverride ?? File.ReadAllText(Path.Combine(SandboxRoot, "data", "manifest.json"));
                if (ManifestTransform != null) json = ManifestTransform(json);
                var b = System.Text.Encoding.UTF8.GetBytes(json);
                ctx.Response.ContentType = "application/json";
                ctx.Response.OutputStream.Write(b); ctx.Response.Close(); return;
            }
            if (path == "/api/news.php")
            {
                var b = System.Text.Encoding.UTF8.GetBytes("{\"items\":[{\"id\":\"1\",\"title\":\"Открытие\",\"summary\":\"Тест\",\"image\":\"\",\"date\":\"2026-12-20\",\"url\":\"https://example.com/n/1\"}]}");
                ctx.Response.ContentType = "application/json";
                ctx.Response.OutputStream.Write(b); ctx.Response.Close(); return;
            }

            string? local = null;
            foreach (var (prefix, dir) in ExtraRoutes)
                if (path.StartsWith(prefix, StringComparison.Ordinal)) local = Path.Combine(dir, path[prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
            if (local == null && path.StartsWith("/files/", StringComparison.Ordinal))
                local = Path.Combine(SandboxRoot, "public", path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (local == null || !File.Exists(local)) { ctx.Response.StatusCode = 404; ctx.Response.Close(); return; }

            var data = new FileInfo(local);
            long start = 0, end = data.Length - 1;
            var range = ctx.Request.Headers["Range"];
            if (range != null && range.StartsWith("bytes="))
            {
                var parts = range[6..].Split('-');
                start = long.Parse(parts[0]);
                if (parts.Length > 1 && parts[1].Length > 0) end = long.Parse(parts[1]);
                if (start >= data.Length) { ctx.Response.StatusCode = 416; ctx.Response.Close(); return; }
                ctx.Response.StatusCode = 206;
                ctx.Response.AddHeader("Content-Range", $"bytes {start}-{end}/{data.Length}");
            }
            var length = end - start + 1;
            ctx.Response.ContentLength64 = length;
            ctx.Response.ContentType = "application/octet-stream";

            long dropAfter = -1;
            if (DropOnceAfter.TryRemove(path, out var da)) dropAfter = da;
            var corrupt = Corrupt.ContainsKey(path);

            await using var fs = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[64 * 1024];
            long sent = 0;
            while (sent < length)
            {
                var n = await fs.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, length - sent)));
                if (n <= 0) break;
                if (corrupt && sent == 0) buf[0] ^= 0xFF;
                if (dropAfter >= 0 && sent + n > dropAfter)
                {
                    var part = (int)Math.Max(0, dropAfter - sent);
                    await ctx.Response.OutputStream.WriteAsync(buf.AsMemory(0, part));
                    await ctx.Response.OutputStream.FlushAsync();
                    ctx.Response.Abort();
                    return;
                }
                await ctx.Response.OutputStream.WriteAsync(buf.AsMemory(0, n));
                sent += n;
            }
            ctx.Response.Close();
        }
        catch { try { ctx.Response.Abort(); } catch { } }
    }

    public void Dispose() { _cts.Cancel(); try { _l.Stop(); _l.Close(); } catch { } }
}
