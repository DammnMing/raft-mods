# Raft Atlas (航海图志)

为《Raft》打造的探索迷雾 2D 航海图与顶部方位条模组（RML）。

## 核心功能

1. **探索迷雾 2D 航海海图（按 `M` 开关）**
   - 航行与探索自动驱散战争迷雾，按存档 GUID 独立保存探索进度（`mods/ModData/raft-atlas/worlds/<WorldGuid>.json`），自动补偿 Raft 世界平移，坐标永不漂移。
   - **动态普通岛 + 持久化剧情岛**：普通随机岛随游戏真实加载/卸载动态更新，绝不留“假岛”；八大剧情任务岛持久化记录，未解锁前以「暗色剪影 + 问号」显示防止剧透，拿到坐标或靠近后解锁，左键点击可查看岛屿简介卡片。
   - 支持鼠标左键拖拽、滚轮缩放、按 `Space` 空格键一键回中，按 `M` / `Tab` / `Esc` 或点击框外右上角关闭按钮退出海图。
2. **轻量顶部方位条 + 视野内 3D 悬浮图标**
   - 屏幕顶部常驻淡黄羊皮纸渐变虚化短方位条（图层置底不挡潜水氧气条），仅显示当前方位与左右约 5 个刻度；转到对应方位时在 3D 屏幕上显示队友与已追踪标记的图标、名称和距离。
3. **右键可命名标记与联机自动共享**
   - 在地图上右键即可添加或编辑标记（自定义名称、图标、全队共享/仅自己可见、HUD 追踪开关与删除）。
   - 装有同款 Mod 的联机队友之间自动同步共享标记，且完全不干扰未安装 Mod 的玩家。
4. **未来扩展预留**
   - 数据层通过只读接口 `IMapDataSource` 暴露，已为后续按需扩展常驻小地图预留接口。

## 编译与打包

```powershell
dotnet build "mods/raft-atlas/RaftAtlas.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
```

产物输出：`mods/raft-atlas/releases/RaftAtlas-<Version>.rmod`。
