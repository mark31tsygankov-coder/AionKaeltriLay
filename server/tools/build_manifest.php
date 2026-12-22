<?php
// Использование:
//   php tools/build_manifest.php [--version 2.7.0.2] [--mandatory 0|1] [--notes "текст"] [--packs] [--chunk-mb 1000]
// Рекомендуется для больших клиентов (10+ ГБ): веб-панель может упереться в лимиты хостинга.
declare(strict_types=1);
if (PHP_SAPI !== 'cli') exit('CLI only');
require __DIR__ . '/../lib/bootstrap.php';
require __DIR__ . '/../lib/Builder.php';

$o = getopt('', ['version:', 'mandatory:', 'notes:', 'packs', 'chunk-mb:']);
$cfg = config();
if (isset($o['version'])) $cfg['version'] = (string)$o['version'];
if (isset($o['mandatory'])) $cfg['mandatory'] = $o['mandatory'] === '1';
if (isset($o['notes'])) $cfg['notes'] = (string)$o['notes'];
$log = fn(string $s) => fwrite(STDERR, $s . PHP_EOL);

if (isset($o['packs'])) {
    $cache = load_json(DATA_DIR . '/hashcache.json', []);
    [$files] = Builder::scan(CLIENT_DIR, $cache, $log);
    save_json(DATA_DIR . '/hashcache.json', $cache);
    $chunk = (int)($o['chunk-mb'] ?? 1000) * 1_000_000;
    $idx = Builder::buildPacks($files, $chunk, $log);
    echo 'Архивов: ' . count($idx) . PHP_EOL;
}
$m = Builder::publish($cfg, $log);
foreach ($m['_warnings'] as $w) echo "ВНИМАНИЕ: $w" . PHP_EOL;
printf("Опубликовано: версия %s, сборка %d, файлов %d, архивов %d\n", $m['version'], $m['build'], count($m['files']), count($m['packs']));
