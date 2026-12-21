# Relatório — Fase 1A (Polimento)

## Resultado

As 11 etapas da spec ([`03-fase-1a-polimento.md`](../specs/03-fase-1a-polimento.md)) estão
implementadas, cada uma com `dotnet format`, build sem warnings, testes verdes, publish NativeAOT
sem warnings de trim/AOT e commit por escopo. No fim da fase: **389 testes** (unitários e de
integração contra o `roslyn-language-server` real), zero warnings.

## O que foi feito

| # | Etapa | Principais commits |
| --- | --- | --- |
| 1 | Início e fechar solução (E2): configuração "Ao iniciar", solução volta ao topo dos recentes | `0e362d6`, `fc5392f` |
| 2 | Menu gerado do registro de comandos, nativo no macOS (E1) + teste de cobertura de comandos | `15ad01f`, `939227c` |
| 3 | Barra lateral de janelas de ferramenta e persistência do layout (E3) | `6e3d2c9`, `7896c91` |
| 4 | Configurações pela status bar, engrenagem e tela inicial; origem da indentação (E1) | `f2a279d`, `4ad564a` |
| 5 | Erros sublinhados no explorer (com ancestrais) e nas abas; pluralização (E4) | `39abcd2`, `e577826`, `cbb37f7` |
| 6 | Aplicador genérico de `WorkspaceEdit` (validação prévia, desfazer único, operações de arquivo) | `3b5cb73`, `fbf6978`, `5cd1443`, `90c0b07` |
| 7 | Formatação de documento e seleção, formatar ao salvar (E5) | `a0c05b2`, `acb6dc0`, `a857bd5`, `bc0d592` |
| 8 | Ações rápidas com lâmpada e `Alt+Enter` (E6) | `dda48bd`, `d7314e9`, `0422f26`, `ab5f223` |
| 9 | Rename inline com `Shift+F6` (E6) | `055346c`, `05a36bc`, `aa5dd9f`, `93b78bc` |
| 10 | Pendências da Fase 0 (E7): restore manual, watcher de arquivos do cliente, ícones na completion, JetBrains Mono embutida, ADRs 0010/0011 aceitos | `a7b602a`, `ef5497e`, `a6654fd`, `98e2537`, `84166ce` |
| 11 | Visualizador de Markdown (E8): três modos, ao vivo, rolagem sincronizada, links | `b31e747`, `fd0afa2`, `fda9f0f` |

Fora da ordem da spec, a pedido do usuário: realce de Dockerfile/Makefile (`e07751f`) e de
Terraform/HCL (`1aff79a`).

## Critérios de aceite

Legenda: **auto** = coberto por teste automatizado; **manual** = depende de conferência visual na tela.

| Critério | Situação |
| --- | --- |
| format, build e test verdes, zero warnings | auto (fim de cada etapa) |
| Todo comando está em menu ou tem atalho | auto (`MainMenuTests`) |
| Fechar solução volta à tela inicial com a solução no topo | auto + manual |
| Sem argumento abre na tela inicial; "Reabrir última solução" abre a última | auto |
| Configurações pelo menu, engrenagem e tela inicial | auto (comandos) + manual |
| `Espaços: 2` em `Sample.Api/Program.cs` aponta o `.editorconfig` da pasta | auto |
| Barra lateral abre/fecha Explorer e Problemas com estado persistido; Terminal abre o externo | auto |
| Erro em `Program.cs` sublinha arquivo, projeto, `src`, solução e aba; corrigir remove | auto (índice e view models) + manual (desenho) |
| `Mod+Alt+L` formata conforme `.editorconfig`, um `Mod+Z` desfaz | auto (igual ao `dotnet format`; desfazer único) |
| `Alt+Enter` sobre `using` faltando oferece e aplica a correção | auto (integração: projeto compila depois) |
| `Shift+F6` renomeia tipo usado em vários arquivos, inclusive não abertos | auto (integração: `OrderLine` → `PedidoItem`, solução compila) |
| Restaurar pacotes reexibe `NU1010` com `project.assets.json` existente | auto (integração) |
| A spec abre em Dividido com tabelas, tarefas e código renderizados; edição atualiza ao vivo | auto (conversão, modo padrão, debounce) + **manual** (desenho) |
| Link relativo para outro `.md` abre na IDE | auto (resolução do link) + **manual** (clique) |

