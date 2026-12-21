using System.Text;
using System.Text.Json;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Diagnostics;

namespace Csharp.Editor.Protocol.Agent.Mcp.Code;

internal sealed class DiagnosticsTool(DiagnosticsFeature diagnostics, CodeLookup lookup) : IMcpTool
{
    private const int MaxItems = 100;

    public string Name => "diagnostics";

    public string Description => "Erros e avisos atuais do compilador C# e dos analisadores, de um arquivo ou da solução inteira, sem compilar. Use depois de editar para conferir o resultado; é bem mais rápido que dotnet build.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "file": { "type": "string", "description": "Caminho do arquivo, relativo à solução ou absoluto. Sem ele, a solução inteira." },
            "errorsOnly": { "type": "boolean", "description": "Deixa os avisos de fora." }
          }
        }
        """;

    public bool IsReadOnly => true;

    /// <summary>Tempo para uma gravação em disco chegar ao servidor, e o máximo que o agente espera pela análise.</summary>
    internal TimeSpan Settle { get; init; } = TimeSpan.FromMilliseconds(500);
    internal TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(20);

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (await lookup.WaitUntilReadyAsync(cancellationToken).ConfigureAwait(false) is { } reason)
            return new McpToolResult(reason, IsError: true);

        DocumentUri? only = null;
        if (arguments.String("file") is { Length: > 0 } file)
        {
            var path = lookup.FullPath(file);
            if (!File.Exists(path))
                return new McpToolResult($"Arquivo não encontrado: {file}", IsError: true);

            only = DocumentUri.FromFilePath(path);
        }

        var isSettled = await diagnostics.RefreshAsync(Settle, Limit, cancellationToken).ConfigureAwait(false);
        var least = arguments.Boolean("errorsOnly") ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        var found = diagnostics.Snapshot()
            .Where(pair => only is null || pair.Key == only)
            .SelectMany(pair => pair.Value)
            .Where(diagnostic => diagnostic.Severity <= least)
            .OrderBy(diagnostic => diagnostic.Severity)
            .ThenBy(diagnostic => diagnostic.Uri.Value, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.Range.Start.Line)
            .ToList();
        return new McpToolResult(Describe(found, only is { } uri ? $"em {lookup.Relative(uri)}" : "na solução", least, isSettled));
    }

    private string Describe(IReadOnlyList<EditorDiagnostic> found, string scope, DiagnosticSeverity least, bool isSettled)
    {
        var output = new StringBuilder();
        if (!isSettled)
            output.Append("Atenção: a análise ainda está em andamento e este resultado pode estar desatualizado.\n");

        if (found.Count == 0)
            return output.Append(least == DiagnosticSeverity.Error ? "Nenhum erro" : "Nenhum erro nem aviso").Append(' ').Append(scope).Append('.').ToString();

        var summary = DiagnosticSummary.From(found);
        output.Append(summary.Errors).Append(" erro(s) e ").Append(summary.Warnings).Append(" aviso(s) ").Append(scope).Append(':');
        foreach (var diagnostic in found.Take(MaxItems))
        {
            output.Append('\n').Append(lookup.Relative(diagnostic.Uri))
                .Append(':').Append(diagnostic.Range.Start.Line + 1).Append(':').Append(diagnostic.Range.Start.Character + 1)
                .Append(diagnostic.Severity == DiagnosticSeverity.Error ? ": erro " : ": aviso ")
                .Append(diagnostic.Code).Append(": ").Append(diagnostic.Message);
        }

        if (found.Count > MaxItems)
            output.Append("\n… e mais ").Append(found.Count - MaxItems).Append('.');

        return output.ToString();
    }
}