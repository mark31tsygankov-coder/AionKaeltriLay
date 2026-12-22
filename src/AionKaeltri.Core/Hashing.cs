using System.Security.Cryptography;

namespace AionKaeltri.Core;

public static class Hashing
{
    public static async Task<string> Sha256FileAsync(string path, Action<long>? onBytes = null, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var h = SHA256.Create();
        var buf = new byte[1 << 20];
        int n;
        while ((n = await fs.ReadAsync(buf, ct)) > 0)
        {
            h.TransformBlock(buf, 0, n, null, 0);
            onBytes?.Invoke(n);
        }
        h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(h.Hash!).ToLowerInvariant();
    }

    public static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
