using System.Diagnostics;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Data.Secrets;

/// <summary>Senhas no cofre do sistema, pelo id do perfil (ADR-0021). Nunca em arquivo.</summary>
internal interface ISecretStore
{
    /// <summary>Falso quando o sistema não tem cofre utilizável (Linux sem <c>secret-tool</c>).</summary>
    bool IsAvailable { get; }

    /// <summary>A senha guardada, ou nulo se não há.</summary>
    Result<string?> Read(string key);

    Result Write(string key, string secret);

    Result Delete(string key);
}

internal static class SecretStores
{
    /// <summary>Serviço da IDE no cofre; separado do OraView, cujas senhas não são lidas.</summary>
    public const string Service = "Csharp.Editor.Data";

    public const string Unavailable = "data_secret_store_unavailable";

    public static ISecretStore ForCurrentSystem()
    {
        if (OperatingSystem.IsMacOS())
            return new KeychainSecretStore();
        if (OperatingSystem.IsWindows())
            return new CredentialManagerSecretStore();
        if (OperatingSystem.IsLinux())
            return new SecretToolSecretStore();

        return new MemorySecretStore(available: false);
    }
}

/// <summary>Cofre em memória: para testes e para quando o sistema não oferece um.</summary>
internal sealed class MemorySecretStore(bool available = true) : ISecretStore
{
    private readonly Dictionary<string, string> _secrets = [];
    private readonly Lock _gate = new();

    public bool IsAvailable => available;

    public Result<string?> Read(string key)
    {
        lock (_gate)
            return _secrets.GetValueOrDefault(key);
    }

    public Result Write(string key, string secret)
    {
        if (!available)
            return Error.Unavailable("Este sistema não tem cofre de senhas: a senha não será lembrada.", SecretStores.Unavailable);

        lock (_gate)
            _secrets[key] = secret;
        return Result.Success();
    }

    public Result Delete(string key)
    {
        lock (_gate)
            _secrets.Remove(key);
        return Result.Success();
    }
}

/// <summary>Linux: <c>secret-tool</c> do libsecret, com a senha pela entrada padrão, nunca na linha de comando.</summary>
internal sealed class SecretToolSecretStore : ISecretStore
{
    private const string Tool = "secret-tool";

    public bool IsAvailable { get; } = FindTool() is not null;

    public Result<string?> Read(string key)
    {
        var run = Run(["lookup", "service", SecretStores.Service, "account", key], input: null);
        if (run.IsFailure)
            return run.Error;

        return run.Value.ExitCode == 0 ? run.Value.Output : null;
    }

    public Result Write(string key, string secret)
    {
        var run = Run(["store", $"--label=Csharp.Editor: {key}", "service", SecretStores.Service, "account", key], secret);
        if (run.IsFailure)
            return run.Error;

        return run.Value.ExitCode == 0
            ? Result.Success()
            : Error.Failure($"O secret-tool não guardou a senha (código {run.Value.ExitCode}).", SecretStores.Unavailable);
    }

    public Result Delete(string key)
    {
        var run = Run(["clear", "service", SecretStores.Service, "account", key], input: null);
        return run.IsFailure ? run.Error : Result.Success();
    }

    private Result<(int ExitCode, string Output)> Run(string[] arguments, string? input)
    {
        if (!IsAvailable)
            return Error.Unavailable("O secret-tool (libsecret) não está instalado: a senha não será lembrada.", SecretStores.Unavailable);

        var startInfo = new ProcessStartInfo(Tool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)!;
        if (input is not null)
            process.StandardInput.Write(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    private static string? FindTool() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, Tool))
            .FirstOrDefault(File.Exists);
}