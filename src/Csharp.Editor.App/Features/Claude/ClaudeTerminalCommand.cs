namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Linha digitada no shell para abrir o Claude Code interativo (comando <c>claude.openInTerminal</c>).
/// Com o caminho encontrado, ele vai entre aspas no formato do shell; sem ele, fica o <c>claude</c> do PATH.
/// </summary>
internal static class ClaudeTerminalCommand
{
    public const string TabTitle = "Claude";

    public static string For(string shellName, string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
            return "claude\r";

        return shellName.ToLowerInvariant() switch
        {
            "pwsh" or "powershell" => $"& '{executable.Replace("'", "''", StringComparison.Ordinal)}'\r",
            "cmd" => $"\"{executable}\"\r",
            _ => $"'{executable.Replace("'", "'\\''", StringComparison.Ordinal)}'\r",
        };
    }
}