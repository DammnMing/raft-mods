using HarmonyLib;
using HMLLibrary;
using RaftAutomation.Assets;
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
            WorldStateStore.AttachRegistry(registry);

            runner = new AutomationRunner(config, store, registry);
            sync = new AutomationSync(store, registry);
            audio = new AudioFeedback();
            audio.Initialize();
            interaction = new InteractionController(config, store, registry, sync, audio);
            chestBadge = new ChestBadgeUi(config, store, registry, sync, audio, interaction);
            settingsPanel = new SettingsPanelUi(config, store, registry, sync, interaction, audio);

            sync.OnStateSynced += OnSyncUpdated;
            SaveAndLoad.LoadComplete += OnGameLoadComplete;

            harmony = new Harmony("com.dammnming.raftautomation");
            WorldStateStore.Patch(harmony);
            MachineRegistry.Patch(harmony);
            AutomationSync.Patch(harmony);
            InteractionController.Patch(harmony);
            ChestBadgeUi.Patch(harmony);
            SettingsPanelUi.Patch(harmony);

            if (ModMeta.IsWorldReady())
                OnWorldLoaded();

            Debug.Log("[" + ModMeta.Name + "] v" + ModMeta.Version + " 已加载（开箱右侧 🔗 连线绑定，瞄准按 V 开关/绑配方，按 F7 打开自动化中心）。");
        }

        public void Update()
        {
            if (config == null) return;

            bool ready = ModMeta.IsWorldReady();
            if (ready != worldLoaded)
            {
                if (ready)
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
            store.ReconcileWithScene(registry);
            sync.OnWorldLoaded();
            runner.ResetTimer();
            interaction.MarkHighlightsDirty();
            settingsPanel.RefreshIfOpen();
        }

        private void OnGameLoadComplete()
        {
            if (!ModMeta.IsWorldReady()) return;
            registry.ScanInitialWorld();
            if (!store.IsWorldStateValid)
                store.LoadForCurrentWorld();
            store.ReconcileWithScene(registry);
            sync.OnWorldLoaded();
            interaction.MarkHighlightsDirty();
            chestBadge.RefreshIfOpen();
            settingsPanel.RefreshIfOpen();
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
            if (settingsPanel != null) settingsPanel.RefreshIfOpen();
        }

        public void OnModUnload()
        {
            SaveAndLoad.LoadComplete -= OnGameLoadComplete;
            if (sync != null) sync.OnStateSynced -= OnSyncUpdated;

            if (worldLoaded && store != null)
            {
                store.RefreshAnchorsFromScene(registry);
                store.FlushNow(true);
            }

            OnWorldUnloaded();
            WorldStateStore.AttachRegistry(null);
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

            AutomationTheme.DisposeFont();
            EmbeddedTextures.DisposeAll();

            Debug.Log("[" + ModMeta.Name + "] 已卸载并清理完成。");
        }
    }
}
