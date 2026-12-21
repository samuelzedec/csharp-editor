# 02 — Fase 0: Spike

## Objetivo

Provar que **Avalonia + roslyn-language-server fora do processo** entregam uma experiência leve e
correta de edição de C#: abrir uma solução real, ver erros iguais aos do `dotnet build`, ter
completion, hover e go-to-definition, sem a UI travar.

O resultado é uma decisão: seguir com esta arquitetura ou revisar a escolha de UI antes da Fase 1.

ADRs que valem para esta fase: 0001, 0002, 0003, 0004, 0005, 0008, 0009.

## Entregas

### E1 — Estrutura da solução

- Projetos (todos em `Csharp.Editor.slnx`):
  - `src/Csharp.Editor.Core` (classlib)
  - `src/Csharp.Editor.Protocol` (classlib, referencia Core)
  - `src/Csharp.Editor.App` (Avalonia desktop, referencia Protocol e Core)
  - `tests/Csharp.Editor.UnitTests`
  - `tests/Csharp.Editor.IntegrationTests`
- Versões só em `Directory.Packages.props` (CPM). Resolver versões estáveis compatíveis com `net11.0`.
- Pacotes esperados (confirmar nomes e versões antes de adicionar):
  - App: `Avalonia`, `Avalonia.Desktop`, `Avalonia.Fonts.Inter`, `Semi.Avalonia`,
    `Avalonia.AvaloniaEdit`, `Semi.Avalonia.AvaloniaEdit`, `AvaloniaEdit.TextMate`,
    `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Logging`
  - Protocol: `Microsoft.Extensions.Logging.Abstractions` (JSON-RPC é próprio — ADR-0008)
  - Testes: `xunit.v3`, `Shouldly`, `NSubstitute`, `Bogus`,
    `Microsoft.Testing.Extensions.CodeCoverage`, `Microsoft.Testing.Extensions.TrxReport`
- App configurada para AOT: `PublishAot=true`, `IsAotCompatible=true` em Core e Protocol,
  `AvaloniaUseCompiledBindingsByDefault=true`.

### E2 — Core

- `Result`, `Result<T>`, `Error`, `ErrorType` no padrão de `docs/patterns/padroes-de-codigo.md`.
- Modelos de editor independentes de LSP: `TextPosition`, `TextRange`, `DocumentUri`,
  `DiagnosticSeverity`, `EditorDiagnostic`, `CompletionEntry`, `HoverInfo`, `DefinitionLocation`.
- Testes unitários de tudo que tiver regra.

### E3 — JSON-RPC e cliente LSP (Protocol)

- Transporte stdio com framing `Content-Length` (leitura e escrita via `System.IO.Pipelines`).
- Serialização com `System.Text.Json` **source-generated** (`JsonSerializerContext`), só com os tipos
  LSP usados nesta fase. Sem `JsonDocument` genérico no caminho quente quando houver tipo.
- Correlação request/response por id, notificações, e **requests vindos do servidor**
  (o cliente precisa responder, senão o servidor trava). Responder pelo menos:
  `client/registerCapability`, `client/unregisterCapability`, `window/workDoneProgress/create`,
  `workspace/configuration` (retornar valores padrão), `window/showMessageRequest`.
  Request desconhecido → erro JSON-RPC `MethodNotFound`, nunca silêncio.
- Cancelamento: `CancellationToken` cancelado → envia `$/cancelRequest` e completa a task como cancelada.
- Log opcional do tráfego bruto em arquivo (`logs/lsp-trace.log`), ligado por variável de ambiente
  `CSHARP_EDITOR_LSP_TRACE=1`.
- Testes unitários com pipes em memória (framing, mensagens parciais, várias mensagens num buffer,
  cancelamento, request do servidor).

### E4 — Integração com o roslyn-language-server

- Instalação: confirmar como o servidor é distribuído hoje (pacote `roslyn-language-server` como
  dotnet tool prerelease no nuget.org). Preferir **ferramenta local** no `dotnet-tools.json`.
  Se não for viável, documentar e propor alternativa (ex.: baixar para `.tools/`).
- Ciclo de vida: iniciar processo, `initialize` com as capabilities que o cliente realmente suporta,
  `initialized`, `shutdown`/`exit` ao fechar. Detectar crash → status `Erro` + reiniciar com backoff
  (máx. 3 tentativas).
