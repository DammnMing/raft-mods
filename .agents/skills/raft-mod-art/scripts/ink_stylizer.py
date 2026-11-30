# -*- coding: utf-8 -*-
"""
通用非 AI 2D 墨水版画与程序化材质 CLI 工具（适用于 Raft / Unity 模组）。
提供 4 个子命令：
  - svg       : 将单个 SVG 或 JSON 清单渲染为手绘墨水版画 PNG
  - harmonize : 对已有 PNG / Blender 渲染图统一复古色调与粗墨水描边
  - texture   : 程序化生成无缝平铺材质与手绘 UI 部件
  - sheet     : 生成双背景（左暗底 / 右海面）预览对比总览表
"""

import argparse
import io
import json
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

import cv2
import numpy as np
import resvg_py
from PIL import Image, ImageDraw, ImageFont


PRESETS = {
    "dont-starve": {
        "outline_px": 7,
        "halo_px": 5,
        "wobble_amp": 1.4,
        "hatch_strength": 0.22,
        "ink_rgb": (20, 15, 11),
        "halo_rgb": (236, 216, 175),
        "halo_alpha": 0.34,
    },
    "nautical": {
        "outline_px": 6,
        "halo_px": 4,
        "wobble_amp": 0.9,
        "hatch_strength": 0.14,
        "ink_rgb": (26, 18, 12),
        "halo_rgb": (242, 224, 185),
        "halo_alpha": 0.30,
    },
    "crisp": {
        "outline_px": 4,
        "halo_px": 2,
        "wobble_amp": 0.35,
        "hatch_strength": 0.06,
        "ink_rgb": (18, 14, 10),
        "halo_rgb": (236, 216, 175),
        "halo_alpha": 0.20,
    },
}


def parse_color(val) -> tuple:
    """解析 '#RRGGBB'、'R,G,B' 或 [R, G, B] 为 (R, G, B) 元组。"""
    if isinstance(val, (list, tuple)) and len(val) >= 3:
        return (int(val[0]), int(val[1]), int(val[2]))
    s = str(val).strip()
    if s.startswith("#"):
        s = s[1:]
        if len(s) == 6:
            return (int(s[0:2], 16), int(s[2:4], 16), int(s[4:6], 16))
    parts = [p.strip() for p in s.split(",")]
    if len(parts) >= 3:
        return (int(parts[0]), int(parts[1]), int(parts[2]))
    raise ValueError(f"无法解析颜色值: {val}")


