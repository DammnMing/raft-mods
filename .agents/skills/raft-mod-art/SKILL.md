---
name: raft-mod-art
description: >-
  用于为 Raft / Unity 模组离线制作非 AI 风格化图标、无缝 UI 材质与内嵌 C# 7.3 图集。
  当用户要求画模组图标、重做 UI 贴图或背景、使用《饥荒》手绘墨水版画风格、
  使用 Blender 无界面三渲二渲染硬表面道具图标、批量统一图标描边、或将 PNG/JPEG 打包为
  EmbeddedTextures.cs 时激活本技能。
---

# Raft 模组非 AI 双轨绘图与资产打包管线

本技能整合了两条零 AI 限流、风格可控的离线美术管线与 Unity RML 打包工具：
1. **2D 墨水版画管线**（[ink_stylizer.py](./scripts/ink_stylizer.py)）：基于 `game-icons` 开源 SVG + Python 墨水描边/水彩滤镜 + 程序化无缝材质。
2. **Blender 三渲二管线**（[blender_toon_icon.py](./scripts/blender_toon_icon.py)）：后台调用本机 Blender（EEVEE + Freestyle 钢笔描边）渲染透明底 2.5D 硬表面图标。
3. **C# 7.3 图集打包器**（[pack_embedded_cs.py](./scripts/pack_embedded_cs.py)）：生成符合 `raft-mods` 规范的 UTF-8 无 BOM 静态贴图类。

---

## 1. 环境前置自检

在开始生成前，先运行一次依赖检查（**PowerShell 5.1 下勿用 `2>$null` 吞掉原生命令 stderr，以免触发 `NativeCommandError`**）：

```powershell
python -c "import PIL, numpy, cv2, resvg_py; print('2D_PIPELINE_OK')"
```

若缺失任一库，提示用户确认后安装：`pip install pillow numpy opencv-python resvg-py`。
使用 Blender 管线时，`blender_toon_icon.py` 会自动扫描 `BLENDER_EXE`、`PATH` 与 `C:\Program Files\Blender Foundation\Blender *\blender.exe`，无需手写路径。

---

## 2. 管线选型决策表

| 需求类型 | 推荐管线 | 典型产物 |
| :--- | :--- | :--- |
| 自然物、岛屿、符号、地图标记、徽章 | `ink_stylizer.py svg` | `128x128` 透明底墨水版画 PNG |
| 无缝羊皮纸、海面、9-slice 卡片、刻度圈、暗角 | `ink_stylizer.py texture` | `256~1024` 无缝材质 / UI 部件 |
| 机械、箱子、罗盘、齿轮、工具、512×512 商店图标 | `blender_toon_icon.py` | `512x512` 透明底钢笔描边 PNG |
| 让 Blender 图标或旧 PNG 融入《饥荒》2D 界面 | `blender_toon_icon.py` → `ink_stylizer.py harmonize` | 统一粗黑描边 + 暖纸光晕 PNG |

---

## 3. 标准四步工作流

### Step 1：对齐风格与资产清单
- 读取 [style_palettes.md](./references/style_palettes.md)，向用户确认采用的风格预设（《饥荒·海难》暗墨版画风 或 Raft 航海木质黄铜风）及需要产出的图标/材质清单。
- 若需从 `game-icons/icons` 下载开源 SVG，参考 [game_icons_guide.md](./references/game_icons_guide.md)。

### Step 2：生成素材并先出预览总图验收（关键门禁）
1. **2D SVG 风格化**（单图或 JSON 清单批量）：
   ```powershell
   python .agents/skills/raft-mod-art/scripts/ink_stylizer.py svg --input <src.svg> --output <out.png> --preset dont-starve --top-color "#E4CA86" --bot-color "#52925E" --size 128
   ```
2. **无缝材质 / UI 框生成**：
   ```powershell
   python .agents/skills/raft-mod-art/scripts/ink_stylizer.py texture --kind all --output <tex_dir>
   ```
3. **Blender 三渲二渲染**（内置预设 `compass | crate | gear`，或通过 `--scene-script <custom.py>` 挂载定义 `build_model(bpy, helpers)` 的自定义造型脚本）：
   ```powershell
   python .agents/skills/raft-mod-art/scripts/blender_toon_icon.py --preset gear --output <out_512.png> --size 512
   ```
4. **生成双底色预览总览表并验收**：
   ```powershell
   python .agents/skills/raft-mod-art/scripts/ink_stylizer.py sheet --icons-dir <icons_dir> --output <preview_sheet.png>
   ```
   **必须使用 `read_file` 查看 `<preview_sheet.png>` 或单个渲染图**，并展示给用户肉眼确认后再进入 Step 3。

### Step 3：打包入库与署名
- **生成内嵌 C# 贴图类**（严守 C# 7.3 与 UTF-8 无 BOM）：
  ```powershell
  python .agents/skills/raft-mod-art/scripts/pack_embedded_cs.py --input-dir <assets_dir> --output <EmbeddedTextures.cs> --namespace <ModNamespace.Assets>
  ```
  （若需同时混合 JPEG 背景与 PNG 图标并控制各自尺寸，优先使用 `--manifest <pack.json>`。）
- **独立 RML 商店图标**：直接将 `512x512` PNG 输出至 `mods/<mod-slug>/art/icon.png`。
- **CC-BY 3.0 署名**：如使用了 `game-icons` SVG，务必按 [game_icons_guide.md](./references/game_icons_guide.md) 更新 `art/svg_src/manifest.json` 与模组 `README.md`。

### Step 4：编码与编译校验
- 若改动了模组 `.cs` 文件，执行对应模组的 Release 编译（要求 **0 错误 0 警告**）。
- 验证所有新建/修改的文本与代码文件均为 **UTF-8 无 BOM** 且无 `\ufffd` 乱码。

---

## 4. Windows / PowerShell 5.1 避坑提示

- 需要执行多行内联 Python 时，使用 Here-String 管道 `@' ... '@ | python -`，避免引号被 PowerShell 解析吞掉。
- 仅在用户需要从 GitHub 下载外部 SVG 且本地环境有代理时使用环境变量配置代理，严禁将个人代理地址或绝对路径写死进仓库脚本。