- **Handshake específico do Roslyn** (não é LSP padrão). Antes de implementar, estudar como fazem
  `roslyn.nvim` e a extensão C# do VS Code (`dotnet/vscode-csharp`, pasta `src/lsptoolshost`):
  - argumentos de linha de comando do servidor (stdio, log level, diretório de log);
  - notificação para abrir solução / projetos (esperado algo como `solution/open` e `project/open`);
  - notificação de fim de carga (esperado algo como `workspace/projectInitializationComplete`);
  - request de restore (esperado algo como `workspace/_roslyn_projectNeedsRestore`) → executar
    `dotnet restore` no caminho pedido e responder.
  Confirmar os nomes no código-fonte; **não** confiar nesta lista.
- **Diagnostics:** o Roslyn usa principalmente *pull diagnostics* (`textDocument/diagnostic`).
  Anunciar a capability e implementar pull com debounce; aceitar também `publishDiagnostics`.

### E5 — Shell da UI

- Janela com barra de título própria (`ExtendClientAreaToDecorationsHint`), tema **escuro** Semi,
  fonte de UI Inter, fonte de código JetBrains Mono → Cascadia Code → monospace do sistema.
- Layout: explorer à esquerda, abas de editor no centro, painel de problemas embaixo, status bar.
- **Explorer com dois modos** (como no Rider), alternados por um seletor no topo do painel e pelo
  comando `explorer.toggleView`; o modo escolhido é persistido:
  - **Solução:** nó raiz da solução → projetos (na ordem e nas pastas de solução do `.sln`/`.slnx`)
    → conteúdo de cada projeto. Ler o arquivo de solução com a biblioteca oficial
    `Microsoft.VisualStudio.SolutionPersistence` (lê `.sln` e `.slnx`), não com parser próprio.
    Nesta fase o conteúdo do projeto é a pasta dele **filtrada** (sem `bin/`, `obj/`), com aninhamento
    simples por nome (`appsettings.Development.json` sob `appsettings.json`, `X.axaml.cs` sob
    `X.axaml`). Fidelidade total ao MSBuild (itens linkados, `Compile Remove`, nó Dependencies) fica
    para a Fase 2 — ver backlog.
  - **Sistema de arquivos:** árvore da pasta raiz como está no disco, ignorando só `.git/`, `bin/`,
    `obj/`, `.vs/`, `.idea/`.
  - Nos dois modos: **virtualizada**, carregamento preguiçoso por pasta, atualização por
    `FileSystemWatcher` com debounce, e o arquivo da aba ativa fica selecionado na árvore
    (comando `explorer.revealActiveFile`).
- **Ícones de arquivos e pastas: tema Symbols** (Miguel Solorio, licença MIT,
  `github.com/miguelsolorio/vscode-symbols`):
  - copiar os SVGs usados para `src/Csharp.Editor.App/Assets/Icons/Symbols/`, junto com a licença;
    criar `THIRD-PARTY-NOTICES.md` na raiz com a atribuição;
  - mapear ícone por nome exato de arquivo, depois por extensão, depois ícone genérico, a partir do
    mapeamento do próprio tema (o JSON do tema VS Code), convertido para uma tabela C# gerada;
  - ícones específicos do ecossistema .NET quando o tema tiver: `.cs`, `.csproj`, `.sln`/`.slnx`,
    `.props`/`.targets`, `appsettings*.json`, `.editorconfig`, `global.json`, `nuget.config`;
  - pastas com ícone de fechada/aberta e associações por nome (`src`, `tests`, `docs`…);
  - renderização compatível com AOT: preferir converter os SVGs em geometria Avalonia
    (`StreamGeometry`) em tempo de build; se usar uma biblioteca de SVG em runtime, confirmar AOT e
    registrar no relatório.
  - Ícones de **tipos de símbolo de código** (classe, método, propriedade) na completion não fazem
    parte do Symbols: usar um conjunto simples próprio nesta fase.
- Status bar: estado do servidor (`Iniciando`, `Carregando projetos`, `Pronto`, `Erro`), linha:coluna,
  contagem de erros/avisos.
- Abrir solução: argumento de linha de comando e diálogo "Abrir" (`.sln`, `.slnx` ou pasta).

### E6 — Editor

- AvaloniaEdit com realce TextMate para C# (realce léxico imediato, sem depender do servidor).
- Sincronização: `didOpen` / `didChange` incremental com versão / `didSave` / `didClose`.
- Diagnostics: sublinhado ondulado por severidade + tooltip com a mensagem; painel de problemas com
  arquivo, linha, código (`CS0103`), mensagem; clique navega.
