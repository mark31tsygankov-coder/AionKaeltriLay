using System.Text.Json;
using System.Text.Json.Serialization;

namespace AionKaeltri.Core;

/// <summary>Один файл клиента в manifest.json.</summary>
public sealed class ManifestFile
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    /// <summary>Файл лежит на сервере как path + ".gz" и распаковывается лаунчером.</summary>
    public bool Gz { get; set; }
    public long GzSize { get; set; }
    /// <summary>Не перезаписывать, если файл уже есть (пользовательские/локально изменяемые файлы).</summary>
    public bool Keep { get; set; }

    [JsonIgnore] public long DownloadSize => Gz ? GzSize : Size;
}

public sealed class ClientManifest
{
    public string Version { get; set; } = "";
    public DateTime Generated { get; set; }
    public List<ManifestFile> Files { get; set; } = new();
}

public sealed class GameInfo
{
    public string Ip { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 2106;
    /// <summary>Остальные аргументы AION.bin (из Aion.bat: -cc:7 -ingameshop -noweb -nowebshop).</summary>
    public string Args { get; set; } = "-cc:7 -ingameshop -noweb -nowebshop";
}

public sealed class LauncherUpdateInfo
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool Mandatory { get; set; }
}

public sealed class RedistInfo
{
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
}

public sealed class LinksInfo
{
    public string Site { get; set; } = "";
    public string Discord { get; set; } = "";
}

public sealed class ChangelogItem
{
    public string Version { get; set; } = "";
    public string Date { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>Ответ api/launcher.php — единая конфигурация лаунчера с сервера.</summary>
public sealed class ServerConfig
{
    public string ClientVersion { get; set; } = "";
    /// <summary>Обязательное обновление: игра не запускается без актуального клиента, автообновление нельзя отключить.</summary>
    public bool Mandatory { get; set; }
    public GameInfo Game { get; set; } = new();
    public string ManifestUrl { get; set; } = "";
    public string FilesBaseUrl { get; set; } = "";
    /// <summary>Режим «один ZIP по ссылке» (например, Google Drive). Если задан, манифест не нужен.</summary>
    public string ArchiveUrl { get; set; } = "";
    public string ArchiveSha256 { get; set; } = "";
    public long ArchiveSize { get; set; }
    /// <summary>Старт сервера (ISO 8601). До него кнопка «Играть» показывает обратный отсчёт.</summary>
    public string LaunchAt { get; set; } = "";
    public LauncherUpdateInfo Launcher { get; set; } = new();
    public LinksInfo Links { get; set; } = new();
    /// <summary>Необязательные правки config.ini: секция -> ключ -> значение.</summary>
    public Dictionary<string, Dictionary<string, string>> ConfigIni { get; set; } = new();
    public List<ChangelogItem> Changelog { get; set; } = new();
    public RedistInfo DirectX { get; set; } = new();
}

public sealed class NewsItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Image { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Date { get; set; } = "";
    public string Url { get; set; } = "";
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static T? Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    public static string Stringify<T>(T value) => JsonSerializer.Serialize(value, Options);
}
