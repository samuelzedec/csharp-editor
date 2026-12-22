using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Uma aba do workspace (ADR-0022). Arquivos são <see cref="EditorDocumentViewModel"/>; as outras (tabela do banco,
/// plano) não têm texto, escolhem a view por <c>DataTemplate</c> e não são restauradas ao reabrir a solução.
/// </summary>
internal abstract class WorkspaceTab : ObservableObject
{
    /// <summary>A aba saiu do workspace: solta o que ela segura.</summary>
    public virtual void Closed()
    {
    }
}

/// <summary>Aba sem texto, com título e dica próprios na faixa de abas.</summary>
internal abstract partial class ContentTab : WorkspaceTab
{
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ToolTip { get; set; }

    /// <summary>Geometria do ícone da aba (<c>PathIcon.Data</c>).</summary>
    public virtual string IconData => "M2,2h12v12H2z";
}