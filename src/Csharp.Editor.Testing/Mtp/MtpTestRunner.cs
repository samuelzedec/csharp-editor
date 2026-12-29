using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Testing.Mtp;

/// <summary>Runner pelo modo servidor do Microsoft.Testing.Platform (ADR-0017).</summary>
public sealed class MtpTestRunner(ILogger<MtpTestRunner>? logger = null) : ITestRunner
{
    private readonly ILogger _logger = logger ?? NullLogger<MtpTestRunner>.Instance;

    public TestPlatform Platform => TestPlatform.TestingPlatform;

    public async Task<Result<IReadOnlyList<DiscoveredTest>>> DiscoverAsync(TestProject project, CancellationToken cancellationToken)
    {
        var started = await MtpSession.StartAsync(project, _logger, cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        await using var session = started.Value;
        List<DiscoveredTest> tests = [];
        var result = await session.RequestAsync(
            MtpMethods.DiscoverTests,
            tests: null,
            node =>
            {
                if (MtpNodeMapper.ToDiscovered(node, project.ProjectPath) is { } test)
                {
                    lock (tests)
                        tests.Add(test);
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (result.IsFailure)
            return result.Error;

        lock (tests)
            return tests;
    }

    public async Task<Result> RunAsync(TestProject project, IReadOnlyList<DiscoveredTest>? tests, Action<TestCaseResult> onResult, CancellationToken cancellationToken, ITestHostLauncher? debugger = null)
    {
        var started = await MtpSession.StartAsync(project, _logger, cancellationToken, debugger).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        await using var session = started.Value;
        var subset = tests?.Select(test => new MtpNodeReference { Uid = test.Id, DisplayName = test.DisplayName }).ToList();
        return await session.RequestAsync(
            MtpMethods.RunTests,
            subset,
            node =>
            {
                if (MtpNodeMapper.ToResult(node) is { } result)
                    onResult(result);
            },
            cancellationToken).ConfigureAwait(false);
    }
}