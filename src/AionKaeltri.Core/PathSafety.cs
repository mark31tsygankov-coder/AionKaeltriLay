namespace AionKaeltri.Core;

public static class PathSafety
{
    public const string PartExt = ".akpart";   // недокачанный файл (докачивается)
    public const string TmpExt = ".aktmp";     // временный распакованный файл

    /// <summary>Превращает относительный путь из манифеста в абсолютный внутри корня. Выбрасывает исключение при попытке выйти за корень.</summary>
    public static string Resolve(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) throw new InvalidDataException("Пустой путь в манифесте");
        var rel = relative.Replace('\\', '/');
        if (rel.StartsWith('/')) throw new InvalidDataException($"Недопустимый путь в манифесте: {relative}");
        if (rel.Contains(':') || System.IO.Path.IsPathRooted(rel))
            throw new InvalidDataException($"Недопустимый путь в манифесте: {relative}");
        foreach (var seg in rel.Split('/'))
            if (seg == ".." || seg.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException($"Недопустимый путь в манифесте: {relative}");
        var fullRoot = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)
                       + System.IO.Path.DirectorySeparatorChar;
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(fullRoot, rel.Replace('/', System.IO.Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException($"Путь выходит за пределы папки игры: {relative}");
        return full;
    }

    /// <summary>Разрешены только https (и http для localhost — для тестов).</summary>
    public static void EnsureSecureUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) throw new InvalidDataException($"Некорректный URL: {url}");
        if (u.Scheme == Uri.UriSchemeHttps) return;
        if (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback) return;
        throw new InvalidDataException($"Небезопасный адрес (нужен HTTPS): {url}");
    }

    public static string CombineUrl(string baseUrl, string relativePath)
    {
        var segs = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString);
        return baseUrl.TrimEnd('/') + "/" + string.Join("/", segs);
    }
}
