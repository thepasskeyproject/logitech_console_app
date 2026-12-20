namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.IO;
    using System.Text.Json;

    // Append-only local audit log: one JSON line per action, one file per month.
    //   {"ts":"2026-12-19T19:30:00.000-06:00","action":"run:selftest","outcome":"ok","exitCode":0,"durationMs":412,"detail":"..."}
    internal static class AuditLog
    {
        private static readonly Object Gate = new();

        public static void Write(String action, String outcome, Int32? exitCode = null, Int64? durationMs = null, String detail = null)
        {
            var line = JsonSerializer.Serialize(new
            {
                ts = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"),
                action,
                outcome,
                exitCode,
                durationMs,
                detail = Truncate(detail, 500),
            });

            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Paths.Logs);
                    File.AppendAllText(Path.Combine(Paths.Logs, $"audit-{DateTime.Now:yyyy-MM}.jsonl"), line + "\n");
                }
            }
            catch (Exception ex)
            {
                // Never let logging take down a key, but make the failure visible in the plugin log.
                PluginLog.Error($"Audit log write failed: {ex.GetType().Name}");
            }
        }

        private static String Truncate(String s, Int32 max) =>
            s == null || s.Length <= max ? s : s.Substring(0, max) + "…";
    }
}
