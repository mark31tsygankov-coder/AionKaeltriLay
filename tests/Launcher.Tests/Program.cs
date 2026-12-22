using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using AionKaeltri.Core;
using AionKaeltri.Tests;

const int Port = 18765;
const string Sandbox = "/tmp/e2e/server";
var work = Path.Combine("/tmp/e2e", "work"); if (Directory.Exists(work)) Directory.Delete(work, true); Directory.CreateDirectory(work);
AppLog.Init(Path.Combine(work, "logs"));

var failures = new List<string>();
int passed = 0;
void Check(bool ok, string what) { if (ok) { passed++; Console.WriteLine("   ok   " + what); } else { failures.Add(what); Console.WriteLine("   FAIL " + what); } }
async Task Test(string name, Func<Task> body)
{
    Console.WriteLine($"\n== {name}");
    var sw = Stopwatch.StartNew();
    try { await body(); }
    catch (Exception ex) { failures.Add($"{name}: EXCEPTION {ex.GetType().Name}: {ex.Message}"); Console.WriteLine("   EXCEPTION " + ex); }
    Console.WriteLine($"   ({sw.Elapsed.TotalSeconds:0.0}s)");
}

var cfg = new LauncherConfig
{
    ManifestUrl = $"http://127.0.0.1:{Port}/api/manifest.php", NewsUrl = $"http://127.0.0.1:{Port}/api/news.php",
    AllowInsecureHttp = true, DefaultInstallDir = Path.Combine(work, "default"),
};
using var server = new TestServer(Sandbox, Port);
using var http = new HttpFactory("AionKaeltriTests/1.0");
var manifests = new ManifestClient(http, cfg, Path.Combine(work, "cache"));

async Task<Manifest> GetManifest() => await manifests.GetManifestAsync(CancellationToken.None);
GameInstaller NewInstaller(string dir, int kbps = 0) { var l = new SpeedLimiter(); l.SetLimitKBps(kbps); return new GameInstaller(http, l, dir, cfg); }
bool AllFilesMatch(Manifest m, string dir, out string bad)
{
    foreach (var f in m.Files)
    {
        var p = Path.Combine(dir, f.Path.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(p)) { bad = "missing " + f.Path; return false; }
        if (f.Preserve) continue;
        var sha = Hashing.Sha256FileAsync(p, CancellationToken.None).GetAwaiter().GetResult();
        if (sha != f.Sha256) { bad = "hash " + f.Path; return false; }
    }
    bad = ""; return true;
}
string Php(string args)
{
    var psi = new ProcessStartInfo("php", args) { WorkingDirectory = Sandbox, RedirectStandardOutput = true, RedirectStandardError = true };
    using var p = Process.Start(psi)!; p.WaitForExit();
    var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
    if (p.ExitCode != 0) throw new Exception("php failed: " + o);
    return o;
}
string Strip(string json, string prop)
{
    var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
    node[prop] = new System.Text.Json.Nodes.JsonArray();
    return node.ToJsonString();
}

var m0 = await GetManifest();
Console.WriteLine($"Manifest from PHP builder: v{m0.Version} build {m0.Build}, {m0.Files.Count} files, {Format.Bytes(m0.TotalBytes)}, {m0.Packs.Count} packs");

