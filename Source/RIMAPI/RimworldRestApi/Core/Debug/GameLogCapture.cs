using System;
using UnityEngine;

namespace RIMAPI.Core
{
    public static class GameLogCapture
    {
        private static readonly object gate = new object();
        private static bool initialized;
        public static GameLogBuffer Buffer { get; } = new GameLogBuffer();

        // Subscribe once per process, not per API server or loaded save. In 1.7
        // this callback also receives Waylith's engine logging through its bridge.
        public static void Initialize()
        {
            lock (gate)
            {
                if (initialized) return;
                Application.logMessageReceivedThreaded += OnLog;
                initialized = true;
            }
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            try
            {
                string level = type == LogType.Warning ? "warning" :
                    type == LogType.Error || type == LogType.Exception || type == LogType.Assert ? "error" : "info";
                Buffer.Append(level, message, stackTrace, Environment.CurrentManagedThreadId);
            }
            catch
            {
                // Log callbacks may run off-thread. Never access Verse state or log
                // a failure here: either would risk recursive logging or a deadlock.
            }
        }
    }
}
