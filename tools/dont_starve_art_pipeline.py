# -*- coding: utf-8 -*-
"""
Don't Starve: Shipwrecked inspired hand-drawn ink & parchment art pipeline for Raft mods.
Non-AI, deterministic, zero rate-limit. Generates seamless textures, sketchy UI frames/rings,
unified woodcut-ink styled icons (from CC-BY 3.0 game-icons SVGs + existing sprites),
and preview sheets for visual inspection.
"""

import argparse
import base64
import io
import math
import os
import re
import xml.etree.ElementTree as ET

import cv2
import numpy as np
import resvg_py
from PIL import Image, ImageDraw, ImageFont


REPO_ROOT = r"c:\Users\V_V25\Documents\Project\RML\raft-mods"
ATLAS_DIR = os.path.join(REPO_ROOT, "mods", "raft-atlas")
EMBEDDED_CS = os.path.join(ATLAS_DIR, "src", "Assets", "EmbeddedTextures.cs")
SVG_SRC_DIR = os.path.join(ATLAS_DIR, "art", "svg_src")
OUT_DIR = os.path.join(ATLAS_DIR, "art", "generated_ds")
ARTIFACT_DIR = r"C:\Users\V_V25\.gemini\antigravity\brain\d4e15ca1-1086-45b7-9da0-cbd4cc6435bf"


