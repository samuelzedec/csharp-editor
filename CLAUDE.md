# Csharp.Editor

IDE leve para .NET: UI em Avalonia (NativeAOT) e inteligência de linguagem baseada no Roslyn,
rodando **fora do processo** da UI, com um engine de análise estilo ReSharper nas fases seguintes.

- Visão, diferencial e roadmap: [`docs/specs/00-visao.md`](docs/specs/00-visao.md)
- Arquitetura: [`docs/specs/01-arquitetura.md`](docs/specs/01-arquitetura.md)
- Decisões já tomadas (não reabrir sem motivo): [`docs/adr/`](docs/adr/)
- Funcionalidades aprovadas para fases futuras: [`docs/specs/backlog.md`](docs/specs/backlog.md)
- Padrões de código com exemplos: [`docs/patterns/padroes-de-codigo.md`](docs/patterns/padroes-de-codigo.md)

> **Fase atual: Fase 1E — Executar e depurar.** Spec: [`docs/specs/08-fase-1e-executar-depurar.md`](docs/specs/08-fase-1e-executar-depurar.md)
> Próximas, já com spec aprovada: 1F (`09`, depois da 1E) e 1G (`10`, pode andar em paralelo à 1E).
> Fases concluídas: 0, 1A, 1C, 1B e 1D (relatórios em `docs/reports/`).
> Em paralelo: **Claude integrado**. Spec: [`docs/specs/06-claude-integrado.md`](docs/specs/06-claude-integrado.md)
> Em paralelo: **Banco de dados**. Spec: [`docs/specs/07-banco-de-dados.md`](docs/specs/07-banco-de-dados.md)

## Como trabalhar neste repositório

1. Antes de codar, leia a spec da fase atual e os ADRs citados nela.
2. Apresente um plano curto (etapas + pacotes) e espere aprovação antes de começar uma etapa nova.
3. Trabalhe **uma etapa por vez**, na ordem da spec. Cada etapa termina com:
   `dotnet format` → `dotnet build` sem warnings → `dotnet test` verde → commit (skill `git-commits`).
   **Nunca faça commit ou push sem rodar `dotnet format` na solução antes**, mesmo que os hooks já
   tenham formatado os arquivos: o hook só cobre o que foi editado pelo Claude.
4. **Escopo é lei.** O que está em "Fora de escopo" na spec não é implementado, nem "de brinde".
5. **Não decida arquitetura em silêncio.** Se algo da spec não funcionar como descrito (API diferente,
   pacote incompatível com AOT, protocolo diferente do esperado), pare, explique o que encontrou e
   proponha alternativas. Decisão aceita vira ADR (skill `adr`).
6. Spec ambígua → pergunte. Não invente requisito.
7. Nunca invente versão de pacote: resolva com `dotnet package search` / `dotnet add package` e confira
   compatibilidade com `net11.0`.
8. Ao terminar a fase, preencha o relatório em `docs/reports/` pedido pela spec.

## Build & Test

```bash
dotnet format          # sempre antes de commit/push
dotnet format --verify-no-changes   # deve passar sem alterações
dotnet build
dotnet test
dotnet run --project src/Csharp.Editor.App                                              # abre na tela inicial
dotnet run --project src/Csharp.Editor.App -- samples/SampleSolution/SampleSolution.slnx  # abre a solução direto
dotnet publish src/Csharp.Editor.App -c Release -r osx-arm64 -o publish/osx-arm64        # AOT; no macOS gera "Csharp Editor.app" (ADR-0019)
```

- SDK fixado em `global.json` (.NET 11); runner de testes: Microsoft.Testing.Platform
- `Directory.Build.props` liga `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild` e `runtime-async=on`
- Testes de integração sobem o `roslyn-language-server` real contra `samples/` (ver spec da Fase 0)

## Estrutura

```
src/
  Csharp.Editor.Core/              # sem dependências: Result/Error, modelos, abstrações
  Csharp.Editor.Protocol/          # JSON-RPC + cliente LSP próprio, integração com o Roslyn LSP
  Csharp.Editor.Terminal/          # emulador VT/xterm próprio e sessão PTY, sem UI (ADR-0014)
  Csharp.Editor.Testing/           # clientes próprios de MTP e VSTest para descobrir e rodar testes, sem UI (ADR-0017)
  Csharp.Editor.Debugging/         # executar e depurar: projetos executáveis, perfis e cliente DAP do SharpDbg, sem UI (ADR-0025)
  Csharp.Editor.Data/              # bancos de dados: abstração, adaptadores Oracle e PostgreSQL, sessões (ADR-0021)
  Csharp.Editor.Data.Server/       # processo do servidor de dados, JSON-RPC sobre stdio, sem AOT (ADR-0021)
  Csharp.Editor.App/               # Avalonia: shell, editor, painéis (organizado por feature)
tests/
  Csharp.Editor.UnitTests/
  Csharp.Editor.IntegrationTests/  # servidor LSP real contra samples/
samples/                           # soluções de teste, ISOLADAS do build deste repositório
docs/  specs/ adr/ patterns/ reports/
```

