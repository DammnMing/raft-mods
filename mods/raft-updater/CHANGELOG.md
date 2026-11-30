# 更新日志（CHANGELOG）

## 0.1.6 - 2026-11-30

- 优化：精简 `modinfo.json` 双语简介排版，适配 RML 模组管理详情框防截断展示

## 0.1.5 - 2026-11-29

- 新增：添加 `512×512` 手绘航海木质黄铜风格模组图标（`icon.png`）
- 优化：将 `modinfo.json` 的 `name` 精简为单行 `Raft Updater`，解决 RML 模组列表折行溢出与缺字方框（`□`）问题

## 0.1.4 - 2026-11-29

- 新增：新增 `RmlHotReloader`，在启动自动更新或商店手动安装/更新后，自动在 RML 中卸载旧版模组、刷新 `.rmod` 元数据并重新加载新版（包含 `RaftUpdater` 自身的独立宿主桥接热重载），无需手动重启游戏
- 优化：批量更新时自动将 `RaftUpdater` 自身排到最后热重载，避免提前卸载自身中断其余模组更新流程

## 0.1.3 - 2026-11-29

- 优化：引入 Harmony 输入拦截补丁（`MouseLook.Update`、`Hotbar.HandleHotbarSelection`、`UseItemController.Update`、`PlayerItemManager.CanSwitch`、`CanvasHelper.OpenMenu`），按 `F8` 打开商店面板时立即固定游戏视角、解锁并保持鼠标可用，同时禁用人物移动与热键切栏

## 0.1.2 - 2026-11-29

- 修复：解决 `UpdaterPanelUi.Initialize()` 初始隐藏被早退拦截导致首次启动游戏时商店面板自动弹出且无法交互的 Bug

## 0.1.1 - 2026-11-29

- 修复：为 `UnityWebRequest` 挂载自定义 `CertificateHandler`，解决旧版 Unity TLS 根证书校验失败（`Curl error 35`）导致拉取仓库列表为空的问题
- 修复：新增零依赖 `MiniJson` 解析 GitHub Releases 响应数组，替代 `JsonUtility` 以完整支持嵌套字段与对象数组
- 修复：采用基于 `RectTransformUtility.RectangleContainsScreenPoint` 的手动点击与滚轮分发，解决商店面板按钮（含「关闭」）点击无响应问题

## 0.1.0 - 2026-11-29

- 新增：对接 GitHub Releases（默认 `DammnMing/raft-mods`）的自动检查与静默原地更新，保留固定 `.rmod` 文件名与 RML 自启清单
- 新增：游戏内 `F8` 仓库模组商店面板，支持拉取仓库模组列表、按需选择性安装、单个更新、一键更新全部及开关配置持久化
- 新增：新装模组自动去版本号命名（如 `RaftAtlas.rmod`）与自动加入 RML 启动加载清单（`AutoEnableOnInstall`）
- 新增：ZIP 魔数下载校验、可选加速镜像前缀（`MirrorPrefix`）及 `ghupdate` 控制台命令集
