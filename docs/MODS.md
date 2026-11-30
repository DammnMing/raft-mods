# RML 模组工程清单（MODS）

本文件用于统一维护 `mods/` 下的全部模组工程。每次新增模组、调整定位或发布新版本时，必须同步更新本表。

## 模组总览

| 模组名称 | 目录 | Slug | 当前版本 | 类型 | 许可协议 | 核心简介 | 来源 / 上游 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Raft Atlas（航海图志）** | [mods/raft-atlas](../mods/raft-atlas) | `raft-atlas` | `0.2.0` | 原创自研 | CC BY-NC-SA 4.0（禁商用） | 《饥荒》风全屏手绘暗底动态航海图（以木筏为圆心 `2200m` 动态海域圈、鼠标中心平滑缩放、木筏虚线航迹、罗盘与比例尺）、全地图图标实体化（悬停名片、左键详情操作卡、任意实体 3D 追踪、左键拖标自动吸附锚定地标/木筏、5 类细分普通岛 + 8 座剧情岛圈外贴边指向）、彻底修复 `WorldShift` 防漂移与联机同步，及顶部轻量化置底方位条。 | 本仓库原创 |
| **Raft Automation（木筏自动化）** | [mods/raft-automation](../mods/raft-automation) | `raft-automation` | `0.2.0` | 原创自研 | CC BY-NC-SA 4.0（禁商用） | 《饥荒·海难》手绘羊皮纸风格全自动物流系统（支持熔炉/烤炉/烹饪锅/榨汁机/精炼机/回收机）：具备五重状态持久化与木筏坐标双锚点容灾；开箱右侧手绘双按钮（角色切换 + 🔗 一键关箱进 3D 连续连线，左绑右解 Esc/Tab 退出）；`V` 键开关机器/绑配方、瞄准即现实时诊断状态卡、按住 `Shift` 看 3D 发光连线，以及 `F7` 双页签自动化中心（总览排查/3D 定位/设置改键/备份恢复）。 | 本仓库原创 |
| **Raft QoL Plus（更好的体验）** | [mods/raft-qol](../mods/raft-qol) | `raft-qol` | `0.2.0` | 二次开发（Fork） | GNU GPL v3.0 | 基于 `red-socket` 原作 `Raft QoL` 二次开发（附近箱子制作含二级子菜单/建造、快速存物含带耐久食物、箱子右键/Ctrl+右键快捷取放与长按连拿）；新增全物品优先背包、真实耐久倍率与左下角悬停柔和显示、每帧状态条渐变与四条百分比、左下角整合氧气条、28% 饥渴黄光提醒、5% 机械滴声低氧提醒、RML 中文字体修复及联机配置同步。 | 上游：`https://github.com/red-socket/raft-qol`<br>旧 Fork（已归档）：`https://github.com/DammnMing/raft-qol-fork` |
| **Raft Telemetry（木筏性能监测）** | [mods/raft-telemetry](../mods/raft-telemetry) | `raft-telemetry` | `0.1.3` | 原创自研（开发工具） | CC BY-NC-SA 4.0（禁商用） | 轻量级开发者运行态与性能监测模组：无游戏内 UI，每秒聚合 FPS / 1% Low / 帧耗时 / GC / 窗口焦点与联机状态、枚举 RML 模组并捕获日志；支持单文件大小轮转与旧会话自动清理的异步 JSONL 落盘，以及 `127.0.0.1:17890` 只读 HTTP API 与实时监控看板。 | 本仓库原创 |
| **Raft Updater（模组自动更新）** | [mods/raft-updater](../mods/raft-updater) | `raft-updater` | `0.1.6` | 原创自研（工具模组） | CC BY-NC-SA 4.0（禁商用） | GitHub 仓库模组商店与自动更新器：对接 GitHub Releases（默认 `DammnMing/raft-mods`）启动自动检查并原地覆盖更新（保留固定文件名与 RML 自启），更新后自动在 RML 中卸载旧版并重载新版（含自身热重载）；按 `F8` 打开商店面板浏览仓库模组列表并按需安装/更新，支持 ZIP 魔数校验、加速镜像前缀与 `ghupdate` 控制台命令。 | 本仓库原创 |

---

## 规划中项目

- **Raft Optimizer（木筏性能优化）**：[docs/RAFT_OPTIMIZER_PLAN.md](RAFT_OPTIMIZER_PLAN.md)（待开发，拟存放于 `mods/raft-optimizer`）

---

## 各模组编译与打包速查

在仓库根目录执行以下命令进行 Release 编译与打包（产出 `.rmod` 至各模组 `releases/` 目录，已由 `.gitignore` 忽略，发版时上传至 GitHub Releases）：

### 1. Raft Atlas（航海图志，`mods/raft-atlas`）
- 说明文档：[mods/raft-atlas/README.md](../mods/raft-atlas/README.md)
- 变更记录：[mods/raft-atlas/CHANGELOG.md](../mods/raft-atlas/CHANGELOG.md)
- 编译命令：
  ```powershell
  dotnet build "mods/raft-atlas/RaftAtlas.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
  ```
- 产物路径：`mods/raft-atlas/releases/RaftAtlas-<Version>.rmod`

### 2. Raft QoL Plus（更好的体验，`mods/raft-qol`）
- 变更记录：[mods/raft-qol/CHANGELOG.md](../mods/raft-qol/CHANGELOG.md)
- 说明文档：[mods/raft-qol/README.md](../mods/raft-qol/README.md)
- 编译命令：
  ```powershell
  dotnet build "mods/raft-qol/rml/RaftQoL.Rml.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
  ```
- 产物路径：`mods/raft-qol/releases/RaftQoLPlus-<Version>.rmod`

### 3. Raft Telemetry（木筏性能监测，`mods/raft-telemetry`）
- 说明文档：[mods/raft-telemetry/README.md](../mods/raft-telemetry/README.md)
- 编译命令：
  ```powershell
  dotnet build "mods/raft-telemetry/RaftTelemetry.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
  ```
- 产物路径：`mods/raft-telemetry/releases/RaftTelemetry-<Version>.rmod`

### 4. Raft Updater（模组自动更新，`mods/raft-updater`）
- 说明文档：[mods/raft-updater/README.md](../mods/raft-updater/README.md)
- 变更记录：[mods/raft-updater/CHANGELOG.md](../mods/raft-updater/CHANGELOG.md)
- 编译命令：
  ```powershell
  dotnet build "mods/raft-updater/RaftUpdater.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
  ```
- 产物路径：`mods/raft-updater/releases/RaftUpdater-<Version>.rmod`

### 5. Raft Automation（木筏自动化，`mods/raft-automation`）
- 说明文档：[mods/raft-automation/README.md](../mods/raft-automation/README.md)
- 变更记录：[mods/raft-automation/CHANGELOG.md](../mods/raft-automation/CHANGELOG.md)
- 编译命令：
  ```powershell
  dotnet build "mods/raft-automation/RaftAutomation.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
  ```
- 产物路径：`mods/raft-automation/releases/RaftAutomation-<Version>.rmod`