# ---------------------------------------------------------------------------
# 周期无缝 FBM 噪声
# ---------------------------------------------------------------------------
def periodic_value_noise(size: int, grid: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    base = rng.random((grid, grid), dtype=np.float32)
    y = np.linspace(0, grid, size, endpoint=False, dtype=np.float32)
    x = np.linspace(0, grid, size, endpoint=False, dtype=np.float32)
    yi = np.floor(y).astype(np.int32)
    xi = np.floor(x).astype(np.int32)
    yf = y - yi
    xf = x - xi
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


def periodic_fbm(size: int, octaves=(4, 8, 16, 32, 64), weights=(0.40, 0.28, 0.16, 0.10, 0.06), seed: int = 42) -> np.ndarray:
    acc = np.zeros((size, size), dtype=np.float32)
    wsum = 0.0
    for idx, (g, w) in enumerate(zip(octaves, weights)):
        acc += periodic_value_noise(size, g, seed + idx * 131) * w
        wsum += w
    acc /= max(wsum, 1e-6)
    return np.clip(acc, 0.0, 1.0)


# ---------------------------------------------------------------------------
# 程序化无缝材质与手绘 UI 生成
# ---------------------------------------------------------------------------
def generate_dark_parchment(size: int = 512, seed: int = 101) -> Image.Image:
    n1 = periodic_fbm(size, (4, 8, 16, 32, 64), (0.38, 0.28, 0.18, 0.10, 0.06), seed=seed)
    n2 = periodic_fbm(size, (8, 24, 64, 128), (0.25, 0.25, 0.25, 0.25), seed=seed + 101)
    rng = np.random.default_rng(seed + 202)
    fine = rng.normal(0.0, 0.022, (size, size)).astype(np.float32)

    fiber_h = cv2.GaussianBlur(rng.normal(0.0, 0.04, (size, size)).astype(np.float32), (15, 1), 0)
    fiber_v = cv2.GaussianBlur(rng.normal(0.0, 0.04, (size, size)).astype(np.float32), (1, 15), 0)

    tone = 0.55 * n1 + 0.45 * n2 - 0.5
    val = np.clip(0.5 + tone * 0.42 + fine + (fiber_h + fiber_v) * 0.5, 0.0, 1.0)

    r = np.clip(21 + val * 22, 0, 255)
    g = np.clip(17 + val * 18, 0, 255)
    b = np.clip(14 + val * 13, 0, 255)
    return Image.fromarray(np.stack([r, g, b], axis=-1).astype(np.uint8), mode="RGB")


def generate_warm_parchment(size: int = 512, seed: int = 151) -> Image.Image:
    """无缝浅暖羊皮纸底纹，适合日志、提示卡片或浅色背景平铺。"""
    n1 = periodic_fbm(size, (4, 8, 16, 32, 64), (0.36, 0.28, 0.18, 0.11, 0.07), seed=seed)
    n2 = periodic_fbm(size, (12, 32, 64), (0.40, 0.35, 0.25), seed=seed + 77)
    rng = np.random.default_rng(seed + 155)
    grain = rng.normal(0.0, 0.016, (size, size)).astype(np.float32)

    t = np.clip(0.6 * n1 + 0.4 * n2 + grain, 0.0, 1.0)
    r = np.clip(208 + t * 28, 0, 255)
    g = np.clip(185 + t * 30, 0, 255)
    b = np.clip(144 + t * 28, 0, 255)
    return Image.fromarray(np.stack([r, g, b], axis=-1).astype(np.uint8), mode="RGB")


def generate_ocean_tex(size: int = 512, seed: int = 404) -> Image.Image:
    n1 = periodic_fbm(size, (4, 8, 16, 32), (0.45, 0.30, 0.15, 0.10), seed=seed)
    n2 = periodic_fbm(size, (12, 24, 48, 96), (0.30, 0.30, 0.25, 0.15), seed=seed + 101)
    rng = np.random.default_rng(seed + 202)
    grain = rng.normal(0.0, 0.018, (size, size)).astype(np.float32)

    t = np.clip(0.6 * n1 + 0.4 * n2 + grain, 0.0, 1.0)
    r = np.clip(40 + t * 28, 0, 255)
    g = np.clip(76 + t * 40, 0, 255)
    b = np.clip(82 + t * 38, 0, 255)
    arr = np.stack([r, g, b], axis=-1).astype(np.uint8)

    wave_layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(wave_layer)
    rng_w = np.random.default_rng(seed + 303)
    wave_count = max(16, int(round(34 * (size / 512.0))))
    for _ in range(wave_count):
        cx = float(rng_w.uniform(0, size))
        cy = float(rng_w.uniform(0, size))
        span = float(rng_w.uniform(18, 34)) * (size / 512.0)
        amp = float(rng_w.uniform(3.0, 5.5)) * (size / 512.0)
        pts = []
        steps = 12
        for s in range(steps + 1):
            u = s / steps
            px = cx + (u - 0.5) * span
            py = cy + math.sin(u * math.pi * 2.0) * amp * (1.0 - abs(u - 0.5) * 0.6)
            pts.append((px, py))
        ink_col = (20, 38, 42, int(rng_w.integers(95, 145)))
        hi_col = (186, 214, 208, int(rng_w.integers(45, 80)))
        for ox in (-size, 0, size):
            for oy in (-size, 0, size):
                if -50 <= cx + ox <= size + 50 and -50 <= cy + oy <= size + 50:
                    shifted = [(x + ox, y + oy) for x, y in pts]
                    draw.line([(x, y + 1.5) for x, y in shifted], fill=hi_col, width=2)
                    draw.line(shifted, fill=ink_col, width=2)

    base = Image.fromarray(arr, mode="RGB").convert("RGBA")
    return Image.alpha_composite(base, wave_layer).convert("RGB")


def generate_card_bg(size: int = 256, seed: int = 808) -> Image.Image:
    n = periodic_fbm(size, (4, 8, 16, 32, 64), (0.35, 0.25, 0.20, 0.12, 0.08), seed=seed)
    rng = np.random.default_rng(seed + 101)
    grain = rng.normal(0.0, 0.015, (size, size)).astype(np.float32)
    t = np.clip(n + grain, 0.0, 1.0)

    r = np.clip(212 + t * 26, 0, 255)
    g = np.clip(189 + t * 28, 0, 255)
    b = np.clip(147 + t * 28, 0, 255)

    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    dist_edge = np.minimum(np.minimum(xx, size - 1 - xx), np.minimum(yy, size - 1 - yy))
    shade = np.clip(dist_edge / (26.0 * size / 256.0), 0.0, 1.0)
    dark_factor = 0.86 + 0.14 * shade
    r *= dark_factor
    g *= dark_factor
    b *= dark_factor

    margin = 10.0 * (size / 256.0)
    wobble_x = np.sin(yy * 0.11) * 1.4 + np.cos(yy * 0.29) * 0.8
    wobble_y = np.sin(xx * 0.11) * 1.4 + np.cos(xx * 0.27) * 0.8
    dx = np.minimum(xx - (margin + wobble_x), (size - 1 - margin + wobble_x) - xx)
    dy = np.minimum(yy - (margin + wobble_y), (size - 1 - margin + wobble_y) - yy)
    d = np.minimum(dx, dy)
    alpha = np.clip(d * 1.1, 0.0, 1.0) * 250.0

    rgba = np.stack([r, g, b, alpha], axis=-1).astype(np.uint8)
    img = Image.fromarray(rgba, mode="RGBA")
    draw = ImageDraw.Draw(img)

    def draw_sketchy_rect(inset: int, color: tuple, width: int, seed_val: int):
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

    scale = size / 256.0
    draw_sketchy_rect(int(round(13 * scale)), (22, 16, 11, 245), max(2, int(round(3 * scale))), seed + 303)
    draw_sketchy_rect(int(round(19 * scale)), (62, 44, 28, 175), 1, seed + 304)
    return img


def draw_sketchy_circle(
    draw: ImageDraw.ImageDraw,
    cx: float,
    cy: float,
    radius: float,
    color: tuple,
    width: int,
    seed: int,
    wobble_amp: float = 1.6,
    steps: int = 160,
):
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


def generate_radar_ring(size: int = 1024, seed: int = 2101) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    c = size * 0.5
    r_outer = size * 0.468
    r_inner = size * 0.452
    sc = size / 1024.0

    draw_sketchy_circle(draw, c, c, r_outer, (15, 11, 8, 185), max(3, int(round(6 * sc))), seed=seed, wobble_amp=2.2 * sc, steps=240)
    draw_sketchy_circle(draw, c, c, r_outer, (216, 194, 152, 210), max(2, int(round(3 * sc))), seed=seed, wobble_amp=2.2 * sc, steps=240)
    draw_sketchy_circle(draw, c, c, r_inner, (216, 194, 152, 145), max(1, int(round(2 * sc))), seed=seed + 1, wobble_amp=1.8 * sc, steps=240)

    for i in range(72):
        ang = (i / 72.0) * math.pi * 2.0
        is_cardinal = (i % 18) == 0
        is_major = (i % 6) == 0
        tlen = (22.0 if is_cardinal else (14.0 if is_major else 7.0)) * sc
        w = max(1, int(round((4 if is_cardinal else (2 if is_major else 1)) * sc)))
        alpha = 225 if is_cardinal else (180 if is_major else 120)
        p0 = (c + math.cos(ang) * (r_outer - tlen), c + math.sin(ang) * (r_outer - tlen))
        p1 = (c + math.cos(ang) * (r_outer + 3.0 * sc), c + math.sin(ang) * (r_outer + 3.0 * sc))
        draw.line([p0, p1], fill=(15, 11, 8, alpha), width=w + 2)
        draw.line([p0, p1], fill=(224, 202, 160, alpha), width=w)
    return img


def generate_selection_ring(size: int = 128, tracked: bool = False, seed: int = 3101) -> Image.Image:
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)
    c = size * 0.5
    sc = size / 128.0
    if not tracked:
        draw_sketchy_circle(draw, c, c, size * 0.42, (16, 12, 8, 200), max(3, int(round(6 * sc))), seed=seed, wobble_amp=1.4 * sc, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.42, (238, 220, 175, 235), max(2, int(round(3 * sc))), seed=seed, wobble_amp=1.4 * sc, steps=80)
    else:
        draw_sketchy_circle(draw, c, c, size * 0.43, (20, 12, 5, 210), max(3, int(round(6 * sc))), seed=seed + 100, wobble_amp=1.3 * sc, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.43, (245, 188, 66, 245), max(2, int(round(3 * sc))), seed=seed + 100, wobble_amp=1.3 * sc, steps=80)
        draw_sketchy_circle(draw, c, c, size * 0.36, (245, 188, 66, 175), max(1, int(round(2 * sc))), seed=seed + 101, wobble_amp=1.0 * sc, steps=80)
        for i in range(4):
            a = i * math.pi * 0.5
            p0 = (c + math.cos(a) * size * 0.34, c + math.sin(a) * size * 0.34)
            p1 = (c + math.cos(a) * size * 0.48, c + math.sin(a) * size * 0.48)
            draw.line([p0, p1], fill=(20, 12, 5, 220), width=max(3, int(round(5 * sc))))
            draw.line([p0, p1], fill=(255, 206, 86, 250), width=max(1, int(round(2 * sc))))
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
# SVG 矢量化与《饥荒》木刻墨水风格化
# ---------------------------------------------------------------------------
def strip_svg_black_bg(svg_text: str) -> str:
    """移除 game-icons 等 SVG 常见的全屏纯黑背景 path/rect，保留透明底。"""
    root = ET.fromstring(svg_text)
    to_remove = []
    for child in list(root):
        tag = re.sub(r"\{[^}]+\}", "", child.tag)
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


