# -*- coding: utf-8 -*-
"""
通用 Unity / RML 模组 C# 7.3 内嵌贴图集打包器。
将 PNG/JPEG 图像目录或 JSON 清单编码为 Base64 并生成符合 C# 7.3 与 UTF-8 无 BOM 规范的静态资源类。
"""

import argparse
import base64
import io
import json
import os
from PIL import Image


def encode_image(src_path: str, fmt: str = "png", quality: int = 90, resize_to=None) -> tuple:
    im = Image.open(src_path)
    if resize_to:
        im = im.resize((int(resize_to[0]), int(resize_to[1])), Image.LANCZOS)
    buf = io.BytesIO()
    if fmt.lower() in ("jpg", "jpeg"):
        im.convert("RGB").save(buf, format="JPEG", quality=int(quality), optimize=True)
    else:
        im.convert("RGBA").save(buf, format="PNG", optimize=True)
    raw = buf.getvalue()
    return base64.b64encode(raw).decode("ascii"), len(raw)


def generate_cs(entries: list, namespace: str, class_name: str, out_path: str):
    lines = [
        "using System;",
        "using System.Collections.Generic;",
        "using UnityEngine;",
        "",
        f"namespace {namespace}",
        "{",
        f"    internal static class {class_name}",
        "    {",
        "        private static readonly Dictionary<string, string> Base64ByKey = new Dictionary<string, string>(StringComparer.Ordinal)",
        "        {",
    ]
    for key, b64 in entries:
        lines.append(f'            {{ "{key}", "{b64}" }},')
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
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def main():
    parser = argparse.ArgumentParser(description="将 PNG/JPEG 打包为 Unity C# 7.3 EmbeddedTextures.cs")
    parser.add_argument("--input-dir", help="输入图片目录（按去扩展名文件名作 key）")
    parser.add_argument("--manifest", help="JSON 清单路径（可精确控制 format/quality/resize/key）")
    parser.add_argument("--output", required=True, help="输出 .cs 文件路径")
    parser.add_argument("--namespace", default="ModAssets", help="C# 命名空间")
    parser.add_argument("--class-name", default="EmbeddedTextures", help="C# 静态类名")
    parser.add_argument("--max-total-kb", type=int, default=1024, help="总体积告警阈值（KB）")
    args = parser.parse_args()

    entries = []
    total_bytes = 0

    if args.manifest:
        with open(args.manifest, "r", encoding="utf-8") as f:
            items = json.load(f)
        base_dir = os.path.dirname(os.path.abspath(args.manifest))
        for item in items:
            src = item["file"]
            if not os.path.isabs(src):
                src = os.path.join(base_dir, src)
            b64, size_b = encode_image(
                src,
                fmt=item.get("format", "png"),
                quality=int(item.get("quality", 90)),
                resize_to=item.get("resize", None),
            )
            entries.append((item["key"], b64))
            total_bytes += size_b
            print(f"  + {item['key']:24s} ({size_b / 1024.0:6.1f} KB)")
    elif args.input_dir:
        exts = (".png", ".jpg", ".jpeg")
        files = sorted([f for f in os.listdir(args.input_dir) if f.lower().endswith(exts)])
        if not files:
            raise FileNotFoundError(f"目录内未找到图片文件: {args.input_dir}")
        for fname in files:
            key = os.path.splitext(fname)[0]
            fmt = "jpeg" if fname.lower().endswith((".jpg", ".jpeg")) else "png"
            b64, size_b = encode_image(os.path.join(args.input_dir, fname), fmt=fmt)
            entries.append((key, b64))
            total_bytes += size_b
            print(f"  + {key:24s} ({size_b / 1024.0:6.1f} KB)")
    else:
        raise ValueError("必须提供 --input-dir 或 --manifest")

    generate_cs(entries, args.namespace, args.class_name, args.output)
    total_kb = total_bytes / 1024.0
    print(f"已写入 {len(entries)} 项贴图（总原始体积 {total_kb:.1f} KB）-> {args.output}")
    if total_kb > args.max_total_kb:
        print(f"[WARN] 总贴图体积 {total_kb:.1f} KB 超过预设阈值 {args.max_total_kb} KB，建议检查大图尺寸或改用 JPEG 压缩。")


if __name__ == "__main__":
    main()
