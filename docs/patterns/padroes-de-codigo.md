# Padrões de código

Baseados nos padrões do autor (projeto `reservou-restaurants`), adaptados para uma aplicação desktop
com processo servidor. Na dúvida, siga o que já existe no código; se não existir, siga este arquivo.

## 1. Sintaxe

- File-scoped namespace, primary constructors, collection expressions (`[]`), pattern matching
  (`is not null`, `is ".sln" or ".slnx"`, `switch` expression), `var` quando o tipo é óbvio.
- `extension` blocks (C# 14) para métodos de extensão e registro de DI.
- `required` / `init` em modelos imutáveis; `record` / `readonly record struct` para valores.
- Classes `sealed` por padrão. `internal` por padrão; `public` só para o que outro projeto consome.
- `InternalsVisibleTo` para o projeto de testes quando precisar testar tipo `internal`.

## 2. Result e Error

Erros **esperados** (arquivo não encontrado, servidor indisponível, solução inválida) retornam
`Result`. Exceções ficam para bugs e falhas inesperadas. Cancelamento **sempre** propaga como
`OperationCanceledException` — nunca vira `Result`.

`src/Csharp.Editor.Core/Common/Result.cs` — mesmo desenho do Reservou, sem atributos de JSON:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Csharp.Editor.Core.Common;

public readonly record struct Unit
{
    public static readonly Unit Value = default;
}

public class Result<T>
{
    public T? Value { get; }
    public Error? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess { get; }

    [MemberNotNullWhen(true, nameof(Error))]
    [MemberNotNullWhen(false, nameof(Value))]
    public bool IsFailure => !IsSuccess;

    protected Result(bool isSuccess, Error? error = null, T? value = default)
    {
        if (isSuccess && error is not null)
            throw new InvalidOperationException();

        if (!isSuccess && error is null)
            throw new InvalidOperationException();

        IsSuccess = isSuccess;
        Error = error;
        Value = value;
    }

    public static Result<T> Success(T value) => new(true, value: value);
    public static Result<T> Fail(Error error) => new(false, error);

    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Fail(error);
}

public sealed class Result : Result<Unit>
{
    private Result(bool isSuccess, Error? error = null) : base(isSuccess, error, Unit.Value) { }

    public static Result Success() => new(true);
    public static new Result Fail(Error error) => new(false, error);

    public static implicit operator Result(Error error) => Fail(error);
}
```

`Error` com fábricas por tipo. Tipos adequados a uma IDE:

```csharp
namespace Csharp.Editor.Core.Common;

public enum ErrorType
{
    Failure = 1,      // falha inesperada já tratada
    Validation = 2,   // entrada inválida (caminho, argumento)
    NotFound = 3,     // arquivo, solução, símbolo não encontrado
    Conflict = 4,     // estado incompatível (documento já aberto, versão antiga)
    Unavailable = 5,  // servidor não iniciado, caiu ou ainda carregando
    Protocol = 6      // resposta inválida ou erro JSON-RPC do servidor
}

public sealed class Error
{
    public ErrorType Type { get; }
    public string Message { get; }
    public string? Code { get; }

    private Error(ErrorType type, string message, string? code)
        => (Type, Message, Code) = (type, message, code);

    public static Error Failure(string message, string? code = null) => new(ErrorType.Failure, message, code);
    public static Error Validation(string message, string? code = null) => new(ErrorType.Validation, message, code);
    public static Error NotFound(string message, string? code = null) => new(ErrorType.NotFound, message, code);
    public static Error Conflict(string message, string? code = null) => new(ErrorType.Conflict, message, code);
    public static Error Unavailable(string message, string? code = null) => new(ErrorType.Unavailable, message, code);
    public static Error Protocol(string message, string? code = null) => new(ErrorType.Protocol, message, code);
}
```

### Fluxo com early return

Métodos públicos orquestram; métodos privados pequenos retornam `Result` e logam o motivo:

```csharp
namespace Csharp.Editor.Protocol.Roslyn;

internal sealed class SolutionLoader(
    ILanguageServerClient client,
    ILogger<SolutionLoader> logger)
    : ISolutionLoader
{
    public async Task<Result<LoadedSolution>> LoadAsync(string path, CancellationToken cancellationToken)
    {
        var pathResult = ResolveSolutionPath(path);
        if (pathResult.IsFailure) return pathResult.Error;

        var openResult = await client.OpenSolutionAsync(pathResult.Value, cancellationToken);
        if (openResult.IsFailure) return openResult.Error;

        return new LoadedSolution(pathResult.Value);
    }

    private Result<string> ResolveSolutionPath(string path)
    {
        if (File.Exists(path) && Path.GetExtension(path) is ".sln" or ".slnx")
            return Path.GetFullPath(path);

        logger.LogWarning("Nenhuma solução encontrada em {Path}", path);
        return Error.NotFound($"Nenhuma solução encontrada em '{path}'.", SolutionLoaderCodes.NotFound);
    }
}
```

### Códigos de erro

Uma classe `{Feature}Codes` por feature, com constantes `snake_case`, usada em testes e na UI:

```csharp
public static class SolutionLoaderCodes
{
    public const string NotFound = "solution_not_found";
    public const string ServerUnavailable = "solution_server_unavailable";
}
```

## 3. Organização por feature

```
src/Csharp.Editor.Core/
  Common/            Result, Error, ErrorType
  Text/              TextPosition, TextRange, DocumentUri
  Diagnostics/       EditorDiagnostic, DiagnosticSeverity
  Language/          CompletionEntry, HoverInfo, DefinitionLocation

src/Csharp.Editor.Protocol/
  JsonRpc/           framing, conexão, correlação, cancelamento
  Lsp/Messages/      DTOs LSP + LspJsonContext (source-generated)
  Lsp/Client/        cliente LSP, ciclo de vida, sincronização de documentos
  Roslyn/            launcher, handshake, restore, SolutionLoader
  Mapping/           LSP → modelos do Core (a UI nunca vê DTO LSP)
  DependencyInjection.cs

src/Csharp.Editor.App/
  Features/
    Shell/           MainWindow, MainWindowViewModel
    Explorer/        ExplorerView, ExplorerViewModel, FileTreeNode
    Editor/          EditorView, EditorTabViewModel, DocumentSession
    Problems/        ProblemsView, ProblemsViewModel
    StatusBar/       StatusBarView, StatusBarViewModel
  Theme/             Tokens.axaml (cores, espaçamentos, raios, fontes), estilos sobrescritos
  Infrastructure/    DI, helpers de Dispatcher, métricas
  DependencyInjection.cs
```

## 4. Injeção de dependência

Um `DependencyInjection.cs` por projeto, com `extension` block — como no Reservou:

```csharp
using Microsoft.Extensions.DependencyInjection;

namespace Csharp.Editor.Protocol;

public static class DependencyInjection
{
    extension(IServiceCollection services)
    {
        public void ConfigureProtocolLayer()
        {
            services.AddSingleton<ILanguageServerClient, LanguageServerClient>();
            services.AddSingleton<ISolutionLoader, SolutionLoader>();
        }
    }
}
```

## 5. ViewModels (CommunityToolkit.Mvvm)

- `partial` properties com `[ObservableProperty]`, comandos com `[RelayCommand]`.
- ViewModels não conhecem tipos de Avalonia de controle nem DTOs LSP.
- Views com `x:DataType` (bindings compilados, obrigatório para AOT).

```csharp
namespace Csharp.Editor.App.Features.StatusBar;

internal sealed partial class StatusBarViewModel : ObservableObject
{
    [ObservableProperty]
    public partial ServerStatus Status { get; set; }

    [ObservableProperty]
    public partial int ErrorCount { get; set; }
}
```

## 6. Assíncrono e threads

- `CancellationToken` como último parâmetro de todo método assíncrono, sempre repassado.
- Em `Core` e `Protocol`: `ConfigureAwait(false)`. Na `App`, não.
- Notificações do servidor → `Channel<T>` → consumidor em background → `Dispatcher.UIThread.Post`
  aplicando em lote. Nunca `Dispatcher.UIThread.Invoke` síncrono a partir de background.
- `ValueTask` em caminhos quentes que frequentemente completam síncrono.
- Proibido: `async void` (exceto handlers de evento de UI), `.Result`, `.Wait()`, `Task.Run` para
  "desbloquear" código síncrono mal desenhado.

## 7. Logs

- Templates estruturados, mensagens em pt-br, nunca interpolação: `"Servidor reiniciado após {Attempts} tentativas"`.
- Caminho quente (protocolo, editor): `[LoggerMessage]` source-generated.

```csharp
internal static partial class LspLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Request {Method} cancelado após {ElapsedMs} ms")]
    public static partial void RequestCancelled(ILogger logger, string method, long elapsedMs);
}
```

## 8. Exceções

- `catch` genérico só em fronteiras: loop de leitura do protocolo, início do processo, handlers de
  comando da UI. Sempre loga e converte em estado visível (status `Erro`, notificação).
- Nunca engolir exceção em silêncio.
- `OperationCanceledException` não é erro: não logar como erro.

## 9. Comentários

Sem comentários óbvios. Se o código precisa de comentário para ser entendido, melhore nomes e
extraia métodos. Comentário só para explicar **por quê** (ex.: particularidade do servidor Roslyn).
