using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Um ponto de atenção do plano, com o passo a que se refere.</summary>
internal sealed record PlanAlert(int Row, string Text);

/// <summary>
/// Aba do plano de execução de uma instrução do console: a árvore de passos achatada numa grade (operação recuada,
/// objeto, custo, linhas) e, em cima, os pontos de atenção. Uma aba por conexão, trocada a cada plano novo.
/// </summary>
internal sealed partial class PlanTabViewModel : ContentTab
{
    private readonly List<PlanNode> _nodes = [];

    public PlanTabViewModel(OpenConnection connection)
    {
        Connection = connection;
        Title = $"Plano · {connection.Profile.Name}";
    }

    public OpenConnection Connection { get; }

    public string Key => $"plan|{Connection.Profile.Id}";

    public override string IconData => DatabaseIcons.Plan;

    [ObservableProperty]
    public partial string Sql { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial GridData Grid { get; private set; } = GridData.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlerts))]
    public partial IReadOnlyList<PlanAlert> Alerts { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial string? Detail { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public bool HasAlerts => Alerts.Count > 0;

    public bool HasError => Error is not null;

    public bool HasDetail => Detail is not null;

    public void Start(string sql)
    {
        Sql = sql.Trim();
        ToolTip = Sql;
        IsLoading = true;
        Error = null;
        Detail = null;
        Alerts = [];
        Grid = GridData.Empty;
    }

    public void Fail(string message)
    {
        IsLoading = false;
        Error = message;
    }

    public void Apply(ExecutionPlan plan)
    {
        IsLoading = false;
        _nodes.Clear();
        var rows = new List<string?[]>();
        var warned = plan.Warnings.Select(warning => warning.NodeId).ToHashSet();
        Flatten(plan.Root, depth: 0, rows, warned);
        Grid = new GridData(
            [
                new GridColumn("Operação", null, ColumnType.Text),
                new GridColumn("Objeto", null, ColumnType.Text),
                new GridColumn("Custo", null, ColumnType.Number),
                new GridColumn("Linhas", null, ColumnType.Number),
                new GridColumn("Detalhe", null, ColumnType.Text),
            ],
            rows);
        Alerts = [.. plan.Warnings.Select(warning => new PlanAlert(_nodes.FindIndex(node => node.Id == warning.NodeId), warning.Message))];
    }

    /// <summary>Mostra embaixo o detalhe inteiro do passo (as condições costumam ser longas para a grade).</summary>
    public void Select(int row) =>
        Detail = row >= 0 && row < _nodes.Count && _nodes[row] is { Detail: { Length: > 0 } detail } ? detail : null;

    internal static string Amount(double? value) =>
        value is not { } number ? string.Empty
        : number >= 1 ? TableTabViewModel.Number((long)Math.Round(number, MidpointRounding.AwayFromZero))
        : number.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"));

    private void Flatten(PlanNode node, int depth, List<string?[]> rows, HashSet<int> warned)
    {
        _nodes.Add(node);
        var operation = (depth == 0 ? string.Empty : new string(' ', (depth - 1) * 2) + "└ ") + node.Operation + (warned.Contains(node.Id) ? "  ⚠" : string.Empty);
        rows.Add([operation, node.Target ?? string.Empty, Amount(node.Cost), Amount(node.Rows), node.Detail is null ? string.Empty : GridText(node.Detail)]);
        foreach (var child in node.Children)
            Flatten(child, depth + 1, rows, warned);
    }

    private static string GridText(string detail) => ResultGrid.Flatten(detail, 200);
}