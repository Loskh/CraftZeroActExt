using Newtonsoft.Json;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CraftZeroExtension
{
    // JSON Lines, one line per cz_advise_json call in call order, shaped like the former
    // craftzero-serve log: timestamp, status, model, request, response. The engine keeps search
    // trees and an RNG between calls, so each file starts right after cz_reset (seq 1). Sending
    // every request from the top to a new or reset engine with the same options rebuilds the state.
    internal sealed class SolveTrace : IDisposable
    {
        public const string Client = "CraftZeroActExt";
        public const int DefaultKeep = 50;
        public const int MaxKeep = 1000;

        private readonly StreamWriter _file;
        private readonly string _modelName;
        private readonly string _modelSha256;
        private readonly string _options;
        private int _sequence;
        private bool _broken;

        public string Root { get; }
        public string CraftId { get; }
        public string FilePath { get; }

        // keep counts this file too. Pruning lists one folder once per craft, on the inference worker.
        public SolveTrace(string root, string craftId, int recipeId, string modelName, string modelSha256, string options, int keep)
        {
            Root = root;
            CraftId = craftId;
            _modelName = modelName;
            _modelSha256 = modelSha256;
            _options = options;
            Directory.CreateDirectory(root);
            Prune(root, Math.Max(1, Math.Min(MaxKeep, keep)) - 1);
            FilePath = Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{recipeId}.jsonl");
            var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            _file = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" };
        }

        // Every call that reached the engine, including ones the helper later discarded.
        public void Advise(string request, string response, string error)
        {
            if (_broken) return;
            try
            {
                var line = new StringWriter(CultureInfo.InvariantCulture);
                using (var w = new JsonTextWriter(line) { Formatting = Formatting.None })
                {
                    w.WriteStartObject();
                    w.WritePropertyName("timestamp");
                    w.WriteValue(DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
                    w.WritePropertyName("client");
                    w.WriteValue(Client);
                    w.WritePropertyName("seq");
                    w.WriteValue(++_sequence);
                    w.WritePropertyName("status");
                    w.WriteValue(error == null ? 200 : 500);
                    w.WritePropertyName("model");
                    w.WriteStartObject();
                    w.WritePropertyName("name");
                    w.WriteValue(_modelName);
                    w.WritePropertyName("sha256");
                    w.WriteValue(_modelSha256);
                    w.WriteEndObject();
                    w.WritePropertyName("abi_version");
                    w.WriteValue(CraftZero.Inference.AbiVersion);
                    w.WritePropertyName("options");
                    w.WriteRawValue(_options);
                    w.WritePropertyName("request");
                    w.WriteRawValue(request);
                    if (response != null)
                    {
                        w.WritePropertyName("response");
                        w.WriteRawValue(response);
                    }
                    if (error != null)
                    {
                        w.WritePropertyName("error");
                        w.WriteValue(error);
                    }
                    w.WriteEndObject();
                }
                // Flush every line to the OS so an ACT crash keeps the calls leading up to it.
                _file.WriteLine(line.ToString());
                _file.Flush();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                // Tracing must never stop the helper.
                _broken = true;
                Log.Warn($"Solve trace stopped: {ex.Message}");
            }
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
