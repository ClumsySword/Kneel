"""Generates the lore reader's document art (Assets/Kneel/Lore/Art): parchment, a book page, a stained field note,
weathered stone and the regiment's crimson cloth. Procedural, so it can be regenerated or retuned:

    python make_lore_art.py <output folder>

Each sheet is RGBA: the alpha is the torn, chipped or frayed outline, so the UI shows the shape, not a rectangle.
"""
import sys
import os
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, zoom

rng = np.random.default_rng(1215)


def fbm(h, w, octaves=6, base=4, persistence=0.55):
    """Fractal value noise, 0..1."""
    total = np.zeros((h, w))
    amp, norm = 1.0, 0.0
    for o in range(octaves):
        cells = base * (2 ** o)
        grid = rng.random((cells + 3, int(cells * w / h) + 3))
        up = zoom(grid, (h / cells, h / cells), order=3)[:h, :w]
        total += up * amp
        norm += amp
        amp *= persistence
    total /= norm
    return (total - total.min()) / (total.max() - total.min() + 1e-9)


def edge_distance(h, w):
    """Distance from the nearest edge, in pixels."""
    y = np.arange(h)[:, None]
    x = np.arange(w)[None, :]
    return np.minimum(np.minimum(y, h - 1 - y), np.minimum(x, w - 1 - x)).astype(float)


def outline(h, w, margin, roughness, scale):
    """Alpha for a sheet whose edge wanders `roughness` px inside a `margin` px border."""
    d = edge_distance(h, w)
    wobble = fbm(h, w, octaves=5, base=scale) * roughness
    fine = fbm(h, w, octaves=3, base=scale * 8) * roughness * 0.35
    edge = margin + wobble + fine
    return np.clip((d - edge) / 2.0 + 0.5, 0, 1), d - edge


def stains(h, w, count, radius):
    """Dark rings and blots, like water or worse."""
    out = np.zeros((h, w))
    yy, xx = np.mgrid[0:h, 0:w]
    for _ in range(count):
        cy, cx = rng.uniform(0.1, 0.9) * h, rng.uniform(0.1, 0.9) * w
        r = rng.uniform(0.4, 1.0) * radius
        # A wandering tide line, not a circle.
        angle = np.arctan2(yy - cy, xx - cx)
        wander = 1 + sum(a * np.sin(angle * f + rng.uniform(0, 6)) for f, a in ((1, 0.09), (2, 0.06), (5, 0.025), (11, 0.01)))
        dist = np.sqrt((yy - cy) ** 2 + (xx - cx) ** 2) / wander
        ring = np.exp(-((dist - r) ** 2) / (2 * (r * 0.035) ** 2)) * 0.45
        fill = np.clip(1 - dist / r, 0, 1) ** 0.4 * 0.3
        out += (ring + fill) * rng.uniform(0.4, 1.0)
    return gaussian_filter(out, 2)


def save(name, rgb, alpha, folder):
    rgba = np.dstack([np.clip(rgb, 0, 1), np.clip(alpha, 0, 1)])
    Image.fromarray((rgba * 255).astype(np.uint8), "RGBA").save(os.path.join(folder, name))
    print("wrote", name, rgba.shape[1], "x", rgba.shape[0])


def paper(h, w, tone, folder, name, stain_count=3, burn=0.0, gutter=False, margin=26, rough=22):
    base = np.array(tone)
    mottling = fbm(h, w, octaves=6, base=3)
    fibres = gaussian_filter(rng.random((h, w)), (1.2, 3.5)) + gaussian_filter(rng.random((h, w)), (3.5, 1.2))
    fibres = (fibres - fibres.mean()) / (fibres.std() + 1e-9)
    alpha, inside = outline(h, w, margin, rough, 3)
    # Darker toward the edge: handled, dirty, sunned.
    edge = np.clip(1 - inside / 90.0, 0, 1) ** 1.6
    speckle = gaussian_filter((rng.random((h, w)) > 0.997).astype(float), 0.8)
    shade = 1.0 - 0.2 * mottling - 0.012 * fibres - 0.32 * edge - 0.6 * speckle
    shade -= stains(h, w, stain_count, min(h, w) * 0.16) * 0.18
    if gutter:
        x = np.arange(w)[None, :] / w
        shade -= np.exp(-x / 0.09) * 0.5 + np.exp(-(1 - x) / 0.02) * 0.1
    if burn > 0:
        # A scorched corner: browned, then black, then gone.
        yy, xx = np.mgrid[0:h, 0:w]
        d = np.sqrt((yy - h) ** 2 + (xx - w) ** 2) / np.sqrt(h * h + w * w)
        noise = fbm(h, w, octaves=5, base=4) * 0.12
        front = d - burn - noise
        char = np.clip(1 - front / 0.08, 0, 1)
        shade = shade * (1 - 0.75 * char)
        alpha = alpha * np.clip(front / 0.012 + 0.5, 0, 1)
    rgb = base[None, None, :] * shade[..., None]
    save(name, rgb, alpha, folder)


