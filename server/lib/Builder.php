<?php
declare(strict_types=1);

/** Scans public/files/client, hashes files (SHA-256, cached) and writes data/manifest.json. */
final class Builder
{
    private const IGNORE = ['.gitkeep', 'thumbs.db', '.ds_store', 'desktop.ini'];

    /** @return array{0: list<array{path:string,size:int,sha256:string}>, 1: list<string>} files and warnings */
    public static function scan(string $dir, array &$cache, ?callable $log = null): array
    {
        $files = [];
        $warn = [];
        $seen = [];
        if (!is_dir($dir)) return [[], ["Папка не найдена: $dir"]];
        $it = new RecursiveIteratorIterator(new RecursiveDirectoryIterator($dir, FilesystemIterator::SKIP_DOTS));
        foreach ($it as $f) {
            if (!$f->isFile()) continue;
            $rel = str_replace('\\', '/', substr($f->getPathname(), strlen($dir) + 1));
            $base = strtolower(basename($rel));
            if (in_array($base, self::IGNORE, true) || str_ends_with($base, '.part') || str_starts_with($rel, '__MACOSX/') || str_starts_with($base, '._')) continue;
            if (!is_safe_relative($rel)) { $warn[] = "Пропущен файл с недопустимым именем: $rel"; continue; }
            $size = $f->getSize();
            $mtime = $f->getMTime();
            if (isset($cache[$rel]) && $cache[$rel]['size'] === $size && $cache[$rel]['mtime'] === $mtime) {
                $sha = $cache[$rel]['sha256'];
            } else {
                if ($log) $log("SHA-256: $rel");
                $sha = hash_file('sha256', $f->getPathname());
                $cache[$rel] = ['size' => $size, 'mtime' => $mtime, 'sha256' => $sha];
            }
            $seen[$rel] = true;
            $files[] = ['path' => $rel, 'size' => $size, 'sha256' => $sha];
        }
        foreach (array_keys($cache) as $k) if (!isset($seen[$k])) unset($cache[$k]);
        usort($files, fn($a, $b) => strcmp($a['path'], $b['path']));
        return [$files, $warn];
    }

    /** Builds archives for the first installation. Returns the pack index. */
    public static function buildPacks(array $files, int $chunkBytes = 1_000_000_000, ?callable $log = null): array
    {
        if (!class_exists('ZipArchive')) throw new RuntimeException('Для сборки архивов нужно расширение PHP zip');
        if (!is_dir(PACKS_DIR)) mkdir(PACKS_DIR, 0755, true);
        foreach (glob(PACKS_DIR . '/client-part-*.zip') ?: [] as $old) @unlink($old);

        $groups = [];
        $cur = [];
        $curSize = 0;
        foreach ($files as $f) {
            if ($cur && $curSize + $f['size'] > $chunkBytes) { $groups[] = $cur; $cur = []; $curSize = 0; }
            $cur[] = $f;
            $curSize += $f['size'];
        }
        if ($cur) $groups[] = $cur;

        $index = [];
        foreach ($groups as $i => $group) {
            $name = sprintf('client-part-%03d.zip', $i + 1);
            $path = PACKS_DIR . '/' . $name;
            $tmp = $path . '.tmp';
            @unlink($tmp);
            $zip = new ZipArchive();
            if ($zip->open($tmp, ZipArchive::CREATE | ZipArchive::OVERWRITE) !== true) throw new RuntimeException("Не удалось создать $name");
            foreach ($group as $f) {
                $zip->addFile(CLIENT_DIR . '/' . $f['path'], $f['path']);
                $zip->setCompressionName($f['path'], $f['size'] > 50_000_000 ? ZipArchive::CM_STORE : ZipArchive::CM_DEFLATE);
            }
            if ($log) $log("Архив $name: " . count($group) . ' файл(ов)');
            if (!$zip->close()) throw new RuntimeException("Не удалось записать $name");
            rename($tmp, $path);
            $index[] = ['name' => $name, 'size' => filesize($path), 'sha256' => hash_file('sha256', $path)];
        }
        save_json(DATA_DIR . '/packs.json', $index);
        return $index;
    }

    /** Publishes a new manifest. Hashes are cached, so re-publishing without file changes is instant. */
    public static function publish(array $cfg, ?callable $log = null): array
    {
        $cache = load_json(DATA_DIR . '/hashcache.json', []);
        [$files, $warnings] = self::scan(CLIENT_DIR, $cache, $log);
        save_json(DATA_DIR . '/hashcache.json', $cache);
        if (!$files) throw new RuntimeException('Папка public/files/client пуста. Положите туда клиент игры.');

        // cumulative list of files that clients must delete
        $removed = load_json(DATA_DIR . '/removed.json', []);
        $prev = load_json(DATA_DIR . '/manifest.json', null);
        $now = array_column($files, 'path');
        $nowSet = array_flip($now);
        if (is_array($prev)) {
            foreach ($prev['files'] ?? [] as $pf) if (!isset($nowSet[$pf['path']])) $removed[] = $pf['path'];
        }
        $removed = array_values(array_unique(array_filter($removed, fn($p) => !isset($nowSet[$p]))));
        save_json(DATA_DIR . '/removed.json', $removed);

        $preserve = [];
        foreach ($cfg['config_patches'] as $p) $preserve[strtolower(str_replace('\\', '/', $p['file']))] = true;
        foreach ($files as &$f) if (isset($preserve[strtolower($f['path'])])) $f['preserve'] = true;
        unset($f);

        $base = public_url($cfg);
        $components = [];
        foreach ($cfg['components'] as $c) {
            $file = basename((string)($c['file'] ?? ''));
            $full = COMPONENTS_DIR . '/' . $file;
            if ($file === '' || !is_file($full)) continue;
            $components[] = [
                'id' => (string)$c['id'], 'name' => (string)$c['name'], 'checkFile' => (string)$c['checkFile'],
                'url' => $base . 'files/components/' . rawurlencode($file),
                'size' => filesize($full), 'sha256' => hash_file('sha256', $full), 'args' => (string)($c['args'] ?? ''),
            ];
        }

        $packs = [];
        foreach (load_json(DATA_DIR . '/packs.json', []) as $p) {
            if (is_file(PACKS_DIR . '/' . $p['name'])) $packs[] = $p;
        }

        $cfg['build'] = (int)$cfg['build'] + 1;
        $manifest = [
            'schemaVersion' => 1,
            'version' => $cfg['version'],
            'build' => $cfg['build'],
            'mandatory' => (bool)$cfg['mandatory'],
            'notes' => $cfg['notes'],
            'baseUrl' => $base . 'files/client/',
            'packsBaseUrl' => $base . 'files/packs/',
            'files' => $files,
            'packs' => $packs,
            'remove' => $removed,
            'components' => $components,
            'launch' => $cfg['launch'],
            'server' => ['ip' => $cfg['server']['ip'], 'port' => (int)$cfg['server']['port']],
            'configPatches' => array_values($cfg['config_patches']),
        ];
        save_json(DATA_DIR . '/manifest.json', $manifest);
        save_json(DATA_DIR . '/versions/manifest-' . sprintf('%06d', $cfg['build']) . '-' . preg_replace('/[^0-9A-Za-z._-]/', '_', $cfg['version']) . '.json', $manifest);
        save_config($cfg);
        $manifest['_warnings'] = $warnings;
        return $manifest;
    }
}
