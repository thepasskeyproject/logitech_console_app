namespace Loupedeck.ConsoleWorkflowsPlugin
{
    // Home status keys as standalone actions. Logic: Keys/HomeKeys.cs.
    public class HomeKeysCommand : SharedKeyCommand
    {
        public HomeKeysCommand()
            : base("Home keys", "Home",
                ("home.gitlab", "GitLab / VPN status"),
                ("home.llm", "Local LLM status"),
                ("home.claude", "Claude needs you (focus terminal)"),
                ("home.logs", "Open logs"))
        {
        }
    }
}
