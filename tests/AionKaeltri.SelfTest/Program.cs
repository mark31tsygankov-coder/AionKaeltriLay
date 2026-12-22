using System.Net;
using System.Security.Cryptography;
using AionKaeltri.Core;

if (args.Length >= 3 && args[0] == "e2e")
{
    // Сквозной тест против реального сервера: конфигурация -> манифест -> установка -> проверка
    AppPaths.DataDir = Path.Combine(Path.GetTempPath(), "ak-e2e-appdata");
    var api = new ApiClient(args[1]); var ct0 = CancellationToken.None;
    var (c, off) = await api.GetConfigAsync(ct0);
    var m = await api.GetManifestAsync(c, ct0, false);
    Console.WriteLine($"Конфиг: клиент {c.ClientVersion}, offline={off}; манифест {m.Version}: {m.Files.Count} файлов");
    var u = new ClientUpdater(args[2]); var plan0 = await u.ScanAsync(m, ScanMode.Quick, ct0);
    Console.WriteLine($"К загрузке: {plan0.ToDownload.Count}"); await u.ApplyAsync(plan0, c, ct0);
    var plan1 = await new ClientUpdater(args[2]).ScanAsync(m, ScanMode.Full, ct0);
    Console.WriteLine($"Полная проверка после установки: проблем {plan1.ToDownload.Count}");
    Console.WriteLine("Аргументы запуска: " + GameLauncher.BuildArguments(c.Game));
    return plan1.IsEmpty ? 0 : 1;
}
// Самотест ядра лаунчера: локальный HTTP-сервер с поддержкой Range + реальные скачивание/докачка/ремонт/обновление.
var pass = 0; var fail = 0;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}"); if (ok) pass++; else fail++; }

var tmp = Path.Combine(Path.GetTempPath(), "ak-selftest-" + Guid.NewGuid().ToString("N")[..8]);
var srvDir = Path.Combine(tmp, "server", "client"); var inst = Path.Combine(tmp, "install");
Directory.CreateDirectory(srvDir);
AppPaths.DataDir = Path.Combine(tmp, "appdata"); Log.Init(AppPaths.LogDir);
var rnd = new Random(1);
void Make(string rel, int size, bool compressible = false)
{
    var p = Path.Combine(srvDir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
    var b = new byte[size];
    if (compressible) for (var i = 0; i < size; i++) b[i] = (byte)(i % 7); else rnd.NextBytes(b);
    File.WriteAllBytes(p, b);
}
Make("bin32/AION.bin", 300_000); Make("bin32/Game.dll", 1_500_000, true); Make("bin32/config.ini", 120, true);
File.WriteAllText(Path.Combine(srvDir, "bin32/config.ini"), "[SET_DNS_TCP_CLIENT]\r\n\tBIND_ADDR = 70.102.1.113\r\n\r\n[ServerAddr]\r\n\tBIND_ADDR = 222.231.10.116\r\n\tBIND_PORT = 10241\r\n");
Make("data/big.pak", 6_000_000); Make("L10N/ENU/strings.xml", 80_000, true);

// ---- HTTP-сервер с Range; режим «оборвать соединение после N байт» для теста докачки ----
var port = 18000 + new Random().Next(1000);
var listener = new HttpListener(); listener.Prefixes.Add($"http://127.0.0.1:{port}/"); listener.Start();
long dropAfter = 0; var requests = new List<string>(); var rangeSeen = false; var ignoreRange = false;
_ = Task.Run(async () =>
{
    while (listener.IsListening)
    {
        HttpListenerContext c; try { c = await listener.GetContextAsync(); } catch { break; }
        _ = Task.Run(async () =>
        {
            try
            {
                var rel = Uri.UnescapeDataString(c.Request.Url!.AbsolutePath.TrimStart('/'));
                lock (requests) requests.Add(rel);
                var path = Path.Combine(tmp, "server", rel);
                if (!File.Exists(path)) { c.Response.StatusCode = 404; c.Response.Close(); return; }
                var data = await File.ReadAllBytesAsync(path); long start = 0;
                var rh = c.Request.Headers["Range"];
                if (rh != null && !ignoreRange)
                {
                    rangeSeen = true;
                    start = long.Parse(rh.Replace("bytes=", "").Split('-')[0]);
                    if (start >= data.Length) { c.Response.StatusCode = 416; c.Response.Close(); return; }
                    c.Response.StatusCode = 206;
                    c.Response.Headers["Content-Range"] = $"bytes {start}-{data.Length - 1}/{data.Length}";
                }
                var len = data.Length - start;
                c.Response.ContentLength64 = len;
                if (dropAfter > 0 && len > dropAfter)
                {
                    await c.Response.OutputStream.WriteAsync(data.AsMemory((int)start, (int)dropAfter));
                    await c.Response.OutputStream.FlushAsync();
                    dropAfter = 0; c.Response.Abort(); return;
                }
                await c.Response.OutputStream.WriteAsync(data.AsMemory((int)start));
                c.Response.Close();
            }
            catch { try { c.Response.Abort(); } catch { } }
        });
    }
});
var Base = $"http://127.0.0.1:{port}/client";
var cfg = new ServerConfig { ClientVersion = "1", FilesBaseUrl = Base, ManifestUrl = $"http://127.0.0.1:{port}/manifest.json" };

ClientManifest Build(string ver, bool gzip) =>
    ManifestBuilder.BuildAsync(new BuildOptions { ClientDir = srvDir, Version = ver, Gzip = gzip }).GetAwaiter().GetResult();
var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));

