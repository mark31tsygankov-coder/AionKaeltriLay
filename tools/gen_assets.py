"""Генерация ресурсов лаунчера: прозрачный логотип AK, иконка .ico и фон.
Запуск: python tools/gen_assets.py <logo.png> <папка Assets>
Фон использует только палитру проекта: #090909 / #D6A52A / #FFFFFF / #292929.
"""
import sys, math
import numpy as np
from PIL import Image, ImageFilter, ImageDraw
from scipy import ndimage

src, out = sys.argv[1], sys.argv[2]
BLACK = np.array([9, 9, 9], float); GOLD = np.array([214, 165, 42], float)
GRAPH = np.array([41, 41, 41], float); WHITE = np.array([255, 255, 255], float)

# ---------- логотип ----------
# Исходный PNG уже может быть с прозрачностью; если нет — убираем белый фон.
im = Image.open(src).convert("RGBA"); a = np.asarray(im).astype(float)
if a[..., 3].min() < 250:
    logo = im
else:
    mn = a[..., :3].min(axis=2)
    lab, n = ndimage.label(mn >= 243)
    border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    bg = np.isin(lab, list(border))
    near = ndimage.binary_dilation(bg, iterations=3) & ~bg
    alpha = np.where(bg, 0.0, 1.0)
    alpha[near] = np.clip(1 - (mn[near] - 205) / 50, 0.15, 1.0)
    logo = Image.fromarray(np.dstack([a[..., :3], alpha * 255]).astype(np.uint8), "RGBA")
logo = logo.crop(logo.getbbox())
pad = int(logo.width * 0.04)
canvas = Image.new("RGBA", (logo.width + 2 * pad, logo.height + 2 * pad), (0, 0, 0, 0))
canvas.paste(logo, (pad, pad)); logo = canvas
logo.thumbnail((900, 900), Image.LANCZOS)
logo.save(f"{out}/logo.png")
# иконка: логотип на чёрной плитке
S = 256; tile = Image.new("RGBA", (S, S), (9, 9, 9, 255))
d = ImageDraw.Draw(tile); d.rectangle([2, 2, S - 3, S - 3], outline=(214, 165, 42, 255), width=4)
l2 = logo.copy(); l2.thumbnail((200, 200), Image.LANCZOS)
tile.alpha_composite(l2, ((S - l2.width) // 2, (S - l2.height) // 2))
tile.save(f"{out}/app.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])

# ---------- фон ----------
W, H = 1600, 900
rng = np.random.default_rng(27)
yy, xx = np.mgrid[0:H, 0:W].astype(float)
img = np.tile(BLACK, (H, W, 1))

def blend(color, alpha):
    global img
    alpha = np.clip(alpha, 0, 1)[..., None]
    img = img * (1 - alpha) + np.array(color) * alpha

# золотое свечение (за правым верхним краем героя)
cx, cy = W * 0.36, H * 0.42
r = np.hypot(xx - cx, yy - cy)
blend(GOLD, 0.34 * np.exp(-(r / 380) ** 2))
blend(GOLD, 0.10 * np.exp(-(r / 800) ** 2))
# лучи света
ang = np.arctan2(yy - cy, xx - cx)
rays = 0.5 + 0.5 * np.sin(ang * 14 + 0.6) * np.sin(ang * 5 - 1.2)
blend(GOLD, 0.10 * np.clip(rays, 0, 1) ** 3 * np.exp(-(r / 900)))
# кольцо-руна
ring = np.abs(r - 330)
blend(GOLD, 0.55 * np.exp(-(ring / 1.6) ** 2))
blend(GOLD, 0.25 * np.exp(-(np.abs(r - 360) / 1.2) ** 2))
tick = (np.sin(ang * 72) > 0.93) & (np.abs(r - 345) < 10)
blend(GOLD, 0.35 * tick)
blend(WHITE, 0.07 * np.exp(-(np.abs(r - 250) / 1.0) ** 2))

# горные гряды (серый графит + золотая кромка)
def ridge(base, amp, seed, rough=0.55):
    g = np.random.default_rng(seed)
    n = 513; y = np.zeros(n); step = n - 1; scale = amp
    y[0], y[-1] = g.uniform(-amp, amp, 2)
    while step > 1:
        half = step // 2
        for i in range(half, n, step):
            y[i] = (y[i - half] + y[min(i + half, n - 1)]) / 2 + g.uniform(-scale, scale)
        step //= 2; scale *= rough
    y = (y - y.min()) / (np.ptp(y) + 1e-9)
    return np.interp(np.linspace(0, n - 1, W), np.arange(n), y) * amp + base

for k, (base, amp, seed, shade) in enumerate([(H * .70, 170, 3, .10), (H * .78, 130, 8, .20), (H * .86, 100, 12, .55)]):
    top = ridge(base, amp, seed)
    mask = (yy >= top[None, :]).astype(float)
    mask = ndimage.gaussian_filter(mask, 1.0)
    col = BLACK * (1 - shade) + GRAPH * shade
    blend(col, mask)
    edge = np.exp(-((yy - top[None, :]) / 1.6) ** 2) * (0.35 - 0.08 * k) * np.exp(-(((xx - cx) / 650) ** 2))
    blend(GOLD, edge)

# светящиеся частицы
pl = np.zeros((H, W))
for _ in range(170):
    px, py = rng.uniform(0, W), rng.uniform(0, H * 0.85)
    s = rng.uniform(0.8, 2.6); b = rng.uniform(0.3, 1.0)
    pl += b * np.exp(-(((xx - px) ** 2 + (yy - py) ** 2) / (2 * s * s)))
blend(GOLD, np.clip(pl, 0, 0.9) * 0.8)
blend(GOLD, ndimage.gaussian_filter(np.clip(pl, 0, 1), 6) * 0.9)

# затемнение: слева и снизу для читаемости, виньетка
left = np.clip((xx - W * 0.0) / (W * 0.55), 0, 1)
blend(BLACK, 0.30 * (1 - left))
bot = np.clip((yy - H * 0.62) / (H * 0.38), 0, 1)
blend(BLACK, 0.80 * bot ** 1.3)
vig = np.hypot((xx - W / 2) / (W / 2), (yy - H / 2) / (H / 2))
blend(BLACK, np.clip((vig - 0.55) * 0.9, 0, 0.85))
img += rng.normal(0, 1.4, img.shape)   # зерно
Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).save(f"{out}/background.jpg", quality=90)
print("ok")
