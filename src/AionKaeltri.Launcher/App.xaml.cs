using System.Windows;
using System.Windows.Threading;
using AionKaeltri.Core;

namespace AionKaeltri.Launcher;

public partial class App : Application
{
    private static Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Log.Init(AppPaths.LogDir);
        Log.Info($"=== Запуск лаунчера {BuildInfo.Current}, ОС {Environment.OSVersion}, API {BuildInfo.ApiBaseUrl} ===");
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Необработанное исключение", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Необработанное исключение задачи", a.Exception); a.SetObserved(); };

        // один экземпляр; после перезапуска (самообновление/установка) даём старому процессу завершиться
        _mutex = new Mutex(false, "AionKaeltriLauncher_SingleInstance");
        bool owned;
        try { owned = _mutex.WaitOne(TimeSpan.FromSeconds(8)); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) { Shutdown(); return; }

        var s = LauncherSettings.Load();
        Loc.Language = s.Language;
        new MainWindow().Show();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Ошибка интерфейса", e.Exception);
        Dialogs.Info(null, Loc.T("error"), e.Exception.Message);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
