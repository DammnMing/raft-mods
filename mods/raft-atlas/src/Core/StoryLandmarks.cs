using System.Collections.Generic;

namespace RaftAtlas.Core
{
    internal sealed class StoryLandmarkInfo
    {
        internal readonly ChunkPointType Type;
        internal readonly string NameZh;
        internal readonly string NameEn;
        internal readonly string DescZh;
        internal readonly string DescEn;
        internal readonly string SpriteKey;

        internal StoryLandmarkInfo(ChunkPointType type, string nameZh, string nameEn, string descZh, string descEn, string spriteKey)
        {
            Type = type;
            NameZh = nameZh;
            NameEn = nameEn;
            DescZh = descZh;
            DescEn = descEn;
            SpriteKey = spriteKey;
        }
    }

    internal static class StoryLandmarks
    {
        private static readonly Dictionary<ChunkPointType, StoryLandmarkInfo> ByType =
            new Dictionary<ChunkPointType, StoryLandmarkInfo>
            {
                {
                    ChunkPointType.Landmark_RadioTower,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_RadioTower,
                        "无线电台",
                        "Radio Tower",
                        "漂浮在海面上的高耸无线电中继站，是主线旅程的第一站。登顶可获取后续航线坐标与重要蓝图。",
                        "A towering flooded relay station and the first stop of the main story. Climb to the top for blueprints and the next coordinates.",
                        "story_radiotower")
                },
                {
                    ChunkPointType.Landmark_Vasagatan,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_Vasagatan,
                        "瓦萨加坦号",
                        "Vasagatan",
                        "搁浅在礁石上的大型豪华游轮。内部舱室错综复杂，藏有方向舵与引擎蓝图，探索时请备好光源与武器。",
                        "A stranded luxury cruise ship with maze-like decks holding the steering wheel and engine blueprints. Bring light and weapons.",
                        "story_vasagatan")
                },
                {
                    ChunkPointType.Landmark_Balboa,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_Balboa,
                        "巴波亚岛",
                        "Balboa Island",
                        "被茂密松林覆盖的大型岛屿，常处于逆风方向需要引擎航行。岛上有熊出没，并分布着三座中继站。",
                        "A huge pine-forested island usually upwind, requiring engines. Home to bears and three relay stations.",
                        "story_balboa")
                },
                {
                    ChunkPointType.Landmark_CaravanIsland,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_CaravanIsland,
                        "大篷车镇",
                        "Caravan Town",
                        "由集装箱与房车搭建而成的废土聚落，遍布滑索与水下遗迹，可解锁滑索工具与电池充电器。",
                        "A makeshift town built from trailers and containers, featuring ziplines and flooded ruins.",
                        "story_caravan")
                },
                {
                    ChunkPointType.Landmark_Tangaroa,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_Tangaroa,
                        "唐加罗瓦号",
                        "Tangaroa",
                        "曾是人类避难所的巨型穹顶浮城，由自动机器人巡逻。探索地下室与高塔可解锁多项高科技建筑蓝图。",
                        "A massive domed floating city patrolled by bots. Explore its plantations, bunkers, and central tower for advanced tech.",
                        "story_tangaroa")
                },
                {
                    ChunkPointType.Landmark_VarunaPoint,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_VarunaPoint,
                        "瓦鲁纳角",
                        "Varuna Point",
                        "半沉没的海上高层建筑群，拥有深海探索区域与强力水下威胁，建议准备充足氧气瓶与潜水装备。",
                        "Half-submerged skyscrapers with deep underwater sections and fierce aquatic hazards. Bring oxygen bottles and flippers.",
                        "story_varuna")
                },
                {
                    ChunkPointType.Landmark_Temperance,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_Temperance,
                        "坦珀伦斯",
                        "Temperance",
                        "冰封雪原上的科研前哨站，可驾驶雪地摩托穿梭于冰原、天文台与反应堆设施之间。",
                        "A frozen arctic research outpost where snowmobiles help traverse the glacier between the observatory and reactor.",
                        "story_temperance")
                },
                {
                    ChunkPointType.Landmark_Utopia,
                    new StoryLandmarkInfo(
                        ChunkPointType.Landmark_Utopia,
                        "乌托邦",
                        "Utopia",
                        "主线旅程的终点之城，集结了多段机关挑战与最终首领战，见证海上幸存者的最终归宿。",
                        "The final destination of the main story, combining puzzle gauntlets and the final showdown.",
                        "story_utopia")
                },
            };

        internal static bool IsStory(ChunkPointType type) => ByType.ContainsKey(type);

        internal static bool TryGet(ChunkPointType type, out StoryLandmarkInfo info) => ByType.TryGetValue(type, out info);

        internal static string RegularIslandName(ChunkPointType type, bool zh)
        {
            switch (type)
            {
                case ChunkPointType.Landmark_Small:
                    return zh ? "热带小岛" : "Tropical Island";
                case ChunkPointType.Landmark_Big:
                    return zh ? "大型岛屿" : "Large Island";
                case ChunkPointType.Landmark_Pilot:
                    return zh ? "坠机岛" : "Plane Crash Island";
                case ChunkPointType.Landmark_Boat:
                    return zh ? "沉船岛" : "Shipwreck Island";
                case ChunkPointType.Landmark_FloatingRaft:
                    return zh ? "废弃木筏" : "Abandoned Raft";
                default:
                    return zh ? "未知海域" : "Unknown Island";
            }
        }

        internal static string RegularIslandSpriteKey(ChunkPointType type)
        {
            switch (type)
            {
                case ChunkPointType.Landmark_Small:
                    return "island_small";
                case ChunkPointType.Landmark_Big:
                    return "island_big";
                case ChunkPointType.Landmark_Pilot:
                    return "island_pilot";
                case ChunkPointType.Landmark_Boat:
                    return "island_boat";
                case ChunkPointType.Landmark_FloatingRaft:
                    return "island_raft";
                default:
                    return "island_small";
            }
        }
    }
}
