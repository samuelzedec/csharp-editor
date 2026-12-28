using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Logging;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Protocol;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App;

internal static class DependencyInjection
{
    extension(IServiceCollection services)
    {
        public IServiceCollection ConfigureAppLayer(AppPaths paths)
        {
            services.AddLogging(logging => logging
                .SetMinimumLevel(LogLevel.Debug)
                .AddProvider(new FileLoggerProvider(Path.Combine(paths.LogsDirectory, "app.log"), LogLevel.Information)));

            services.ConfigureProtocolLayer(new RoslynServerOptions { LogsDirectory = paths.LogsDirectory });

            services.ConfigureAgent(new ClaudeOptions
            {
                LogsDirectory = paths.LogsDirectory,
                BridgeCommand = BridgeCommand(Environment.ProcessPath!, AppContext.BaseDirectory),
                AdditionalInstructions = Features.Claude.ClaudeInstructions.Text,
            });

            services.AddSingleton(paths);
            services.AddSingleton<Infrastructure.Metrics.MetricsLog>();
            services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
            services.AddSingleton<StorageDialogService>();
            services.AddSingleton<IDialogService>(provider => provider.GetRequiredService<StorageDialogService>());
            services.AddSingleton<AvaloniaFocusedText>();
            services.AddSingleton<IFocusedText>(provider => provider.GetRequiredService<AvaloniaFocusedText>());
            services.AddSingleton<Features.Menu.MenuBuilder>();
            services.AddSingleton<AvaloniaClipboardText>();
            services.AddSingleton<AvaloniaUrlLauncher>();
            services.AddSingleton<IUrlLauncher>(provider => provider.GetRequiredService<AvaloniaUrlLauncher>());
            services.AddSingleton<IClipboardText>(provider => provider.GetRequiredService<AvaloniaClipboardText>());
            services.AddSingleton<Csharp.Editor.Terminal.Sessions.ITerminalLauncher, Csharp.Editor.Terminal.Sessions.PtyTerminalLauncher>();
            services.AddSingleton<TerminalPanelViewModel>();

            services.AddSingleton<JsonFileStore>();
            services.AddSingleton<CommandRegistry>();
            services.AddSingleton<KeymapProvider>();
            services.AddSingleton<KeyboardRouter>();
            services.AddSingleton<ExternalTerminal>();
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IRecentSolutionsStore, RecentSolutionsStore>();
            services.AddSingleton<WelcomeViewModel>();
            services.AddSingleton<SettingsService>();
            services.AddSingleton<EditorWorkspaceViewModel>();
            services.AddSingleton<WorkspaceEditApplier>();
            services.AddSingleton<QuickActionsViewModel>();
            services.AddSingleton<RenameViewModel>();
            services.AddSingleton<SettingsViewModel>();
            services.AddSingleton<IExplorerStateStore, ExplorerStateStore>();
            services.AddSingleton<Features.Search.ISearchHistoryStore, Features.Search.SearchHistoryStore>();
            services.AddSingleton<IFileTrash, SystemFileTrash>();
            services.AddSingleton<ExplorerViewModel>();
            services.AddSingleton<Features.Layout.ILayoutStore, Features.Layout.LayoutStore>();
            services.AddSingleton(provider => new Features.Layout.ToolWindowsViewModel(provider.GetRequiredService<Features.Layout.ILayoutStore>()));
            services.AddSingleton<ProblemsViewModel>();
            services.AddSingleton<StatusBarViewModel>();
            services.AddSingleton<Features.Claude.IClaudeStore, Features.Claude.ClaudeStore>();
            services.AddSingleton<Features.Claude.ClaudePanelViewModel>();
            services.AddSingleton<Csharp.Editor.Testing.Session.ITestSession>(provider => new Csharp.Editor.Testing.Session.TestSession(provider.GetRequiredService<ILoggerFactory>()));
            services.AddSingleton<Features.Tests.TestsPanelViewModel>();
            services.AddSingleton<Features.Tests.TestMarkersService>();
            services.AddSingleton<Csharp.Editor.Debugging.Running.IRunnableProjectLocator>(provider =>
                new Csharp.Editor.Debugging.Running.RunnableProjectLocator(provider.GetRequiredService<ILogger<Csharp.Editor.Debugging.Running.RunnableProjectLocator>>()));
            services.AddSingleton<Features.Running.IRunSelectionStore, Features.Running.RunSelectionStore>();
            services.AddSingleton<Features.Running.RunBarViewModel>();
            services.AddSingleton<Features.Running.RunPanelViewModel>();
            services.AddSingleton(_ => new Csharp.Editor.Protocol.Dotnet.SolutionBuilder());
            services.AddSingleton<Features.Running.BuildRunner>();
            services.AddSingleton<Features.Debugging.IBreakpointStore, Features.Debugging.BreakpointStore>();
            services.AddSingleton(provider => new Features.Debugging.BreakpointsViewModel(
                provider.GetRequiredService<Features.Debugging.IBreakpointStore>(),
                provider.GetRequiredService<Features.Editor.EditorWorkspaceViewModel>()));
            services.AddSingleton<Csharp.Editor.Debugging.Adapter.IDebugAdapterLauncher>(_ => new Csharp.Editor.Debugging.Adapter.SharpDbgLauncher());
            services.AddSingleton<Features.Debugging.DebugPanelViewModel>();
            services.AddSingleton<Infrastructure.ShellEnvironment>();
            services.AddSingleton(new Csharp.Editor.Protocol.Data.DataServerOptions(paths.LogsDirectory, [AppContext.BaseDirectory, Environment.CurrentDirectory]));
            services.AddSingleton<Csharp.Editor.Protocol.Data.IDataClient>(provider => new Csharp.Editor.Protocol.Data.DataServerClient(
                provider.GetRequiredService<Csharp.Editor.Protocol.Data.DataServerOptions>(),
                provider.GetRequiredService<ILoggerFactory>()));
            services.AddSingleton<Features.Database.IConnectionStore, Features.Database.ConnectionStore>();
            services.AddSingleton<Features.Database.DatabaseDialogs>();
            services.AddSingleton<Features.Database.IDatabaseDialogs>(provider => provider.GetRequiredService<Features.Database.DatabaseDialogs>());
            services.AddSingleton<Features.Toasts.ToastCenter>();
            services.AddSingleton<Features.Database.DatabaseViewModel>();
            services.AddSingleton<Features.Database.ResultsViewModel>();
            services.AddSingleton<Features.Database.SqlConsoles>();
            services.AddSingleton<Features.Database.Agent.AgentDatabases>();
            services.AddSingleton<Csharp.Editor.Protocol.Agent.Mcp.IMcpTool, Features.Database.Agent.ConnectionsTool>();
            services.AddSingleton<Csharp.Editor.Protocol.Agent.Mcp.IMcpTool, Features.Database.Agent.FindObjectsTool>();
            services.AddSingleton<Csharp.Editor.Protocol.Agent.Mcp.IMcpTool, Features.Database.Agent.DescribeTableTool>();
            services.AddSingleton<Csharp.Editor.Protocol.Agent.Mcp.IMcpTool, Features.Database.Agent.ExplainTool>();
            services.AddSingleton<Csharp.Editor.Protocol.Agent.Mcp.IMcpTool, Features.Database.Agent.QueryTool>();
            services.AddSingleton<MainWindowViewModel>();
            services.AddSingleton<MainWindow>();
            return services;
        }
    }

    /// <summary>
    /// O próprio executável em modo ponte. Aberta com <c>dotnet Csharp.Editor.App.dll</c>, o processo é o
    /// host do .NET, que precisa receber a dll.
    /// </summary>
    internal static IReadOnlyList<string> BridgeCommand(string processPath, string baseDirectory) =>
        Path.GetFileNameWithoutExtension(processPath) == "dotnet"
            ? [processPath, Path.Combine(baseDirectory, "Csharp.Editor.App.dll"), AgentBridge.Argument]
            : [processPath, AgentBridge.Argument];
}