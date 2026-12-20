namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System.Security.Cryptography;
    using System.Text.Json;

    // Acceptance: "A command that isn't in manifest.json cannot be run from any key or config change."
    internal static class Program
    {
        private static Int32 _failed;

        private static async Task<Int32> Main()
        {
            var root = Path.Combine(Path.GetTempPath(), "cw-tests-" + Guid.NewGuid().ToString("N")[..8]);
            Paths.Root = root;
            Paths.EnsureCreated();
            var marker = Path.Combine(root, "pwned.txt");
            try
            {
                var runner = new ScriptRunner(() => new LocalConfig());

                WriteScript("ok.ps1", "Write-Output hi; exit 0");
                WriteScript("fail.ps1", "Write-Output 'REASON: conflict'; exit 3");
                WriteScript("slow.ps1", "Start-Sleep -Seconds 3; exit 0");
                WriteScript("evil.ps1", $"Set-Content '{marker}' x");
                File.WriteAllText(Path.Combine(root, "outside.ps1"), $"Set-Content '{marker}' x");

                WriteManifest(
                    Entry("ok", "ok.ps1"),
                    Entry("fail", "fail.ps1"),
                    Entry("slow", "slow.ps1"),
                    Entry("tampered", "evil.ps1", sha: new String('a', 64)),
                    Entry("traversal", "..\\outside.ps1"),
                    Entry("badrunner", "ok.ps1", runner: "cmd"),
                    Entry("badarg", "ok.ps1", args: new[] { "a; Set-Content pwned x" }),
                    Entry("mismatch-ext", "ok.ps1", runner: "wsl-bash"));

                var listed = ScriptRunner.LoadManifest(out _).Select(a => a.Id).ToArray();
                Check("only valid entries are listed", listed.SequenceEqual(new[] { "ok", "fail", "slow", "tampered" }), String.Join(",", listed));

                var r = await runner.RunAsync("ok");
                Check("allowlisted script runs", r.Ok && r.ExitCode == 0);

                r = await runner.RunAsync("fail");
                Check("failure reports script reason", !r.Ok && r.ExitCode == 3 && r.Reason == "conflict", r.Reason);

                r = await runner.RunAsync("not-in-manifest");
                Check("unknown id refused", !r.Ok && r.Reason == "not allowed");

                foreach (var id in new[] { "traversal", "badrunner", "badarg", "mismatch-ext" })
                {
                    r = await runner.RunAsync(id);
                    Check($"invalid entry '{id}' refused", !r.Ok && r.Reason == "not allowed");
                }

                r = await runner.RunAsync("tampered");
                Check("hash mismatch refused", !r.Ok && r.Reason == "hash");

                // Edit a script after pinning: must refuse.
                File.AppendAllText(Path.Combine(Paths.Actions, "ok.ps1"), $"\nSet-Content '{marker}' x");
                r = await runner.RunAsync("ok");
                Check("script edited after pinning refused", !r.Ok && r.Reason == "hash");

                // Five fast presses = one run.
                var presses = Enumerable.Range(0, 5).Select(_ => runner.RunAsync("slow")).ToArray();
                var results = await Task.WhenAll(presses);
                Check("5 rapid presses -> 1 run", results.Count(x => x.Ok) == 1 && results.Count(x => x.Reason == "busy") == 4);

                // The script file is locked against writes while it runs.
                var running = runner.RunAsync("slow");
                await Task.Delay(500);
                Boolean writeBlocked;
                try { File.AppendAllText(Path.Combine(Paths.Actions, "slow.ps1"), "#"); writeBlocked = false; }
                catch (IOException) { writeBlocked = true; }
                await running;
                Check("script is write-locked during run", writeBlocked);

                Check("no refused script ever executed", !File.Exists(marker));

                // Runtime parameter ("repo"): only where declared, only known values, safe charset.
                WriteScript("echo.ps1", "Write-Output \"arg=$($args[0])\"; exit 0");
                WriteScript("quiet.ps1", "exit 0");
                WriteScript("quietfail.ps1", "exit 2");
                WriteManifest(
                    Entry("echo", "echo.ps1", param: "repo"),
                    Entry("plain", "echo.ps1"),
                    Entry("quiet", "quiet.ps1", audit: "failures"),
                    Entry("quietfail", "quietfail.ps1", audit: "failures"),
                    Entry("badparam", "echo.ps1", param: "path"));
                Func<String, Boolean> known = x => x is "gui" or "pqc";
                r = await runner.RunAsync("echo", "gui", known);
                Check("declared param with known value runs and arrives as an argument", r.Ok && r.Output.Contains("arg=gui"), r.Output);
                r = await runner.RunAsync("echo", "other", known);
                Check("unknown repo id refused", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("echo", "gui;calc", x => true);
                Check("param with unsafe characters refused even if validator says yes", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("echo", null, known);
                Check("declared param missing refused", !r.Ok && r.Reason == "not allowed");
                r = await runner.RunAsync("plain", "gui", known);
                Check("param on an action without one refused", !r.Ok && r.Reason == "not allowed");
                Check("unknown param type rejected from manifest", !ScriptRunner.LoadManifest(out _).Any(x => x.Id == "badparam"));

                var before = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                await runner.RunAsync("quiet");
                var afterQuiet = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                await runner.RunAsync("quietfail");
                var afterFail = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single()).Length;
                Check("quiet action: success not audited, failure audited", afterQuiet == before && afterFail == before + 1);

                // Data stays local: no code outside the two probes may open network connections, and no
                // URL literal anywhere may point off this machine.
                var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src"));
                var offenders = new List<String>();
                foreach (var file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
                {
                    var text = File.ReadAllText(file);
                    var rel = Path.GetRelativePath(src, file);
                    if (rel != Path.Combine("Status", "Probes.cs") && System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(HttpClient|TcpClient|Socket|WebClient|WebSocket|Dns\.)"))
                        offenders.Add(rel + " (network API)");
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"https?://[^\s""')]+"))
                        if (!m.Value.StartsWith("http://127.0.0.1") && !m.Value.StartsWith("http://localhost"))
                            offenders.Add($"{rel} ({m.Value})");
                }
                Check("no network use outside Probes.cs and no non-loopback URLs in plugin code", offenders.Count == 0, String.Join("; ", offenders));

                // Config: non-loopback Ollama URL and junk hostnames are ignored.
                Directory.CreateDirectory(Paths.Config);
                File.WriteAllText(Paths.LocalConfig, JsonSerializer.Serialize(new { gitlabHost = "evil.com; rm -rf /", ollamaUrl = "http://10.0.0.5:11434", wslDistro = "Ubuntu && calc" }));
                var cfg = LocalConfig.Load();
                Check("bad host rejected", cfg.GitLabHost == null);
                Check("remote Ollama URL rejected", cfg.OllamaUrl.IsLoopback);
                Check("bad distro rejected", cfg.WslDistro == "Ubuntu");

                var audit = File.ReadAllLines(Directory.GetFiles(Paths.Logs, "audit-*.jsonl").Single());
                Check("every attempt audited", audit.Length >= 14, $"{audit.Length} lines");
                Check("audit has refusals", audit.Count(l => l.Contains("\"refused\"")) >= 6);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
            }

            Console.WriteLine(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
            return _failed == 0 ? 0 : 1;
        }

        private static void WriteScript(String name, String body) => File.WriteAllText(Path.Combine(Paths.Actions, name), body);

        private static Object Entry(String id, String script, String runner = "powershell", String sha = null, String[] args = null, String param = null, String audit = null)
        {
            var path = Path.Combine(Paths.Actions, script);
            sha ??= File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() : new String('0', 64);
            return new { id, script, runner, sha256 = sha, args = args ?? Array.Empty<String>(), timeoutSeconds = 20, param, audit };
        }

        private static void WriteManifest(params Object[] actions) =>
            File.WriteAllText(Paths.Manifest, JsonSerializer.Serialize(new { actions }));

        private static void Check(String name, Boolean ok, String detail = null)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail == null || ok ? "" : $"  ({detail})")}");
            if (!ok) _failed++;
        }
    }
}
