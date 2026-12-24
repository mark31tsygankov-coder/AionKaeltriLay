using System.Diagnostics;
using System.Net.Sockets;

namespace AionKaeltri.Core;

public static class ConnectionCheck
{
    /// <summary>Время TCP-подключения в мс (лучшая из двух попыток), null — нет связи.</summary>
    public static async Task<int?> PingAsync(string host, int port, CancellationToken ct = default, int timeoutMs = 3000)
    {
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535) return null;
        int? best = null;
        for (var i = 0; i < 2; i++)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs);
                using var tcp = new TcpClient();
                var sw = Stopwatch.StartNew();
                await tcp.ConnectAsync(host, port, cts.Token);
                var ms = Math.Max(1, (int)sw.ElapsedMilliseconds);
                if (best is null || ms < best) best = ms;
            }
            catch (Exception ex) when (ex is SocketException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                break;
            }
        }
        return best;
    }
}
