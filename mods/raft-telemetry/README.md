# Raft Telemetry（木筏性能监测）

> **版本：0.1.1** ｜ RML 开发者性能与模组运行态监测模组（纯本地、无游戏内 UI、零第三方依赖）

## 功能简介
- **游戏性能监测**：每秒聚合统计平均 FPS、最低 FPS、1% Low 帧、帧耗时均值/峰值（ms）、托管堆内存（MB）、Gen0/1/2 GC 触发次数，以及当前场景、窗口焦点状态（前台/后台）、联机人数、木筏方块数。
- **模组状态与日志捕获**：自动识别 RML 已安装/已加载（`running`）模组列表，通过 `Application.logMessageReceivedThreaded` 捕获所有游戏与模组日志（含错误与堆栈）。
- **双保险异步落盘与自动清理**：自动将采样与日志按 JSON Lines 格式异步写入 `mods/ModData/raft-telemetry/sessions/session-*.jsonl`，支持**单文件大小上限轮转**（默认 `20 MB` 自动切分片）与**会话文件数上限自动清理**（默认保留最近 `10` 个文件），防止日志无限增长。
- **本机只读外部接口与实时看板**：默认监听 `http://127.0.0.1:17890/`（仅本机回环、只读）：
  - `/`：内置实时监控网页看板（FPS / 内存曲线、模组状态表、可筛选实时日志）
  - `/api/status`：当前运行态快照 JSON
  - `/api/metrics?limit=120`：最近性能采样序列 JSON
  - `/api/mods`：RML 模组清单 JSON
  - `/api/logs?level=error&q=Raft&limit=150`：日志筛选 JSON

## 配置项
首次加载后自动生成 `mods/ModData/raft-telemetry/config.ini`：
- `port=17890`
- `sample_interval_sec=1`
- `enable_http=true`
- `enable_file_log=true`
- `max_sessions=10`
- `max_file_mb=20`

## 编译与打包
```powershell
dotnet build "RaftTelemetry.csproj" -c Release -p:RaftGame="C:\Program Files (x86)\Steam\steamapps\common\Raft" -p:RmlBinaries="$env:APPDATA\RaftModLoader\binaries"
```
产物输出至 `releases/RaftTelemetry-0.1.1.rmod`。
