using System.Reflection;

namespace AionKaeltri.Launcher;

public static class BuildInfo
{
    public static string ApiBaseUrl
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("AK_API_BASE");   // для отладки
            if (!string.IsNullOrWhiteSpace(env)) return env;
            return Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "ApiBaseUrl")?.Value ?? "";
        }
    }

    public static string NewsUrl => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "NewsUrl")?.Value ?? "";

    public const string SiteHost = "aionkaeltri.ru";

    public static Version Current => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
    public const string ExeName = "AionKaeltriLauncher.exe";
}
