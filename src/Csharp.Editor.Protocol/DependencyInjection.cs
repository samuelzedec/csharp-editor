using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.DependencyInjection;

namespace Csharp.Editor.Protocol;

public static class DependencyInjection
{
    extension(IServiceCollection services)
    {
        public IServiceCollection ConfigureProtocolLayer(RoslynServerOptions options)
        {
            services.AddSingleton(options);
            services.AddSingleton<DocumentSyncFeature>();
            services.AddSingleton<ILanguageServerFeature>(provider => provider.GetRequiredService<DocumentSyncFeature>());
            services.AddSingleton<ILanguageServerHost, RoslynLanguageServerHost>();
            return services;
        }
    }
}