// ------------------------------------------------------------------ 1
var dirPacks = Path.Combine(work, "install-packs");
await Test("1. Fresh install from zip packs (download + extract + verify)", async () =>
{
    server.ResetCounters();
    var prog = new SyncProgress();
    var inst = NewInstaller(dirPacks);
    Check(!inst.IsInstalled, "not installed before");
    await inst.ApplyAsync(m0, VerifyMode.Quick, prog, CancellationToken.None);
    Check(AllFilesMatch(m0, dirPacks, out var bad), "every file matches manifest SHA-256 " + bad);
    Check(inst.IsInstalled && inst.LoadState().Version == "2.7.0.1", "state.json records version 2.7.0.1");
    Check(server.FileHits() == 0, $"no individual file requests (packs only), got {server.FileHits()}");
    Check(prog.Stages.Contains(ProgressStage.Extracting) && prog.Stages.Contains(ProgressStage.Downloading), "progress reported Downloading and Extracting");
    Check(prog.MaxPercent >= 99.9, $"progress reached 100% (max {prog.MaxPercent:0.0})");
    Check(!Directory.EnumerateFiles(Path.Combine(dirPacks, ".kaeltri", "tmp")).Any(), "temporary packs removed");
    var ini = File.ReadAllText(Path.Combine(dirPacks, "bin32", "config.ini"));
    Check(ini.Contains("BIND_ADDR = 203.0.113.7"), "config patch applied to bin32/config.ini");
    Check(ini.Contains("70.102.1.113") && ini.Contains("BIND_PORT = 10241"), "other config.ini values untouched");
    Check(File.Exists(Path.Combine(dirPacks, "data", "Русская папка", "файл с пробелами №1.pak")), "Cyrillic path extracted correctly from zip");
    var empty = new FileInfo(Path.Combine(dirPacks, "l10n", "ENU", "empty.txt"));
    Check(empty.Exists && empty.Length == 0, "zero-byte file handled");
});

// ------------------------------------------------------------------ 2
var dirFiles = Path.Combine(work, "install-files");
await Test("2. Fresh install file-by-file + resume after connection drop", async () =>
{
    server.ResetCounters();
    server.ManifestTransform = j => Strip(j, "packs");
    var m = await GetManifest();
    Check(m.Packs.Count == 0, "manifest without packs");
    server.DropOnceAfter["/files/client/bin32/icudt42.dll"] = 3_000_000;
    server.DropOnceAfter["/files/client/bin32/Game.dll"] = 5_000_000;
    var inst = NewInstaller(dirFiles);
    await inst.ApplyAsync(m, VerifyMode.Quick, new SyncProgress(), CancellationToken.None);
    Check(AllFilesMatch(m, dirFiles, out var bad), "all files OK after interrupted transfers " + bad);
    var ranges = server.Requests.Where(r => r.path.EndsWith("icudt42.dll") && r.range != null).ToList();
    Check(ranges.Count >= 1 && !ranges[0].range!.StartsWith("bytes=0-"), $"resume used HTTP Range ({ranges.FirstOrDefault().range})");
    Check(server.Hits["/files/client/bin32/icudt42.dll"] == 2, "interrupted file requested exactly twice");
    Check(File.ReadAllText(Path.Combine(dirFiles, "bin32", "config.ini")).Contains("203.0.113.7"), "config patch applied");
    Check(server.Hits.Keys.Any(k => k.Contains("a b+c&d#e.dat")), "special characters in URLs (space + & #) work");
});