def add_ink_outline_and_halo(
    rgba: np.ndarray,
    outline_px: int = 7,
    halo_px: int = 5,
    ink_rgb: tuple = (20, 15, 11),
    halo_rgb: tuple = (236, 216, 175),
    halo_alpha_mul: float = 0.34,
) -> np.ndarray:
    alpha = rgba[..., 3]
    mask = (alpha > 32).astype(np.uint8) * 255
    h, w = alpha.shape
    out = np.zeros((h, w, 4), dtype=np.float32)

    if halo_px > 0 and halo_alpha_mul > 0.0:
        k_halo = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, ((outline_px + halo_px) * 2 + 1, (outline_px + halo_px) * 2 + 1))
        dil_halo = cv2.dilate(mask, k_halo)
        halo_alpha = (cv2.GaussianBlur(dil_halo.astype(np.float32), (9, 9), 3.0) / 255.0) * halo_alpha_mul
        out[..., 0] = float(halo_rgb[0])
        out[..., 1] = float(halo_rgb[1])
        out[..., 2] = float(halo_rgb[2])
        out[..., 3] = halo_alpha

    if outline_px > 0:
        k_out = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (outline_px * 2 + 1, outline_px * 2 + 1))
        dil_out = cv2.dilate(mask, k_out)
        ink_a = cv2.GaussianBlur(dil_out.astype(np.float32), (3, 3), 0.7) / 255.0
        inv_ink = 1.0 - ink_a
        denom = np.maximum(ink_a + out[..., 3] * inv_ink, 1e-5)
        out[..., 0] = float(ink_rgb[0]) * ink_a + out[..., 0] * inv_ink * out[..., 3] / denom
        out[..., 1] = float(ink_rgb[1]) * ink_a + out[..., 1] * inv_ink * out[..., 3] / denom
        out[..., 2] = float(ink_rgb[2]) * ink_a + out[..., 2] * inv_ink * out[..., 3] / denom
        out[..., 3] = ink_a + out[..., 3] * inv_ink

    fg_a = rgba[..., 3].astype(np.float32) / 255.0
    inv_fg = 1.0 - fg_a
    new_a = fg_a + out[..., 3] * inv_fg
    safe_a = np.maximum(new_a, 1e-5)
    for c in range(3):
        out[..., c] = (rgba[..., c].astype(np.float32) * fg_a + out[..., c] * out[..., 3] * inv_fg) / safe_a
    out[..., 3] = new_a * 255.0
    return np.clip(out, 0, 255).astype(np.uint8)


