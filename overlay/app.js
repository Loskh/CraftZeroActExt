/* CraftZero ACT OverlayPlugin client (kagerou-inspired UI). */
(function () {
  "use strict";

  const Data = window.CraftZeroData;
  const Bridge = window.OverlayBridge;

  const STORAGE_KEY = "craftzero_overlay_settings_v1";
  const COLLECTABLE_CACHE_KEY = "craftzero_collectable_cache_v1";

  const DEFAULT_SETTINGS = {
    serverUrl: inferDefaultServerUrl(),
    native: false,
    sims: 512,
    useSpecialist: false,
    useStellarSteadyHand: false,
    useMaterialMiracle: false,
    qualityTier: "max",
    collectableTier: "max",
    defaultStellarCharges: 1,
    profiles: {},
    defaultProfile: {
      manipulation: true,
      splendorous_buff: false,
    },
  };

  function inferDefaultServerUrl() {
    try {
      if (window.location.protocol === "http:" || window.location.protocol === "https:") {
        return window.location.origin;
      }
    } catch {
      // Ignore.
    }
    return "http://127.0.0.1:8765";
  }

  function cloneDefaults() {
    return JSON.parse(JSON.stringify(DEFAULT_SETTINGS));
  }

  function loadSettings() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return cloneDefaults();
      const parsed = JSON.parse(raw);
      return Object.assign(cloneDefaults(), parsed, {
        profiles: parsed.profiles || {},
        defaultProfile: Object.assign({}, DEFAULT_SETTINGS.defaultProfile, parsed.defaultProfile || {}),
      });
    } catch {
      return cloneDefaults();
    }
  }

  function saveSettings() {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(settings));
    } catch {
      // Ignore storage quota errors.
    }
  }

  function loadCollectableCache() {
    try {
      return JSON.parse(localStorage.getItem(COLLECTABLE_CACHE_KEY) || "{}");
    } catch {
      return {};
    }
  }

  function saveCollectableCache() {
    try {
      localStorage.setItem(COLLECTABLE_CACHE_KEY, JSON.stringify(collectableCache));
    } catch {
      // Ignore.
    }
  }

  const settings = loadSettings();
  const collectableCache = loadCollectableCache();

  function getProfile(jobId) {
    const key = String(jobId);
    if (settings.profiles[key]) {
      return Object.assign({}, DEFAULT_SETTINGS.defaultProfile, settings.profiles[key]);
    }
    return Object.assign({}, DEFAULT_SETTINGS.defaultProfile, settings.defaultProfile);
  }

  function setProfileField(jobId, field, value) {
    const key = String(jobId);
    if (!settings.profiles[key]) {
      settings.profiles[key] = Object.assign({}, settings.defaultProfile);
    }
    settings.profiles[key][field] = value;
    settings.defaultProfile[field] = value;
    saveSettings();
  }

  // Crafting session state tracked from ACT logs + CraftZeroExtension.
  function createEmptySession() {
    return {
      craftId: `cz-${Date.now()}-${Math.floor(Math.random() * 10000)}`,
      active: false,
      source: "",
      recipeId: 0,
      startingQuality: 0,
      extState: null,
      matchedRecipe: null,
      isCollectable: false,
      collectabilityTiers: { low: 0, mid: 0, high: 0 },
      collectableMetaRecipeId: 0,
      collectableMeta: null,
      lastObservedAction: null,
      combo: 0,
      trainedPerfectionUsed: false,
      heartAndSoulUsed: false,
      quickInnovationUsed: false,
      carefulObsUsed: 0,
      stellarSteadyHandUsed: 0,
      materialMiracleUsed: false,
      miracleActivatedAtMs: 0,
      miracleRemainingFromLog: 0,
      miracleLogTimestampMs: 0,
      logBuffs: {},
    };
  }

  let session = createEmptySession();
  let primaryPlayer = { id: 0, name: "" };
  let logLinesReceived = 0;
  const recentLogs = [];
  let lastProbeJson = "";
  let currentJobId = 8;
  let currentLevel = 0;
  let currentMaxCp = 0;
  const liveStats = {
    ok: false,
    craftsmanship: 0,
    control: 0,
    maxCp: 0,
    jobId: 0,
    reason: "等待游戏数据",
  };
  let serverOnline = false;
  let pollTimer = null;
  let pollingBusy = false;
  let adviseAbort = null;
  let iconLoadToken = 0;
  let uiMode = "idle"; // "idle" | "active" | "done" | "error"
  let overlayLocked = null; // null until onOverlayStateUpdate fires
  let idleHideTimer = null;

  // DOM references.
  const elRoot = document.getElementById("cz-root");
  const elIconBox = document.getElementById("skill-icon-box");
  const elIcon = document.getElementById("skill-icon");
  const elIconFallback = document.getElementById("skill-icon-fallback");
  const elSkillName = document.getElementById("skill-name");
  const elSkillGauge = document.getElementById("skill-gauge");

  const elOptSpecialist = document.getElementById("opt-specialist");
  const elOptStellar = document.getElementById("opt-stellar");
  const elOptMiracle = document.getElementById("opt-miracle");
  const elOptQualityTier = document.getElementById("opt-quality-tier");

  const elBtnSettings = document.getElementById("btn-settings");
  const elDrawer = document.getElementById("settings-drawer");

  const elStatusAct = document.getElementById("status-act");
  const elStatusServer = document.getElementById("status-server");
  const elStatusJob = document.getElementById("status-job");
  const elLiveStatsPanel = document.getElementById("live-stats-panel");
  const elLiveStatsValues = document.getElementById("live-stats-values");

  const elCfgSims = document.getElementById("cfg-sims");
  const elCfgStellarCharges = document.getElementById("cfg-stellar-charges");
  const elCfgNative = document.getElementById("cfg-native");
  const elCfgServerUrl = document.getElementById("cfg-server-url");
  const elCfgManip = document.getElementById("cfg-manipulation");
  const elCfgSplend = document.getElementById("cfg-splendorous");

  const elBtnCopyDebug = document.getElementById("btn-copy-debug");
  const elDebugSummary = document.getElementById("debug-summary");

  function setBadge(el, text, cls) {
    el.textContent = text;
    el.className = "cz-badge" + (cls ? ` ${cls}` : "");
  }

  function isActEnvironment() {
    const diag = Bridge.getDiagnostics();
    return Boolean(diag.hasOverlayPluginApi || diag.wsUrl || overlayLocked !== null);
  }

  function updateWindowVisibility() {
    const drawerOpen = !elDrawer.classList.contains("hidden");
    const isUnlockedInAct = overlayLocked === false;
    const shouldHide = uiMode === "idle" && !drawerOpen && isActEnvironment() && !isUnlockedInAct;
    elRoot.classList.toggle("cz-hidden", shouldHide);
  }

  function clearIdleHideTimer() {
    if (idleHideTimer) {
      clearTimeout(idleHideTimer);
      idleHideTimer = null;
    }
  }

  function renderIdle(message) {
    clearIdleHideTimer();
    uiMode = "idle";
    iconLoadToken++;
    elIcon.classList.remove("visible");
    elIcon.removeAttribute("src");
    elIconBox.className = "cz-icon-box idle";
    elIconFallback.textContent = "CZ";
    elSkillName.textContent = message || "等待制作";
    elSkillName.className = "cz-skill-name idle";
    elSkillGauge.className = "cz-gauge idle";
    updateWindowVisibility();
  }

  function renderDone(canFinish) {
    clearIdleHideTimer();
    uiMode = "done";
    iconLoadToken++;
    elIcon.classList.remove("visible");
    elIcon.removeAttribute("src");
    elIconBox.className = "cz-icon-box done";
    elIconFallback.textContent = canFinish ? "OK" : "--";
    elSkillName.textContent = canFinish ? "制作完成" : "已结束";
    elSkillName.className = "cz-skill-name done";
    elSkillGauge.className = "cz-gauge done";
    updateWindowVisibility();
  }

  function renderError(message) {
    clearIdleHideTimer();
    uiMode = "error";
    iconLoadToken++;
    elIcon.classList.remove("visible");
    elIcon.removeAttribute("src");
    elIconBox.className = "cz-icon-box error";
    elIconFallback.textContent = "!";
    elSkillName.textContent = message || "读取失败";
    elSkillName.className = "cz-skill-name error";
    elSkillGauge.className = "cz-gauge error";
    updateWindowVisibility();
  }

  function renderAction(actionId) {
    clearIdleHideTimer();
    uiMode = "active";
    const meta = Data.getActionMeta(actionId, currentJobId);
    if (!meta) {
      renderError(`未知技能 #${actionId}`);
      return;
    }
    elSkillName.textContent = meta.name;
    elSkillName.className = "cz-skill-name";
    elIconBox.className = "cz-icon-box";
    elIconFallback.textContent = meta.name.slice(0, 1);
    elSkillGauge.className = "cz-gauge";
    updateWindowVisibility();

    const urls = Data.getIconUrls(meta.iconId);
    if (urls.length === 0) {
      elIcon.classList.remove("visible");
      elIcon.removeAttribute("src");
      return;
    }

    // If the exact icon is already loaded in the <img>, keep it visible without re-fetching.
    const currentSrc = elIcon.getAttribute("src") || "";
    if (
      currentSrc &&
      urls.some((u) => u.url === currentSrc) &&
      elIcon.complete &&
      elIcon.naturalWidth > 0
    ) {
      elIcon.classList.add("visible");
      elIconBox.classList.add("has-image");
      return;
    }

    elIcon.classList.remove("visible");

    const token = ++iconLoadToken;
    let attempt = 0;
    let attemptTimer = null;

    function clearAttemptTimer() {
      if (attemptTimer) {
        clearTimeout(attemptTimer);
        attemptTimer = null;
      }
    }

    function tryNext() {
      clearAttemptTimer();
      if (token !== iconLoadToken) return;
      if (attempt >= urls.length) {
        elIcon.classList.remove("visible");
        elIconBox.classList.remove("has-image");
        return;
      }
      const candidate = urls[attempt++];
      elIcon.onload = () => {
        clearAttemptTimer();
        if (token !== iconLoadToken) return;
        Data.markProviderPreferred(candidate.idx);
        elIcon.classList.add("visible");
        elIconBox.classList.add("has-image");
      };
      elIcon.onerror = () => {
        clearAttemptTimer();
        if (token !== iconLoadToken) return;
        tryNext();
      };
      attemptTimer = setTimeout(() => {
        if (token !== iconLoadToken) return;
        tryNext();
      }, 2500);
      elIcon.src = candidate.url;
      if (elIcon.complete && elIcon.naturalWidth > 0) {
        clearAttemptTimer();
        Data.markProviderPreferred(candidate.idx);
        elIcon.classList.add("visible");
        elIconBox.classList.add("has-image");
      }
    }

    tryNext();
  }

  let lastTierOptionsKey = "";

  function hasValidCollectableTiers(tiers) {
    if (!tiers) return false;
    return tiers.low > 0 || tiers.mid > 0 || tiers.high > 0;
  }

  function getActiveTierOptions(isCollectable, tiers) {
    const options = [{ value: "zero", label: "0 品质" }];
    if (isCollectable && hasValidCollectableTiers(tiers)) {
      if (tiers.low > 0) options.push({ value: "tier1", label: `一档 (${tiers.low})` });
      if (tiers.mid > 0) options.push({ value: "tier2", label: `二档 (${tiers.mid})` });
      if (tiers.high > 0) options.push({ value: "tier3", label: `三档 (${tiers.high})` });
    }
    options.push({ value: "max", label: "满品质" });
    return options;
  }

  function syncQualityTierSelect(isCollectable, tiers) {
    const effectiveCollectable = Boolean(isCollectable && hasValidCollectableTiers(tiers));
    const options = getActiveTierOptions(effectiveCollectable, tiers);
    const desired = effectiveCollectable ? settings.collectableTier : settings.qualityTier;
    const validValue = options.some((o) => o.value === desired) ? desired : "max";
    const key = JSON.stringify([options, validValue]);
    if (key === lastTierOptionsKey) return;
    lastTierOptionsKey = key;

    elOptQualityTier.innerHTML = "";
    for (const opt of options) {
      const el = document.createElement("option");
      el.value = opt.value;
      el.textContent = opt.label;
      if (opt.value === validValue) el.selected = true;
      elOptQualityTier.appendChild(el);
    }
    elOptQualityTier.value = validValue;
  }

  function resolveTargetQuality(recipeInfo, isCollectable, tiers) {
    const effectiveCollectable = Boolean(isCollectable && hasValidCollectableTiers(tiers));
    const options = getActiveTierOptions(effectiveCollectable, tiers);
    const desired = effectiveCollectable ? settings.collectableTier : settings.qualityTier;
    const tier = options.some((o) => o.value === desired) ? desired : "max";
    const maxQ = recipeInfo && recipeInfo.quality > 0 ? recipeInfo.quality : 0;
    if (tier === "zero") return 0;
    if (tier === "tier1" && tiers && tiers.low > 0) return maxQ > 0 ? Math.min(maxQ, tiers.low * 10) : tiers.low * 10;
    if (tier === "tier2" && tiers && tiers.mid > 0) return maxQ > 0 ? Math.min(maxQ, tiers.mid * 10) : tiers.mid * 10;
    if (tier === "tier3" && tiers && tiers.high > 0) return maxQ > 0 ? Math.min(maxQ, tiers.high * 10) : tiers.high * 10;
    return null;
  }

  function syncLiveStatsUI() {
    if (!elLiveStatsPanel || !elLiveStatsValues) return;
    if (liveStats.ok && liveStats.craftsmanship > 0 && liveStats.control > 0) {
      elLiveStatsPanel.classList.remove("err");
      const cpVal = liveStats.maxCp || currentMaxCp;
      const lvlText = currentLevel > 0 ? ` · Lv.${currentLevel}` : "";
      elLiveStatsValues.textContent = `作业 ${liveStats.craftsmanship} / 加工 ${liveStats.control} / CP ${cpVal || "-"}${lvlText}`;
    } else {
      elLiveStatsPanel.classList.add("err");
      elLiveStatsValues.textContent = `读取失败: ${liveStats.reason || "未读取到游戏属性"}`;
    }
  }

  function syncSettingsUI() {
    elOptSpecialist.checked = Boolean(settings.useSpecialist);
    elOptStellar.checked = Boolean(settings.useStellarSteadyHand);
    elOptMiracle.checked = Boolean(settings.useMaterialMiracle);
    syncQualityTierSelect(session.isCollectable, session.collectabilityTiers);

    const prof = getProfile(currentJobId);
    elCfgManip.checked = Boolean(prof.manipulation);
    elCfgSplend.checked = Boolean(prof.splendorous_buff);

    elCfgSims.value = settings.sims;
    elCfgStellarCharges.value = settings.defaultStellarCharges;
    elCfgNative.checked = settings.native;
    elCfgServerUrl.disabled = settings.native;
    elCfgServerUrl.value = settings.serverUrl;

    const jobName = Data.JOB_NAMES[currentJobId] || `Job ${currentJobId}`;
    setBadge(elStatusJob, `职业: ${jobName}`, Data.JOB_NAMES[currentJobId] ? "ok" : "");
    syncLiveStatsUI();
  }

  function getServerBaseUrl() {
    return (settings.serverUrl || "http://127.0.0.1:8765").trim().replace(/\/+$/, "");
  }

  async function nativeCall(operation, payload, signal) {
    const ticket = await Bridge.call({ call: "craftZeroNative", operation, payload });
    if (!ticket?.id) throw new Error(ticket?.__error || "需要支持本地推理的 ACT 扩展");
    const deadline = Date.now() + 60000;
    while (Date.now() < deadline) {
      if (signal?.aborted) throw new DOMException("Cancelled", "AbortError");
      const data = await Bridge.call({ call: "craftZeroResult", id: ticket.id });
      if (!data || data.__error) throw new Error(data?.__error || "ACT 扩展未连接");
      if (!data.pending) return data;
      await new Promise(resolve => setTimeout(resolve, 30));
    }
    throw new Error("本地推理超时");
  }

  async function checkServerHealth() {
    elStatusServer.title = "";
    if (settings.native) {
      try {
        const data = await nativeCall("health", {});
        if (!settings.native) return false;
        serverOnline = data.status === "ok";
        setBadge(elStatusServer, serverOnline ? "DLL: 在线" : "DLL: 离线", serverOnline ? "ok" : "err");
        return serverOnline;
      } catch (err) {
        if (!settings.native) return false;
        serverOnline = false;
        elStatusServer.title = err.message;
        setBadge(elStatusServer, "DLL: 不可用", "err");
        return false;
      }
    }
    try {
      const controller = new AbortController();
      const t = setTimeout(() => controller.abort(), 1500);
      const resp = await fetch(`${getServerBaseUrl()}/health`, { signal: controller.signal });
      clearTimeout(t);
      if (resp.ok) {
        serverOnline = true;
        setBadge(elStatusServer, "服务: 在线", "ok");
        return true;
      }
    } catch {
      // Offline.
    }
    serverOnline = false;
    setBadge(elStatusServer, "服务: 离线", "err");
    return false;
  }

  function parseCombatantEffects(combatant) {
    const out = {};
    if (!combatant || !Array.isArray(combatant.Effects)) return out;
    for (const eff of combatant.Effects) {
      const id = Number(eff.BuffID);
      const spec = Data.STATUS_ID_TO_FIELD[id];
      if (!spec) continue;
      if (spec.type === "bool") {
        out[spec.field] = true;
      } else if (spec.type === "stack") {
        const stack = Number(eff.Stack) || 0;
        if (stack > 0) out[spec.field] = stack;
      } else if (spec.type === "seconds") {
        const timer = Number(eff.Timer) || 0;
        if (timer > 0) out[spec.field] = timer;
      }
    }
    return out;
  }

  function recordAction(actionId) {
    if (actionId === null || actionId === undefined) return;
    session.lastObservedAction = actionId;
    if (actionId === 30) session.trainedPerfectionUsed = true;
    if (actionId === 32) session.heartAndSoulUsed = true;
    if (actionId === 33) session.carefulObsUsed = Math.min(3, session.carefulObsUsed + 1);
    if (actionId === 34) session.quickInnovationUsed = true;
    if (actionId === 35) session.stellarSteadyHandUsed += 1;
    if (actionId === 37) {
      session.materialMiracleUsed = true;
      session.miracleActivatedAtMs = Date.now();
    }

    // Update combo matching craftzero-core/src/rules.rs.
    if (actionId === 37) {
      // Material Miracle keeps combo state unchanged.
    } else if (actionId === 6) {
      session.combo = 1; // BasicTouch
    } else if (actionId === 7 && session.combo === 1) {
      session.combo = 2; // StandardTouch combo
    } else if (actionId === 31) {
      session.combo = 3; // Observe
    } else {
      session.combo = 0;
    }
  }

  function resetSession() {
    adviseAbort?.abort();
    session = createEmptySession();
    syncQualityTierSelect(false, { low: 0, mid: 0, high: 0 });
  }

  function pushRecentLog(line) {
    recentLogs.push(line.slice(0, 12).join("|"));
    if (recentLogs.length > 30) {
      recentLogs.shift();
    }
  }

  function handleLogLine(ev) {
    const line = ev && ev.line;
    if (!Array.isArray(line) || line.length < 2) return;
    logLinesReceived += 1;
    const type = line[0];

    if (type === "00") {
      pushRecentLog(line);
      return;
    }

    // 21 / 22: NetworkAbility / NetworkAOEAbility.
    if (type === "21" || type === "22") {
      const sourceId = parseInt(line[2], 16) || 0;
      const sourceName = line[3] || "";
      const isMe = (primaryPlayer.id && sourceId === primaryPlayer.id) || (primaryPlayer.name && sourceName === primaryPlayer.name);
      if (!isMe) return;
      pushRecentLog(line);
      const gameActionId = parseInt(line[4], 16) || 0;
      const actionName = line[5] || "";
      const czId = Data.resolveActionId(actionName, gameActionId);
      if (czId !== null) {
        recordAction(czId);
      }
      return;
    }

    // 26: NetworkBuff (GainsEffect).
    if (type === "26") {
      const targetId = parseInt(line[7], 16) || 0;
      const targetName = line[8] || "";
      const isMe = (primaryPlayer.id && targetId === primaryPlayer.id) || (primaryPlayer.name && targetName === primaryPlayer.name);
      if (!isMe) return;
      pushRecentLog(line);
      const statusId = parseInt(line[2], 16) || 0;
      const duration = Number.parseFloat(line[4]) || 0;
      const count = Number.parseInt(line[9], 10) || 0;
      const spec = Data.STATUS_ID_TO_FIELD[statusId];
      if (!spec) return;
      if (spec.type === "bool") {
        session.logBuffs[spec.field] = true;
      } else if (spec.type === "stack") {
        session.logBuffs[spec.field] = count > 0 ? count : 1;
      } else if (spec.type === "seconds") {
        session.miracleRemainingFromLog = Math.min(45, Math.max(0, duration));
        session.miracleLogTimestampMs = Date.now();
        session.materialMiracleUsed = true;
      }
      return;
    }

    // 30: NetworkBuffRemove (LosesEffect).
    if (type === "30") {
      const targetId = parseInt(line[7], 16) || 0;
      const targetName = line[8] || "";
      const isMe = (primaryPlayer.id && targetId === primaryPlayer.id) || (primaryPlayer.name && targetName === primaryPlayer.name);
      if (!isMe) return;
      pushRecentLog(line);
      const statusId = parseInt(line[2], 16) || 0;
      const spec = Data.STATUS_ID_TO_FIELD[statusId];
      if (!spec) return;
      if (spec.type === "seconds") {
        session.miracleRemainingFromLog = 0;
        session.miracleLogTimestampMs = 0;
        session.miracleActivatedAtMs = 0;
      } else {
        delete session.logBuffs[spec.field];
      }
    }
  }

  async function lookupCollectableMeta(recipeId) {
    if (!recipeId || recipeId <= 0) return null;
    const key = String(recipeId);
    if (Object.prototype.hasOwnProperty.call(collectableCache, key)) {
      return collectableCache[key];
    }
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 1200);
    try {
      const url = `https://xivapi-v2.xivcdn.com/api/sheet/Recipe/${recipeId}?fields=ItemResult.IsCollectable,CollectableMetadataKey,CollectableMetadata`;
      const resp = await fetch(url, { signal: controller.signal });
      clearTimeout(timer);
      if (!resp.ok) return null;
      const json = await resp.json();
      const fields = json && json.fields;
      const isColl = Boolean(fields && fields.ItemResult && fields.ItemResult.fields && fields.ItemResult.fields.IsCollectable === true);
      let meta = { isCollectable: false, low: 0, mid: 0, high: 0 };
      if (isColl) {
        const mf = fields.CollectableMetadata && fields.CollectableMetadata.fields;
        const low = Number(mf && (mf.LowCollectability ?? mf.BaseCollectableRating)) || 0;
        const mid = Number(mf && (mf.MidCollectability ?? mf.MidCollectableRating)) || 0;
        const high = Number(mf && (mf.HighCollectability ?? mf.HighCollectableRating)) || 0;
        meta = {
          isCollectable: true,
          low: low > 0 ? Math.trunc(low) : 0,
          mid: mid > 0 ? Math.trunc(mid) : 0,
          high: high > 0 ? Math.trunc(high) : 0,
        };
      }
      collectableCache[key] = meta;
      saveCollectableCache();
      return meta;
    } catch {
      clearTimeout(timer);
      return null;
    }
  }

  function applyLiveStats(obj) {
    if (!obj || typeof obj !== "object") {
      return false;
    }
    const cms = Number(obj.craftsmanship) || 0;
    const ctrl = Number(obj.control) || 0;
    const mcp = Number(obj.maxCp) || 0;
    if (cms <= 0 || ctrl <= 0) {
      if (obj.ok === false) {
        liveStats.ok = false;
        liveStats.craftsmanship = 0;
        liveStats.control = 0;
        liveStats.maxCp = 0;
        liveStats.reason = obj.reason || "unavailable";
        syncLiveStatsUI();
      }
      return false;
    }
    liveStats.ok = true;
    liveStats.craftsmanship = cms;
    liveStats.control = ctrl;
    liveStats.reason = "";
    if (mcp > 0) {
      liveStats.maxCp = mcp;
      currentMaxCp = mcp;
    }
    if (obj.jobId >= 8 && obj.jobId <= 15) {
      liveStats.jobId = Number(obj.jobId);
      if (liveStats.jobId !== currentJobId) {
        currentJobId = liveStats.jobId;
        syncSettingsUI();
        return true;
      }
    }
    syncLiveStatsUI();
    return true;
  }

  function markLiveStatsError(reason) {
    liveStats.ok = false;
    liveStats.craftsmanship = 0;
    liveStats.control = 0;
    liveStats.maxCp = 0;
    liveStats.reason = reason || "unavailable";
    syncLiveStatsUI();
  }

  function buildAdvisePayload(syn, recipeInfo, cp, maxCp, mergedBuffs) {
    const prof = getProfile(currentJobId);

    const stellarInitial = settings.useStellarSteadyHand
      ? (recipeInfo.stellar_steady_hand_charges > 0
          ? recipeInfo.stellar_steady_hand_charges
          : Math.max(1, Number(settings.defaultStellarCharges) || 1))
      : 0;
    const stellarRemaining = settings.useStellarSteadyHand
      ? Math.max(0, stellarInitial - session.stellarSteadyHandUsed)
      : 0;

    let miracleRemaining = 0;
    if (mergedBuffs.material_miracle_remaining_seconds > 0) {
      miracleRemaining = mergedBuffs.material_miracle_remaining_seconds;
    } else if (session.miracleRemainingFromLog > 0 && session.miracleLogTimestampMs > 0) {
      const elapsedSec = (Date.now() - session.miracleLogTimestampMs) / 1000;
      miracleRemaining = Math.max(0, session.miracleRemainingFromLog - elapsedSec);
    } else if (session.miracleActivatedAtMs > 0) {
      const elapsedSec = (Date.now() - session.miracleActivatedAtMs) / 1000;
      miracleRemaining = Math.max(0, 45 - elapsedSec);
    }
    miracleRemaining = Math.min(45, Math.max(0, miracleRemaining));

    const miracleAvailable = settings.useMaterialMiracle && !session.materialMiracleUsed && miracleRemaining <= 0;
    const targetQuality = resolveTargetQuality(recipeInfo, session.isCollectable, session.collectabilityTiers);

    return {
      schema_version: 4,
      craft_id: session.craftId,
      state_source: "live",
      observed_action: session.lastObservedAction,
      starting_quality: syn.step === 0 ? syn.quality : 0,
      target_quality: targetQuality,
      sims: Math.min(2048, Math.max(1, Number(settings.sims) || 512)),
      recipe: {
        recipe_id: recipeInfo.recipe_id ?? null,
        is_expert: Boolean(recipeInfo.is_expert),
        is_cosmic: Boolean(recipeInfo.is_cosmic),
        job_level: recipeInfo.job_level || 100,
        rlvl: recipeInfo.rlvl ?? null,
        conditions_flag: recipeInfo.conditions_flag ?? 15,
        durability: recipeInfo.durability,
        quality: recipeInfo.quality,
        progress: recipeInfo.progress,
        quality_modifier: recipeInfo.quality_modifier,
        quality_divider: recipeInfo.quality_divider,
        progress_modifier: recipeInfo.progress_modifier,
        progress_divider: recipeInfo.progress_divider,
        stellar_steady_hand_charges: stellarInitial,
      },
      stats: {
        craftsmanship: liveStats.craftsmanship,
        control: liveStats.control,
        cp: maxCp,
        level: Math.max(1, Number(currentLevel) || 100),
        manipulation: Boolean(prof.manipulation),
        splendorous_buff: Boolean(prof.splendorous_buff),
        specialist: Boolean(settings.useSpecialist),
      },
      state: {
        step: syn.step,
        progress: syn.progress,
        quality: syn.quality,
        durability: syn.durability,
        cp: Math.max(0, Number(cp) || 0),
        condition: syn.condition,
        inner_quiet: Number(mergedBuffs.inner_quiet) || 0,
        muscle_memory: Number(mergedBuffs.muscle_memory) || 0,
        waste_not: Number(mergedBuffs.waste_not) || 0,
        veneration: Number(mergedBuffs.veneration) || 0,
        innovation: Number(mergedBuffs.innovation) || 0,
        great_strides: Number(mergedBuffs.great_strides) || 0,
        manipulation: Number(mergedBuffs.manipulation) || 0,
        final_appraisal: Number(mergedBuffs.final_appraisal) || 0,
        stellar_steady_hand: Number(mergedBuffs.stellar_steady_hand) || 0,
        trained_perfection_active: Boolean(mergedBuffs.trained_perfection_active),
        trained_perfection_used: Boolean(session.trainedPerfectionUsed),
        heart_and_soul_active: Boolean(mergedBuffs.heart_and_soul_active),
        heart_and_soul_used: Boolean(session.heartAndSoulUsed),
        quick_innovation_used: Boolean(session.quickInnovationUsed),
        careful_obs_used: Number(session.carefulObsUsed) || 0,
        stellar_steady_hand_charges: stellarRemaining,
        expedience_active: Boolean(mergedBuffs.expedience_active),
        combo: Number(session.combo) || 0,
        material_miracle_available: miracleAvailable,
        material_miracle_remaining_seconds: miracleAvailable ? 0.0 : miracleRemaining,
      },
    };
  }

  async function requestAdvise(payload) {
    if (adviseAbort) {
      adviseAbort.abort();
    }
    adviseAbort = new AbortController();
    const signal = adviseAbort.signal;

    try {
      let data;
      if (settings.native) {
        data = await nativeCall("advise", payload, signal);
      } else {
        const resp = await fetch(`${getServerBaseUrl()}/advise`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(payload),
          signal,
        });
        if (!resp.ok) {
          serverOnline = resp.status < 500;
          setBadge(elStatusServer, `服务: HTTP ${resp.status}`, "err");
          renderError(`请求错误 ${resp.status}`);
          return;
        }
        data = await resp.json();
      }
      if (signal.aborted) return;
      serverOnline = true;
      setBadge(elStatusServer, `${settings.native ? "DLL" : "服务"}: ${Math.round(data.elapsed_ms || 0)}ms`, "ok");

      if (data.terminal || data.action === null || data.action === undefined) {
        renderDone(Boolean(data.can_finish));
      } else {
        renderAction(Number(data.action));
      }
    } catch (err) {
      if (signal.aborted || err?.name === "AbortError") return;
      serverOnline = false;
      setBadge(elStatusServer, "服务: 离线", "err");
      if (settings.native) {
        setBadge(elStatusServer, "DLL: 错误", "err");
        elStatusServer.title = err.message;
      }
      renderError(settings.native ? "本地推理失败" : "服务未连接");
    }
  }

  function updateDebugView(syn, cp, maxCp) {
    const parts = [];
    if (syn) {
      const rid = session.matchedRecipe ? `#${session.matchedRecipe.recipe_id}` : "未匹配";
      const tq = resolveTargetQuality(session.matchedRecipe, session.isCollectable, session.collectabilityTiers);
      const tqText = tq === null ? "满品质" : String(tq);
      const typeText = session.isCollectable && hasValidCollectableTiers(session.collectabilityTiers)
        ? `收藏品 (${session.collectabilityTiers.low}/${session.collectabilityTiers.mid}/${session.collectabilityTiers.high})`
        : "普通配方";
      parts.push(`配方: ${syn.itemName || "-"} (${rid}) | ${typeText}`);
      parts.push(`目标品质: ${tqText}`);
      parts.push(`步数: ${syn.uiStep} (step=${syn.step}) | 球色: ${syn.condition}`);
      parts.push(`进展: ${syn.progress}/${syn.maxProgress} | 品质: ${syn.quality}/${syn.maxQuality}`);
      parts.push(`耐久: ${syn.durability}/${syn.maxDurability} | CP: ${cp}/${maxCp}`);
    } else {
      parts.push("尚未检测到制作窗口");
    }
    elDebugSummary.textContent = parts.join("\n");
  }

  function copyTextFallback(text) {
    try {
      const ta = document.createElement("textarea");
      ta.value = text;
      ta.style.position = "fixed";
      ta.style.left = "-9999px";
      ta.style.top = "0";
      document.body.appendChild(ta);
      ta.focus();
      ta.select();
      const ok = document.execCommand("copy");
      document.body.removeChild(ta);
      return ok;
    } catch {
      return false;
    }
  }

  async function runProbe() {
    const diag = Bridge.getDiagnostics();
    const report = {
      time: new Date().toISOString(),
      bridge: diag,
      version: null,
      language: null,
      primaryPlayer,
      liveStats: Object.assign({}, liveStats),
      logLinesReceived,
      combatant: null,
      craftZeroExtension: null,
      recentLogs: recentLogs.slice(),
    };

    const summaryLines = [];
    if (!diag.available) {
      if (!diag.hasOverlayPluginApi && !diag.wsUrl) {
        summaryLines.push("未检测到 OverlayPluginApi（请在 ACT OverlayPlugin 中加载，或附加 ?OVERLAY_WS=...）");
      } else if (diag.hasOverlayPluginApi && !diag.apiReady) {
        summaryLines.push("已检测到 OverlayPluginApi，但 ready=false，正在等待初始化...");
      } else {
        summaryLines.push(`OverlayBridge 未就绪 (mode=${diag.mode})`);
      }
      lastProbeJson = JSON.stringify(report, null, 2);
      elDebugSummary.textContent = summaryLines.join("\n");
      console.log("[CraftZero Probe]", report);
      return;
    }

    elDebugSummary.textContent = "正在探测 OverlayPlugin 与 CraftZeroExtension...";
    const [verResp, langResp, extState] = await Promise.all([
      Bridge.call({ call: "getVersion" }, 1500),
      Bridge.call({ call: "getLanguage" }, 1500),
      Bridge.call({ call: "getCraftZeroState" }, 1500),
    ]);
    report.version = verResp;
    report.language = langResp;
    report.craftZeroExtension = extState;

    const combQuery = primaryPlayer.id
      ? { call: "getCombatants", ids: [primaryPlayer.id] }
      : primaryPlayer.name
        ? { call: "getCombatants", names: [primaryPlayer.name] }
        : { call: "getCombatants" };
    const combResp = await Bridge.call(combQuery, 1500);
    const combList = combResp && Array.isArray(combResp.combatants) ? combResp.combatants : [];
    const me = combList[0] || null;
    if (me) {
      report.combatant = {
        ID: me.ID,
        Name: me.Name,
        Job: me.Job,
        Level: me.Level,
        CurrentCP: me.CurrentCP,
        MaxCP: me.MaxCP,
        Effects: Array.isArray(me.Effects)
          ? me.Effects.map((e) => ({ BuffID: e.BuffID, Stack: e.Stack, Timer: e.Timer }))
          : [],
      };
    }

    if (extState && extState.loaded) {
      if (extState.craftingStats && extState.craftingStats.ok) {
        applyLiveStats(extState.craftingStats);
      } else {
        const reason = extState.craftingStats && extState.craftingStats.reason ? extState.craftingStats.reason : "unavailable";
        markLiveStatsError(reason);
      }
      summaryLines.push(
        `CraftZeroExtension: 已加载 | 订阅=${extState.subscribed} | 已捕包=${extState.packetCount}` +
        (extState.lastOpcode ? ` | opcode=0x${Number(extState.lastOpcode).toString(16).toUpperCase()}` : "")
      );
      if (extState.craftingStats && extState.craftingStats.ok) {
        const cs = extState.craftingStats;
        summaryLines.push(`实时三围: 作业 ${cs.craftsmanship} / 加工 ${cs.control} / CP ${cs.maxCp}`);
      } else {
        const reason = extState.craftingStats && extState.craftingStats.reason ? extState.craftingStats.reason : "unavailable";
        summaryLines.push(`实时三围读取失败: ${reason}`);
      }
      if (extState.lastEvent) {
        const le = extState.lastEvent;
        summaryLines.push(`最近事件: ${le.kind} recipe=${le.recipeId} step=${le.step} P=${le.progress} Q=${le.quality} D=${le.durability}`);
      } else {
        summaryLines.push("暂未捕获制作包");
      }
    } else {
      markLiveStatsError("CraftZeroExtension 未加载");
      summaryLines.push("CraftZeroExtension: 未加载（请将 CraftZeroExtension.dll 加入 ACT 插件列表并启用）");
    }

    if (verResp && verResp.version) {
      summaryLines.push(`OverlayPlugin: ${verResp.version}${langResp && langResp.region ? ` | ${langResp.region}` : ""}`);
    }
    summaryLines.push(`LogLine: ${logLinesReceived} | 缓存日志: ${recentLogs.length}`);

    report.liveStats = Object.assign({}, liveStats);
    elDebugSummary.textContent = summaryLines.join("\n");
    try {
      lastProbeJson = JSON.stringify(report, null, 2);
      console.log("[CraftZero Probe]", report);
    } catch {
      lastProbeJson = String(report);
      console.log("[CraftZero Probe]", report);
    }
  }

  async function probeAndCopyDebug() {
    if (elBtnCopyDebug) {
      elBtnCopyDebug.disabled = true;
      elBtnCopyDebug.textContent = "探测中...";
    }
    try {
      await runProbe();
      if (!lastProbeJson) return;
      let copied = false;
      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        try {
          await navigator.clipboard.writeText(lastProbeJson);
          copied = true;
        } catch {
          copied = copyTextFallback(lastProbeJson);
        }
      } else {
        copied = copyTextFallback(lastProbeJson);
      }
      if (elBtnCopyDebug) {
        elBtnCopyDebug.textContent = copied ? "已复制Debug信息" : "复制失败(见Console)";
        setTimeout(() => {
          elBtnCopyDebug.textContent = "复制Debug信息";
        }, 1600);
      }
    } finally {
      if (elBtnCopyDebug) {
        elBtnCopyDebug.disabled = false;
      }
    }
  }

  async function pollOnce() {
    if (pollingBusy) return;
    pollingBusy = true;

    const diag = Bridge.getDiagnostics();
    const avail = diag.available;
    updateWindowVisibility();
    setBadge(
      elStatusAct,
      avail
        ? `ACT: ${diag.mode.toUpperCase()}`
        : diag.hasOverlayPluginApi
          ? "ACT: 等待就绪"
          : "ACT: 等待连接",
      avail ? "ok" : "warn"
    );

    if (!avail) {
      markLiveStatsError(diag.hasOverlayPluginApi ? "ACT 初始化中" : "未连接到 ACT");
      pollingBusy = false;
      scheduleNextPoll(800);
      return;
    }

    try {
      const [extState] = await Promise.all([
        Bridge.call({ call: "getCraftZeroState" }, 1500),
        fetchPrimaryCombatant(),
      ]);
      if (extState && extState.loaded) {
        setBadge(elStatusAct, `ACT: ${diag.mode.toUpperCase()}`, "ok");
        if (extState.craftingStats && extState.craftingStats.ok) {
          applyLiveStats(extState.craftingStats);
        } else {
          const reason = extState.craftingStats && extState.craftingStats.reason ? extState.craftingStats.reason : "unavailable";
          markLiveStatsError(reason);
        }
      } else {
        setBadge(elStatusAct, "ACT: 缺扩展", "warn");
        markLiveStatsError("CraftZeroExtension 未加载");
      }
    } catch (err) {
      console.error("[CraftZeroOverlay] poll error:", err);
      markLiveStatsError("读取异常");
    } finally {
      pollingBusy = false;
      scheduleNextPoll(3000);
    }
  }

  function scheduleNextPoll(delayMs) {
    if (pollTimer) clearTimeout(pollTimer);
    pollTimer = setTimeout(() => pollOnce(), delayMs);
  }

  async function fetchPrimaryCombatant() {
    const query = primaryPlayer.id
      ? { call: "getCombatants", ids: [primaryPlayer.id] }
      : primaryPlayer.name
        ? { call: "getCombatants", names: [primaryPlayer.name] }
        : { call: "getCombatants" };
    const combResp = await Bridge.call(query, 1500);
    const combList = combResp && Array.isArray(combResp.combatants) ? combResp.combatants : [];
    const me = combList[0] || null;
    if (me) {
      if (!primaryPlayer.id && me.ID) primaryPlayer.id = Number(me.ID) || 0;
      if (!primaryPlayer.name && me.Name) primaryPlayer.name = String(me.Name);
      if (me.Job >= 8 && me.Job <= 15 && me.Job !== currentJobId) {
        currentJobId = me.Job;
        syncSettingsUI();
      }
      if (me.Level > 0) currentLevel = me.Level;
      if (me.MaxCP > 0) currentMaxCp = me.MaxCP;
      syncLiveStatsUI();
    }
    return me;
  }

  async function lookupRecipeById(recipeId) {
    if (!recipeId || recipeId <= 0) return null;
    try {
      const levelParam = currentLevel > 0 ? currentLevel : 100;
      if (settings.native) {
        const data = await nativeCall("lookup", { recipe_id: Number(recipeId), level: Number(levelParam) });
        return data.matches?.[0] || null;
      }
      const resp = await fetch(`${getServerBaseUrl()}/recipes/lookup?recipe_id=${recipeId}&level=${levelParam}`);
      if (!resp.ok) return null;
      const data = await resp.json();
      if (data.matches && data.matches.length > 0) return data.matches[0];
    } catch {
      // Ignore.
    }
    return null;
  }

  async function adviseFromExtension() {
    if (!session.active || !session.matchedRecipe || !session.extState) return;
    const recipeInfo = session.matchedRecipe;
    const es = session.extState;

    if (es.progress >= recipeInfo.progress) {
      renderDone(true);
      return;
    }
    if (es.durability <= 0) {
      renderDone(false);
      return;
    }

    const me = await fetchPrimaryCombatant();
    if (!liveStats.ok || liveStats.craftsmanship <= 0 || liveStats.control <= 0) {
      const statsResp = await Bridge.call({ call: "getCraftZeroStats" }, 1000);
      if (statsResp && statsResp.ok) {
        applyLiveStats(statsResp);
      } else {
        const reason = statsResp && statsResp.reason ? statsResp.reason : "无法读取游戏内存";
        markLiveStatsError(reason);
      }
    }

    if (!liveStats.ok || liveStats.craftsmanship <= 0 || liveStats.control <= 0) {
      renderError("无法读取游戏属性");
      elDebugSummary.textContent = `属性读取失败: ${liveStats.reason || "作业精度/加工精度不可用"}`;
      return;
    }

    const maxCp = (me && me.MaxCP > 0 ? me.MaxCP : 0) || liveStats.maxCp || currentMaxCp;
    if (maxCp <= 0) {
      renderError("无法读取制作力(CP)");
      elDebugSummary.textContent = "属性读取失败: MaxCP 不可用";
      return;
    }

    const cp = me && typeof me.CurrentCP === "number" ? me.CurrentCP : maxCp;
    const mergedBuffs = me && Array.isArray(me.Effects)
      ? parseCombatantEffects(me)
      : Object.assign({}, session.logBuffs);

    const syn = {
      itemName: `#${recipeInfo.recipe_id}`,
      conditionText: "",
      condition: es.condition,
      uiStep: es.step + 1,
      step: es.step,
      progress: es.progress,
      maxProgress: recipeInfo.progress,
      quality: es.quality,
      maxQuality: recipeInfo.quality,
      durability: es.durability,
      maxDurability: recipeInfo.durability,
      effects: {},
    };

    const payload = buildAdvisePayload(syn, recipeInfo, cp, maxCp, mergedBuffs);
    if (!elDrawer.classList.contains("hidden")) {
      updateDebugView(syn, cp, maxCp);
    }
    await requestAdvise(payload);
  }

  async function handleCraftExtensionEvent(ev) {
    const d = (ev && ev.detail) ? ev.detail : ev;
    if (!d || typeof d !== "object" || !d.kind) return;

    if (d.kind === "start") {
      clearIdleHideTimer();
      const rid = Number(d.recipeId) || 0;
      resetSession();
      applyLiveStats(d);
      session.active = true;
      session.source = "extension";
      session.recipeId = rid;
      session.startingQuality = Number(d.startingQuality) || 0;
      uiMode = "active";
      updateWindowVisibility();

      if (rid <= 0) {
        renderError("未读取配方ID");
        return;
      }

      const activeSession = session;
      activeSession.matchedRecipe = await lookupRecipeById(rid);
      if (session !== activeSession) return;
      if (!session.matchedRecipe) {
        renderError(`未匹配配方 #${rid}`);
        return;
      }

      session.extState = {
        step: 0,
        progress: 0,
        quality: session.startingQuality,
        durability: session.matchedRecipe.durability,
        condition: 0,
      };

      const craftIdSnapshot = session.craftId;
      adviseFromExtension();

      lookupCollectableMeta(rid).then((meta) => {
        if (session.craftId !== craftIdSnapshot || !session.active) return;
        session.collectableMetaRecipeId = rid;
        session.collectableMeta = meta;
        const prevTq = resolveTargetQuality(session.matchedRecipe, session.isCollectable, session.collectabilityTiers);
        if (meta && meta.isCollectable) {
          session.isCollectable = true;
          session.collectabilityTiers = { low: meta.low, mid: meta.mid, high: meta.high };
        } else {
          session.isCollectable = false;
          session.collectabilityTiers = { low: 0, mid: 0, high: 0 };
        }
        syncQualityTierSelect(session.isCollectable, session.collectabilityTiers);
        const nextTq = resolveTargetQuality(session.matchedRecipe, session.isCollectable, session.collectabilityTiers);
        if (nextTq !== prevTq) {
          triggerRecompute();
        }
      });
      return;
    }

    if (d.kind === "step") {
      clearIdleHideTimer();
      if (!session.matchedRecipe) {
        const activeSession = session;
        let fallbackRid = 0;
        const extState = await Bridge.call({ call: "getCraftZeroState" }, 1000);
        if (extState && Array.isArray(extState.recentEvents)) {
          for (let i = extState.recentEvents.length - 1; i >= 0; i--) {
            const evItem = extState.recentEvents[i];
            if (evItem && evItem.kind === "start" && evItem.recipeId > 0) {
              fallbackRid = Number(evItem.recipeId);
              break;
            }
          }
        }
        if (session !== activeSession) return;
        if (fallbackRid > 0) {
          session.source = "extension";
          session.active = true;
          session.recipeId = fallbackRid;
          activeSession.matchedRecipe = await lookupRecipeById(fallbackRid);
          if (session !== activeSession) return;
        }
      }
      if (!session.matchedRecipe) return;

      session.active = true;
      session.source = "extension";
      uiMode = "active";
      updateWindowVisibility();
      applyLiveStats(d);

      if (d.actionId > 0) {
        const czId = Data.resolveActionId("", Number(d.actionId));
        if (czId !== null) {
          recordAction(czId);
        }
      }

      session.extState = {
        step: Math.max(0, (Number(d.step) || 1) - 1),
        progress: Math.max(0, Number(d.progress) || 0),
        quality: Math.max(0, Number(d.quality) || 0),
        durability: Number(d.durability) || 0,
        condition: Math.max(0, Math.min(10, Number(d.condition) || 0)),
      };

      setTimeout(() => {
        adviseFromExtension();
      }, 60);
      return;
    }

    if (d.kind === "end" || d.kind === "cancel") {
      const completed = Boolean(
        d.kind === "end" &&
        session.matchedRecipe &&
        session.extState &&
        session.extState.progress >= session.matchedRecipe.progress
      );
      resetSession();
      if (completed) {
        renderDone(true);
        idleHideTimer = setTimeout(() => {
          idleHideTimer = null;
          if (!session.active) {
            renderIdle("等待制作");
          }
        }, 1500);
      } else {
        renderIdle("等待制作");
      }
    }
  }

  function triggerRecompute() {
    if (session.source === "extension" && session.active && session.matchedRecipe && session.extState) {
      adviseFromExtension();
    }
  }

  function bindEvents() {
    elBtnSettings.addEventListener("click", () => {
      const hidden = elDrawer.classList.toggle("hidden");
      elBtnSettings.classList.toggle("active", !hidden);
      elRoot.classList.toggle("drawer-open", !hidden);
      updateWindowVisibility();
      if (!hidden) checkServerHealth();
    });

    elOptSpecialist.addEventListener("change", () => {
      settings.useSpecialist = elOptSpecialist.checked;
      saveSettings();
      triggerRecompute();
    });

    elOptStellar.addEventListener("change", () => {
      settings.useStellarSteadyHand = elOptStellar.checked;
      saveSettings();
      triggerRecompute();
    });

    elOptMiracle.addEventListener("change", () => {
      settings.useMaterialMiracle = elOptMiracle.checked;
      saveSettings();
      triggerRecompute();
    });

    elOptQualityTier.addEventListener("change", () => {
      const val = elOptQualityTier.value;
      if (session.isCollectable && hasValidCollectableTiers(session.collectabilityTiers)) {
        settings.collectableTier = val;
      } else {
        settings.qualityTier = val === "zero" ? "zero" : "max";
      }
      saveSettings();
      triggerRecompute();
    });

    elCfgManip.addEventListener("change", () => {
      setProfileField(currentJobId, "manipulation", elCfgManip.checked);
      triggerRecompute();
    });
    elCfgSplend.addEventListener("change", () => {
      setProfileField(currentJobId, "splendorous_buff", elCfgSplend.checked);
      triggerRecompute();
    });
    elCfgSims.addEventListener("change", () => {
      settings.sims = Math.min(2048, Math.max(1, Number(elCfgSims.value) || 512));
      saveSettings();
    });
    elCfgStellarCharges.addEventListener("change", () => {
      settings.defaultStellarCharges = Math.min(4, Math.max(1, Number(elCfgStellarCharges.value) || 1));
      saveSettings();
      triggerRecompute();
    });
    elCfgNative.addEventListener("change", () => {
      adviseAbort?.abort();
      settings.native = elCfgNative.checked;
      elCfgServerUrl.disabled = settings.native;
      saveSettings();
      checkServerHealth();
      triggerRecompute();
    });
    elCfgServerUrl.addEventListener("change", () => {
      settings.serverUrl = elCfgServerUrl.value.trim() || "http://127.0.0.1:8765";
      saveSettings();
      checkServerHealth();
    });

    if (elBtnCopyDebug) {
      elBtnCopyDebug.addEventListener("click", () => {
        probeAndCopyDebug();
      });
    }

    // ACT OverlayPlugin lock state.
    document.addEventListener("onOverlayStateUpdate", (e) => {
      overlayLocked = Boolean(e.detail && e.detail.isLocked);
      document.body.classList.toggle("locked", overlayLocked);
      updateWindowVisibility();
    });

    Bridge.addListener("ChangePrimaryPlayer", (ev) => {
      if (ev.charID) primaryPlayer.id = Number(ev.charID) || 0;
      if (ev.charName) primaryPlayer.name = String(ev.charName);
    });

    Bridge.addListener("LogLine", handleLogLine);
    Bridge.addListener("onCraftZeroEvent", handleCraftExtensionEvent);
  }

  function init() {
    syncSettingsUI();
    renderIdle("等待制作");
    bindEvents();
    Bridge.start();
    checkServerHealth();
    scheduleNextPoll(300);
  }

  init();
})();