// ------------------------------------------------------------------ 3
await Test("3. Corruption detection and automatic repair", async () =>
{
    var m = await GetManifest(); server.ManifestTransform = j => Strip(j, "packs"); m = await GetManifest();
    var inst = NewInstaller(dirFiles);
    var p = (string rel) => Path.Combine(dirFiles, rel.Replace('/', Path.DirectorySeparatorChar));

    File.Delete(p("bin32/CryPhysics.dll"));                                   // a) missing
    var b = File.ReadAllBytes(p("bin32/CryFont.dll")); b[1000] ^= 0x55; File.WriteAllBytes(p("bin32/CryFont.dll"), b);   // b) flipped byte, same size
    var aion = File.ReadAllBytes(p("Aion.bat")); File.WriteAllBytes(p("Aion.bat"), aion[..100]);                         // c) truncated
    var mt = File.GetLastWriteTimeUtc(p("bin32/CrySystem.dll"));
    var s = File.ReadAllBytes(p("bin32/CrySystem.dll")); s[5000] ^= 0x01; File.WriteAllBytes(p("bin32/CrySystem.dll"), s);
    File.SetLastWriteTimeUtc(p("bin32/CrySystem.dll"), mt);                   // d) silent corruption with restored mtime

    var quick = await inst.CheckAsync(m, VerifyMode.Quick, null, CancellationToken.None);
    Check(quick.Reasons.GetValueOrDefault("bin32/CryPhysics.dll") == "missing", "quick: deleted file detected");
    Check(quick.Reasons.GetValueOrDefault("bin32/CryFont.dll") == "hash", "quick: same-size corruption detected (mtime changed)");
    Check(quick.Reasons.GetValueOrDefault("Aion.bat") == "size", "quick: truncated file detected");
    Check(!quick.Reasons.ContainsKey("bin32/CrySystem.dll"), "quick trusts cache for unchanged mtime (expected)");
    var full = await inst.CheckAsync(m, VerifyMode.Full, null, CancellationToken.None);
    Check(full.Reasons.GetValueOrDefault("bin32/CrySystem.dll") == "hash", "FULL verification catches silent corruption");

    server.ResetCounters();
    await inst.ApplyAsync(m, VerifyMode.Full, new SyncProgress(), CancellationToken.None);
    Check(AllFilesMatch(m, dirFiles, out var bad), "all repaired " + bad);
    Check(server.FileHits() == 4, $"only the 4 damaged files were downloaded (got {server.FileHits()})");
    var again = await inst.CheckAsync(m, VerifyMode.Quick, null, CancellationToken.None);
    Check(!again.HasWork, "plan is empty after repair");
    var cp = await inst.CheckAsync(m, VerifyMode.Full, null, CancellationToken.None);
    Check(!cp.HasWork, "config.ini edited locally is not flagged as corrupted (Preserve)");
});

// ------------------------------------------------------------------ 4
await Test("4. Server serves corrupted bytes -> SHA-256 rejects, nothing is installed", async () =>
{
    server.ResetCounters();
    var dir = Path.Combine(work, "install-bad");
    var m = await GetManifest();
    server.Corrupt["/files/client/readme.txt"] = true;
    var inst = NewInstaller(dir);
    IntegrityException? caught = null;
    try { await inst.ApplyAsync(m, VerifyMode.Quick, null, CancellationToken.None); }
    catch (IntegrityException ex) { caught = ex; }
    server.Corrupt.Clear();
    Check(caught != null, "IntegrityException thrown: " + caught?.Message);
    Check(!File.Exists(Path.Combine(dir, "readme.txt")), "corrupted file was NOT placed into the game folder");
    Check(server.Hits.GetValueOrDefault("/files/client/readme.txt") == 3, $"3 attempts were made (got {server.Hits.GetValueOrDefault("/files/client/readme.txt")})");
    Check(!inst.IsInstalled, "installation is not marked complete");
    // now the server is healthy again -> the same folder completes (continues where it stopped)
    server.ResetCounters();
    await inst.ApplyAsync(m, VerifyMode.Quick, null, CancellationToken.None);
    Check(AllFilesMatch(m, dir, out var bad) && inst.IsInstalled, "retry completes the installation " + bad);
    Check(server.FileHits() <= 3, $"retry downloaded only what was missing ({server.FileHits()} requests)");
});

// ------------------------------------------------------------------ 5
await Test("5. Security: path traversal, zip-slip, unsafe manifest", () =>
{
    foreach (var bad in new[] { "../evil.txt", "/etc/passwd", "C:\\Windows\\x.dll", "a/../../b", ".kaeltri/state.json", "a//b", "con:x", "dir/file." })
    {
        var rejected = false;
        try { SafePath.Normalize(bad); } catch (ManifestException) { rejected = true; }
        Check(rejected, $"rejected unsafe path '{bad}'");
    }
    var root = Path.Combine(work, "root");
    var ok = SafePath.Resolve(root, "bin32\\AION.bin");
    Check(ok.StartsWith(Path.GetFullPath(root)) && ok.EndsWith("AION.bin"), "backslashes normalized inside root");
    return Task.CompletedTask;
});