def stylize_svg_icon(
    svg_path: str,
    top_rgb: tuple,
    bot_rgb: tuple,
    seed: int = 42,
    rotate_deg: float = 0.0,
    out_size: int = 128,
    preset_name: str = "dont-starve",
    outline_px: int = None,
    halo_px: int = None,
) -> Image.Image:
    cfg = PRESETS[preset_name]
    work_size = max(256, out_size * 2)
    sil = render_svg_silhouette(svg_path, size=work_size, pad_ratio=0.16, rotate_deg=rotate_deg)
    arr = np.array(sil, dtype=np.uint8)
    alpha = arr[..., 3].astype(np.float32) / 255.0

    wobble = cfg["wobble_amp"] * (work_size / 256.0)
    if wobble > 0.01:
        yy, xx = np.mgrid[0:work_size, 0:work_size].astype(np.float32)
        dx = (np.sin(yy * 0.065 + seed) * 1.0 + np.cos(xx * 0.05 + seed * 0.7) * 0.57) * wobble
        dy = (np.cos(xx * 0.065 + seed * 1.3) * 1.0 + np.sin(yy * 0.05 + seed * 0.4) * 0.57) * wobble
        alpha = cv2.remap(alpha, (xx + dx), (yy + dy), cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
    else:
        yy, xx = np.mgrid[0:work_size, 0:work_size].astype(np.float32)

    v = np.linspace(0.0, 1.0, work_size, dtype=np.float32)[:, None]
    rng = np.random.default_rng(seed)
    grain = cv2.GaussianBlur(rng.normal(0.0, 0.05, (work_size, work_size)).astype(np.float32), (5, 5), 1.2)

    hatch_coord = (xx + yy) * (0.55 * 256.0 / work_size)
    hatch = (np.sin(hatch_coord) > 0.65).astype(np.float32) * np.clip((v - 0.35) * 1.5, 0.0, 1.0) * cfg["hatch_strength"]

    mask_u8 = (alpha > 0.35).astype(np.uint8) * 255
    eroded = cv2.erode(mask_u8, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5)))
    inner_rim = np.clip((mask_u8.astype(np.float32) - eroded.astype(np.float32)) / 255.0, 0.0, 1.0) * 0.35

    colored = np.zeros((work_size, work_size, 4), dtype=np.uint8)
    for c in range(3):
        base_c = top_rgb[c] * (1.0 - v) + bot_rgb[c] * v
        mod = base_c * (1.0 + grain - hatch - inner_rim)
        colored[..., c] = np.clip(mod, 0, 255).astype(np.uint8)
    colored[..., 3] = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)

    scale = work_size / 256.0
    use_out = int(round((outline_px if outline_px is not None else cfg["outline_px"]) * scale))
    use_halo = int(round((halo_px if halo_px is not None else cfg["halo_px"]) * scale))
    outlined = add_ink_outline_and_halo(
        colored,
        outline_px=use_out,
        halo_px=use_halo,
        ink_rgb=cfg["ink_rgb"],
        halo_rgb=cfg["halo_rgb"],
        halo_alpha_mul=cfg["halo_alpha"],
    )
    return Image.fromarray(outlined, mode="RGBA").resize((out_size, out_size), Image.LANCZOS)


