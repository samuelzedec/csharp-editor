using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>
/// Destino de um go-to-definition. <see cref="IsMetadata"/> indica símbolo sem fonte na solução
/// (vem de um assembly referenciado).
/// </summary>
public sealed record DefinitionLocation(DocumentUri Uri, TextRange Range, bool IsMetadata = false);
