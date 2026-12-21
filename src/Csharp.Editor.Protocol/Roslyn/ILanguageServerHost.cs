using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Workspace;

namespace Csharp.Editor.Protocol.Roslyn;

/// <summary>
/// Dono do processo do servidor de linguagem: inicia, abre a solução, acompanha o status e reinicia
/// com backoff quando o processo cai.
/// </summary>
public interface ILanguageServerHost : IAsyncDisposable
{
    ServerStatus Status { get; }

    SolutionTarget? Target { get; }

    int? ServerProcessId { get; }

    event Action<ServerStatus>? StatusChanged;

    /// <summary>Disparado a cada fim de carga de projetos, com o tempo desde a abertura da solução.</summary>
    event Action<TimeSpan>? ProjectsInitialized;

    /// <summary>Operações longas do servidor em andamento; vazio quando não há nenhuma.</summary>
    event Action<IReadOnlyList<ServerProgress>>? ProgressChanged;

    Task<Result> OpenAsync(string path, CancellationToken cancellationToken);

    Task CloseAsync(CancellationToken cancellationToken);
}