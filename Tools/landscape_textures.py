#!/usr/bin/env python3
"""Paints the landscape textures into Assets/Flightsim/Resources/Landscape.

    pip install numpy opencv-python-headless cairocffi scipy
    python3 Tools/landscape_textures.py [name ...]

Everything is synthesised here, so there is nothing to license. Ground textures tile.
  <Name>_D.jpg  colour            <Name>_N.png  tangent-space normal
  <Name>_M.png  R metallic, G occlusion, B height (for layer blending), A smoothness
  Vegetation_D.png  atlas; the cell layout is mirrored in FoliageMeshes.cs
"""
import math, os, sys
import cairocffi as cairo
import cv2
import numpy as np

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Flightsim", "Resources", "Landscape")
N = 1024


def fnoise(rng, n, lo, hi, slope=1.0):
    """Periodic noise with energy between lo and hi cycles per tile; zero mean, unit deviation."""
    f = np.fft.fftfreq(n) * n
    r = np.hypot(*np.meshgrid(f, f))
    amp = np.where((r >= lo) & (r <= hi), np.maximum(r, 1e-6) ** -slope, 0)
    z = np.fft.ifft2(np.fft.fft2(rng.standard_normal((n, n))) * amp).real
    return ((z - z.mean()) / z.std()).astype(np.float32)


def blur(a, s):
    k = int(s * 4) | 1
    p = k
    return cv2.GaussianBlur(np.pad(a, [(p, p), (p, p)] + [(0, 0)] * (a.ndim - 2), mode="wrap"), (k, k), s)[p:-p, p:-p]