def stylize_existing_icon(
    img_path: str,
    out_size: int = 128,
    desat: float = 0.22,
    warm: float = 0.08,
    outline_px: int = 6,
    halo_px: int = 5,
    pad_ratio: float = 0.12,
) -> Image.Image:
    im = Image.open(img_path).convert("RGBA")
    work_size = max(256, out_size * 2)
    inner = int(round(work_size * (1.0 - 2.0 * pad_ratio)))
    padded = Image.new("RGBA", (work_size, work_size), (0, 0, 0, 0))
    scaled = im.resize((inner, inner), Image.LANCZOS)
    offset = (work_size - inner) // 2
    padded.paste(scaled, (offset, offset), scaled)

    arr = np.array(padded, dtype=np.float32)
    rgb = arr[..., :3]
    lum = (rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114)[..., None]
    rgb = rgb * (1.0 - desat) + lum * desat
    rgb[..., 0] = np.clip(rgb[..., 0] * (1.0 + warm * 0.8), 0, 255)
    rgb[..., 1] = np.clip(rgb[..., 1] * (1.0 + warm * 0.3), 0, 255)
    rgb[..., 2] = np.clip(rgb[..., 2] * (1.0 - warm * 0.9), 0, 255)
    arr[..., :3] = rgb

    scale = work_size / 256.0
    outlined = add_ink_outline_and_halo(
        arr.astype(np.uint8),
        outline_px=int(round(outline_px * scale)),
        halo_px=int(round(halo_px * scale)),
    )
    return Image.fromarray(outlined, mode="RGBA").resize((out_size, out_size), Image.LANCZOS)


