<?php
// Необязательный прокси: manifest.json также доступен напрямую как /files/manifest.json
require __DIR__ . '/../inc/bootstrap.php';
$f = FILES_DIR . '/manifest.json';
if (!is_file($f)) json_out(['error' => 'manifest not published'], 404);
header('Content-Type: application/json; charset=utf-8'); header('Cache-Control: no-cache'); readfile($f);
