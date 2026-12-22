using System.Diagnostics;
using AionKaeltri.Core;

namespace AionKaeltri.Launcher;

public static class Shortcuts
{
    /// <summary>Создаёт .lnk через WScript.Shell (есть в любой Windows 10/11).</summary>
    public static void Create(string lnkPath, string target, string workDir, string description)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(lnkPath)!);
            var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell недоступен");
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = workDir;
            lnk.IconLocation = target + ",0";
            lnk.Description = description;
            lnk.Save();
            Log.Info($"Ярлык создан: {lnkPath}");
        }
        catch (Exception ex) { Log.Warn($"Не удалось создать ярлык {lnkPath}: {ex.Message}"); }
    }

    public static void CreateAll(string target, string workDir)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Create(System.IO.Path.Combine(desktop, "AION KAELTRI.lnk"), target, workDir, "AION KAELTRI Launcher");
        var start = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AION KAELTRI");
        Create(System.IO.Path.Combine(start, "AION KAELTRI.lnk"), target, workDir, "AION KAELTRI Launcher");
    }
}

public static class SelfUpdater
{
    /// <summary>Обновляет сам лаунчер, если сервер сообщает более новую версию. Возвращает true, если запущена замена и приложение нужно закрыть.</summary>
    public static async Task<bool> TryUpdateAsync(ServerConfig cfg, string installDir, Action<string> status, CancellationToken ct)
    {
        var info = cfg.Launcher;
        if (!Version.TryParse(info.Version, out var remote) || remote <= BuildInfo.Current) return false;
        var exe = Environment.ProcessPath;
        if (exe == null || !string.Equals(System.IO.Path.GetFileName(exe), BuildInfo.ExeName, StringComparison.OrdinalIgnoreCase)) return false;
        if (!exe.StartsWith(System.IO.Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase)) return false;   // только установленная копия
        if (string.IsNullOrWhiteSpace(info.Url) || string.IsNullOrWhiteSpace(info.Sha256))
        {
            Log.Warn("Есть новая версия лаунчера, но не заданы url/sha256 — пропуск (обновление без проверки хэша не выполняется)");
            return false;
        }
        status(Loc.T("launcher_update"));
        var neu = exe + ".new";
        try
        {
            if (File.Exists(neu)) File.Delete(neu);
            if (File.Exists(neu + PathSafety.PartExt)) File.Delete(neu + PathSafety.PartExt);
            await new FileDownloader(new SpeedLimiter()).DownloadAsync(info.Url, neu + PathSafety.PartExt, 0, _ => { }, ct);
            var h = await Hashing.Sha256FileAsync(neu + PathSafety.PartExt, null, ct);
            if (!Hashing.Eq(h, info.Sha256))
            {
                File.Delete(neu + PathSafety.PartExt);
                Log.Error("SHA-256 нового лаунчера не совпал — обновление отменено");
                return false;
            }
            File.Move(neu + PathSafety.PartExt, neu, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Не удалось скачать обновление лаунчера", ex); return false; }

        var cmd = $"/c ping 127.0.0.1 -n 3 >nul & move /y \"{neu}\" \"{exe}\" >nul & start \"\" \"{exe}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        Log.Info($"Лаунчер будет обновлён до {remote}");
        return true;
    }
}

public static class DirectXInstaller
{
    /// <summary>Ставит DirectX End-User Runtime (d3dx9_38.dll), если он нужен и в конфигурации сервера указан установщик.</summary>
    public static async Task<bool> EnsureAsync(RedistInfo redist, Action<string> status, CancellationToken ct)
    {
        if (DirectXCheck.IsInstalled()) return true;
        if (string.IsNullOrWhiteSpace(redist.Url)) { Log.Warn("d3dx9_38.dll не найден, установщик DirectX не задан"); return false; }
        status(Loc.T("installing_comp"));
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AionKaeltri-dxsetup.exe");
        try
        {
            if (File.Exists(tmp + PathSafety.PartExt)) File.Delete(tmp + PathSafety.PartExt);
            await new FileDownloader(new SpeedLimiter()).DownloadAsync(redist.Url, tmp + PathSafety.PartExt, 0, _ => { }, ct);
            if (!string.IsNullOrWhiteSpace(redist.Sha256))
            {
                var h = await Hashing.Sha256FileAsync(tmp + PathSafety.PartExt, null, ct);
                if (!Hashing.Eq(h, redist.Sha256)) { File.Delete(tmp + PathSafety.PartExt); Log.Error("SHA-256 установщика DirectX не совпал"); return false; }
            }
            File.Move(tmp + PathSafety.PartExt, tmp, true);
            // установка системных компонентов требует прав администратора (запрос UAC)
            var psi = new ProcessStartInfo(tmp, "/Q") { UseShellExecute = true, Verb = "runas" };
            using var p = Process.Start(psi);
            if (p != null) await p.WaitForExitAsync(ct);
            Log.Info($"Установщик DirectX завершён, d3dx9_38.dll: {DirectXCheck.IsInstalled()}");
        }
        catch (System.ComponentModel.Win32Exception ex) { Log.Warn($"Установка DirectX отменена пользователем/UAC: {ex.Message}"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Ошибка установки DirectX", ex); }
        finally { try { File.Delete(tmp); } catch { } }
        return DirectXCheck.IsInstalled();
    }
}

public static class FileOps
{
    /// <summary>Переносит содержимое папки (копирование + удаление, работает и между дисками).</summary>
    public static async Task MoveDirectoryAsync(string src, string dst, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(dst);
            foreach (var dir in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(System.IO.Path.Combine(dst, System.IO.Path.GetRelativePath(src, dir)));
            foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var target = System.IO.Path.Combine(dst, System.IO.Path.GetRelativePath(src, f));
                File.Move(f, target, true);   // на одном диске — мгновенно, на разных — копия+удаление
            }
            try { Directory.Delete(src, true); } catch { /* остатки не критичны */ }
        }, ct);
    }
}
