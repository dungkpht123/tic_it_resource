namespace Agent.Prompt;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\TIC-IT-Resource-Agent-Prompt", out var created);
        if (!created) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new PromptForm());
    }
}
