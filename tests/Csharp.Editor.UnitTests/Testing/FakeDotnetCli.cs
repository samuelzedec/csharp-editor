using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.UnitTests.Testing;

/// <summary><c>dotnet</c> falso: responde cada comando com a saída que o teste definir.</summary>
internal sealed class FakeDotnetCli(Func<IReadOnlyList<string>, DotnetCommandResult> respond) : IDotnetCli
{
    public List<IReadOnlyList<string>> Calls { get; } = [];

    public Task<DotnetCommandResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, Action<string>? onLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (Calls)
            Calls.Add(arguments);

        var result = respond(arguments);
        foreach (var line in result.Output)
            onLine?.Invoke(line);

        return Task.FromResult(result);
    }
}