using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AionKaeltri.Core;

namespace AionKaeltri.Launcher;

public partial class MainWindow : Window
{
    private LauncherSettings _s = LauncherSettings.Load();
    private readonly ApiClient _api = new(BuildInfo.ApiBaseUrl);
    private ServerConfig? _cfg;
    private ClientManifest? _manifest;
    private UpdatePlan? _plan;
    private bool _offline, _busy, _installMode, _playing, _dxWarned;
    private CancellationTokenSource? _cts;
    private string _statusKey = "";
    private string _statusArg = "";

    public MainWindow()
    {
        InitializeComponent();
        Loc.Language = _s.Language;
        VersionText.Text = $"AION KAELTRI LAUNCHER  v{BuildInfo.Current.ToString(3)}";
        ApplyLoc();
        Loaded += async (_, _) => await OnLoadedAsync();
        Closing += (_, _) => _cts?.Cancel();
    }

    // ------------------------------------------------------------ состояние / интерфейс
    private string InstallDir => _s.InstallDir;
    private bool IsInstalled => !string.IsNullOrWhiteSpace(_s.InstallDir) && Directory.Exists(_s.InstallDir);

    private void ApplyLoc()
    {
        SubtitleText.Text = Loc.T("subtitle");
        SiteLink.Content = Loc.T("site"); DiscordLink.Content = Loc.T("discord");
        NewsTab.Content = Loc.T("news"); UpdatesTab.Content = Loc.T("updates");
        PlayBtn.Content = _playing ? Loc.T("playing") : Loc.T("play");
        UpdateBtn.Content = Loc.T("update"); SettingsBtn.Content = Loc.T("settings");
        InstallBtn.Content = Loc.T("install"); CancelBtn.Content = Loc.T("cancel");
        BrowseBtn.Content = Loc.T("browse"); InstallDirLabel.Text = Loc.T("install_dir").ToUpperInvariant();
        if (_statusKey != "") StatusText.Text = _statusArg == "" ? Loc.T(_statusKey) : _statusKey + ": " + _statusArg;
        RenderUpdates(); RenderNews(_news);
    }

    private void SetStatus(string key, string arg = "")
    {
        _statusKey = key; _statusArg = arg;
        StatusText.Text = arg == "" ? Loc.T(key) : $"{Loc.T(key)}: {arg}";
    }

    private void SetStatusRaw(string text) { _statusKey = ""; StatusText.Text = text; }

