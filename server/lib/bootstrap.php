<?php
declare(strict_types=1);

define('ROOT', dirname(__DIR__));
define('DATA_DIR', ROOT . '/data');
define('PUBLIC_DIR', ROOT . '/public');
define('CLIENT_DIR', PUBLIC_DIR . '/files/client');
define('PACKS_DIR', PUBLIC_DIR . '/files/packs');
define('COMPONENTS_DIR', PUBLIC_DIR . '/files/components');
define('NEWS_IMG_DIR', PUBLIC_DIR . '/media/news');
define('JSON_FLAGS', JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRETTY_PRINT);

function load_json(string $file, mixed $default): mixed
{
    if (!is_file($file)) return $default;
    $d = json_decode((string)file_get_contents($file), true);
    return $d === null ? $default : $d;
}

function save_json(string $file, mixed $data): void
{
    $dir = dirname($file);
    if (!is_dir($dir)) mkdir($dir, 0755, true);
    $tmp = $file . '.' . bin2hex(random_bytes(4)) . '.tmp';
    if (file_put_contents($tmp, json_encode($data, JSON_FLAGS), LOCK_EX) === false) {
        throw new RuntimeException("Не удалось записать $file");
    }
    rename($tmp, $file);
}

function default_config(): array
{
    return [
        'public_url' => '',            // https://launcher.example.com/  (корень папки public)
        'admin_password_hash' => '',
        'version' => '2.7.0.1',
        'build' => 0,
        'mandatory' => false,
        'notes' => '',
        'server' => ['ip' => '127.0.0.1', 'port' => 2106],
        // Строка запуска взята из присланного Aion.bat клиента 2.7
        'launch' => [
            'executable' => 'bin32/AION.bin',
            'arguments' => '-ip:{ip} -cc:7 -ingameshop -noweb -nowebshop',
            'workingDirectory' => '',
        ],
        'config_patches' => [],        // [['file'=>'bin32/config.ini','section'=>'X','key'=>'Y','value'=>'Z']]
        'components' => [              // установщики компонентов лежат в public/files/components/
            ['id' => 'directx', 'name' => 'DirectX (d3dx9_38.dll)', 'file' => '', 'checkFile' => 'd3dx9_38.dll', 'args' => '/Q'],
        ],
    ];
}

function config(): array
{
    $cfg = load_json(DATA_DIR . '/config.json', []);
    return array_replace_recursive(default_config(), is_array($cfg) ? $cfg : []);
}

function save_config(array $cfg): void
{
    save_json(DATA_DIR . '/config.json', $cfg);
}

function public_url(array $cfg): string
{
    if (!empty($cfg['public_url'])) return rtrim($cfg['public_url'], '/') . '/';
    if (PHP_SAPI === 'cli') throw new RuntimeException('Укажите public_url в data/config.json (например https://example.com/)');
    $https = (!empty($_SERVER['HTTPS']) && $_SERVER['HTTPS'] !== 'off') || ($_SERVER['HTTP_X_FORWARDED_PROTO'] ?? '') === 'https';
    $base = rtrim(str_replace('\\', '/', dirname(dirname($_SERVER['SCRIPT_NAME'] ?? '/'))), '/');
    return ($https ? 'https' : 'http') . '://' . ($_SERVER['HTTP_HOST'] ?? 'localhost') . $base . '/';
}

function h(?string $s): string
{
    return htmlspecialchars((string)$s, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
}

function is_safe_relative(string $p): bool
{
    $p = str_replace('\\', '/', $p);
    if ($p === '' || $p[0] === '/') return false;
    foreach (explode('/', $p) as $seg) {
        if ($seg === '' || $seg === '.' || $seg === '..') return false;
        if (preg_match('/[<>"|?*:\x00-\x1f]/', $seg)) return false;
        if (str_ends_with($seg, ' ') || str_ends_with($seg, '.')) return false;
    }
    return strtolower(explode('/', $p)[0]) !== '.kaeltri';
}
