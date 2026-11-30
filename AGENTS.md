# AGENTS.md — Raft Mods 仓库开发与维护规范

本文件约定 `DammnMing/raft-mods` 仓库的目录结构、代码规范、性能红线、版本管理、编译验证及 GitHub Releases 发版流程。所有协作者与 AI 代理在修改代码前必须遵守以下规则。

---

## 1. 仓库结构与分层许可

- **目录约定**：
  - `mods/<slug>/`：每个独立模组占用一个子目录（如 `mods/raft-atlas`、`mods/raft-qol`、`mods/raft-telemetry`）。
  - `docs/`：统一存放工程清单 [docs/MODS.md](docs/MODS.md) 与模组规划文档。
  - `.agents/skills/`：工作区跨会话复用 Skill（如 `raft-mod-art` 非 AI 离线绘图与资产打包管线）。
  - `tools/`：仓库级辅助脚本工具。
  - `releases/`、`*.rmod`、`bin/`、`obj/` 均由 `.gitignore` 忽略，**严禁将 `.rmod` 二进制包提交进 Git**。
- **分层许可边界**：
  - 原创模组（`mods/raft-atlas`、`mods/raft-telemetry` 及后续新增原创模组）与 `docs/` 适用根目录 [LICENSE](LICENSE) 中的 **CC BY-NC-SA 4.0（禁止商用）**。
  - `mods/raft-qol` 为 `red-socket/raft-qol` 二次开发，必须保留其目录内的原作者署名与 [mods/raft-qol/LICENSE](mods/raft-qol/LICENSE)（GNU GPL v3.0）。

---

## 2. RML 源码与 C# 硬性约束

RML 客户端在加载 `.rmod` 时由内置 Roslyn 现场编译 `.cs` 源码，所有模组必须遵守：

1. **严守 C# 7.3 语法**：
   - 各工程均锁定 `<LangVersion>7.3</LangVersion>`。
   - **禁止使用 C# 8+ 语法**：包括但不限于 `switch` 表达式、`using var`、file-scoped `namespace`、目标类型 `new()`、范围切片 `..` / `^1`、可空引用类型注解等。
2. **文件编码与中文防乱码**：
   - 所有源码、配置、JSON 与 Markdown 文档一律使用 **UTF-8 无 BOM**（UTF-8 without BOM）。
   - 修改中文内容后必须验证无 BOM 且无 `\ufffd` 替换字符。
3. **Unity 类型与序列化注意**：
   - 同一文件同时 `using System;` 与 `using UnityEngine;` 且调用 `Object.Destroy` / `Object.Instantiate` 时，显式声明 `using Object = UnityEngine.Object;`。
   - RML 现场编译环境优先使用 `UnityEngine.JsonUtility` 或标准库类型，避免引入额外的第三方程序集别名依赖。
4. **生命周期与热卸载清理**：
   - 继承游戏基类时区分 `override` 与 `new`，避免 `CS0114` 警告。
   - 在 `OnModUnload()` / `RmlStop()` / `OnDisable()` / `OnWorldUnloaded()` 中彻底清理创建的 `GameObject`、事件订阅与 Harmony 补丁，确保 RML 热卸载无残留。

---

## 3. 性能优化红线（防掉帧准则）

Raft 为 Unity 单线程主循环游戏，所有功能（尤其是 `Update()`、`OnGUI()` 与 HUD 叠加层）必须遵守：

1. **事件驱动优先于轮询**：低频事件通过回调处理，严禁在 `Update()` 中全场景遍历组件（`FindObjectsOfType`、`GameObject.Find`、`Resources.FindObjectsOfTypeAll`）。
2. **缓存高频查询**：`Camera.main`、组件单例及 `Font.HasCharacter` 等查询必须缓存结果，禁止每帧重复查找。
3. **高频路径零 GC 分配**：在每帧路径中禁止无条件调用 `string.Format`、装箱或字符串拼接；必须使用状态缓存，**仅在值真正变化时**格式化与赋值。
4. **UGUI 脏检查与对象池**：写入 `Text.text`、`color`、`fontSize` 或 `RectTransform` 属性前先对比缓存值；动态数量 HUD 元素使用对象池复用，避免频繁 `Instantiate` / `Destroy`。

---

## 4. 版本号与文档同步规范

遵循语义化版本 `MAJOR.MINOR.PATCH`：
- **PATCH**：小功能增强、Bug 修复、性能优化（保持存档/配置兼容）。
- **MINOR**：大型功能模块或跨游戏版本适配。
- **MAJOR**：破坏性配置或架构变更。

**每次任意模组发版时，必须同步更新以下位置：**
1. 模组自身的版本常量与 `modinfo.json`（如适用）。
2. 模组自身的 `CHANGELOG.md` 与 `README.md`。
3. 根目录 [README.md](README.md) 中的模组总览版本号。
4. 清单文件 [docs/MODS.md](docs/MODS.md) 中的模组总览与编译速查。

---

## 5. 编译验证与 Releases 发版流程

1. **Release 编译验证（要求 0 错误、0 警告）**：
   具体命令见 [docs/MODS.md](docs/MODS.md)。每次代码改动后必须执行对应模组的 Release 编译，并生成最新的 `releases/<ModName>-<Version>.rmod`。
2. **本地游戏目录固定文件名部署**：
   仓库 `releases/` 与 GitHub Releases 保留带版本号的 `<ModName>-<Version>.rmod`，但部署覆盖至本机游戏 `Raft/mods/` 目录时，必须固定使用不带版本号的文件名（`RaftAtlas.rmod`、`RaftAutomation.rmod`、`RaftQoLPlus.rmod`、`RaftTelemetry.rmod`、`RaftUpdater.rmod`），避免 RML 按文件名记录的开机自启清单因版本号变化而失效。
3. **Git 提交规范**：
   - 使用 **Conventional Commits** 简体中文格式：`feat(scope): ...` / `fix(scope): ...` / `perf(scope): ...` / `docs(scope): ...` / `chore(scope): ...`，首行不超过 50 字。
   - 仅基于 `git diff --cached` 暂存改动生成提交说明。
4. **GitHub Releases 自动发版（默认直推）**：
   - 每次模组更新完成并通过 0 错误 0 警告 Release 编译验证后，**默认直接**提交、推送到 `origin/main` 并使用 `gh release create` 发布对应模组的 GitHub Release（附带最新 `.rmod` 包），无需额外询问（除非用户明确要求暂缓发版），确保游戏内 `Raft Updater` 能第一时间拉取到最新文件。
   - Tag 命名统一采用 `<mod-slug>-v<version>`（例如 `raft-atlas-v0.1.7`、`raft-automation-v0.1.2`、`raft-qol-v0.2.0`、`raft-telemetry-v0.1.3`、`raft-updater-v0.1.6`）。
5. **隐私与安全底线**：
   - 严禁向本公开仓库提交任何个人网络配置、Token、密钥、本机私有日志或第三方未授权二进制文件。
