# TestSolution — resultados esperados

Solução para o runner de testes da Fase 1B ([ADR-0017](../../docs/adr/0017-runner-de-testes.md)).
O mesmo conjunto de testes roda em cada framework e plataforma. Não corrija o erro proposital de
`Calculadora.Multiplicar` (soma em vez de multiplicar): o teste `Multiplicar_DoisNumeros_Falha`
depende dele.

| Projeto | Framework | Plataforma |
| --- | --- | --- |
| `tests/XunitV3.Tests` | xUnit v3 4.0.4 | Microsoft.Testing.Platform (modo servidor) |
| `tests/XunitV2.Tests` | xUnit 2.9.3 + `xunit.runner.visualstudio` 4.0.2 | VSTest |
| `tests/NUnit.Tests` | NUnit 5.0.0 + `NUnit3TestAdapter` 6.4.0 | VSTest |
| `tests/MSTest.Tests` | MSTest 4.5.3 (`MSTest.TestAdapter`) | VSTest |

## Testes de cada projeto (classe `CalculadoraTests`)

| Teste | Resultado | Observação |
| --- | --- | --- |
| `Somar_DoisNumeros_Passa` | passa | |
| `Multiplicar_DoisNumeros_Falha` | falha | mensagem do assert com esperado 6 e obtido 5, e stack trace |
| `Ignorado` | ignorado | motivo "Ignorado de propósito" |
| `Somar_Casos_Passa` | passa | 2 casos, cada um aparece como teste próprio |
| `Saida_EscreveTexto_Passa` | passa | escreve "saída do teste" na saída do teste |
| `Lento_DezSegundos_Passa` | passa | leva uns 10 s. Serve para testar o cancelamento |

Total por projeto: **7 testes**: 5 passam, 1 falha e 1 é ignorado.

## Como reproduzir

O `global.json` desta pasta fixa o mesmo SDK do repositório, mas **sem** o `test.runner` de MTP do
`global.json` da raiz. Assim o `dotnet test` usa VSTest nos três projetos que dependem dele.

```bash
dotnet build TestSolution.slnx
dotnet test tests/XunitV2.Tests --no-build   # e NUnit.Tests, MSTest.Tests
tests/XunitV3.Tests/bin/Debug/net11.0/XunitV3.Tests   # MTP: o executável roda os testes
```

O `dotnet test` dos três projetos VSTest e o executável do xUnit v3 terminam com o mesmo resumo:
`Failed: 1, Passed: 5, Skipped: 1, Total: 7` (o xUnit v3 escreve `Total: 7, Failed: 1, Skipped: 1`).
