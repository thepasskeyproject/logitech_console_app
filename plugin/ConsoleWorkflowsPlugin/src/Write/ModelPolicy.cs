namespace Loupedeck.ConsoleWorkflowsPlugin
{
    using System;
    using System.Text.RegularExpressions;

    // Which local models the Write tools may use. Compiled in, so config can only choose among them:
    // US-made open-weight families only (Meta Llama, OpenAI gpt-oss, AI2 OLMo, NVIDIA Nemotron,
    // Google Gemma, Microsoft Phi, IBM Granite). No Qwen or other Chinese-made models. Models whose
    // origin isn't established are refused until added here deliberately.
    internal static class ModelPolicy
    {
        public const String DefaultModel = "llama3.1:8b";

        private static readonly String[] UsFamilies = { "llama", "gpt-oss", "olmo", "nemotron", "gemma", "phi", "granite" };
        private static readonly Regex ModelName = new(@"^[a-z0-9][a-z0-9._-]{0,60}(:[a-z0-9._-]{1,40})?$");

        public static Boolean IsAllowed(String model) =>
            !String.IsNullOrEmpty(model)
            && ModelName.IsMatch(model)
            && UsFamilies.Any(f => model.StartsWith(f, StringComparison.Ordinal));

        public static Boolean IsEmbedding(String model) => model.Contains("embed", StringComparison.OrdinalIgnoreCase);

        // Loading our model is only "free" if it's already loaded or nothing else is.
        // Otherwise it may evict another session's model (e.g. a local Claude session or a chat
        // service), so the key asks for a confirming second press.
        public static Boolean NeedsLoadConfirm(String model, IReadOnlyList<OllamaClient.LoadedModel> loaded)
        {
            var norm = Normalize(model);
            if (loaded.Any(m => Normalize(m.Name) == norm))
            {
                return false;
            }
            return loaded.Any(m => !IsEmbedding(m.Name));
        }

        private static String Normalize(String name) => name.Contains(':') ? name : name + ":latest";
    }
}
