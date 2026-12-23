# 11 — Fase 1H: Temas e comentários de documentação renderizados

> **Status:** proposta, aguardando avaliação do autor (2026-12-23).

## Objetivo

Deixar a IDE trocar de tema na hora, com vários temas escuros e claros, e mostrar os comentários de
documentação já formatados no editor, como o "Render doc comments" do Rider.

Pedidos do autor:

- 2026-12-23: "mais temas", com um minimalista como referência, inspirado no **IntelliJ IDEA New UI**
  (print do autor), e "pelo menos alguns light".
- 2026-12-22 (backlog, Fase 1B): comentários XML renderizados no lugar do texto cru.

ADRs que valem para esta fase: 0001, 0009 (troca de tema e alternar comentário são comandos com
atalho no keymap), 0013 (o renderizador de Markdown, reaproveitado no texto dos comentários).

## Como é hoje

- Cores da UI em `Theme/Tokens.axaml` (45 chaves `Color.*` e `Editor.*`), carregadas uma vez e fixas
  no escuro (`RequestedThemeVariant="Dark"` no Semi).
- Cores do código em `Theme/csharp-editor-dark.json` (tema TextMate próprio). Só há realce por
  TextMate, sem os semantic tokens do Roslyn: o realce não distingue campo de propriedade, parâmetro
  de variável local ou classe de struct.
- Ainda há cores soltas no código C# (19 ocorrências) e paletas próprias no terminal e no painel de
  banco.

## Entregas

### E1 — Infraestrutura de temas

- **Arquivo de tema** (JSON embutido, lido com `System.Text.Json` source-generated), com três partes:
  - cores da UI: as chaves de hoje;
  - cores do código: TextMate e semantic tokens;
  - paleta ANSI do terminal.

  Inclui também a variante base `dark` ou `light`, que decide a variante do Semi.
- **Troca na hora**, sem reiniciar:
  - **UI:** os brushes passam a ser trocados em tempo de execução, e todo estilo usa `DynamicResource`.
  - **Editor:** o TextMate é recarregado com o tema novo.
  - **Terminal e painel de banco:** repintados.
- **Escolha:** numa seção nova, **Aparência**, nas configurações, com uma prévia de cada tema, e no comando
  `view.selectTheme` (a palette mostra a lista e aplica ao navegar, como no VS Code). Fica gravada em
  `settings.json`.
- **Sem cores soltas:** as 19 cores no código viram chaves do tema, e um teste de arquitetura impede
  que voltem.
- **Opção "seguir o sistema":** usa um tema claro ou escuro, escolhidos pelo usuário, conforme o modo
  do macOS ou do Windows.

### E2 — Semantic tokens do Roslyn

Este item já estava no backlog ("Tema e realce — Fase 1") e é a base para os temas novos ficarem
fiéis ao estilo do IntelliJ, que pinta campo, propriedade, parâmetro e tipo de cores diferentes.

- `textDocument/semanticTokens/full` e `/range` por cima do TextMate.
- Pedido fora da UI thread, cancelado quando o documento muda.
- Cada tema define a cor e o estilo (itálico, negrito) por tipo de token: namespace, classe, struct,
  interface, enum, campo, propriedade, método, parâmetro, variável local, constante, membro estático,
  entre outros.
- Spike curto no começo da etapa: medir o custo do `full` num arquivo grande e decidir entre `full`,
  `range` da área visível ou `full/delta`. Parar para decisão do autor se nenhum ficar abaixo de
  16 ms de desenho por quadro.

### E3 — Temas

Seis temas, todos originais (nome e paleta próprios; a referência é o estilo, não uma cópia):

| Tema | Base | Ideia |
| --- | --- | --- |
| **Grafite** | escuro | o tema atual, renomeado; continua o padrão |
| **Ilha escura** | escuro | minimalista inspirado no IntelliJ New UI: fundo quase preto, painéis em blocos com borda suave, poucos tons fortes, tipos e namespaces em itálico |
| **Meia-noite** | escuro | azul-escuro de baixo contraste, para longas sessões |
| **Ilha clara** | claro | par claro da Ilha escura |
| **Papel** | claro | fundo creme, texto quase preto, poucas cores |
| **Claro alto contraste** | claro | contraste AA ou melhor em todo texto, para tela com muito reflexo |

- A paleta da Ilha escura é conferida com o autor antes de fechar, com um print lado a lado.
- **Teste de contraste:** todo tema tem contraste mínimo de 4,5:1 entre o texto e o fundo dele (UI e
  código), verificado por teste unitário sobre os arquivos de tema.

### E4 — Comentários de documentação renderizados

- Num bloco `///` fora do cursor, o editor mostra o texto formatado no lugar do XML:
  - `summary` como parágrafo;
  - `param` e `typeparam` como lista;
  - `returns`, `exception`, `remarks` e `example`;
  - `c` e `code` como código;
  - `see` e `seealso` como link clicável, que vai para a definição.
- **Edição:** com o cursor no bloco, ou clicando nele, volta o texto cru para editar. O comando
  `editor.toggleRenderedDocs` liga e desliga no arquivo, e uma configuração liga e desliga na IDE.
- A estrutura vem do próprio XML do comentário, lido fora da UI thread. Os links usam a definição do
  servidor de linguagem, pelo nome do `cref`.
- Spike curto no começo da etapa: substituir as linhas do bloco por um elemento visual do AvaloniaEdit
  (gerador de elementos ou dobra com conteúdo próprio), sem quebrar números de linha, seleção, busca,
  undo e o `///` automático. Parar para decisão do autor se nenhum caminho ficar bom.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT.
- [ ] Trocar de tema pela palette muda UI, código, terminal e painel de banco na hora, sem
      reiniciar, e a escolha sobrevive a reabrir a IDE.
- [ ] "Seguir o sistema" troca entre os temas claro e escuro escolhidos quando o macOS muda de modo.
- [ ] Campo, propriedade, parâmetro, variável local e tipo aparecem com cores diferentes num arquivo
      C# da `SampleSolution`, e a digitação continua sem atraso perceptível.
- [ ] Os seis temas passam no teste de contraste.
- [ ] Um bloco `/// <summary>` com `param`, `returns` e `see cref` aparece formatado. Clicar no
      link vai para a definição, e pôr o cursor no bloco volta o texto cru.

## Fora de escopo

Editor visual de temas, importar temas do VS Code ou do IntelliJ, temas de terceiros instaláveis,
ícones por tema, fontes por tema, animações de troca e renderizar comentários `/** */` ou de outras
linguagens.

## Dúvidas para o autor

1. **Ordem:** esta fase entra depois da 1E, 1F e 1G ("por último"), ou logo depois da 1E?
2. A E2 (semantic tokens) e a E4 (comentários renderizados) ficam nesta fase ou vão para outra
   depois dos temas?
3. Os nomes dos temas estão bons, ou prefere outros?

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Infraestrutura de temas** (E1), com o Grafite e um tema claro para provar a troca.
2. **Semantic tokens** (E2): spike, decisão e implementação.
3. **Temas** (E3): os outros quatro, com a conferência da Ilha escura com o autor.
4. **Comentários renderizados** (E4): spike, decisão e implementação.
5. **Relatório** em `docs/reports/fase-1h.md`: o que foi feito, divergências, recomendações.
