using System;
using System.Collections.Generic;
using BepInEx.Logging;
using BlueprintPlus.Config;
using BlueprintPlus.Core;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Real-time feature gate for the built-in decoration blueprint support.
    /// Every selection / preview / paste write path checks this property at call time.
    /// </summary>
    internal static class DecorationGate
    {
        internal static bool Active =>
            ModConfig.DecorationBlueprint != null &&
            ModConfig.DecorationBlueprint.Value &&
            RuntimeState.WorldEditsAllowed;
    }

    /// <summary>
    /// Dedicated logging front for the decoration subsystem. Every line carries the
    /// [DecorationBlueprint] prefix so it can be filtered from BepInEx logs.
    /// </summary>
    internal static class DecorationLog
    {
        private static readonly HashSet<string> SeenKeys = new HashSet<string>();
        private static readonly object Gate = new object();

        private static ManualLogSource Source
        {
            get
            {
                try { return BlueprintPlusPlugin.Log; }
                catch { return null; }
            }
        }

        internal static void Info(string message)
        {
            try
            {
                ManualLogSource log = Source;
                if (log != null) log.LogInfo("[DecorationBlueprint] " + message);
            }
            catch { }
        }

        internal static void Warn(string message)
        {
            try
            {
                ManualLogSource log = Source;
                if (log != null) log.LogWarning("[DecorationBlueprint] " + message);
            }
            catch { }
        }

        internal static void WarnOnce(string key, string message)
        {
            bool first;
            lock (Gate)
            {
                if (SeenKeys.Count > 256) SeenKeys.Clear();
                first = SeenKeys.Add(key ?? message ?? string.Empty);
            }
            if (first) Warn(message);
        }

        internal static void Error(string message, Exception exception = null)
        {
            try
            {
                ManualLogSource log = Source;
                if (log == null) return;
                if (exception == null) log.LogError("[DecorationBlueprint] " + message);
                else log.LogError("[DecorationBlueprint] " + message + ": " + exception);
            }
            catch { }
        }

        internal static void ErrorOnce(string key, string message, Exception exception = null)
        {
            bool first;
            lock (Gate)
            {
                if (SeenKeys.Count > 256) SeenKeys.Clear();
                first = SeenKeys.Add(key ?? message ?? string.Empty);
            }
            if (first) Error(message, exception);
        }

        internal static void ClearRateLimit()
        {
            lock (Gate) { SeenKeys.Clear(); }
        }
    }
}