- Completion: popup em gatilho (`.`, digitação de identificador, `Ctrl+Space`), filtro local enquanto
  digita, `completionItem/resolve` para detalhes, cancela request obsoleto.
- Hover: tooltip com assinatura/documentação (Markdown → texto simples é suficiente).
- Go-to-definition: `F12` e `Cmd/Ctrl+clique`; abre o arquivo na posição. Definição em metadata
  (sem fonte) → mensagem "decompilação chega na Fase 1".

### E7 — Solução de teste em `samples/`

- `samples/SampleSolution/` com `SampleSolution.slnx` e 3 projetos: `Sample.Domain` (classlib),
  `Sample.Api` (Minimal API), `Sample.Tests` (xUnit v3).
- **Isolamento do build do repositório:** o MSBuild procura `Directory.Build.props`,
  `Directory.Packages.props` e `global.json` subindo pastas. A amostra deve ter os seus próprios
  `Directory.Build.props` e `Directory.Packages.props` em `samples/SampleSolution/`, **sem importar**
  os da raiz, para provar que a IDE respeita os arquivos da solução aberta.
- O `Directory.Build.props` da amostra liga `Nullable` e `TreatWarningsAsErrors`; CPM ativo com ao
  menos um pacote real.
- Um `.editorconfig` em `Sample.Api/` com `indent_size = 2`, para testar a precedência sobre a
  configuração do usuário.
- `samples/BrokenSolution/`: cópia mínima com erros conhecidos e documentados num `EXPECTED.md`
  (ex.: `CS0103`, `CS8602` virando erro por `TreatWarningsAsErrors`, pacote referenciado sem
  `PackageVersion` → `NU1010`).

### E8 — Tela inicial, tema de código e comandos

- **Tela inicial.** Sem argumento de linha de comando, a IDE abre numa tela de boas-vindas (estilo
  Rider), não num projeto:
  - lista de soluções recentes (nome, caminho, data da última abertura), mais recente no topo;
  - busca por nome enquanto digita; `Enter` ou clique abre; ação para remover da lista;
  - caminho que não existe mais aparece esmaecido, com opção de remover;
  - botões "Abrir solução…", "Abrir pasta…" e "Abrir terminal";
  - em cada item recente, ação "Abrir no terminal" (na pasta da solução);
  - fechar a solução volta para a tela inicial.
  Recentes salvos em `recent.json` no diretório de dados do usuário
  (`Environment.SpecialFolder.ApplicationData`/`Csharp.Editor/`), com `System.Text.Json`
  source-generated, no máximo 20 itens, gravação atômica (arquivo temporário + rename).
- **Tema de código escuro inspirado no Fleet.** Fundo neutro escuro, cores de baixa saturação,
  distinção clara entre palavras-chave, tipos, métodos, strings, números e comentários.
  Tema TextMate **próprio** em `src/Csharp.Editor.App/Theme/`, com as mesmas cores expostas como
  tokens. Não copiar arquivos de tema da JetBrains; a paleta é nossa. Antes de seguir, gerar uma
  captura de tela do editor com um arquivo C# real e pedir aprovação da paleta ao usuário.
- **Pontos de espaço em branco (estilo Rider).** Espaço como `·` e tab como `→`, em cor de baixo
  contraste. Três modos: `Off`, `Always`, `Selection` (só no texto selecionado). Padrão: `Always`.
  Alternável por comando e pelo painel de configurações. O AvaloniaEdit já desenha `Always`; se o
  modo `Selection` exigir um renderer próprio que custe mais de meio dia, entregar `Off`/`Always` e
  registrar no relatório.
- **Indentação com espaços por padrão.** A tecla `Tab` insere espaços (padrão: 4), `Shift+Tab`
  remove um nível, e `Backspace` numa indentação de espaços apaga um nível inteiro. O usuário pode
  trocar para tabs reais no painel de configurações.
- **Precedência do `.editorconfig`.** Quando o arquivo aberto é coberto por um `.editorconfig` com
  `indent_style`, `indent_size` ou `tab_width`, esses valores vencem a configuração do usuário para
  aquele arquivo (como no Rider). Ler o `.editorconfig` com uma biblioteca de parsing existente e
  compatível com AOT; isso é configuração de edição, não de compilação, então não conflita com o
  ADR-0005. A status bar mostra a indentação efetiva do arquivo (ex.: `Espaços: 4` ou `Tab: 4`).
