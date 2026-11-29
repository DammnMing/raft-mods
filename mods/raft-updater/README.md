# Raft Updater（模组自动更新）

面向《木筏求生（Raft）》RML 模组的 **GitHub 仓库模组商店与自动更新器**：直接对接 GitHub Releases（默认 `DammnMing/raft-mods`），支持启动自动检查/原地覆盖更新，也支持游戏内按 `F8` 打开商店面板浏览仓库全部模组并按需选择性安装。

---

## 核心特性

1. **GitHub 仓库模组商店（按 `F8` 开关）**
   - 拉取配置仓库的所有 Release 模组，显示名称、`slug`、最新版本、本地版本与安装状态。
   - 一键 **「安装」** 未安装模组，或点击 **「更新」** / **「更新全部」** 升级已有模组。
   - 面板底部可直接切换「启动自动更新」与「新装自动自启」开关并立即保存。
2. **原地固定文件名更新，不掉 RML 自启**
   - 更新已安装模组时直接原地覆盖其原 `.rmod` 文件路径。
   - 安装新模组时自动去掉版本号后缀（如 `RaftAtlas-0.1.4.rmod` → `RaftAtlas.rmod`），并在开启 `AutoEnableOnInstall` 时自动写入 RML 启动自动加载清单。
3. **下载完整性校验**
   - 下载到临时目录后先校验 HTTP 状态、文件长度与 ZIP 魔数（`PK\x03\x04`），确认有效后再替换目标文件。
4. **支持加速镜像与多仓库**
   - 配置文件位于游戏目录 `mods/ModData/raft-updater/config.ini`，可填写 `MirrorPrefix` 加速下载，或配置多个 `owner/repo` 仓库。

---

## 控制台命令（RML 控制台）

- `ghupdate` / `ghupdate ui`：打开或关闭 `F8` 模组商店面板
- `ghupdate list`：在控制台列出仓库全部模组及本地状态
- `ghupdate install <slug>`：安装或更新指定 `slug` 模组（如 `ghupdate install raft-atlas`）
- `ghupdate check`：手动检查一次更新
- `ghupdate apply`：一键更新全部可更新的已安装模组
- `ghupdate status`：查看当前配置与目录统计
- `ghupdate reload`：重新加载 `config.ini`

---

## 从源码编译

在 `raft-mods` 仓库根目录执行：

```powershell
dotnet build "mods/raft-updater/RaftUpdater.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
```

编译产物：`mods/raft-updater/releases/RaftUpdater-0.1.0.rmod`。