def normal(h, strength):
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    gy = (np.roll(h, 1, 0) - np.roll(h, -1, 0)) * strength  # image rows run down, V runs up
    n = np.dstack([-gx, -gy, np.ones_like(h)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    return n


def unit(h):
    lo, hi = np.percentile(h, [0.5, 99.5])
    return np.clip((h - lo) / (hi - lo), 0, 1)


def save(name, rgb, height, nstrength, smooth=0.1, ao=0.55):
    """rgb 0..255, height any range."""
    h = unit(height)
    n = normal(h * 8, nstrength)
    cavity = np.clip(0.5 + (h - blur(h, 10)) * 2.2, 0, 1)
    occ = np.clip(1 - ao * (1 - np.clip(cavity * 1.5, 0, 1)), 0, 1)
    m = np.dstack([np.zeros_like(h), occ, h, np.clip(smooth + 0.05 * (h - 0.5), 0, 1)])
    cv2.imwrite(f"{OUT}/{name}_D.jpg", np.clip(rgb, 0, 255).astype(np.uint8)[:, :, ::-1], [cv2.IMWRITE_JPEG_QUALITY, 93])
    cv2.imwrite(f"{OUT}/{name}_N.png", ((n * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)[:, :, ::-1])
    m = cv2.resize(m, (N // 2, N // 2), interpolation=cv2.INTER_AREA)
    cv2.imwrite(f"{OUT}/{name}_M.png", (m * 255 + 0.5).astype(np.uint8)[:, :, [2, 1, 0, 3]])
    print(name)


class Tile:
    """A cairo canvas pair (colour and height) whose strokes wrap round the edges."""

    def __init__(self, n, rgb):
        self.n = n
        self.col = cairo.ImageSurface(cairo.FORMAT_RGB24, n, n)
        self.hgt = cairo.ImageSurface(cairo.FORMAT_RGB24, n, n)
        self.c, self.h = cairo.Context(self.col), cairo.Context(self.hgt)
        self.c.set_source_rgb(*[v / 255 for v in rgb]); self.c.paint()
        self.h.set_source_rgb(0.1, 0.1, 0.1); self.h.paint()

    def each(self, x, y, r):
        for ox in (-self.n, 0, self.n):
            for oy in (-self.n, 0, self.n):
                if -r < x + ox < self.n + r and -r < y + oy < self.n + r:
                    yield x + ox, y + oy

    def blade(self, x, y, a, length, width, rgb, z, curl=0.0):
        dx, dy = math.cos(a) * length, math.sin(a) * length
        nx, ny = -dy * curl, dx * curl
        for px, py in self.each(x, y, length + 4):
            for ctx, src in ((self.c, [v / 255 for v in rgb]), (self.h, (z, z, z))):
                ctx.set_source_rgb(*src)
                ctx.set_line_width(width)
                ctx.set_line_cap(cairo.LINE_CAP_ROUND)
                ctx.move_to(px, py)
                ctx.curve_to(px + dx * .33 + nx, py + dy * .33 + ny, px + dx * .66 + nx, py + dy * .66 + ny, px + dx, py + dy)
                ctx.stroke()

    def arrays(self):
        out = []
        for s in (self.col, self.hgt):
            s.flush()
            a = np.frombuffer(s.get_data(), np.uint8).reshape(self.n, s.get_stride() // 4, 4)[:, :self.n, :3][:, :, ::-1]
            out.append(a.astype(np.float32))
        return out[0], out[1][:, :, 0] / 255


def jitter(rng, rgb, amount):
    k = 1 + rng.normal(0, amount)
    return [min(255, max(0, v * k * (1 + rng.normal(0, amount * 0.25)))) for v in rgb]


def pick(rng, palette):
    w = np.array([p[0] for p in palette], float)
    return palette[rng.choice(len(palette), p=w / w.sum())][1]


def grass_mat(seed, soil, palette, count, length, width, lean=None):
    rng = np.random.default_rng(seed)
    t = Tile(N, soil)
    lush = fnoise(rng, N, 9, 40)
    for i in range(count):
        z = i / count
        x, y = rng.random(2) * N
        patch = lush[int(y), int(x)]
        if rng.random() < 0.28 - 0.25 * patch and z > 0.35:
            continue
        a = rng.random() * 2 * math.pi if lean is None else lean + rng.normal(0, 1.1)
        shade = 0.52 + 0.55 * z
        t.blade(x, y, a, length * rng.uniform(.5, 1.3), width * rng.uniform(.6, 1.3),
                jitter(rng, [v * shade for v in pick(rng, palette)], .10), 0.15 + 0.8 * z, rng.normal(0, .16))
    rgb, h = t.arrays()
    rgb *= (1 + 0.03 * fnoise(rng, N, 40, 300, .2))[:, :, None]
    return rng, rgb, h


def meadow():
    pal = [(5, (190, 166, 108)), (5, (166, 144, 88)), (2, (212, 190, 134)), (4, (134, 128, 74)), (1.4, (150, 108, 66)), (2.4, (102, 110, 60))]
    rng, rgb, h = grass_mat(1, (84, 66, 42), pal, 30000, 34, 2.0)
    save("Meadow", rgb, h + .12 * fnoise(rng, N, 9, 40), .55)


def sedge():
    pal = [(5, (124, 124, 66)), (4, (104, 110, 60)), (4, (156, 146, 82)), (3, (184, 162, 98)), (1, (84, 92, 52))]
    rng, rgb, h = grass_mat(2, (52, 48, 28), pal, 30000, 38, 2.2)
    save("Sedge", rgb, h + .15 * fnoise(rng, N, 9, 40), .6, smooth=.16)


def sage():
    pal = [(5, (196, 170, 110)), (4, (172, 148, 92)), (2, (140, 132, 82)), (1, (150, 104, 62))]
    rng, rgb, h = grass_mat(3, (92, 74, 50), pal, 17000, 27, 1.9)
    t = Tile(N, (0, 0, 0))
    t.c.set_source_rgb(0, 0, 0); t.c.paint(); t.h.set_source_rgb(0, 0, 0); t.h.paint()
    greys = [(4, (150, 148, 112)), (4, (130, 132, 96)), (3, (172, 168, 130)), (2, (108, 108, 72))]
    for _ in range(62):  # sagebrush and kinnikinnick cushions seen from above
        cx, cy = rng.random(2) * N
        R = rng.uniform(16, 58)
        m = int(R * R * .34)
        for j in range(m):
            z = j / m
            a, d = rng.random() * 2 * math.pi, R * math.sqrt(rng.random()) * (1 - .35 * z)
            t.blade(cx + math.cos(a) * d, cy + math.sin(a) * d * .9, a + rng.normal(0, .5), rng.uniform(5, 12), rng.uniform(2, 3.4),
                    jitter(rng, [v * (.42 + .62 * z) for v in pick(rng, greys)], .09), .35 + .65 * z)
    c2, h2 = t.arrays()
    k = np.clip(h2 * 3, 0, 1)[:, :, None]
    shadow = 1 - .45 * np.clip(blur(np.roll(k[:, :, 0], 5, 0), 6) - k[:, :, 0], 0, 1)
    rgb = rgb * shadow[:, :, None] * (1 - k) + c2 * k
    save("Sage", rgb, h * .45 + h2 * 1.0, .7)


def duff():
    rng = np.random.default_rng(4)
    t = Tile(N, (62, 44, 30))
    needles = [(5, (118, 96, 68)), (5, (98, 78, 56)), (3, (142, 118, 84)), (3, (76, 62, 46)), (2, (110, 108, 72))]
    total = 26000
    for i in range(total):
        z = i / total
        x, y = rng.random(2) * N
        a = rng.random() * 2 * math.pi
        for s in (-.09, .07, .18)[:rng.integers(2, 4)]:  # ponderosa needles fall in bundles of three
            t.blade(x, y, a + s, rng.uniform(26, 52), 1.5, jitter(rng, [v * (.5 + .58 * z) for v in pick(rng, needles)], .1), .1 + .6 * z, rng.normal(0, .05))
    for _ in range(46):
        t.blade(*(rng.random(2) * N), rng.random() * 6.28, rng.uniform(50, 190), rng.uniform(3, 8), jitter(rng, (112, 92, 74), .12), rng.uniform(.75, .95), rng.normal(0, .08))
    for _ in range(38):  # cones
        x, y = rng.random(2) * N
        a = rng.random() * 6.28
        for k in range(26):
            f = rng.random()
            t.blade(x + math.cos(a) * f * 24 + rng.normal(0, 5), y + math.sin(a) * f * 24 + rng.normal(0, 5), rng.random() * 6.28, 4, 4.5, jitter(rng, (124, 88, 60) if k % 3 else (58, 40, 30), .12), .8 + .2 * rng.random())
    rgb, h = t.arrays()
    litter = fnoise(rng, N, 8, 40)
    rgb *= (1 + .07 * litter + .04 * fnoise(rng, N, 60, 400, 0))[:, :, None]
    green = np.clip((fnoise(rng, N, 9, 40) - 1.6) * 1.2, 0, .55)[:, :, None]  # moss and kinnikinnick
    rgb = rgb * (1 - green) + np.array((84, 88, 48)) * green * (.6 + .6 * h[:, :, None])
    save("Duff", rgb, h + .2 * litter, .5)


def voronoi(rng, n, count):
    p = rng.random((count, 2)) * n
    q = np.concatenate([p + [ox, oy] for ox in (-n, 0, n) for oy in (-n, 0, n)])
    ids = np.tile(np.arange(count), 9)
    keep = np.all((q > -80) & (q < n + 80), axis=1)
    q, ids = q[keep], ids[keep]
    from scipy.spatial import cKDTree
    yy, xx = np.mgrid[0:n, 0:n]
    d, i = cKDTree(q).query(np.column_stack([xx.ravel(), yy.ravel()]), k=2)
    return ids[i[:, 0]].reshape(n, n), d[:, 0].reshape(n, n), (d[:, 1] - d[:, 0]).reshape(n, n)


def granite():
    rng = np.random.default_rng(5)
    # Coarse pink feldspar, grey quartz and black mica
    ids, _, edge = voronoi(rng, N, 60000)
    kind = rng.random(60000)
    base = np.zeros((60000, 3))
    for lo, hi, c in ((0, .46, (204, 172, 146)), (.46, .62, (186, 146, 120)), (.62, .88, (186, 178, 166)), (.88, 1.01, (82, 74, 70))):
        s = (kind >= lo) & (kind < hi)
        base[s] = np.array(c) * rng.normal(1, .07, (s.sum(), 1))
    rgb = cv2.GaussianBlur(base[ids].astype(np.float32), (0, 0), .7)

    big, mid, fine = fnoise(rng, N, 1, 6, 1.2), fnoise(rng, N, 5, 40, 1.1), fnoise(rng, N, 40, 400, .6)
    rgb *= (1 + .07 * big + .05 * mid)[:, :, None]
    rust = np.clip(.5 * fnoise(rng, N, 2, 18) + .1, 0, .5)[:, :, None]
    rgb = rgb * (1 - rust) + rgb * np.array((1.0, .84, .64)) * rust
    # Weathering rind: the broad grey-brown varnish that tones the pink down
    varnish = np.clip(.34 + .22 * big + .20 * mid, 0, .72)[:, :, None]
    rgb = rgb * (1 - varnish) + np.array((142, 124, 110)) * (1 + .05 * fine[:, :, None]) * varnish

    # Dark varnish left by runoff: streaks that run down the tile, so down every cliff
    fx, fy = np.abs(np.fft.fftfreq(N) * N)[None, :], np.abs(np.fft.fftfreq(N) * N)[:, None]
    sp = np.fft.fft2(rng.standard_normal((N, N))) * ((fx >= 3) & (fx <= 60) & (fy <= 5)) * np.maximum(fx, 1) ** -.7
    st = np.fft.ifft2(sp).real; st = st / st.std() + .45 * mid
    streak = np.clip((st - .55) * .75, 0, .78)[:, :, None]
    rgb = rgb * (1 - streak) + np.array((86, 78, 70)) * (1 + .06 * fine[:, :, None]) * streak

    h = .9 * big + .55 * mid + .28 * fine
    # Pits where crystals have dropped out
    pits = np.clip(fnoise(rng, N, 25, 90) - 1.5, 0, 1.4)
    h -= pits * 1.1
    rgb *= (1 - .30 * np.clip(pits, 0, 1))[:, :, None]
    # Hairline fractures in two joint directions, wrapped by integer wave numbers
    yy, xx = np.mgrid[0:N, 0:N] / N
    for kx, ky, off, w in ((1, 4, .2, .010), (1, 3, .62, .007), (3, -1, .4, .009), (4, -1, .85, .006)):
        p = (kx * xx + ky * yy + off + .11 * fnoise(rng, N, 1, 7) * .5 + .012 * mid) % 1
        d = np.abs(p - .5)
        live = np.clip(fnoise(rng, N, 1, 5) * 1.4 + .35, 0, 1)
        c = np.exp(-(d / w) ** 2) * live
        h -= 2.6 * c
        rgb *= (1 - .62 * c)[:, :, None]
        h -= .5 * np.exp(-(d / (w * 6)) ** 2) * live
    # Lichen: charcoal and grey-green crusts, a little orange
    for lo, hi, th, col, amt in ((8, 70, 1.15, (74, 72, 66), .62), (14, 110, 1.55, (148, 152, 120), .62), (20, 140, 2.15, (190, 122, 50), .7)):
        n = fnoise(rng, N, lo, hi, 1.0) + .35 * fnoise(rng, N, 100, 420, .2)
        m = (np.clip((n - th) * 3.0, 0, 1) * amt)[:, :, None]
        rgb = rgb * (1 - m) + np.array(col) * (1 + .08 * fine[:, :, None]) * m
        h += .08 * m[:, :, 0]
    save("Granite", rgb, h, .85, smooth=.16, ao=.7)


def grus():
    rng = np.random.default_rng(6)
    ids, d, edge = voronoi(rng, N, 15000)
    size = rng.uniform(.5, 1.5, 15000)
    h = np.clip(edge / 5.5, 0, 1) ** .6 * size[ids]
    kind = rng.random(15000)
    col = np.where(kind[:, None] < .6, (200, 162, 136), np.where(kind[:, None] < .85, (178, 162, 146), np.where(kind[:, None] < .95, (150, 112, 88), (92, 82, 76)))) * rng.normal(1, .10, (15000, 1))
    rgb = col[ids].astype(np.float32) * (.50 + .52 * np.clip(edge / 4.5, 0, 1))[:, :, None]
    sand = np.clip(.5 + .35 * fnoise(rng, N, 7, 40), 0, 1)
    s = (sand * (1 - np.clip(h - .75, 0, 1)))[:, :, None]
    grit = 1 + .13 * fnoise(rng, N, 100, 500, 0)[:, :, None]
    rgb = rgb * (1 - .75 * s) + np.array((184, 150, 122)) * grit * .75 * s
    t = Tile(N, (0, 0, 0)); t.h.set_source_rgb(0, 0, 0); t.h.paint()
    for _ in range(420):
        t.blade(*(rng.random(2) * N), rng.random() * 6.28, rng.uniform(14, 34), 1.7, jitter(rng, (150, 122, 80), .15), .9)
    c2, h2 = t.arrays()
    k = np.clip(h2 * 2, 0, 1)[:, :, None]
    save("Grus", rgb * (1 - k) + c2 * k, h * (1 - .6 * s[:, :, 0]) + .2 * fnoise(rng, N, 7, 30), .6, smooth=.12)


def water():
    """HDRP detail map: R albedo, G normal y, B smoothness, A normal x. Neutral except the ripples."""
    rng = np.random.default_rng(7)
    f = np.fft.fftfreq(N) * N
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx, fy)
    ang = np.arctan2(fy, fx) - .6
    amp = np.where((r >= 5) & (r <= 120), np.maximum(r, 1) ** -1.75, 0) * (.35 + np.cos(ang) ** 2)
    h = np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * amp).real
    n = normal((h / h.std()).astype(np.float32), 1.6)
    half = np.full((N, N), 128, np.uint8)
    nx, ny = [((n[:, :, i] * .5 + .5) * 255 + .5).astype(np.uint8) for i in (0, 1)]
    cv2.imwrite(f"{OUT}/Water_Detail.png", np.dstack([half, ny, half, nx]))  # BGRA
    print("Water")


# ---------------------------------------------------------------- vegetation atlas

A = 2048


class Cell:
    """One atlas cell with its own clip; coordinates in pixels, y up from the cell's lower edge."""

    def __init__(self, ctx, x, y, w, h):
        self.ctx, self.w, self.h = ctx, w, h
        ctx.save()
        ctx.rectangle(x + 3, A - y - h + 3, w - 6, h - 6); ctx.clip()
        ctx.translate(x, A - y); ctx.scale(1, -1)
        ctx.set_line_cap(cairo.LINE_CAP_ROUND)

    def done(self): self.ctx.restore()

    def line(self, pts, width, rgb):
        c = self.ctx
        c.set_source_rgb(*[min(1, max(0, v / 255)) for v in rgb]); c.set_line_width(width)
        c.move_to(*pts[0])
        if len(pts) == 3: c.curve_to(*pts[1], *pts[1], *pts[2])
        else:
            for p in pts[1:]: c.line_to(*p)
        c.stroke()

    def leaf(self, x, y, r, a, squash, rgb):
        c = self.ctx
        c.save(); c.translate(x, y); c.rotate(a); c.scale(1, squash)
        c.set_source_rgb(*[min(1, max(0, v / 255)) for v in rgb])
        c.arc(0, 0, r, 0, 6.2832); c.fill(); c.restore()


def needles_fan(cell, rng, x, y, a, length, count, spread, pal, z, width=2.0):
    for i in range(count):
        t = a + rng.normal(0, spread)
        l = length * rng.uniform(.7, 1.1)
        ox, oy = x + rng.normal(0, 3), y + rng.normal(0, 3)
        cell.line([(ox, oy), (ox + math.cos(t) * l, oy + math.sin(t) * l)], width, jitter(rng, [v * z for v in pick(rng, pal)], .12))


PINE = [(5, (92, 112, 58)), (4, (76, 98, 50)), (3, (112, 128, 68)), (1, (136, 136, 78))]
SPRUCE = [(5, (74, 100, 68)), (4, (60, 86, 58)), (3, (94, 120, 84)), (1, (112, 130, 90))]


def ponderosa_bough(cell, rng):
    W, H = cell.w, cell.h
    mid = H / 2
    tips = []
    def spine(f): return (W * f * .86, mid + math.sin(f * 3) * 16)
    for f in np.linspace(.22, 1, 13):
        x, y = spine(f)
        for side in (-1, 1):
            if f > .97 and side < 0: continue
            L = (1 - abs(f - .55) * 1.1) * H * .40 * rng.uniform(.75, 1.1) + 24
            a = side * rng.uniform(.55, .95)
            tx, ty = x + math.cos(a) * L, y + math.sin(a) * L
            tips.append((x, y, tx, ty, a))
    cell.line([spine(0), spine(.5), spine(1)], 11, (96, 70, 50))
    for x, y, tx, ty, a in tips: cell.line([(x, y), (tx, ty)], 5, (104, 78, 54))
    order = [(tx - math.cos(a) * L * g, ty - math.sin(a) * L * g, a) for x, y, tx, ty, a in tips for L in [math.hypot(tx - x, ty - y)] for g in (.55, 0)]
    for layer, z in ((0, .50), (1, .78), (2, 1.04)):
        for x, y, a in order:
            needles_fan(cell, rng, x + rng.normal(0, 7), y + rng.normal(0, 7), a, 62 - layer * 9, 44 - layer * 8, 1.15, PINE, z, 2.6)
    ex, ey = spine(1)
    for z in (.6, .95): needles_fan(cell, rng, ex, ey, 0, 78, 70, .9, PINE, z, 2.6)


def spruce_bough(cell, rng):
    W, H = cell.w, cell.h
    mid = H / 2
    cell.line([(0, mid), (W * .5, mid + 8), (W * .97, mid)], 9, (84, 66, 52))
    twigs = []
    for i in range(23):
        f = .05 + .91 * i / 22
        for side in (-1, 1):
            L = H * .46 * (1 - f) ** .55 * (.55 + .45 * min(1, f * 5)) * rng.uniform(.52, 1.08) + 14
            twigs.append((W * f, mid + 5 * math.sin(f * 3), side * rng.uniform(.62, 1.05), L))
    for z, wid in ((.46, 4.2), (.78, 3.2), (1.06, 2.4)):
        for x, y, a, L in twigs:
            n = int(L / 4.2)
            for k in range(n):
                g = k / n
                px, py = x + math.cos(a) * L * g, y + math.sin(a) * L * g
                for s in (-1, 1):
                    t = a + s * rng.uniform(.5, .95)
                    l = rng.uniform(13, 22) * (1.1 - .4 * g)
                    cell.line([(px, py), (px + math.cos(t) * l, py + math.sin(t) * l)], wid, jitter(rng, [v * z * (.9 + .25 * g) for v in pick(rng, SPRUCE)], .10))
    for _ in range(120):
        a = rng.normal(0, .7)
        cell.line([(W * .93, mid), (W * .93 + math.cos(a) * 40, mid + math.sin(a) * 40)], 2.6, jitter(rng, SPRUCE[2][1], .1))


GOLD = [(6, (210, 166, 54)), (4, (222, 186, 82)), (3, (192, 134, 40)), (2.2, (162, 154, 66)), (.5, (196, 108, 44))]


def aspen_spray(cell, rng):
    W, H = cell.w, cell.h
    mid = H / 2
    twig = (150, 140, 118)
    spots = []
    cell.line([(0, mid), (W * .4, mid + 14), (W * .8, mid + 4)], 6, twig)
    for i in range(16):
        f = .12 + .68 * i / 15
        for side in (-1, 1):
            a = side * rng.uniform(.5, 1.1)
            L = H * .42 * (1 - .45 * f) * rng.uniform(.7, 1.1)
            x, y = W * f, mid + 12 * math.sin(f * 3)
            cell.line([(x, y), (x + math.cos(a) * L, y + math.sin(a) * L)], 3, twig)
            spots += [(x + math.cos(a) * L * g, y + math.sin(a) * L * g) for g in (.35, .65, .95, 1.05)]
    spots += [(W * .84, mid), (W * .9, mid + 20), (W * .9, mid - 24)]
    for z in (.52, .74, .92, 1.08):
        for x, y in spots:
            for _ in range(3):
                cell.leaf(x + rng.normal(0, 24), y + rng.normal(0, 22), rng.uniform(9, 13.5), rng.random() * 6.28, rng.uniform(.6, 1), jitter(rng, [v * z for v in pick(rng, GOLD)], .08))


def snag_branch(cell, rng):
    W, H = cell.w, cell.h
    def grow(x, y, a, L, w, depth):
        n = 5
        for i in range(n):
            a += rng.normal(0, .17)
            nx, ny = x + math.cos(a) * L / n, y + math.sin(a) * L / n
            cell.line([(x, y), (nx, ny)], max(w * (1 - i / n * .5), 2.2), jitter(rng, (134, 120, 108), .12))
            x, y = nx, ny
            if depth and rng.random() < .85:
                grow(x, y, a + rng.choice([-1, 1]) * rng.uniform(.5, 1.0), L * rng.uniform(.32, .55), w * .55, depth - 1)
    grow(0, H / 2, 0, W * .9, 13, 2)
    for _ in range(3): grow(W * rng.uniform(.1, .4), H / 2, rng.choice([-1, 1]) * rng.uniform(.5, .9), W * .4, 6, 1)


def sage_clump(cell, rng):
    W, H = cell.w, cell.h
    pal = [(5, (152, 160, 126)), (4, (132, 144, 110)), (3, (174, 178, 144)), (1, (180, 158, 92))]
    for _ in range(46):
        x = W / 2 + rng.normal(0, W * .05); a = math.pi / 2 + rng.normal(0, .62)
        L = H * rng.uniform(.4, .8)
        cell.line([(x, 0), (x + math.cos(a) * L * .6, L * .6), (x + math.cos(a) * L, math.sin(a) * L)], 4, (98, 82, 66))
    m = 3600
    for i in range(m):
        z = i / m
        a = rng.uniform(.04, .96) * math.pi
        d = math.sqrt(rng.uniform(.04, 1)) * (.86 + .12 * math.sin(a * 9))
        x, y = W / 2 + math.cos(a) * d * W * .46, math.sin(a) * d * H * .86 + 6
        t = math.atan2(y, x - W / 2) + rng.normal(0, .5)
        l = rng.uniform(14, 28)
        cell.line([(x, y), (x + math.cos(t) * l, y + math.sin(t) * l)], rng.uniform(3.5, 6), jitter(rng, [v * (.45 + .4 * z + .25 * y / H) for v in pick(rng, pal)], .09))


def grass_clump(cell, rng):
    W, H = cell.w, cell.h
    pal = [(5, (206, 184, 126)), (5, (186, 164, 108)), (3, (226, 208, 156)), (3, (156, 148, 92)), (.6, (170, 126, 80))]
    m = 300
    for i in range(m):  # a bunchgrass clump: narrow at the root, fanning to the tips
        z = i / m
        lean = rng.normal(0, .34)
        x = W * (.5 + .13 * lean + rng.normal(0, .055))
        L = H * rng.uniform(.38, .97) * (1 - .30 * min(1, abs(lean)))
        tip = (x + lean * W * .46 * L / H, L)
        tip = (min(W - 8, max(8, tip[0])), tip[1])
        col = jitter(rng, [v * (.55 + .5 * z) for v in pick(rng, pal)], .09)
        cell.line([(x, 0), (x + (tip[0] - x) * .22, L * .62), tip], rng.uniform(4.2, 7.0), col)
        if rng.random() < .22:
            for k in range(7):
                cell.leaf(tip[0] - lean * k * 2.5, tip[1] - k * 6, 5, rng.random() * 3, .6, jitter(rng, (214, 188, 130), .1))


def solid_needles(cell, rng):
    c = cell.ctx
    c.set_source_rgb(.10, .13, .07); c.paint()
    m = 5200
    for i in range(m):
        z = i / m
        x, y = rng.uniform(-20, cell.w + 20), rng.uniform(-20, cell.h + 20)
        needles_fan(cell, rng, x, y, rng.normal(.2, .9), 34, 5, .5, PINE if rng.random() < .6 else SPRUCE, .30 + .62 * z, 3)


def solid_aspen(cell, rng):
    c = cell.ctx
    c.set_source_rgb(.34, .24, .06); c.paint()
    m = 5200
    for i in range(m):
        z = i / m
        cell.leaf(rng.uniform(0, cell.w), rng.uniform(0, cell.h), rng.uniform(11, 17), rng.random() * 6.28, rng.uniform(.6, 1), jitter(rng, [v * (.42 + .62 * z) for v in pick(rng, GOLD)], .08))


def bark_strip(kind, rng):
    """128 x 2048 RGB, bottom of the trunk at the last row; wraps left to right."""
    w, h = 128, A
    f = np.fft.fft2
    def wn(lox, hix, loy, hiy, s=1.0):
        fx, fy = np.abs(np.fft.fftfreq(w) * w)[None, :], np.abs(np.fft.fftfreq(h) * h)[:, None]
        m = ((fx >= lox) & (fx <= hix) & (fy >= loy) & (fy <= hiy)) * np.maximum(np.hypot(fx, fy / 16), .5) ** -s
        z = np.fft.ifft2(f(rng.standard_normal((h, w))) * m).real
        return z / z.std()
    up = np.linspace(1, 0, h)[:, None]
    fine = wn(8, 64, 60, 900, .4)
    if kind == 0:    # ponderosa: cinnamon plates, black furrows, darker toward the top
        plate = wn(2, 9, 12, 90, .5)
        fur = np.clip(1.25 - np.abs(plate) * 2.6, 0, 1)
        col = np.array((164, 112, 78)) * (1 + .10 * wn(1, 6, 4, 60) + .10 * fine)[:, :, None]
        col = col * (1 - .80 * fur)[:, :, None]
        return col * (1 - .30 * up)[:, :, None]
    if kind == 1:    # spruce: thin grey-brown scales
        s = wn(4, 30, 50, 400, .3)
        return np.array((116, 96, 82)) * (1 + .17 * s + .10 * fine - .35 * np.clip(s - 1, 0, 1))[:, :, None]
    if kind == 2:    # aspen: cream, with black branch scars and lenticels, rough dark foot
        col = np.array((216, 210, 186)) * (1 + .035 * wn(1, 5, 3, 40) + .03 * fine)[:, :, None]
        img = col.astype(np.float32).copy()
        for _ in range(70):
            x, y, r = rng.uniform(0, w), rng.uniform(0, h), rng.uniform(5, 17)
            for ox in (-w, 0, w):
                cv2.ellipse(img, (int(x + ox), int(y)), (int(r), int(r * rng.uniform(.35, .8))), 0, 0, 360, (46, 42, 38), -1, cv2.LINE_AA)
                cv2.ellipse(img, (int(x + ox), int(y - r * .9)), (int(r * 1.7), int(r * .6)), 0, 195, 345, (70, 64, 56), 2, cv2.LINE_AA)
        for _ in range(420):
            x, y = rng.integers(0, w), rng.integers(0, h)
            cv2.line(img, (int(x), int(y)), (int(x + rng.integers(6, 26)), int(y)), (126, 116, 98), 1, cv2.LINE_AA)
        foot = np.clip((np.linspace(0, 1, h)[:, None] - .86) * 7 + .4 * wn(3, 20, 20, 200), 0, 1) * (np.linspace(0, 1, h)[:, None] > .80)
        return img * (1 - .62 * foot)[:, :, None]
    s = wn(5, 40, 0, 14, .4)  # snag: silvered wood, long checks
    chk = np.clip(1.1 - np.abs(s) * 3, 0, 1)
    warm = np.clip(.4 + .4 * wn(1, 4, 1, 8), 0, 1)[:, :, None]
    return (np.array((168, 156, 144)) * (1 - warm) + np.array((146, 112, 88)) * warm) * (1 + .08 * fine - .5 * chk)[:, :, None]


def vegetation():
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, A, A)
    ctx = cairo.Context(surf)
    cells = [ponderosa_bough, spruce_bough, aspen_spray, snag_branch, sage_clump, grass_clump, solid_needles, solid_aspen]
    for i, paint in enumerate(cells):
        c = Cell(ctx, 512 + (i & 1) * 768, (i >> 1) * 512, 768, 512)
        paint(c, np.random.default_rng(100 + i)); c.done()
    surf.flush()
    a = np.frombuffer(surf.get_data(), np.uint8).reshape(A, A, 4).astype(np.float32)
    alpha = a[:, :, 3]
    rgb = a[:, :, :3][:, :, ::-1] / np.maximum(alpha, 1)[:, :, None] * 255
    # Bleed colour outward under the transparent texels, so mipmaps never pick up a dark fringe.
    fill, weight = rgb * (alpha > 128)[:, :, None], (alpha > 128).astype(np.float32)
    out = rgb.copy()
    done = alpha > 128
    for s in (2, 6, 18, 54, 120):
        k = cv2.GaussianBlur(weight, (0, 0), s)
        m = cv2.GaussianBlur(fill, (0, 0), s) / np.maximum(k, 1e-5)[:, :, None]
        new = ~done & (k > .004)
        out[new] = m[new]
        done |= new
    for k in range(4):
        out[:, k * 128:(k + 1) * 128] = bark_strip(k, np.random.default_rng(200 + k))
        alpha[:, k * 128:(k + 1) * 128] = 255
    res = np.dstack([np.clip(out, 0, 255)[:, :, ::-1], alpha]).astype(np.uint8)
    cv2.imwrite(f"{OUT}/Vegetation_D.png", res)
    print("Vegetation")


ALL = dict(meadow=meadow, sedge=sedge, sage=sage, duff=duff, granite=granite, grus=grus, water=water, vegetation=vegetation)
if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for name in sys.argv[1:] or ALL:
        ALL[name]()
