using System.Globalization;

using Csharp.Editor.Data;
using Csharp.Editor.Data.Secrets;
using Csharp.Editor.Data.Server;
using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging;

// Servidor de dados (ADR-0021): JSON-RPC, uma mensagem por linha, pela entrada e saída padrão. A saída padrão é
// só do protocolo; log vai para a saída de erro, que a IDE grava no log dela.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

using var loggerFactory = LoggerFactory.Create(builder => builder
    .SetMinimumLevel(Environment.GetEnvironmentVariable("CSHARP_EDITOR_DATA_LOG") == "debug" ? LogLevel.Debug : LogLevel.Information)
    .AddProvider(new StandardErrorLoggerProvider()));
var logger = loggerFactory.CreateLogger("Csharp.Editor.Data.Server");

await using var service = new DataService(DataService.DefaultEngines, SecretStores.ForCurrentSystem(), loggerFactory.CreateLogger<DataService>());
await using var connection = JsonRpcConnection.FromStreams(Console.OpenStandardInput(), Console.OpenStandardOutput(), logger, framing: MessageFraming.Lines);
new DataServerHost(service).Register(connection);
connection.Start();
await connection.Completion.ConfigureAwait(false);