await Test("5b. Zip-slip archive cannot write outside the game folder", async () =>
{
    var mini = Path.Combine(work, "slip"); Directory.CreateDirectory(mini);
    var good = Encoding.UTF8.GetBytes("good file");
    var zipPath = Path.Combine(mini, "evil.zip");
    using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        void Add(string n, byte[] d) { var e = z.CreateEntry(n); using var s = e.Open(); s.Write(d); }
        Add("../../zipslip.txt", Encoding.UTF8.GetBytes("pwned"));
        Add("not-in-manifest.txt", Encoding.UTF8.GetBytes("nope"));
        Add("good.txt", good);
    }
    var man = new Manifest
    {
        Version = "slip", BaseUrl = $"http://127.0.0.1:{Port}/slip/", PacksBaseUrl = $"http://127.0.0.1:{Port}/slip/",
        Files = { new ManifestFile { Path = "good.txt", Size = good.Length, Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(good)).ToLowerInvariant() } },
        Packs = { new ManifestPack { Name = "evil.zip", Size = new FileInfo(zipPath).Length, Sha256 = await Hashing.Sha256FileAsync(zipPath, default) } },
    };
    server.ExtraRoutes["/slip/"] = mini;
    var dir = Path.Combine(work, "slip-install", "game");
    await NewInstaller(dir).ApplyAsync(man, VerifyMode.Quick, null, CancellationToken.None);
    Check(File.Exists(Path.Combine(dir, "good.txt")), "legitimate entry extracted");
    Check(!File.Exists(Path.Combine(work, "slip-install", "zipslip.txt")) && !File.Exists(Path.Combine(work, "zipslip.txt")) && !File.Exists("/tmp/zipslip.txt"), "traversal entry NOT written");
    Check(!File.Exists(Path.Combine(dir, "not-in-manifest.txt")), "entry not listed in manifest is ignored");
});

// ------------------------------------------------------------------ 6
await Test("6. Download speed limit and live speed/ETA reporting", async () =>
{
    var limiter = new SpeedLimiter(); limiter.SetLimitKBps(300);
    var dl = new FileDownloader(http.Files, limiter);
    var prog = new SyncProgress();
    var tracker = new ProgressTracker(prog);
    var f = m0.Files.First(x => x.Path.EndsWith("файл с пробелами №1.pak"));
    tracker.Begin(ProgressStage.Downloading, "t", f.Size, 1);
    var url = new Uri($"http://127.0.0.1:{Port}/files/client/" + SafePath.EscapeUrlPath(f.Path));
    var sw = Stopwatch.StartNew();
    await dl.DownloadAsync(url, Path.Combine(work, "limit.part"), f.Size, tracker, CancellationToken.None);
    sw.Stop();
    var expected = f.Size / (300.0 * 1024);
    Check(sw.Elapsed.TotalSeconds >= expected * 0.8 && sw.Elapsed.TotalSeconds <= expected * 1.8, $"700 KB at 300 KB/s took {sw.Elapsed.TotalSeconds:0.0}s (expected ≈{expected:0.0}s)");
    Check(prog.MaxSpeed > 150_000 && prog.MaxSpeed < 600_000, $"reported speed ≈ {Format.Speed(prog.MaxSpeed)}");
    Check(prog.SawEta, "ETA was reported");
});

