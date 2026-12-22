using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Core.Agent;

/// <summary>
/// Conversa com um agente de código que roda em outro processo. Os eventos chegam em ordem, fora da
/// UI thread.
/// </summary>
public interface IAgentSession : IAsyncDisposable
{
    /// <summary>Id para retomar a conversa depois; nulo até o agente responder pela primeira vez.</summary>
    string? SessionId { get; }

    event Action<AgentEvent>? EventReceived;

    /// <summary>Prepara a conversa na pasta. Encerra a anterior, se houver.</summary>
    Task<Result> StartAsync(string workingDirectory, string? resumeSessionId, CancellationToken cancellationToken);

    /// <summary>Envia uma mensagem do usuário, religando o processo se ele tiver parado.</summary>
    Task<Result> SendAsync(string message, CancellationToken cancellationToken);

    /// <summary>Interrompe a resposta em andamento sem perder a conversa.</summary>
    Task InterruptAsync(CancellationToken cancellationToken);

    /// <summary>Troca o modelo a partir da próxima mensagem; vale também quando o processo recomeçar.</summary>
    Task<Result> SetModelAsync(string model, CancellationToken cancellationToken);

    /// <summary>Troca o nível de esforço a partir da próxima mensagem; vale também quando o processo recomeçar.</summary>
    Task<Result> SetEffortAsync(string effort, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}