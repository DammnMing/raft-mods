# -*- coding: utf-8 -*-
"""
Raft Automation 《饥荒·海难》手绘墨水版画与羊皮纸 UI 资产离线生成脚本。
零 AI 依赖、完全确定性，复用 raft-mod-art 技能管线。
"""

import argparse
import json
import os
import shutil
import subprocess
import sys

import numpy as np
from PIL import Image, ImageDraw

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
MOD_ROOT = os.path.dirname(SCRIPT_DIR)
REPO_ROOT = os.path.dirname(os.path.dirname(MOD_ROOT))
SKILL_SCRIPTS = os.path.join(REPO_ROOT, ".agents", "skills", "raft-mod-art", "scripts")

if SKILL_SCRIPTS not in sys.path:
    sys.path.insert(0, SKILL_SCRIPTS)

import ink_stylizer  # noqa: E402

SVG_DIR = os.path.join(SCRIPT_DIR, "svg_src")
OUT_DIR = os.path.join(SCRIPT_DIR, "generated_ds")
TEX_DIR = os.path.join(OUT_DIR, "textures")
ICON_DIR = os.path.join(OUT_DIR, "icons")
MANIFEST_PATH = os.path.join(OUT_DIR, "pack_manifest.json")
PREVIEW_PATH = os.path.join(OUT_DIR, "preview_sheet.png")
ARTIFACT_PREVIEW_PATH = r"C:\Users\V_V25\.gemini\antigravity\brain\3e77dba7-cbee-4a1d-828c-0f161113ec07\automation_art_preview.png"


def svg_wrap(body: str) -> str:
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512">\n'
        f"{body}\n"
        "</svg>\n"
    )


