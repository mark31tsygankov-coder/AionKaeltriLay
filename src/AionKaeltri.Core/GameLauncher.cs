using System.Diagnostics;

namespace AionKaeltri.Core;

/// <summary>Запуск AION 2.7 ровно так, как это делает оригинальный Aion.bat из комплекта Bin32:
/// start bin32\aion.bin -ip:&lt;ip&gt; -cc:7 -ingameshop -noweb -nowebshop (рабочая папка — корень клиента).</summary>
public static class GameLauncher
{
    public const string ExeRelative = "bin32/AION.bin";

    public static string ExePath(string installDir) => PathSafety.Resolve(installDir, ExeRelative);

    public static string BuildArguments(GameInfo g)
    {
        if (string.IsNullOrWhiteSpace(g.Ip) || g.Ip.Any(char.IsWhiteSpace) || g.Ip.Contains('"'))
            throw new ArgumentException("Некорректный адрес игрового сервера в конфигурации");
        var args = g.Args?.Trim() ?? "";
        if (args.Contains("&") || args.Contains("|") || args.Contains(">"))
            throw new ArgumentException("Недопустимые символы в параметрах запуска");
        return $"-ip:{g.Ip} {args}".Trim();
    }

    public static Process Start(string installDir, GameInfo g)
    {
        var exe = ExePath(installDir);
        if (!File.Exists(exe)) throw new FileNotFoundException("Не найден клиент игры", exe);
        var psi = new ProcessStartInfo(exe, BuildArguments(g))
        {
            WorkingDirectory = installDir,
            UseShellExecute = false,
        };
        Log.Info($"Запуск: {exe} {psi.Arguments}");
        return Process.Start(psi) ?? throw new InvalidOperationException("Процесс игры не запустился");
    }

    public static bool IsRunning(string installDir)
    {
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var n = p.ProcessName;
                if (!n.Equals("AION", StringComparison.OrdinalIgnoreCase) && !n.Equals("AION.bin", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path != null && !path.StartsWith(System.IO.Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase)) continue;
                }
                catch { /* нет доступа к модулю — считаем, что это наша игра */ }
                return true;
            }
            catch { /* процесс завершился */ }
            finally { p.Dispose(); }
        }
        return false;
    }

    /// <summary>Применяет правки config.ini, пришедшие с сервера (если они есть).</summary>
    public static void PatchConfigIni(string installDir, ServerConfig cfg)
    {
        if (cfg.ConfigIni.Count == 0) return;
        var ini = PathSafety.Resolve(installDir, "bin32/config.ini");
        if (IniPatcher.Apply(ini, cfg.ConfigIni)) Log.Info("config.ini обновлён по конфигурации сервера");
    }
}
