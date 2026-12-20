namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    // The only code (besides Status/Probes.cs) allowed to make network calls, and only to loopback.
    // Every request re-checks the URL, even though LocalConfig already rejects non-loopback values.
    internal static class OllamaClient
    {
        private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(240),
        };

        public sealed record LoadedModel(String Name, Int64 VramBytes);

        private static Uri Local(Uri baseUrl, String path)
        {
            if (baseUrl == null || !baseUrl.IsLoopback || (baseUrl.Scheme != "http" && baseUrl.Scheme != "https"))
            {
                throw new InvalidOperationException("Ollama URL must be loopback");
            }
            return new Uri(baseUrl, path);
        }

        public static async Task<IReadOnlyList<LoadedModel>> LoadedAsync(Uri baseUrl, CancellationToken ct = default)
        {
            var json = await Http.GetStringAsync(Local(baseUrl, "/api/ps"), ct);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => new LoadedModel(
                    m.GetProperty("name").GetString() ?? "",
                    m.TryGetProperty("size_vram", out var v) && v.TryGetInt64(out var b) ? b : 0))
                .ToList();
        }

        public static async Task<String> ChatAsync(Uri baseUrl, String model, String system, String text, CancellationToken ct = default)
        {
            var body = JsonSerializer.Serialize(new
            {
                model,
                stream = false,
                keep_alive = "5m",                      // free the VRAM again soon after you stop writing
                options = new { temperature = 0.3, num_ctx = 8192 },
                messages = new[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = text },
                },
            });

            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(Local(baseUrl, "/api/chat"), content, ct);
            var json = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"ollama {(Int32)resp.StatusCode}");
            }
            using var doc = JsonDocument.Parse(json);
            var reply = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
            return Clean(reply);
        }

        // Drop reasoning blocks some models emit inline, and surrounding whitespace or quote fences.
        internal static String Clean(String reply)
        {
            reply = Regex.Replace(reply, @"<think>.*?</think>", "", RegexOptions.Singleline);
            reply = reply.Trim();
            if (reply.StartsWith("```", StringComparison.Ordinal) && reply.EndsWith("```", StringComparison.Ordinal) && reply.Length > 6)
            {
                reply = Regex.Replace(reply, @"^```[a-zA-Z]*\s*|\s*```$", "");
            }
            return reply.Trim();
        }
    }
}
