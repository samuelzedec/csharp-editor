namespace Csharp.Editor.Terminal.Emulation;

/// <summary>
/// Linha como o programa escreveu, com as quebras automáticas desfeitas. <see cref="Positions"/>
/// diz de que célula veio cada caractere de <see cref="Text"/>.
/// </summary>
public sealed record TerminalLogicalLine(string Text, IReadOnlyList<TerminalPosition> Positions);