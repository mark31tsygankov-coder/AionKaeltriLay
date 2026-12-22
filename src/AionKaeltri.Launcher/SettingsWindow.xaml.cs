using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using AionKaeltri.Core;

namespace AionKaeltri.Launcher;

public partial class SettingsWindow : Window
{
    private readonly LauncherSettings _s;
    private readonly Func<bool> _isBusy;
    public bool VerifyRequested { get; private set; }

    public SettingsWindow(LauncherSettings s, Func<bool> isBusy)
    {
        InitializeComponent();
        _s = s; _isBusy = isBusy;
        FolderBox.Text = s.InstallDir;
        RuRadio.IsChecked = s.Language != "en"; EnRadio.IsChecked = s.Language == "en";
        AutoSwitch.IsChecked = s.AutoUpdate;
        SpeedBox.Text = (s.SpeedLimitKBps / 1024.0).ToString("0.##", CultureInfo.InvariantCulture);
        ApplyLoc();
    }

    private void ApplyLoc()
    {
        TitleText.Text = Loc.T("s_title"); FolderLabel.Text = Loc.T("s_folder").ToUpperInvariant();
        ChangeBtn.Content = Loc.T("s_change"); LangLabel.Text = Loc.T("s_language").ToUpperInvariant();
        AutoLabel.Text = Loc.T("s_auto"); AutoHint.Text = Loc.T("s_auto_hint");
        SpeedLabel.Text = Loc.T("s_speed");
        VerifyBtn.Content = Loc.T("s_verify"); CleanBtn.Content = Loc.T("s_clean"); OpenBtn.Content = Loc.T("s_open");
        CloseBtn.Content = Loc.T("close");
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left && e.OriginalSource is not System.Windows.Controls.TextBox) DragMove(); }
    private void Close_Click(object sender, RoutedEventArgs e) { SaveSpeed(); _s.Save(); Close(); }

    private void Lang_Click(object sender, RoutedEventArgs e)
    {
        _s.Language = EnRadio.IsChecked == true ? "en" : "ru"; Loc.Language = _s.Language; _s.Save(); ApplyLoc();
    }

    private void Auto_Click(object sender, RoutedEventArgs e) { _s.AutoUpdate = AutoSwitch.IsChecked == true; _s.Save(); }
    private void Speed_LostFocus(object sender, RoutedEventArgs e) { SaveSpeed(); _s.Save(); }

    private void SaveSpeed()
    {
        var t = SpeedBox.Text.Trim().Replace(',', '.');
        _s.SpeedLimitKBps = double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var mb) && mb > 0 ? (int)Math.Min(mb * 1024, int.MaxValue) : 0;
    }

    private async void Change_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy()) { InfoText.Text = Loc.T("s_busy"); return; }
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("pick_folder") };
        if (d.ShowDialog(this) != true) return;
        var chosen = Path.GetFullPath(d.FolderName);
        var dest = Directory.Exists(chosen) && Directory.EnumerateFileSystemEntries(chosen).Any() ? Path.Combine(chosen, "AION KAELTRI") : chosen;
        if (string.Equals(dest, _s.InstallDir, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (Directory.Exists(_s.InstallDir) && Dialogs.Confirm(this, Loc.T("s_change"), Loc.T("s_move_q")))
            {
                if (GameLauncher.IsRunning(_s.InstallDir)) { InfoText.Text = Loc.T("running_game"); return; }
                InfoText.Text = Loc.T("s_moving"); IsEnabled = false;
                await FileOps.MoveDirectoryAsync(_s.InstallDir, dest, CancellationToken.None);
            }
            _s.InstallDir = dest; _s.Save(); FolderBox.Text = dest; InfoText.Text = "";
        }
        catch (Exception ex) { Log.Error("Перенос папки", ex); InfoText.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy()) { InfoText.Text = Loc.T("s_busy"); return; }
        VerifyRequested = true; SaveSpeed(); _s.Save(); Close();
    }

    private void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy()) { InfoText.Text = Loc.T("s_busy"); return; }
        long freed = ClientUpdater.CleanTemp(_s.InstallDir);
        try
        {   // кэш новостей/манифеста лаунчера
            if (Directory.Exists(AppPaths.CacheDir)) foreach (var f in Directory.GetFiles(AppPaths.CacheDir)) { freed += new FileInfo(f).Length; File.Delete(f); }
        }
        catch { }
        InfoText.Text = Loc.T("s_cleaned", Loc.Bytes(freed));
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(_s.InstallDir)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_s.InstallDir}\"") { UseShellExecute = true });
    }
}