def build_svg_sources():
    """生成 15 枚粗轮廓、高辨识度的 512x512 透明底矢量剪影。"""
    os.makedirs(SVG_DIR, exist_ok=True)

    svgs = {
        # 1. 普通/停用：粗圆环 + 斜杠
        "icon_role_none": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 256 72 A 184 184 0 1 1 255.9 72 Z '
            'M 256 126 A 130 130 0 1 0 256.1 126 Z"/>'
            '<rect x="92" y="230" width="328" height="52" rx="22" '
            'transform="rotate(-45 256 256)" fill="#FFFFFF"/>'
        ),
        # 2. 输入箱：粗向下箭头 + 底部托盘
        "icon_role_input": svg_wrap(
            '<path fill="#FFFFFF" d="'
            'M 220 76 H 292 V 230 H 374 L 256 356 L 138 230 H 220 Z"/>'
            '<path fill="#FFFFFF" d="'
            'M 96 340 H 152 V 388 H 360 V 340 H 416 V 434 H 96 Z"/>'
        ),
        # 3. 输出箱：粗向上箭头 + 底部托盘
        "icon_role_output": svg_wrap(
            '<path fill="#FFFFFF" d="'
            'M 256 76 L 374 202 H 292 V 344 H 220 V 202 H 138 Z"/>'
            '<path fill="#FFFFFF" d="'
            'M 96 340 H 152 V 388 H 360 V 340 H 416 V 434 H 96 Z"/>'
        ),
        # 4. 输入输出箱：左向下 + 右向上双向粗箭头
        "icon_role_both": svg_wrap(
            '<path fill="#FFFFFF" d="'
            'M 142 84 H 204 V 274 H 254 L 173 416 L 92 274 H 142 Z"/>'
            '<path fill="#FFFFFF" d="'
            'M 339 96 L 420 238 H 370 V 428 H 308 V 238 H 258 Z"/>'
        ),
        # 5. 连线绑定：斜置双环铁链
        "icon_link": svg_wrap(
            '<g transform="rotate(-45 256 256)" fill="#FFFFFF">'
            '<path fill-rule="evenodd" d="'
            'M 110 176 H 242 A 60 60 0 0 1 242 296 H 110 A 60 60 0 0 1 110 176 Z '
            'M 118 214 A 22 22 0 0 0 118 258 H 234 A 22 22 0 0 0 234 214 Z"/>'
            '<path fill-rule="evenodd" d="'
            'M 270 216 H 402 A 60 60 0 0 1 402 336 H 270 A 60 60 0 0 1 270 216 Z '
            'M 278 254 A 22 22 0 0 0 278 298 H 394 A 22 22 0 0 0 394 254 Z"/>'
            '<rect x="196" y="234" width="120" height="44" rx="18"/>'
            "</g>"
        ),
        # 6. 断链解绑：断开的左右链环 + 中心火花线
        "icon_unlink": svg_wrap(
            '<g transform="rotate(-45 256 256)" fill="#FFFFFF">'
            '<path fill-rule="evenodd" d="'
            'M 80 196 H 188 A 54 54 0 0 1 188 304 H 80 A 54 54 0 0 1 80 196 Z '
            'M 88 232 A 18 18 0 0 0 88 268 H 180 A 18 18 0 0 0 180 232 Z"/>'
            '<path fill-rule="evenodd" d="'
            'M 324 208 H 432 A 54 54 0 0 1 432 316 H 324 A 54 54 0 0 1 324 208 Z '
            'M 332 244 A 18 18 0 0 0 332 280 H 424 A 18 18 0 0 0 424 244 Z"/>'
            '<rect x="238" y="128" width="36" height="80" rx="14"/>'
            '<rect x="238" y="304" width="36" height="80" rx="14"/>'
            "</g>"
        ),
        # 7. 自动化齿轮：8 齿航海黄铜齿轮
        "icon_gear": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 226 72 H 286 L 296 122 A 138 138 0 0 1 334 138 L 376 110 L 418 152 L 390 194 '
            'A 138 138 0 0 1 406 232 L 456 242 V 302 L 406 312 A 138 138 0 0 1 390 350 '
            'L 418 392 L 376 434 L 334 406 A 138 138 0 0 1 296 422 L 286 472 H 226 L 216 422 '
            'A 138 138 0 0 1 178 406 L 136 434 L 94 392 L 122 350 A 138 138 0 0 1 106 312 '
            'L 56 302 V 242 L 106 232 A 138 138 0 0 1 122 194 L 94 152 L 136 110 L 178 138 '
            'A 138 138 0 0 1 216 122 Z '
            'M 256 196 A 76 76 0 1 0 256.1 196 Z"/>'
        ),
        # 8. 3D 定位靶标：准星环 + 十字刻线 + 中心点
        "icon_locate": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 256 116 A 140 140 0 1 1 255.9 116 Z '
            'M 256 164 A 92 92 0 1 0 256.1 164 Z"/>'
            '<circle cx="256" cy="256" r="42" fill="#FFFFFF"/>'
            '<rect x="234" y="64" width="44" height="84" rx="16" fill="#FFFFFF"/>'
            '<rect x="234" y="364" width="44" height="84" rx="16" fill="#FFFFFF"/>'
            '<rect x="64" y="234" width="84" height="44" rx="16" fill="#FFFFFF"/>'
            '<rect x="364" y="234" width="84" height="44" rx="16" fill="#FFFFFF"/>'
        ),
        # 9. 存档/备份：火漆印章盾徽 + 锁孔/星标
        "icon_save": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 116 92 H 352 L 412 152 V 412 H 116 Z '
            'M 164 128 V 224 H 320 V 128 Z '
            'M 176 280 V 380 H 352 V 280 Z"/>'
        ),
        # 10. 状态正常：圆徽章内粗对勾
        "icon_status_ok": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 256 76 A 180 180 0 1 1 255.9 76 Z '
            'M 224 294 L 166 236 L 132 270 L 224 362 L 382 204 L 348 170 Z"/>'
        ),
        # 11. 状态警告：圆角粗三角内感叹号
        "icon_status_warn": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 256 76 L 444 404 Q 456 426 432 426 H 80 Q 56 426 68 404 Z '
            'M 232 184 H 280 V 306 H 232 Z '
            'M 232 336 H 280 V 382 H 232 Z"/>'
        ),
        # 12. 状态错误：八角/圆徽章内粗叉
        "icon_status_err": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 256 76 A 180 180 0 1 1 255.9 76 Z '
            'M 188 154 L 256 222 L 324 154 L 358 188 L 290 256 L 358 324 L 324 358 L 256 290 L 188 358 L 154 324 L 222 256 L 154 188 Z"/>'
        ),
        # 13. 状态关闭：电源符号（缺口环 + 竖线）
        "icon_status_off": svg_wrap(
            '<path fill="#FFFFFF" d="'
            'M 172 132 A 152 152 0 1 0 340 132 L 308 178 A 96 96 0 1 1 204 178 Z"/>'
            '<rect x="230" y="76" width="52" height="176" rx="22" fill="#FFFFFF"/>'
        ),
        # 14. 配方卷轴：展开的卷轴 + 两道墨痕
        "icon_recipe": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 140 88 H 372 A 44 44 0 0 1 416 132 V 164 H 372 V 364 H 416 V 396 '
            'A 44 44 0 0 1 372 440 H 140 A 44 44 0 0 1 96 396 V 132 A 44 44 0 0 1 140 88 Z '
            'M 160 194 H 316 V 230 H 160 Z '
            'M 160 264 H 316 V 300 H 160 Z '
            'M 160 334 H 262 V 370 H 160 Z"/>'
        ),
        # 15. 木箱：航海储物箱剪影（带盖缝与锁扣）
        "icon_chest": svg_wrap(
            '<path fill="#FFFFFF" fill-rule="evenodd" d="'
            'M 86 146 Q 86 108 124 108 H 388 Q 426 108 426 146 V 208 H 86 Z '
            'M 86 244 H 222 V 286 H 290 V 244 H 426 V 382 Q 426 416 392 416 H 120 Q 86 416 86 382 Z '
            'M 236 226 H 276 V 264 H 236 Z"/>'
        ),
    }

    for key, content in svgs.items():
        path = os.path.join(SVG_DIR, key + ".svg")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(content)
    return list(svgs.keys())


