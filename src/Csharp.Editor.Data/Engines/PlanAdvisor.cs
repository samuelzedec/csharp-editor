using System.Globalization;
using System.Text.RegularExpressions;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Data.Engines;

/// <summary>Pontos de atenção de um plano, iguais para os bancos: leitura completa grande, produto cartesiano e função sobre coluna.</summary>
internal static partial class PlanAdvisor
{
    public const double LargeScanRows = 10_000;

    public static IReadOnlyList<PlanWarning> Review(PlanNode root)
    {
        List<PlanWarning> warnings = [];
        Visit(root, warnings);
        return warnings;
    }

    private static void Visit(PlanNode node, List<PlanWarning> warnings)
    {
        var fullScan = node.Operation.Contains("TABLE ACCESS FULL", StringComparison.OrdinalIgnoreCase)
            || node.Operation.StartsWith("Seq Scan", StringComparison.OrdinalIgnoreCase);
        if (fullScan && node.Rows >= LargeScanRows)
        {
            var rows = node.Rows.Value.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"));
            warnings.Add(new(node.Id, $"Leitura completa de {node.Target ?? "tabela"} (cerca de {rows} linhas). Um índice nas colunas do filtro pode ajudar."));
        }

        if (node.Operation.Contains("CARTESIAN", StringComparison.OrdinalIgnoreCase) || IsUnconditionedNestedLoop(node))
            warnings.Add(new(node.Id, "Produto cartesiano: falta a condição de junção entre as tabelas."));

        if (fullScan && node.Detail is { } detail && FunctionOnColumn().IsMatch(detail))
            warnings.Add(new(node.Id, "Função sobre a coluna no filtro impede o uso de índice nessa coluna."));

        foreach (var child in node.Children)
            Visit(child, warnings);
    }

    /// <summary>Nested Loop do PostgreSQL sem filtro de junção e com o lado interno lido inteiro, sem condição.</summary>
    private static bool IsUnconditionedNestedLoop(PlanNode node) =>
        node.Operation.StartsWith("Nested Loop", StringComparison.OrdinalIgnoreCase)
        && node.Detail is null
        && node.Children.Count == 2
        && node.Children.All(child => child.Detail is null && !child.Operation.Contains("Index", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\b(UPPER|LOWER|TRUNC|TO_CHAR|TO_DATE|SUBSTR|SUBSTRING|NVL|COALESCE|DATE_TRUNC|CAST)\s*\(\s*\(?\s*""?[A-Za-z_][\w$#]*""?\s*[,)]", RegexOptions.IgnoreCase)]
    private static partial Regex FunctionOnColumn();
}