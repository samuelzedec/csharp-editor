using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

internal enum DatabaseNodeKind
{
    Connection,
    Schema,
    Group,
    Object,
    Message,
}

internal enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Failed,
}

/// <summary>Conexão aberta no servidor de dados: o id da sessão e o que o banco sabe fazer.</summary>
internal sealed record OpenConnection(ConnectionProfile Profile, string ConnectionId, EngineCapabilities Capabilities, string CurrentSchema);

/// <summary>
/// Um nó da árvore do banco (conexão → schema → tipo → objeto). A árvore é achatada numa lista, como no
/// Explorer: <see cref="Depth"/> dá o recuo e os filhos entram logo abaixo quando o nó abre.
/// </summary>
internal sealed partial class DatabaseNode(DatabaseNodeKind kind, string name, int depth, DatabaseNode? parent) : ObservableObject
{
    public DatabaseNodeKind Kind { get; } = kind;

    public string Name { get; } = name;

    public int Depth { get; } = depth;

    public DatabaseNode? Parent { get; } = parent;

    public double IndentWidth => Depth * 12;

    public List<DatabaseNode> Children { get; } = [];

    public bool IsLoaded { get; set; }

    public bool CanExpand => Kind is DatabaseNodeKind.Connection or DatabaseNodeKind.Schema or DatabaseNodeKind.Group;

    public string Glyph => !CanExpand ? string.Empty : IsExpanded ? "▾" : "▸";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph))]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial string? Detail { get; set; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    [ObservableProperty]
    public partial bool IsDimmed { get; set; }

    [ObservableProperty]
    public partial bool IsBold { get; set; }

    [ObservableProperty]
    public partial bool IsInvalid { get; set; }

    // ---- conexão ----

    public ConnectionProfile? Profile { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(IconData))]
    public partial ConnectionState State { get; set; }

    public OpenConnection? Connection { get; set; }

    public bool IsConnected => State == ConnectionState.Connected;

    // ---- schema, grupo e objeto ----

    public string? Schema { get; init; }

    public ObjectKind? ObjectKind { get; init; }

    public SchemaObject? Target { get; init; }

    /// <summary>A conexão de que o nó faz parte.</summary>
    public DatabaseNode ConnectionNode => Parent?.ConnectionNode ?? this;

    public string ColorClass => Profile?.Color switch
    {
        ConnectionColor.Green => "Green",
        ConnectionColor.Yellow => "Yellow",
        ConnectionColor.Red => "Red",
        ConnectionColor.Blue => "Blue",
        _ => "None",
    };

    public string IconData => Kind switch
    {
        DatabaseNodeKind.Connection => DatabaseIcons.Connection,
        DatabaseNodeKind.Schema => DatabaseIcons.Schema,
        DatabaseNodeKind.Group or DatabaseNodeKind.Object when ObjectKind is { } objectKind => DatabaseIcons.For(objectKind),
        _ => DatabaseIcons.Message,
    };

    public bool HasIcon => Kind != DatabaseNodeKind.Message;
}