Os itens marcados como manual precisam da conferência do usuário na tela, porque a IDE não roda
headless nos testes.

## Divergências e achados (com causa)

- **Code actions do Roslyn vêm sem `edit`.** A edição só chega no `codeAction/resolve`, com
  `documentChanges` e `version: null`. Ações aninhadas vêm em `data.NestedCodeActions`, e o fix-all
  é o comando `roslyn.client.fixAllCodeAction`. Por isso as ações viram um menu com submenus e o
  resolve só acontece ao escolher.
- **`workspace/_roslyn_restore` responde só `{ "success": bool }`.** A saída do `dotnet restore`
  chega por `window/logMessage`, então os erros `NU*` continuam vindo do parser de log (ADR-0012).
  Com os assets já gerados, o servidor não restaura sozinho e o `NU1010` só reaparece no restore
  manual. Por isso existe o comando Restaurar pacotes.
- **Watcher do cliente.** Os registros de `didChangeWatchedFiles` são sempre `RelativePattern`
  (pastas de projeto recursivas, `*.csproj` e `.editorconfig` não recursivos, pastas de analyzers).
  Eles mudam com frequência (registra e desregistra a cada recarga), e o campo de desregistro
  chama-se `unregisterations`, com a grafia do próprio protocolo LSP. A solução foi um
  `FileSystemWatcher` por pasta, com contagem de referências, eventos em lote de 100 ms e
  deduplicação.
- **Bug da Fase 0 corrigido (`6ad5fdb`).** No `workspace/diagnostic/refresh`, o cliente refazia só
  o pull dos documentos abertos. O long-poll do workspace podia ficar pendente para sempre quando a
  mudança acontecia entre uma resposta e o pedido seguinte, e um erro num arquivo fechado não
  aparecia. Agora o refresh cancela o pull pendente (`$/cancelRequest`) e reabre na hora.
- **Formatação.** Uma resposta que chega depois de o texto mudar é descartada. "Formatar ao
  salvar" tem limite de 1,5 s: se o servidor não responder a tempo, o arquivo é salvo sem formatar,
  com aviso.
- **Markdown.** O `Markdown.Avalonia` foi avaliado e descartado: realça código por `xshd` e não por
  TextMate, e não se declara compatível com AOT (ADR-0013). O realce TextMate fora do editor tem
  limite de 1 s por linha, porque um limite curto falhava no primeiro carregamento de uma gramática.
- **Ligaduras.** Continuam sem poder ser desligadas: o AvaloniaEdit 12 não repassa `FontFeatures`
  (ADR-0011).
- **Terminal.** O botão da barra lateral abre o terminal externo, como a spec pede. O usuário quer o
  terminal integrado, com várias abas, como no VS Code e no Rider. Isso ficou para a Fase 1C,
  começando por um spike. O levantamento de bibliotecas está no backlog.

## ADRs da fase

- **ADR-0010** (handshake e restore) e **ADR-0011** (tema, `.editorconfig`, edição): passaram de
  Proposta para **Aceita**, com notas da Fase 1A.
- **ADR-0013** (novo): Markdown com Markdig e controles Avalonia próprios.

## Pacotes adicionados

- `Markdig` 1.8.0 (BSD-2-Clause).
- JetBrains Mono 2.304 (SIL OFL 1.1), embutida como recurso, com atribuição em
  `THIRD-PARTY-NOTICES.md`.

## Recomendações para as próximas fases

1. **Terminal integrado (Fase 1C):** começar pelo spike com `Porta.Pty` + `XtermSharp.Net.Avalonia`
   (backlog), validando NativeAOT, macOS/Linux/Windows e desempenho de saída longa antes de decidir.
2. **Realce semântico pelo servidor** (`textDocument/semanticTokens`): a gramática TextMate não
   distingue declaração de chamada, nem campo de variável.
3. **Assinatura e notarização no macOS**, ainda pendentes da Fase 0, junto com o `metrics.log` do
   binário AOT para fechar as métricas.
4. **Completion:** snippets e `insertReplace`. Os ícones por tipo já estão feitos.
5. **Markdown:** Mermaid e HTML embutido aparecem como bloco de código. Renderizá-los, se fizer
   falta, fica para uma fase futura.
6. **Vigiar a cada atualização do `roslyn-language-server`** (prerelease): o formato do resolve de
   code actions, o restore e o comportamento do refresh de diagnostics. Os testes de integração
   cobrem os três.