def build_icons(svg_keys):
    """使用 dont-starve 预设将 SVG 剪影风格化为 112x112 透明底木刻墨水图标。"""
    os.makedirs(ICON_DIR, exist_ok=True)
    specs = {
        "icon_role_none": ("#D6D0C2", "#857E70", 11, 0.0),
        "icon_role_input": ("#88D6FA", "#327AA8", 12, 0.0),
        "icon_role_output": ("#94E8A0", "#3D8E50", 13, 0.0),
        "icon_role_both": ("#FAD876", "#B87A24", 14, 0.0),
        "icon_link": ("#F8D47C", "#AD7426", 15, 0.0),
        "icon_unlink": ("#EC7D64", "#9E3022", 16, 0.0),
        "icon_gear": ("#EED28A", "#9B6D2E", 17, 0.0),
        "icon_locate": ("#FCD25E", "#C87220", 18, 0.0),
        "icon_save": ("#EED8A4", "#A47D46", 19, 0.0),
        "icon_status_ok": ("#8EEA9C", "#388C4A", 20, 0.0),
        "icon_status_warn": ("#FCD66A", "#C4781E", 21, 0.0),
        "icon_status_err": ("#EE705A", "#96281E", 22, 0.0),
        "icon_status_off": ("#C4BCB0", "#70685D", 23, 0.0),
        "icon_recipe": ("#F4E1B6", "#B48E56", 24, -6.0),
        "icon_chest": ("#D8A66E", "#7C4E26", 25, 0.0),
    }

    for key in svg_keys:
        top_hex, bot_hex, seed, rot = specs[key]
        svg_path = os.path.join(SVG_DIR, key + ".svg")
        out_path = os.path.join(ICON_DIR, key + ".png")
        im = ink_stylizer.stylize_svg_icon(
            svg_path=svg_path,
            top_rgb=ink_stylizer.parse_color(top_hex),
            bot_rgb=ink_stylizer.parse_color(bot_hex),
            seed=seed,
            rotate_deg=rot,
            out_size=112,
            preset_name="dont-starve",
            outline_px=6,
            halo_px=4,
        )
        im.save(out_path)
        print(f"Icon -> {out_path}")


def draw_sketchy_rect_on(draw: ImageDraw.ImageDraw, inset: float, size_w: int, size_h: int,
                         color: tuple, width: int, seed_val: int):
    rgen = np.random.default_rng(seed_val)
    x0, y0, x1, y1 = inset, inset, size_w - 1 - inset, size_h - 1 - inset
    corners = [(x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0)]
    pts = []
    for i in range(4):
        ax, ay = corners[i]
        bx, by = corners[i + 1]
        segs = 18
        for s in range(segs):
            u = s / segs
            px = ax + (bx - ax) * u + float(rgen.normal(0, 0.48))
            py = ay + (by - ay) * u + float(rgen.normal(0, 0.48))
            pts.append((px, py))
    pts.append(pts[0])
    draw.line(pts, fill=color, width=width, joint="curve")


