using System.Diagnostics;
using System.Text.RegularExpressions;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;

namespace Csharp.Editor.IntegrationTests.Roslyn;

[Collection(LanguageServerCollection.Name)]
public sealed partial class DiagnosticsFidelityTests(LanguageServerFixture fixture)
{
    private static readonly TimeSpan DiagnosticsTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Códigos do <c>EXPECTED.md</c>, só para saber quando parar de esperar. A comparação é com o
    /// <c>dotnet build</c>, que roda depois: o servidor precisa abrir a cópia limpa e fazer o restore
    /// ele mesmo, senão o <c>NU1010</c> não aparece no log (ADR-0012).
    /// </summary>
    private static readonly string[] ExpectedCodes = ["CS0103", "CS8602", "NU1010"];

    [Fact(DisplayName = "Deve exibir os mesmos erros que o dotnet build na BrokenSolution")]
    [Trait("Category", "Failed")]
    public async Task BrokenSolution_Errors_ShouldMatchDotnetBuild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("BrokenSolution");
        foreach (var file in new[] { "global.json", "nuget.config" })
            File.Copy(Path.Combine(RepositoryPaths.Root, file), workspace.PathOf(file));

        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        await using var host = fixture.CreateHost(sync, diagnostics);

        // Act
        await host.OpenAsync(workspace.PathOf("BrokenSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var actual = await WaitForErrorsAsync(diagnostics, workspace.Root, ExpectedCodes, cancellationToken);
        var expected = await BuildErrorsAsync(workspace.Root, cancellationToken);

        // Assert
        TestContext.Current.TestOutputHelper?.WriteLine($"dotnet build: {string.Join("; ", expected)}\nIDE: {string.Join("; ", actual)}");
        actual.ShouldBe(expected, ignoreOrder: true, fixture.TraceTail());
    }

    private static async Task<IReadOnlyList<ErrorKey>> WaitForErrorsAsync(DiagnosticsFeature diagnostics, string root, string[] expectedCodes, CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(DiagnosticsTimeout.TotalSeconds * Stopwatch.Frequency);
        IReadOnlyList<ErrorKey> current = [];
        while (Stopwatch.GetTimestamp() < deadline)
        {
            current = ErrorsOf(diagnostics, root);
            if (expectedCodes.All(code => current.Any(error => error.Code == code)))
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                return ErrorsOf(diagnostics, root);
            }

            await Task.Delay(500, cancellationToken);
        }

        return current;
    }

    private static IReadOnlyList<ErrorKey> ErrorsOf(DiagnosticsFeature diagnostics, string root) =>
    [
        .. diagnostics.Snapshot()
            .SelectMany(pair => pair.Value)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => ErrorKey.From(root, diagnostic))
            .Distinct()
            .Order(),
    ];

    /// <summary>
    /// Mesmo fluxo da IDE: restore (pode falhar com NU1010) e build sem restore, lendo as linhas de erro
    /// no formato canônico do MSBuild.
    /// </summary>
    private static async Task<IReadOnlyList<ErrorKey>> BuildErrorsAsync(string root, CancellationToken cancellationToken)
    {
        var restore = await RunDotnetAsync(root, ["restore", "BrokenSolution.slnx"], cancellationToken);
        var build = await RunDotnetAsync(root, ["build", "BrokenSolution.slnx", "--no-restore", "-nologo", "-clp:NoSummary"], cancellationToken);
        return
        [
            .. (restore + "\n" + build).Split('\n')
                .Select(line => CanonicalError().Match(line))
                .Where(match => match.Success)
                .Select(match => new ErrorKey(
                    Relative(root, match.Groups["file"].Value.Trim()),
                    match.Groups["line"].Success ? int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture) : 0,
                    match.Groups["code"].Value))
                .Distinct()
                .Order(),
        ];
    }

    private static async Task<string> RunDotnetAsync(string directory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return await output + "\n" + await error;
    }

    /// <summary>No macOS o build devolve <c>/private/var/…</c> e o diretório temporário é <c>/var/…</c> (link simbólico).</summary>
    private static string Relative(string root, string path)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(root, path);
        if (OperatingSystem.IsMacOS() && full.StartsWith("/private/", StringComparison.Ordinal) && !root.StartsWith("/private/", StringComparison.Ordinal))
            full = full["/private".Length..];

        return Path.GetRelativePath(root, full).Replace('\\', '/');
    }

    [GeneratedRegex(@"^\s*(?<file>[^\s].*?)(\((?<line>\d+),(?<column>\d+)\))?\s*:\s*error\s+(?<code>[A-Z]+\d+)\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex CanonicalError();

    internal sealed record ErrorKey(string File, int Line, string Code) : IComparable<ErrorKey>
    {
        public static ErrorKey From(string root, EditorDiagnostic diagnostic)
        {
            var path = diagnostic.Uri.ToFilePath();
            var file = Relative(root, path.IsSuccess ? path.Value : diagnostic.Uri.Value);
            var isProjectFile = file.EndsWith("proj", StringComparison.OrdinalIgnoreCase);
            return new ErrorKey(file, isProjectFile ? 0 : diagnostic.Range.Start.Line + 1, diagnostic.Code ?? string.Empty);
        }

        public int CompareTo(ErrorKey? other) =>
            other is null ? 1 : (File, Line, Code).CompareTo((other.File, other.Line, other.Code));

        public override string ToString() => $"{File}({Line}) {Code}";
    }
}