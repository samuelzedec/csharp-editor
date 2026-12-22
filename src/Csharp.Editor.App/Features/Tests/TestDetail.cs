namespace Csharp.Editor.App.Features.Tests;

/// <summary>O que o painel de detalhe mostra do item selecionado.</summary>
internal sealed record TestDetail(
    string Title,
    string StateText,
    string? Message,
    IReadOnlyList<StackFrameLine> Frames,
    string? Output)
{
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool HasFrames => Frames.Count > 0;
    public bool HasOutput => !string.IsNullOrEmpty(Output);
}