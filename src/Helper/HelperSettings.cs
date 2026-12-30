using Advanced_Combat_Tracker;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace CraftZeroExtension.Helper
{
    internal sealed class JobProfile
    {
        public bool Manipulation = true;
        public bool SplendorousBuff;

        public JobProfile Clone() => new JobProfile { Manipulation = Manipulation, SplendorousBuff = SplendorousBuff };
    }

    internal sealed class CollectableMeta
    {
        public bool IsCollectable;
        public int Low;
        public int Mid;
        public int High;
    }

    // Persisted under ACT's AppData\Config folder.
    internal sealed class HelperSettings
    {
        public int Sims = 512;
        public bool UseSpecialist;
        public bool UseStellarSteadyHand;
        public bool UseMaterialMiracle;
        public string QualityTier = "max";
        public string CollectableTier = "max";
        public int DefaultStellarCharges = 1;
        public Dictionary<string, JobProfile> Profiles = new Dictionary<string, JobProfile>();
        public JobProfile DefaultProfile = new JobProfile();
        public Dictionary<string, CollectableMeta> CollectableCache = new Dictionary<string, CollectableMeta>();

        public bool ShowWindow = true;
        public bool OnlyWhenCrafting = true;
        public int WindowX = int.MinValue;
        public int WindowY = int.MinValue;

        // One .jsonl per craft with every request and answer, for reproducing solver bugs.
        public bool TraceEnabled = true;
        public int TraceKeep = NativeInference.TraceDefaultKeep;

        private static string AppRoot =>
            ActGlobals.oFormActMain?.AppDataFolder?.FullName
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Advanced Combat Tracker");

        private static string FilePath => Path.Combine(AppRoot, "Config", "CraftZeroExtension.config.json");

        public static string TraceDirectory => Path.Combine(AppRoot, "CraftZeroTraces");

        // Push the trace options to the inference worker.
        public void ApplyTrace(NativeInference native)
        {
            if (native == null) return;
            native.TraceKeep = TraceKeep;
            native.TraceDirectory = TraceEnabled ? TraceDirectory : null;
        }

        public JobProfile GetProfile(int jobId)
        {
            return Profiles.TryGetValue(jobId.ToString(), out var p) && p != null ? p.Clone() : (DefaultProfile ?? new JobProfile()).Clone();
        }

        public void SetProfile(int jobId, Action<JobProfile> change)
        {
            var key = jobId.ToString();
            if (!Profiles.TryGetValue(key, out var p) || p == null)
            {
                p = (DefaultProfile ?? new JobProfile()).Clone();
                Profiles[key] = p;
            }
            change(p);
            DefaultProfile = DefaultProfile ?? new JobProfile();
            change(DefaultProfile);
            Save();
        }

        public static HelperSettings Load()
        {
            try
            {
                var path = FilePath;
                if (File.Exists(path))
                {
                    var loaded = JsonConvert.DeserializeObject<HelperSettings>(File.ReadAllText(path));
                    if (loaded != null)
                    {
                        loaded.Profiles = loaded.Profiles ?? new Dictionary<string, JobProfile>();
                        loaded.DefaultProfile = loaded.DefaultProfile ?? new JobProfile();
                        loaded.CollectableCache = loaded.CollectableCache ?? new Dictionary<string, CollectableMeta>();
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Settings load failed, using defaults: {ex.Message}");
            }
            return new HelperSettings();
        }

        public void Save()
        {
            try
            {
                var path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(this, Formatting.Indented));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                Log.Warn($"Settings save failed: {ex.Message}");
            }
        }
    }
}
