using System.Text.Json;

using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.Protocol.Agent.Mcp.Code;

internal sealed class DefinitionTool(LanguageFeatures language, CodeLookup lookup) : IMcpTool
{
    public string Name => "definition";

    public string Description => "Onde um símbolo C# é declarado, pela análise do Roslyn (resolve sobrecarga, herança e tipos de pacotes). Prefira a buscar o nome com Grep.";

    public string InputSchema => CodeLookup.SymbolSchema;

    public bool IsReadOnly => true;

    public Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => lookup.QueryAsync(
        arguments,
        language.DefinitionAsync,
        locations => locations.Count > 0,
        (locations, target) => lookup.DescribeAsync(locations, $"Definição de {target}:", cancellationToken),
        cancellationToken);
}

internal sealed class HoverTool(LanguageFeatures language, CodeLookup lookup) : IMcpTool
{
    public string Name => "hover";

    public string Description => "Tipo, assinatura completa e documentação de um símbolo C#, inclusive de pacotes e do .NET. Use para conferir uma API em vez de supor.";

    public string InputSchema => CodeLookup.SymbolSchema;

    public bool IsReadOnly => true;

    public Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => lookup.QueryAsync(
        arguments,
        language.HoverAsync,
        info => info is { Text.Length: > 0 },
        (info, target) => Task.FromResult($"{target}\n\n{info!.Text}"),
        cancellationToken);
}

internal sealed class ReferencesTool(LanguageFeatures language, CodeLookup lookup) : IMcpTool
{
    public string Name => "references";

    public string Description => "Todos os usos de um símbolo C# na solução, com a declaração. Exato: não confunde nomes iguais nem comentários. Use antes de renomear, remover ou mudar uma assinatura.";

    public string InputSchema => CodeLookup.SymbolSchema;

    public bool IsReadOnly => true;

    public Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => lookup.QueryAsync(
        arguments,
        language.ReferencesAsync,
        locations => locations.Count > 0,
        (locations, target) => lookup.DescribeAsync(locations, $"{locations.Count} referência(s) de {target}, com a declaração:", cancellationToken),
        cancellationToken);
}

internal sealed class ImplementationsTool(LanguageFeatures language, CodeLookup lookup) : IMcpTool
{
    public string Name => "implementations";

    public string Description => "Classes que implementam uma interface, ou membros que implementam ou sobrescrevem outro, em C#.";

    public string InputSchema => CodeLookup.SymbolSchema;

    public bool IsReadOnly => true;

    public Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken) => lookup.QueryAsync(
        arguments,
        language.ImplementationsAsync,
        locations => locations.Count > 0,
        (locations, target) => lookup.DescribeAsync(locations, $"{locations.Count} implementação(ões) de {target}:", cancellationToken),
        cancellationToken);
}