# ---------------------------------------------------------------------------
# Periodic seamless FBM noise (toroidal tileable)
# ---------------------------------------------------------------------------
def periodic_value_noise(size: int, grid: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    base = rng.random((grid, grid), dtype=np.float32)
    # Build smooth periodic interpolation via FFT or bilinear-cosine on wrapped grid
    y = np.linspace(0, grid, size, endpoint=False, dtype=np.float32)
    x = np.linspace(0, grid, size, endpoint=False, dtype=np.float32)
    yi = np.floor(y).astype(np.int32)
    xi = np.floor(x).astype(np.int32)
    yf = y - yi
    xf = x - xi
    # Smoothstep
    yf = yf * yf * (3.0 - 2.0 * yf)
    xf = xf * xf * (3.0 - 2.0 * xf)

    yi0 = yi % grid
    yi1 = (yi + 1) % grid
    xi0 = xi % grid
    xi1 = (xi + 1) % grid

    v00 = base[np.ix_(yi0, xi0)]
    v10 = base[np.ix_(yi1, xi0)]
    v01 = base[np.ix_(yi0, xi1)]
    v11 = base[np.ix_(yi1, xi1)]

    top = v00 * (1.0 - xf[None, :]) + v01 * xf[None, :]
    bot = v10 * (1.0 - xf[None, :]) + v11 * xf[None, :]
    return top * (1.0 - yf[:, None]) + bot * yf[:, None]


def periodic_fbm(size: int, octaves=(4, 8, 16, 32, 64), weights=(0.40, 0.28, 0.16, 0.10, 0.06), seed=42) -> np.ndarray:
    acc = np.zeros((size, size), dtype=np.float32)
    wsum = 0.0
    for idx, (g, w) in enumerate(zip(octaves, weights)):
        acc += periodic_value_noise(size, g, seed + idx * 131) * w
        wsum += w
    acc /= max(wsum, 1e-6)
    return np.clip(acc, 0.0, 1.0)


# ---------------------------------------------------------------------------
# Texture Generators
# ---------------------------------------------------------------------------
def generate_dark_parchment(size: int = 512) -> Image.Image:
    """Seamless Don't Starve dark charcoal-sepia parchment for void & fog."""
    n1 = periodic_fbm(size, (4, 8, 16, 32, 64), (0.38, 0.28, 0.18, 0.10, 0.06), seed=101)
    n2 = periodic_fbm(size, (8, 24, 64, 128), (0.25, 0.25, 0.25, 0.25), seed=202)
    rng = np.random.default_rng(303)
    fine = rng.normal(0.0, 0.022, (size, size)).astype(np.float32)

    # Subtle directional paper fibers
    fiber_h = cv2.GaussianBlur(rng.normal(0.0, 0.04, (size, size)).astype(np.float32), (15, 1), 0)
    fiber_v = cv2.GaussianBlur(rng.normal(0.0, 0.04, (size, size)).astype(np.float32), (1, 15), 0)

    tone = 0.55 * n1 + 0.45 * n2 - 0.5
    val = np.clip(0.5 + tone * 0.42 + fine + (fiber_h + fiber_v) * 0.5, 0.0, 1.0)

    # Charcoal sepia palette: #15110E -> #292119
    r = np.clip(21 + val * 22, 0, 255)
    g = np.clip(17 + val * 18, 0, 255)
    b = np.clip(14 + val * 13, 0, 255)
    rgb = np.stack([r, g, b], axis=-1).astype(np.uint8)
    return Image.fromarray(rgb, mode="RGB")


def generate_ocean_tex(size: int = 512) -> Image.Image:
    """Seamless Don't Starve: Shipwrecked muted slate-teal ocean with hand-drawn ink wavelets."""
    n1 = periodic_fbm(size, (4, 8, 16, 32), (0.45, 0.30, 0.15, 0.10), seed=404)
    n2 = periodic_fbm(size, (12, 24, 48, 96), (0.30, 0.30, 0.25, 0.15), seed=505)
    rng = np.random.default_rng(606)
    grain = rng.normal(0.0, 0.018, (size, size)).astype(np.float32)

    t = np.clip(0.6 * n1 + 0.4 * n2 + grain, 0.0, 1.0)
    # Vintage Shipwrecked teal: #2A4E54 -> #427275
    r = np.clip(40 + t * 28, 0, 255)
    g = np.clip(76 + t * 40, 0, 255)
    b = np.clip(82 + t * 38, 0, 255)
    arr = np.stack([r, g, b], axis=-1).astype(np.uint8)

    # Overlay sparse hand-drawn dark-ink wave curls (toroidal wrapped)
    wave_layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(wave_layer)
    rng_w = np.random.default_rng(707)
    for _ in range(34):
        cx = float(rng_w.uniform(0, size))
        cy = float(rng_w.uniform(0, size))
        span = float(rng_w.uniform(18, 34))
        amp = float(rng_w.uniform(3.0, 5.5))
        pts = []
        steps = 12
        for s in range(steps + 1):
            u = s / steps
            px = cx + (u - 0.5) * span
            py = cy + math.sin(u * math.pi * 2.0) * amp * (1.0 - abs(u - 0.5) * 0.6)
            pts.append((px, py))
        # Draw wrapped across 3x3 tile offsets so waves never clip at edges
        ink_col = (20, 38, 42, int(rng_w.integers(95, 145)))
        hi_col = (186, 214, 208, int(rng_w.integers(45, 80)))
        for ox in (-size, 0, size):
            for oy in (-size, 0, size):
                if -50 <= cx + ox <= size + 50 and -50 <= cy + oy <= size + 50:
                    shifted = [(x + ox, y + oy) for x, y in pts]
                    draw.line([(x, y + 1.5) for x, y in shifted], fill=hi_col, width=2)
                    draw.line(shifted, fill=ink_col, width=2)

    base = Image.fromarray(arr, mode="RGB").convert("RGBA")
    out = Image.alpha_composite(base, wave_layer).convert("RGB")
    return out


def generate_card_bg(size: int = 256) -> Image.Image:
    """9-slice friendly aged parchment panel with irregular sketchy ink border."""
    n = periodic_fbm(size, (4, 8, 16, 32, 64), (0.35, 0.25, 0.20, 0.12, 0.08), seed=808)
    rng = np.random.default_rng(909)
    grain = rng.normal(0.0, 0.015, (size, size)).astype(np.float32)
    t = np.clip(n + grain, 0.0, 1.0)

    # Warm parchment #D9C39B -> #ECE0C4
    r = np.clip(212 + t * 26, 0, 255)
    g = np.clip(189 + t * 28, 0, 255)
    b = np.clip(147 + t * 28, 0, 255)

    # Subtle inner edge shading
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    dist_edge = np.minimum(np.minimum(xx, size - 1 - xx), np.minimum(yy, size - 1 - yy))
    shade = np.clip(dist_edge / 26.0, 0.0, 1.0)
    dark_factor = 0.86 + 0.14 * shade
    r *= dark_factor
    g *= dark_factor
    b *= dark_factor

    # Organic torn outer alpha (safe for 9-slice with ~32px border)
    margin = 10.0
    wobble_x = np.sin(yy * 0.11) * 1.4 + np.cos(yy * 0.29) * 0.8
    wobble_y = np.sin(xx * 0.11) * 1.4 + np.cos(xx * 0.27) * 0.8
    dx = np.minimum(xx - (margin + wobble_x), (size - 1 - margin + wobble_x) - xx)
    dy = np.minimum(yy - (margin + wobble_y), (size - 1 - margin + wobble_y) - yy)
    d = np.minimum(dx, dy)
    alpha = np.clip(d * 1.1, 0.0, 1.0) * 250.0

    rgba = np.stack([r, g, b, alpha], axis=-1).astype(np.uint8)
    img = Image.fromarray(rgba, mode="RGBA")
    draw = ImageDraw.Draw(img)

    # Hand-drawn jittered outer & inner ink borders
    def draw_sketchy_rect(inset, color, width, seed_val):
        rgen = np.random.default_rng(seed_val)
        x0, y0, x1, y1 = inset, inset, size - 1 - inset, size - 1 - inset
        corners = [(x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0)]
        pts = []
        for i in range(4):
            ax, ay = corners[i]
            bx, by = corners[i + 1]
            segs = 22
            for s in range(segs):
                u = s / segs
                px = ax + (bx - ax) * u + float(rgen.normal(0, 0.55))
                py = ay + (by - ay) * u + float(rgen.normal(0, 0.55))
                pts.append((px, py))
        pts.append(pts[0])
        draw.line(pts, fill=color, width=width, joint="curve")

    draw_sketchy_rect(13, (22, 16, 11, 245), 3, 1111)
    draw_sketchy_rect(19, (62, 44, 28, 175), 1, 1112)
    return img


def draw_sketchy_circle(draw: ImageDraw.ImageDraw, cx: float, cy: float, radius: float,
                        color: tuple, width: int, seed: int, wobble_amp: float = 1.6, steps: int = 160):
    rng = np.random.default_rng(seed)
    phase1 = float(rng.uniform(0, 6.28))
    phase2 = float(rng.uniform(0, 6.28))
    pts = []
    for i in range(steps + 1):
        a = (i / steps) * math.pi * 2.0
        dr = math.sin(a * 5.0 + phase1) * wobble_amp * 0.55 + math.cos(a * 11.0 + phase2) * wobble_amp * 0.45
        rr = radius + dr
        pts.append((cx + math.cos(a) * rr, cy + math.sin(a) * rr))
    draw.line(pts, fill=color, width=width, joint="curve")


def generate_radar_ring(size: int = 1024) -> Image.Image:
    """Hand-drawn sketchy nautical radar boundary ring with 72 ticks."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    c = size * 0.5
    r_outer = size * 0.468
    r_inner = size * 0.452

    # Subtle dark ink shadow under cream-ink lines for legibility
    draw_sketchy_circle(draw, c, c, r_outer, (15, 11, 8, 185), 6, seed=2101, wobble_amp=2.2, steps=240)
    draw_sketchy_circle(draw, c, c, r_outer, (216, 194, 152, 210), 3, seed=2101, wobble_amp=2.2, steps=240)
    draw_sketchy_circle(draw, c, c, r_inner, (216, 194, 152, 145), 2, seed=2102, wobble_amp=1.8, steps=240)

    for i in range(72):
        ang = (i / 72.0) * math.pi * 2.0
        is_cardinal = (i % 18) == 0
        is_major = (i % 6) == 0
        tlen = 22.0 if is_cardinal else (14.0 if is_major else 7.0)
        w = 4 if is_cardinal else (2 if is_major else 1)
        alpha = 225 if is_cardinal else (180 if is_major else 120)
        p0 = (c + math.cos(ang) * (r_outer - tlen), c + math.sin(ang) * (r_outer - tlen))
        p1 = (c + math.cos(ang) * (r_outer + 3.0), c + math.sin(ang) * (r_outer + 3.0))
        draw.line([p0, p1], fill=(15, 11, 8, alpha), width=w + 2)
        draw.line([p0, p1], fill=(224, 202, 160, alpha), width=w)
    return img


def generate_selection_ring(size: int = 128, tracked: bool = False) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    c = size * 0.5
    if not tracked:
        draw_sketchy_circle(draw, c, c, size * 0.42, (16, 12, 8, 200), 6, seed=3101, wobble_amp=1.4, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.42, (238, 220, 175, 235), 3, seed=3101, wobble_amp=1.4, steps=80)
    else:
        draw_sketchy_circle(draw, c, c, size * 0.43, (20, 12, 5, 210), 6, seed=3201, wobble_amp=1.3, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.43, (245, 188, 66, 245), 3, seed=3201, wobble_amp=1.3, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.36, (245, 188, 66, 175), 2, seed=3202, wobble_amp=1.0, steps=80)
        for i in range(4):
            a = i * math.pi * 0.5
            p0 = (c + math.cos(a) * size * 0.34, c + math.sin(a) * size * 0.34)
            p1 = (c + math.cos(a) * size * 0.48, c + math.sin(a) * size * 0.48)
            draw.line([p0, p1], fill=(20, 12, 5, 220), width=5)
            draw.line([p0, p1], fill=(255, 206, 86, 250), width=2)
    return img


def generate_vignette(w: int = 512, h: int = 288) -> Image.Image:
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    nx = (xx / (w - 1) - 0.5) * 2.0
    ny = (yy / (h - 1) - 0.5) * 2.0
    r = np.sqrt(nx * nx * 0.85 + ny * ny * 1.10)
    alpha = np.clip((r - 0.52) / 0.72, 0.0, 1.0)
    alpha = (alpha ** 1.65) * 195.0
    rgba = np.zeros((h, w, 4), dtype=np.uint8)
    rgba[..., 0] = 8
    rgba[..., 1] = 6
    rgba[..., 2] = 5
    rgba[..., 3] = alpha.astype(np.uint8)
    return Image.fromarray(rgba, mode="RGBA")


# ---------------------------------------------------------------------------
# SVG Rasterizer & Don't Starve Woodcut-Ink Stylizer
# ---------------------------------------------------------------------------
def strip_svg_black_bg(svg_text: str) -> str:
    """Remove game-icons full-bleed black background path/rect so alpha is clean."""
    root = ET.fromstring(svg_text)
    ns_strip = re.sub(r'\{[^}]+\}', '', root.tag)
    to_remove = []
    for child in list(root):
        tag = re.sub(r'\{[^}]+\}', '', child.tag)
        fill = (child.attrib.get("fill") or "").strip().lower()
        d = (child.attrib.get("d") or "").strip().lower().replace(" ", "")
        if tag == "path" and fill in ("", "#000", "#000000", "black") and ("h512v512" in d or d.startswith("m00h512")):
            to_remove.append(child)
        elif tag == "rect" and fill in ("", "#000", "#000000", "black"):
            to_remove.append(child)
    for child in to_remove:
        root.remove(child)
    return ET.tostring(root, encoding="unicode")


def render_svg_silhouette(svg_path: str, size: int = 256, pad_ratio: float = 0.16, rotate_deg: float = 0.0) -> Image.Image:
    with open(svg_path, "r", encoding="utf-8") as f:
        svg_text = f.read()
    clean_svg = strip_svg_black_bg(svg_text)
    inner = int(round(size * (1.0 - 2.0 * pad_ratio)))
    png_bytes = resvg_py.svg_to_bytes(clean_svg, width=inner, height=inner)
    im = Image.open(io.BytesIO(png_bytes)).convert("RGBA")
    if abs(rotate_deg) > 0.1:
        im = im.rotate(rotate_deg, resample=Image.BICUBIC, expand=False)
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    offset = (size - inner) // 2
    canvas.paste(im, (offset, offset), im)
    return canvas


def add_ink_outline_and_halo(rgba: np.ndarray, outline_px: int = 7, halo_px: int = 5) -> np.ndarray:
    """Add crisp thick Don't Starve ink outline (#130E0A) + soft warm paper halo."""
    alpha = rgba[..., 3]
    mask = (alpha > 32).astype(np.uint8) * 255

    k_out = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (outline_px * 2 + 1, outline_px * 2 + 1))
    dil_out = cv2.dilate(mask, k_out)
    dil_out_blur = cv2.GaussianBlur(dil_out.astype(np.float32), (3, 3), 0.7) / 255.0

    k_halo = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, ((outline_px + halo_px) * 2 + 1, (outline_px + halo_px) * 2 + 1))
    dil_halo = cv2.dilate(mask, k_halo)
    halo_alpha = (cv2.GaussianBlur(dil_halo.astype(np.float32), (9, 9), 3.0) / 255.0) * 0.34

    h, w = alpha.shape
    out = np.zeros((h, w, 4), dtype=np.float32)

    # Layer 1: Warm parchment halo
    out[..., 0] = 236.0
    out[..., 1] = 216.0
    out[..., 2] = 175.0
    out[..., 3] = halo_alpha

    # Layer 2: Thick dark ink outline (#140F0B)
    ink_a = dil_out_blur
    inv_ink = 1.0 - ink_a
    out[..., 0] = 20.0 * ink_a + out[..., 0] * inv_ink * out[..., 3] / np.maximum(ink_a + out[..., 3] * inv_ink, 1e-5)
    out[..., 1] = 15.0 * ink_a + out[..., 1] * inv_ink * out[..., 3] / np.maximum(ink_a + out[..., 3] * inv_ink, 1e-5)
    out[..., 2] = 11.0 * ink_a + out[..., 2] * inv_ink * out[..., 3] / np.maximum(ink_a + out[..., 3] * inv_ink, 1e-5)
    out[..., 3] = ink_a + out[..., 3] * inv_ink

    # Layer 3: Foreground sprite
    fg_a = rgba[..., 3].astype(np.float32) / 255.0
    inv_fg = 1.0 - fg_a
    new_a = fg_a + out[..., 3] * inv_fg
    safe_a = np.maximum(new_a, 1e-5)
    for c in range(3):
        out[..., c] = (rgba[..., c].astype(np.float32) * fg_a + out[..., c] * out[..., 3] * inv_fg) / safe_a
    out[..., 3] = new_a * 255.0
    return np.clip(out, 0, 255).astype(np.uint8)


