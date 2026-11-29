using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using HMLLibrary;
using RaftModLoader;
using RaftUpdater;
using UnityEngine;
using Object = UnityEngine.Object;

// RaftModLoader entry point for Raft Updater.
public class RaftUpdaterMod : Mod
{
    private const string HarmonyId = "com.dammnming.raftupdater";
    private static RaftUpdaterMod instance;

    private Harmony harmony;
    private GameObject hostObject;
    private UpdaterRunner runner;
    private UpdaterPanelUi panelUi;
    private UpdaterConfig config;

    public void Start()
    {
        try
        {
            instance = this;
            string dataDir = DataFolder;
            if (!Directory.Exists(dataDir))
                Directory.CreateDirectory(dataDir);

            config = UpdaterConfig.LoadOrCreate(Path.Combine(dataDir, "config.ini"));

            harmony = new Harmony(HarmonyId);
            UpdaterInputPatches.Patch(harmony);

            hostObject = new GameObject("RaftUpdater_Runtime");
            hostObject.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(hostObject);

            runner = hostObject.AddComponent<UpdaterRunner>();
            panelUi = new UpdaterPanelUi(runner);
            runner.Initialize(config, dataDir, panelUi);
            panelUi.Initialize();

            if (config.AutoCheckOnStart)
                runner.StartInitialCheck();

            Debug.Log("[" + ModMeta.Name + "] v" + ModMeta.Version + " loaded | 按 " + config.ToggleKey + " 打开模组商店 | 仓库: " + string.Join(", ", config.Repos.ToArray()));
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
            if (harmony != null)
            {
                harmony.UnpatchAll(HarmonyId);
                harmony = null;
            }
            if (panelUi != null)
            {
                panelUi.Destroy();
                panelUi = null;
            }
            if (runner != null)
            {
                runner.Shutdown();
                runner = null;
            }
            if (hostObject != null)
            {
                Object.Destroy(hostObject);
                hostObject = null;
            }
            if (instance == this)
                instance = null;

            Debug.Log("[" + ModMeta.Name + "] unloaded");
        }
        catch (Exception e)
        {
            Debug.LogError("[" + ModMeta.Name + "] failed to unload cleanly: " + e);
        }
    }

    [ConsoleCommand(name: "ghupdate", docs: "GitHub 模组商店与更新：ghupdate [ui|list|install <slug>|check|apply|status|reload]")]
    public static void HandleConsoleCommand(string[] args)
    {
        if (instance == null || instance.runner == null)
        {
            Debug.LogWarning("[" + ModMeta.Name + "] 模组未运行，无法执行命令。");
            return;
        }

        string sub = (args != null && args.Length > 0) ? args[0].Trim().ToLowerInvariant() : "ui";
        if (sub == "ui" || sub == "menu" || sub == "open")
        {
            if (instance.panelUi != null)
                instance.panelUi.Toggle();
        }
        else if (sub == "list")
        {
            IList<CatalogEntry> list = instance.runner.Catalog;
            if (list.Count == 0)
            {
                instance.runner.TriggerRefresh(false);
                Debug.Log("[" + ModMeta.Name + "] 正在拉取仓库模组列表，稍后可再次输入 ghupdate list 查看。");
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                CatalogEntry e = list[i];
                Debug.Log(string.Format(" - {0} ({1}) 远程 v{2} | 本地 {3} | 状态: {4}",
                    e.DisplayName, e.Slug, e.RemoteVersion,
                    e.IsInstalled ? ("v" + e.LocalVersion) : "未安装",
                    e.State));
            }
        }
        else if (sub == "install" || sub == "update")
        {
            if (args == null || args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 用法: ghupdate install <slug>");
                return;
            }
            instance.runner.TriggerInstallBySlug(args[1]);
        }
        else if (sub == "check")
        {
            instance.runner.TriggerRefresh(instance.config != null && instance.config.AutoDownload);
        }
        else if (sub == "apply")
        {
            instance.runner.TriggerUpdateAll();
        }
        else if (sub == "status")
        {
            Debug.Log(instance.runner.GetStatusSummary());
        }
        else if (sub == "reload")
        {
            instance.runner.ReloadConfig();
        }
        else
        {
            Debug.Log("[" + ModMeta.Name + "] 可用子命令: ui | list | install <slug> | check | apply | status | reload");
        }
    }
}