- **Painel de configurações básicas.** Aberto pelo comando `settings.open` (`Mod+,`), como uma aba
  ou janela simples, com alterações aplicadas na hora e salvas em `settings.json` (mesmo diretório
  dos recentes). Campos desta fase:

  | Seção | Configuração | Padrão |
  | --- | --- | --- |
  | Editor | Tab insere espaços | Sim |
  | Editor | Tamanho da indentação | 4 |
  | Editor | Mostrar espaços em branco | `Always` |
  | Editor | Números de linha | Sim |
  | Editor | Destacar linha atual | Sim |
  | Editor | Quebra de linha automática | Não |
  | Fonte | Família da fonte de código | JetBrains Mono → Cascadia Code → monospace |
  | Fonte | Tamanho da fonte | 13 |
  | Fonte | Ligaduras | Sim |
  | Terminal | App de terminal externo | Padrão do sistema |

  Campo sobrescrito por `.editorconfig` no arquivo atual mostra o aviso
  "Definido pelo .editorconfig". Sem busca, sem configurações por solução e sem schema nesta fase.
- **Abrir terminal externo.** Comando `terminal.openExternal` que abre o terminal do sistema na
  pasta certa: na tela inicial, a pasta do item selecionado (ou a pasta do usuário); com solução
  aberta, a pasta da solução; no explorer, ação de contexto "Abrir no terminal" na pasta clicada.
  Atalho padrão `Mod+Alt+T`. Por sistema:
  - macOS: `open -a <app> <pasta>` (padrão `Terminal`; aceita iTerm, Warp, Ghostty etc.);
  - Windows: Windows Terminal (`wt -d <pasta>`), com fallback para `cmd`/PowerShell;
  - Linux: `x-terminal-emulator`, com fallback para `gnome-terminal --working-directory`/`konsole --workdir`.
  O app de terminal é configurável no painel. Terminal **integrado** dentro da IDE continua na
  Fase 1 (ver backlog).
- **Registro de comandos (ADR-0009).** Toda ação é um comando com id estável
  (`solution.open`, `editor.goToDefinition`, `editor.triggerCompletion`, `editor.closeTab`,
  `view.toggleWhitespace`), título em pt-br e atalho vindo de um keymap padrão **estilo Rider** em
  JSON embutido. `Cmd` no macOS, `Ctrl` no Windows/Linux. Proibido tratar atalho direto em
  `KeyDown` de controle. Sem editor de atalhos e sem importação nesta fase.

### E9 — Métricas e relatório

- Marcadores de tempo (com `Stopwatch.GetTimestamp`) gravados em `logs/metrics.log`:
  - início do processo → janela visível;
  - abrir solução → projetos inicializados;
  - abrir solução → primeiro diagnostic exibido;
  - tecla → próximo frame renderizado (amostrar, reportar p50/p95);
  - memória do processo de UI com a amostra aberta (working set).
- Medir em build **Release JIT** e em **publish NativeAOT**.
- Preencher `docs/reports/fase-0.md` (modelo abaixo).

## Critérios de aceite