// 1. Манифест + gzip
var man = Build("1", true);
Check("манифест: 5 файлов", man.Files.Count == 5, $"({man.Files.Count})");
Check("gzip только для сжимаемых", man.Files.Single(f => f.Path == "bin32/Game.dll").Gz && !man.Files.Single(f => f.Path == "data/big.pak").Gz);
Check("config.ini помечен keep", man.Files.Single(f => f.Path == "bin32/config.ini").Keep);

// 2. Полная установка
var up = new ClientUpdater(inst); var lastP = default(UpdateProgress); var maxSpeed = 0.0;
up.Progress = new Progress<UpdateProgress>(p => { lastP = p; maxSpeed = Math.Max(maxSpeed, p.SpeedBps); });
var plan = await up.ScanAsync(man, ScanMode.Quick, cts.Token);
Check("чистая папка: все 5 файлов к загрузке", plan.ToDownload.Count == 5);
await up.ApplyAsync(plan, cfg, cts.Token);
await Task.Delay(300);
bool AllMatch(ClientManifest m) => m.Files.All(f => f.Keep || (File.Exists(Path.Combine(inst, f.Path)) && Hashing.Eq(Hashing.Sha256FileAsync(Path.Combine(inst, f.Path)).Result, f.Sha256)));
Check("установка: все файлы совпали по SHA-256", AllMatch(man));
Check("прогресс дошёл до конца", lastP is { Phase: Phase.Done });
Check("повторная быстрая проверка: ничего не качаем", (await new ClientUpdater(inst).ScanAsync(man, ScanMode.Quick, cts.Token)).IsEmpty);
Check("повторная полная проверка: ничего не качаем", (await new ClientUpdater(inst).ScanAsync(man, ScanMode.Full, cts.Token)).IsEmpty);

// 3. Ремонт повреждённого и удалённого файла
File.WriteAllBytes(Path.Combine(inst, "bin32/AION.bin"), new byte[300_000]);            // тот же размер, другой контент
File.Delete(Path.Combine(inst, "L10N/ENU/strings.xml"));
var up2 = new ClientUpdater(inst);
var plan2 = await up2.ScanAsync(man, ScanMode.Full, cts.Token);
Check("полная проверка находит повреждённый и удалённый файл", plan2.ToDownload.Count == 2, string.Join("; ", plan2.Reasons));
lock (requests) requests.Clear();
await up2.ApplyAsync(plan2, cfg, cts.Token);
Check("ремонт восстановил файлы", AllMatch(man));
Check("при ремонте скачаны только 2 файла", requests.Count == 2, string.Join(",", requests));