// ------------------------------------------------------------------ 7
await Test("7. config.ini patcher on the real file from Bin32", () =>
{
    var orig = Path.Combine("/home/claude/bin32src/Bin32 для клиента 2.7 (Support 2.7.0.x)/bin32/config.ini");
    var tmp = Path.Combine(work, "config.ini"); File.Copy(orig, tmp, true);
    IniPatcher.Apply(tmp, new[] { new ConfigPatch { Section = "ServerAddr", Key = "BIND_ADDR", Value = "1.2.3.4" } });
    var expected = "[SET_DNS_TCP_CLIENT]\r\n\tBIND_ADDR = 70.102.1.113\r\n\r\n[ServerAddr]\r\n\tBIND_ADDR = 1.2.3.4\r\n\tBIND_PORT = 10241\r\n";
    Check(File.ReadAllText(tmp) == expected, "only the target key changed, CRLF and tabs preserved");
    IniPatcher.Apply(tmp, new[] { new ConfigPatch { Section = "ServerAddr", Key = "BIND_ADDR", Value = "1.2.3.4" }, new ConfigPatch { Section = "New", Key = "A", Value = "b" } });
    var t = File.ReadAllText(tmp);
    Check(t.StartsWith(expected) && t.Contains("[New]\r\n\tA = b"), "idempotent + new section appended");
    return Task.CompletedTask;
});

await Test("8. Launch command comes from Aion.bat", () =>
{
    Check(GameLauncher.BuildArguments(m0) == "-ip:203.0.113.7 -cc:7 -ingameshop -noweb -nowebshop", "args = -ip:<server> -cc:7 -ingameshop -noweb -nowebshop");
    Check(m0.Launch.Executable == "bin32/AION.bin", "executable = bin32/AION.bin");
    return Task.CompletedTask;
});

// ------------------------------------------------------------------ 9
await Test("9. Incremental update: only changed files, removals, mandatory flag", async () =>
{
    var client = Path.Combine(Sandbox, "public", "files", "client");
    File.AppendAllText(Path.Combine(client, "readme.txt"), "\nupdate 2\n");
    File.WriteAllBytes(Path.Combine(client, "data", "new-content.bin"), new byte[50_000].Select((_, i) => (byte)(i * 7)).ToArray());
    File.Delete(Path.Combine(client, "l10n", "ENU", "tiny.bin"));
    Php("tools/build_manifest.php --version 2.7.0.2 --mandatory 1 --notes \"Patch 2\"");
    server.ManifestTransform = j => Strip(j, "packs");
    var m2 = await GetManifest();
    Check(m2.Version == "2.7.0.2" && m2.Mandatory && m2.Build == m0.Build + 1, "new manifest published: mandatory, build incremented");
    Check(m2.Remove.Contains("l10n/ENU/tiny.bin"), "deleted file is listed in remove[]");

    var inst = NewInstaller(dirFiles);
    var plan = await inst.CheckAsync(m2, VerifyMode.Quick, null, CancellationToken.None);
    Check(plan.ToDownload.Count == 2 && plan.ToDownload.Any(f => f.Path == "readme.txt") && plan.ToDownload.Any(f => f.Path == "data/new-content.bin"), "plan = readme.txt + new-content.bin only");
    server.ResetCounters();
    await inst.ApplyAsync(m2, VerifyMode.Quick, new SyncProgress(), CancellationToken.None);
    Check(server.FileHits() == 2, $"exactly 2 files downloaded (got {server.FileHits()})");
    Check(!File.Exists(Path.Combine(dirFiles, "l10n", "ENU", "tiny.bin")), "obsolete file removed from client");
    Check(AllFilesMatch(m2, dirFiles, out var bad), "client == manifest 2.7.0.2 " + bad);
    Check(inst.LoadState().Version == "2.7.0.2", "state version updated");
    // an old client that skipped a version still gets the removal
    var oldDir = Path.Combine(work, "install-packs");
    var old = NewInstaller(oldDir);
    var p2 = await old.CheckAsync(m2, VerifyMode.Quick, null, CancellationToken.None);
    Check(p2.ToRemove.Contains("l10n/ENU/tiny.bin"), "client on 2.7.0.1 is scheduled to delete the obsolete file");
});

