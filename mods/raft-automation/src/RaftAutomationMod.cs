using HarmonyLib;
using HMLLibrary;
using RaftAutomation.Core;
using RaftAutomation.Core.Processors;
using RaftAutomation.Net;
using RaftAutomation.Ui;
using UnityEngine;

namespace RaftAutomation
{
    public class RaftAutomationMod : Mod
    {
        private Harmony harmony;
        private AutomationConfig config;
        private WorldStateStore store;
        private MachineRegistry registry;
        private AutomationRunner runner;
        private AutomationSync sync;
        private AudioFeedback audio;
        private InteractionController interaction;
        private ChestBadgeUi chestBadge;
        private SettingsPanelUi settingsPanel;

        private bool worldLoaded;

        public void Start()
        {
            config = AutomationConfig.Load();
            store = new WorldStateStore();
            registry = new MachineRegistry();
            runner = new AutomationRunner(config, store, registry);
            sync = new AutomationSync(store, registry);
            audio = new AudioFeedback();
            audio.Initialize();
            interaction = new InteractionController(config, store, registry, sync, audio);
            chestBadge = new ChestBadgeUi(config, store, registry, sync, audio, interaction);
            settingsPanel = new SettingsPanelUi(config);

            sync.OnStateSynced += OnSyncUpdated;

            harmony = new Harmony("com.dammnming.raftautomation");
            MachineRegistry.Patch(harmony);
            AutomationSync.Patch(harmony);
            InteractionController.Patch(harmony);
            ChestBadgeUi.Patch(harmony);
            SettingsPanelUi.Patch(harmony);

            if (ModMeta.IsInWorld())
                OnWorldLoaded();

            Debug.Log("[" + ModMeta.Name + "] v" + ModMeta.Version + " 已加载（按住 Shift+右键 开关机器/配方，按 F7 打开设置）。");
        }

        public void Update()
        {
            if (config == null) return;

            bool inWorld = ModMeta.IsInWorld();
            if (inWorld != worldLoaded)
            {
                if (inWorld)
                    OnWorldLoaded();
                else
                    OnWorldUnloaded();
            }

            settingsPanel.Tick();
            chestBadge.Tick();
            interaction.Tick(settingsPanel.IsOpen);
            sync.Tick();
            runner.Tick();
            store.Tick();
        }

        private void OnWorldLoaded()
        {
            worldLoaded = true;
            ChestHelper.ClearTracking();
            registry.ScanInitialWorld();
            store.LoadForCurrentWorld();
            runner.ResetTimer();
            interaction.MarkHighlightsDirty();
        }

        private void OnWorldUnloaded()
        {
            if (!worldLoaded) return;
            worldLoaded = false;

            store.Clear();
            sync.ResetSession();
            registry.Clear();
            ChestHelper.ClearTracking();
            interaction.ClearHighlights();
            chestBadge.Hide();
            if (settingsPanel.IsOpen)
                settingsPanel.SetOpen(false);
        }

        private void OnSyncUpdated()
        {
            if (interaction != null) interaction.MarkHighlightsDirty();
            if (chestBadge != null) chestBadge.RefreshIfOpen();
        }

        public void OnModUnload()
        {
            if (sync != null) sync.OnStateSynced -= OnSyncUpdated;

            OnWorldUnloaded();
            ExtractorProcessor.ClearCache();

            if (harmony != null)
            {
                harmony.UnpatchAll("com.dammnming.raftautomation");
                harmony = null;
            }

            if (settingsPanel != null) { settingsPanel.Dispose(); settingsPanel = null; }
            if (chestBadge != null) { chestBadge.Dispose(); chestBadge = null; }
            if (interaction != null) { interaction.Dispose(); interaction = null; }
            if (audio != null) { audio.Dispose(); audio = null; }
            if (sync != null) { sync.Dispose(); sync = null; }
            if (registry != null) { registry.Dispose(); registry = null; }

            Debug.Log("[" + ModMeta.Name + "] 已卸载并清理完成。");
        }
    }
}
