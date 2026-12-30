using Advanced_Combat_Tracker;
using System;

namespace CraftZeroExtension
{
    // Writes to ACT's own log so messages show up next to other plugin output.
    internal static class Log
    {
        private const string Prefix = "[CraftZeroExtension] ";

        public static void Info(string message) => Write("INFO", message);

        public static void Warn(string message) => Write("WARN", message);

        public static void Error(string message) => Write("ERROR", message);

        private static void Write(string level, string message)
        {
            try
            {
                ActGlobals.oFormActMain?.WriteInfoLog($"{Prefix}{level}: {message}");
            }
            catch (Exception)
            {
                // Logging must never break the caller, for example during ACT shutdown.
            }
        }
    }
}
