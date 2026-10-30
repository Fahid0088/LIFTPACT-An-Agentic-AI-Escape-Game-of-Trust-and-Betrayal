namespace LiftPact.Core
{
    /// <summary>
    /// Research mode (F10, or -research on the command line): keeps the research-only tools that normal play no longer
    /// needs, such as the template pact menu (P). Normal play makes pacts and claims in dialogue. The Agent Inspector
    /// (F2) and debug panels stay available in both modes for the course demo.
    /// </summary>
    public static class ResearchMode
    {
        public static bool Enabled { get; set; } = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-research") >= 0;
    }
}
