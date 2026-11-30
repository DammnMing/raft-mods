using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RaftAutomation.Core;
using Steamworks;
using Unity.Netcode;
using UnityEngine;

namespace RaftAutomation.Net
{
    internal enum SyncKind : byte
    {
        Hello = 1,
        FullState = 2,
        ToggleMachine = 3,
        ToggleRecipe = 4,
        SetChestRole = 5,
        ToggleBinding = 6,
        UnbindAllForChest = 7,
        UnbindAllForMachine = 8,
    }

    internal sealed class AutomationSyncMessage : Message
    {
        internal const Messages MsgType = (Messages)30301;

        internal SyncKind Kind;
        internal uint TargetObjectIndex;
        internal uint SecondaryObjectIndex;
        internal bool Enabled;
        internal int RecipeIndex = -1;
        internal byte ChestRoleByte;
        internal readonly List<MachineOverrideEntry> Overrides = new List<MachineOverrideEntry>();
        internal readonly List<RecipeBindingEntry> Bindings = new List<RecipeBindingEntry>();
        internal readonly List<ChestRoleEntry> ChestRoles = new List<ChestRoleEntry>();
        internal readonly List<MachineBindingEntry> MachineBindings = new List<MachineBindingEntry>();

        public AutomationSyncMessage() : base(MsgType) { }