def stone(h, w, folder, name):
    base = np.array([0.30, 0.29, 0.28])
    grain = fbm(h, w, octaves=7, base=5)
    pits = gaussian_filter((rng.random((h, w)) > 0.985).astype(float), 1.2)
    alpha, inside = outline(h, w, 18, 26, 2)
    bevel = np.clip(1 - inside / 28.0, 0, 1)
    light = np.clip(1 - inside / 60.0, 0, 1)
    shade = 0.78 + 0.38 * grain - 0.5 * pits - 0.3 * bevel ** 2 + 0.06 * light
    crack = np.zeros((h, w))
    for _ in range(4):
        y, x = rng.uniform(0, h), rng.uniform(0, w)
        heading = rng.uniform(0, 2 * np.pi)
        for _ in range(int(rng.uniform(120, 420))):
            heading += rng.normal(0, 0.07)
            y += np.sin(heading) * 1.5
            x += np.cos(heading) * 1.5
            if 0 <= y < h and 0 <= x < w:
                crack[int(y), int(x)] = 1
    shade -= gaussian_filter(crack, 0.7) * 1.2
    lichen = np.clip((fbm(h, w, octaves=5, base=4) - 0.72) * 4, 0, 1)
    rgb = base[None, None, :] * shade[..., None]
    rgb = rgb * (1 - 0.25 * lichen[..., None]) + np.array([0.24, 0.25, 0.20]) * 0.25 * lichen[..., None]
    save(name, rgb, alpha, folder)


def cloth(h, w, folder, name):
    base = np.array([0x51, 0x1A, 0x1E]) / 255.0
    y = np.arange(h)[:, None]
    x = np.arange(w)[None, :]
    weave = 0.5 + 0.5 * (np.sin(x * 2.1) * 0.5 + 0.5) * (np.sin(y * 2.1 + (x // 3 % 2) * 3.1) * 0.5 + 0.5)
    folds = gaussian_filter(fbm(h, w, octaves=4, base=2), 6)
    alpha, inside = outline(h, w, 14, 12, 4)
    # A ragged, frayed hem at the bottom, and a burn eaten into one side.
    hem = (h - y) - 30 - fbm(h, w, octaves=5, base=6) * 90
    sides = alpha
    alpha = sides * np.clip(hem / 3.0, 0, 1)
    # Loose threads hanging past the torn hem, one per weave column.
    length = rng.uniform(4, 30, size=w) * (np.sin(np.arange(w) * 2.1) > 0.3)
    hanging = (hem <= 0) & (hem > -length[None, :])
    alpha = np.maximum(alpha, hanging * sides * 0.85)
    soot = np.clip((fbm(h, w, octaves=5, base=3) - 0.7) * 2.5, 0, 1)
    shade = 0.78 + 0.22 * weave + 0.45 * (folds - 0.5) - 0.45 * soot
    rgb = base[None, None, :] * shade[..., None] * 1.3
    # Two rules of dull gold thread under the top edge and over the hem.
    gold = np.array([0.62, 0.47, 0.22])
    for row in (60, 74, h - 150, h - 136):
        band = np.exp(-((y - row) ** 2) / (2 * 2.2 ** 2)) * (0.75 + 0.25 * np.sin(x * 2.1))
        band = band * (1 - soot * 0.8)
        rgb = rgb * (1 - band[..., None]) + gold * band[..., None] * (0.8 + 0.4 * folds[..., None])
    save(name, rgb, alpha, folder)


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(folder, exist_ok=True)
    paper(1024, 768, [0.86, 0.77, 0.60], folder, "Lore_Parchment.png", stain_count=2)
    paper(1024, 768, [0.84, 0.76, 0.61], folder, "Lore_BookPage.png", stain_count=1, gutter=True, margin=10, rough=8)
    paper(768, 640, [0.80, 0.71, 0.55], folder, "Lore_FieldNote.png", stain_count=5, burn=0.22)
    paper(640, 1024, [0.83, 0.75, 0.59], folder, "Lore_Scroll.png", stain_count=2, margin=14, rough=10)
    stone(768, 1024, folder, "Lore_Stone.png")
    cloth(1024, 768, folder, "Lore_Cloth.png")


if __name__ == "__main__":
    main()
