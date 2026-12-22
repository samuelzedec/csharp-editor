using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>
/// Onde o servidor de linguagem reconheceu um teste (método) ou uma classe de testes, antes de qualquer
/// build: o intervalo é o identificador declarado.
/// </summary>
public sealed record TestLens(TextRange Range);