# ---------------------------------------------------------------------------
# 双背景对比预览总览表
# ---------------------------------------------------------------------------
def load_cn_font(size: int) -> ImageFont.FreeTypeFont:
    candidates = [
        r"C:\Windows\Fonts\msyh.ttc",
        r"C:\Windows\Fonts\simhei.ttf",
        r"C:\Windows\Fonts\arial.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    ]
    for p in candidates:
        if os.path.exists(p):
            try:
                return ImageFont.truetype(p, size)
            except Exception:
                pass
    return ImageFont.load_default()


def build_contact_sheet(
    icons_dir: str,
    out_path: str,
    title: str = "素材预览总览（左：暗底纸纹 / 右：青灰海面）",
    cols: int = 6,
    dark_bg_path: str = None,
    light_bg_path: str = None,
):
    png_files = sorted([f for f in os.listdir(icons_dir) if f.lower().endswith(".png")])
    if not png_files:
        raise FileNotFoundError(f"目录内未找到 PNG 图标: {icons_dir}")

    dark_bg = Image.open(dark_bg_path).convert("RGB").resize((180, 180)) if dark_bg_path else generate_dark_parchment(180)
    ocean_bg = Image.open(light_bg_path).convert("RGB").resize((180, 180)) if light_bg_path else generate_ocean_tex(180)

    cols = max(1, min(cols, len(png_files)))
    rows = math.ceil(len(png_files) / cols)
    cell_w, cell_h = 260, 165
    sheet_w = max(640, cols * cell_w + 40)
    sheet_h = rows * cell_h + 96
    sheet = Image.new("RGB", (sheet_w, sheet_h), (20, 16, 13))
    draw = ImageDraw.Draw(sheet)
    f_title = load_cn_font(22)
    f_lbl = load_cn_font(15)

    draw.text((22, 16), title, fill=(235, 218, 182), font=f_title)

    for idx, fname in enumerate(png_files):
        r = idx // cols
        c = idx % cols
        x0 = 20 + c * cell_w
        y0 = 64 + r * cell_h
        sw_l = dark_bg.crop((0, 0, 120, 120))
        sw_r = ocean_bg.crop((0, 0, 120, 120))
        sheet.paste(sw_l, (x0 + 4, y0))
        sheet.paste(sw_r, (x0 + 124, y0))
        draw.rectangle([x0 + 4, y0, x0 + 244, y0 + 120], outline=(85, 68, 48), width=1)
        ico = Image.open(os.path.join(icons_dir, fname)).convert("RGBA").resize((96, 96), Image.LANCZOS)
        sheet.paste(ico, (x0 + 16, y0 + 12), ico)
        sheet.paste(ico, (x0 + 136, y0 + 12), ico)
        label = os.path.splitext(fname)[0]
        draw.text((x0 + 8, y0 + 126), label, fill=(224, 206, 170), font=f_lbl)

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    sheet.save(out_path, optimize=True)
    print(f"已生成预览总览表 ({len(png_files)} 项) -> {out_path}")


# ---------------------------------------------------------------------------
# CLI 入口
# ---------------------------------------------------------------------------
def cmd_svg(args):
    if args.manifest:
        with open(args.manifest, "r", encoding="utf-8") as f:
            items = json.load(f)
        base_dir = os.path.dirname(os.path.abspath(args.manifest))
        os.makedirs(args.output, exist_ok=True)
        for item in items:
            svg_p = item["svg"]
            if not os.path.isabs(svg_p):
                svg_p = os.path.join(base_dir, svg_p)
            top_c = parse_color(item.get("top_color", "#E4CA86"))
            bot_c = parse_color(item.get("bot_color", "#52925E"))
            im = stylize_svg_icon(
                svg_p,
                top_c,
                bot_c,
                seed=int(item.get("seed", args.seed)),
                rotate_deg=float(item.get("rotate", args.rotate)),
                out_size=int(item.get("size", args.size)),
                preset_name=item.get("preset", args.preset),
                outline_px=item.get("outline", args.outline),
                halo_px=item.get("halo", args.halo),
            )
            out_file = os.path.join(args.output, f"{item['key']}.png")
            im.save(out_file)
            print(f"SVG -> {out_file}")
    elif args.input:
        out_dir = os.path.dirname(os.path.abspath(args.output))
        if out_dir:
            os.makedirs(out_dir, exist_ok=True)
        im = stylize_svg_icon(
            args.input,
            parse_color(args.top_color),
            parse_color(args.bot_color),
            seed=args.seed,
            rotate_deg=args.rotate,
            out_size=args.size,
            preset_name=args.preset,
            outline_px=args.outline,
            halo_px=args.halo,
        )
        im.save(args.output)
        print(f"SVG -> {args.output}")
    else:
        raise ValueError("必须指定 --input 或 --manifest")


def cmd_harmonize(args):
    in_path = args.input
    if os.path.isdir(in_path):
        os.makedirs(args.output, exist_ok=True)
        files = sorted([f for f in os.listdir(in_path) if f.lower().endswith(".png")])
        for fname in files:
            im = stylize_existing_icon(
                os.path.join(in_path, fname),
                out_size=args.size,
                desat=args.desat,
                warm=args.warm,
                outline_px=args.outline,
                halo_px=args.halo,
                pad_ratio=args.pad_ratio,
            )
            dst = os.path.join(args.output, fname)
            im.save(dst)
            print(f"Harmonized -> {dst}")
    else:
        os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
        im = stylize_existing_icon(
            in_path,
            out_size=args.size,
            desat=args.desat,
            warm=args.warm,
            outline_px=args.outline,
            halo_px=args.halo,
            pad_ratio=args.pad_ratio,
        )
        im.save(args.output)
        print(f"Harmonized -> {args.output}")


def cmd_texture(args):
    generators = {
        "dark-parchment": (lambda sz, sd: generate_dark_parchment(sz or 512, sd), "ds_dark_parchment.png"),
        "warm-parchment": (lambda sz, sd: generate_warm_parchment(sz or 512, sd), "ds_warm_parchment.png"),
        "ocean": (lambda sz, sd: generate_ocean_tex(sz or 512, sd), "ds_ocean_tex.png"),
        "card-bg": (lambda sz, sd: generate_card_bg(sz or 256, sd), "ds_card_bg.png"),
        "radar-ring": (lambda sz, sd: generate_radar_ring(sz or 1024, sd), "ds_radar_ring.png"),
        "ring-hover": (lambda sz, sd: generate_selection_ring(sz or 128, False, sd), "ds_ring_hover.png"),
        "ring-track": (lambda sz, sd: generate_selection_ring(sz or 128, True, sd), "ds_ring_track.png"),
        "vignette": (lambda sz, sd: generate_vignette(sz or 512, int(round((sz or 512) * 9 / 16))), "ds_vignette.png"),
    }
    if args.kind == "all":
        os.makedirs(args.output, exist_ok=True)
        for k, (fn, default_name) in generators.items():
            im = fn(args.size, args.seed)
            out_file = os.path.join(args.output, default_name)
            im.save(out_file)
            print(f"Texture[{k}] -> {out_file}")
    else:
        fn, default_name = generators[args.kind]
        im = fn(args.size, args.seed)
        if os.path.isdir(args.output) or not args.output.lower().endswith(".png"):
            os.makedirs(args.output, exist_ok=True)
            out_file = os.path.join(args.output, default_name)
        else:
            os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
            out_file = args.output
        im.save(out_file)
        print(f"Texture[{args.kind}] -> {out_file}")


def cmd_sheet(args):
    build_contact_sheet(
        args.icons_dir,
        args.output,
        title=args.title,
        cols=args.cols,
        dark_bg_path=args.dark_bg,
        light_bg_path=args.light_bg,
    )


def main():
    parser = argparse.ArgumentParser(description="Raft 模组非 AI 2D 墨水版画与程序化材质 CLI 工具")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_svg = sub.add_parser("svg", help="将 SVG 渲染为手绘墨水版画 PNG")
    p_svg.add_argument("--input", help="单个 SVG 路径")
    p_svg.add_argument("--manifest", help="批量 JSON 清单路径")
    p_svg.add_argument("--output", required=True, help="输出 PNG 路径或目录")
    p_svg.add_argument("--preset", default="dont-starve", choices=list(PRESETS.keys()))
    p_svg.add_argument("--top-color", default="#E4CA86")
    p_svg.add_argument("--bot-color", default="#52925E")
    p_svg.add_argument("--size", type=int, default=128)
    p_svg.add_argument("--outline", type=int, default=None)
    p_svg.add_argument("--halo", type=int, default=None)
    p_svg.add_argument("--rotate", type=float, default=0.0)
    p_svg.add_argument("--seed", type=int, default=42)
    p_svg.set_defaults(func=cmd_svg)

    p_har = sub.add_parser("harmonize", help="统一已有 PNG 或 Blender 渲染图的色调与描边")
    p_har.add_argument("--input", required=True, help="输入 PNG 文件或目录")
    p_har.add_argument("--output", required=True, help="输出 PNG 文件或目录")
    p_har.add_argument("--size", type=int, default=128)
    p_har.add_argument("--desat", type=float, default=0.22)
    p_har.add_argument("--warm", type=float, default=0.08)
    p_har.add_argument("--outline", type=int, default=6)
    p_har.add_argument("--halo", type=int, default=5)
    p_har.add_argument("--pad-ratio", type=float, default=0.12)
    p_har.set_defaults(func=cmd_harmonize)

    p_tex = sub.add_parser("texture", help="程序化生成无缝材质与 UI 部件")
    p_tex.add_argument(
        "--kind",
        required=True,
        choices=["dark-parchment", "warm-parchment", "ocean", "card-bg", "radar-ring", "ring-hover", "ring-track", "vignette", "all"],
    )
    p_tex.add_argument("--output", required=True, help="输出 PNG 路径或目录")
    p_tex.add_argument("--size", type=int, default=0, help="边长（0 表示按类型默认尺寸）")
    p_tex.add_argument("--seed", type=int, default=101)
    p_tex.set_defaults(func=cmd_texture)

    p_sh = sub.add_parser("sheet", help="生成双背景（左暗底 / 右海面）预览总览表")
    p_sh.add_argument("--icons-dir", required=True)
    p_sh.add_argument("--output", required=True)
    p_sh.add_argument("--title", default="Raft 模组素材预览总览（左：暗底纸纹 / 右：青灰海面）")
    p_sh.add_argument("--cols", type=int, default=6)
    p_sh.add_argument("--dark-bg", default=None)
    p_sh.add_argument("--light-bg", default=None)
    p_sh.set_defaults(func=cmd_sheet)

    args = parser.parse_args()
    args.func(args)


if __name__ == "__main__":
    main()
