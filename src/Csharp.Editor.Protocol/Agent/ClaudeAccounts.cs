using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Csharp.Editor.Core.Agent;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Contas do Claude Code na máquina (ADR-0017): o <c>claude</c> instalado e os scripts <c>claude-*</c> ao lado
/// dele ou no <c>PATH</c> (como o <c>claude-4tech</c>, que troca a pasta da conta), mais os comandos que o
/// usuário escolheu. Cada um vale como conta se responder ao <c>auth status</c>.
/// </summary>
public sealed partial class ClaudeAccounts(ILogger<ClaudeAccounts> logger) : IAgentAccounts
{
    private const string Prefix = "claude-";
    private const int ScriptSniffBytes = 4096;
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(10);

    public async Task<IReadOnlyList<AgentAccount>> FindAsync(IReadOnlyList<string> extraCommands, CancellationToken cancellationToken)
    {
        var candidates = await Task.Run(
            () => Candidates(
                ClaudeLocator.Find(null) is { IsSuccess: true } found ? found.Value : null,
                SearchDirectories(),
                extraCommands,
                ListScripts),
            cancellationToken).ConfigureAwait(false);

        var accounts = await Task.WhenAll(candidates.Select(candidate => StatusAsync(candidate, extraCommands.Contains(candidate), cancellationToken))).ConfigureAwait(false);
        return [.. accounts.OfType<AgentAccount>()];
    }

    /// <summary>O <c>claude</c> primeiro, depois os scripts por nome e por fim os escolhidos pelo usuário, sem repetir.</summary>
    internal static IReadOnlyList<string> Candidates(string? claude, IEnumerable<string> directories, IReadOnlyList<string> extraCommands, Func<string, IEnumerable<string>> listScripts)
    {
        var scripts = directories
            .Prepend(claude is null ? null : Path.GetDirectoryName(claude))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .SelectMany(listScripts)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        return [.. new[] { claude }.OfType<string>().Concat(scripts).Concat(extraCommands).DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Lê o JSON do <c>auth status</c>. Só um objeto com <c>loggedIn</c> conta como conta; uma conta pessoal
    /// vem como "&lt;e-mail&gt;'s Organization" e fica sem organização.
    /// </summary>
    internal static AgentAccount? Parse(string command, string status)
    {
        try
        {
            using var document = JsonDocument.Parse(status);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("loggedIn", out var loggedIn) || loggedIn.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return null;

            var organization = root.String("orgName");
            if (organization?.EndsWith("'s Organization", StringComparison.Ordinal) == true)
                organization = null;

            return new AgentAccount(command, loggedIn.GetBoolean(), organization, root.String("subscriptionType"), root.String("email"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<AgentAccount?> StatusAsync(string command, bool chosenByUser, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StatusTimeout);
        try
        {
            using var process = Process.Start(ClaudeCommand.CreateAccountStatus(command))!;
            process.StandardInput.Close();
            _ = process.StandardError.ReadToEndAsync(timeout.Token);
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            if (Parse(command, output) is { } account)
                return account;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogStatusTimedOut(logger, command);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            LogStatusFailed(logger, command, exception.Message);
        }

        return chosenByUser ? new AgentAccount(command, IsLoggedIn: false, Organization: null, Plan: null, Email: null) : null;
    }

    private static IEnumerable<string> SearchDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(home, ".local", "bin"));
    }

    /// <summary>
    /// Só scripts de texto que chamam o <c>claude</c>: um executável desconhecido com o mesmo prefixo não
    /// roda sem o usuário escolher.
    /// </summary>
    private static IEnumerable<string> ListScripts(string directory)
    {
        string[] files;
        try
        {
            files = Directory.Exists(directory) ? Directory.GetFiles(directory, Prefix + "*") : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var file in files)
        {
            if (IsClaudeScript(file))
                yield return file;
        }
    }

    private static bool IsClaudeScript(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var buffer = new byte[ScriptSniffBytes];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var text = Encoding.UTF8.GetString(buffer, 0, read);
            return (text.StartsWith("#!", StringComparison.Ordinal) || file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                && text.Contains("claude", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "O comando {Command} não respondeu ao auth status a tempo")]
    private static partial void LogStatusTimedOut(ILogger logger, string command);

    [LoggerMessage(Level = LogLevel.Information, Message = "O comando {Command} não respondeu ao auth status: {Reason}")]
    private static partial void LogStatusFailed(ILogger logger, string command, string reason);
}