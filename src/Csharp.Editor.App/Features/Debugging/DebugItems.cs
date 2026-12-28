using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.App.Features.Debugging;

/// <summary>Quadro da pilha no painel: nome sem o prefixo do módulo e "Arquivo.cs:9" ou "código externo".</summary>
internal sealed class FrameItem(DebugFrame frame)
{
    public DebugFrame Frame { get; } = frame;

    /// <summary>"Counter.SumAsync(int count)": o SharpDbg prefixa o módulo (<c>App.dll!</c>), o netcoredbg não.</summary>
    public string Name { get; } = frame.Name[(frame.Name.IndexOf('!', StringComparison.Ordinal) + 1)..];

    public bool HasSource => Frame.Path is not null && Frame.Line > 0;

    public string Location => HasSource ? $"{Path.GetFileName(Frame.Path)}:{Frame.Line}" : "código externo";
}

/// <summary>
/// Variável no painel, com os filhos pedidos ao debugger só quando o nó é expandido. Até lá, um filho
/// "carregando" faz a seta de expandir aparecer.
/// </summary>
internal sealed partial class VariableNode : ObservableObject
{
    private readonly Func<int, Task<Result<IReadOnlyList<DebugVariable>>>>? _load;
    private bool _loaded;

    public VariableNode(string name, string value, string? type, int reference, Func<int, Task<Result<IReadOnlyList<DebugVariable>>>>? load)
    {
        (Name, Value, Type, Reference, _load) = (name, value, type, reference, load);
        if (reference > 0 && load is not null)
            Children.Add(Placeholder("carregando…"));
    }

    public static VariableNode From(DebugVariable variable, Func<int, Task<Result<IReadOnlyList<DebugVariable>>>> load) =>
        new(variable.Name, variable.Value, variable.Type, variable.VariablesReference, load);

    private static VariableNode Placeholder(string text) => new(text, string.Empty, null, 0, null) { IsPlaceholder = true };

    public string Name { get; }

    public string Value { get; }

    public string? Type { get; }

    public int Reference { get; }

    public bool IsPlaceholder { get; private init; }

    public string TypeText => Type is { Length: > 0 } type ? $"{{{type}}}" : string.Empty;

    public ObservableCollection<VariableNode> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>Última carga dos filhos (os testes aguardam por ela).</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded && _load is not null && Reference > 0)
        {
            _loaded = true;
            Loading = LoadChildrenAsync(_load);
        }
    }

    private async Task LoadChildrenAsync(Func<int, Task<Result<IReadOnlyList<DebugVariable>>>> load)
    {
        var children = await load(Reference);
        Children.Clear();
        if (children.IsFailure)
        {
            Children.Add(Placeholder(children.Error.Message));
            return;
        }

        foreach (var child in children.Value)
            Children.Add(From(child, load));
    }
}

/// <summary>Expressão observada: avaliada de novo a cada parada, no quadro escolhido.</summary>
internal sealed partial class WatchItem(string expression) : ObservableObject
{
    public string Expression { get; } = expression;

    [ObservableProperty]
    public partial string Value { get; set; } = "—";

    [ObservableProperty]
    public partial string? Type { get; set; }

    /// <summary>O debugger não conseguiu avaliar (o valor é a mensagem de erro).</summary>
    [ObservableProperty]
    public partial bool IsError { get; set; }

    public System.Windows.Input.ICommand? Remove { get; init; }
}

/// <summary>Exceção onde o programa parou: tipo, mensagem e onde foi lançada.</summary>
internal sealed record ExceptionItem(string TypeName, string Message, SourceLocation? Site)
{
    public string Title => $"Exceção não tratada: {TypeName}";

    public string? SiteText => Site is { } site ? $"{Path.GetFileName(site.Path)}:{site.Line}" : null;

    public bool HasSite => Site is not null;
}