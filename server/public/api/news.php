<?php
require __DIR__ . '/../inc/bootstrap.php';
$base = base_url();
$news = read_json('news.json', []);
usort($news, fn($a, $b) => strcmp($b['date'] ?? '', $a['date'] ?? ''));
$out = [];
foreach (array_slice($news, 0, 10) as $n) {
    $img = (string)($n['image'] ?? '');
    $out[] = [
        'id' => (string)$n['id'], 'title' => (string)$n['title'], 'summary' => (string)($n['summary'] ?? ''),
        'date' => (string)($n['date'] ?? ''), 'url' => (string)($n['url'] ?? ''),
        'image' => $img === '' ? '' : (preg_match('#^https?://#', $img) ? $img : $base . '/uploads/' . rawurlencode($img)),
    ];
}
json_out($out);
