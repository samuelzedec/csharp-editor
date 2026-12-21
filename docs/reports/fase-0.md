# Relatório — Fase 0

## Resultado: seguir

A arquitetura Avalonia 12 + Semi (NativeAOT) com o `roslyn-language-server` fora do processo entregou
edição de C# correta: os erros do painel coincidem com os do `dotnet build` (teste automatizado), e
completion, hover e definição funcionam em código da solução. A UI não faz I/O nem espera o servidor.
As metas medidas em JIT estão dentro do esperado. O publish AOT compila sem nenhum warning de trim/AOT.
A execução do binário AOT nesta máquina foi bloqueada pelo Gatekeeper (ver "Problemas de AOT").

## Métricas (Release JIT e NativeAOT)

Medidas por `logs/metrics.log` (`Stopwatch.GetTimestamp`), macOS arm64. Cada solução foi aberta em
uma cópia limpa (sem `bin/obj`), e há duas rodadas por amostra.

| Métrica | Meta | Release JIT | NativeAOT |
| --- | --- | --- | --- |
| Início → janela visível | < 1 s (AOT) | 516–791 ms | pendente¹ |
| Abrir → projetos inicializados (`BrokenSolution`) | — | 1,04–1,12 s | pendente¹ |
| Abrir → projetos inicializados (`SampleSolution`, 3 projetos, com restore) | — | 2,9–3,2 s | pendente¹ |
| Abrir → primeiro diagnostic exibido (`BrokenSolution`) | — | 1,6–2,0 s | pendente¹ |
| Abrir → primeiro diagnostic exibido (`SampleSolution`) | — | 3,3–3,8 s | pendente¹ |
| Tecla → frame (p95) | < 16 ms | pendente² | pendente¹ ² |
| Memória da UI com a amostra aberta (5 s após a carga) | < 200 MB | 184–192 MB (`SampleSolution`), 193–218 MB (`BrokenSolution`) | pendente¹ |

1. O Gatekeeper (`AppleSystemPolicy: Security policy would not allow process`) mata o executável AOT,
   que tem só assinatura ad-hoc, antes do `main`. É preciso liberar o binário em Ajustes do Sistema →
   Privacidade e Segurança e então repetir a medida.
2. A latência de tecla é amostrada a cada caractere digitado (do `TextInput` ao próximo
   `RequestAnimationFrame`) e resumida em p50/p95 a cada 200 teclas e ao fechar. Ela depende de
   digitação real, então falta uma sessão manual num arquivo grande.

A memória com a `BrokenSolution` passa um pouco da meta na primeira rodada (218 MB). O tempo de
carga é dominado pelo restore e pelo design-time build feitos pelo servidor, fora do processo de UI.

## O que funcionou

- **Processo separado:** ciclo de vida do servidor, reinício automático após kill, status
  `Carregando → Pronto → Erro`, e trace opcional em `logs/lsp-trace.log`.
- **Cliente JSON-RPC próprio** com STJ source-generated. Os requests do servidor sempre têm
  resposta, inclusive `workspace/configuration` e `client/registerCapability`.
- **Diagnostics:** pull por documento e de workspace, registrados dinamicamente pelo servidor, mais
  push. O teste de fidelidade compara `(arquivo, linha, código)` com `dotnet build` na
  `BrokenSolution`.
- **Editor:** AvaloniaEdit + TextMate com o tema Fleet Dark, abas, sincronização incremental,
  pontos de espaço em três modos, Tab com espaços, `.editorconfig` (`indent_size = 2` respeitado e
  indicado na status bar).
- **Completion, hover e definição.** Definição em metadata é detectada e avisada; a decompilação
  fica para a Fase 1.
- **Comandos e keymap** com id estável. Cmd+clique é um gesto de mouse que executa o comando
  `editor.goToDefinition`; nenhum atalho é tratado fora do registro.
- **Explorer** nos modos Solução e Sistema de arquivos, com ícones do Symbols e ícones próprios para
  solução, projeto (pasta com `#`) e `.csproj`, todos gerados por script versionado
  (`tools/SymbolsIcons/generate.cs`).
- **Tela inicial** com recentes persistidos, abrir no terminal externo e painel de configurações
  (`Mod+,`) com gravação atômica.

## O que não funcionou ou divergiu da spec (com causa)

- **Completion de acesso a membro (`x.`) voltava `null`** quando nada forçava a compilação em
  segundo plano. Em nível de statement, o completion funcionava. O Roslyn usa *frozen partial
  semantics* no completion. Com o `DiagnosticsFeature` ativo, o workspace pull mantém a compilação
  quente e o completion de membro funciona. O app sempre roda os dois juntos, e o teste de
  integração registra isso. Recomendação: não desligar o pull de workspace sem rever o completion.
