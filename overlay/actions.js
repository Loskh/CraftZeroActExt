/* CraftZero 38-action catalog, FFXIV job icon IDs, status/condition maps, and XIVAPI v2 icon loader. */
(function (global) {
  "use strict";

  const JOB_NAMES = {
    8: "刻木匠",
    9: "锻铁匠",
    10: "铸甲匠",
    11: "雕金匠",
    12: "制革匠",
    13: "裁衣匠",
    14: "炼金术士",
    15: "烹调师",
  };

  // Verified against craftzero-core/src/constants.rs (0..=37) and xivapi-v2.xivcdn.com (CN).
  const ACTIONS = {
    0: { key: "BasicSynthesis", name: "制作", icons: { 8: 1501, 9: 1551, 10: 1601, 11: 1651, 12: 1701, 13: 1751, 14: 1801, 15: 1851 } },
    1: { key: "CarefulSynthesis", name: "模范制作", icon: 1986 },
    2: { key: "RapidSynthesis", name: "高速制作", icon: 1988 },
    3: { key: "Groundwork", name: "坯料制作", icons: { 8: 1518, 9: 1568, 10: 1618, 11: 1667, 12: 1718, 13: 1767, 14: 1818, 15: 1867 } },
    4: { key: "PrudentSynthesis", name: "俭约制作", icons: { 8: 1520, 9: 1570, 10: 1621, 11: 1670, 12: 1720, 13: 1770, 14: 1821, 15: 1870 } },
    5: { key: "IntensiveSynthesis", name: "集中制作", icons: { 8: 1514, 9: 1564, 10: 1614, 11: 1663, 12: 1714, 13: 1763, 14: 1814, 15: 1863 } },
    6: { key: "BasicTouch", name: "加工", icons: { 8: 1502, 9: 1552, 10: 1602, 11: 1652, 12: 1702, 13: 1752, 14: 1802, 15: 1852 } },
    7: { key: "StandardTouch", name: "中级加工", icons: { 8: 1516, 9: 1566, 10: 1616, 11: 1665, 12: 1716, 13: 1765, 14: 1816, 15: 1865 } },
    8: { key: "AdvancedTouch", name: "上级加工", icons: { 8: 1519, 9: 1569, 10: 1620, 11: 1669, 12: 1719, 13: 1769, 14: 1820, 15: 1869 } },
    9: { key: "HastyTouch", name: "仓促", icon: 1989 },
    10: { key: "DaringTouch", name: "冒进", icon: 1998 },
    11: { key: "ByregotsBlessing", name: "比尔格的祝福", icon: 1975 },
    12: { key: "PreciseTouch", name: "集中加工", icons: { 8: 1524, 9: 1574, 10: 1625, 11: 1676, 12: 1724, 13: 1774, 14: 1825, 15: 1875 } },
    13: { key: "PrudentTouch", name: "俭约加工", icons: { 8: 1535, 9: 1584, 10: 1635, 11: 1686, 12: 1734, 13: 1784, 14: 1835, 15: 1886 } },
    14: { key: "PreparatoryTouch", name: "坯料加工", icons: { 8: 1507, 9: 1557, 10: 1607, 11: 1657, 12: 1707, 13: 1757, 14: 1807, 15: 1857 } },
    15: { key: "TrainedFinesse", name: "工匠的神技", icon: 1997 },
    16: { key: "RefinedTouch", name: "精炼加工", icons: { 8: 1522, 9: 1572, 10: 1623, 11: 1674, 12: 1722, 13: 1772, 14: 1823, 15: 1873 } },
    17: { key: "DelicateSynthesis", name: "精密制作", icons: { 8: 1503, 9: 1553, 10: 1603, 11: 1653, 12: 1703, 13: 1753, 14: 1803, 15: 1853 } },
    18: { key: "MuscleMemory", name: "坚信", icon: 1994 },
    19: { key: "Reflect", name: "闲静", icon: 1982 },
    20: { key: "MastersMend", name: "精修", icon: 1952 },
    21: { key: "ImmaculateMend", name: "巧夺天工", icon: 1950 },
    22: { key: "Manipulation", name: "掌握", icon: 1985 },
    23: { key: "TricksOfTheTrade", name: "秘诀", icon: 1990 },
    24: { key: "WasteNot", name: "俭约", icon: 1992 },
    25: { key: "WasteNotII", name: "长期俭约", icon: 1993 },
    26: { key: "Veneration", name: "崇敬", icon: 1995 },
    27: { key: "Innovation", name: "改革", icon: 1987 },
    28: { key: "GreatStrides", name: "阔步", icon: 1955 },
    29: { key: "FinalAppraisal", name: "最终确认", icon: 1983 },
    30: { key: "TrainedPerfection", name: "工匠的绝技", icon: 1926 },
    31: { key: "Observe", name: "观察", icon: 1954 },
    32: { key: "HeartAndSoul", name: "专心致志", icon: 1996 },
    33: { key: "CarefulObservation", name: "设计变动", icon: 1984 },
    34: { key: "QuickInnovation", name: "快速改革", icon: 1999 },
    35: { key: "StellarSteadyHand", name: "宇宙稳手", icon: 1953 },
    36: { key: "TrainedEye", name: "工匠的神速技巧", icon: 1981 },
    37: { key: "MaterialMiracle", name: "奇迹之材", icon: 61277 },
  };

  // Reverse lookup from CN / EN names to CraftZero action ID (0..=37).
  const NAME_TO_ACTION_ID = new Map();
  for (const [idStr, meta] of Object.entries(ACTIONS)) {
    const id = Number(idStr);
    NAME_TO_ACTION_ID.set(meta.name, id);
    NAME_TO_ACTION_ID.set(meta.key.toLowerCase(), id);
  }
  NAME_TO_ACTION_ID.set("wastenot2", 25);
  NAME_TO_ACTION_ID.set("mastermend", 20);
  NAME_TO_ACTION_ID.set("跃动", 10);

  // FFXIV Action / CraftAction IDs -> CraftZero action ID (0..=37) for combo & usage tracking.
  const GAME_ACTION_ID_TO_CZ = {
    46843: 35, // 宇宙稳手
    41269: 37, // 奇迹之材
  };
  function registerGameIds(czId, ids) {
    for (const id of ids) {
      GAME_ACTION_ID_TO_CZ[id] = czId;
    }
  }
  function registerRange(czId, start, end) {
    for (let id = start; id <= end; id++) {
      GAME_ACTION_ID_TO_CZ[id] = czId;
    }
  }
  registerGameIds(6, [100002, 100016, 100031, 100046, 100061, 100076, 100091, 100106]); // BasicTouch
  registerGameIds(7, [100004, 100018, 100034, 100048, 100064, 100078, 100093, 100109]); // StandardTouch
  registerGameIds(31, [100010, 100023, 100040, 100053, 100070, 100082, 100099, 100113]); // Observe
  registerRange(18, 100379, 100386); // MuscleMemory
  registerRange(19, 100387, 100394); // Reflect
  registerRange(33, 100395, 100402); // CarefulObservation
  registerRange(32, 100419, 100426); // HeartAndSoul
  registerRange(34, 100459, 100466); // QuickInnovation
  registerRange(30, 100475, 100482); // TrainedPerfection

  // Status ID -> state field mapping (verified via xivapi-v2 Status sheet).
  const STATUS_ID_TO_FIELD = {
    251: { field: "inner_quiet", type: "stack" },
    2191: { field: "muscle_memory", type: "stack" },
    252: { field: "waste_not", type: "stack" },
    257: { field: "waste_not", type: "stack" },
    2226: { field: "veneration", type: "stack" },
    2189: { field: "innovation", type: "stack" },
    259: { field: "innovation", type: "stack" },
    254: { field: "great_strides", type: "stack" },
    1164: { field: "manipulation", type: "stack" },
    258: { field: "manipulation", type: "stack" },
    2190: { field: "final_appraisal", type: "stack" },
    4839: { field: "stellar_steady_hand", type: "stack" },
    3813: { field: "trained_perfection_active", type: "bool" },
    2665: { field: "heart_and_soul_active", type: "bool" },
    3812: { field: "expedience_active", type: "bool" },
    4220: { field: "material_miracle_remaining_seconds", type: "seconds" },
  };

  // Buff name -> state field mapping (for AddonSynthesis CraftEffect fallback).
  const STATUS_NAME_TO_FIELD = {
    "内静": { field: "inner_quiet", type: "stack" },
    "坚信": { field: "muscle_memory", type: "stack" },
    "俭约": { field: "waste_not", type: "stack" },
    "长期俭约": { field: "waste_not", type: "stack" },
    "崇敬": { field: "veneration", type: "stack" },
    "改革": { field: "innovation", type: "stack" },
    "阔步": { field: "great_strides", type: "stack" },
    "掌握": { field: "manipulation", type: "stack" },
    "最终确认": { field: "final_appraisal", type: "stack" },
    "宇宙稳手": { field: "stellar_steady_hand", type: "stack" },
    "工匠的绝技": { field: "trained_perfection_active", type: "bool" },
    "专心致志": { field: "heart_and_soul_active", type: "bool" },
    "工匠的良机": { field: "expedience_active", type: "bool" },
    "奇迹之材": { field: "material_miracle_remaining_seconds", type: "seconds" },
    "Inner Quiet": { field: "inner_quiet", type: "stack" },
    "Muscle Memory": { field: "muscle_memory", type: "stack" },
    "Waste Not": { field: "waste_not", type: "stack" },
    "Waste Not II": { field: "waste_not", type: "stack" },
    "Veneration": { field: "veneration", type: "stack" },
    "Innovation": { field: "innovation", type: "stack" },
    "Great Strides": { field: "great_strides", type: "stack" },
    "Manipulation": { field: "manipulation", type: "stack" },
    "Final Appraisal": { field: "final_appraisal", type: "stack" },
    "Stellar Steady Hand": { field: "stellar_steady_hand", type: "stack" },
    "Trained Perfection": { field: "trained_perfection_active", type: "bool" },
    "Heart and Soul": { field: "heart_and_soul_active", type: "bool" },
    "Expedience": { field: "expedience_active", type: "bool" },
    "Material Miracle": { field: "material_miracle_remaining_seconds", type: "seconds" },
  };

  // Condition ID mapping (matches craftzero-core Condition enum 0..=10).
  const CONDITION_ALIASES = new Map([
    ["通常", 0], ["普通", 0], ["normal", 0], ["通常状態", 0],
    ["高品质", 1], ["good", 1], ["高品質", 1],
    ["最高品质", 2], ["excellent", 2], ["最高品質", 2],
    ["低品质", 3], ["poor", 3], ["低品質", 3],
    ["安定", 4], ["centered", 4],
    ["结实", 5], ["sturdy", 5], ["頑丈", 5],
    ["高效", 6], ["pliant", 6], ["高能率", 6],
    ["大进展", 7], ["malleable", 7], ["高進捗", 7],
    ["长持续", 8], ["primed", 8], ["長持続", 8],
    ["好兆头", 9], ["良兆", 9], ["good omen", 9], ["goodomen", 9],
    ["强韧", 10], ["稳固", 10], ["robust", 10],
  ]);

  function completeIcon(iconId) {
    const padded = String(Math.trunc(iconId)).padStart(6, "0");
    return `${padded.slice(0, 3)}000/${padded}`;
  }

  // Matches Souma-Sumire/ff14-overlay-vue icon source strategy with automatic fallback.
  const ICON_PROVIDERS = [
    (full) => `https://xivapi-v2.xivcdn.com/api/asset?path=${encodeURIComponent(`ui/icon/${full}_hr1.tex`)}&format=png`,
    (full) => `https://v2.xivapi.com/api/asset?path=${encodeURIComponent(`ui/icon/${full}_hr1.tex`)}&format=png`,
    (full) => `https://cafemaker.wakingsands.com/i/${full}_hr1.png`,
    (full) => `https://xivapi.com/i/${full}_hr1.png`,
  ];

  let preferredProviderIdx = 0;

  function getIconId(actionId, classJobId) {
    const meta = ACTIONS[actionId];
    if (!meta) return 0;
    if (typeof meta.icon === "number") return meta.icon;
    if (meta.icons) {
      return meta.icons[classJobId] || meta.icons[8] || 0;
    }
    return 0;
  }

  function getIconUrls(iconId) {
    if (!iconId || iconId <= 0) return [];
    const full = completeIcon(iconId);
    const urls = [];
    for (let i = 0; i < ICON_PROVIDERS.length; i++) {
      const idx = (preferredProviderIdx + i) % ICON_PROVIDERS.length;
      urls.push({ idx, url: ICON_PROVIDERS[idx](full) });
    }
    // Non-HR1 fallbacks in case a mirror lacks _hr1 for newer icons.
    urls.push({ idx: 0, url: `https://xivapi-v2.xivcdn.com/api/asset?path=${encodeURIComponent(`ui/icon/${full}.tex`)}&format=png` });
    urls.push({ idx: 1, url: `https://v2.xivapi.com/api/asset?path=${encodeURIComponent(`ui/icon/${full}.tex`)}&format=png` });
    return urls;
  }

  function markProviderPreferred(idx) {
    if (idx >= 0 && idx < ICON_PROVIDERS.length) {
      preferredProviderIdx = idx;
    }
  }

  function getActionMeta(actionId, classJobId) {
    const meta = ACTIONS[actionId];
    if (!meta) return null;
    return {
      id: actionId,
      key: meta.key,
      name: meta.name,
      iconId: getIconId(actionId, classJobId),
    };
  }

  function resolveActionId(name, gameActionId) {
    if (typeof gameActionId === "number" && GAME_ACTION_ID_TO_CZ[gameActionId] !== undefined) {
      return GAME_ACTION_ID_TO_CZ[gameActionId];
    }
    if (!name) return null;
    const trimmed = String(name).trim();
    if (NAME_TO_ACTION_ID.has(trimmed)) {
      return NAME_TO_ACTION_ID.get(trimmed);
    }
    const norm = trimmed.toLowerCase().replace(/[\s_]+/g, "");
    if (NAME_TO_ACTION_ID.has(norm)) {
      return NAME_TO_ACTION_ID.get(norm);
    }
    return null;
  }

  function parseCondition(rawText) {
    if (rawText === null || rawText === undefined) return 0;
    if (typeof rawText === "number" && Number.isFinite(rawText)) {
      return rawText >= 0 && rawText <= 10 ? Math.trunc(rawText) : 0;
    }
    const cleaned = String(rawText)
      .replace(/[\uE000-\uF8FF]/g, "")
      .trim()
      .toLowerCase();
    if (CONDITION_ALIASES.has(cleaned)) {
      return CONDITION_ALIASES.get(cleaned);
    }
    for (const [label, id] of CONDITION_ALIASES.entries()) {
      if (cleaned.includes(label)) {
        return id;
      }
    }
    return 0;
  }

  global.CraftZeroData = {
    JOB_NAMES,
    ACTIONS,
    STATUS_ID_TO_FIELD,
    STATUS_NAME_TO_FIELD,
    completeIcon,
    getIconId,
    getIconUrls,
    markProviderPreferred,
    getActionMeta,
    resolveActionId,
    parseCondition,
  };
})(window);
