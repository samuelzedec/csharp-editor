namespace Csharp.Editor.Core.Text;

/// <summary>Troca do trecho <see cref="Range"/> (no texto anterior à mudança) por <see cref="Text"/>.</summary>
public sealed record TextChange(TextRange Range, string Text);