- **NU1010 (erro de restore) não vem como diagnostic.** Ele aparece só no `window/logMessage` do
  restore feito pelo servidor e é lido de lá (`RestoreLogParser`, ADR-0012). Limitação: se
  `project.assets.json` já existe, o servidor não roda o restore de novo e o erro não reaparece até
  um restore manual.
- **Ligaduras não podem ser desligadas:** o `VisualLineElementTextRunProperties` do AvaloniaEdit 12
  não repassa `FontFeatures`. A opção é salva e o painel avisa (ADR-0011).
- **Paleta:** a spec dizia "a paleta é nossa". A primeira proposta foi recusada e a escolhida é a do
  Fleet Dark, do port MIT `StudioLambda/VSCodeThemes`, com atribuição em `THIRD-PARTY-NOTICES.md`.
  Aprovada pelo usuário.
- **JetBrains Mono não é embutida:** a fonte vem da cadeia
  `JetBrains Mono → Cascadia Code → Menlo → … → monospace` do sistema.
- **Hover:** o Markdown do servidor escapa identificadores (`\_lines`). Corrigido para preservar o
  conteúdo de blocos de código.

## Descobertas sobre o handshake do Roslyn (nomes reais das mensagens)

`roslyn-language-server` 5.13.0-1.26514.10 (detalhes em ADR-0010 e ADR-0012):

- `initialize` com `initializationOptions.autoLoadProjects = 0`; a abertura é explícita por
  `solution/open` (`.sln`/`.slnx`) ou `project/open`.
- Fim de carga: notificação `workspace/projectInitializationComplete`. Ela pode chegar antes de todo
  restore terminar.
- `workspace/_roslyn_projectNeedsRestore`, esperado pela spec, **não existe**. O servidor roda o
  `dotnet restore` sozinho e reporta por `$/progress`. `workspace/_roslyn_restore` (cliente →
  servidor) existe para restore manual.
- Diagnostics: o servidor registra pull providers via `client/registerCapability`.
  - Por documento: `syntax`, `DocumentCompilerSemantic`, `DocumentAnalyzerSyntax`,
    `DocumentAnalyzerSemantic`, `NonLocal`, `XamlDiagnostics`.
  - De workspace: `WorkspaceDocumentsAndProject`, `enc`, `HotReloadDiagnostics`.
  - Mais um registro do Razor com `documentSelector`.
- `workspace/configuration`: respondemos `fullSolution` para
  `csharp|background_analysis.dotnet_compiler_diagnostics_scope`. Valores vazios não alteram a opção
  no servidor.
- O watcher de arquivos do LSP não é anunciado, então o servidor cai no watcher interno (aviso no log).

## Problemas de AOT encontrados

- **Compilação:** o publish `-c Release -r osx-arm64` sai sem warnings de IL/trim/AOT. As APIs
  sensíveis à sonda foram validadas: TextMateSharp/Oniguruma (`libonigwrap.dylib` copiada), STJ
  source-generated com `JsonNode`/`JsonElement` no resolve da completion, e `editorconfig` 0.18.0.
  O executável tem cerca de 38 MB, mais as dylibs nativas (Avalonia, Skia, HarfBuzz, Oniguruma).
- **Execução nesta máquina:** o kernel mata o processo com `SIGKILL` (exit 137) por política do
  Gatekeeper (`AppleSystemPolicy`). O binário tem só assinatura ad-hoc e não é notarizado. Isso não é
  um problema de AOT do código; distribuir no macOS exige assinatura Developer ID e notarização.
- **Detecção do runtime nas métricas:** com `PublishAot` no projeto, o build JIT também vê
  `RuntimeFeature.IsDynamicCodeSupported == false`. A métrica detecta AOT pela ausência do `.dll`
  gerenciado.

## Recomendações para a spec da Fase 1

1. **Assinatura e notarização no macOS** (Developer ID) como parte do pipeline de publish. Até lá,
   documentar como liberar o binário local.
2. **Restore explícito:** comando que chama `workspace/_roslyn_restore` e reexibe erros `NU*`,
   cobrindo a limitação do `project.assets.json` existente.
3. **Watcher de arquivos do cliente** (`workspace/didChangeWatchedFiles`) para tirar o watcher
   interno do servidor.
4. **Completion:** ícones por `CompletionItemKind`, snippets e `insertReplace`. Monitorar a
   dependência do completion de membro com o pull de workspace a cada atualização do servidor.
5. **Decompilação** para definições em metadata (ADR-0007).
6. **Fonte de código embutida** (JetBrains Mono, OFL) e ligaduras quando o AvaloniaEdit permitir.
7. **Memória:** acompanhar o working set com soluções maiores; a `BrokenSolution` passou de 200 MB
   uma vez.
8. **Fechar os ADRs em "Proposta"** (0010 e 0011).
