using System;
using System.IO;
using HarmonyLib;
using HMLLibrary;
using RaftAtlas.Assets;
using RaftAtlas.Core;
using RaftAtlas.Net;
using RaftAtlas.Ui;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RaftAtlas
{
    public class RaftAtlasMod : Mod
    {
        private Harmony harmony;
        private WorldCoords coords;
        private SaveStore store;
        private WorldTracker tracker;
        private MarkerSync sync;
        private CompassBarHud compassHud;
        private AtlasMapOverlay mapOverlay;
        private bool wasInWorld;

        public void Start()
        {
            string dataDir = !string.IsNullOrEmpty(DataFolder)
                ? DataFolder
                : Path.GetFullPath(Path.Combine(Application.dataPath, "..", "mods", "ModData", ModMeta.Guid));

            coords = new WorldCoords();
            store = new SaveStore(dataDir);
            tracker = new WorldTracker(coords, store);
            sync = new MarkerSync(coords, store);
            tracker.OnAutoRemovedSharedMarker += sync.BroadcastRemove;
            compassHud = new CompassBarHud(coords, tracker);
            mapOverlay = new AtlasMapOverlay(store, tracker, sync);

            harmony = new Harmony(ModMeta.Guid);
            MarkerSync.Patch(harmony);
            AtlasInputPatches.Patch(harmony);

            Debug.Log($"[{ModMeta.DisplayName}] {ModMeta.Version} loaded.");
        }

        public void Update()
        {
            if (tracker == null) return;

            bool inWorld = Raft_Network.IsHost || (ComponentManager<Raft_Network>.Value != null && ComponentManager<Raft_Network>.Value.IsConnectedToHost);
            if (inWorld && ComponentManager<Raft_Network>.Value != null && ComponentManager<Raft_Network>.Value.GetLocalPlayer() == null)
                inWorld = false;

            if (inWorld != wasInWorld)
            {
                wasInWorld = inWorld;
                if (inWorld)
                {
                    tracker.OnWorldLoaded();
                    sync.OnWorldLoaded();
                }
                else
                {
                    mapOverlay.Close();
                    sync.OnWorldUnloaded();
                    tracker.OnWorldUnloaded();
                }
            }

            if (!inWorld) return;

            tracker.Tick();
            sync.Tick();

            if (!mapOverlay.IsTyping && Input.GetKeyDown(KeyCode.M) && CanToggleMap())
                mapOverlay.Toggle();

            mapOverlay.Tick();
            compassHud.Tick(mapOverlay.IsOpen);
        }

        public void OnModUnload()
        {
            if (mapOverlay != null) mapOverlay.Dispose();
            if (compassHud != null) compassHud.Dispose();
            if (store != null) store.UnloadWorld();
            if (coords != null) coords.Reset();
            if (harmony != null) harmony.UnpatchAll(ModMeta.Guid);
            EmbeddedTextures.DisposeAll();
            Debug.Log($"[{ModMeta.DisplayName}] unloaded.");
        }

        private bool CanToggleMap()
        {
            if (mapOverlay != null && mapOverlay.IsOpen) return true;
            var current = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (current != null && current.activeInHierarchy && current.GetComponent<InputField>() != null) return false;
            var canvas = ComponentManager<CanvasHelper>.Value;
            if (canvas != null && !canvas.CanOpenMenu) return false;
            return true;
        }
    }
}