def stylize_svg_icon(svg_path: str, top_rgb: tuple, bot_rgb: tuple, seed: int, rotate_deg: float = 0.0) -> Image.Image:
    """Turn a crisp SVG silhouette into a Don't Starve woodcut-ink + watercolor icon."""
    size = 256
    sil = render_svg_silhouette(svg_path, size=size, pad_ratio=0.16, rotate_deg=rotate_deg)
    arr = np.array(sil, dtype=np.uint8)
    alpha = arr[..., 3].astype(np.float32) / 255.0

    # Organic hand-drawn wobble via smooth low-frequency displacement
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    dx = np.sin(yy * 0.065 + seed) * 1.4 + np.cos(xx * 0.05 + seed * 0.7) * 0.8
    dy = np.cos(xx * 0.065 + seed * 1.3) * 1.4 + np.sin(yy * 0.05 + seed * 0.4) * 0.8
    alpha = cv2.remap(alpha, (xx + dx), (yy + dy), cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)

    # Vertical 2-tone muted watercolor gradient + paper grain + diagonal woodcut hatching
    v = np.linspace(0.0, 1.0, size, dtype=np.float32)[:, None]
    rng = np.random.default_rng(seed)
    grain = cv2.GaussianBlur(rng.normal(0.0, 0.05, (size, size)).astype(np.float32), (5, 5), 1.2)

    # Woodcut diagonal hatching strongest in lower 60%
    hatch_coord = (xx + yy) * 0.55
    hatch = (np.sin(hatch_coord) > 0.65).astype(np.float32) * np.clip((v - 0.35) * 1.5, 0.0, 1.0) * 0.22

    # Inner dark ink edge inside silhouette for hand-drawn depth
    mask_u8 = (alpha > 0.35).astype(np.uint8) * 255
    eroded = cv2.erode(mask_u8, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5)))
    inner_rim = np.clip((mask_u8.astype(np.float32) - eroded.astype(np.float32)) / 255.0, 0.0, 1.0) * 0.35

    colored = np.zeros((size, size, 4), dtype=np.uint8)
    for c in range(3):
        base_c = top_rgb[c] * (1.0 - v) + bot_rgb[c] * v
        mod = base_c * (1.0 + grain - hatch - inner_rim)
        colored[..., c] = np.clip(mod, 0, 255).astype(np.uint8)
    colored[..., 3] = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)

    outlined = add_ink_outline_and_halo(colored, outline_px=7, halo_px=5)
    return Image.fromarray(outlined, mode="RGBA").resize((128, 128), Image.LANCZOS)