// 4. Keep-файл: локальные правки не затираются
var ini = Path.Combine(inst, "bin32/config.ini");
var patched = IniPatcher.Apply(ini, new() { ["ServerAddr"] = new() { ["BIND_ADDR"] = "10.0.0.5", ["NEW_KEY"] = "1" } });
var txt = File.ReadAllText(ini);
Check("IniPatcher меняет ключ и добавляет новый", patched && txt.Contains("BIND_ADDR = 10.0.0.5") && txt.Contains("NEW_KEY = 1") && txt.Contains("70.102.1.113"));
Check("Keep: изменённый config.ini не считается повреждённым", (await new ClientUpdater(inst).ScanAsync(man, ScanMode.Full, cts.Token)).IsEmpty);

// 5. Дифф-обновление: меняем один файл на сервере
Make("bin32/Game.dll", 1_600_000, true);
var man2 = Build("2", true);
lock (requests) requests.Clear();
var up3 = new ClientUpdater(inst);
var plan3 = await up3.ScanAsync(man2, ScanMode.Quick, cts.Token);
Check("обновление: только изменённый файл в плане", plan3.ToDownload.Count == 1 && plan3.ToDownload[0].Path == "bin32/Game.dll");
await up3.ApplyAsync(plan3, cfg, cts.Token);
Check("обновление применено", AllMatch(man2));
Check("скачан только .gz изменённого файла", requests.Count == 1 && requests[0].EndsWith("Game.dll.gz"), string.Join(",", requests));

// 6. Докачка после обрыва соединения
Make("data/resume.pak", 5_000_000);
var man3 = Build("3", false);
var up4 = new ClientUpdater(inst);
var plan4 = await up4.ScanAsync(man3, ScanMode.Quick, cts.Token);
Check("новый файл в плане", plan4.ToDownload.Count == 1 && plan4.ToDownload[0].Path == "data/resume.pak");
dropAfter = 2_000_000; rangeSeen = false;
await up4.ApplyAsync(plan4, cfg, cts.Token);
Check("докачка после обрыва: файл целый", AllMatch(man3));
Check("докачка шла через Range", rangeSeen);

// 6b. Докачка с уже существующей .akpart (после «перезапуска»)
Make("data/resume2.pak", 4_000_000);
var man3b = Build("3b", false);
var partPath = Path.Combine(inst, "data/resume2.pak" + PathSafety.PartExt);
Directory.CreateDirectory(Path.GetDirectoryName(partPath)!);
File.WriteAllBytes(partPath, File.ReadAllBytes(Path.Combine(srvDir, "data/resume2.pak")).AsSpan(0, 1_500_000).ToArray());
rangeSeen = false;
var up5 = new ClientUpdater(inst);
var plan5 = await up5.ScanAsync(man3b, ScanMode.Quick, cts.Token);
await up5.ApplyAsync(plan5, cfg, cts.Token);
Check("докачка из .akpart после перезапуска", AllMatch(man3b) && rangeSeen);

// 6c. Сервер без поддержки Range
Make("data/norange.pak", 2_000_000);
var man3c = Build("3c", false);
var partPath2 = Path.Combine(inst, "data/norange.pak" + PathSafety.PartExt);
File.WriteAllBytes(partPath2, new byte[700_000]);   // мусорный кусок
ignoreRange = true;
var up6 = new ClientUpdater(inst);
await up6.ApplyAsync(await up6.ScanAsync(man3c, ScanMode.Quick, cts.Token), cfg, cts.Token);
ignoreRange = false;
Check("сервер игнорирует Range: файл всё равно корректен", AllMatch(man3c));

// 7. Скачанный файл с неверным SHA-256 не принимается
Make("data/bad.pak", 100_000);
var man4 = Build("4", false);
man4.Files.Single(f => f.Path == "data/bad.pak").Sha256 = new string('0', 64);
var up7 = new ClientUpdater(inst);
var errMsg = "";
try { await up7.ApplyAsync(await up7.ScanAsync(man4, ScanMode.Quick, cts.Token), cfg, cts.Token); } catch (UpdateException ex) { errMsg = ex.Message; }
Check("неверный SHA-256: установка отклонена", errMsg.Contains("SHA-256") && !File.Exists(Path.Combine(inst, "data/bad.pak")), errMsg);

