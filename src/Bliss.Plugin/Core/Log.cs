using System;
using System.Collections.Generic;
using BepInEx.Logging;

namespace Bliss.Core
{
    public static class Log
    {
        private static ManualLogSource _src;
        private static readonly HashSet<string> _seen = new HashSet<string>();

        internal static void Init(ManualLogSource src) => _src = src;

        internal static Action<string> Problem;

        public static void Info(string msg) => _src?.LogInfo(msg);

        internal static bool Verbose;
        public static void Detail(string msg) { if (Verbose) _src?.LogInfo(msg); }
        public static void Warn(string msg) { _src?.LogWarning(msg); Problem?.Invoke(msg); }
        public static void Error(string msg) { _src?.LogError(msg); Problem?.Invoke(msg); }

        public static void ErrorOnce(string key, Exception ex)
        {
            if (_seen.Add(key + "|" + ex.GetType().Name + "|" + ex.Message))
            {
                _src?.LogError($"[{key}] {ex}");
                Problem?.Invoke($"{key}: {ex.Message}");
            }
        }
    }
}
