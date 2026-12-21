using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>Trecho do nome que será renomeado e o texto inicial da caixa de edição.</summary>
public sealed record RenameTarget(TextRange Range, string Placeholder);