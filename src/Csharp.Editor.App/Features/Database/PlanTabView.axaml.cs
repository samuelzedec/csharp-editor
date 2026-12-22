using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Aba do plano: escolher um passo mostra o detalhe inteiro embaixo.</summary>
internal sealed partial class PlanTabView : UserControl
{
    public PlanTabView()
    {
        InitializeComponent();
        PlanGrid.CellSelected += (_, e) => (DataContext as PlanTabViewModel)?.Select(e.Row);
    }
}