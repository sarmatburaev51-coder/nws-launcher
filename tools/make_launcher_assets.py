from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont
import numpy as np, math

root = Path(__file__).resolve().parents[2]
launcher = root / "NWSLauncher"
assets = launcher / "Assets"
assets.mkdir(parents=True, exist_ok=True)
src_path = root / "NWS" / "Tools" / "SourceUI" / "backdrop_main.png"

# --- Hero panel: wide crop of the existing Sarmat render with a neon grade. ---
src = Image.open(src_path).convert("RGB")
W, H = 1784, 600
scaled = src.resize((W, round(src.height * W / src.width)), Image.Resampling.LANCZOS)
hero = scaled.crop((0, 0, W, H))
arr = np.asarray(hero).astype(np.float32) / 255.0
lum = arr.mean(axis=2, keepdims=True)
arr = np.clip((arr - 0.025) * 1.16 + 0.025, 0, 1)
shade = np.clip(1.0 - lum * 2.2, 0, 1)
arr[..., 0] += shade[..., 0] * 0.015
arr[..., 1] += shade[..., 0] * 0.02
arr[..., 2] += shade[..., 0] * 0.075
yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
blue = np.exp(-(((xx - W * 0.94) / (W * 0.28)) ** 2 + ((yy - H * 0.20) / (H * 0.75)) ** 2))
red = np.exp(-(((xx - W * 0.78) / (W * 0.30)) ** 2 + ((yy - H * 0.85) / (H * 0.62)) ** 2))
arr = 1 - (1 - np.clip(arr, 0, 1)) * (1 - blue[..., None] * np.array([0.06, 0.42, 0.85]) * 0.30)
arr = 1 - (1 - np.clip(arr, 0, 1)) * (1 - red[..., None] * np.array([1.0, 0.10, 0.24]) * 0.20)
# Dark neon gradient backdrop, with the render fading in toward the right.
gx = np.linspace(0.0, 1.0, W, dtype=np.float32)[None, :]
bg = np.zeros((H, W, 3), dtype=np.float32)
bg[..., 0] = 0.016 + 0.020 * gx
bg[..., 1] = 0.019 + 0.010 * gx
bg[..., 2] = 0.050 + 0.040 * gx
# subtle vertical neon streaks on the left
for cx, col, sig in [(0.06, (0.60, 0.06, 0.20), 0.012), (0.30, (0.08, 0.38, 0.75), 0.016), (0.49, (0.45, 0.06, 0.26), 0.010)]:
    streak = np.exp(-((gx - cx) / sig) ** 2)
    bg += streak[..., None] * np.array(col, dtype=np.float32) * 0.22
# blend
alpha = np.clip((gx - 0.24) / 0.34, 0, 1)
alpha = alpha * alpha * (3 - 2 * alpha)
out = bg * (1 - alpha[..., None]) + np.clip(arr, 0, 1) * alpha[..., None]
# small bottom vignette
vy = np.linspace(0, 1, H, dtype=np.float32)[:, None]
out *= (1 - 0.30 * np.clip((vy - 0.55) / 0.45, 0, 1))[..., None]
hero_img = Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8), mode="RGB")
# scanline texture, very subtle
lines = Image.new("RGBA", (W, H), (0, 0, 0, 0))
ld = ImageDraw.Draw(lines)
for y in range(0, H, 4):
    ld.line([(0, y), (W, y)], fill=(120, 170, 255, 10), width=1)
hero_img = Image.alpha_composite(hero_img.convert("RGBA"), lines).convert("RGB")
hero_img.save(assets / "hero.png", optimize=True)
print("hero", hero_img.size)

# --- Neon app icon. ---
def lerp(c1, c2, t):
    return tuple(int(c1[i] + (c2[i] - c1[i]) * t) for i in range(3))
S = 1024
bg = Image.new("RGBA", (S, S), (0, 0, 0, 0))
bd = ImageDraw.Draw(bg)
bd.rounded_rectangle((42, 42, S - 42, S - 42), radius=210, fill=(8, 8, 22, 255))
# diagonal neon bars
for i, (x0, col, wid) in enumerate([(110, (31, 178, 255, 160), 26), (800, (255, 46, 88, 150), 22)]):
    bd.line([(x0, 650), (x0 + 250, 150)], fill=col, width=wid)
font_paths = [r"C:\Windows\Fonts\bahnschrift.ttf", r"C:\Windows\Fonts\segoeuib.ttf", r"C:\Windows\Fonts\arialbd.ttf"]
font = None
for fp in font_paths:
    try:
        font = ImageFont.truetype(fp, 520)
        break
    except Exception:
        pass
if font is None:
    font = ImageFont.load_default()
layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ld2 = ImageDraw.Draw(layer)
ld2.text((S // 2, S // 2 - 40), "N", font=font, fill=(255, 255, 255, 255), anchor="mm")
# gradient fill for the letter
mask = layer.split()[3]
grad = Image.new("RGBA", (S, S), (0, 0, 0, 0))
pix = grad.load()
for y in range(S):
    for x in range(0, S, 4):
        t = max(0, min(1, (x + y * 0.45) / (S * 1.3)))
        c = lerp((255, 42, 82), (32, 195, 255), t)
        for xx in range(x, min(S, x + 4)):
            pix[xx, y] = (c[0], c[1], c[2], 255)
grad.putalpha(mask)
# glow from the letter silhouette
glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
red_mask = Image.composite(Image.new("RGBA", (S, S), (255, 45, 85, 180)), Image.new("RGBA", (S, S), (0, 0, 0, 0)), mask)
blue_mask = Image.composite(Image.new("RGBA", (S, S), (32, 185, 255, 180)), Image.new("RGBA", (S, S), (0, 0, 0, 0)), mask)
# two offset glows: left red, right blue
glow = Image.alpha_composite(glow, Image.blend(Image.new("RGBA", (S, S), (0, 0, 0, 0)), red_mask, 0.5).filter(ImageFilter.GaussianBlur(36)))
glow = Image.alpha_composite(glow, Image.blend(Image.new("RGBA", (S, S), (0, 0, 0, 0)), blue_mask, 0.5).filter(ImageFilter.GaussianBlur(36)))
res = Image.alpha_composite(bg, glow)
res = Image.alpha_composite(res, grad)
# neon border
border = Image.new("RGBA", (S, S), (0, 0, 0, 0))
bd2 = ImageDraw.Draw(border)
for i in range(6):
    t = i / 5.0
    c = lerp((255, 42, 82), (32, 195, 255), t)
    bd2.arc((64, 64, S - 64, S - 64), start=170, end=260, fill=c + (220,), width=18)
    bd2.arc((64, 64, S - 64, S - 64), start=350, end=440, fill=c + (220,), width=18)
res = Image.alpha_composite(res, border.filter(ImageFilter.GaussianBlur(12)))
res = Image.alpha_composite(res, border)
res = res.resize((256, 256), Image.Resampling.LANCZOS)
res.save(assets / "appicon.png")
res.save(assets / "AppIcon.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("icon", res.size)
