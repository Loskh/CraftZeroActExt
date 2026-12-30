using System;
using System.Collections.Generic;

namespace CraftZeroExtension.Helper
{
    // CraftZero 38-action catalog, FFXIV job icon IDs and status maps.
    internal static class ActionCatalog
    {
        public static readonly IReadOnlyDictionary<int, string> JobNames = new Dictionary<int, string>
        {
            [8] = "刻木匠",
            [9] = "锻铁匠",
            [10] = "铸甲匠",
            [11] = "雕金匠",
            [12] = "制革匠",
            [13] = "裁衣匠",
            [14] = "炼金术士",
            [15] = "烹调师",
        };

        internal sealed class ActionInfo
        {
            public string Key;
            public string Name;
            public int Icon;
            public int[] JobIcons; // Indexed by ClassJob 8..15.
        }

        private static ActionInfo A(string key, string name, int icon) =>
            new ActionInfo { Key = key, Name = name, Icon = icon };

        private static ActionInfo J(string key, string name, params int[] jobIcons) =>
            new ActionInfo { Key = key, Name = name, JobIcons = jobIcons };

        // Verified against craftzero-core/src/constants.rs (0..=37) and xivapi-v2 (CN).
        private static readonly ActionInfo[] Actions =
        {
            J("BasicSynthesis", "制作", 1501, 1551, 1601, 1651, 1701, 1751, 1801, 1851),
            A("CarefulSynthesis", "模范制作", 1986),
            A("RapidSynthesis", "高速制作", 1988),
            J("Groundwork", "坯料制作", 1518, 1568, 1618, 1667, 1718, 1767, 1818, 1867),
            J("PrudentSynthesis", "俭约制作", 1520, 1570, 1621, 1670, 1720, 1770, 1821, 1870),
            J("IntensiveSynthesis", "集中制作", 1514, 1564, 1614, 1663, 1714, 1763, 1814, 1863),
            J("BasicTouch", "加工", 1502, 1552, 1602, 1652, 1702, 1752, 1802, 1852),
            J("StandardTouch", "中级加工", 1516, 1566, 1616, 1665, 1716, 1765, 1816, 1865),
            J("AdvancedTouch", "上级加工", 1519, 1569, 1620, 1669, 1719, 1769, 1820, 1869),
            A("HastyTouch", "仓促", 1989),
            A("DaringTouch", "冒进", 1998),
            A("ByregotsBlessing", "比尔格的祝福", 1975),
            J("PreciseTouch", "集中加工", 1524, 1574, 1625, 1676, 1724, 1774, 1825, 1875),
            J("PrudentTouch", "俭约加工", 1535, 1584, 1635, 1686, 1734, 1784, 1835, 1886),
            J("PreparatoryTouch", "坯料加工", 1507, 1557, 1607, 1657, 1707, 1757, 1807, 1857),
            A("TrainedFinesse", "工匠的神技", 1997),
            J("RefinedTouch", "精炼加工", 1522, 1572, 1623, 1674, 1722, 1772, 1823, 1873),
            J("DelicateSynthesis", "精密制作", 1503, 1553, 1603, 1653, 1703, 1753, 1803, 1853),
            A("MuscleMemory", "坚信", 1994),
            A("Reflect", "闲静", 1982),
            A("MastersMend", "精修", 1952),
            A("ImmaculateMend", "巧夺天工", 1950),
            A("Manipulation", "掌握", 1985),
            A("TricksOfTheTrade", "秘诀", 1990),
            A("WasteNot", "俭约", 1992),
            A("WasteNotII", "长期俭约", 1993),
            A("Veneration", "崇敬", 1995),
            A("Innovation", "改革", 1987),
            A("GreatStrides", "阔步", 1955),
            A("FinalAppraisal", "最终确认", 1983),
            A("TrainedPerfection", "工匠的绝技", 1926),
            A("Observe", "观察", 1954),
            A("HeartAndSoul", "专心致志", 1996),
            A("CarefulObservation", "设计变动", 1984),
            A("QuickInnovation", "快速改革", 1999),
            A("StellarSteadyHand", "宇宙稳手", 1953),
            A("TrainedEye", "工匠的神速技巧", 1981),
            A("MaterialMiracle", "奇迹之材", 61277),
        };

        private static readonly Dictionary<string, int> NameToAction = new Dictionary<string, int>();
        private static readonly Dictionary<int, int> GameActionToAction = new Dictionary<int, int>
        {
            [46843] = 35, // 宇宙稳手
            [41269] = 37, // 奇迹之材
        };