def stylize_existing_icon(raw_bytes: bytes, desat: float = 0.22, warm: float = 0.08) -> Image.Image:
    """Harmonize existing hand-drawn icons with unified vintage sepia wash + thick dark-ink outline."""
    im = Image.open(io.BytesIO(raw_bytes)).convert("RGBA")
    # Pad to 256x256 with generous margin so thick ink outline never clips
    padded = Image.new("RGBA", (256, 256), (0, 0, 0, 0))
    scaled = im.resize((196, 196), Image.LANCZOS)
    padded.paste(scaled, (30, 30), scaled)

    arr = np.array(padded, dtype=np.float32)
    rgb = arr[..., :3]
    lum = (rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114)[..., None]
    # Gentle vintage wash: slight desaturation + warm parchment tint
    rgb = rgb * (1.0 - desat) + lum * desat
    rgb[..., 0] = np.clip(rgb[..., 0] * (1.0 + warm * 0.8), 0, 255)
    rgb[..., 1] = np.clip(rgb[..., 1] * (1.0 + warm * 0.3), 0, 255)
    rgb[..., 2] = np.clip(rgb[..., 2] * (1.0 - warm * 0.9), 0, 255)
    arr[..., :3] = rgb

    outlined = add_ink_outline_and_halo(arr.astype(np.uint8), outline_px=6, halo_px=5)
    return Image.fromarray(outlined, mode="RGBA").resize((128, 128), Image.LANCZOS)


