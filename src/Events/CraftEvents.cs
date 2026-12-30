using Advanced_Combat_Tracker;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace CraftZeroExtension.Events
{
    internal sealed class CraftEvents : IDisposable
    {
        // Constant FFXIV EventHandler ID for crafting (stable across patches without opcode tables).
        private const uint CraftingEventId = 0x000A0001u;
        private const int HeaderSize = 0x20;
        private const int MinPayloadSize = 0x2C; // >= 28B header + 4 * u32 params
        private const int MaxStoredEvents = 10;

        private readonly Action<CraftZeroEvent> _onEvent;
        private readonly Action<string[]> _onLogLine;
        private readonly object _stateLock = new object();
        private readonly object _statsLock = new object();
        private readonly byte[] _playerBuf = new byte[0x400];
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly List<CraftZeroEvent> _recentEvents = new List<CraftZeroEvent>();

        private object _dataSubscription;
        private EventInfo _networkReceivedEvent;
        private Delegate _networkReceivedDelegate;
        private EventInfo _parsedLogLineEvent;
        private Delegate _parsedLogLineDelegate;
        private bool _subscribed;

        // Cached reflection handles for zero-offset PlayerState reading via FFXIV_ACT_Plugin.
        private object _repository;
        private object _dataRepository;
        private MethodInfo _getPlayerMethod;
        private object _signatureManager;
        private MethodInfo _sigReadMethod;
        private object _sigPlayerValue;
        private object _readMemory;
        private MethodInfo _readBufferMethod;
        private int _lastAttrOffset = -1;
        private bool _statsReaderReady;

        private long _packetCount;
        private ushort _lastOpcode;
        private CraftZeroEvent _lastEvent;

        public bool Subscribed => _subscribed;

        public CraftEvents(Action<CraftZeroEvent> onEvent, Action<string[]> onLogLine)
        {
            _onEvent = onEvent;
            _onLogLine = onLogLine;
            Attach();
        }

        private void Attach()
        {
            if (ActGlobals.oFormActMain == null)
            {
                return;
            }

            Task.Run(() =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    try
                    {
                        var pluginData = ActGlobals.oFormActMain.ActPlugins
                            .FirstOrDefault(x => x.pluginObj?.GetType().ToString() == "FFXIV_ACT_Plugin.FFXIV_ACT_Plugin");
                        var plugin = pluginData?.pluginObj;

                        if (plugin != null && pluginData.lblPluginStatus.Text.IndexOf("Started", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lock (_stateLock)
                            {
                                if (_cts.IsCancellationRequested)
                                {
                                    return;
                                }
                                if (!_subscribed)
                                {
                                    var subProp = plugin.GetType().GetProperty("DataSubscription");
                                    var sub = subProp?.GetValue(plugin);
                                    var ev = sub?.GetType().GetEvent("NetworkReceived");
                                    var method = GetType().GetMethod(nameof(OnNetworkReceived), BindingFlags.Instance | BindingFlags.NonPublic);
                                    if (sub != null && ev != null && method != null)
                                    {
                                        var del = Delegate.CreateDelegate(ev.EventHandlerType, this, method);
                                        ev.RemoveEventHandler(sub, del);
                                        ev.AddEventHandler(sub, del);
                                        _dataSubscription = sub;
                                        _networkReceivedEvent = ev;
                                        _networkReceivedDelegate = del;
                                        _subscribed = true;
                                        Log.Info("Subscribed to FFXIV_ACT_Plugin NetworkReceived (zero-opcode EventId=0x000A0001 matcher).");
                                        SubscribeLogLines(sub);
                                    }
                                    else
                                    {
                                        Log.Warn("Could not locate DataSubscription.NetworkReceived via reflection.");
                                    }
                                    InitStatsReader(plugin);
                                }
                            }
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"Waiting for FFXIV_ACT_Plugin: {ex.Message}");
                    }

                    Thread.Sleep(2000);
                }
            }, _cts.Token);
        }

        private unsafe void OnNetworkReceived(string connection, long epoch, byte[] message)
        {
            if (message == null || message.Length < HeaderSize + MinPayloadSize)
            {
                return;
            }

            try
            {
                fixed (byte* ptr = message)
                {
                    var header = (ServerMessageHeader*)ptr;
                    byte* dataPtr = ptr + HeaderSize;
                    int payloadLen = message.Length - HeaderSize;

                    ulong actorId64 = *(ulong*)(dataPtr + 0x00);
                    uint eventId = *(uint*)(dataPtr + 0x08);
                    if (eventId != CraftingEventId || (uint)actorId64 != header->ActorID)
                    {
                        return;
                    }

                    ushort scene = *(ushort*)(dataPtr + 0x0C);
                    uint sceneFlags = *(uint*)(dataPtr + 0x10);

                    // Auto-detect params offset: pcap-ffxiv 7.x layout (0x1C) vs legacy 24B layout (0x18).
                    int paramsOffset = 0x1C;
                    byte paramSize = 0;

                    if (payloadLen >= 0x1C)
                    {
                        byte ps18 = dataPtr[0x18];
                        if (ps18 > 0 && dataPtr[0x19] == 0 && dataPtr[0x1A] == 0 && dataPtr[0x1B] == 0 && 0x1C + ps18 * 4 <= payloadLen)
                        {
                            paramsOffset = 0x1C;
                            paramSize = ps18;
                        }
                        else
                        {
                            byte ps14 = dataPtr[0x14];
                            if (ps14 > 0 && dataPtr[0x15] == 0 && dataPtr[0x16] == 0 && dataPtr[0x17] == 0 && 0x18 + ps14 * 4 <= payloadLen)
                            {
                                paramsOffset = 0x18;
                                paramSize = ps14;
                            }
                        }
                    }

                    int availableU32 = (payloadLen - paramsOffset) / 4;
                    if (availableU32 <= 0)
                    {
                        return;
                    }

                    int count = paramSize > 0 ? Math.Min(paramSize, availableU32) : availableU32;
                    count = Math.Min(count, 32);

                    var rawParams = new uint[count];
                    uint* pArgs = (uint*)(dataPtr + paramsOffset);
                    for (int i = 0; i < count; i++)
                    {
                        rawParams[i] = pArgs[i];
                    }

                    var evt = new CraftZeroEvent
                    {
                        epoch = epoch,
                        actorId = header->ActorID,
                        opcode = header->MessageType,
                        payloadLen = payloadLen,
                        paramsOffset = paramsOffset,
                        scene = scene,
                        sceneFlags = sceneFlags,
                        paramSize = paramSize,
                        rawParams = rawParams,
                    };

                    // Control packet (EventPlay4): paramSize <= 8 or < 16 uint32 args.
                    if (paramSize <= 8 && rawParams.Length < 16)
                    {
                        switch (rawParams[0])
                        {
                            case 2:
                                evt.kind = "start";
                                evt.recipeId = rawParams.Length > 1 ? rawParams[1] : 0;
                                evt.startingQuality = rawParams.Length > 2 ? rawParams[2] : 0;
                                break;
                            case 4:
                            case 6:
                                evt.kind = "end";
                                break;
                            case 1:
                                evt.kind = "cancel";
                                break;
                            default:
                                evt.kind = "control";
                                break;
                        }
                    }
                    else if (rawParams.Length >= 16)
                    {
                        // Step packet (EventPlay64).
                        evt.kind = "step";
                        evt.actionId = rawParams[4];
                        evt.step = rawParams[6];
                        evt.progress = rawParams[7];
                        evt.addedProgress = unchecked((int)rawParams[8]);
                        evt.quality = rawParams[9];
                        evt.addedQuality = unchecked((int)rawParams[10]);
                        evt.hqChance = rawParams[11];
                        evt.durability = unchecked((int)rawParams[12]);
                        evt.durabilityDelta = unchecked((int)rawParams[13]);
                        // [14] is the condition after the action; [15] is the previous condition.
                        evt.rawCondition = rawParams[14];
                        evt.condition = (evt.rawCondition >= 1 && evt.rawCondition <= 11) ? (int)(evt.rawCondition - 1) : 0;
                        evt.flags = rawParams.Length > 16 ? rawParams[16] : 0;
                        evt.success = !(evt.durabilityDelta < 0 && evt.addedProgress == 0 && evt.addedQuality == 0);
                    }
                    else
                    {
                        evt.kind = "unknown";
                    }

                    lock (_stateLock)
                    {
                        var liveStats = ReadCraftingStats(out _);
                        if (liveStats != null)
                        {
                            evt.craftsmanship = liveStats.craftsmanship;
                            evt.control = liveStats.control;
                            evt.maxCp = liveStats.maxCp;
                        }

                        _packetCount++;
                        _lastOpcode = header->MessageType;
                        _lastEvent = evt;
                        _recentEvents.Add(evt);
                        if (_recentEvents.Count > MaxStoredEvents)
                        {
                            _recentEvents.RemoveAt(0);
                        }
                    }

                    OnCraftZeroEvent(evt);
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Parse error: {ex.Message}");
            }
        }

        private void OnCraftZeroEvent(CraftZeroEvent evt)
        {
            _onEvent(evt);
        }

        private void SubscribeLogLines(object sub)
        {
            var ev = sub.GetType().GetEvent("ParsedLogLine");
            var method = GetType().GetMethod(nameof(OnParsedLogLine), BindingFlags.Instance | BindingFlags.NonPublic);
            if (ev == null || method == null)
            {
                Log.Warn("Could not locate DataSubscription.ParsedLogLine via reflection.");
                return;
            }
            var del = Delegate.CreateDelegate(ev.EventHandlerType, this, method);
            ev.RemoveEventHandler(sub, del);
            ev.AddEventHandler(sub, del);
            _parsedLogLineEvent = ev;
            _parsedLogLineDelegate = del;
        }

        // Network log lines in "21|timestamp|..." form.
        private void OnParsedLogLine(uint sequence, int messageType, string message)
        {
            if (message == null || message.Length < 3 || message[2] != '|') return;
            var type = message.Substring(0, 2);
            if (type != "21" && type != "22" && type != "26" && type != "30") return;
            try
            {
                _onLogLine(message.Split('|'));
            }
            catch (Exception ex)
            {
                Log.Error($"Log line handler error: {ex.Message}");
            }
        }

        private void InitStatsReader(object plugin)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            try
            {
                var repoProp = plugin.GetType().GetProperty("DataRepository", Flags);
                var repo = repoProp?.GetValue(plugin);
                if (repo == null)
                {
                    Log.Warn("Stats reader: DataRepository is null.");
                    return;
                }
                lock (_statsLock)
                {
                    _repository = repo;
                }

                var getPlayer = repo.GetType().GetMethod("GetPlayer", Flags);
                var playerProc = repo.GetType().GetField("_playerProcessor", Flags)?.GetValue(repo);
                var readPlayer = playerProc?.GetType().GetField("_readPlayer", Flags)?.GetValue(playerProc);
                var sigMgr = readPlayer?.GetType().GetField("_signatureManager", Flags)?.GetValue(readPlayer);
                var readMem = readPlayer?.GetType().GetField("_readMemory", Flags)?.GetValue(readPlayer);

                if (getPlayer == null || sigMgr == null || readMem == null)
                {
                    Log.Warn("Stats reader: missing internal FFXIV_ACT_Plugin reader handles.");
                    return;
                }

                var sigRead = sigMgr.GetType().GetMethod("Read", Flags);
                var sigParamType = sigRead?.GetParameters().FirstOrDefault()?.ParameterType;
                var sigPlayer = sigParamType != null && sigParamType.IsEnum ? Enum.Parse(sigParamType, "Player") : null;
                var readBuf = readMem.GetType().GetMethod("ReadBuffer", new[] { typeof(IntPtr), typeof(byte[]), typeof(int) });

                if (sigRead == null || sigPlayer == null || readBuf == null)
                {
                    Log.Warn("Stats reader: missing Read/ReadBuffer methods.");
                    return;
                }

                lock (_statsLock)
                {
                    _dataRepository = repo;
                    _getPlayerMethod = getPlayer;
                    _signatureManager = sigMgr;
                    _sigReadMethod = sigRead;
                    _sigPlayerValue = sigPlayer;
                    _readMemory = readMem;
                    _readBufferMethod = readBuf;
                    _statsReaderReady = true;
                }
                Log.Info("Stats reader initialized (dynamic PlayerState Attributes[70/71/11] scan).");
            }
            catch (Exception ex)
            {
                Log.Warn($"Stats reader init failed: {ex.Message}");
            }
        }

        private static int ReadPropInt(object obj, string name)
        {
            var prop = obj.GetType().GetProperty(name);
            if (prop == null) return 0;
            var val = prop.GetValue(obj);
            return val == null ? 0 : Convert.ToInt32(val);
        }

        private bool MatchesAttributesAt(int off, int str, int dex, int vit, int intel, int mnd, int pie, int crit, int det)
        {
            if (off < 0 || off + 74 * 4 > _playerBuf.Length) return false;
            return BitConverter.ToInt32(_playerBuf, off + 1 * 4) == str
                && BitConverter.ToInt32(_playerBuf, off + 2 * 4) == dex
                && BitConverter.ToInt32(_playerBuf, off + 3 * 4) == vit
                && BitConverter.ToInt32(_playerBuf, off + 4 * 4) == intel
                && BitConverter.ToInt32(_playerBuf, off + 5 * 4) == mnd
                && BitConverter.ToInt32(_playerBuf, off + 6 * 4) == pie
                && BitConverter.ToInt32(_playerBuf, off + 27 * 4) == crit
                && BitConverter.ToInt32(_playerBuf, off + 44 * 4) == det;
        }

        private CraftingStats ReadCraftingStats(out string reason)
        {
            lock (_statsLock)
            {
                if (!_statsReaderReady)
                {
                    reason = "not_initialized";
                    return null;
                }

                try
                {
                    var player = _getPlayerMethod.Invoke(_dataRepository, null);
                    if (player == null)
                    {
                        reason = "player_null";
                        return null;
                    }

                    int jobId = ReadPropInt(player, "JobID");
                    int str = ReadPropInt(player, "Str");
                    int dex = ReadPropInt(player, "Dex");
                    int vit = ReadPropInt(player, "Vit");
                    int intel = ReadPropInt(player, "Intel");
                    int mnd = ReadPropInt(player, "Mnd");
                    int pie = ReadPropInt(player, "Pie");
                    int crit = ReadPropInt(player, "Crit");
                    int det = ReadPropInt(player, "Det");
                    if (str <= 0 && vit <= 0 && crit <= 0)
                    {
                        reason = "player_stats_zero";
                        return null;
                    }

                    var ptrObj = _sigReadMethod.Invoke(_signatureManager, new[] { _sigPlayerValue });
                    var playerPtr = ptrObj is IntPtr p ? p : IntPtr.Zero;
                    if (playerPtr == IntPtr.Zero)
                    {
                        reason = "player_ptr_zero";
                        return null;
                    }

                    _readBufferMethod.Invoke(_readMemory, new object[] { playerPtr, _playerBuf, _playerBuf.Length });

                    int matchedOffset = -1;
                    if (_lastAttrOffset >= 0 && MatchesAttributesAt(_lastAttrOffset, str, dex, vit, intel, mnd, pie, crit, det))
                    {
                        matchedOffset = _lastAttrOffset;
                    }
                    else
                    {
                        int maxOff = _playerBuf.Length - 74 * 4;
                        for (int off = 0; off <= maxOff; off += 4)
                        {
                            if (MatchesAttributesAt(off, str, dex, vit, intel, mnd, pie, crit, det))
                            {
                                matchedOffset = off;
                                _lastAttrOffset = off;
                                break;
                            }
                        }
                    }

                    if (matchedOffset < 0)
                    {
                        reason = "stats_pattern_not_found";
                        return null;
                    }

                    int maxCp = BitConverter.ToInt32(_playerBuf, matchedOffset + 11 * 4);
                    int craftsmanship = BitConverter.ToInt32(_playerBuf, matchedOffset + 70 * 4);
                    int control = BitConverter.ToInt32(_playerBuf, matchedOffset + 71 * 4);

                    if (craftsmanship < 0 || control < 0 || craftsmanship > 50000 || control > 50000)
                    {
                        reason = "stats_out_of_range";
                        return null;
                    }

                    reason = "ok";
                    return new CraftingStats
                    {
                        ok = true,
                        jobId = jobId,
                        craftsmanship = craftsmanship,
                        control = control,
                        maxCp = maxCp,
                        attrOffset = matchedOffset,
                    };
                }
                catch (Exception ex)
                {
                    reason = ex.Message;
                    return null;
                }
            }
        }

        // Reads the local player from FFXIV_ACT_Plugin's public IDataRepository via reflection,
        // so the plugin does not bind to a specific FFXIV_ACT_Plugin.Common version.
        public PlayerSnapshot GetPrimaryPlayer()
        {
            object repo;
            lock (_statsLock)
            {
                repo = _repository;
            }
            if (repo == null) return null;
            try
            {
                var repoType = repo.GetType();
                var playerId = Convert.ToUInt32(repoType.GetMethod("GetCurrentPlayerID")?.Invoke(repo, null) ?? 0u);
                if (playerId == 0) return null;
                if (!(repoType.GetMethod("GetCombatantList")?.Invoke(repo, null) is System.Collections.IEnumerable list)) return null;

                DateTime serverNow = DateTime.Now;
                if (repoType.GetMethod("GetServerTimestamp")?.Invoke(repo, null) is DateTime ts && ts.Year > 2000)
                {
                    serverNow = ts;
                }

                foreach (var c in list)
                {
                    if (c == null || Convert.ToUInt32(Prop(c, "ID")) != playerId) continue;
                    var snapshot = new PlayerSnapshot
                    {
                        Id = playerId,
                        Name = Prop(c, "Name") as string ?? "",
                        Job = Convert.ToInt32(Prop(c, "Job") ?? 0),
                        Level = Convert.ToInt32(Prop(c, "Level") ?? 0),
                        CurrentCp = Convert.ToInt32(Prop(c, "CurrentCP") ?? 0),
                        MaxCp = Convert.ToInt32(Prop(c, "MaxCP") ?? 0),
                    };
                    if (c.GetType().GetField("NetworkBuffs")?.GetValue(c) is Array buffs)
                    {
                        snapshot.Buffs = new List<BuffSnapshot>();
                        foreach (var b in buffs)
                        {
                            if (b == null) continue;
                            int id = Convert.ToInt32(Prop(b, "BuffID") ?? 0);
                            if (id <= 0) continue;
                            double remaining = Convert.ToDouble(Prop(b, "Duration") ?? 0f);
                            if (Prop(b, "Timestamp") is DateTime applied && applied.Year > 2000)
                            {
                                remaining -= (serverNow - applied).TotalSeconds;
                            }
                            snapshot.Buffs.Add(new BuffSnapshot
                            {
                                Id = id,
                                Stack = Convert.ToInt32(Prop(b, "BuffExtra") ?? 0),
                                Remaining = Math.Max(0, remaining),
                            });
                        }
                    }
                    return snapshot;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Combatant read failed: {ex.Message}");
            }
            return null;
        }

        private static object Prop(object obj, string name) => obj.GetType().GetProperty(name)?.GetValue(obj);

        // Recipe ID of the most recent start packet, for steps seen without their start.
        public uint LastStartRecipeId()
        {
            lock (_stateLock)
            {
                for (int i = _recentEvents.Count - 1; i >= 0; i--)
                {
                    var e = _recentEvents[i];
                    if (e.kind == "start" && e.recipeId > 0) return e.recipeId;
                }
            }
            return 0;
        }

        public JObject GetStatsSnapshot()
        {
            var stats = ReadCraftingStats(out string reason);
            if (stats != null)
            {
                return JObject.FromObject(stats);
            }
            return new JObject
            {
                ["ok"] = false,
                ["reason"] = reason ?? "unknown",
            };
        }

        public JObject GetSnapshot()
        {
            var statsObj = GetStatsSnapshot();
            lock (_stateLock)
            {
                return new JObject
                {
                    ["loaded"] = true,
                    ["version"] = typeof(CraftEvents).Assembly.GetName().Version.ToString(3),
                    ["subscribed"] = _subscribed,
                    ["packetCount"] = _packetCount,
                    ["lastOpcode"] = _lastOpcode,
                    ["craftingStats"] = statsObj,
                    ["lastEvent"] = _lastEvent != null ? JObject.FromObject(_lastEvent) : null,
                    ["recentEvents"] = JArray.FromObject(_recentEvents),
                };
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            lock (_stateLock)
            {
                if (_dataSubscription != null && _networkReceivedEvent != null && _networkReceivedDelegate != null && _subscribed)
                {
                    try
                    {
                        _networkReceivedEvent.RemoveEventHandler(_dataSubscription, _networkReceivedDelegate);
                        _parsedLogLineEvent?.RemoveEventHandler(_dataSubscription, _parsedLogLineDelegate);
                    }
                    catch
                    {
                        // Ignore during shutdown.
                    }
                    _subscribed = false;
                }
            }
            _cts.Dispose();
        }
    }

    public sealed class CraftZeroEvent
    {
        public long epoch;
        public uint actorId;
        public ushort opcode;
        public int payloadLen;
        public int paramsOffset;
        public ushort scene;
        public uint sceneFlags;
        public byte paramSize;
        public string kind;

        // EventPlay4 (start/end/cancel) fields
        public uint recipeId;
        public uint startingQuality;

        // EventPlay64 (step) fields
        public uint actionId;
        public uint step;
        public uint progress;
        public int addedProgress;
        public uint quality;
        public int addedQuality;
        public uint hqChance;
        public int durability;
        public int durabilityDelta;
        public uint rawCondition;
        public int condition;
        public uint flags;
        public bool success;

        public uint[] rawParams;

        // Live crafting stats from PlayerState memory (BaseParam 70/71/11).
        public int craftsmanship;
        public int control;
        public int maxCp;
    }

    public sealed class PlayerSnapshot
    {
        public uint Id;
        public string Name;
        public int Job;
        public int Level;
        public int CurrentCp;
        public int MaxCp;
        // Null when FFXIV_ACT_Plugin exposes no buff list for the player.
        public List<BuffSnapshot> Buffs;
    }

    public struct BuffSnapshot
    {
        public int Id;
        public int Stack;
        public double Remaining;
    }
    public sealed class CraftingStats
    {
        public bool ok;
        public int jobId;
        public int craftsmanship;
        public int control;
        public int maxCp;
        public int attrOffset;
    }
}
