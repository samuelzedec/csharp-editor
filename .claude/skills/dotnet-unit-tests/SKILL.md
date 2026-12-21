---
name: dotnet-unit-tests
description: >
  Use esta skill sempre que criar, ajustar ou revisar testes unitários neste repositório.
  Triggers: "cria testes", "adiciona testes unitários", "cobre isso com testes", "teste de regressão",
  correção de bug, ou qualquer arquivo dentro de tests/Csharp.Editor.UnitTests.
---

# Testes unitários

## Stack

```xml
<PackageReference Include="Bogus" />
<PackageReference Include="Microsoft.Testing.Extensions.CodeCoverage" />
<PackageReference Include="Microsoft.Testing.Extensions.TrxReport" />
<PackageReference Include="NSubstitute" />
<PackageReference Include="Shouldly" />
<PackageReference Include="xunit.v3" />
```

Sem FluentAssertions e sem Builders: asserções com **Shouldly**, dados com **Fakers do Bogus**.
`GlobalUsings.cs` do projeto: `Bogus`, `Shouldly`, `Xunit`.

## Estrutura

```
tests/Csharp.Editor.UnitTests/
  Fakers/
    Core/          TextRangeFaker.cs, EditorDiagnosticFaker.cs
    Protocol/      LspDiagnosticFaker.cs
  Core/            espelha src/Csharp.Editor.Core
  Protocol/        espelha src/Csharp.Editor.Protocol
  App/             espelha src/Csharp.Editor.App (só ViewModels e lógica, nunca controles visuais)
```

- Um arquivo de teste por classe de produção.
- Fakers sempre em `Fakers/`, um `Faker<T>` por tipo; nunca dentro do arquivo de teste.

## Nomenclatura

Método em inglês: `[Contexto]_[Cenário]_[ResultadoEsperado]`.
`DisplayName` obrigatório, em pt-br, dizendo o que deve acontecer.

```csharp
[Fact(DisplayName = "Deve ler duas mensagens quando chegarem no mesmo buffer")]
[Trait("Category", "Success")]
public async Task ReadAsync_TwoMessagesInOneBuffer_ShouldReturnBoth() { }
```

## Trait

Exatamente um por teste: `[Trait("Category", "Success")]` (caminho feliz) ou
`[Trait("Category", "Failed")]` (erro, exceção, cancelamento, entrada inválida).

## Regras

1. AAA com os comentários `// Arrange`, `// Act`, `// Assert` (ou `// Act & Assert`). Nenhum outro comentário.
2. Sem `if`/`for`/`switch` no corpo do teste.
3. Um comportamento por `[Fact]`; variações de entrada com `[Theory]`.
4. Fakers em vez de valores mágicos (`"abc"`, `"teste"`) quando fizer sentido.
5. Shouldly sempre; nunca `Assert.*` do xUnit.
6. NSubstitute para dependências; nunca classes fake manuais (exceto streams/pipes em memória).
7. Testes assíncronos usam `TestContext.Current.CancellationToken`.
8. Mudou comportamento ou corrigiu bug → teste com prefixo `Regression_` ou `BugFix_`.
9. Nunca altere código de produção sem o teste correspondente.

## Templates

### Result

```csharp
[Fact(DisplayName = "Deve ser falha e expor o erro quando criado a partir de um erro")]
[Trait("Category", "Failed")]
public void Result_FromError_ShouldBeFailure()
{
    // Arrange
    var error = Error.NotFound(new Faker().System.FilePath());

    // Act
    Result<string> result = error;

    // Assert
    result.IsFailure.ShouldBeTrue();
    result.Error.ShouldBe(error);
}
```

### Protocolo com pipe em memória

```csharp
[Fact(DisplayName = "Deve montar a mensagem quando o conteúdo chegar em partes")]
[Trait("Category", "Success")]
public async Task ReadAsync_PartialContent_ShouldAssembleMessage()
{
    // Arrange
    var pipe = new Pipe();
    var reader = new MessageReader(pipe.Reader);
    var payload = """{"jsonrpc":"2.0","method":"initialized","params":{}}"""u8.ToArray();
    var header = Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");

    // Act
    await pipe.Writer.WriteAsync(header.Concat(payload[..10]).ToArray(), TestContext.Current.CancellationToken);
    var pending = reader.ReadAsync(TestContext.Current.CancellationToken);
    await pipe.Writer.WriteAsync(payload[10..], TestContext.Current.CancellationToken);
    var message = await pending;

    // Assert
    message.Length.ShouldBe(payload.Length);
}
```

### ViewModel

```csharp
[Fact(DisplayName = "Deve contar apenas erros quando houver erros e avisos")]
[Trait("Category", "Success")]
public void Apply_MixedDiagnostics_ShouldCountOnlyErrors()
{
    // Arrange
    var errors = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate(3);
    var warnings = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Warning).Generate(2);
    var viewModel = new StatusBarViewModel();

    // Act
    viewModel.Apply([.. errors, .. warnings]);

    // Assert
    viewModel.ErrorCount.ShouldBe(3);
}
```
