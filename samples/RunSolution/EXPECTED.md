# RunSolution — resultados esperados

Solução para a barra de execução e o executar/depurar da Fase 1E
([spec 08](../../docs/specs/08-fase-1e-executar-depurar.md)).

| Projeto | Tipo | Na barra de execução |
| --- | --- | --- |
| `src/Hello.Console` | `Exe`, `net11.0` | `Hello.Console`. Escreve uma linha verde e os argumentos; com `--ask`, lê um nome da entrada; com `--sum`, soma num método async (`Counter.cs`) para a depuração; com `--crash`, termina numa exceção não tratada |
| `src/Hello.Web` | `Microsoft.NET.Sdk.Web`, `net11.0` | `Hello.Web: http` e `Hello.Web: https`. O perfil `IIS Express` fica de fora |
| `src/Hello.Multi` | `Exe`, `net11.0;net10.0` | `Hello.Multi (net11.0)` e `Hello.Multi (net10.0)` |
| `src/Hello.Lib` | biblioteca | não aparece |
| `tests/Hello.Tests` | xUnit v3 (MTP) | não aparece, **depois do restore** |

Total na barra: **5 configurações**, na ordem do `dotnet sln list` (alfabética): `Hello.Console`,
`Hello.Multi (net11.0)`, `Hello.Multi (net10.0)`, `Hello.Web: http` e `Hello.Web: https`.

## Projeto de teste antes do restore

Quem define `IsTestProject` e `IsTestingPlatformApplication` é o pacote `xunit.v3`. Antes do
restore, o MSBuild avalia `tests/Hello.Tests` como um `Exe` comum e ele aparece na barra. A IDE
avalia de novo quando o servidor termina de carregar os projetos e depois de cada restore.

## Como reproduzir

```bash
cd samples/RunSolution
dotnet restore
dotnet msbuild src/Hello.Multi/Hello.Multi.csproj -getProperty:OutputType -getProperty:TargetFrameworks
dotnet run --project src/Hello.Web --launch-profile http
```
