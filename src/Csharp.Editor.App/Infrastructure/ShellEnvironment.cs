using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Infrastructure;

/// <summary>
/// Aberto pelo Finder (ou pelo menu de apps no Linux), o processo herda um <c>PATH</c> mínimo, sem o
/// <c>dotnet</c> nem o que o usuário configura no perfil. Roda uma vez o shell de login do usuário e
/// adota o ambiente dele, como VS Code e Rider (ADR-0020). Aberto por um terminal, o ambiente já é o do
/// shell e nada é feito.
/// </summary>
internal sealed partial class ShellEnvironment(ILogger<ShellEnvironment>? logger = null)
{
    private const string Marker = "__CSHARP_EDITOR_ENV__";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly HashSet<string> Ignored = ["PWD", "OLDPWD", "SHLVL", "_"];

    private readonly ILogger _logger = logger ?? NullLogger<ShellEnvironment>.Instance;

    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Começa a leitura em segundo plano; <see cref="Loaded"/> completa quando o ambiente foi aplicado ou desistido.</summary>
    public Task StartAsync()
    {
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("TERM") is { Length: > 0 })
            return Loaded;

        return Loaded = Task.Run(LoadAsync);
    }

    private async Task LoadAsync()
    {
        var shell = Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } fromEnvironment
            ? fromEnvironment
            : OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/sh";
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            var output = await RunAsync(shell, timeout.Token);
            var changes = Changes(Environment.GetEnvironmentVariables(), Parse(output));
            foreach (var (name, value) in changes)
                Environment.SetEnvironmentVariable(name, value);
            LogLoaded(_logger, shell, changes.Count);
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            LogFailed(_logger, shell, exception.Message);
        }
    }

    private static async Task<string> RunAsync(string shell, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(shell)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var argument in (string[])["-l", "-i", "-c", $"printf '%s' {Marker}; env -0; printf '%s' {Marker}"])
            info.ArgumentList.Add(argument);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("O shell não iniciou.");
        process.StandardInput.Close();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            _ = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return await output;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    /// <summary>Variáveis entre os marcadores, separadas por NUL; o que o perfil imprime antes ou depois é ignorado.</summary>
    internal static Dictionary<string, string> Parse(string output)
    {
        var start = output.IndexOf(Marker, StringComparison.Ordinal);
        var end = start < 0 ? -1 : output.IndexOf(Marker, start + Marker.Length, StringComparison.Ordinal);
        if (end < 0)
            return [];

        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in output[(start + Marker.Length)..end].Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = entry.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
                variables[entry[..equals].Trim('\n', '\r')] = entry[(equals + 1)..];
        }

        return variables;
    }

    /// <summary>
    /// O <c>PATH</c> do shell sempre vale; as demais só entram quando o processo não as tem, para não
    /// passar por cima do que foi definido ao abrir o app (<c>CSHARP_EDITOR_*</c>, por exemplo).
    /// </summary>
    internal static Dictionary<string, string> Changes(System.Collections.IDictionary current, Dictionary<string, string> fromShell)
    {
        var changes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in fromShell)
        {
            if (Ignored.Contains(name))
                continue;

            var existing = current[name] as string;
            if (name == "PATH" ? existing != value : existing is null)
                changes[name] = value;
        }

        return changes;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ambiente do shell de login {Shell} aplicado: {Count} variável(is)")]
    private static partial void LogLoaded(ILogger logger, string shell, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível ler o ambiente do shell de login {Shell}: {Reason}")]
    private static partial void LogFailed(ILogger logger, string shell, string reason);
}