        internal enum StatusKind { Stack, Bool, Seconds }

        internal readonly struct StatusField
        {
            public readonly string Field;
            public readonly StatusKind Kind;
            public StatusField(string field, StatusKind kind) { Field = field; Kind = kind; }
        }

        // Status ID -> state field mapping (verified via xivapi-v2 Status sheet).
        public static readonly IReadOnlyDictionary<int, StatusField> StatusFields = new Dictionary<int, StatusField>
        {
            [251] = new StatusField("inner_quiet", StatusKind.Stack),
            [2191] = new StatusField("muscle_memory", StatusKind.Stack),
            [252] = new StatusField("waste_not", StatusKind.Stack),
            [257] = new StatusField("waste_not", StatusKind.Stack),
            [2226] = new StatusField("veneration", StatusKind.Stack),
            [2189] = new StatusField("innovation", StatusKind.Stack),
            [259] = new StatusField("innovation", StatusKind.Stack),
            [254] = new StatusField("great_strides", StatusKind.Stack),
            [1164] = new StatusField("manipulation", StatusKind.Stack),
            [258] = new StatusField("manipulation", StatusKind.Stack),
            [2190] = new StatusField("final_appraisal", StatusKind.Stack),
            [4839] = new StatusField("stellar_steady_hand", StatusKind.Stack),
            [3813] = new StatusField("trained_perfection_active", StatusKind.Bool),
            [2665] = new StatusField("heart_and_soul_active", StatusKind.Bool),
            [3812] = new StatusField("expedience_active", StatusKind.Bool),
            [4220] = new StatusField("material_miracle_remaining_seconds", StatusKind.Seconds),
        };

        static ActionCatalog()
        {
            for (int id = 0; id < Actions.Length; id++)
            {
                NameToAction[Actions[id].Name] = id;
                NameToAction[Actions[id].Key.ToLowerInvariant()] = id;
            }
            NameToAction["wastenot2"] = 25;
            NameToAction["mastermend"] = 20;
            NameToAction["跃动"] = 10;

            // FFXIV Action / CraftAction IDs used for combo and usage tracking.
            Register(6, 100002, 100016, 100031, 100046, 100061, 100076, 100091, 100106); // BasicTouch
            Register(7, 100004, 100018, 100034, 100048, 100064, 100078, 100093, 100109); // StandardTouch
            Register(31, 100010, 100023, 100040, 100053, 100070, 100082, 100099, 100113); // Observe
            RegisterRange(18, 100379, 100386); // MuscleMemory
            RegisterRange(19, 100387, 100394); // Reflect
            RegisterRange(33, 100395, 100402); // CarefulObservation
            RegisterRange(32, 100419, 100426); // HeartAndSoul
            RegisterRange(34, 100459, 100466); // QuickInnovation
            RegisterRange(30, 100475, 100482); // TrainedPerfection
        }

        private static void Register(int action, params int[] ids)
        {
            foreach (var id in ids) GameActionToAction[id] = action;
        }

        private static void RegisterRange(int action, int start, int end)
        {
            for (int id = start; id <= end; id++) GameActionToAction[id] = action;
        }

        public static bool IsValid(int actionId) => actionId >= 0 && actionId < Actions.Length;

        public static string Name(int actionId) => IsValid(actionId) ? Actions[actionId].Name : $"#{actionId}";

        public static int IconId(int actionId, int classJob)
        {
            if (!IsValid(actionId)) return 0;
            var info = Actions[actionId];
            if (info.JobIcons == null) return info.Icon;
            int idx = classJob - 8;
            return idx >= 0 && idx < info.JobIcons.Length ? info.JobIcons[idx] : info.JobIcons[0];
        }

        public static int? Resolve(string name, int gameActionId)
        {
            if (GameActionToAction.TryGetValue(gameActionId, out var mapped)) return mapped;
            if (string.IsNullOrWhiteSpace(name)) return null;
            var trimmed = name.Trim();
            if (NameToAction.TryGetValue(trimmed, out var byName)) return byName;
            var norm = trimmed.ToLowerInvariant().Replace(" ", "").Replace("_", "");
            return NameToAction.TryGetValue(norm, out var byNorm) ? byNorm : (int?)null;
        }

        // "001234" -> "001000/001234"
        public static string IconPath(int iconId)
        {
            var padded = Math.Max(0, iconId).ToString("D6");
            return $"{padded.Substring(0, 3)}000/{padded}";
        }
    }
}