def generate_wood_button(size: int, top_rgb: tuple, bot_rgb: tuple, inner_border_rgb: tuple, seed: int) -> Image.Image:
    """生成 9-slice 友好（border=18）的手绘墨框深木/古铜按钮底框。"""
    n = ink_stylizer.periodic_fbm(size, (4, 8, 16, 32), (0.40, 0.30, 0.20, 0.10), seed=seed)
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    v = (yy / max(size - 1, 1))
    dist_edge = np.minimum(np.minimum(xx, size - 1 - xx), np.minimum(yy, size - 1 - yy))
    shade = 0.84 + 0.16 * np.clip(dist_edge / 16.0, 0.0, 1.0)

    rgb = np.zeros((size, size, 3), dtype=np.float32)
    for c in range(3):
        grad = top_rgb[c] * (1.0 - v) + bot_rgb[c] * v
        rgb[..., c] = np.clip(grad * (0.90 + 0.18 * n) * shade, 0, 255)

    margin = 4.0
    wob_x = np.sin(yy * 0.17 + seed) * 0.9
    wob_y = np.cos(xx * 0.17 + seed) * 0.9
    dx = np.minimum(xx - (margin + wob_x), (size - 1 - margin + wob_x) - xx)
    dy = np.minimum(yy - (margin + wob_y), (size - 1 - margin + wob_y) - yy)
    alpha = np.clip(np.minimum(dx, dy) * 1.15, 0.0, 1.0) * 248.0

    rgba = np.concatenate([rgb, alpha[..., None]], axis=-1).astype(np.uint8)
    img = Image.fromarray(rgba, mode="RGBA")
    draw = ImageDraw.Draw(img)
    draw_sketchy_rect_on(draw, 6, size, size, (20, 15, 11, 248), 3, seed + 11)
    draw_sketchy_rect_on(draw, 11, size, size, inner_border_rgb, 1, seed + 22)
    return img


def generate_banner_bg(w: int = 256, h: int = 96, seed: int = 920) -> Image.Image:
    """生成 9-slice 横幅底框（炭褐羊皮纸 + 双层金墨框）。"""
    base = ink_stylizer.generate_dark_parchment(max(w, h), seed=seed).crop((0, 0, w, h)).convert("RGBA")
    arr = np.array(base, dtype=np.float32)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    dx = np.minimum(xx - 4.0, (w - 5.0) - xx)
    dy = np.minimum(yy - 4.0, (h - 5.0) - yy)
    alpha = np.clip(np.minimum(dx, dy) * 1.1, 0.0, 1.0) * 238.0
    arr[..., 3] = alpha
    img = Image.fromarray(arr.astype(np.uint8), mode="RGBA")
    draw = ImageDraw.Draw(img)
    draw_sketchy_rect_on(draw, 5, w, h, (18, 13, 9, 250), 3, seed + 3)
    draw_sketchy_rect_on(draw, 10, w, h, (206, 174, 112, 200), 2, seed + 7)
    return img


def build_textures():
    os.makedirs(TEX_DIR, exist_ok=True)
    ink_stylizer.generate_dark_parchment(512, seed=101).save(os.path.join(TEX_DIR, "ds_dark_parchment.png"))
    ink_stylizer.generate_card_bg(256, seed=808).save(os.path.join(TEX_DIR, "ds_card_bg.png"))
    ink_stylizer.generate_vignette(256, 144).save(os.path.join(TEX_DIR, "ds_vignette.png"))
    generate_wood_button(
        128, (74, 53, 35), (46, 32, 21), (186, 145, 86, 195), seed=511
    ).save(os.path.join(TEX_DIR, "ds_btn_bg.png"))
    generate_wood_button(
        128, (158, 116, 52), (104, 72, 30), (242, 214, 152, 225), seed=611
    ).save(os.path.join(TEX_DIR, "ds_btn_active_bg.png"))
    generate_banner_bg(256, 96, seed=920).save(os.path.join(TEX_DIR, "ds_banner_bg.png"))
    print("Textures generated in", TEX_DIR)


def build_manifest(svg_keys):
    entries = [
        {"key": "ds_dark_parchment", "file": os.path.join("textures", "ds_dark_parchment.png"), "format": "jpeg", "quality": 90, "resize": [512, 512]},
        {"key": "ds_card_bg", "file": os.path.join("textures", "ds_card_bg.png"), "format": "png", "resize": [256, 256]},
        {"key": "ds_btn_bg", "file": os.path.join("textures", "ds_btn_bg.png"), "format": "png", "resize": [128, 128]},
        {"key": "ds_btn_active_bg", "file": os.path.join("textures", "ds_btn_active_bg.png"), "format": "png", "resize": [128, 128]},
        {"key": "ds_banner_bg", "file": os.path.join("textures", "ds_banner_bg.png"), "format": "png", "resize": [256, 96]},
        {"key": "ds_vignette", "file": os.path.join("textures", "ds_vignette.png"), "format": "png", "resize": [256, 144]},
    ]
    for k in svg_keys:
        entries.append({"key": k, "file": os.path.join("icons", k + ".png"), "format": "png", "resize": [112, 112]})

    with open(MANIFEST_PATH, "w", encoding="utf-8", newline="\n") as f:
        json.dump(entries, f, indent=2, ensure_ascii=False)
    print("Manifest written ->", MANIFEST_PATH)


