using System;
using System.IO;
using HMLLibrary;
using RaftTelemetry;
using UnityEngine;
using Object = UnityEngine.Object;

// RaftModLoader entry point for Raft Telemetry.
public class RaftTelemetryMod : Mod
{
    private GameObject hostObject;
    private TelemetryCollector collector;
    private TelemetryWriter writer;
    private TelemetryServer server;

    public void Start()
    {
        try
        {
            string dataDir = DataFolder;
            if (!Directory.Exists(dataDir))
                Directory.CreateDirectory(dataDir);

            TelemetryConfig config = TelemetryConfig.LoadOrCreate(Path.Combine(dataDir, "config.ini"));

            if (config.EnableFileLog)
            {
                writer = new TelemetryWriter(Path.Combine(dataDir, "sessions"), config.MaxSessions, config.MaxFileSizeMb);
                writer.Start();
            }

            hostObject = new GameObject("RaftTelemetry_Runtime");
            hostObject.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(hostObject);
            collector = hostObject.AddComponent<TelemetryCollector>();
            collector.Initialize(config, writer);

            if (config.EnableHttp)
            {
                server = new TelemetryServer(config.Port, collector, () => writer != null ? writer.SessionFilePath : "");
                server.Start();
            }

            Debug.Log("[" + ModMeta.Name + "] v" + ModMeta.Version + " loaded"
                + (config.EnableHttp ? (" | http://127.0.0.1:" + config.Port + "/") : "")
                + (writer != null ? (" | " + writer.SessionFilePath) : ""));
        }
        catch (Exception e)
        {
            Debug.LogError("[" + ModMeta.Name + "] failed to start: " + e);
            OnModUnload();
        }
    }

    public void OnModUnload()
    {
        try
        {
            if (server != null)
            {
                server.Stop();
                server = null;
            }
            if (collector != null)
            {
                collector.Shutdown();
                collector = null;
            }
            if (hostObject != null)
            {
                Object.Destroy(hostObject);
                hostObject = null;
            }
            if (writer != null)
            {
                writer.Stop();
                writer = null;
            }
            Debug.Log("[" + ModMeta.Name + "] unloaded");
        }
        catch (Exception e)
        {
            Debug.LogError("[" + ModMeta.Name + "] failed to unload cleanly: " + e);
        }
    }
}