def extract_existing_embedded() -> dict:
    with open(EMBEDDED_CS, "r", encoding="utf-8") as f:
        text = f.read()
    out = {}
    for m in re.finditer(r'\{\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\}', text):
        out[m.group(1)] = base64.b64decode(m.group(2))
    return out


# ---------------------------------------------------------------------------
# Preview Contact Sheet & 1080p Full-Screen Mockup
# ---------------------------------------------------------------------------
def load_cn_font(size: int) -> ImageFont.FreeTypeFont:
    for p in (r"C:\Windows\Fonts\msyh.ttc", r"C:\Windows\Fonts\simhei.ttf", r"C:\Windows\Fonts\arial.ttf"):
        if os.path.exists(p):
            try:
                return ImageFont.truetype(p, size)
            except Exception:
                pass
    return ImageFont.load_default()


def build_contact_sheet(icons: dict, textures: dict, out_path: str):
    dark_bg = textures["ds_dark_parchment"].resize((180, 180))
    ocean_bg = textures["ds_ocean_tex"].resize((180, 180))
    cols = 6
    keys = list(icons.keys())
    rows = math.ceil(len(keys) / cols)
    cell_w, cell_h = 260, 165
    sheet_w = cols * cell_w + 40
    sheet_h = rows * cell_h + 310
    sheet = Image.new("RGB", (sheet_w, sheet_h), (20, 16, 13))
    draw = ImageDraw.Draw(sheet)
    f_title = load_cn_font(24)
    f_lbl = load_cn_font(15)

    draw.text((24, 16), "Raft Atlas 0.2.0 — 《饥荒》非 AI 墨水版画素材总览（左：暗底纸纹 / 右：青灰海面）", fill=(235, 218, 182), font=f_title)

    for idx, k in enumerate(keys):
        r = idx // cols
        c = idx % cols
        x0 = 20 + c * cell_w
        y0 = 64 + r * cell_h
        # Split swatch: left dark parchment, right Shipwrecked ocean
        sw_l = dark_bg.crop((0, 0, 120, 120))
        sw_r = ocean_bg.crop((0, 0, 120, 120))
        sheet.paste(sw_l, (x0 + 4, y0))
        sheet.paste(sw_r, (x0 + 124, y0))
        draw.rectangle([x0 + 4, y0, x0 + 244, y0 + 120], outline=(85, 68, 48), width=1)
        ico = icons[k].resize((96, 96), Image.LANCZOS)
        sheet.paste(ico, (x0 + 16, y0 + 12), ico)
        sheet.paste(ico, (x0 + 136, y0 + 12), ico)
        draw.text((x0 + 8, y0 + 126), k, fill=(224, 206, 170), font=f_lbl)

    # Bottom row: texture & UI swatches
    ty = 64 + rows * cell_h + 16
    draw.text((24, ty - 6), "无缝材质与手绘 UI 元素（暗墨纸纹 / 海难海面 / 撕边卡片 / 选中环 / 追踪环 / 刻度外圈）", fill=(235, 218, 182), font=f_lbl)
    swatch_items = [
        ("ds_dark_parchment", textures["ds_dark_parchment"].resize((180, 180))),
        ("ds_ocean_tex", textures["ds_ocean_tex"].resize((180, 180))),
        ("ds_card_bg", textures["ds_card_bg"].resize((180, 180))),
        ("ds_ring_hover", textures["ds_ring_hover"].resize((160, 160))),
        ("ds_ring_track", textures["ds_ring_track"].resize((160, 160))),
        ("ds_radar_ring", textures["ds_radar_ring"].resize((180, 180))),
    ]
    for i, (name, im) in enumerate(swatch_items):
        sx = 24 + i * 245
        sy = ty + 24
        if im.mode == "RGBA":
            bg_tile = dark_bg.crop((0, 0, 180, 180)).convert("RGBA")
            bg_tile.paste(im, ((180 - im.width) // 2, (180 - im.height) // 2), im)
            sheet.paste(bg_tile.convert("RGB"), (sx, sy))
        else:
            sheet.paste(im, (sx, sy))
        draw.text((sx, sy + 186), name, fill=(210, 192, 158), font=f_lbl)

    sheet.save(out_path)


def build_1080p_mockup(icons: dict, textures: dict, out_path: str):
    """Compose a realistic 1920x1080 full-screen Don't Starve sea chart mockup."""
    W, H = 1920, 1080
    canvas = Image.new("RGBA", (W, H), (22, 18, 14, 255))

    # Tile dark parchment across 1920x1080
    dp = textures["ds_dark_parchment"]
    for y in range(0, H, dp.height):
        for x in range(0, W, dp.width):
            canvas.paste(dp, (x, y))

    # Build tiled ocean layer
    ocean_full = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    oc = textures["ds_ocean_tex"]
    for y in range(0, H, oc.height):
        for x in range(0, W, oc.width):
            ocean_full.paste(oc, (x, y))

    # Explored organic sea mask (center around raft + explored wake path)
    mask = Image.new("L", (W, H), 0)
    mdraw = ImageDraw.Draw(mask)
    cx, cy = W // 2, H // 2
    explored_blobs = [
        (cx, cy, 240), (cx - 120, cy + 75, 190), (cx - 260, cy + 165, 175),
        (cx - 380, cy + 230, 160), (cx + 150, cy - 80, 185), (cx + 275, cy - 135, 155),
        (cx - 180, cy - 150, 175), (cx + 180, cy + 155, 165),
    ]
    for bx, by, br in explored_blobs:
        mdraw.ellipse([bx - br, by - br, bx + br, by + br], fill=245)
    # Feather mask organically
    mask_np = cv2.GaussianBlur(np.array(mask, dtype=np.float32), (81, 81), 24.0)
    mask = Image.fromarray(np.clip(mask_np, 0, 255).astype(np.uint8), mode="L")
    ocean_masked = Image.composite(ocean_full, canvas, mask)

    # Apply vignette
    vig = textures["ds_vignette"].resize((W, H), Image.BILINEAR)
    comp = Image.alpha_composite(ocean_masked, vig)

    # Draw 2200m radar ring (~880px diameter in mockup)
    ring = textures["ds_radar_ring"].resize((880, 880), Image.LANCZOS)
    comp.paste(ring, (cx - 440, cy - 440), ring)

    draw = ImageDraw.Draw(comp)
    f_sm = load_cn_font(15)
    f_md = load_cn_font(18)
    f_lg = load_cn_font(22)

    # Dashed wake trail behind raft
    wake_pts = [(cx - 390, cy + 235), (cx - 310, cy + 195), (cx - 220, cy + 150),
                (cx - 140, cy + 100), (cx - 65, cy + 52), (cx, cy)]
    for i in range(len(wake_pts) - 1):
        x0, y0 = wake_pts[i]
        x1, y1 = wake_pts[i + 1]
        for s in range(0, 6, 2):
            t0, t1 = s / 6.0, (s + 1.1) / 6.0
            a = int(60 + (i / len(wake_pts)) * 140)
            draw.line([
                (x0 + (x1 - x0) * t0, y0 + (y1 - y0) * t0),
                (x0 + (x1 - x0) * min(t1, 1.0), y0 + (y1 - y0) * min(t1, 1.0))
            ], fill=(232, 214, 174, a), width=3)

    def place_entity(key, px, py, size_px, label, hover=False, tracked=False, label_col=(244, 232, 202)):
        if hover:
            hr = textures["ds_ring_hover"].resize((size_px + 28, size_px + 28), Image.LANCZOS)
            comp.paste(hr, (px - (size_px + 28) // 2, py - (size_px + 28) // 2), hr)
        if tracked:
            tr = textures["ds_ring_track"].resize((size_px + 34, size_px + 34), Image.LANCZOS)
            comp.paste(tr, (px - (size_px + 34) // 2, py - (size_px + 34) // 2), tr)
        ico = icons[key].resize((size_px, size_px), Image.LANCZOS)
        comp.paste(ico, (px - size_px // 2, py - size_px // 2), ico)
        if label:
            bbox = draw.textbbox((0, 0), label, font=f_sm)
            tw = bbox[2] - bbox[0]
            lx, ly = px - tw // 2, py + size_px // 2 + 4
            draw.text((lx + 1, ly + 1), label, fill=(14, 10, 7, 230), font=f_sm)
            draw.text((lx, ly), label, fill=label_col, font=f_sm)

    # Place entities
    place_entity("island_small", cx - 190, cy - 145, 76, "热带小岛")
    place_entity("island_big", cx + 210, cy - 120, 86, "大型岛屿", hover=True)
    place_entity("island_boat", cx - 285, cy + 160, 74, "沉船岛")
    place_entity("island_pilot", cx + 185, cy + 155, 74, "坠机岛")
    place_entity("island_raft", cx - 95, cy + 210, 68, "废弃木筏")
    place_entity("story_vasagatan", cx + 115, cy - 260, 88, "瓦萨加坦号", tracked=True, label_col=(255, 222, 130))
    place_entity("flag", cx + 148, cy - 275, 52, "锚定:补给点")
    place_entity("raft", cx, cy, 70, "木筏")
    place_entity("player", cx + 16, cy - 12, 54, "")

    # Out-of-range story island pinned on 2200m ring edge (NE)
    ang = math.radians(-35)
    ex, ey = int(cx + math.cos(ang) * 440), int(cy + math.sin(ang) * 440)
    place_entity("story_balboa", ex, ey, 72, "巴波亚岛 (2.9km)", label_col=(255, 222, 130))

    # Hover tooltip near Large Island
    tip_bg = textures["ds_card_bg"].resize((280, 92), Image.LANCZOS)
    tx, ty = cx + 265, cy - 170
    comp.paste(tip_bg, (tx, ty), tip_bg)
    draw.text((tx + 24, ty + 18), "大型岛屿", fill=(35, 22, 12), font=f_md)
    draw.text((tx + 24, ty + 48), "东北 NE · 490m · 点击查看/追踪", fill=(72, 52, 34), font=f_sm)

    # Bottom-left selected entity detail card
    card = textures["ds_card_bg"].resize((400, 214), Image.LANCZOS)
    kx, ky = 44, H - 258
    comp.paste(card, (kx, ky), card)
    draw.text((kx + 32, ky + 24), "瓦萨加坦号 · 剧情岛", fill=(115, 28, 18), font=f_lg)
    draw.text((kx + 32, ky + 58), "方位：正北偏东 38° · 距离 640m", fill=(45, 30, 18), font=f_sm)
    draw.text((kx + 32, ky + 84), "搁浅豪华游轮，藏有方向舵与引擎蓝图。", fill=(55, 38, 22), font=f_sm)
    # Mock action buttons inside card
    for bx, blbl, bcol in [(kx + 32, "取消追踪", (162, 110, 42)), (kx + 150, "锚定插旗", (54, 104, 62)), (kx + 268, "视角居中", (68, 52, 36))]:
        draw.rounded_rectangle([bx, ky + 138, bx + 100, ky + 174], radius=4, fill=bcol, outline=(25, 16, 10), width=2)
        draw.text((bx + 17, ky + 146), blbl, fill=(250, 240, 218), font=f_sm)

    # Bottom-right compass rose + scale bar + recenter button + subtle hint
    rose = icons["compass_rose"].resize((96, 96), Image.LANCZOS)
    comp.paste(rose, (W - 148, H - 178), rose)
    anc = icons["icon_center"].resize((48, 48), Image.LANCZOS)
    comp.paste(anc, (W - 220, H - 152), anc)
    draw.line([(W - 380, H - 120), (W - 250, H - 120)], fill=(230, 212, 174), width=3)
    draw.line([(W - 380, H - 127), (W - 380, H - 113)], fill=(230, 212, 174), width=3)
    draw.line([(W - 250, H - 127), (W - 250, H - 113)], fill=(230, 212, 174), width=3)
    draw.text((W - 340, H - 146), "500 m", fill=(230, 212, 174), font=f_sm)
    hint_txt = "滚轮以指针缩放 · 左键选中/拖标 · 右键插旗 · Space 回中 · M/Esc 关闭"
    hb = draw.textbbox((0, 0), hint_txt, font=f_sm)
    draw.text((W - 44 - (hb[2] - hb[0]), H - 56), hint_txt, fill=(205, 188, 154, 195), font=f_sm)

    # Top-right hand-drawn close button
    draw.rounded_rectangle([W - 86, 32, W - 36, 82], radius=6, fill=(138, 36, 30, 235), outline=(228, 204, 160, 230), width=3)
    draw.line([(W - 71, 47), (W - 51, 67)], fill=(248, 238, 216), width=4)
    draw.line([(W - 51, 47), (W - 71, 67)], fill=(248, 238, 216), width=4)

    # Top-left subtle title watermark
    draw.text((44, 34), "航海图志 · 探索海域", fill=(232, 214, 176, 220), font=f_lg)

    comp.convert("RGB").save(out_path, quality=95)


def emit_embedded_textures_cs():
    """Encode generated_ds PNGs/JPEGs into EmbeddedTextures.cs (UTF-8 no BOM)."""
    entries = []

    def add_jpeg(key: str, src_name: str, quality: int = 90):
        im = Image.open(os.path.join(OUT_DIR, src_name)).convert("RGB")
        buf = io.BytesIO()
        im.save(buf, format="JPEG", quality=quality, optimize=True)
        entries.append((key, base64.b64encode(buf.getvalue()).decode("ascii")))

    def add_png(key: str, src_name: str, resize_to: tuple = None):
        im = Image.open(os.path.join(OUT_DIR, src_name)).convert("RGBA")
        if resize_to is not None:
            im = im.resize(resize_to, Image.LANCZOS)
        buf = io.BytesIO()
        im.save(buf, format="PNG", optimize=True)
        entries.append((key, base64.b64encode(buf.getvalue()).decode("ascii")))

    add_jpeg("ds_dark_parchment", "ds_dark_parchment.png", 90)
    add_jpeg("ds_ocean_tex", "ds_ocean_tex.png", 90)
    add_png("ds_card_bg", "ds_card_bg.png")
    add_png("ds_radar_ring", "ds_radar_ring.png", (768, 768))
    add_png("ds_ring_hover", "ds_ring_hover.png")
    add_png("ds_ring_track", "ds_ring_track.png")
    add_png("ds_vignette", "ds_vignette.png", (256, 144))

    icon_keys = [
        "island_small", "island_big", "island_pilot", "island_boat", "island_raft",
        "compass_rose", "track_target", "icon_center",
        "raft", "player", "flag", "chest", "danger", "camp",
        "story_locked", "story_unlocked",
        "story_radiotower", "story_vasagatan", "story_balboa", "story_caravan",
        "story_tangaroa", "story_varuna", "story_temperance", "story_utopia",
    ]
    for k in icon_keys:
        add_png(k, f"{k}.png", (112, 112))

    # Keep "island" alias for compatibility
    add_png("island", "island_small.png", (112, 112))

    lines = [
        "using System;",
        "using System.Collections.Generic;",
        "using UnityEngine;",
        "",
        "namespace RaftAtlas.Assets",
        "{",
        "    internal static class EmbeddedTextures",
        "    {",
        "        private static readonly Dictionary<string, string> Base64ByKey = new Dictionary<string, string>(StringComparer.Ordinal)",
        "        {",
    ]
    for k, b64 in entries:
        lines.append(f'            {{ "{k}", "{b64}" }},')
    lines.extend([
        "        };",
        "",
        "        private static readonly Dictionary<string, Sprite> SpriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);",
        "        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);",
        "",
        "        internal static Texture2D GetTexture(string key, TextureWrapMode wrapMode = TextureWrapMode.Clamp, bool readable = false)",
        "        {",
        "            if (string.IsNullOrEmpty(key)) return null;",
        "            Texture2D cached;",
        "            if (TextureCache.TryGetValue(key, out cached) && cached != null)",
        "            {",
        "                if (cached.wrapMode != wrapMode) cached.wrapMode = wrapMode;",
        "                return cached;",
        "            }",
        "            string b64;",
        "            if (!Base64ByKey.TryGetValue(key, out b64)) return null;",
        "            byte[] raw = Convert.FromBase64String(b64);",
        "            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);",
        "            tex.filterMode = FilterMode.Bilinear;",
        "            tex.wrapMode = wrapMode;",
        "            if (!tex.LoadImage(raw, !readable)) { UnityEngine.Object.Destroy(tex); return null; }",
        "            TextureCache[key] = tex;",
        "            return tex;",
        "        }",
        "",
        "        internal static Sprite GetSprite(string key)",
        "        {",
        "            if (string.IsNullOrEmpty(key)) return null;",
        "            Sprite cached;",
        "            if (SpriteCache.TryGetValue(key, out cached) && cached != null) return cached;",
        "            var tex = GetTexture(key, TextureWrapMode.Clamp);",
        "            if (tex == null) return null;",
        "            var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);",
        "            SpriteCache[key] = sprite;",
        "            return sprite;",
        "        }",
        "",
        "        internal static Sprite GetSlicedSprite(string key, Vector4 border)",
        "        {",
        "            if (string.IsNullOrEmpty(key)) return null;",
        "            string cacheKey = key + \"_sliced\";",
        "            Sprite cached;",
        "            if (SpriteCache.TryGetValue(cacheKey, out cached) && cached != null) return cached;",
        "            var tex = GetTexture(key, TextureWrapMode.Clamp);",
        "            if (tex == null) return null;",
        "            var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);",
        "            SpriteCache[cacheKey] = sprite;",
        "            return sprite;",
        "        }",
        "",
        "        internal static void DisposeAll()",
        "        {",
        "            foreach (var s in SpriteCache.Values)",
        "                if (s != null) UnityEngine.Object.Destroy(s);",
        "            SpriteCache.Clear();",
        "            foreach (var t in TextureCache.Values)",
        "                if (t != null) UnityEngine.Object.Destroy(t);",
        "            TextureCache.Clear();",
        "        }",
        "    }",
        "}",
    ])
    with open(EMBEDDED_CS, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    total_kb = sum(len(b64) * 3 // 4 for _, b64 in entries) / 1024.0
    print(f"Wrote {len(entries)} entries (~{total_kb:.1f} KB raw) to {EMBEDDED_CS}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--emit-cs", action="store_true", help="Only emit EmbeddedTextures.cs from generated_ds")
    args = parser.parse_args()
    if args.emit_cs:
        emit_embedded_textures_cs()
        return
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(ARTIFACT_DIR, exist_ok=True)

    # 1. Generate textures
    textures = {
        "ds_dark_parchment": generate_dark_parchment(512),
        "ds_ocean_tex": generate_ocean_tex(512),
        "ds_card_bg": generate_card_bg(256),
        "ds_radar_ring": generate_radar_ring(1024),
        "ds_ring_hover": generate_selection_ring(128, tracked=False),
        "ds_ring_track": generate_selection_ring(128, tracked=True),
        "ds_vignette": generate_vignette(512, 288),
    }
    for k, im in textures.items():
        im.save(os.path.join(OUT_DIR, f"{k}.png"))

    # 2. Stylize new CC-BY 3.0 SVG icons
    svg_specs = {
        "island_small": ((228, 202, 134), (82, 146, 94), 11, 0.0),
        "island_big":   ((188, 176, 142), (96, 118, 86), 22, 0.0),
        "island_pilot": ((214, 150, 96), (132, 74, 52), 33, -18.0),
        "island_boat":  ((196, 152, 102), (108, 72, 46), 44, 0.0),
        "island_raft":  ((168, 148, 122), (106, 86, 66), 55, 0.0),
        "compass_rose": ((236, 204, 132), (168, 122, 54), 66, 0.0),
        "track_target": ((248, 198, 84), (204, 118, 36), 77, 0.0),
        "icon_center":  ((228, 204, 154), (156, 128, 84), 88, 0.0),
    }
    icons = {}
    for key, (c_top, c_bot, seed, rot) in svg_specs.items():
        svg_path = os.path.join(SVG_SRC_DIR, f"{key}.svg")
        im = stylize_svg_icon(svg_path, c_top, c_bot, seed, rot)
        icons[key] = im
        im.save(os.path.join(OUT_DIR, f"{key}.png"))

    # 3. Harmonize existing 16 icons with matching ink outline & warm paper wash
    existing_raw = extract_existing_embedded()
    keep_keys = [
        "raft", "player", "flag", "chest", "danger", "camp",
        "story_locked", "story_unlocked",
        "story_radiotower", "story_vasagatan", "story_balboa", "story_caravan",
        "story_tangaroa", "story_varuna", "story_temperance", "story_utopia",
    ]
    for key in keep_keys:
        im = stylize_existing_icon(existing_raw[key])
        icons[key] = im
        im.save(os.path.join(OUT_DIR, f"{key}.png"))

    # 4. Output preview sheets
    sheet_path = os.path.join(ARTIFACT_DIR, "ds_atlas_assets_sheet.png")
    mockup_path = os.path.join(ARTIFACT_DIR, "ds_atlas_mockup_1080p.png")
    build_contact_sheet(icons, textures, sheet_path)
    build_1080p_mockup(icons, textures, mockup_path)

    print(f"Generated {len(textures)} textures and {len(icons)} icons into {OUT_DIR}")
    print(f"Preview sheet: {sheet_path}")
    print(f"Mockup 1080p : {mockup_path}")


if __name__ == "__main__":
    main()
