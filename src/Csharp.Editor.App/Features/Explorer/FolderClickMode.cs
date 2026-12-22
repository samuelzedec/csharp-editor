namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Quantos cliques abrem um arquivo (em aba de prévia) ou abrem e fecham uma pasta no explorer. Dois cliques num arquivo sempre abrem uma aba fixa.</summary>
internal enum FolderClickMode
{
    SingleClick,
    DoubleClick,
}