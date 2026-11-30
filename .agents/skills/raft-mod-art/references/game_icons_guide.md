# game-icons.net 开源矢量检索与 CC-BY 3.0 署名指南

`game-icons/icons`（GitHub 公开仓库）提供了 4000+ 高对比度单色 SVG 剪影图标，协议为 **CC BY 3.0**（允许免费商用与二创，只需署名）。经 `ink_stylizer.py svg` 剥离纯黑背景并叠加水彩梯度与墨水描边后，可直接达到一致的手绘版画质感。

---

## 1. 下载方式

Raw 路径规律：`https://raw.githubusercontent.com/game-icons/icons/master/<作者>/<图标名>.svg`

示例（PowerShell，若当前网络环境需要代理，请按本机配置提前设置 `HTTP_PROXY` / `HTTPS_PROXY`）：

```powershell
$dst = "mods/<mod-slug>/art/svg_src"
New-Item -ItemType Directory -Force -Path $dst | Out-Null
Invoke-WebRequest -Uri "https://raw.githubusercontent.com/game-icons/icons/master/delapouite/palm-tree.svg" -OutFile "$dst/island_small.svg"
```

### 常用已验证图标速查

| 用途 | 作者 / 图标名 |
| :--- | :--- |
| 热带小岛 / 棕榈 | `delapouite/palm-tree.svg` |
| 岩礁 / 大岛屿 | `lorc/crags.svg` |
| 沉船 / 船体 | `delapouite/sinking-ship.svg` |
| 坠机 / 残骸 | `lorc/airplane.svg` |
| 木筏 | `delapouite/raft.svg` |
| 航海罗盘玫瑰 | `lorc/compass.svg` |
| 瞄准靶标 | `lorc/crosshair.svg` |
| 船锚 | `lorc/anchor.svg` |

---

## 2. 强制 CC-BY 3.0 署名清单

凡在模组中使用了 `game-icons/icons` SVG，**必须**在打包前完成以下两处记录：

1. 在目标模组 `art/svg_src/manifest.json` 记录来源与作者：

```json
[
  {
    "key": "example_icon",
    "source": "https://raw.githubusercontent.com/game-icons/icons/master/lorc/anchor.svg",
    "author": "Lorc (game-icons.net)",
    "license": "CC-BY 3.0"
  }
]
```

2. 在目标模组 `README.md` 末尾「鸣谢 / 开源素材署名」中列出使用到的作者与 `game-icons.net (CC BY 3.0)` 链接。
