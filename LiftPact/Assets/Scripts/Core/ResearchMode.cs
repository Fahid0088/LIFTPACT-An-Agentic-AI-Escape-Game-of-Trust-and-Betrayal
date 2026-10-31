namespace LiftPact.Core
{
    /// <summary>
    /// Research mode (the menu's toggle, F10, or -research on the command line): the only way to the research tools, namely
    /// the world panel (F1), Agent Inspector (F2), tell menu (F3), template pacts (P), the condition selector and the
    /// HUD's experiment overlay. Normal play makes pacts and claims in dialogue. See DebugTools.ResearchTools.
    /// </summary>
    public static class ResearchMode
    {
        public static bool Enabled { get; set; } = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-research") >= 0;
    }
}