    private void SetBusy(bool busy, bool cancellable = true)
    {
        _busy = busy;
        PlayBtn.IsEnabled = !busy && !_playing;
        UpdateBtn.IsEnabled = !busy && !_playing;
        SettingsBtn.IsEnabled = !busy;
        InstallBtn.IsEnabled = !busy;
        BrowseBtn.IsEnabled = !busy; PathBox.IsEnabled = !busy;
        CancelBtn.Visibility = busy && cancellable ? Visibility.Visible : Visibility.Collapsed;
        if (!busy) { Progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null); }
    }

    private void SetIndeterminate()
    {
        Progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
            new DoubleAnimation(0, 100, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        PercentText.Text = ""; DetailText.Text = "";
    }

    private void SetProgress(double fraction)
    {
        Progress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        Progress.Value = Math.Clamp(fraction, 0, 1) * 100;
        PercentText.Text = $"{Progress.Value:F0}%";
    }

    private void ShowMode(bool install)
    {
        _installMode = install;
        InstallRow.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
        InstallBtn.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
        PlayBtn.Visibility = install ? Visibility.Collapsed : Visibility.Visible;
        SideButtons.Visibility = install ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnProgress(UpdateProgress p)
    {
        switch (p.Phase)
        {
            case Phase.Scanning:
                SetStatus("scanning", Path.GetFileName(p.CurrentFile));
                SetProgress(p.TotalBytes > 0 ? p.Fraction : (p.FileCount > 0 ? (double)p.FileIndex / p.FileCount : 0));
                DetailText.Text = Loc.T("files_of", p.FileIndex, p.FileCount);
                break;
            case Phase.Downloading:
                SetStatus("downloading", Path.GetFileName(p.CurrentFile));
                SetProgress(p.Fraction);
                DetailText.Text = $"{Loc.Bytes(p.SpeedBps)}{Loc.T("per_s")}   ·   " +
                                  (p.Eta is { } e ? Loc.T("left", Loc.Eta(e)) + "   ·   " : "") +
                                  $"{Loc.Bytes(p.DoneBytes)} / {Loc.Bytes(p.TotalBytes)}   ·   {Loc.T("files_of", p.FileIndex, p.FileCount)}";
                break;
            case Phase.Unpacking: SetStatus("unpacking", Path.GetFileName(p.CurrentFile)); break;
            case Phase.Verifying: SetStatus("verifying", Path.GetFileName(p.CurrentFile)); break;
            case Phase.Done: SetProgress(1); break;
        }
    }

    // ------------------------------------------------------------ запуск окна
    private async Task OnLoadedAsync()
    {
        try
        {
            if (!IsInstalled)
            {
                ShowMode(true);
                PathBox.Text = !string.IsNullOrWhiteSpace(_s.PendingInstallDir) ? _s.PendingInstallDir : DefaultInstallDir();
                SetStatus("choose_folder"); SetProgress(0);
                await RefreshInfoAsync(withNews: true);
                return;
            }
            ShowMode(false);
            await StartupCheckAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Ошибка запуска", ex); SetStatusRaw(ex.Message); SetBusy(false); }
    }

    private static string DefaultInstallDir()
    {
        try
        {
            var best = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .OrderByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
            if (best != null) return Path.Combine(best.RootDirectory.FullName, "Games", "AION KAELTRI");
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "AION KAELTRI");
    }

    /// <summary>Загрузка конфигурации и новостей; без сети используются сохранённые данные.</summary>
    private async Task<bool> RefreshInfoAsync(bool withNews)
    {
        SetStatus("connecting"); SetIndeterminate();
        _cts?.Dispose(); _cts = new CancellationTokenSource();
        try
        {
            var (cfg, offline) = await _api.GetConfigAsync(_cts.Token);
            _cfg = cfg; _offline = offline;
            RenderUpdates();
            if (withNews) _ = LoadNewsAsync();
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Error("Нет конфигурации сервера", ex); SetStatusRaw(ex.Message); SetProgress(0); return false; }
    }

    private async Task StartupCheckAsync()
    {
        SetBusy(true);
        try
        {
            if (!await RefreshInfoAsync(withNews: true)) { SetBusy(false); return; }
            if (_offline) { SetStatus("offline"); SetProgress(0); return; }

            if (await SelfUpdater.TryUpdateAsync(_cfg!, InstallDir, t => SetStatusRaw(t), _cts!.Token))
            { Application.Current.Shutdown(); return; }

            var apply = _s.AutoUpdate || _cfg!.Mandatory;
            await CheckAndMaybeApplyAsync(apply, ScanMode.Quick);
        }
        catch (OperationCanceledException) { SetStatus("cancelled"); }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    // ------------------------------------------------------------ проверка / обновление
    private ClientUpdater NewUpdater(string dir)
    {
        var u = new ClientUpdater(dir) { Progress = new Progress<UpdateProgress>(OnProgress) };
        u.Limiter.LimitBytesPerSec = () => (long)_s.SpeedLimitKBps * 1024;   // читается на лету
        return u;
    }

    private async Task CheckAndMaybeApplyAsync(bool applyNow, ScanMode mode)
    {
        var ct = _cts!.Token;
        SetStatus("checking"); SetIndeterminate();
        _manifest = await _api.GetManifestAsync(_cfg!, ct, allowCache: false);
        var updater = NewUpdater(InstallDir);
        _plan = await updater.ScanAsync(_manifest, mode, ct);
        if (_plan.IsEmpty)
        {
            GameLauncher.PatchConfigIni(InstallDir, _cfg!);
            updater.SaveInstalledVersion(_manifest.Version);
            SetStatus("up_to_date"); SetProgress(1); DetailText.Text = "";
            return;
        }
        if (!applyNow)
        {
            SetStatusRaw(Loc.T("update_found", _plan.ToDownload.Count, Loc.Bytes(_plan.DownloadBytes)));
            SetProgress(0); DetailText.Text = "";
            return;
        }
        await updater.ApplyAsync(_plan, _cfg!, ct);
        GameLauncher.PatchConfigIni(InstallDir, _cfg!);
        updater.SaveInstalledVersion(_manifest.Version);
        _plan = null;
        SetStatus("up_to_date"); SetProgress(1); DetailText.Text = "";
    }

    private async Task RunOperationAsync(Func<Task> op)
    {
        if (_busy) return;
        SetBusy(true);
        _cts?.Dispose(); _cts = new CancellationTokenSource();
        try { await op(); }
        catch (OperationCanceledException) { SetStatus("cancelled"); DetailText.Text = ""; }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }

    private void ShowError(Exception ex)
    {
        Log.Error("Операция завершилась ошибкой", ex);
        SetStatusRaw(ex.Message); SetProgress(0); DetailText.Text = "";
        Dialogs.Info(this, Loc.T("error"), ex.Message);
    }

    // ------------------------------------------------------------ кнопки
    private async void Update_Click(object sender, RoutedEventArgs e) => await RunOperationAsync(async () =>
    {
        if (!await RefreshInfoAsync(false)) return;
        if (_offline) { SetStatus("offline"); return; }
        await CheckAndMaybeApplyAsync(true, ScanMode.Quick);
    });

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _playing) return;
        await RunOperationAsync(async () =>
        {
            if (GameLauncher.IsRunning(InstallDir)) { Dialogs.Info(this, Loc.T("play"), Loc.T("running_game")); return; }
            var ok = await RefreshInfoAsync(false);
            if (_cfg == null) return;
            var mandatory = _cfg.Mandatory;
            if (_offline || !ok)
            {
                if (mandatory) { SetStatusRaw(Loc.T("mandatory_offline")); Dialogs.Info(this, Loc.T("error"), Loc.T("mandatory_offline")); return; }
            }
            else
            {
                if (await SelfUpdater.TryUpdateAsync(_cfg, InstallDir, t => SetStatusRaw(t), _cts!.Token)) { Application.Current.Shutdown(); return; }
                // «автоматическое обновление клиента перед запуском»
                await CheckAndMaybeApplyAsync(_s.AutoUpdate || mandatory, ScanMode.Quick);
                if (mandatory && _plan is { IsEmpty: false }) return;
            }

            if (!DirectXCheck.IsInstalled())
            {
                var installed = await DirectXInstaller.EnsureAsync(_cfg.DirectX, t => SetStatusRaw(t), _cts!.Token);
                if (!installed && !_dxWarned) { _dxWarned = true; Dialogs.Info(this, Loc.T("error"), Loc.T("dx_missing")); }
            }

            GameLauncher.PatchConfigIni(InstallDir, _cfg);
            var proc = GameLauncher.Start(InstallDir, _cfg.Game);
            _playing = true; PlayBtn.Content = Loc.T("playing");
            SetStatus("playing"); SetProgress(0); DetailText.Text = "";
            WindowState = WindowState.Minimized;
            _ = WatchGameAsync(proc);
        });
    }

    private async Task WatchGameAsync(Process proc)
    {
        await Task.Delay(4000);
        while (true)
        {
            bool alive;
            try { alive = !proc.HasExited || GameLauncher.IsRunning(InstallDir); } catch { alive = GameLauncher.IsRunning(InstallDir); }
            if (!alive) break;
            await Task.Delay(2000);
        }
        _playing = false; PlayBtn.Content = Loc.T("play");
        PlayBtn.IsEnabled = !_busy; UpdateBtn.IsEnabled = !_busy;
        SetStatus("up_to_date");
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var w = new SettingsWindow(_s, () => _busy) { Owner = this };
        w.ShowDialog();
        _s = LauncherSettings.Load();
        Loc.Language = _s.Language; ApplyLoc();
        if (w.VerifyRequested) _ = RunOperationAsync(async () =>
        {
            if (!await RefreshInfoAsync(false)) return;
            if (_offline) { SetStatus("offline"); return; }
            await CheckAndMaybeApplyAsync(true, ScanMode.Full);
        });
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    // ------------------------------------------------------------ установка
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("pick_folder") };
        if (!string.IsNullOrWhiteSpace(PathBox.Text) && Directory.Exists(PathBox.Text)) d.InitialDirectory = PathBox.Text;
        if (d.ShowDialog(this) == true)
        {
            var chosen = d.FolderName;
            // если выбрана не пустая папка, создаём внутри подпапку — клиент ставится в чистое место
            PathBox.Text = Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any()
                ? Path.Combine(chosen, "AION KAELTRI") : chosen;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var raw = PathBox.Text.Trim();
        if (raw.Length == 0) { Dialogs.Info(this, Loc.T("install"), Loc.T("need_dir")); return; }
        string dir;
        try { dir = Path.GetFullPath(raw); } catch { Dialogs.Info(this, Loc.T("install"), Loc.T("need_dir")); return; }
        if (!CanWrite(dir)) { Dialogs.Info(this, Loc.T("error"), Loc.T("dir_not_writable")); return; }
        if (Directory.EnumerateFileSystemEntries(dir).Any() && !Directory.Exists(Path.Combine(dir, ".launcher"))
            && !Dialogs.Confirm(this, Loc.T("install"), Loc.T("dir_not_empty"))) return;

        _s.PendingInstallDir = dir; _s.Save();
        await RunOperationAsync(async () =>
        {
            if (!await RefreshInfoAsync(true)) return;
            if (_offline) { SetStatusRaw(Loc.T("offline")); throw new IOException(Loc.T("offline")); }
            var ct = _cts!.Token;
            _manifest = await _api.GetManifestAsync(_cfg!, ct, allowCache: false);

            var updater = NewUpdater(dir);
            var plan = await updater.ScanAsync(_manifest, ScanMode.Quick, ct);
            await updater.ApplyAsync(plan, _cfg!, ct);

            SetStatus("finishing"); SetIndeterminate();
            if (!DirectXCheck.IsInstalled())
            {
                var ok = await DirectXInstaller.EnsureAsync(_cfg!.DirectX, t => SetStatusRaw(t), ct);
                if (!ok) Dialogs.Info(this, Loc.T("error"), Loc.T("dx_missing"));
            }
            GameLauncher.PatchConfigIni(dir, _cfg!);
            updater.SaveInstalledVersion(_manifest.Version);

            // копируем сам лаунчер в папку игры, создаём ярлыки и открываем установленный лаунчер
            var self = Environment.ProcessPath;
            var target = Path.Combine(dir, BuildInfo.ExeName);
            var canCopy = self != null && Path.GetFileName(self).Equals(BuildInfo.ExeName, StringComparison.OrdinalIgnoreCase)
                          || (self != null && Path.GetExtension(self).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(self).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase));
            var shortcutTarget = target;
            if (canCopy && !string.Equals(Path.GetFullPath(self!), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(self!, target, true);
            else if (!canCopy) shortcutTarget = self ?? target;   // режим разработки

            _s.InstallDir = dir; _s.PendingInstallDir = ""; _s.Save();
            Shortcuts.CreateAll(shortcutTarget, dir);
            Log.Info("Установка завершена: " + dir);
            SetStatus("done_install"); SetProgress(1);

            if (canCopy && !string.Equals(Path.GetFullPath(self!), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = false, WorkingDirectory = dir });
                Application.Current.Shutdown();
            }
            else
            {
                ShowMode(false); SetStatus("up_to_date");
            }
        });
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x"); File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ новости и обновления (панель справа)
    private List<NewsItem> _news = new();

    private async Task LoadNewsAsync()
    {
        try { _news = await _api.GetNewsAsync(CancellationToken.None); RenderNews(_news); }
        catch (Exception ex) { Log.Warn("Новости: " + ex.Message); }
    }

    private void RenderNews(List<NewsItem> items)
    {
        NewsList.Children.Clear();
        if (items.Count == 0)
        {
            NewsList.Children.Add(new TextBlock { Text = Loc.T("no_news"), Foreground = (Brush)FindResource("WhiteDimBrush"), Margin = new Thickness(4, 12, 0, 0) });
            return;
        }
        var i = 0;
        foreach (var n in items.Take(8))
        {
            var card = BuildNewsCard(n);
            card.Opacity = 0;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(80 * i++) });
            NewsList.Children.Add(card);
        }
    }

    private Border BuildNewsCard(NewsItem n)
    {
        var sp = new StackPanel();
        if (!string.IsNullOrWhiteSpace(n.Image) && Uri.TryCreate(n.Image, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback))
        {
            var img = new Image { Height = 120, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 0, 8) };
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.UriSource = uri; bmp.DecodePixelWidth = 640; bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.EndInit();
                bmp.DownloadFailed += (_, _) => Dispatcher.Invoke(() => img.Visibility = Visibility.Collapsed);
                img.Source = bmp;
            }
            catch { img.Visibility = Visibility.Collapsed; }
            sp.Children.Add(new Border { BorderBrush = (Brush)FindResource("GoldBorderBrush"), BorderThickness = new Thickness(1), Child = img, ClipToBounds = true });
            ((Border)sp.Children[0]).Margin = new Thickness(0, 0, 0, 8);
            img.Margin = new Thickness(0);
        }
        sp.Children.Add(new TextBlock { Text = n.Title, FontWeight = FontWeights.Bold, FontSize = 15, TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)FindResource("TitleFont") });
        if (!string.IsNullOrWhiteSpace(n.Date))
            sp.Children.Add(new TextBlock { Text = FormatDate(n.Date), FontSize = 11, Foreground = (Brush)FindResource("GoldBrush"), Margin = new Thickness(0, 2, 0, 0) });
        if (!string.IsNullOrWhiteSpace(n.Summary))
            sp.Children.Add(new TextBlock { Text = n.Summary, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 70, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource("WhiteDimBrush"), Margin = new Thickness(0, 6, 0, 0) });
        if (Uri.TryCreate(n.Url, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps)
        {
            var b = new Button { Content = Loc.T("read_more"), Style = (Style)FindResource("GhostButton"), Height = 26, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), FontSize = 11 };
            b.Click += (_, _) => OpenUrl(link.ToString());
            sp.Children.Add(b);
        }
        return new Border { Child = sp, Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10), Background = (Brush)FindResource("GraphiteBrush"), BorderBrush = (Brush)FindResource("GoldBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
    }

    private static string FormatDate(string d) => DateTime.TryParse(d, out var dt) ? dt.ToString("dd.MM.yyyy") : d;

    private void RenderUpdates()
    {
        UpdatesList.Children.Clear();
        var list = _cfg?.Changelog ?? new();
        if (list.Count == 0)
        {
            UpdatesList.Children.Add(new TextBlock { Text = Loc.T("no_updates"), Foreground = (Brush)FindResource("WhiteDimBrush"), Margin = new Thickness(4, 12, 0, 0) });
            return;
        }
        foreach (var c in list.Take(6))
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"v{c.Version}   {FormatDate(c.Date)}", Foreground = (Brush)FindResource("GoldBrush"), FontWeight = FontWeights.Bold, FontSize = 13 });
            sp.Children.Add(new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), Foreground = (Brush)FindResource("WhiteBrush") });
            UpdatesList.Children.Add(new Border { Child = sp, Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10), Background = (Brush)FindResource("GraphiteBrush"), BorderBrush = (Brush)FindResource("GoldBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) });
        }
    }

    private void NewsTab_Click(object sender, RoutedEventArgs e) { NewsList.Visibility = Visibility.Visible; UpdatesList.Visibility = Visibility.Collapsed; }
    private void UpdatesTab_Click(object sender, RoutedEventArgs e) { NewsList.Visibility = Visibility.Collapsed; UpdatesList.Visibility = Visibility.Visible; }

    // ------------------------------------------------------------ окно и ссылки
    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) DragMove(); }
    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void SiteLink_Click(object sender, RoutedEventArgs e) => OpenUrl(_cfg?.Links.Site);
    private void DiscordLink_Click(object sender, RoutedEventArgs e) => OpenUrl(_cfg?.Links.Discord);

    private static void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return;
        try { Process.Start(new ProcessStartInfo(u.ToString()) { UseShellExecute = true }); } catch (Exception ex) { Log.Warn("Не удалось открыть ссылку: " + ex.Message); }
    }
}