        public override void SerializeFast(FastBufferWriter writer)
        {
            byte[] payload;
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)Kind);
                if (Kind == SyncKind.ToggleMachine)
                {
                    bw.Write(TargetObjectIndex);
                    bw.Write(Enabled);
                }
                else if (Kind == SyncKind.ToggleRecipe)
                {
                    bw.Write(TargetObjectIndex);
                    bw.Write(RecipeIndex);
                }
                else if (Kind == SyncKind.SetChestRole)
                {
                    bw.Write(TargetObjectIndex);
                    bw.Write(ChestRoleByte);
                }
                else if (Kind == SyncKind.ToggleBinding)
                {
                    bw.Write(TargetObjectIndex);
                    bw.Write(SecondaryObjectIndex);
                }
                else if (Kind == SyncKind.UnbindAllForChest || Kind == SyncKind.UnbindAllForMachine)
                {
                    bw.Write(TargetObjectIndex);
                }
                else if (Kind == SyncKind.FullState)
                {
                    bw.Write(Overrides.Count);
                    for (int i = 0; i < Overrides.Count; i++)
                    {
                        bw.Write(Overrides[i].ObjectIndex);
                        bw.Write(Overrides[i].Enabled);
                    }
                    bw.Write(Bindings.Count);
                    for (int i = 0; i < Bindings.Count; i++)
                    {
                        bw.Write(Bindings[i].TableObjectIndex);
                        bw.Write(Bindings[i].RecipeIndex);
                    }
                    bw.Write(ChestRoles.Count);
                    for (int i = 0; i < ChestRoles.Count; i++)
                    {
                        bw.Write(ChestRoles[i].ChestObjectIndex);
                        bw.Write(ChestRoles[i].Role);
                    }
                    bw.Write(MachineBindings.Count);
                    for (int i = 0; i < MachineBindings.Count; i++)
                    {
                        MachineBindingEntry mb = MachineBindings[i];
                        bw.Write(mb.MachineObjectIndex);
                        int cc = mb.ChestObjectIndices != null ? mb.ChestObjectIndices.Count : 0;
                        bw.Write(cc);
                        for (int j = 0; j < cc; j++)
                            bw.Write(mb.ChestObjectIndices[j]);
                    }
                }
                bw.Flush();
                payload = ms.ToArray();
            }

            int needed = 6 + payload.Length;
            if (!writer.TryBeginWrite(needed)) return;
            writer.WriteValueSafe(t);
            writer.WriteValueSafe(payload.Length);
            if (payload.Length > 0)
                writer.WriteBytesSafe(payload, payload.Length, 0);
        }

        internal static AutomationSyncMessage DeserializeBytes(byte[] bytes)
        {
            AutomationSyncMessage msg = new AutomationSyncMessage();
            using (MemoryStream ms = new MemoryStream(bytes))
            using (BinaryReader br = new BinaryReader(ms, Encoding.UTF8))
            {
                msg.Kind = (SyncKind)br.ReadByte();
                if (msg.Kind == SyncKind.ToggleMachine)
                {
                    msg.TargetObjectIndex = br.ReadUInt32();
                    msg.Enabled = br.ReadBoolean();
                }
                else if (msg.Kind == SyncKind.ToggleRecipe)
                {
                    msg.TargetObjectIndex = br.ReadUInt32();
                    msg.RecipeIndex = br.ReadInt32();
                }
                else if (msg.Kind == SyncKind.SetChestRole)
                {
                    msg.TargetObjectIndex = br.ReadUInt32();
                    msg.ChestRoleByte = br.ReadByte();
                }
                else if (msg.Kind == SyncKind.ToggleBinding)
                {
                    msg.TargetObjectIndex = br.ReadUInt32();
                    msg.SecondaryObjectIndex = br.ReadUInt32();
                }
                else if (msg.Kind == SyncKind.UnbindAllForChest || msg.Kind == SyncKind.UnbindAllForMachine)
                {
                    msg.TargetObjectIndex = br.ReadUInt32();
                }
                else if (msg.Kind == SyncKind.FullState)
                {
                    int oc = br.ReadInt32();
                    if (oc >= 0 && oc <= 4096)
                    {
                        for (int i = 0; i < oc; i++)
                        {
                            msg.Overrides.Add(new MachineOverrideEntry
                            {
                                ObjectIndex = br.ReadUInt32(),
                                Enabled = br.ReadBoolean(),
                            });
                        }
                    }

                    int bc = br.ReadInt32();
                    if (bc >= 0 && bc <= 4096)
                    {
                        for (int i = 0; i < bc; i++)
                        {
                            msg.Bindings.Add(new RecipeBindingEntry
                            {
                                TableObjectIndex = br.ReadUInt32(),
                                RecipeIndex = br.ReadInt32(),
                            });
                        }
                    }

                    int rc = br.ReadInt32();
                    if (rc >= 0 && rc <= 4096)
                    {
                        for (int i = 0; i < rc; i++)
                        {
                            msg.ChestRoles.Add(new ChestRoleEntry
                            {
                                ChestObjectIndex = br.ReadUInt32(),
                                Role = br.ReadInt32(),
                            });
                        }
                    }

                    int mbc = br.ReadInt32();
                    if (mbc >= 0 && mbc <= 4096)
                    {
                        for (int i = 0; i < mbc; i++)
                        {
                            uint machineIdx = br.ReadUInt32();
                            int cc = br.ReadInt32();
                            MachineBindingEntry entry = new MachineBindingEntry { MachineObjectIndex = machineIdx };
                            if (cc >= 0 && cc <= 16)
                            {
                                for (int j = 0; j < cc; j++)
                                    entry.ChestObjectIndices.Add(br.ReadUInt32());
                            }
                            msg.MachineBindings.Add(entry);
                        }
                    }
                }
            }
            return msg;
        }
    }

    internal sealed class AutomationSync
    {
        private const int MaxHelloAttempts = 5;
        private static AutomationSync instance;

        private readonly WorldStateStore store;
        private readonly MachineRegistry registry;
        private readonly HashSet<ulong> knownPeers = new HashSet<ulong>();

        private bool helloSent;
        private int helloAttempts;
        private float nextHelloTime;
        private float pendingHostInitialBroadcastTime = -1f;

        public event Action OnStateSynced;

        internal AutomationSync(WorldStateStore store, MachineRegistry registry)
        {
            this.store = store;
            this.registry = registry;
            instance = this;
        }

        internal static void Patch(Harmony harmony)
        {
            if (harmony == null) return;

            MethodInfo deserialize = typeof(FastMessageDeserializer).GetMethod("DeserializeMessage", BindingFlags.Public | BindingFlags.Static);
            if (deserialize != null)
            {
                MethodInfo closed = deserialize.MakeGenericMethod(typeof(Message));
                harmony.Patch(
                    closed,
                    prefix: new HarmonyMethod(typeof(AutomationSync), "DeserializePrefix"));
            }
            else
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 未找到 FastMessageDeserializer.DeserializeMessage，联机同步可能无法生效。");
            }

            MethodInfo handleMsg = typeof(Raft_Network).GetMethod("HandleMessage", BindingFlags.NonPublic | BindingFlags.Instance);
            if (handleMsg != null)
            {
                harmony.Patch(
                    handleMsg,
                    prefix: new HarmonyMethod(typeof(AutomationSync), "HandleMessagePrefix"));
            }
            else
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 未找到 Raft_Network.HandleMessage，联机同步可能无法生效。");
            }
        }

        internal void ResetSession()
        {
            knownPeers.Clear();
            helloSent = false;
            helloAttempts = 0;
            nextHelloTime = 0f;
            pendingHostInitialBroadcastTime = -1f;
        }

        internal void OnWorldLoaded()
        {
            ResetSession();
            if (!Raft_Network.InSinglePlayerMode && Raft_Network.IsHost)
                pendingHostInitialBroadcastTime = Time.unscaledTime + 1.0f;
        }

        internal void Dispose()
        {
            ResetSession();
            if (instance == this)
                instance = null;
        }

        internal void Tick()
        {
            if (Raft_Network.InSinglePlayerMode || !ModMeta.IsInWorld())
                return;

            Raft_Network network = ComponentManager<Raft_Network>.Value;
            if (network == null) return;

            if (Raft_Network.IsHost)
            {
                if (pendingHostInitialBroadcastTime > 0f && Time.unscaledTime >= pendingHostInitialBroadcastTime)
                {
                    pendingHostInitialBroadcastTime = -1f;
                    BroadcastFullStateToAllConnected();
                }
            }
            else
            {
                if (!helloSent && helloAttempts < MaxHelloAttempts && Time.unscaledTime >= nextHelloTime)
                {
                    helloAttempts++;
                    nextHelloTime = Time.unscaledTime + 2.0f;
                    SendToHost(network, new AutomationSyncMessage { Kind = SyncKind.Hello });
                }
            }
        }

        internal void SetMachineEnabled(uint objectIndex, MachineKind kind, bool enabled)
        {
            if (objectIndex == 0) return;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                bool isDefault = (enabled == MachineRegistry.GetDefaultEnabled(kind));
                store.SetOverride(objectIndex, enabled, isDefault);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else
            {
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network != null)
                {
                    SendToHost(network, new AutomationSyncMessage
                    {
                        Kind = SyncKind.ToggleMachine,
                        TargetObjectIndex = objectIndex,
                        Enabled = enabled,
                    });
                }
            }
        }

        internal void SetRecipeBinding(uint tableObjectIndex, int recipeIndex)
        {
            if (tableObjectIndex == 0) return;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                store.SetRecipeBinding(tableObjectIndex, recipeIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else
            {
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network != null)
                {
                    SendToHost(network, new AutomationSyncMessage
                    {
                        Kind = SyncKind.ToggleRecipe,
                        TargetObjectIndex = tableObjectIndex,
                        RecipeIndex = recipeIndex,
                    });
                }
            }
        }

        internal void SetChestRole(uint chestObjectIndex, ChestRole role)
        {
            if (chestObjectIndex == 0) return;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                store.SetChestRole(chestObjectIndex, role);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else
            {
                store.SetChestRole(chestObjectIndex, role);
                if (OnStateSynced != null) OnStateSynced.Invoke();
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network != null)
                {
                    SendToHost(network, new AutomationSyncMessage
                    {
                        Kind = SyncKind.SetChestRole,
                        TargetObjectIndex = chestObjectIndex,
                        ChestRoleByte = (byte)role,
                    });
                }
            }
        }

        internal BindingOpResult ToggleMachineChestBinding(uint machineObjectIndex, uint chestObjectIndex, out bool autoActivated)
        {
            autoActivated = false;
            if (machineObjectIndex == 0 || chestObjectIndex == 0)
                return BindingOpResult.MachineFull;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                BindingOpResult res = store.ToggleBinding(machineObjectIndex, chestObjectIndex, out autoActivated);
                if (res != BindingOpResult.MachineFull)
                {
                    BroadcastFullState();
                    if (OnStateSynced != null) OnStateSynced.Invoke();
                }
                return res;
            }
            else
            {
                BindingOpResult res = store.ToggleBinding(machineObjectIndex, chestObjectIndex, out autoActivated);
                if (res != BindingOpResult.MachineFull)
                {
                    if (OnStateSynced != null) OnStateSynced.Invoke();
                    Raft_Network network = ComponentManager<Raft_Network>.Value;
                    if (network != null)
                    {
                        SendToHost(network, new AutomationSyncMessage
                        {
                            Kind = SyncKind.ToggleBinding,
                            TargetObjectIndex = machineObjectIndex,
                            SecondaryObjectIndex = chestObjectIndex,
                        });
                    }
                }
                return res;
            }
        }

        internal void UnbindAllForChest(uint chestObjectIndex)
        {
            if (chestObjectIndex == 0) return;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                store.UnbindAllForChest(chestObjectIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else
            {
                store.UnbindAllForChest(chestObjectIndex);
                if (OnStateSynced != null) OnStateSynced.Invoke();
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network != null)
                {
                    SendToHost(network, new AutomationSyncMessage
                    {
                        Kind = SyncKind.UnbindAllForChest,
                        TargetObjectIndex = chestObjectIndex,
                    });
                }
            }
        }

        internal void UnbindAllForMachine(uint machineObjectIndex)
        {
            if (machineObjectIndex == 0) return;

            if (Raft_Network.IsHost || Raft_Network.InSinglePlayerMode)
            {
                store.UnbindAllForMachine(machineObjectIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else
            {
                store.UnbindAllForMachine(machineObjectIndex);
                if (OnStateSynced != null) OnStateSynced.Invoke();
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network != null)
                {
                    SendToHost(network, new AutomationSyncMessage
                    {
                        Kind = SyncKind.UnbindAllForMachine,
                        TargetObjectIndex = machineObjectIndex,
                    });
                }
            }
        }

        internal void BroadcastFullStateToAllConnected()
        {
            if (Raft_Network.InSinglePlayerMode || !Raft_Network.IsHost)
                return;

            Raft_Network network = ComponentManager<Raft_Network>.Value;
            if (network == null || network.remoteUsers == null) return;

            AutomationSyncMessage msg = BuildFullStateMessage();
            foreach (KeyValuePair<Network_UserId, Network_Player> pair in network.remoteUsers)
            {
                if (pair.Key.IsValid())
                {
                    knownPeers.Add(pair.Key.Id);
                    SendToPeer(network, pair.Key, msg);
                }
            }
        }

        internal void BroadcastFullState()
        {
            if (Raft_Network.InSinglePlayerMode || !Raft_Network.IsHost)
                return;

            Raft_Network network = ComponentManager<Raft_Network>.Value;
            if (network == null || network.remoteUsers == null) return;

            AutomationSyncMessage msg = BuildFullStateMessage();
            foreach (KeyValuePair<Network_UserId, Network_Player> pair in network.remoteUsers)
            {
                if (knownPeers.Contains(pair.Key.Id))
                    SendToPeer(network, pair.Key, msg);
            }
        }

        private AutomationSyncMessage BuildFullStateMessage()
        {
            AutomationSyncMessage msg = new AutomationSyncMessage { Kind = SyncKind.FullState };
            store.ExportSnapshot(msg.Overrides, msg.Bindings, msg.ChestRoles, msg.MachineBindings);
            return msg;
        }

        private static bool DeserializePrefix(FastBufferReader reader, ref Message __result)
        {
            int startPos = reader.Position;
            if (reader.Length - startPos < 2 || !reader.TryBeginRead(2))
                return true;

            short rawType;
            reader.ReadValueSafe(out rawType);
            if (rawType != (short)AutomationSyncMessage.MsgType)
            {
                reader.Seek(startPos);
                return true;
            }

            if (!reader.TryBeginRead(4))
            {
                reader.Seek(startPos);
                return true;
            }

            int length;
            reader.ReadValueSafe(out length);
            if (length < 0 || length > 1048576 || !reader.TryBeginRead(length))
            {
                reader.Seek(startPos);
                return true;
            }

            byte[] bytes = new byte[length];
            if (length > 0)
                reader.ReadBytesSafe(ref bytes, length, 0);

            try
            {
                __result = AutomationSyncMessage.DeserializeBytes(bytes);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 解析同步消息失败: " + ex.Message);
                __result = null;
            }

            return false;
        }

        private static bool HandleMessagePrefix(Message message, Network_UserId remoteID)
        {
            AutomationSyncMessage syncMsg = message as AutomationSyncMessage;
            if (syncMsg == null || instance == null) return true;

            instance.HandleIncoming(syncMsg, remoteID);
            return false;
        }

        private void HandleIncoming(AutomationSyncMessage msg, Network_UserId sender)
        {
            if (msg == null) return;
            if (sender.IsValid())
                knownPeers.Add(sender.Id);

            if (msg.Kind == SyncKind.Hello)
            {
                if (!Raft_Network.IsHost) return;
                Raft_Network network = ComponentManager<Raft_Network>.Value;
                if (network == null) return;
                if (sender.IsValid())
                    SendToPeer(network, sender, BuildFullStateMessage());
                else
                    BroadcastFullState();
            }
            else if (msg.Kind == SyncKind.FullState)
            {
                if (Raft_Network.IsHost) return;
                helloSent = true;
                store.ApplySnapshot(msg.Overrides, msg.Bindings, msg.ChestRoles, msg.MachineBindings, false);
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else if (msg.Kind == SyncKind.ToggleMachine)
            {
                if (!Raft_Network.IsHost) return;
                registry.RefreshIfDue(false);
                MachineEntry entry;
                if (registry.TryGetMachine(msg.TargetObjectIndex, out entry))
                {
                    bool isDefault = (msg.Enabled == MachineRegistry.GetDefaultEnabled(entry.Kind));
                    store.SetOverride(msg.TargetObjectIndex, msg.Enabled, isDefault);
                    BroadcastFullState();
                    if (OnStateSynced != null) OnStateSynced.Invoke();
                }
            }
            else if (msg.Kind == SyncKind.ToggleRecipe)
            {
                if (!Raft_Network.IsHost) return;
                store.SetRecipeBinding(msg.TargetObjectIndex, msg.RecipeIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else if (msg.Kind == SyncKind.SetChestRole)
            {
                if (!Raft_Network.IsHost) return;
                ChestRole role = msg.ChestRoleByte <= (byte)ChestRole.InputOutput
                    ? (ChestRole)msg.ChestRoleByte
                    : ChestRole.None;
                store.SetChestRole(msg.TargetObjectIndex, role);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else if (msg.Kind == SyncKind.ToggleBinding)
            {
                if (!Raft_Network.IsHost) return;
                bool dummy;
                store.ToggleBinding(msg.TargetObjectIndex, msg.SecondaryObjectIndex, out dummy);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else if (msg.Kind == SyncKind.UnbindAllForChest)
            {
                if (!Raft_Network.IsHost) return;
                store.UnbindAllForChest(msg.TargetObjectIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
            else if (msg.Kind == SyncKind.UnbindAllForMachine)
            {
                if (!Raft_Network.IsHost) return;
                store.UnbindAllForMachine(msg.TargetObjectIndex);
                BroadcastFullState();
                if (OnStateSynced != null) OnStateSynced.Invoke();
            }
        }

        private static void SendToHost(Raft_Network network, AutomationSyncMessage msg)
        {
            if (network == null || !network.HostID.IsValid()) return;
            SendToPeer(network, network.HostID, msg);
        }

        private static void SendToPeer(Raft_Network network, Network_UserId target, AutomationSyncMessage msg)
        {
            try
            {
                if (!target.IsValid()) return;
                network.SendP2P(target, msg, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 发送同步消息失败: " + ex.Message);
            }
        }
    }
}