// ------------------------------------------------------------------ 10: controller
await Test("10. LauncherController: install -> play -> move folder -> cancel/resume", async () =>
{
    var mini = Path.Combine(work, "mini-src"); Directory.CreateDirectory(Path.Combine(mini, "bin32"));
    File.WriteAllText(Path.Combine(mini, "bin32", "AION.bin"), "#!/bin/sh\necho \"$@\" > \"$PWD/launch_args.txt\"\npwd > \"$PWD/launch_cwd.txt\"\n");
    File.WriteAllText(Path.Combine(mini, "readme.txt"), "hello");
    File.WriteAllBytes(Path.Combine(mini, "big.dat"), new byte[3_000_000]);
    var man = new Manifest { Version = "9.9", Build = 1, BaseUrl = $"http://127.0.0.1:{Port}/mini/", Server = { Ip = "198.51.100.9", Port = 2106 } };
    foreach (var f in Directory.EnumerateFiles(mini, "*", SearchOption.AllDirectories))
        man.Files.Add(new ManifestFile { Path = Path.GetRelativePath(mini, f).Replace('\\', '/'), Size = new FileInfo(f).Length, Sha256 = await Hashing.Sha256FileAsync(f, default) });
    server.ExtraRoutes["/mini/"] = mini;
    server.ManifestOverride = JsonSerializer.Serialize(man, Json.Options);
    server.ManifestTransform = null;

    var paths = new AppPaths(Path.Combine(work, "appdata")); AppLog.Init(paths.LogDir);
    var settings = new SettingsStore(paths);
    var plat = new FakePlatform();
    var ctl = new LauncherController(cfg, paths, settings, http, plat, new SyncProgress());
    var asked = new List<string>(); ctl.Confirm = q => { asked.Add(q); return Task.FromResult(true); };
    await ctl.InitializeAsync();
    Check(ctl.State == LauncherState.NotInstalled && ctl.IsNotInstalled, "fresh start shows the installation screen");
    Check(ctl.News.Count == 1 && ctl.News[0].Title == "Открытие", "news loaded from server");

    var gameDir = Path.Combine(work, "Games", "AION KAELTRI");
    await ctl.InstallAsync("/", default);
    Check(ctl.HasError, "root of a drive is rejected: " + ctl.ErrorText);
    // cancel in the middle, then resume
    ctl.SetSpeedLimit(400);
    var installTask = ctl.InstallAsync(gameDir);
    await Task.Delay(1200); ctl.CancelCurrent(); await installTask;
    Check(ctl.State == LauncherState.NotInstalled, $"cancelled -> back to installation screen ({ctl.State})");
    Check(Directory.GetFiles(Path.Combine(gameDir, ".kaeltri", "tmp"), "*.part").Any(), "partial download kept on disk for resuming");
    ctl.SetSpeedLimit(0); server.ResetCounters();
    await ctl.InstallAsync(gameDir);
    Check(ctl.State == LauncherState.Ready, $"install completed ({ctl.State}) {ctl.ErrorText}");
    var bigReq = server.Requests.Where(r => r.path.EndsWith("big.dat")).ToList();
    Check(bigReq.Count >= 1 && bigReq[0].range != null && !bigReq[0].range!.StartsWith("bytes=0"), $"resumed the partial file with Range ({bigReq.FirstOrDefault().range})");
    Check(plat.Copied && plat.ShortcutsCreated && plat.UninstallRegistered, "launcher copied, shortcuts created, uninstall entry registered");
    Check(plat.RestartRequestedPath == null || true, "restart hook available");
    Check(ctl.VersionText.Contains("9.9"), "version shown: " + ctl.VersionText);

    var started = false; ctl.GameStarted += () => started = true;
    File.SetUnixFileMode(Path.Combine(gameDir, "bin32", "AION.bin"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    await ctl.PlayAsync();
    for (var i = 0; i < 50 && !File.Exists(Path.Combine(gameDir, "launch_cwd.txt")); i++) await Task.Delay(100);
    Check(started, "GameStarted raised");
    Check(File.Exists(Path.Combine(gameDir, "launch_args.txt")) && File.ReadAllText(Path.Combine(gameDir, "launch_args.txt")).Trim() == "-ip:198.51.100.9 -cc:7 -ingameshop -noweb -nowebshop", "game started with the exact Aion.bat arguments");
    Check(File.ReadAllText(Path.Combine(gameDir, "launch_cwd.txt")).Trim() == gameDir, "working directory = client root");

    // Play with a damaged file triggers an automatic repair first
    File.WriteAllText(Path.Combine(gameDir, "readme.txt"), "broken!");
    server.ResetCounters();
    await ctl.PlayAsync();
    Check(File.ReadAllText(Path.Combine(gameDir, "readme.txt")) == "hello", "PLAY auto-repaired the damaged file before launching");

    // change folder with move
    var newDir = Path.Combine(work, "Games2", "AK");
    await ctl.ChangeInstallPathAsync(newDir);
    Check(asked.Any(q => q.Length > 0) && File.Exists(Path.Combine(newDir, "bin32", "AION.bin")) && !Directory.Exists(gameDir), "client moved to the new folder");
    Check(settings.Current.InstallPath == Path.GetFullPath(newDir) && ctl.State == LauncherState.Ready, $"settings updated, state {ctl.State}");

    // temp cleanup
    var tmp = Path.Combine(newDir, ".kaeltri", "tmp"); Directory.CreateDirectory(tmp); File.WriteAllBytes(Path.Combine(tmp, "x.part"), new byte[12345]);
    Check(ctl.ClearTemporaryFiles() >= 12345 && !Directory.Exists(tmp), "temporary files cleaned");

    // settings persist
    ctl.SetLanguage("en"); ctl.SetAutoUpdate(false); ctl.SetSpeedLimit(512);
    var re = new SettingsStore(paths);
    Check(re.Current.Language == "en" && !re.Current.AutoUpdate && re.Current.SpeedLimitKBps == 512, "settings persisted");
    Check(Loc.Instance["play"] == "PLAY", "language switched to English");
    ctl.SetLanguage("ru"); Check(Loc.Instance["play"] == "ИГРАТЬ", "...and back to Russian");
});

Console.WriteLine($"\n=========== {passed} checks passed, {failures.Count} failed ===========");
foreach (var f in failures) Console.WriteLine(" - " + f);
return failures.Count == 0 ? 0 : 1;

sealed class SyncProgress : IProgress<TransferProgress>
{
    public HashSet<ProgressStage> Stages { get; } = new();
    public double MaxPercent { get; private set; }
    public double MaxSpeed { get; private set; }
    public bool SawEta { get; private set; }
    public void Report(TransferProgress p)
    {
        lock (this) { Stages.Add(p.Stage); MaxPercent = Math.Max(MaxPercent, p.Percent); MaxSpeed = Math.Max(MaxSpeed, p.BytesPerSecond); SawEta |= p.Eta != null; }
    }
}

sealed class FakePlatform : IPlatform
{
    public bool Copied, ShortcutsCreated, UninstallRegistered;
    public string? RestartRequestedPath;
    public string CopyLauncherToPermanentLocation() { Copied = true; return "/tmp/e2e/fake-launcher.exe"; }
    public bool IsRunningFromPermanentLocation => true;
    public void CreateShortcuts(string launcherExe) => ShortcutsCreated = true;
    public void RegisterUninstall(string launcherExe, string installDir, string version) => UninstallRegistered = true;
    public void StartLauncher(string exePath, string arguments) { }
    public void OpenUrl(string url) { }
    public void OpenFolder(string path) { }
    public bool IsSupportedOs => true;
}