- [ ] `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] `dotnet run --project src/Csharp.Editor.App -- samples/SampleSolution/SampleSolution.slnx`
      abre a solução e chega ao status `Pronto`.
- [ ] Em `BrokenSolution`, os erros exibidos no painel coincidem com os de `dotnet build`
      (mesmos códigos, arquivos e linhas). Teste de integração automatizado compara os dois.
- [ ] Completion, hover e go-to-definition funcionam em código da própria solução.
- [ ] Sem argumento, a IDE abre na tela inicial; abrir uma solução a coloca no topo dos recentes,
      que persistem entre execuções.
- [ ] Paleta do tema de código aprovada pelo usuário a partir de uma captura de tela.
- [ ] "Abrir no terminal" abre o terminal configurado na pasta correta, a partir da tela inicial,
      da solução aberta e do explorer.
- [ ] Pontos de espaço alternáveis por comando, com o modo persistido entre execuções.
- [ ] `Tab` insere 4 espaços por padrão; trocar para tabs no painel vale na hora e persiste.
- [ ] Num arquivo da `SampleSolution` com `.editorconfig` definindo `indent_size = 2`, a indentação
      efetiva é 2, e a status bar e o painel indicam isso.
- [ ] Painel de configurações abre com `Mod+,`, aplica mudanças na hora e as mantém entre execuções.
- [ ] Nenhum atalho tratado fora do registro de comandos (verificado por busca no código).
- [ ] Explorer alterna entre os modos Solução e Sistema de arquivos; na `SampleSolution`, o modo
      Solução mostra os 3 projetos e o modo Sistema de arquivos mostra também os arquivos da raiz.
- [ ] Arquivos e pastas exibem os ícones do Symbols; `THIRD-PARTY-NOTICES.md` com a atribuição.
- [ ] Digitar rápido num arquivo de 2.000+ linhas não trava a UI (nenhuma chamada síncrona ao
      servidor na UI thread; verificado em code review e pelas métricas).
- [ ] Matar o processo do servidor manualmente → status `Erro` → reinício automático → `Pronto`.
- [ ] `dotnet publish -c Release -r osx-arm64` com AOT gera executável que abre e edita a amostra.
      Se algum pacote impedir AOT, registrar no relatório com a causa (não é bloqueio da fase).
- [ ] `docs/reports/fase-0.md` preenchido.

## Metas de performance (medir e reportar; não bloqueiam a fase)

| Métrica | Meta |
| --- | --- |
| Início → janela visível (AOT) | < 1 s |
| Tecla → frame (p95) | < 16 ms |
| Memória da UI com a amostra aberta | < 200 MB |

## Fora de escopo

Debugger, testes integrados na UI, terminal integrado, conexões SSH, git, build/run pela UI, rename, code
actions, format, semantic tokens, find usages, NuGet, decompilação, engine próprio, Tree-sitter,
renderer Skia próprio, temas claros, configurações por solução e busca no painel de configurações,
editor de atalhos, presets e importação
de keymaps, command palette, múltiplas janelas, Razor/XAML. Itens desejados para depois estão em
[`backlog.md`](backlog.md).

## Riscos conhecidos

| Risco | Como lidar |
| --- | --- |
| Handshake do Roslyn diferente do esperado | Estudar `vscode-csharp` e `roslyn.nvim` antes; ligar o trace; reportar o que foi encontrado |
| Servidor parece "travado" sem responder | Quase sempre é request do servidor sem resposta do cliente — conferir o trace |
| AvaloniaEdit/TextMate incompatível com AOT | Medir em JIT, registrar a causa e propor alternativa no relatório |
| Diagnostics divergentes do `dotnet build` | Conferir restore, TFM ativo e se o servidor carregou o `Directory.Build.props` da amostra |

## Ordem de implementação

Cada etapa termina com build sem warnings, testes verdes e commit.

1. **Scaffold:** projetos, referências, CPM, `.slnx`; app abre uma janela vazia com tema Semi.
2. **Core:** `Result`/`Error` e modelos + testes.
3. **JSON-RPC:** framing, correlação, cancelamento, requests do servidor + testes com pipes em memória.
4. **Samples:** `SampleSolution` e `BrokenSolution` com `EXPECTED.md`; conferir com `dotnet build`.
5. **Roslyn:** instalação, ciclo de vida, handshake, restore; teste de integração
   "abre `SampleSolution` e recebe fim de carga".
6. **Shell:** layout, explorer com modos Solução e Sistema de arquivos, ícones Symbols, status bar,
   abrir solução.
7. **Comandos e tela inicial:** registro de comandos, keymap padrão, recentes persistidos,
   abrir terminal externo.
8. **Editor:** AvaloniaEdit + TextMate, abas, sincronização de documentos.
9. **Tema, indentação e configurações:** paleta própria (aprovação por captura), pontos de espaço,
   Tab com espaços, `.editorconfig`, painel de configurações básicas.
10. **Diagnostics:** pull + push, sublinhado, painel; teste de integração comparando com `dotnet build`.
11. **Completion, hover, definição.**
12. **Métricas, publish AOT e relatório.**

## Modelo do relatório (`docs/reports/fase-0.md`)

```markdown
# Relatório — Fase 0
## Resultado: seguir / revisar UI (justificativa em 2–3 frases)
## Métricas (Release JIT e NativeAOT): tabela com valor medido vs meta
## O que funcionou
## O que não funcionou ou divergiu da spec (com causa)
## Descobertas sobre o handshake do Roslyn (nomes reais das mensagens)
## Problemas de AOT encontrados
## Recomendações para a spec da Fase 1
```
