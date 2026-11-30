using System;

namespace RaftAutomation
{
    internal static class ModMeta
    {
        public const string Name = "Raft Automation";
        public const string DisplayName = "Raft Automation (木筏自动化)";
        public const string Slug = "raft-automation";
        public const string Version = "0.2.0";

        public static bool IsInWorld()
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null) return false;
            bool connected = Raft_Network.IsHost || net.IsConnectedToHost;
            return connected && net.GetLocalPlayer() != null;
        }

        public static bool IsWorldReady()
        {
            if (!IsInWorld()) return false;
            if (SaveAndLoad.IsGameLoading) return false;
            if (Raft_Network.IsHost)
            {
                if (SaveAndLoad.WorldGuid == Guid.Empty && string.IsNullOrEmpty(SaveAndLoad.CurrentGameFileName))
                    return false;
            }
            return true;
        }
    }
}
