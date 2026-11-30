# Raft Atlas (航海图志)

为《Raft》打造的《饥荒》手绘暗底动态航海图与顶部方位条模组（RML）。

## 核心功能

1. **《饥荒》风全屏动态航海图（按 `M` 开关）**
   - **以木筏为圆心的 2200m 动态海域圈**：顺应 Raft 伪无限世界机制，圈内随航行驱散暗底迷雾露出复古手绘海面，圈外自动清理过期迷雾与已卸载普通岛，性能常驻轻盈。
   - **独立可互动实体**：木筏、自己、队友、5 种细分普通岛（热带小岛、大型岩峰岛、坠机岛、沉船岛、废弃木筏）、8 座主线剧情岛（圈外自动贴边指向）及自定义标记均支持鼠标悬停弹大与名片、左键选中详情操作卡、任意实体一键 3D 追踪导航。
   - **防漂移与地标锚定**：彻底修复 `WorldShift` 坐标偏移并持久化/联机同步；自定义标记支持直接左键拖动挪位并自动吸附锚定至剧情岛、普通岛或木筏。
   - **顺滑操作**：鼠标指针为中心平滑滚轮缩放、木筏身后 `~600m` 手绘虚线航迹、右下角罗盘玫瑰与动态比例尺、`Space` 一键回中、`M / Tab / Esc` 或右上角按钮关闭。
2. **轻量顶部方位条 + 视野内 3D 悬浮图标**
   - 屏幕顶部常驻淡黄羊皮纸渐变虚化短方位条（图层置底不挡潜水氧气条），仅显示当前方位与左右约 5 个刻度；正面视野内显示队友、已追踪标记与大地图选定导航目标。
3. **联机自动共享**
   - 装有同款 Mod 的联机队友之间自动同步共享标记（含锚定信息）与坐标偏移基准。

## 开源美术署名 (Attribution)

部分普通岛屿及罗盘/锚点矢量底稿源自 [game-icons.net](https://game-icons.net/)（CC-BY 3.0 协议），作者：Delapouite、Lorc、Quoting，经本地《饥荒》墨水版画管线统一加工。

## 编译与打包

```powershell
dotnet build "mods/raft-atlas/RaftAtlas.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
```

产物输出：`mods/raft-atlas/releases/RaftAtlas-<Version>.rmod`。
