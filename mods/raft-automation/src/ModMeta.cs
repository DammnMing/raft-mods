namespace RaftAutomation
{
    internal static class ModMeta
    {
        public const string Name = "Raft Automation";
        public const string DisplayName = "Raft Automation (木筏自动化)";
        public const string Slug = "raft-automation";
        public const string Version = "0.1.1";

        public static bool IsInWorld()
        {
            Raft_Network net = ComponentManager<Raft_Network>.Value;
            if (net == null) return false;
            bool connected = Raft_Network.IsHost || net.IsConnectedToHost;
            return connected && net.GetLocalPlayer() != null;
        }
    }
}
