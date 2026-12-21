namespace Csharp.Editor.Protocol.Roslyn;

/// <summary>
/// Respostas de <c>workspace/configuration</c> que diferem do padrão do servidor (valores em JSON bruto).
/// </summary>
public static class RoslynConfiguration
{
    /// <summary>
    /// Erros do compilador da solução inteira, não só dos arquivos abertos: o painel de problemas
    /// precisa bater com o <c>dotnet build</c>. Analyzers continuam só nos arquivos abertos (padrão).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["csharp|background_analysis.dotnet_compiler_diagnostics_scope"] = "\"fullSolution\"",
        ["visual_basic|background_analysis.dotnet_compiler_diagnostics_scope"] = "\"fullSolution\"",
    };
}