using AionKaeltri.Core;

// AionKaeltriPublisher: строит manifest.json для папки клиента.
//   AionKaeltriPublisher build --client <папка> --version 2.7.0.1 [--out manifest.json] [--gzip] [--keep путь]...
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        AION KAELTRI Publisher — генератор manifest.json

        Использование:
          AionKaeltriPublisher build --client <папка клиента> --version <версия> [--out <manifest.json>] [--gzip] [--keep <путь>]...

        --client   папка, которая будет лежать на сервере как files/client/ (в ней bin32/, data/ и т.д.)
        --version  версия клиента (например 2.7.0.1)
        --out      куда записать manifest.json (по умолчанию <client>/../manifest.json)
        --gzip     создать рядом *.gz для файлов, которые реально сжимаются (лаунчер сам распакует)
        --keep     путь (относительно клиента), который не перезаписывать, если файл уже есть
                   (по умолчанию bin32/config.ini)
        """);
    return 0;
}

if (args[0] != "build") { Console.Error.WriteLine("Неизвестная команда. См. --help"); return 2; }

var o = new BuildOptions();
string? outPath = null; var keepCustom = false;
for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--client": o.ClientDir = args[++i]; break;
        case "--version": o.Version = args[++i]; break;
        case "--out": outPath = args[++i]; break;
        case "--gzip": o.Gzip = true; break;
        case "--keep": if (!keepCustom) { o.Keep.Clear(); keepCustom = true; } o.Keep.Add(args[++i].Replace('\\', '/')); break;
        default: Console.Error.WriteLine($"Неизвестный параметр {args[i]}"); return 2;
    }
}
if (o.ClientDir == "" || o.Version == "") { Console.Error.WriteLine("Нужны --client и --version"); return 2; }
outPath ??= System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(o.ClientDir).TrimEnd('/', '\\'))!, "manifest.json");

try
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var m = await ManifestBuilder.BuildAsync(o, s => Console.WriteLine("  " + s));
    File.WriteAllText(outPath, Json.Stringify(m));
    var gz = m.Files.Count(f => f.Gz);
    Console.WriteLine($"\nГотово за {sw.Elapsed:mm\\:ss}: {m.Files.Count} файлов ({m.Files.Sum(f => f.Size) / 1048576.0:F0} МБ), из них сжато gzip: {gz}");
    Console.WriteLine($"Манифест: {outPath}");
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine("Ошибка: " + ex.Message); return 1; }
