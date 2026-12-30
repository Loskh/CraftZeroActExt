using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CraftZeroExtension
{
    // One JSON Lines file per craft. The first line describes the engine:
    //   {"v":1,"client":...,"time":...,"model":...,"sha256":...,"abi":3,"options":{...}}
    // Each later line is one cz_advise_json call, in call order:
    //   {"t":<ms since time>,"req":{...},"res":{...}}   or   {"t":...,"req":{...},"err":"..."}
    // req and res hold only what changed since the previous call's request or response: objects
    // are compared key by key and recursively, arrays and other values are replaced whole. The
    // first call is written in full. Neither side ever drops a key, so merging each line into the
    // previous value rebuilds the exact JSON. The engine is reset before the first call, so sending
    // every rebuilt request in order to a new or reset engine with the same options rebuilds its state.
    internal sealed class SolveTrace : IDisposable
    {
        public const int Version = 1;
        public const string Client = "CraftZeroActExt";
        public const int DefaultKeep = 50;
        public const int MaxKeep = 1000;

        private readonly StreamWriter _file;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private JToken _request;
        private JToken _response;
        private bool _broken;

        public string Root { get; }
        public string CraftId { get; }
        public string FilePath { get; }

        // keep counts this file too. Pruning lists one folder once per craft, on the inference worker.
        public SolveTrace(string root, string craftId, int recipeId, string modelName, string modelSha256, string options, int keep)
        {
            Root = root;
            CraftId = craftId;
            Directory.CreateDirectory(root);
            Prune(root, Math.Max(1, Math.Min(MaxKeep, keep)) - 1);
            FilePath = Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{recipeId}.jsonl");
            var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _file = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" };
            Line(new JObject
            {
                ["v"] = Version,
                ["client"] = Client,
                ["time"] = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
                ["model"] = modelName,
                ["sha256"] = modelSha256,
                ["abi"] = CraftZero.Inference.AbiVersion,
                ["options"] = JToken.Parse(options),
            });
        }

        // Every call that reached the engine, including ones the helper later discarded.
        public void Advise(string request, string response, string error)
        {
            if (_broken) return;
            try
            {
                var line = new JObject { ["t"] = _clock.ElapsedMilliseconds };
                var next = Parse(request);
                line["req"] = Diff(_request, next, out var delta) ? delta : new JObject();
                _request = next;
                if (response != null)
                {
                    var answer = Parse(response);
                    line["res"] = Diff(_response, answer, out delta) ? delta : new JObject();
                    _response = answer;
                }
                if (error != null) line["err"] = error;
                Line(line);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                // Tracing must never stop the helper.
                _broken = true;
                Log.Warn($"Solve trace stopped: {ex.Message}");
            }
        }

        // Keep numbers and date-like strings exactly as the engine wrote them.
        private static JToken Parse(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal })
                return JToken.Load(reader);
        }

        // True when next differs from prev. delta then holds the part of next to merge into prev.
        internal static bool Diff(JToken prev, JToken next, out JToken delta)
        {
            if (prev is JObject before && next is JObject after)
            {
                var changed = new JObject();
                foreach (var property in after.Properties())
                {
                    var old = before.Property(property.Name);
                    if (old == null) changed[property.Name] = property.Value.DeepClone();
                    else if (Diff(old.Value, property.Value, out var part)) changed[property.Name] = part;
                }
                delta = changed;
                return changed.Count > 0;
            }
            delta = next?.DeepClone() ?? JValue.CreateNull();
            return !JToken.DeepEquals(prev, next);
        }

        // Write each line through to the OS so an ACT crash keeps the calls leading up to it.
        private void Line(JObject line)
        {
            _file.WriteLine(line.ToString(Formatting.None));
            _file.Flush();
        }

        private static void Prune(string root, int keep)
        {
            try
            {
                foreach (var old in new DirectoryInfo(root).GetFiles("*.jsonl").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(keep))
                    old.Delete();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        public void Dispose() => _file.Dispose();
    }
}