def build_combined_preview():
    """生成含 15 枚双底色图标对比表 + 4 个核心 UI 面板/按钮样本的验收总图。"""
    icons_sheet_tmp = os.path.join(OUT_DIR, "_icons_only_sheet.png")
    ink_stylizer.build_contact_sheet(
        ICON_DIR,
        icons_sheet_tmp,
        title="Raft Automation 0.2.0 手绘木刻墨水图标预览（左：炭褐纸纹 / 右：青灰海面）",
        cols=5,
        dark_bg_path=os.path.join(TEX_DIR, "ds_dark_parchment.png"),
    )

    top_im = Image.open(icons_sheet_tmp).convert("RGB")
    w = top_im.width
    panel_h = 260
    combined = Image.new("RGB", (w, top_im.height + panel_h), (20, 16, 13))
    combined.paste(top_im, (0, 0))

    draw = ImageDraw.Draw(combined)
    f_title = ink_stylizer.load_cn_font(20)
    f_sub = ink_stylizer.load_cn_font(15)
    y_base = top_im.height + 10
    draw.line([(20, y_base), (w - 20, y_base)], fill=(96, 76, 52), width=2)
    draw.text((22, y_base + 10), "UI 容器底框样本（对齐 Raft Atlas《饥荒·海难》羊皮纸 + 炭褐木墨风格）", fill=(235, 218, 182), font=f_title)

    samples = [
        ("ds_card_bg", "撕边羊皮纸卡", os.path.join(TEX_DIR, "ds_card_bg.png"), (230, 142)),
        ("ds_btn_bg", "常驻按钮底框", os.path.join(TEX_DIR, "ds_btn_bg.png"), (128, 128)),
        ("ds_btn_active_bg", "高亮按钮底框", os.path.join(TEX_DIR, "ds_btn_active_bg.png"), (128, 128)),
        ("ds_banner_bg", "连线横幅底框", os.path.join(TEX_DIR, "ds_banner_bg.png"), (256, 96)),
    ]

    x_cur = 32
    for key_lbl, cn_lbl, p, (sw, sh) in samples:
        im = Image.open(p).convert("RGBA").resize((sw, sh), Image.LANCZOS)
        y_img = y_base + 50 + (142 - sh) // 2
        combined.paste(im, (x_cur, y_img), im)
        draw.text((x_cur, y_base + 202), key_lbl, fill=(235, 218, 182), font=f_sub)
        draw.text((x_cur, y_base + 224), cn_lbl, fill=(184, 166, 134), font=f_sub)
        x_cur += max(sw, 155) + 64

    combined.save(PREVIEW_PATH, optimize=True)
    os.makedirs(os.path.dirname(ARTIFACT_PREVIEW_PATH), exist_ok=True)
    shutil.copyfile(PREVIEW_PATH, ARTIFACT_PREVIEW_PATH)
    if os.path.exists(icons_sheet_tmp):
        os.remove(icons_sheet_tmp)
    print("Combined preview ->", PREVIEW_PATH)
    print("Artifact copy    ->", ARTIFACT_PREVIEW_PATH)


def pack_to_cs():
    pack_script = os.path.join(SKILL_SCRIPTS, "pack_embedded_cs.py")
    out_cs = os.path.join(MOD_ROOT, "src", "Assets", "EmbeddedTextures.cs")
    cmd = [
        sys.executable,
        pack_script,
        "--manifest", MANIFEST_PATH,
        "--output", out_cs,
        "--namespace", "RaftAutomation.Assets",
        "--class-name", "EmbeddedTextures",
        "--max-total-kb", "1024",
    ]
    subprocess.check_call(cmd)


def main():
    parser = argparse.ArgumentParser(description="生成 Raft Automation 手绘 UI 美术资产")
    parser.add_argument("--pack", action="store_true", help="打包生成 src/Assets/EmbeddedTextures.cs")
    args = parser.parse_args()

    svg_keys = build_svg_sources()
    build_icons(svg_keys)
    build_textures()
    build_manifest(svg_keys)
    build_combined_preview()

    if args.pack:
        pack_to_cs()


if __name__ == "__main__":
    main()
