# Raft Mods（《木筏求生》RML 模组合集）

本仓库为面向《木筏求生（Raft）》与 **Raft Mod Loader (RML)** 开发的模组合集仓库，集中维护多款自研功能模组、开发者调试工具与二次开发增强模组。

> **下载成品**：所有模组的最新 `.rmod` 安装包均发布在右侧 [**Releases**](https://github.com/DammnMing/raft-mods/releases) 页面，Git 仓库内仅保存源码与文档。

---

## 模组总览

| 模组名称 | 当前版本 | 类型 / 协议 | 核心功能简介 | 详细文档 |
| :--- | :--- | :--- | :--- | :--- |
| **Raft Atlas（航海图志）** | `0.2.0` | 原创自研<br>`CC BY-NC-SA 4.0` | 《饥荒》风全屏手绘暗底动态航海图（`2200m` 动态海域圈、鼠标中心平滑缩放、虚线航迹）、全实体互动（悬停名片、详情操作卡、任意实体 3D 追踪、拖标吸附锚定剧情岛/普通岛/木筏）、5 类细分普通岛与 8 座剧情岛、顶部轻量化置底方位条及联机坐标与标记同步。 | [查看详情](mods/raft-atlas/README.md) |
| **Raft Automation（木筏自动化）** | `0.1.4` | 原创自研<br>`CC BY-NC-SA 4.0` | 熔炉、烤炉、烹饪锅、榨汁机、生物燃料精炼机与回收机自动化：支持 `Shift+右键` 点对点单次绑定箱子（每机最多 2 箱、全物品严格隔离）、开箱右侧单图标按钮切状态/全解绑、近距 3 秒自动隐藏 3D 标、全箱同类保留 1 个、`F7` 设置与联机同步。 | [查看详情](mods/raft-automation/README.md) |
| **Raft QoL Plus（更好的体验）** | `0.2.0` | 二次开发<br>`GNU GPL v3.0` | 基于 `red-socket/raft-qol` 二开：附近箱子制作（含二级子菜单）/建造/快速堆叠（含带耐久食物）、箱子右键快捷取放与长按连拿、全物品优先背包、真实耐久与左下角悬停显示、状态条丝滑渐变与百分比、左下角整合氧气条、28% 饥渴黄光与低氧语音提醒、RML 中文字体修复及联机配置同步。 | [查看详情](mods/raft-qol/README.md) |
| **Raft Telemetry（木筏性能监测）** | `0.1.3` | 原创自研（开发工具）<br>`CC BY-NC-SA 4.0` | 轻量级无 UI 性能与运行态监控：每秒记录 FPS、1% Low、帧耗时、GC 与联机/木筏状态，捕获 RML 模组状态与日志并异步轮转落盘，提供 `127.0.0.1:17890` 只读 HTTP API 与实时网页看板。 | [查看详情](mods/raft-telemetry/README.md) |
| **Raft Updater（模组自动更新）** | `0.1.6` | 原创自研（工具模组）<br>`CC BY-NC-SA 4.0` | 对接 GitHub Releases 的仓库模组商店与自动更新器：启动自动检查并原地更新已装模组，更新后自动在 RML 中卸载并重载新版生效（不掉 RML 自启），按 `F8` 打开商店浏览仓库全部模组并选择性安装，支持镜像加速前缀与 `ghupdate` 命令。 | [查看详情](mods/raft-updater/README.md) |

### 规划中项目
- **Raft Optimizer（木筏性能优化）**：面向后期千块级木筏与大型岛屿卡顿的客户端渲染减负与逻辑节流模组，规划文档见 [docs/RAFT_OPTIMIZER_PLAN.md](docs/RAFT_OPTIMIZER_PLAN.md)。

---

## 安装与使用（RML）

1. 前往本仓库 [**Releases**](https://github.com/DammnMing/raft-mods/releases) 下载对应模组的最新 `.rmod` 文件（例如 `RaftAtlas-0.1.5.rmod`、`RaftQoLPlus-0.1.9.rmod`）。
2. 将 `.rmod` 文件放入 Raft 游戏根目录下的 `mods/` 文件夹中。
3. 通过 **RML 启动器** 启动游戏，按 `F9` 打开模组管理器勾选加载（可勾选“启动时自动加载”）。
4. **注意**：替换更新 `.rmod` 文件时请重启游戏，避免热重载仍沿用旧版程序集。

---

## 仓库目录与文档

```text
raft-mods/
├── .agents/skills/raft-mod-art/ # 非 AI 离线绘图（2D版画/Blender三渲二）与打包技能
├── AGENTS.md                 # 仓库开发、编码、性能红线与发版规范
├── LICENSE                   # 根目录许可协议（分层许可说明）
├── README.md                 # 仓库总览（本文件）
├── docs/
│   ├── MODS.md               # 模组工程清单与编译速查
│   └── RAFT_OPTIMIZER_PLAN.md# 待开发模组规划文档
├── tools/                    # 模组辅助工具脚本
└── mods/
    ├── raft-atlas/           # Raft Atlas（航海图志）
    ├── raft-automation/      # Raft Automation（木筏自动化）
    ├── raft-qol/             # Raft QoL Plus（更好的体验）
    ├── raft-telemetry/       # Raft Telemetry（木筏性能监测）
    └── raft-updater/         # Raft Updater（模组自动更新）
```

---

## 从源码编译

需要本机已安装 **.NET 8 SDK**、Steam 正版《Raft》以及运行过一次的 **Raft Mod Loader (RML)**（用于提供 Harmony 依赖）。在仓库根目录执行：

```powershell
# 编译 Raft Atlas
dotnet build "mods/raft-atlas/RaftAtlas.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"

# 编译 Raft QoL Plus
dotnet build "mods/raft-qol/rml/RaftQoL.Rml.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"

# 编译 Raft Telemetry
dotnet build "mods/raft-telemetry/RaftTelemetry.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"

# 编译 Raft Updater
dotnet build "mods/raft-updater/RaftUpdater.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
```

编译成功后会在对应模组下的 `releases/` 目录生成 `.rmod` 包。

---

## 开源许可与免责声明

- **原创模组与文档**（`mods/raft-atlas`、`mods/raft-telemetry`、`docs/` 等）：采用 [**CC BY-NC-SA 4.0**](LICENSE) 协议，允许非商业学习、游玩与署名分享，**禁止任何商业用途**。
- **二次开发模组**（`mods/raft-qol`）：基于 [red-socket/raft-qol](https://github.com/red-socket/raft-qol) 二次开发，沿用其 [**GNU GPL v3.0**](mods/raft-qol/LICENSE) 协议；原独立 Fork 仓库 [DammnMing/raft-qol-fork](https://github.com/DammnMing/raft-qol-fork) 已归档。
- **免责声明**：本仓库为非官方玩家自制项目，与 Redbeet Interactive 无任何关联；游戏本体资产、标识与文本版权归 Redbeet Interactive 所有。
