using Csharp.Editor.Core.Agent;
using Csharp.Editor.Protocol.Agent.Mcp;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Nome das ações do Claude na linha do tempo, em português e com caminho relativo à solução. No infinitivo,
/// porque a ação aparece antes de ser aprovada e pode ser recusada.
/// </summary>
internal static class ToolCaption
{
    /// <summary>Carga sob demanda de ferramentas, interna do Claude Code: não interessa ao usuário.</summary>
    public const string ToolSearch = "ToolSearch";

    private const string IdePrefix = $"mcp__{McpServer.Name}__";

    /// <summary>Ferramenta da própria IDE: só consulta a análise do código, nunca altera arquivo.</summary>
    public static bool IsIdeTool(string tool) => tool.StartsWith(IdePrefix, StringComparison.Ordinal);

    public static string VerbFor(string tool) => tool switch
    {
        $"{IdePrefix}diagnostics" => "Conferir erros e avisos",
        $"{IdePrefix}definition" => "Ir à definição",
        $"{IdePrefix}hover" => "Ver o tipo",
        $"{IdePrefix}references" => "Procurar usos",
        $"{IdePrefix}implementations" => "Procurar implementações",
        $"{IdePrefix}symbols" => "Procurar símbolo",
        $"{IdePrefix}db_connections" => "Ver as conexões de banco",
        $"{IdePrefix}db_find_objects" => "Procurar no banco",
        $"{IdePrefix}db_describe_table" => "Ver a tabela",
        $"{IdePrefix}db_query" => "Consultar o banco",
        $"{IdePrefix}db_explain" => "Ver o plano",
        "Read" => "Ler",
        "Edit" or "MultiEdit" or "NotebookEdit" => "Editar",
        "Write" => "Gravar",
        "Bash" or "PowerShell" => "Executar",
        "BashOutput" or "TaskOutput" => "Conferir a saída",
        "Grep" => "Buscar",
        "Glob" or "LS" => "Listar",
        "WebFetch" => "Abrir",
        "WebSearch" => "Pesquisar",
        "Task" or "Agent" => "Delegar",
        "TodoWrite" or "TaskCreate" or "TaskUpdate" or "TaskList" or "TaskGet" => "Organizar as tarefas",
        "Skill" => "Usar a skill",
        "AskUserQuestion" => "Perguntar",
        "EnterPlanMode" => "Planejar",
        "ExitPlanMode" => "Apresentar o plano",
        _ when tool.StartsWith("mcp__", StringComparison.Ordinal) => $"Usar {tool[5..].Replace("__", " › ", StringComparison.Ordinal)}",
        _ => $"Usar {tool}",
    };

    public static string? TargetFor(AgentToolCall call, string? root) =>
        call.FilePath is { } path ? Relative(path, root) : call.Detail?.ReplaceLineEndings(" ");

    public static string Relative(string path, string? root)
    {
        if (root is null)
            return path;

        var relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
    }
}