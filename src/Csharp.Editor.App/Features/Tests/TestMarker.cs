using AvaloniaEdit.Document;

using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>
/// Teste (método) ou classe de testes marcado na margem do editor, a partir das lentes do Roslyn. Fica preso
/// à linha por uma âncora, para acompanhar as edições até a próxima resposta do servidor.
/// </summary>
internal sealed class TestMarker(TextAnchor anchor, string filePath, string? @namespace, string className, string? methodName)
{
    public string FilePath { get; } = filePath;
    public string? Namespace { get; } = @namespace;
    public string ClassName { get; } = className;

    /// <summary>Método de teste; <see langword="null"/> quando o marcador é da classe.</summary>
    public string? MethodName { get; } = methodName;

    public bool IsClass => MethodName is null;

    /// <summary>Linha atual (a partir de 1), ou <see langword="null"/> se o trecho foi apagado.</summary>
    public int? Line => anchor.IsDeleted ? null : anchor.Line;

    /// <summary>Resultado da última execução dos testes do marcador.</summary>
    public TestOutcome Outcome { get; set; } = TestOutcome.NotRun;

    public string DisplayName => MethodName is null ? ClassName : $"{ClassName}.{MethodName}";

    /// <summary>O teste descoberto pelo runner pertence a este marcador (mesmo método/classe e arquivo).</summary>
    public bool Matches(DiscoveredTest test)
    {
        if (MethodName is not null && test.MethodName != MethodName)
            return false;

        if (SimpleName(test.ClassName) != ClassName)
            return false;

        if (test.Location is { } location)
            return string.Equals(location.FilePath, FilePath, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

        return Namespace is null || test.Namespace == Namespace;
    }

    /// <summary>Nome da classe como aparece no código: sem a classe externa (<c>Externa+Interna</c>) e sem aridade genérica.</summary>
    internal static string SimpleName(string className)
    {
        var name = className[(className.LastIndexOf('+') + 1)..];
        var generic = name.IndexOfAny(['`', '<']);
        return generic < 0 ? name : name[..generic];
    }
}