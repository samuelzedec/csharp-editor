# 05 — Fase 1B: Testes estilo Rider

## Objetivo

Rodar e acompanhar os testes sem sair da IDE nem abrir o terminal: painel de testes, ícones de
executar na margem do editor e resultado com saída e stack trace clicável, como no Rider.

Origem: seção "Testes estilo Rider" de [`backlog.md`](backlog.md) e recomendações de
`docs/reports/fase-1c.md`. A 1B vem depois da 1C, por decisão do autor.
ADRs que valem para esta fase: 0001, 0002, 0005, 0008, 0009.

## Entregas

### E0 — Suíte confiável

Antes de a suíte crescer, tratar os dois testes que falham sob carga (relatório da 1C):
`FileWatchingTests.SampleSolution_NewFileOnDisk_ShouldReachServer` e
`MarkdownPreviewTests.Typing_ShouldDebounceAndRenderOffUiThread`. Achar a causa (corrida, espera
fixa, recurso compartilhado) e corrigir; aumentar tempo limite só com justificativa escrita.

### E1 — Spike do runner (decisão antes do código)

Confirmar, na documentação e no código da extensão C# do VS Code, como uma IDE conversa com cada
plataforma, e provar com um protótipo fora do repositório contra `samples/`:

- **Microsoft.Testing.Platform** (padrão do autor): modo servidor para IDEs (JSON-RPC). Como o
  processo de teste é iniciado, mensagens de descoberta, execução, resultado, saída e cancelamento.
- **VSTest**: `Microsoft.TestPlatform.TranslationLayer` (`vstest.console` em modo de design), como
  Visual Studio e Rider.
- **Fallback:** `dotnet test` com relatório TRX.
- Critérios: descobrir e executar testes de xUnit v3 (MTP), xUnit v2, NUnit e MSTest (VSTest);
  executar um teste só; cancelar; publish NativeAOT da App sem warnings de trim/AOT (o runner pode
  ficar fora do processo da UI, se for preciso).
- Saída: resultado anotado no relatório da fase e **ADR** com a escolha, incluindo onde o código
  fica (projeto novo `Csharp.Editor.Testing`, sem UI, como o `Csharp.Editor.Terminal`, se o spike
  confirmar). Parar para decisão do autor antes de seguir.

### E2 — Descoberta e execução (sem UI)

- Modelo: projeto → namespace → classe → teste; casos de `Theory`/`TestCase` como filhos; nome
  exibido respeita `DisplayName`; traits.
- Descoberta vem do runner, depois do build. Build pelo MSBuild/`dotnet build` da solução, com o
  progresso na status bar (ADR-0005: nada de ler `.csproj` à mão para decidir como algo compila).
- Execução de: tudo, seleção, falhados, um teste; cancelamento propagado; resultado por teste
  (passou, falhou, ignorado, não executado), duração, saída padrão, mensagem e stack trace.
- Tudo fora da UI thread; resultados chegam à UI em lote.

### E3 — Painel Testes

- Botão **Testes** na barra lateral (grupo de baixo, junto de Problemas e Terminal) e comando
  `view.toggleTests`, no painel inferior.
- Árvore com ícone de estado, duração e contagem por nó; busca; filtros por estado e por trait
  (ex.: `Category=Success`).
- Detalhe do teste selecionado: mensagem, stack trace com linhas clicáveis (abrem no editor, como
  os links do terminal) e saída padrão.
- Barra do painel: executar tudo, executar selecionados, executar falhados, repetir última
  execução, cancelar.

### E4 — Margem do editor

- Ícone de executar em classes e métodos de teste, com o resultado da última execução (passou,
  falhou, não executado). Clique abre menu **Executar** (e **Depurar** desabilitado até a 1E).
- Antes do primeiro build, a margem usa os símbolos do Roslyn pelo LSP (atributos `[Fact]`,
  `[Theory]`, `[Test]`, `[TestMethod]`) como pista; o runner corrige depois.
- Executar o teste do cursor por comando com atalho.

### E5 — Comandos e atalhos

Ids estáveis no registro e atalhos no keymap, todos no menu ou com atalho (teste de cobertura
existente). Ex.: `tests.runAll`, `tests.runSelected`, `tests.runFailed`, `tests.runAtCursor`,
`tests.rerunLast`, `tests.cancel`, `view.toggleTests`. Atalhos a definir no plano da etapa, sem
roubar teclas do terminal nem do editor.

### Amostras

`samples/` ganha o que faltar para cobrir os frameworks e plataformas: xUnit v3 com MTP (já existe
em `SampleSolution`), xUnit v2, NUnit e MSTest com VSTest, com testes que passam, falham, são
ignorados e têm `Theory` com casos.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings; os
      dois testes instáveis da 1C corrigidos.
- [ ] Publish NativeAOT sem warnings de trim/AOT.
- [ ] Painel Testes mostra a árvore da `SampleSolution` com casos de `Theory` como filhos e nomes
      pelo `DisplayName`.
- [ ] Executar tudo mostra passou/falhou/ignorado com duração; a UI não trava durante a execução.
- [ ] Teste que falha mostra mensagem e stack trace; clicar na linha abre o arquivo na posição.
- [ ] Ícone na margem executa o teste do método e mostra o resultado da última execução.
- [ ] Executar falhados roda só os que falharam; cancelar interrompe a execução.
- [ ] Os mesmos fluxos funcionam com xUnit v3 (MTP) e com pelo menos um framework em VSTest.

## Fora de escopo

Depurar teste (depende do debugger, 1E), cobertura de código, execução contínua (rodar ao salvar),
testes de UI, perfis de execução, presets de keymap (1D). Ver [`backlog.md`](backlog.md).

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Suíte confiável** (E0).
2. **Spike do runner** (E1) + ADR. Parar para decisão do autor.
3. **Amostras** de frameworks e plataformas.
4. **Descoberta e execução** (E2), sem UI, com testes de integração contra `samples/`.
5. **Painel Testes** (E3).
6. **Margem do editor** (E4).
7. **Comandos e atalhos** (E5), se ainda faltar algo depois das etapas 5 e 6.
8. **Relatório** em `docs/reports/fase-1b.md`: o que foi feito, divergências, recomendações.

Pendências da 1C deixadas para o fim, por decisão do autor: o binário AOT morto pelo sistema ao
abrir (nome `Csharp.Editor.App`) e a queda do app em Debug registrada às 18:34 de 2026-12-21.
