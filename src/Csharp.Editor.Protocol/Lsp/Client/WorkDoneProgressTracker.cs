using System.Text.Json;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Client;

/// <summary>
/// Acompanha as notificações <c>$/progress</c> de work done (<c>begin</c> → <c>report</c> → <c>end</c>)
/// por token. Thread-safe.
/// </summary>
public sealed class WorkDoneProgressTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, ServerProgress> _active = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    /// <summary>Aplica uma notificação e diz se o conjunto de operações ativas mudou.</summary>
    public bool Apply(ProgressParams parameters)
    {
        if (parameters.Value.ValueKind != JsonValueKind.Object)
            return false;

        var token = parameters.Token.ValueKind == JsonValueKind.String ? parameters.Token.GetString()! : parameters.Token.GetRawText();
        var value = parameters.Value.Deserialize(LspJsonContext.Default.WorkDoneProgressValue);
        if (value is null)
            return false;

        lock (_lock)
        {
            switch (value.Kind)
            {
                case "begin":
                    if (!_active.ContainsKey(token))
                        _order.Add(token);
                    _active[token] = new ServerProgress(value.Title ?? string.Empty, value.Message, value.Percentage);
                    return true;
                case "report" when _active.TryGetValue(token, out var current):
                    _active[token] = current with { Message = value.Message ?? current.Message, Percentage = value.Percentage ?? current.Percentage };
                    return true;
                case "end":
                    _order.Remove(token);
                    return _active.Remove(token);
                default:
                    return false;
            }
        }
    }

    public IReadOnlyList<ServerProgress> Snapshot()
    {
        lock (_lock)
            return [.. _order.Select(token => _active[token])];
    }

    public bool Clear()
    {
        lock (_lock)
        {
            var hadAny = _active.Count > 0;
            _active.Clear();
            _order.Clear();
            return hadAny;
        }
    }
}