// 8. Безопасность путей и URL
bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } }
Check("path traversal ../ отклонён", Throws(() => PathSafety.Resolve(inst, "../evil.dll")));
Check("абсолютный путь отклонён", Throws(() => PathSafety.Resolve(inst, "C:/Windows/x.dll")) && Throws(() => PathSafety.Resolve(inst, "/etc/passwd")));
Check("вложенный ../ отклонён", Throws(() => PathSafety.Resolve(inst, "bin32/../../x")));
Check("http не-localhost отклонён", Throws(() => PathSafety.EnsureSecureUrl("http://example.com/x")));
Check("https и loopback разрешены", !Throws(() => PathSafety.EnsureSecureUrl("https://example.com/x")) && !Throws(() => PathSafety.EnsureSecureUrl("http://127.0.0.1:1/x")));

// 9. Ограничение скорости: ~1 МБ при лимите 500 КБ/с должен занять ≥ ~1.5 c
Make("data/slow.pak", 1_000_000);
var man5 = Build("5", false);
var up8 = new ClientUpdater(inst); up8.Limiter.LimitBytesPerSec = () => 500 * 1024;
var sw = System.Diagnostics.Stopwatch.StartNew();
await up8.ApplyAsync(up8.ScanAsync(man5, ScanMode.Quick, cts.Token).Result, cfg, cts.Token);
sw.Stop();
Check("лимит скорости работает", sw.Elapsed.TotalSeconds >= 1.4 && AllMatch(man5), $"({sw.Elapsed.TotalSeconds:F1} c)");

// 10. Отмена и продолжение
Make("data/cancel.pak", 3_000_000);
var man6 = Build("6", false);
var up9 = new ClientUpdater(inst); up9.Limiter.LimitBytesPerSec = () => 400 * 1024;
using (var cc = new CancellationTokenSource(TimeSpan.FromMilliseconds(900)))
{
    var cancelled = false;
    try { await up9.ApplyAsync(await up9.ScanAsync(man6, ScanMode.Quick, cts.Token), cfg, cc.Token); } catch (OperationCanceledException) { cancelled = true; }
    var partLen = File.Exists(Path.Combine(inst, "data/cancel.pak" + PathSafety.PartExt)) ? new FileInfo(Path.Combine(inst, "data/cancel.pak" + PathSafety.PartExt)).Length : 0;
    Check("отмена сохраняет частичный файл для докачки", cancelled && partLen > 0, $"({partLen} байт)");
}
var up10 = new ClientUpdater(inst);
await up10.ApplyAsync(await up10.ScanAsync(man6, ScanMode.Quick, cts.Token), cfg, cts.Token);
Check("продолжение после отмены", AllMatch(man6));

// 11. Очистка временных файлов
File.WriteAllBytes(Path.Combine(inst, "x.pak" + PathSafety.PartExt), new byte[1000]);
Check("очистка временных файлов", ClientUpdater.CleanTemp(inst) >= 1000 && !File.Exists(Path.Combine(inst, "x.pak" + PathSafety.PartExt)));

// 12. Аргументы запуска — как в оригинальном Aion.bat
Check("аргументы запуска как в Aion.bat",
    GameLauncher.BuildArguments(new GameInfo { Ip = "127.0.0.1" }) == "-ip:127.0.0.1 -cc:7 -ingameshop -noweb -nowebshop");
bool ThrowsArg(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }
Check("инъекция в аргументы отклонена", ThrowsArg(() => GameLauncher.BuildArguments(new GameInfo { Ip = "1.1.1.1 & calc" })) && ThrowsArg(() => GameLauncher.BuildArguments(new GameInfo { Ip = "1.1.1.1", Args = "-x & del" })));

listener.Stop();
try { Directory.Delete(tmp, true); } catch { }
Console.WriteLine($"\nИтого: {pass} пройдено, {fail} провалено");
return fail == 0 ? 0 : 1;
