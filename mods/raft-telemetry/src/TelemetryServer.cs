using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RaftTelemetry
{
    // Read-only localhost HTTP server (127.0.0.1 only) using TcpListener so no admin URL ACL is required.
    internal sealed class TelemetryServer
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly int port;
        private readonly TelemetryCollector collector;
        private readonly Func<string> getSessionFile;

        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool running;

        public TelemetryServer(int listenPort, TelemetryCollector telemetryCollector, Func<string> sessionFileProvider)
        {
            port = listenPort;
            collector = telemetryCollector;
            getSessionFile = sessionFileProvider;
        }

        public void Start()
        {
            if (running) return;
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            running = true;
            acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "RaftTelemetry-Http",
            };
            acceptThread.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); }
            catch { }
            if (acceptThread != null && acceptThread.IsAlive)
            {
                try { acceptThread.Join(1000); }
                catch { }
            }
        }

        private void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch (SocketException)
                {
                    if (!running) break;
                }
                catch
                {
                    if (!running) break;
                }
            }
        }

        private void HandleClient(object state)
        {
            var client = (TcpClient)state;
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 2000;
                    client.SendTimeout = 2000;
                    using (NetworkStream stream = client.GetStream())
                    using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
                    {
                        string requestLine = reader.ReadLine();
                        if (string.IsNullOrEmpty(requestLine)) return;

                        // Drain headers quickly.
                        string headerLine;
                        while (!string.IsNullOrEmpty(headerLine = reader.ReadLine())) { }

                        string[] parts = requestLine.Split(' ');
                        if (parts.Length < 2)
                        {
                            WriteResponse(stream, "400 Bad Request", "application/json; charset=utf-8", "{\"error\":\"bad request\"}");
                            return;
                        }

                        string method = parts[0];
                        if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                        {
                            WriteResponse(stream, "405 Method Not Allowed", "application/json; charset=utf-8", "{\"error\":\"read-only\"}");
                            return;
                        }

                        RouteRequest(stream, parts[1]);
                    }
                }
            }
            catch
            {
                // Ignore client disconnects/timeouts.
            }
        }

        private void RouteRequest(NetworkStream stream, string rawTarget)
        {
            string path = rawTarget;
            string query = "";
            int qIdx = rawTarget.IndexOf('?');
            if (qIdx >= 0)
            {
                path = rawTarget.Substring(0, qIdx);
                query = rawTarget.Substring(qIdx + 1);
            }

            if (path == "/" || path == "/index.html")
            {
                WriteResponse(stream, "200 OK", "text/html; charset=utf-8", DashboardHtml);
                return;
            }

            if (path == "/api/status")
            {
                string json = collector.BuildStatusJson(getSessionFile != null ? getSessionFile() : "");
                WriteResponse(stream, "200 OK", "application/json; charset=utf-8", json);
                return;
            }

            if (path == "/api/metrics")
            {
                int limit = ParseIntQuery(query, "limit", 120);
                string json = collector.BuildMetricsJson(limit);
                WriteResponse(stream, "200 OK", "application/json; charset=utf-8", json);
                return;
            }

            if (path == "/api/mods")
            {
                string json = collector.BuildModsJson();
                WriteResponse(stream, "200 OK", "application/json; charset=utf-8", json);
                return;
            }

            if (path == "/api/logs")
            {
                string level = ParseStringQuery(query, "level");
                string q = ParseStringQuery(query, "q");
                int limit = ParseIntQuery(query, "limit", 150);
                string json = collector.BuildLogsJson(level, q, limit);
                WriteResponse(stream, "200 OK", "application/json; charset=utf-8", json);
                return;
            }

            WriteResponse(stream, "404 Not Found", "application/json; charset=utf-8", "{\"error\":\"not found\"}");
        }

        private static string ParseStringQuery(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return "";
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = pairs[i].Substring(0, eq);
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(pairs[i].Substring(eq + 1).Replace('+', ' '));
            }
            return "";
        }

        private static int ParseIntQuery(string query, string key, int fallback)
        {
            string val = ParseStringQuery(query, key);
            int parsed;
            return int.TryParse(val, out parsed) ? parsed : fallback;
        }

        private static void WriteResponse(NetworkStream stream, string status, string contentType, string body)
        {
            byte[] payload = Utf8NoBom.GetBytes(body ?? "");
            string headers =
                "HTTP/1.1 " + status + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + payload.Length + "\r\n" +
                "Cache-Control: no-store\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }

        private const string DashboardHtml = @"<!doctype html>
<html lang=""zh-CN"">
<head>
<meta charset=""utf-8"">
<title>Raft Telemetry（木筏性能监测）实时监控面板</title>
<style>
  body{margin:0;padding:16px;background:#0f172a;color:#e2e8f0;font-family:system-ui,-apple-system,'Microsoft YaHei',sans-serif}
  h1{margin:0 0 12px;font-size:20px;color:#38bdf8}
  .grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:10px;margin-bottom:14px}
  .card{background:#1e293b;border:1px solid #334155;border-radius:8px;padding:10px 12px}
  .label{font-size:12px;color:#94a3b8}
  .val{font-size:22px;font-weight:700;margin-top:4px}
  .row{display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-bottom:12px}
  @media(max-width:900px){.row{grid-template-columns:1fr}}
  canvas{width:100%;height:140px;background:#0b1220;border-radius:6px;display:block}
  table{width:100%;border-collapse:collapse;font-size:13px}
  th,td{text-align:left;padding:6px 8px;border-bottom:1px solid #334155}
  th{color:#94a3b8}
  .logs{max-height:300px;overflow:auto;font-family:Consolas,monospace;font-size:12px;background:#0b1220;padding:8px;border-radius:6px}
  .log-error,.log-exception{color:#f87171}
  .log-warning{color:#fbbf24}
  .log-info{color:#cbd5e1}
  .toolbar{display:flex;gap:8px;align-items:center;margin-bottom:8px;flex-wrap:wrap}
  input,select{background:#0b1220;color:#e2e8f0;border:1px solid #475569;border-radius:4px;padding:4px 8px}
  .badge{display:inline-block;padding:2px 6px;border-radius:4px;font-size:11px;background:#334155}
  .ok{color:#4ade80}
</style>
</head>
<body>
<h1>Raft Telemetry（木筏性能监测）实时看板（127.0.0.1 只读）</h1>
<div class=""grid"">
  <div class=""card""><div class=""label"">平均 FPS / 1% Low</div><div class=""val"" id=""fps"">-</div></div>
  <div class=""card""><div class=""label"">帧耗时 均值 / 峰值</div><div class=""val"" id=""ms"">-</div></div>
  <div class=""card""><div class=""label"">托管内存 / GC (0/1/2)</div><div class=""val"" id=""gc"">-</div></div>
  <div class=""card""><div class=""label"">场景 / 联机 / 木筏方块</div><div class=""val"" id=""world"">-</div></div>
  <div class=""card""><div class=""label"">已加载模组 / 报错数</div><div class=""val"" id=""modsErr"">-</div></div>
</div>
<div class=""row"">
  <div class=""card""><div class=""label"">FPS 曲线（最近 120 秒）</div><canvas id=""fpsChart"" width=""600"" height=""140""></canvas></div>
  <div class=""card""><div class=""label"">托管内存 MB 曲线（最近 120 秒）</div><canvas id=""memChart"" width=""600"" height=""140""></canvas></div>
</div>
<div class=""row"">
  <div class=""card"">
    <div class=""label"" style=""margin-bottom:6px"">已安装 / 已加载模组</div>
    <table><thead><tr><th>名称</th><th>版本</th><th>状态</th></tr></thead><tbody id=""modTable""></tbody></table>
  </div>
  <div class=""card"">
    <div class=""toolbar"">
      <span class=""label"">实时日志</span>
      <select id=""lvl""><option value="""">全部</option><option value=""error"">仅错误/异常</option><option value=""warning"">警告</option><option value=""info"">普通</option></select>
      <input id=""q"" placeholder=""关键词过滤，如 Raft QoL"" />
    </div>
    <div class=""logs"" id=""logBox""></div>
  </div>
</div>
<div class=""label"" id=""meta"">等待游戏数据...</div>
<script>
function draw(id, vals, color, maxVal){
  const c=document.getElementById(id), ctx=c.getContext('2d');
  ctx.clearRect(0,0,c.width,c.height);
  if(!vals.length) return;
  const hi = maxVal || Math.max(...vals, 1) * 1.15;
  ctx.strokeStyle=color; ctx.lineWidth=2; ctx.beginPath();
  vals.forEach((v,i)=>{
    const x = vals.length===1 ? c.width : i/(vals.length-1)*c.width;
    const y = c.height - Math.min(v/hi, 1)*(c.height-12) - 6;
    if(i===0) ctx.moveTo(x,y); else ctx.lineTo(x,y);
  });
  ctx.stroke();
}
async function tick(){
  try{
    const [st, mt, md, lg] = await Promise.all([
      fetch('/api/status').then(r=>r.json()),
      fetch('/api/metrics?limit=120').then(r=>r.json()),
      fetch('/api/mods').then(r=>r.json()),
      fetch('/api/logs?limit=120&level='+encodeURIComponent(document.getElementById('lvl').value)+'&q='+encodeURIComponent(document.getElementById('q').value)).then(r=>r.json())
    ]);
    const l = st.latest;
    if(l){
      document.getElementById('fps').textContent = l.fpsAvg + ' / ' + l.fps1PctLow;
      document.getElementById('ms').textContent = l.frameMsAvg + ' / ' + l.frameMsMax + ' ms';
      document.getElementById('gc').textContent = l.memMb + ' MB | ' + l.gc0 + '/' + l.gc1 + '/' + l.gc2;
      document.getElementById('world').textContent = (l.inWorld ? (l.isHost?'房主':'客机') + ' ' + l.players + '人' : (l.scene||'主菜单')) + (l.inWorld ? ' · ' + l.raftBlocks + '块' : '') + (l.focused === false ? ' (后台)' : '');
      document.getElementById('modsErr').textContent = l.loadedMods + ' / ' + st.errors;
    }
    document.getElementById('meta').textContent = '版本 ' + st.version + ' | 会话文件: ' + (st.sessionFile || '未启用落盘');
    draw('fpsChart', mt.samples.map(x=>x.fpsAvg), '#38bdf8', 0);
    draw('memChart', mt.samples.map(x=>x.memMb), '#a78bfa', 0);
    document.getElementById('modTable').innerHTML = md.mods.map(m=>'<tr><td>'+m.name+'</td><td>'+m.version+'</td><td><span class=""badge '+((m.state==='running'||m.state==='Loaded')?'ok':'')+'"">'+m.state+'</span></td></tr>').join('');
    document.getElementById('logBox').innerHTML = lg.logs.slice().reverse().map(x=>'<div class=""log-'+x.level+'"">['+x.level.toUpperCase()+'] '+x.message.replace(/</g,'&lt;')+'</div>').join('');
  }catch(e){
    document.getElementById('meta').textContent = '连接断开（游戏可能已关闭或模组已卸载）';
  }
}
tick(); setInterval(tick, 1000);
</script>
</body>
</html>";
    }
}
