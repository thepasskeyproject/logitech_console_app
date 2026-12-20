namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.Diagnostics;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;

    // The only way a key can start a process that isn't a fixed, compiled-in Windows call.
    //
    // Rules, all enforced here on every run (the manifest is re-read and re-validated each time):
    //  * The action id must be listed in %USERPROFILE%\ConsoleActions\actions\manifest.json.
    //  * The script is a bare file name inside that folder (no paths), with a fixed extension per runner.
    //  * The script's SHA-256 must match the hash pinned in the manifest. The manifest lives in the repo,
    //    so any script change shows up in git as a hash change.
    //  * Runners are a closed set: "powershell" (.ps1) or "wsl-bash" (.sh). No shell strings.
    //  * Arguments come only from the manifest (static) and must match a strict character set; they are
    //    passed as an argument list, never concatenated into a command line by us.
    //  * One runtime parameter type exists: "repo". The value must be a plain id AND be in the current
    //    repo list (checked by the caller's validator); the script maps it to a path from its own config.
    //  * One run per action at a time: presses while it runs are ignored (and audited as such).
    // Privacy: PluginLog goes to the Logi Plugin Service log folder, which the vendor's crash reporting
    // may collect. Write only fixed text and exception TYPES there. Details (repo ids, output, paths)
    // belong in AuditLog / run logs under %USERPROFILE%\ConsoleActions, which never leave this machine.
    internal sealed class ScriptRunner
    {
        private static readonly Regex ActionId = new(@"^[a-z0-9][a-z0-9-]{0,39}$");
        private static readonly Regex ScriptName = new(@"^[A-Za-z0-9_-]{1,60}\.(ps1|sh)$");
        private static readonly Regex SafeArg = new(@"^[A-Za-z0-9_.:/=@+-]{0,200}$");
        private static readonly Regex Sha256 = new(@"^[0-9a-f]{64}$");
        private static readonly Regex Ipv4 = new(@"^(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])(\.(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])){3}$");

        // Parameter types a manifest entry may declare, each with the only shape its value may take.
        // repo: an id from the repo list. lab-target: an IPv4 literal from the lab allowlist.
        private static Boolean ParamShapeOk(String type, String value) => type switch
        {
            "repo" => ActionId.IsMatch(value),
            "lab-target" => Ipv4.IsMatch(value) && LabAllowlist.IsLabAddress(value),   // private lab ranges only, whatever the caller says
            _ => false,
        };

        private readonly ConcurrentDictionary<String, Boolean> _running = new();
        private readonly Func<LocalConfig> _config;

        public ScriptRunner(Func<LocalConfig> config) => this._config = config;

        public sealed record ManifestAction(String Id, String Label, String Script, String Runner, String Sha256, String[] Args, Int32 TimeoutSeconds, String Param, Boolean Quiet);

        // Output = stdout only, capped; used by status actions that return JSON.
        public sealed record RunResult(Boolean Ok, Int32? ExitCode, String Reason, String Output = null, String RunLog = null);

        private const Int32 MaxOutput = 512 * 1024;

        public Boolean IsRunning(String id) => this._running.ContainsKey(id);

        // Lists the actions that pass validation, for building key parameters.
        public static IReadOnlyList<ManifestAction> LoadManifest(out String error)
        {
            error = null;
            var list = new List<ManifestAction>();
            try
            {
                if (!File.Exists(Paths.Manifest))
                {
                    error = "no manifest";
                    return list;
                }
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.Manifest));
                foreach (var a in doc.RootElement.GetProperty("actions").EnumerateArray())
                {
                    var action = new ManifestAction(
                        Id: a.GetProperty("id").GetString(),
                        Label: a.TryGetProperty("label", out var l) ? l.GetString() : null,
                        Script: a.GetProperty("script").GetString(),
                        Runner: a.GetProperty("runner").GetString(),
                        Sha256: a.GetProperty("sha256").GetString()?.ToLowerInvariant(),
                        Args: a.TryGetProperty("args", out var args) ? args.EnumerateArray().Select(x => x.GetString()).ToArray() : Array.Empty<String>(),
                        TimeoutSeconds: a.TryGetProperty("timeoutSeconds", out var t) && t.TryGetInt32(out var ts) ? Math.Clamp(ts, 1, 600) : 60,
                        Param: a.TryGetProperty("param", out var pr) ? pr.GetString() : null,
                        // "failures": routine polls only audit when something goes wrong.
                        Quiet: a.TryGetProperty("audit", out var au) && au.GetString() == "failures");

                    if (Validate(action) is { } problem)
                    {
                        PluginLog.Warning($"Manifest entry '{action.Id}' rejected: {problem}");
                        continue;
                    }
                    if (list.Any(x => x.Id == action.Id))
                    {
                        PluginLog.Warning($"Manifest entry '{action.Id}' is duplicated; keeping the first.");
                        continue;
                    }
                    list.Add(action);
                }
            }
            catch (Exception ex)
            {
                error = "manifest unreadable";
                PluginLog.Error($"Could not read manifest.json: {ex.GetType().Name}");
            }
            return list;
        }

        private static String Validate(ManifestAction a)
        {
            if (a.Id == null || !ActionId.IsMatch(a.Id)) return "bad id";
            if (a.Script == null || !ScriptName.IsMatch(a.Script)) return "bad script name";
            if (a.Runner == "powershell" && !a.Script.EndsWith(".ps1", StringComparison.Ordinal)) return "powershell runner needs .ps1";
            if (a.Runner == "wsl-bash" && !a.Script.EndsWith(".sh", StringComparison.Ordinal)) return "wsl-bash runner needs .sh";
            if (a.Runner != "powershell" && a.Runner != "wsl-bash") return "unknown runner";
            if (a.Sha256 == null || !Sha256.IsMatch(a.Sha256)) return "missing or malformed sha256";
            if (a.Args.Any(x => x == null || !SafeArg.IsMatch(x))) return "unsafe argument";
            if (a.Param != null && a.Param != "repo" && a.Param != "lab-target") return "unknown param type";
            return null;
        }

        public async Task<RunResult> RunAsync(String id, String param = null, Func<String, Boolean> paramAllowed = null)
        {
            var auditName = param == null ? $"run:{id}" : $"run:{id}:{param}";

            // Re-resolve against the manifest on disk every time: a key only holds an id, never a command.
            var action = LoadManifest(out var manifestError).FirstOrDefault(a => a.Id == id);
            if (action == null)
            {
                AuditLog.Write(auditName, "refused", detail: manifestError ?? "not in manifest");
                return new RunResult(false, null, "not allowed");
            }

            // A parameter is accepted only where the manifest declares one, and only a known value.
            if ((action.Param == null) != (param == null)
                || (param != null && (!ParamShapeOk(action.Param, param) || paramAllowed == null || !paramAllowed(param))))
            {
                AuditLog.Write(auditName, "refused", detail: "parameter not allowed");
                return new RunResult(false, null, "not allowed");
            }

            if (!this._running.TryAdd(id, true))
            {
                AuditLog.Write(auditName, "ignored", detail: "already running");
                return new RunResult(false, null, "busy");
            }

            var sw = Stopwatch.StartNew();
            try
            {
                var scriptPath = Path.GetFullPath(Path.Combine(Paths.Actions, action.Script));
                if (!scriptPath.StartsWith(Path.GetFullPath(Paths.Actions) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(scriptPath))
                {
                    AuditLog.Write(auditName, "refused", detail: "script missing");
                    return new RunResult(false, null, "missing");
                }

                // Hash what we are about to run, and hold the file open without write/delete sharing until
                // the process exits, so it can't be swapped between the hash check and the run.
                using var scriptLock = new FileStream(scriptPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var actual = Convert.ToHexString(SHA256.HashData(scriptLock)).ToLowerInvariant();
                if (actual != action.Sha256)
                {
                    AuditLog.Write(auditName, "refused", detail: $"sha256 mismatch (manifest {action.Sha256[..12]}…, file {actual[..12]}…)");
                    return new RunResult(false, null, "hash");
                }

                var psi = this.BuildStartInfo(action, scriptPath);
                if (param != null)
                {
                    psi.ArgumentList.Add(param);
                }
                using var proc = new Process { StartInfo = psi };
                var output = new StringBuilder();
                var stdout = new StringBuilder();
                proc.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null) return;
                    lock (output)
                    {
                        output.AppendLine(e.Data);
                        if (stdout.Length < MaxOutput) stdout.AppendLine(e.Data);
                    }
                };
                proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine("ERR " + e.Data); };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(action.TimeoutSeconds));
                try
                {
                    await proc.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
                    var log = WriteRunLog(id, output.ToString() + "\n[timed out]");
                    AuditLog.Write(auditName, "timeout", null, sw.ElapsedMilliseconds, log);
                    return new RunResult(false, null, "timeout");
                }

                var ok = proc.ExitCode == 0;
                String runLog = null;
                if (!ok || !action.Quiet)
                {
                    runLog = WriteRunLog(param == null ? id : $"{id}-{param}", output.ToString());
                    AuditLog.Write(auditName, ok ? "ok" : "failed", proc.ExitCode, sw.ElapsedMilliseconds, runLog);
                }
                String text;
                lock (output) text = stdout.ToString();
                return new RunResult(ok, proc.ExitCode, ok ? null : LastReason(output.ToString()) ?? $"exit {proc.ExitCode}", text, runLog);
            }
            catch (Exception ex)
            {
                PluginLog.Error($"Run failed: {ex.GetType().Name}");
                AuditLog.Write(auditName, "error", null, sw.ElapsedMilliseconds, ex.GetType().Name);
                return new RunResult(false, null, "error");
            }
            finally
            {
                this._running.TryRemove(id, out _);
            }
        }

        private ProcessStartInfo BuildStartInfo(ManifestAction action, String scriptPath)
        {
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Paths.Actions,
            };

            if (action.Runner == "powershell")
            {
                psi.FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath })
                {
                    psi.ArgumentList.Add(a);
                }
            }
            else
            {
                // --exec runs bash directly, with no intermediate Linux shell parsing our arguments.
                psi.FileName = Path.Combine(Environment.SystemDirectory, "wsl.exe");
                foreach (var a in new[] { "-d", this._config().WslDistro, "--exec", "/bin/bash", Paths.ToWslPath(scriptPath) })
                {
                    psi.ArgumentList.Add(a);
                }
            }

            foreach (var arg in action.Args)
            {
                psi.ArgumentList.Add(arg);
            }
            return psi;
        }

        private static String WriteRunLog(String id, String text)
        {
            try
            {
                Directory.CreateDirectory(Paths.RunLogs);
                var path = Path.Combine(Paths.RunLogs, $"{DateTime.Now:yyyyMMdd-HHmmss}-{id}.log");
                File.WriteAllText(path, text);
                return Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"Could not write run log: {ex.GetType().Name}");
                return null;
            }
        }

        // Scripts can report a one-word reason for the key by printing "REASON: <word>" as their last such line.
        private static String LastReason(String output)
        {
            var match = Regex.Matches(output, @"^REASON:\s*([A-Za-z0-9?!._ -]{1,16})\s*$", RegexOptions.Multiline).LastOrDefault();
            return match?.Groups[1].Value.Trim();
        }
    }
}
