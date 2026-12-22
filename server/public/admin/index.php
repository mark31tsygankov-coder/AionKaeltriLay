<?php
declare(strict_types=1);
require __DIR__ . '/../inc/bootstrap.php';

session_name('akadmin');
session_set_cookie_params(['httponly' => true, 'samesite' => 'Strict', 'secure' => !empty($_SERVER['HTTPS'])]);
session_start();

function h($s): string { return htmlspecialchars((string)$s, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8'); }
function csrf(): string { return $_SESSION['csrf'] ??= bin2hex(random_bytes(16)); }
function check_csrf(): void { if (!hash_equals($_SESSION['csrf'] ?? '', (string)($_POST['csrf'] ?? ''))) { http_response_code(400); exit('Неверный CSRF-токен'); } }
function flash(string $m): void { $_SESSION['flash'] = $m; }
function go(string $tab): never { header('Location: index.php?tab=' . urlencode($tab)); exit; }

$admin = read_json('admin.json', []);
$msg = '';

// ---------- первичная настройка и вход ----------
if (empty($admin['hash'])) {
    if ($_SERVER['REQUEST_METHOD'] === 'POST' && isset($_POST['setup'])) {
        $p = (string)($_POST['password'] ?? '');
        if (strlen($p) < 10) $msg = 'Пароль должен быть не короче 10 символов.';
        else { write_json('admin.json', ['hash' => password_hash($p, PASSWORD_DEFAULT)]); $_SESSION['auth'] = true; go('server'); }
    }
    page_start('Первичная настройка');
    echo '<div class="box narrow"><h1>Создайте пароль администратора</h1>' . ($msg ? '<p class="err">' . h($msg) . '</p>' : '') .
         '<form method="post"><input type="password" name="password" placeholder="Пароль (10+ символов)" required autofocus>' .
         '<button name="setup" value="1">Сохранить</button></form></div>';
    page_end(); exit;
}

if (isset($_GET['logout'])) { session_destroy(); header('Location: index.php'); exit; }

if (empty($_SESSION['auth'])) {
    $fails = read_json('login_fail.json', []);
    $ip = $_SERVER['REMOTE_ADDR'] ?? '?';
    $fails = array_filter($fails, fn($t) => is_array($t) && end($t) > time() - 600);
    $recent = $fails[$ip] ?? [];
    if ($_SERVER['REQUEST_METHOD'] === 'POST' && isset($_POST['login'])) {
        if (count($recent) >= 5) $msg = 'Слишком много попыток. Подождите 10 минут.';
        elseif (password_verify((string)($_POST['password'] ?? ''), $admin['hash'])) {
            session_regenerate_id(true); $_SESSION['auth'] = true; unset($fails[$ip]); write_json('login_fail.json', $fails); go('server');
        } else { $recent[] = time(); $fails[$ip] = $recent; write_json('login_fail.json', $fails); $msg = 'Неверный пароль.'; }
    }
    page_start('Вход');
    echo '<div class="box narrow"><h1>Вход</h1>' . ($msg ? '<p class="err">' . h($msg) . '</p>' : '') .
         '<form method="post"><input type="password" name="password" placeholder="Пароль" required autofocus><button name="login" value="1">Войти</button></form></div>';
    page_end(); exit;
}

// ---------- действия ----------
$tab = $_GET['tab'] ?? 'server';
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    check_csrf();
    $cfg = read_json('config.json', []);
    $act = (string)($_POST['action'] ?? '');

    if ($act === 'save_server') {
        $ip = trim((string)$_POST['ip']);
        if (!preg_match('/^[A-Za-z0-9.\-:]+$/', $ip)) { flash('Некорректный адрес сервера.'); go('server'); }
        $args = trim((string)$_POST['args']);
        if (preg_match('/[&|<>"`]/', $args)) { flash('Недопустимые символы в параметрах запуска.'); go('server'); }
        $cfg['game'] = ['ip' => $ip, 'port' => (int)$_POST['port'], 'args' => $args];
        $cfg['links'] = ['site' => trim((string)$_POST['site']), 'discord' => trim((string)$_POST['discord'])];
        $cfg['publicUrl'] = trim((string)$_POST['publicUrl']);
        $cfg['filesBaseUrl'] = trim((string)$_POST['filesBaseUrl']);
        $cfg['manifestUrl'] = trim((string)$_POST['manifestUrl']);
        // правки config.ini: строки вида Секция|Ключ=Значение
        $ini = [];
        foreach (preg_split('/\r?\n/', (string)$_POST['configIni']) as $line) {
            $line = trim($line); if ($line === '') continue;
            if (preg_match('/^([^|=]+)\|([^=]+)=(.*)$/', $line, $m)) $ini[trim($m[1])][trim($m[2])] = trim($m[3]);
        }
        $cfg['configIni'] = $ini;
        write_json('config.json', $cfg); flash('Настройки сохранены.'); go('server');
    }
    if ($act === 'save_updates') {
        $cfg['clientVersion'] = trim((string)$_POST['clientVersion']);
        $cfg['mandatory'] = isset($_POST['mandatory']);
        $cfg['launcher'] = [
            'version' => trim((string)$_POST['lver']), 'url' => trim((string)$_POST['lurl']),
            'sha256' => strtolower(trim((string)$_POST['lsha'])), 'mandatory' => isset($_POST['lmandatory']),
        ];
        $cfg['directX'] = ['url' => trim((string)$_POST['dxurl']), 'sha256' => strtolower(trim((string)$_POST['dxsha']))];
        write_json('config.json', $cfg); flash('Параметры обновлений сохранены.'); go('updates');
    }
    if ($act === 'hash_launcher') {
        $f = FILES_DIR . '/launcher/AionKaeltriLauncher.exe';
        if (!is_file($f)) { flash('Файл files/launcher/AionKaeltriLauncher.exe не найден.'); go('updates'); }
        $cfg['launcher']['sha256'] = hash_file('sha256', $f); write_json('config.json', $cfg);
        flash('SHA-256 лаунчера пересчитан.'); go('updates');
    }
    if ($act === 'add_changelog') {
        $cfg['changelog'] ??= [];
        array_unshift($cfg['changelog'], ['version' => trim((string)$_POST['cver']), 'date' => trim((string)$_POST['cdate']) ?: date('Y-m-d'), 'text' => trim((string)$_POST['ctext'])]);
        $cfg['changelog'] = array_slice($cfg['changelog'], 0, 30);
        write_json('config.json', $cfg); flash('Запись добавлена.'); go('updates');
    }
    if ($act === 'del_changelog') {
        $i = (int)$_POST['idx']; if (isset($cfg['changelog'][$i])) array_splice($cfg['changelog'], $i, 1);
        write_json('config.json', $cfg); go('updates');
    }
    if ($act === 'save_news') {
        $news = read_json('news.json', []);
        $id = (string)($_POST['id'] ?? '');
        $item = ['id' => $id !== '' ? $id : bin2hex(random_bytes(6)), 'title' => trim((string)$_POST['title']),
                 'summary' => trim((string)$_POST['summary']), 'date' => trim((string)$_POST['date']) ?: date('Y-m-d'),
                 'url' => trim((string)$_POST['url']), 'image' => ''];
        if ($item['title'] === '') { flash('Укажите заголовок.'); go('news'); }
        if ($item['url'] !== '' && !preg_match('#^https://#', $item['url'])) { flash('Ссылка на полную новость должна начинаться с https://'); go('news'); }
        $idx = null; foreach ($news as $k => $n) if ($n['id'] === $item['id']) $idx = $k;
        if ($idx !== null) $item['image'] = $news[$idx]['image'] ?? '';
        if (!empty($_FILES['image']['tmp_name']) && is_uploaded_file($_FILES['image']['tmp_name'])) {
            $info = @getimagesize($_FILES['image']['tmp_name']);
            $ext = [IMAGETYPE_JPEG => 'jpg', IMAGETYPE_PNG => 'png', IMAGETYPE_WEBP => 'webp'][$info[2] ?? 0] ?? null;
            if (!$ext || $_FILES['image']['size'] > 5 * 1048576) { flash('Изображение: JPG/PNG/WEBP до 5 МБ.'); go('news'); }
            $name = bin2hex(random_bytes(8)) . '.' . $ext;
            if (!is_dir(UPLOAD_DIR)) mkdir(UPLOAD_DIR, 0755, true);
            move_uploaded_file($_FILES['image']['tmp_name'], UPLOAD_DIR . '/' . $name);
            if (!empty($item['image']) && is_file(UPLOAD_DIR . '/' . basename($item['image']))) @unlink(UPLOAD_DIR . '/' . basename($item['image']));
            $item['image'] = $name;
        }
        if ($idx !== null) $news[$idx] = $item; else $news[] = $item;
        write_json('news.json', array_values($news)); flash('Новость сохранена.'); go('news');
    }
    if ($act === 'del_news') {
        $news = read_json('news.json', []);
        foreach ($news as $k => $n) if ($n['id'] === (string)$_POST['id']) {
            if (!empty($n['image'])) @unlink(UPLOAD_DIR . '/' . basename($n['image']));
            unset($news[$k]);
        }
        write_json('news.json', array_values($news)); flash('Новость удалена.'); go('news');
    }
    if ($act === 'sync_version') {
        $mf = FILES_DIR . '/manifest.json';
        $m = is_file($mf) ? json_decode((string)file_get_contents($mf), true) : null;
        if (!$m || empty($m['version'])) { flash('manifest.json не найден или без версии.'); go('manifest'); }
        $cfg['clientVersion'] = (string)$m['version']; write_json('config.json', $cfg);
        flash('Версия клиента установлена из манифеста: ' . $m['version']); go('manifest');
    }
}

// ---------- страницы ----------
$cfg = read_json('config.json', []);
$flash = $_SESSION['flash'] ?? ''; unset($_SESSION['flash']);
page_start('Панель лаунчера');
echo '<header><div class="logo"><span>AION</span> KAELTRI <small>Launcher</small></div><nav>';
foreach (['server' => 'Сервер', 'updates' => 'Обновления', 'news' => 'Новости', 'manifest' => 'Манифест'] as $k => $t)
    echo '<a href="?tab=' . $k . '"' . ($tab === $k ? ' class="on"' : '') . '>' . $t . '</a>';
echo '<a href="?logout=1">Выйти</a></nav></header><main>';
if ($flash) echo '<p class="ok">' . h($flash) . '</p>';
$tok = '<input type="hidden" name="csrf" value="' . csrf() . '">';

if ($tab === 'server') {
    $g = $cfg['game'] ?? []; $iniLines = '';
    foreach (($cfg['configIni'] ?? []) as $sec => $kv) foreach ($kv as $k => $v) $iniLines .= "$sec|$k=$v\n";
    echo '<div class="box"><h2>Игровой сервер и ссылки</h2><form method="post">' . $tok . '<input type="hidden" name="action" value="save_server">
    <label>Адрес игрового сервера (-ip:)</label><input name="ip" value="' . h($g['ip'] ?? '127.0.0.1') . '" required>
    <label>Порт (справочно)</label><input name="port" type="number" value="' . h($g['port'] ?? 2106) . '">
    <label>Параметры запуска AION.bin (как в Aion.bat)</label><input name="args" value="' . h($g['args'] ?? '-cc:7 -ingameshop -noweb -nowebshop') . '">
    <label>Сайт</label><input name="site" value="' . h($cfg['links']['site'] ?? '') . '">
    <label>Discord</label><input name="discord" value="' . h($cfg['links']['discord'] ?? '') . '">
    <label>Публичный URL сервера лаунчера (пусто = определить автоматически)</label><input name="publicUrl" value="' . h($cfg['publicUrl'] ?? '') . '">
    <label>URL папки с файлами клиента (пусто = /files/client на этом сервере; для больших клиентов — ваш CDN/файлхостинг)</label><input name="filesBaseUrl" value="' . h($cfg['filesBaseUrl'] ?? '') . '">
    <label>URL manifest.json (пусто = /files/manifest.json)</label><input name="manifestUrl" value="' . h($cfg['manifestUrl'] ?? '') . '">
    <label>Правки config.ini (по строке: Секция|Ключ=Значение; пусто = не менять config.ini)</label><textarea name="configIni" rows="4">' . h($iniLines) . '</textarea>
    <button>Сохранить</button></form></div>';
}

if ($tab === 'updates') {
    $l = $cfg['launcher'] ?? []; $dx = $cfg['directX'] ?? [];
    echo '<div class="box"><h2>Версии и обязательные обновления</h2><form method="post">' . $tok . '<input type="hidden" name="action" value="save_updates">
    <label>Версия клиента (пусто = из manifest.json)</label><input name="clientVersion" value="' . h($cfg['clientVersion'] ?? '') . '">
    <label class="chk"><input type="checkbox" name="mandatory"' . (!empty($cfg['mandatory']) ? ' checked' : '') . '> Обязательное обновление клиента (нельзя играть и нельзя отключить автообновление, пока клиент не актуален)</label>
    <h3>Сам лаунчер</h3>
    <label>Версия лаунчера (в формате 1.2.3)</label><input name="lver" value="' . h($l['version'] ?? '') . '">
    <label>URL AionKaeltriLauncher.exe (пусто = /files/launcher/AionKaeltriLauncher.exe)</label><input name="lurl" value="' . h($l['url'] ?? '') . '">
    <label>SHA-256 exe</label><input name="lsha" value="' . h($l['sha256'] ?? '') . '">
    <label class="chk"><input type="checkbox" name="lmandatory"' . (!empty($l['mandatory']) ? ' checked' : '') . '> Обязательное обновление лаунчера</label>
    <h3>DirectX (нужен клиенту: d3dx9_38.dll)</h3>
    <label>URL установщика DirectX End-User Runtime (dxwebsetup.exe или ваша копия)</label><input name="dxurl" value="' . h($dx['url'] ?? '') . '">
    <label>SHA-256 установщика (рекомендуется)</label><input name="dxsha" value="' . h($dx['sha256'] ?? '') . '">
    <button>Сохранить</button></form>
    <form method="post" style="margin-top:10px">' . $tok . '<input type="hidden" name="action" value="hash_launcher"><button class="ghost">Пересчитать SHA-256 из files/launcher/AionKaeltriLauncher.exe</button></form></div>';
    echo '<div class="box"><h2>Последние обновления (показываются в лаунчере)</h2><form method="post">' . $tok . '<input type="hidden" name="action" value="add_changelog">
    <label>Версия</label><input name="cver" required><label>Дата</label><input name="cdate" type="date" value="' . date('Y-m-d') . '">
    <label>Описание</label><textarea name="ctext" rows="3" required></textarea><button>Добавить</button></form>';
    foreach (($cfg['changelog'] ?? []) as $i => $c)
        echo '<div class="row"><div><b>' . h($c['version']) . '</b> <small>' . h($c['date']) . '</small><br>' . nl2br(h($c['text'])) . '</div>
        <form method="post">' . $tok . '<input type="hidden" name="action" value="del_changelog"><input type="hidden" name="idx" value="' . $i . '"><button class="ghost">Удалить</button></form></div>';
    echo '</div>';
}

if ($tab === 'news') {
    $edit = null;
    if (!empty($_GET['edit'])) foreach (read_json('news.json', []) as $n) if ($n['id'] === $_GET['edit']) $edit = $n;
    echo '<div class="box"><h2>' . ($edit ? 'Редактирование новости' : 'Новая новость') . '</h2><form method="post" enctype="multipart/form-data">' . $tok . '
    <input type="hidden" name="action" value="save_news"><input type="hidden" name="id" value="' . h($edit['id'] ?? '') . '">
    <label>Заголовок</label><input name="title" value="' . h($edit['title'] ?? '') . '" required>
    <label>Краткое описание</label><textarea name="summary" rows="3">' . h($edit['summary'] ?? '') . '</textarea>
    <label>Дата публикации</label><input type="date" name="date" value="' . h($edit['date'] ?? date('Y-m-d')) . '">
    <label>Ссылка на полную новость (https://…)</label><input name="url" value="' . h($edit['url'] ?? '') . '">
    <label>Изображение (JPG/PNG/WEBP до 5 МБ, лучше 16:9)</label><input type="file" name="image" accept="image/*">
    <button>Сохранить</button>' . ($edit ? ' <a class="btn ghost" href="?tab=news">Отмена</a>' : '') . '</form></div><div class="box"><h2>Опубликованные новости</h2>';
    $news = read_json('news.json', []); usort($news, fn($a, $b) => strcmp($b['date'] ?? '', $a['date'] ?? ''));
    foreach ($news as $n)
        echo '<div class="row"><div>' . (!empty($n['image']) ? '<img class="th" src="../uploads/' . h($n['image']) . '"> ' : '') . '<b>' . h($n['title']) . '</b> <small>' . h($n['date']) . '</small><br>' . h($n['summary']) . '</div>
        <div class="acts"><a class="btn ghost" href="?tab=news&edit=' . h($n['id']) . '">Изменить</a>
        <form method="post" onsubmit="return confirm(\'Удалить новость?\')">' . $tok . '<input type="hidden" name="action" value="del_news"><input type="hidden" name="id" value="' . h($n['id']) . '"><button class="ghost">Удалить</button></form></div></div>';
    if (!$news) echo '<p>Новостей пока нет.</p>';
    echo '</div>';
}

if ($tab === 'manifest') {
    $mf = FILES_DIR . '/manifest.json'; $m = is_file($mf) ? json_decode((string)file_get_contents($mf), true) : null;
    echo '<div class="box"><h2>Манифест клиента</h2>';
    if ($m) {
        $size = 0; $gz = 0; foreach ($m['files'] as $f) { $size += $f['size']; if (!empty($f['gz'])) $gz++; }
        echo '<p>Версия: <b>' . h($m['version']) . '</b><br>Файлов: <b>' . count($m['files']) . '</b> (gzip: ' . $gz . ')<br>Размер клиента: <b>' . round($size / 1073741824, 2) . ' ГБ</b><br>Сформирован: ' . h($m['generated'] ?? '?') . '</p>
        <form method="post">' . $tok . '<input type="hidden" name="action" value="sync_version"><button>Сделать версию клиента = версии манифеста</button></form>';
    } else echo '<p>manifest.json не найден в <code>public/files/</code>.</p>';
    echo '<p class="hint">Манифест строится утилитой AionKaeltriPublisher (см. README):<br><code>AionKaeltriPublisher build --client files/client --version 2.7.0.1 --out files/manifest.json --gzip</code><br>
    Хэширование многогигабайтного клиента выполняется на вашем ПК/сервере, а не в PHP — иначе оно упрётся в лимит времени хостинга.</p></div>';
}
echo '</main>'; page_end();

function page_start(string $title): void {
    header('X-Frame-Options: DENY'); header('X-Content-Type-Options: nosniff');
    echo '<!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>' . h($title) . ' — AION KAELTRI</title><style>
    :root{--b:#090909;--g:#D6A52A;--w:#fff;--p:#292929}
    *{box-sizing:border-box}body{margin:0;background:var(--b);color:var(--w);font:15px/1.5 "Segoe UI",sans-serif}
    header{display:flex;justify-content:space-between;align-items:center;padding:14px 28px;border-bottom:1px solid #D6A52A55;flex-wrap:wrap;gap:10px}
    .logo{font:700 20px Georgia,serif;letter-spacing:2px}.logo span{color:var(--g)}.logo small{font:12px "Segoe UI";opacity:.6;letter-spacing:1px}
    nav a{color:var(--w);text-decoration:none;margin-left:6px;padding:8px 14px;border:1px solid transparent;border-radius:3px}
    nav a:hover,nav a.on{border-color:var(--g);color:var(--g)}main{max-width:860px;margin:26px auto;padding:0 18px}
    .box{background:#0f0f0f;border:1px solid #D6A52A55;border-radius:4px;padding:22px;margin-bottom:22px}.narrow{max-width:420px;margin:12vh auto}
    h1,h2{margin:0 0 14px;color:var(--g);font-family:Georgia,serif}h3{color:var(--g);margin:22px 0 4px}
    label{display:block;margin:12px 0 4px;color:#fffc;font-size:13px}.chk{display:flex;gap:8px;align-items:flex-start}
    input:not([type=checkbox]),textarea{width:100%;background:var(--p);color:var(--w);border:1px solid #D6A52A44;border-radius:3px;padding:9px 11px;font:inherit}
    input:focus,textarea:focus{outline:none;border-color:var(--g);box-shadow:0 0 8px #D6A52A66}
    button,.btn{background:var(--g);color:var(--b);border:1px solid var(--g);font-weight:700;padding:9px 20px;border-radius:3px;margin-top:16px;cursor:pointer;text-decoration:none;display:inline-block;transition:box-shadow .2s}
    button:hover,.btn:hover{box-shadow:0 0 14px #D6A52Acc}.ghost{background:transparent;color:var(--g)}
    .ok{border-left:3px solid var(--g);padding:8px 12px;background:#D6A52A1a}.err{border-left:3px solid var(--w);padding:8px 12px;background:#ffffff14}
    .row{display:flex;justify-content:space-between;gap:14px;padding:12px 0;border-top:1px solid #ffffff1a}.row form{margin:0}.row button{margin:0}
    .acts{display:flex;gap:8px;align-items:flex-start}.th{width:64px;height:36px;object-fit:cover;vertical-align:middle;border:1px solid #D6A52A55}
    small,.hint{opacity:.65}code{background:var(--p);padding:2px 6px;border-radius:3px;word-break:break-all}
    </style></head><body>';
}
function page_end(): void { echo '</body></html>'; }