Dependências sempre para dentro: `App → Protocol → Core`, `App → Terminal → Core`, `App → Testing → Protocol → Core`
e `App → Debugging → Protocol → Core` (o `Testing` e o `Debugging` usam do `Protocol` só o `JsonRpcConnection` e a
consulta ao `dotnet`/MSBuild de `Protocol/Dotnet`). O servidor de dados é outro processo:
`Data.Server → Data → Core` e `Data.Server → Protocol`; a App nunca referencia `Data` nem driver de
banco (ADR-0021). `Core` não depende de nenhum projeto nem
de pacote de UI. Projetos novos (Backend/engine, Debugger, Decompiler, NuGet) só entram via spec/ADR.

## Regras de arquitetura (não negociáveis)

- **Processos separados.** A UI nunca hospeda Roslyn nem MSBuild. Toda inteligência de linguagem
  vem de um processo servidor via LSP ([ADR-0001](docs/adr/0001-processos-separados.md)).
- **UI thread só desenha.** Proibido na UI thread: I/O, parsing, JSON, `.Result`, `.Wait()`,
  `GetAwaiter().GetResult()`. Atualizações vindas do servidor entram via `Dispatcher.UIThread.Post`.
- **Tudo assíncrono e cancelável.** `CancellationToken` propagado em toda chamada. Request cuja
  versão de documento ficou obsoleta é cancelada (`$/cancelRequest`) e o resultado é descartado.
- **MSBuild é a fonte de verdade.** Nunca ler `.csproj`, `Directory.Build.props`,
  `Directory.Packages.props` ou `global.json` "na mão" para decidir como algo compila
  ([ADR-0005](docs/adr/0005-msbuild-fonte-de-verdade.md)).
- **NativeAOT na App.** Bindings compilados (`x:DataType` + `x:CompileBindings="True"`), JSON com
  `System.Text.Json` source-generated, sem reflection, sem `dynamic`. Warnings de trim/AOT são erros.
- **Toda ação é um comando.** Ações da UI passam pelo registro de comandos com id estável; atalhos
  vêm do keymap, nunca de `KeyDown` em controle ([ADR-0009](docs/adr/0009-comandos-e-keymaps.md)).
- **Configuração e estado do usuário** (recentes, settings) em JSON no diretório de dados do usuário,
  com `System.Text.Json` source-generated e gravação atômica. Nunca segredo em arquivo.
- **Roslyn só por APIs públicas.** Nada de reflection em tipos `internal`.
- **Debugger só SharpDbg** (MIT), por DAP e dentro do pacote do app. Nunca vsdbg — a licença proíbe
  uso fora de VS/VS Code ([ADR-0025](docs/adr/0025-debugger-sharpdbg.md), que substitui a ADR-0006).

## Padrões de código (resumo)

Detalhes e exemplos em [`docs/patterns/padroes-de-codigo.md`](docs/patterns/padroes-de-codigo.md).

- C# mais recente: file-scoped namespace, primary constructors, collection expressions, pattern
  matching, `extension` blocks para registro de DI, `field` keyword quando ajudar
- `sealed` por padrão; `internal` por padrão — `public` só o que é contrato entre projetos
- Erros **esperados** → `Result` / `Result<T>` com `Error` tipado. Exceção só para bug ou falha
  inesperada. Cancelamento propaga como `OperationCanceledException`, nunca vira `Result`
- Organização por **feature** (vertical slice), não por tipo técnico
- Logs estruturados com template (`{DocumentUri}`), mensagens em pt-br, nunca interpolação;
  em caminho quente use `[LoggerMessage]`
- Sem comentários óbvios; XML doc em pt-br só em contratos públicos

## Convenções

- **Pacotes:** Central Package Management — versão só em `Directory.Packages.props`, nunca em `.csproj`
- **Idioma:** código, nomes e identificadores em inglês; docs, `DisplayName` de testes, logs,
  mensagens de erro e commits em pt-br
- **Commits:** skill `git-commits` (`tipo(escopo): descrição em pt-br`, um escopo por commit)
- **Testes:** skills `dotnet-unit-tests` e `dotnet-integration-tests` — xUnit v3, Shouldly,
  NSubstitute (só unit), Bogus, `DisplayName` em pt-br, um trait `Success`/`Failed`
- **Decisões:** skill `adr`
- **Warnings:** não suprimir sem justificativa escrita no código e no commit
- **Formatação automática (hooks em `.claude/settings.json`):** cada `.cs` salvo passa por
  `dotnet format whitespace`; ao fim de cada resposta, `dotnet format` completo roda nos arquivos
  alterados. Se o hook devolver problemas, corrija-os antes de encerrar — não desative o hook

## Referência de estilo

`~/Developer/reservou-platform/reservou-restaurants` é a referência de estilo do autor
(Result/Error, organização por feature, testes, commits). Consulte como exemplo; **não** traga
dependências de web (Mediator, EF Core, MassTransit, FluentValidation) para este projeto.
