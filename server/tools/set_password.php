<?php
// php tools/set_password.php "НовыйПароль"
declare(strict_types=1);
if (PHP_SAPI !== 'cli') exit('CLI only');
require __DIR__ . '/../lib/bootstrap.php';
$pw = $argv[1] ?? '';
if (strlen($pw) < 8) exit("Пароль должен быть не короче 8 символов\n");
$cfg = config();
$cfg['admin_password_hash'] = password_hash($pw, PASSWORD_DEFAULT);
save_config($cfg);
echo "Пароль администратора установлен\n";
