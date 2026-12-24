namespace AionKaeltri.Core;

/// <summary>Получение конфигурации, манифеста и новостей с сервера лаунчера, с офлайн-кэшем.</summary>
public sealed class ApiClient
{
    private readonly string _base;
    public ApiClient(string apiBaseUrl) => _base = apiBaseUrl.TrimEnd('/') + "/";

    private static string CachePath(string name) => System.IO.Path.Combine(AppPaths.CacheDir, name);

    private static void WriteCache(string name, string json)
    {
        try { Directory.CreateDirectory(AppPaths.CacheDir); File.WriteAllText(CachePath(name), json); } catch { }
    }
    private static string? ReadCache(string name)
    {
        try { return File.Exists(CachePath(name)) ? File.ReadAllText(CachePath(name)) : null; } catch { return null; }
    }

    /// <returns>Конфигурация и признак того, что она взята из кэша (сервер недоступен).</returns>
    public async Task<(ServerConfig cfg, bool offline)> GetConfigAsync(CancellationToken ct)
    {
        try
        {
            var json = await Net.GetStringAsync(_base + "launcher.php", ct);
            var cfg = Json.Parse<ServerConfig>(json) ?? throw new InvalidDataException("Пустая конфигурация");
            Validate(cfg);
            WriteCache("config.json", json);
            return (cfg, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"Конфигурация с сервера недоступна: {ex.Message}");
            var c = ReadCache("config.json");
            if (c != null && Json.Parse<ServerConfig>(c) is { } cached) return (cached, true);
            throw new IOException("Не удаётся связаться с сервером лаунчера. Проверьте подключение к интернету.", ex);
        }
    }

    private static void Validate(ServerConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.ArchiveUrl))
        {
            PathSafety.EnsureSecureUrl(cfg.ArchiveUrl);
            if (cfg.ArchiveSha256.Length != 64 || cfg.ArchiveSize <= 0 || cfg.ClientVersion == "")
                throw new InvalidDataException("Для архива нужны версия, размер и SHA-256");
            return;
        }
        if (string.IsNullOrWhiteSpace(cfg.ManifestUrl) || string.IsNullOrWhiteSpace(cfg.FilesBaseUrl))
            throw new InvalidDataException("В конфигурации сервера не указан manifestUrl/filesBaseUrl");
        PathSafety.EnsureSecureUrl(cfg.ManifestUrl);
        PathSafety.EnsureSecureUrl(cfg.FilesBaseUrl);
    }

    public async Task<ClientManifest> GetManifestAsync(ServerConfig cfg, CancellationToken ct, bool allowCache)
    {
        try
        {
            var json = await Net.GetStringAsync(cfg.ManifestUrl, ct, 60);
            var m = Json.Parse<ClientManifest>(json) ?? throw new InvalidDataException("Пустой манифест");
            if (m.Files.Count == 0) throw new InvalidDataException("Манифест не содержит файлов");
            WriteCache("manifest.json", json);
            return m;
        }
        catch (Exception ex) when (allowCache && (ex is not OperationCanceledException || !ct.IsCancellationRequested))
        {
            var c = ReadCache("manifest.json");
            if (c != null && Json.Parse<ClientManifest>(c) is { } cached) { Log.Warn("Используется кэш манифеста"); return cached; }
            throw;
        }
    }

    public async Task<List<NewsItem>> GetNewsAsync(CancellationToken ct, string? newsUrl = null)
    {
        try
        {
            var json = await Net.GetStringAsync(string.IsNullOrWhiteSpace(newsUrl) ? _base + "news.php" : newsUrl, ct);
            var list = Json.Parse<List<NewsItem>>(json) ?? new();
            WriteCache("news.json", json);
            return list;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"Новости недоступны: {ex.Message}");
            var c = ReadCache("news.json");
            return c != null ? Json.Parse<List<NewsItem>>(c) ?? new() : new();
        }
    }
}
