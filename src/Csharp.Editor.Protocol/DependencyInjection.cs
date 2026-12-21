using Csharp.Editor.Core.Agent;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Agent.Mcp;
using Csharp.Editor.Protocol.Agent.Mcp.Code;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol;

public static class DependencyInjection
{
    extension(IServiceCollection services)
    {
        public IServiceCollection ConfigureAgent(ClaudeOptions options)
        {
            services.AddSingleton(options);
            services.AddSingleton<ApprovalTool>();
            services.AddSingleton<IMcpTool>(provider => provider.GetRequiredService<ApprovalTool>());
            services.AddSingleton<CodeLookup>();
            services.AddSingleton<IMcpTool, DiagnosticsTool>();
            services.AddSingleton<IMcpTool, DefinitionTool>();
            services.AddSingleton<IMcpTool, HoverTool>();
            services.AddSingleton<IMcpTool, ReferencesTool>();
            services.AddSingleton<IMcpTool, ImplementationsTool>();
            services.AddSingleton<IMcpTool, SymbolsTool>();
            services.AddSingleton(provider => new McpServer([.. provider.GetServices<IMcpTool>()], provider.GetRequiredService<ILoggerFactory>()));
            services.AddSingleton<IAgentSession, ClaudeSession>();
            return services;
        }

        public IServiceCollection ConfigureProtocolLayer(RoslynServerOptions options)
        {
            services.AddSingleton(options);
            services.AddSingleton<DocumentSyncFeature>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<DocumentSyncFeature>());
            services.AddSingleton<DiagnosticsFeature>();
            services.AddSingleton<LanguageFeatures>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<LanguageFeatures>());
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<DiagnosticsFeature>());
            services.AddSingleton<Lsp.Files.FileWatchingFeature>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<Lsp.Files.FileWatchingFeature>());
            services.AddSingleton<Lsp.Restore.RestoreFeature>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<Lsp.Restore.RestoreFeature>());
            services.AddSingleton<Lsp.Editing.WorkspaceEditFeature>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<Lsp.Editing.WorkspaceEditFeature>());
            services.AddSingleton<ILanguageServerHost, RoslynLanguageServerHost>();
            return services;
        }
    }
}