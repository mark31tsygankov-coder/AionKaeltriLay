<?php
declare(strict_types=1);
// Каталог данных. Лучше держать ВНЕ веб-корня; если хостинг этого не позволяет — оставьте как есть (в data/ лежит .htaccess с запретом).
const DATA_DIR = __DIR__ . '/../../data';
const FILES_DIR = __DIR__ . '/../files';
const UPLOAD_DIR = __DIR__ . '/../uploads';

function base_url(): string {
    $cfg = read_json('config.json', []);
    if (!empty($cfg['publicUrl'])) return rtrim($cfg['publicUrl'], '/');
    $https = (!empty($_SERVER['HTTPS']) && $_SERVER['HTTPS'] !== 'off') || ($_SERVER['HTTP_X_FORWARDED_PROTO'] ?? '') === 'https';
    $dir = rtrim(str_replace('\\', '/', dirname(dirname($_SERVER['SCRIPT_NAME'] ?? '/api/x.php'))), '/');
    return ($https ? 'https' : 'http') . '://' . ($_SERVER['HTTP_HOST'] ?? 'localhost') . $dir;
}

function read_json(string $name, $default) {
    $p = DATA_DIR . '/' . $name;
    if (!is_file($p)) return $default;
    $d = json_decode((string)file_get_contents($p), true);
    return is_array($d) ? $d : $default;
}

function write_json(string $name, $data): void {
    if (!is_dir(DATA_DIR)) mkdir(DATA_DIR, 0750, true);
    $p = DATA_DIR . '/' . $name;
    $tmp = $p . '.tmp' . bin2hex(random_bytes(3));
    file_put_contents($tmp, json_encode($data, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRETTY_PRINT), LOCK_EX);
    rename($tmp, $p);
}

function json_out($data, int $code = 200): never {
    http_response_code($code);
    header('Content-Type: application/json; charset=utf-8');
    header('Cache-Control: no-cache');
    header('Access-Control-Allow-Origin: *');
    echo json_encode($data, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
    exit;
}

/** Полная конфигурация для лаунчера: значения из data/config.json + разумные значения по умолчанию. */
function build_launcher_config(): array {
    $c = read_json('config.json', []);
    $base = base_url();
    $manifestFile = FILES_DIR . '/manifest.json';
    $mver = '';
    if (is_file($manifestFile)) { $m = json_decode((string)file_get_contents($manifestFile), true); $mver = (string)($m['version'] ?? ''); }
    $g = $c['game'] ?? [];
    $l = $c['launcher'] ?? [];
    return [
        'clientVersion' => (string)($c['clientVersion'] ?? '') !== '' ? (string)$c['clientVersion'] : $mver,
        'mandatory'     => (bool)($c['mandatory'] ?? false),
        'game' => [
            'ip'   => (string)($g['ip'] ?? '127.0.0.1'),
            'port' => (int)($g['port'] ?? 2106),
            'args' => (string)($g['args'] ?? '-cc:7 -ingameshop -noweb -nowebshop'),
        ],
        'manifestUrl'  => (string)($c['manifestUrl'] ?? '') !== '' ? $c['manifestUrl'] : $base . '/files/manifest.json',
        'filesBaseUrl' => (string)($c['filesBaseUrl'] ?? '') !== '' ? $c['filesBaseUrl'] : $base . '/files/client',
        'launcher' => [
            'version'   => (string)($l['version'] ?? ''),
            'url'       => (string)($l['url'] ?? '') !== '' ? $l['url'] : $base . '/files/launcher/AionKaeltriLauncher.exe',
            'sha256'    => (string)($l['sha256'] ?? ''),
            'mandatory' => (bool)($l['mandatory'] ?? false),
        ],
        'links' => [
            'site'    => (string)($c['links']['site'] ?? ''),
            'discord' => (string)($c['links']['discord'] ?? ''),
        ],
        'configIni' => (object)($c['configIni'] ?? []),
        'changelog' => array_values($c['changelog'] ?? []),
        'directX'   => ['url' => (string)($c['directX']['url'] ?? ''), 'sha256' => (string)($c['directX']['sha256'] ?? '')],
    ];
}
