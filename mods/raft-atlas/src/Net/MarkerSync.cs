using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RaftAtlas.Core;
using Steamworks;
using Unity.Netcode;
using UnityEngine;

namespace RaftAtlas.Net
{
    internal enum AtlasSyncKind : byte
    {
        Hello = 1,
        FullSync = 2,
        Upsert = 3,
        Remove = 4,
    }

    internal sealed class AtlasSyncMessage : Message
    {
        internal const Messages MsgType = (Messages)30201;

        internal AtlasSyncKind Kind;
        internal float ShiftX;
        internal float ShiftZ;
        internal List<AtlasMarker> Markers = new List<AtlasMarker>();
        internal string RemoveId = "";

        public AtlasSyncMessage() : base(MsgType) { }

        public override void SerializeFast(FastBufferWriter writer)
        {
            byte[] payload;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write((byte)Kind);
                if (Kind == AtlasSyncKind.Remove)
                {
                    bw.Write(RemoveId ?? "");
                }
                else if (Kind != AtlasSyncKind.Hello)
                {
                    if (Kind == AtlasSyncKind.FullSync)
                    {
                        bw.Write(ShiftX);
                        bw.Write(ShiftZ);
                    }
                    bw.Write(Markers.Count);
                    for (int i = 0; i < Markers.Count; i++)
                    {
                        var m = Markers[i];
                        bw.Write(m.Id ?? "");
                        bw.Write(m.Name ?? "");
                        bw.Write((byte)m.Icon);
                        bw.Write(m.X);
                        bw.Write(m.Y);
                        bw.Write(m.Z);
                        bw.Write(m.Shared);
                        bw.Write(m.Tracked);
                        bw.Write(m.Author ?? "");
                        bw.Write(m.UpdatedAtUtc);
                        bw.Write((byte)m.AnchorKind);
                        bw.Write(m.AnchorStoryType);
                        bw.Write(m.AnchorOffsetX);
                        bw.Write(m.AnchorOffsetZ);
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

        internal static AtlasSyncMessage DeserializeBytes(byte[] bytes)
        {
            var msg = new AtlasSyncMessage();
            using (var ms = new MemoryStream(bytes))
            using (var reader = new BinaryReader(ms, Encoding.UTF8))
            {
                msg.Kind = (AtlasSyncKind)reader.ReadByte();
                if (msg.Kind == AtlasSyncKind.Remove)
                {
                    msg.RemoveId = reader.ReadString();
                    return msg;
                }
                if (msg.Kind == AtlasSyncKind.Hello) return msg;

                if (msg.Kind == AtlasSyncKind.FullSync && ms.Position + 8 <= ms.Length)
                {
                    msg.ShiftX = reader.ReadSingle();
                    msg.ShiftZ = reader.ReadSingle();
                }

                if (ms.Position + 4 > ms.Length) return msg;
                int count = reader.ReadInt32();
                if (count < 0 || count > 512) return msg;
                for (int i = 0; i < count; i++)
                {
                    if (ms.Position >= ms.Length) break;
                    var m = new AtlasMarker
                    {
                        Id = reader.ReadString(),
                        Name = reader.ReadString(),
                        Icon = (MarkerIconType)reader.ReadByte(),
                        X = reader.ReadSingle(),
                        Y = reader.ReadSingle(),
                        Z = reader.ReadSingle(),
                        Shared = reader.ReadBoolean(),
                        Tracked = reader.ReadBoolean(),
                        Author = reader.ReadString(),
                        UpdatedAtUtc = reader.ReadInt64(),
                    };
                    if (ms.Position + 13 <= ms.Length)
                    {
                        m.AnchorKind = (MarkerAnchorKind)reader.ReadByte();
                        m.AnchorStoryType = reader.ReadInt32();
                        m.AnchorOffsetX = reader.ReadSingle();
                        m.AnchorOffsetZ = reader.ReadSingle();
                    }
                    msg.Markers.Add(m);
                }
            }
            return msg;
        }
    }

    internal sealed class MarkerSync
    {
        private static MarkerSync instance;

        private readonly WorldCoords coords;
        private readonly SaveStore store;
        private readonly HashSet<ulong> knownPeers = new HashSet<ulong>();
        private bool helloSent;
        private float nextHelloTime;

        internal MarkerSync(WorldCoords coords, SaveStore store)
        {
            this.coords = coords;
            this.store = store;
            instance = this;
        }

        internal static void Patch(Harmony harmony)
        {
            var deser = typeof(FastMessageDeserializer).GetMethod("DeserializeMessage", BindingFlags.Public | BindingFlags.Static);
            if (deser != null)
            {
                var closed = deser.MakeGenericMethod(typeof(Message));
                harmony.Patch(closed, prefix: new HarmonyMethod(typeof(MarkerSync), nameof(DeserializePrefix)));
            }

            var handle = typeof(Raft_Network).GetMethod("HandleMessage", BindingFlags.NonPublic | BindingFlags.Instance);
            if (handle != null)
            {
                harmony.Patch(handle, prefix: new HarmonyMethod(typeof(MarkerSync), nameof(HandleMessagePrefix)));
            }
        }

        internal void OnWorldLoaded()
        {
            knownPeers.Clear();
            helloSent = false;
            nextHelloTime = Time.unscaledTime + 1.5f;
        }

        internal void OnWorldUnloaded()
        {
            knownPeers.Clear();
            helloSent = false;
        }

        internal void Tick()
        {
            if (Raft_Network.InSinglePlayerMode) return;
            var network = ComponentManager<Raft_Network>.Value;
            if (network == null) return;

            if (!helloSent && Time.unscaledTime >= nextHelloTime)
            {
                helloSent = true;
                var hello = new AtlasSyncMessage { Kind = AtlasSyncKind.Hello };
                if (Raft_Network.IsHost)
                    BroadcastToPeers(network, hello);
                else
                    SendToHost(network, hello);
            }
        }

        internal void BroadcastUpsert(AtlasMarker marker)
        {
            if (marker == null || !marker.Shared) return;
            var msg = new AtlasSyncMessage { Kind = AtlasSyncKind.Upsert };
            msg.Markers.Add(marker);
            SendDelta(msg);
        }

        internal void BroadcastRemove(string markerId)
        {
            if (string.IsNullOrEmpty(markerId)) return;
            var msg = new AtlasSyncMessage
            {
                Kind = AtlasSyncKind.Remove,
                RemoveId = markerId,
            };
            SendDelta(msg);
        }

        private void SendDelta(AtlasSyncMessage msg)
        {
            if (Raft_Network.InSinglePlayerMode) return;
            var network = ComponentManager<Raft_Network>.Value;
            if (network == null) return;
            if (Raft_Network.IsHost)
                BroadcastToPeers(network, msg);
            else
                SendToHost(network, msg);
        }

        private void SendFullToPeer(Raft_Network network, Network_UserId peerId)
        {
            var msg = new AtlasSyncMessage
            {
                Kind = AtlasSyncKind.FullSync,
                ShiftX = coords.ShiftOffset.x,
                ShiftZ = coords.ShiftOffset.z,
            };
            for (int i = 0; i < store.Markers.Count; i++)
            {
                if (store.Markers[i].Shared)
                    msg.Markers.Add(store.Markers[i]);
            }
            SendToPeer(network, peerId, msg);
        }

        private void BroadcastToPeers(Raft_Network network, AtlasSyncMessage msg)
        {
            if (network.remoteUsers == null) return;
            foreach (var pair in network.remoteUsers)
            {
                if (knownPeers.Contains(pair.Key.Id))
                    SendToPeer(network, pair.Key, msg);
            }
        }

        private static void SendToHost(Raft_Network network, AtlasSyncMessage msg)
        {
            if (!network.HostID.IsValid()) return;
            SendToPeer(network, network.HostID, msg);
        }

        private static void SendToPeer(Raft_Network network, Network_UserId target, AtlasSyncMessage msg)
        {
            try
            {
                if (!target.IsValid()) return;
                network.SendP2P(target, msg, EP2PSend.k_EP2PSendReliable, NetworkChannel.Channel_Game);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RaftAtlas] Send sync failed: {e.Message}");
            }
        }

        private static bool DeserializePrefix(FastBufferReader reader, ref Message __result)
        {
            int startPos = reader.Position;
            if (reader.Length - startPos < 2 || !reader.TryBeginRead(2))
                return true;

            short rawType;
            reader.ReadValueSafe(out rawType);
            if (rawType != (short)AtlasSyncMessage.MsgType)
            {
                reader.Seek(startPos);
                return true;
            }

            if (!reader.TryBeginRead(4))
            {
                reader.Seek(startPos);
                return true;
            }

            int len;
            reader.ReadValueSafe(out len);
            if (len < 0 || len > 1024 * 1024 || !reader.TryBeginRead(len))
            {
                reader.Seek(startPos);
                return true;
            }

            byte[] bytes = new byte[len];
            if (len > 0)
                reader.ReadBytesSafe(ref bytes, len, 0);

            __result = AtlasSyncMessage.DeserializeBytes(bytes);
            return false;
        }

        private static bool HandleMessagePrefix(Message message, Network_UserId remoteID)
        {
            var sync = message as AtlasSyncMessage;
            if (sync == null || instance == null) return true;

            instance.HandleIncoming(sync, remoteID);
            return false;
        }

        private void HandleIncoming(AtlasSyncMessage sync, Network_UserId sender)
        {
            if (sender.IsValid()) knownPeers.Add(sender.Id);
            var network = ComponentManager<Raft_Network>.Value;

            switch (sync.Kind)
            {
                case AtlasSyncKind.Hello:
                    if (Raft_Network.IsHost && network != null && sender.IsValid())
                        SendFullToPeer(network, sender);
                    break;

                case AtlasSyncKind.FullSync:
                    if (!Raft_Network.IsHost)
                    {
                        var hostShift = new Vector3(sync.ShiftX, 0f, sync.ShiftZ);
                        coords.SetAccumulatedShift(hostShift);
                        store.SetShift(hostShift);
                    }
                    for (int i = 0; i < sync.Markers.Count; i++)
                    {
                        sync.Markers[i].Shared = true;
                        store.UpsertMarker(sync.Markers[i]);
                    }
                    break;

                case AtlasSyncKind.Upsert:
                    for (int i = 0; i < sync.Markers.Count; i++)
                    {
                        sync.Markers[i].Shared = true;
                        store.UpsertMarker(sync.Markers[i]);
                    }
                    if (Raft_Network.IsHost && network != null)
                        RelayExcept(network, sync, sender.Id);
                    break;

                case AtlasSyncKind.Remove:
                    if (store.RemoveMarker(sync.RemoveId) && Raft_Network.IsHost && network != null)
                        RelayExcept(network, sync, sender.Id);
                    break;
            }
        }

        private void RelayExcept(Raft_Network network, AtlasSyncMessage msg, ulong excludeId)
        {
            if (network.remoteUsers == null) return;
            foreach (var pair in network.remoteUsers)
            {
                if (pair.Key.Id != excludeId && knownPeers.Contains(pair.Key.Id))
                    SendToPeer(network, pair.Key, msg);
            }
        }
    }
}
