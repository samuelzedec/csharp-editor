using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Opção de lista com título; o <see cref="ToString"/> é o título, para a lista mostrar sem template.</summary>
internal sealed record Option<T>(T Value, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Diálogo de nova conexão ou de edição. Colar uma connection string preenche os campos; a senha fica só
/// aqui até ir para o servidor (<c>connection/unlock</c>), nunca no perfil.
/// </summary>
internal sealed partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly IDataClient _client;
    private readonly string _id;

    public ConnectionEditorViewModel(IDataClient client, ConnectionProfile? existing = null)
    {
        _client = client;
        _id = existing?.Id ?? Guid.NewGuid().ToString("N");
        IsNew = existing is null;
        Title = existing is null ? "Nova conexão" : $"Editar {existing.Name}";
        var profile = existing ?? new ConnectionProfile(_id, string.Empty, DatabaseKind.PostgreSql, "localhost", 5432, string.Empty, string.Empty);
        Kind = KindOptions.First(option => option.Value == profile.Kind);
        Name = profile.Name;
        Host = profile.Host;
        Port = profile.Port > 0 ? profile.Port.ToString(CultureInfo.InvariantCulture) : string.Empty;
        Database = profile.Database;
        Username = profile.Username;
        DefaultSchema = profile.DefaultSchema ?? string.Empty;
        Options = profile.Options ?? string.Empty;
        Access = AccessOptions.First(option => option.Value == profile.Access);
        Claude = ClaudeOptions.First(option => option.Value == profile.Claude);
        Color = ColorOptions.First(option => option.Value == profile.Color);
    }

    public string Title { get; }

    public bool IsNew { get; }

    public IReadOnlyList<Option<DatabaseKind>> KindOptions { get; } = [new(DatabaseKind.PostgreSql, "PostgreSQL"), new(DatabaseKind.Oracle, "Oracle")];

    public IReadOnlyList<Option<AccessMode>> AccessOptions { get; } =
    [
        new(AccessMode.Free, "Livre"),
        new(AccessMode.ConfirmWrites, "Confirmar escrita"),
        new(AccessMode.ReadOnly, "Somente leitura"),
    ];

    public IReadOnlyList<Option<ClaudeAccess>> ClaudeOptions { get; } =
    [
        new(ClaudeAccess.None, "Nada"),
        new(ClaudeAccess.Structure, "Só estrutura"),
        new(ClaudeAccess.StructureAndData, "Estrutura e dados (com aprovação)"),
    ];

    public IReadOnlyList<Option<ConnectionColor>> ColorOptions { get; } =
    [
        new(ConnectionColor.None, "Sem cor"),
        new(ConnectionColor.Green, "Verde"),
        new(ConnectionColor.Blue, "Azul"),
        new(ConnectionColor.Yellow, "Amarelo"),
        new(ConnectionColor.Red, "Vermelho (produção)"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatabaseLabel))]
    public partial Option<DatabaseKind> Kind { get; set; }

    public string DatabaseLabel => Kind.Value == DatabaseKind.Oracle ? "Serviço" : "Banco";

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Host { get; set; }

    [ObservableProperty]
    public partial string Port { get; set; }

    [ObservableProperty]
    public partial string Database { get; set; }

    [ObservableProperty]
    public partial string Username { get; set; }

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool Remember { get; set; } = true;

    [ObservableProperty]
    public partial string DefaultSchema { get; set; }

    [ObservableProperty]
    public partial string Options { get; set; }

    [ObservableProperty]
    public partial Option<AccessMode> Access { get; set; }

    [ObservableProperty]
    public partial Option<ClaudeAccess> Claude { get; set; }

    [ObservableProperty]
    public partial Option<ConnectionColor> Color { get; set; }

    [ObservableProperty]
    public partial string ConnectionString { get; set; } = string.Empty;

    /// <summary>Resultado do teste ou do último problema, na linha de baixo do diálogo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? Status { get; set; }

    public bool HasStatus => Status is not null;

    [ObservableProperty]
    public partial bool StatusIsError { get; set; }

    [ObservableProperty]
    public partial bool IsTesting { get; set; }

    partial void OnKindChanged(Option<DatabaseKind> oldValue, Option<DatabaseKind> newValue)
    {
        if (oldValue is not null && Port == ConnectionProfile.DefaultPort(oldValue.Value).ToString(CultureInfo.InvariantCulture))
            Port = ConnectionProfile.DefaultPort(newValue.Value).ToString(CultureInfo.InvariantCulture);
    }

    partial void OnConnectionStringChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            Paste(value);
    }

    /// <summary>Preenche os campos com o que der para tirar da connection string.</summary>
    public bool Paste(string text)
    {
        var parsed = ConnectionStrings.Parse(text);
        if (parsed.IsFailure)
        {
            ShowStatus(parsed.Error.Message, error: true);
            return false;
        }

        var value = parsed.Value!;
        Kind = KindOptions.First(option => option.Value == value.Kind);
        Host = value.Host;
        Port = value.Port > 0 ? value.Port.ToString(CultureInfo.InvariantCulture) : string.Empty;
        Database = value.Database;
        if (value.Username.Length > 0)
            Username = value.Username;
        if (value.Password is { Length: > 0 } password)
            Password = password;
        if (value.DefaultSchema is { } schema)
            DefaultSchema = schema;
        Options = value.Options ?? string.Empty;
        if (string.IsNullOrWhiteSpace(Name))
            Name = value.Database.Length > 0 ? $"{value.Database} em {ShortHost(value.Host)}" : ShortHost(value.Host);

        ShowStatus(value.Password is { Length: > 0 } ? "Campos preenchidos. A senha vai para o cofre do sistema, não para o perfil." : "Campos preenchidos.", error: false);
        return true;
    }

    private static string ShortHost(string host) => host.StartsWith('(') ? "descritor" : host;

    /// <summary>O perfil dos campos, ou o primeiro campo que falta.</summary>
    public Result<ConnectionProfile> Build()
    {
        var port = 0;
        var descriptor = Host.TrimStart().StartsWith('(');
        if (string.IsNullOrWhiteSpace(Name))
            return Error.Validation("Dê um nome à conexão.", DataCodes.InvalidRequest);
        if (string.IsNullOrWhiteSpace(Host))
            return Error.Validation("Informe o host.", DataCodes.InvalidRequest);
        if (!descriptor && (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535))
            return Error.Validation("A porta vai de 1 a 65535.", DataCodes.InvalidRequest);
        if (!descriptor && string.IsNullOrWhiteSpace(Database))
            return Error.Validation(Kind.Value == DatabaseKind.Oracle ? "Informe o serviço." : "Informe o banco.", DataCodes.InvalidRequest);
        if (string.IsNullOrWhiteSpace(Username))
            return Error.Validation("Informe o usuário.", DataCodes.InvalidRequest);

        return new ConnectionProfile(_id, Name.Trim(), Kind.Value, Host.Trim(), port, Database.Trim(), Username.Trim())
        {
            DefaultSchema = string.IsNullOrWhiteSpace(DefaultSchema) ? null : DefaultSchema.Trim(),
            Options = string.IsNullOrWhiteSpace(Options) ? null : Options.Trim(),
            Access = Access.Value,
            Claude = Claude.Value,
            Color = Color.Value,
        };
    }

    public async Task TestAsync(CancellationToken cancellationToken)
    {
        var profile = Build();
        if (profile.IsFailure)
        {
            ShowStatus(profile.Error.Message, error: true);
            return;
        }

        IsTesting = true;
        ShowStatus("Testando…", error: false);
        try
        {
            var result = await _client.TestAsync(profile.Value!, Password.Length == 0 ? null : Password, cancellationToken);
            if (result.IsSuccess)
                ShowStatus($"Conectou: {result.Value!.Version}", error: false);
            else
                ShowStatus(result.Error.Message, error: true);
        }
        finally
        {
            IsTesting = false;
        }
    }

    public void ShowStatus(string message, bool error)
    {
        Status = message;
        StatusIsError = error;
    }
}