using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Aba Resultados: a grade avisa a célula escolhida, para copiar pelo comando.</summary>
internal sealed partial class ResultsView : UserControl
{
    public ResultsView()
    {
        InitializeComponent();
        Grid.CellSelected += (_, e) =>
        {
            if (DataContext is ResultsViewModel results)
                results.SelectedCell = (e.Row, e.Column);
        };
    }
}