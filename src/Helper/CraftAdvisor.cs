using CraftZeroExtension.Events;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace CraftZeroExtension.Helper
{
    internal enum HelperMode { Idle, Active, Done, Error }

    internal sealed class TierOption
    {
        public string Value;
        public string Label;
    }

    // Tracks the live craft from packets, log lines and player state, and asks CraftZero for the
    // next action. Every member runs on the UI thread; callers marshal events before calling in.
    internal sealed class CraftAdvisor
    {
        private sealed class Session
        {
            public string CraftId = $"cz-{DateTime.UtcNow.Ticks}-{Guid.NewGuid().ToString("N").Substring(0, 6)}";
            public bool Active;
            public int RecipeId;
            public int StartingQuality;
            public BoardState Board;
            public JObject Recipe;
            public bool IsCollectable;
            public CollectableMeta Tiers = new CollectableMeta();
            public int? LastObservedAction;
            public int Combo;
            public bool TrainedPerfectionUsed;
            public bool HeartAndSoulUsed;
            public bool QuickInnovationUsed;
            public int CarefulObsUsed;
            public int StellarSteadyHandUsed;
            public bool MaterialMiracleUsed;
            public DateTime? MiracleActivatedAt;
            public double MiracleRemainingFromLog;
            public DateTime? MiracleLogAt;
            public readonly Dictionary<string, int> LogBuffs = new Dictionary<string, int>();
        }

        private sealed class BoardState
        {
            public int Step;
            public int Progress;
            public int Quality;
            public int Durability;
            public int Condition;
        }

        private readonly CraftEvents _events;
        private readonly NativeInference _native;
        private readonly WebAssets _web;
        private readonly List<string> _recentLogs = new List<string>();
        private Session _session = new Session();
        private uint _playerId;
        private string _playerName = "";
        private PlayerSnapshot _lastPlayer;
        private int _adviseGeneration;
        private int _idleGeneration;
        private long _logLinesReceived;
        private JObject _lastPayload;
        private JObject _lastResponse;

        public HelperSettings Settings { get; }

        // View state.
        public HelperMode Mode { get; private set; } = HelperMode.Idle;
        public string Message { get; private set; } = "等待制作";
        public int? ActionId { get; private set; }
        public double ElapsedMs { get; private set; }
        public double? PSuccess { get; private set; }
        public double? RemSteps { get; private set; }
        public string DecisionSource { get; private set; }
        public bool Solving { get; private set; }
        public int JobId { get; private set; } = 8;
        public int Level { get; private set; }
        public int MaxCp { get; private set; }
        public int CurrentCp { get; private set; }
        public string EngineStatus { get; private set; } = "DLL: 检测中";
        public bool? EngineOk { get; private set; }
        public string EngineDetail { get; private set; } = "";
        public string DebugSummary { get; private set; } = "尚未检测到制作窗口";
        public IReadOnlyList<TierOption> TierOptions { get; private set; } = new TierOption[0];
        public string SelectedTier { get; private set; } = "max";

        public bool StatsOk { get; private set; }
        public int Craftsmanship { get; private set; }
        public int Control { get; private set; }
        public string StatsReason { get; private set; } = "等待游戏数据";

        public bool HasBoard => _session.Board != null && _session.Recipe != null;
        public int Progress => _session.Board?.Progress ?? 0;
        public int Quality => _session.Board?.Quality ?? 0;
        public int Durability => _session.Board?.Durability ?? 0;
        public int Step => _session.Board?.Step ?? 0;
        public int MaxProgress => RecipeInt("progress");
        public int MaxQuality => RecipeInt("quality");
        public int MaxDurability => RecipeInt("durability");
        public bool GameConnected => _events.Subscribed;

        public event Action Changed;

        public CraftAdvisor(CraftEvents events, NativeInference native, WebAssets web, HelperSettings settings)
        {
            _events = events;
            _native = native;
            _web = web;
            Settings = settings;
            SyncTierOptions();
        }

        private int RecipeInt(string name) => (int?)_session.Recipe?[name] ?? 0;

        private void Notify() => Changed?.Invoke();

        // ---- Rendering state --------------------------------------------------------------

        private void RenderIdle(string message = "等待制作")
        {
            Mode = HelperMode.Idle;
            Message = message;
            ActionId = null;
            PSuccess = RemSteps = null;
            Solving = false;
            Notify();
        }

        private void RenderDone(bool canFinish)
        {
            Mode = HelperMode.Done;
            Message = canFinish ? "制作完成" : "已结束";
            ActionId = null;
            Solving = false;
            Notify();
        }

        private void RenderError(string message)
        {
            Mode = HelperMode.Error;
            Message = message;
            ActionId = null;
            Solving = false;
            Notify();
        }

        private void RenderAction(int actionId)
        {
            if (!ActionCatalog.IsValid(actionId))
            {
                RenderError($"未知技能 #{actionId}");
                return;
            }
            Mode = HelperMode.Active;
            ActionId = actionId;
            Message = ActionCatalog.Name(actionId);
            Solving = false;
            Notify();
        }

        // ---- Target quality ---------------------------------------------------------------

        private static bool HasTiers(CollectableMeta t) => t != null && (t.Low > 0 || t.Mid > 0 || t.High > 0);

        private bool EffectiveCollectable => _session.IsCollectable && HasTiers(_session.Tiers);

        private static List<TierOption> BuildTierOptions(bool collectable, CollectableMeta tiers)
        {
            var options = new List<TierOption> { new TierOption { Value = "zero", Label = "0 品质" } };
            if (collectable && HasTiers(tiers))
            {
                if (tiers.Low > 0) options.Add(new TierOption { Value = "tier1", Label = $"一档 ({tiers.Low})" });
                if (tiers.Mid > 0) options.Add(new TierOption { Value = "tier2", Label = $"二档 ({tiers.Mid})" });
                if (tiers.High > 0) options.Add(new TierOption { Value = "tier3", Label = $"三档 ({tiers.High})" });
            }
            options.Add(new TierOption { Value = "max", Label = "满品质" });
            return options;
        }

        private void SyncTierOptions()
        {
            var options = BuildTierOptions(EffectiveCollectable, _session.Tiers);
            var desired = EffectiveCollectable ? Settings.CollectableTier : Settings.QualityTier;
            TierOptions = options;
            SelectedTier = options.Any(o => o.Value == desired) ? desired : "max";
        }

        // Null means full quality.
        private int? ResolveTargetQuality()
        {
            var tier = SelectedTier;
            var t = _session.Tiers;
            int maxQ = Math.Max(0, RecipeInt("quality"));
            int Cap(int v) => maxQ > 0 ? Math.Min(maxQ, v * 10) : v * 10;
            if (tier == "zero") return 0;
            if (tier == "tier1" && t.Low > 0) return Cap(t.Low);
            if (tier == "tier2" && t.Mid > 0) return Cap(t.Mid);
            if (tier == "tier3" && t.High > 0) return Cap(t.High);
            return null;
        }

        public void SetTier(string value)
        {
            if (EffectiveCollectable) Settings.CollectableTier = value;
            else Settings.QualityTier = value == "zero" ? "zero" : "max";
            Settings.Save();
            SyncTierOptions();
            Notify();
            Recompute();
        }

        // ---- Settings ---------------------------------------------------------------------

        public JobProfile Profile => Settings.GetProfile(JobId);

        public void ChangeSetting(Action<HelperSettings> change, bool recompute = true)
        {
            change(Settings);
            Settings.Save();
            if (recompute) Recompute();
        }

        public void ChangeProfile(Action<JobProfile> change)
        {
            Settings.SetProfile(JobId, change);
            Recompute();
        }

        // Re-solve the current board, e.g. after an option changed.
        public void Recompute()
        {
            if (_session.Active && _session.Recipe != null && _session.Board != null)
            {
                _ = AdviseAsync();
            }
        }

        // ---- Engine and player state ------------------------------------------------------

        public async Task CheckHealthAsync()
        {
            try
            {
                var data = await _native.RunAsync("health", new JObject());
                EngineOk = (string)data["status"] == "ok";
                EngineDetail = (string)data["model"] ?? "";
                EngineStatus = EngineOk == true ? "DLL: 在线" : "DLL: 恢复中";
            }
            catch (Exception ex)
            {
                EngineOk = false;
                EngineDetail = ex.GetBaseException().Message;
                EngineStatus = "DLL: 不可用";
            }
            Notify();
        }

        // Periodic refresh while idle so the stats panel stays current.
        public void Poll()
        {
            RefreshPlayer();
            RefreshStats();
            Notify();
        }

        private PlayerSnapshot RefreshPlayer()
        {
            var me = _events.GetPrimaryPlayer();
            if (me == null) return null;
            _lastPlayer = me;
            _playerId = me.Id;
            if (!string.IsNullOrEmpty(me.Name)) _playerName = me.Name;
            if (me.Job >= 8 && me.Job <= 15) JobId = me.Job;
            if (me.Level > 0) Level = me.Level;
            if (me.MaxCp > 0) MaxCp = me.MaxCp;
            CurrentCp = me.CurrentCp;
            return me;
        }

        private void RefreshStats()
        {
            var stats = _events.GetStatsSnapshot();
            if ((bool?)stats["ok"] == true) ApplyLiveStats((int?)stats["craftsmanship"] ?? 0, (int?)stats["control"] ?? 0, (int?)stats["maxCp"] ?? 0, (int?)stats["jobId"] ?? 0);
            else MarkStatsError((string)stats["reason"] ?? "unavailable");
        }

        private bool ApplyLiveStats(int craftsmanship, int control, int maxCp, int jobId)
        {
            if (craftsmanship <= 0 || control <= 0) return false;
            StatsOk = true;
            Craftsmanship = craftsmanship;
            Control = control;
            StatsReason = "";
            if (maxCp > 0) MaxCp = maxCp;
            if (jobId >= 8 && jobId <= 15) JobId = jobId;
            return true;
        }

        private void MarkStatsError(string reason)
        {
            StatsOk = false;
            Craftsmanship = Control = 0;
            StatsReason = string.IsNullOrEmpty(reason) ? "unavailable" : reason;
        }

        public string StatsText
        {
            get
            {
                if (StatsOk && Craftsmanship > 0 && Control > 0)
                {
                    var lvl = Level > 0 ? $" · Lv.{Level}" : "";
                    return $"作业 {Craftsmanship} / 加工 {Control} / CP {(MaxCp > 0 ? MaxCp.ToString() : "-")}{lvl}";
                }
                return $"读取失败: {(string.IsNullOrEmpty(StatsReason) ? "未读取到游戏属性" : StatsReason)}";
            }
        }

        // ---- Action tracking --------------------------------------------------------------

        private void RecordAction(int actionId)
        {
            var s = _session;
            s.LastObservedAction = actionId;
            if (actionId == 30) s.TrainedPerfectionUsed = true;
            if (actionId == 32) s.HeartAndSoulUsed = true;
            if (actionId == 33) s.CarefulObsUsed = Math.Min(3, s.CarefulObsUsed + 1);
            if (actionId == 34) s.QuickInnovationUsed = true;
            if (actionId == 35) s.StellarSteadyHandUsed += 1;
            if (actionId == 37)
            {
                s.MaterialMiracleUsed = true;
                s.MiracleActivatedAt = DateTime.UtcNow;
            }

            // Combo rules match craftzero-core/src/rules.rs. Material Miracle keeps the combo.
            if (actionId == 37) { }
            else if (actionId == 6) s.Combo = 1;                    // BasicTouch
            else if (actionId == 7 && s.Combo == 1) s.Combo = 2;    // StandardTouch combo
            else if (actionId == 31) s.Combo = 3;                   // Observe
            else s.Combo = 0;
        }

        private void ResetSession()
        {
            _adviseGeneration++;
            _session = new Session();
            SyncTierOptions();
        }

        private bool IsMe(string idHex, string name)
        {
            uint.TryParse(idHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id);
            return (_playerId != 0 && id == _playerId) || (!string.IsNullOrEmpty(_playerName) && name == _playerName);
        }

        private void PushRecentLog(string[] line)
        {
            _recentLogs.Add(string.Join("|", line.Take(12)));
            if (_recentLogs.Count > 30) _recentLogs.RemoveAt(0);
        }

        private static int Hex(string s) =>
            int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : 0;

        public void OnLogLine(string[] line)
        {
            if (line == null || line.Length < 2) return;
            _logLinesReceived++;
            var type = line[0];

            // 21 / 22: NetworkAbility / NetworkAOEAbility.
            if ((type == "21" || type == "22") && line.Length > 5)
            {
                if (!IsMe(line[2], line[3])) return;
                PushRecentLog(line);
                var czId = ActionCatalog.Resolve(line[5], Hex(line[4]));
                if (czId.HasValue) RecordAction(czId.Value);
                return;
            }

            // 26: NetworkBuff (GainsEffect).
            if (type == "26" && line.Length > 9)
            {
                if (!IsMe(line[7], line[8])) return;
                PushRecentLog(line);
                if (!ActionCatalog.StatusFields.TryGetValue(Hex(line[2]), out var spec)) return;
                double.TryParse(line[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var duration);
                // The stack count is written as hex, e.g. "0A" for 10 stacks of Inner Quiet.
                int count = Hex(line[9]);
                switch (spec.Kind)
                {
                    case ActionCatalog.StatusKind.Bool:
                        _session.LogBuffs[spec.Field] = 1;
                        break;
                    case ActionCatalog.StatusKind.Stack:
                        _session.LogBuffs[spec.Field] = count > 0 ? count : 1;
                        break;
                    default:
                        _session.MiracleRemainingFromLog = Math.Min(45, Math.Max(0, duration));
                        _session.MiracleLogAt = DateTime.UtcNow;
                        _session.MaterialMiracleUsed = true;
                        break;
                }
                return;
            }

            // 30: NetworkBuffRemove (LosesEffect).
            if (type == "30" && line.Length > 8)
            {
                if (!IsMe(line[7], line[8])) return;
                PushRecentLog(line);
                if (!ActionCatalog.StatusFields.TryGetValue(Hex(line[2]), out var spec)) return;
                if (spec.Kind == ActionCatalog.StatusKind.Seconds)
                {
                    _session.MiracleRemainingFromLog = 0;
                    _session.MiracleLogAt = null;
                    _session.MiracleActivatedAt = null;
                }
                else
                {
                    _session.LogBuffs.Remove(spec.Field);
                }
            }
        }

        // ---- Craft packets ----------------------------------------------------------------

        public async void OnCraftEvent(CraftZeroEvent d)
        {
            try
            {
                await HandleCraftEventAsync(d);
            }
            catch (Exception ex)
            {
                Log.Error($"Craft event handler failed: {ex}");
                RenderError("内部错误");
            }
        }

        private async Task HandleCraftEventAsync(CraftZeroEvent d)
        {
            if (d == null || string.IsNullOrEmpty(d.kind)) return;

            if (d.kind == "start")
            {
                _idleGeneration++;
                int rid = (int)d.recipeId;
                ResetSession();
                ApplyLiveStats(d.craftsmanship, d.control, d.maxCp, 0);
                var session = _session;
                session.Active = true;
                session.RecipeId = rid;
                session.StartingQuality = (int)d.startingQuality;
                Mode = HelperMode.Active;
                Message = "读取配方…";
                Solving = true;
                Notify();

                if (rid <= 0)
                {
                    RenderError("未读取配方ID");
                    return;
                }

                session.Recipe = await LookupRecipeAsync(rid);
                if (_session != session) return;
                if (session.Recipe == null)
                {
                    RenderError($"未匹配配方 #{rid}");
                    return;
                }
                session.Board = new BoardState
                {
                    Quality = session.StartingQuality,
                    Durability = (int?)session.Recipe["durability"] ?? 0,
                };
                Notify();
                _ = AdviseAsync();
                _ = LoadCollectableAsync(session, rid);
                return;
            }

            if (d.kind == "step")
            {
                _idleGeneration++;
                var session = _session;
                if (session.Recipe == null)
                {
                    int fallback = (int)_events.LastStartRecipeId();
                    if (fallback > 0)
                    {
                        session.Active = true;
                        session.RecipeId = fallback;
                        session.Recipe = await LookupRecipeAsync(fallback);
                        if (_session != session) return;
                    }
                }
                if (session.Recipe == null) return;

                session.Active = true;
                ApplyLiveStats(d.craftsmanship, d.control, d.maxCp, 0);
                if (d.actionId > 0)
                {
                    var czId = ActionCatalog.Resolve("", (int)d.actionId);
                    if (czId.HasValue) RecordAction(czId.Value);
                }
                session.Board = new BoardState
                {
                    Step = Math.Max(0, (int)d.step - 1),
                    Progress = (int)d.progress,
                    Quality = (int)d.quality,
                    Durability = d.durability,
                    Condition = Math.Max(0, Math.Min(10, d.condition)),
                };
                Mode = HelperMode.Active;
                Notify();

                // Let the status list for this step arrive before reading buffs.
                await Task.Delay(60);
                if (_session == session) await AdviseAsync();
                return;
            }

            if (d.kind == "end" || d.kind == "cancel")
            {
                bool completed = d.kind == "end" && _session.Recipe != null && _session.Board != null
                    && _session.Board.Progress >= RecipeInt("progress");
                ResetSession();
                if (!completed)
                {
                    RenderIdle();
                    return;
                }
                RenderDone(true);
                int token = ++_idleGeneration;
                await Task.Delay(1500);
                if (token == _idleGeneration && !_session.Active) RenderIdle();
            }
        }

        private async Task<JObject> LookupRecipeAsync(int recipeId)
        {
            try
            {
                var level = Level > 0 ? Level : 100;
                var data = await _native.RunAsync("lookup", new JObject { ["recipe_id"] = recipeId, ["level"] = level });
                return data["matches"]?.FirstOrDefault() as JObject;
            }
            catch (Exception ex)
            {
                Log.Warn($"Recipe lookup failed: {ex.GetBaseException().Message}");
                return null;
            }
        }

        private async Task LoadCollectableAsync(Session session, int recipeId)
        {
            var key = recipeId.ToString();
            if (!Settings.CollectableCache.TryGetValue(key, out var meta))
            {
                meta = await _web.GetCollectableAsync(recipeId);
                if (meta != null)
                {
                    Settings.CollectableCache[key] = meta;
                    Settings.Save();
                }
            }
            if (_session != session || !session.Active) return;
            var before = ResolveTargetQuality();
            session.IsCollectable = meta != null && meta.IsCollectable;
            session.Tiers = session.IsCollectable ? meta : new CollectableMeta();
            SyncTierOptions();
            Notify();
            if (ResolveTargetQuality() != before) Recompute();
        }

        // ---- Advice -----------------------------------------------------------------------

        private Dictionary<string, double> ReadBuffs(PlayerSnapshot me)
        {
            var fromNetwork = new Dictionary<string, double>();
            if (me?.Buffs != null)
            {
                foreach (var b in me.Buffs)
                {
                    if (!ActionCatalog.StatusFields.TryGetValue(b.Id, out var spec)) continue;
                    if (spec.Kind == ActionCatalog.StatusKind.Bool) fromNetwork[spec.Field] = 1;
                    else if (spec.Kind == ActionCatalog.StatusKind.Stack && b.Stack > 0) fromNetwork[spec.Field] = b.Stack;
                    else if (spec.Kind == ActionCatalog.StatusKind.Seconds && b.Remaining > 0) fromNetwork[spec.Field] = b.Remaining;
                }
            }
            // Prefer the plugin's status list. Fall back to log lines when it has nothing to say.
            if (me?.Buffs != null && (fromNetwork.Count > 0 || _session.LogBuffs.Count == 0)) return fromNetwork;
            return _session.LogBuffs.ToDictionary(p => p.Key, p => (double)p.Value);
        }

        private async Task AdviseAsync()
        {
            var session = _session;
            var recipe = session.Recipe;
            var board = session.Board;
            if (!session.Active || recipe == null || board == null) return;
            int generation = ++_adviseGeneration;

            if (board.Progress >= RecipeInt("progress"))
            {
                RenderDone(true);
                return;
            }
            if (board.Durability <= 0)
            {
                RenderDone(false);
                return;
            }

            var me = RefreshPlayer();
            if (!StatsOk || Craftsmanship <= 0 || Control <= 0) RefreshStats();
            if (!StatsOk || Craftsmanship <= 0 || Control <= 0)
            {
                RenderError("无法读取游戏属性");
                DebugSummary = $"属性读取失败: {(string.IsNullOrEmpty(StatsReason) ? "作业精度/加工精度不可用" : StatsReason)}";
                Notify();
                return;
            }
            int maxCp = (me != null && me.MaxCp > 0 ? me.MaxCp : 0);
            if (maxCp <= 0) maxCp = MaxCp;
            if (maxCp <= 0)
            {
                RenderError("无法读取制作力(CP)");
                DebugSummary = "属性读取失败: MaxCP 不可用";
                Notify();
                return;
            }
            int cp = me != null ? me.CurrentCp : maxCp;
            CurrentCp = cp;

            var payload = BuildPayload(board, recipe, cp, maxCp, ReadBuffs(me));
            _lastPayload = payload;
            UpdateDebugSummary(board, cp, maxCp);
            // Drop the previous advice: it belongs to the previous board.
            Mode = HelperMode.Active;
            ActionId = null;
            Message = "求解中";
            Solving = true;
            Notify();

            try
            {
                var data = await _native.RunAsync("advise", payload);
                if (generation != _adviseGeneration) return;
                _lastResponse = data;
                ElapsedMs = (double?)data["elapsed_ms"] ?? 0;
                PSuccess = (double?)data["heads"]?["p_success"];
                RemSteps = (double?)data["heads"]?["rem_steps"];
                DecisionSource = (string)data["meta"]?["decision_source"];
                EngineOk = true;
                EngineStatus = $"DLL: {Math.Round(ElapsedMs)}ms";
                var action = data["action"];
                if ((bool?)data["terminal"] == true || action == null || action.Type == JTokenType.Null)
                {
                    RenderDone((bool?)data["can_finish"] == true);
                }
                else
                {
                    RenderAction((int)action);
                }
            }
            catch (Exception ex)
            {
                if (generation != _adviseGeneration) return;
                EngineOk = false;
                EngineStatus = "DLL: 错误";
                EngineDetail = ex.GetBaseException().Message;
                Log.Warn($"Advise failed: {EngineDetail}");
                RenderError("本地推理失败");
            }
        }

        private JObject BuildPayload(BoardState board, JObject recipe, int cp, int maxCp, Dictionary<string, double> buffs)
        {
            var s = _session;
            var prof = Profile;
            double Buff(string field) => buffs.TryGetValue(field, out var v) ? v : 0;
            bool Has(string field) => Buff(field) > 0;

            int recipeCharges = (int?)recipe["stellar_steady_hand_charges"] ?? 0;
            int stellarInitial = Settings.UseStellarSteadyHand
                ? (recipeCharges > 0 ? recipeCharges : Math.Max(1, Settings.DefaultStellarCharges))
                : 0;
            int stellarRemaining = Settings.UseStellarSteadyHand ? Math.Max(0, stellarInitial - s.StellarSteadyHandUsed) : 0;

            double miracleRemaining = 0;
            var now = DateTime.UtcNow;
            if (Buff("material_miracle_remaining_seconds") > 0)
                miracleRemaining = Buff("material_miracle_remaining_seconds");
            else if (s.MiracleRemainingFromLog > 0 && s.MiracleLogAt.HasValue)
                miracleRemaining = Math.Max(0, s.MiracleRemainingFromLog - (now - s.MiracleLogAt.Value).TotalSeconds);
            else if (s.MiracleActivatedAt.HasValue)
                miracleRemaining = Math.Max(0, 45 - (now - s.MiracleActivatedAt.Value).TotalSeconds);
            miracleRemaining = Math.Min(45, Math.Max(0, miracleRemaining));

            bool miracleAvailable = Settings.UseMaterialMiracle && !s.MaterialMiracleUsed && miracleRemaining <= 0;
            var target = ResolveTargetQuality();

            return new JObject
            {
                ["schema_version"] = 4,
                ["craft_id"] = s.CraftId,
                ["state_source"] = "live",
                ["observed_action"] = s.LastObservedAction.HasValue ? new JValue(s.LastObservedAction.Value) : JValue.CreateNull(),
                ["starting_quality"] = board.Step == 0 ? board.Quality : 0,
                ["target_quality"] = target.HasValue ? new JValue(target.Value) : JValue.CreateNull(),
                ["sims"] = Math.Min(2048, Math.Max(1, Settings.Sims)),
                ["recipe"] = new JObject
                {
                    ["recipe_id"] = recipe["recipe_id"]?.DeepClone() ?? JValue.CreateNull(),
                    ["is_expert"] = (bool?)recipe["is_expert"] ?? false,
                    ["is_cosmic"] = (bool?)recipe["is_cosmic"] ?? false,
                    ["job_level"] = (int?)recipe["job_level"] is int jl && jl > 0 ? jl : 100,
                    ["rlvl"] = recipe["rlvl"]?.DeepClone() ?? JValue.CreateNull(),
                    ["conditions_flag"] = (int?)recipe["conditions_flag"] ?? 15,
                    ["durability"] = recipe["durability"]?.DeepClone(),
                    ["quality"] = recipe["quality"]?.DeepClone(),
                    ["progress"] = recipe["progress"]?.DeepClone(),
                    ["quality_modifier"] = recipe["quality_modifier"]?.DeepClone(),
                    ["quality_divider"] = recipe["quality_divider"]?.DeepClone(),
                    ["progress_modifier"] = recipe["progress_modifier"]?.DeepClone(),
                    ["progress_divider"] = recipe["progress_divider"]?.DeepClone(),
                    ["stellar_steady_hand_charges"] = stellarInitial,
                },
                ["stats"] = new JObject
                {
                    ["craftsmanship"] = Craftsmanship,
                    ["control"] = Control,
                    ["cp"] = maxCp,
                    ["level"] = Math.Max(1, Level > 0 ? Level : 100),
                    ["manipulation"] = prof.Manipulation,
                    ["splendorous_buff"] = prof.SplendorousBuff,
                    ["specialist"] = Settings.UseSpecialist,
                },
                ["state"] = new JObject
                {
                    ["step"] = board.Step,
                    ["progress"] = board.Progress,
                    ["quality"] = board.Quality,
                    ["durability"] = board.Durability,
                    ["cp"] = Math.Max(0, cp),
                    ["condition"] = board.Condition,
                    ["inner_quiet"] = (int)Buff("inner_quiet"),
                    ["muscle_memory"] = (int)Buff("muscle_memory"),
                    ["waste_not"] = (int)Buff("waste_not"),
                    ["veneration"] = (int)Buff("veneration"),
                    ["innovation"] = (int)Buff("innovation"),
                    ["great_strides"] = (int)Buff("great_strides"),
                    ["manipulation"] = (int)Buff("manipulation"),
                    ["final_appraisal"] = (int)Buff("final_appraisal"),
                    ["stellar_steady_hand"] = (int)Buff("stellar_steady_hand"),
                    ["trained_perfection_active"] = Has("trained_perfection_active"),
                    ["trained_perfection_used"] = s.TrainedPerfectionUsed,
                    ["heart_and_soul_active"] = Has("heart_and_soul_active"),
                    ["heart_and_soul_used"] = s.HeartAndSoulUsed,
                    ["quick_innovation_used"] = s.QuickInnovationUsed,
                    ["careful_obs_used"] = s.CarefulObsUsed,
                    ["stellar_steady_hand_charges"] = stellarRemaining,
                    ["expedience_active"] = Has("expedience_active"),
                    ["combo"] = s.Combo,
                    ["material_miracle_available"] = miracleAvailable,
                    ["material_miracle_remaining_seconds"] = miracleAvailable ? 0.0 : miracleRemaining,
                },
            };
        }

        // ---- Debug ------------------------------------------------------------------------

        private void UpdateDebugSummary(BoardState board, int cp, int maxCp)
        {
            var s = _session;
            var tq = ResolveTargetQuality();
            var type = EffectiveCollectable ? $"收藏品 ({s.Tiers.Low}/{s.Tiers.Mid}/{s.Tiers.High})" : "普通配方";
            DebugSummary = string.Join("\n",
                $"配方: #{RecipeInt("recipe_id")} | {type}",
                $"目标品质: {(tq.HasValue ? tq.Value.ToString() : "满品质")}",
                $"步数: {board.Step + 1} (step={board.Step}) | 球色: {board.Condition}",
                $"进展: {board.Progress}/{RecipeInt("progress")} | 品质: {board.Quality}/{RecipeInt("quality")}",
                $"耐久: {board.Durability}/{RecipeInt("durability")} | CP: {cp}/{maxCp}");
        }

        public string BuildDebugReport()
        {
            var me = RefreshPlayer();
            RefreshStats();
            var report = new JObject
            {
                ["time"] = DateTime.Now.ToString("o"),
                ["version"] = typeof(CraftAdvisor).Assembly.GetName().Version.ToString(3),
                ["engine"] = new JObject { ["status"] = EngineStatus, ["detail"] = EngineDetail },
                ["primaryPlayer"] = new JObject { ["id"] = _playerId, ["name"] = _playerName },
                ["liveStats"] = new JObject
                {
                    ["ok"] = StatsOk,
                    ["craftsmanship"] = Craftsmanship,
                    ["control"] = Control,
                    ["maxCp"] = MaxCp,
                    ["jobId"] = JobId,
                    ["level"] = Level,
                    ["reason"] = StatsReason,
                },
                ["logLinesReceived"] = _logLinesReceived,
                ["combatant"] = me == null ? null : JObject.FromObject(me),
                ["craftZeroExtension"] = _events.GetSnapshot(),
                ["session"] = new JObject
                {
                    ["active"] = _session.Active,
                    ["recipeId"] = _session.RecipeId,
                    ["combo"] = _session.Combo,
                    ["lastObservedAction"] = _session.LastObservedAction,
                    ["logBuffs"] = JObject.FromObject(_session.LogBuffs),
                },
                ["lastPayload"] = _lastPayload,
                ["lastResponse"] = _lastResponse,
                ["recentLogs"] = new JArray(_recentLogs),
            };
            return report.ToString(Formatting.Indented);
        }
    }
}
