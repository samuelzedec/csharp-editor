# 03 — Fase 1A: Polimento e edição do dia a dia

## Objetivo

Deixar a IDE usável no dia a dia: tudo encontrável por menu e barra lateral, fechar solução e voltar
à tela inicial, erros visíveis no explorer e nas abas, formatar conforme o `.editorconfig`,
ações rápidas (`Alt+Enter`) e rename. Também fecha as pendências do relatório da Fase 0.

Origem: feedback do autor ao usar a Fase 0 e `docs/reports/fase-0.md`.
ADRs que valem para esta fase: 0001, 0005, 0008, 0009, 0010, 0011, 0012.

## Entregas

### E1 — Menu e descoberta de comandos

Hoje comandos como `solution.close` e `settings.open` existem mas ficam escondidos (sem menu e,
no caso do fechar, sem atalho). Nenhum comando pode ficar inacessível.

- **Barra de menus** gerada a partir do registro de comandos, mostrando o atalho efetivo de cada um.
  macOS: `NativeMenu` no topo da tela. Windows/Linux: menu na barra de título própria.
  - App (macOS): Sobre, Configurações… (`Mod+,`), Sair
  - Arquivo: Abrir solução…, Abrir pasta…, Recentes ▸, **Fechar solução**, Salvar, Salvar tudo
  - Editar: Desfazer, Refazer, Recortar, Copiar, Colar, Comentar linha
  - Código: Formatar documento, Formatar seleção, Ações rápidas, Renomear, Ir para definição
  - Exibir: Explorer, Problemas, Terminal, Espaços em branco, Alternar modo do explorer
  - Ferramentas: Restaurar pacotes, Abrir no terminal externo
- **Configurações fáceis de achar:** engrenagem na barra lateral (E3) e link "Configurações" na tela
  inicial, além do menu.
- **Indentação transparente:** o item `Espaços: N` da status bar é clicável e abre o painel na
  seção Editor, mostrando a indentação efetiva do arquivo atual **e de onde ela vem**
  (ex.: "Definido por `src/Sample.Api/.editorconfig`" ou "Configuração do usuário").
- Teste automatizado: todo comando registrado aparece em algum menu ou tem atalho no keymap padrão.

### E2 — Fechar solução e comportamento ao iniciar

- `solution.close`: confirma arquivos não salvos, fecha as abas, encerra o servidor de linguagem e
  volta para a tela inicial, com a solução no topo dos recentes. Atalho padrão: nenhum (como no
  Rider); acessível pelo menu Arquivo, pela barra lateral e pela paleta de comandos futura.
- Sem argumento de linha de comando, a IDE abre na **tela inicial**. Nova configuração
  **Ao iniciar**: `Tela inicial` (padrão) ou `Reabrir última solução`.
- Ajustar o `CLAUDE.md`: o comando `dotnet run … -- <solução>` abre a solução direto; documentar
  também o `dotnet run` sem argumento. Conferir se algum `launchSettings.json` ou configuração de
  execução da IDE passa argumento sem querer.

### E3 — Barra lateral de janelas de ferramentas (estilo Rider)

- Faixa vertical estreita na borda esquerda com botões de ícone e tooltip com atalho:
  Explorer (`Mod+1`), Problemas (`Mod+6`), Terminal (`Alt+F12`) e, na base, Configurações.
- Clique abre/fecha o painel correspondente; clicar no botão do painel já aberto o esconde.
- Estado (aberto/fechado, tamanho de cada painel) persistido entre execuções.
- Ordem e posição pensadas para receber depois: Testes (Fase 1B), Git, Debug.
- **Terminal:** nesta fase, o botão abre o terminal externo na pasta da solução. Na Fase 1C ele passa
  a abrir o terminal integrado no painel inferior, sem mudar o botão nem o atalho.

### E4 — Erros visíveis no explorer e nas abas

- Arquivo com erro: nome com **sublinhado ondulado vermelho** no explorer (modos Solução e Sistema de
  arquivos) e na aba do editor. Com apenas avisos: sem sublinhado nesta fase.
- Pastas, projeto e solução que contêm arquivos com erro também recebem o sublinhado, como no Rider,
  para achar o problema descendo a árvore.
- Fonte única: o mesmo estado de diagnostics que alimenta o painel de Problemas (pull de workspace).
  Nenhum request extra ao servidor.
- Recalcular com debounce (≈200 ms) e só para os nós afetados; não pode travar a árvore virtualizada.
- Pluralização correta em todo lugar: "1 erro", "2 erros", "1 aviso", "0 avisos".

### E5 — Formatar conforme o `.editorconfig`

- `code.formatDocument` → `textDocument/formatting`; `code.formatSelection` →
  `textDocument/rangeFormatting`. Atalho padrão estilo Rider: `Mod+Alt+L`.
- As regras vêm do Roslyn, que já lê o `.editorconfig`. Não reimplementar regras de formatação.
- As edições recebidas são aplicadas como **uma única** operação de desfazer, preservando a posição
  do cursor.
- Configuração **Formatar ao salvar** (padrão: desligado).
- Teste de integração: arquivo propositalmente mal formatado na `SampleSolution`, formatar pelo
  servidor e comparar com o resultado de `dotnet format` no mesmo arquivo.

### E6 — Ações rápidas e rename

- **Ações rápidas** (`Alt+Enter`, como no Rider): `textDocument/codeAction` na posição do cursor,
  menu flutuante agrupado (correções primeiro, depois refatorações), `codeAction/resolve` sob demanda.
- **Rename** (`Shift+F6`, como no Rider): `textDocument/prepareRename`, caixa de edição no próprio
  editor, `textDocument/rename`.
- **Aplicar `WorkspaceEdit`** de forma genérica: vários arquivos, abertos ou fechados, criação e
  renomeação de arquivos quando o servidor pedir. Arquivos abertos recebem a edição no buffer (com
  desfazer); fechados são gravados em disco e notificados ao servidor.
- Lâmpada na margem esquerda quando houver ação na linha do cursor (clicar = `Alt+Enter`).

### E7 — Pendências do relatório da Fase 0

- `tools.restore` → `workspace/_roslyn_restore`, reexibindo erros `NU*` mesmo com
  `project.assets.json` existente.
- Watcher de arquivos do cliente: anunciar `workspace/didChangeWatchedFiles` e enviar as mudanças,
  tirando o watcher interno do servidor.
- Ícones por `CompletionItemKind` na completion (conjunto próprio, coerente com o tema).
- JetBrains Mono embutida (licença OFL), com atribuição em `THIRD-PARTY-NOTICES.md`.
- Fechar os ADRs 0010 e 0011 (Proposta → Aceita) se nada mudou.

### E8 — Visualizador de Markdown

Arquivos `.md` abrem com renderização, como no Rider. Útil desde já para as próprias specs e ADRs.

- **Três modos por aba**, alternados por botões no canto superior direito da aba e pelo comando
  `markdown.togglePreview` (`Mod+Shift+V`): **Editor**, **Dividido** (editor e pré-visualização lado a
  lado) e **Pré-visualização**. Padrão ao abrir um `.md`: Dividido. O último modo escolhido é lembrado.
- **Atualização ao vivo** enquanto digita, com debounce (≈150 ms) e parsing fora da UI thread.
- **Rolagem sincronizada** entre editor e pré-visualização no modo Dividido.
- **Renderização:** parsing com **Markdig** (BSD-2, compatível com AOT) e controles Avalonia próprios
  (sem WebView). Avaliar `Markdown.Avalonia` antes; usar só se for compatível com AOT e com o tema.
  Suporte: títulos, parágrafos, ênfase, listas (inclusive tarefas `- [ ]`), citações, tabelas (GFM),
  blocos de código **com realce TextMate e o tema Fleet Dark**, código inline, links, imagens, linhas
  horizontais. Mermaid e HTML embutido: mostrar como bloco de código nesta fase.
- **Links:** caminho relativo para `.md` ou código abre no editor da IDE (respeitando `#âncora` de
  título); `http(s)` abre no navegador padrão; imagens relativas carregadas do disco.
- **Visual:** tipografia de leitura (Inter), largura máxima de linha confortável, cores dos tokens do
  tema; nada de estilo solto.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Todo comando registrado está em algum menu ou tem atalho (teste automatizado).
- [ ] Arquivo → Fechar solução volta à tela inicial com a solução no topo dos recentes.
- [ ] Sem argumento, abre na tela inicial; com "Reabrir última solução", abre a última.
- [ ] Configurações acessíveis pelo menu, pela engrenagem da barra lateral e pela tela inicial.
- [ ] Clicar em `Espaços: 2` em `Sample.Api/Program.cs` mostra que vem do `.editorconfig` daquela pasta.
- [ ] Barra lateral abre/fecha Explorer e Problemas, com estado persistido; Terminal abre o externo.
- [ ] Introduzir um erro em `Program.cs` sublinha `Program.cs`, `Sample.Api`, `src` e a solução no
      explorer e a aba; corrigir remove o sublinhado.
- [ ] `Mod+Alt+L` formata o documento conforme o `.editorconfig`; um `Mod+Z` desfaz tudo.
- [ ] `Alt+Enter` sobre um `using` faltando oferece e aplica a correção.
- [ ] `Shift+F6` renomeia um tipo usado em mais de um arquivo, inclusive em arquivo não aberto.
- [ ] Restaurar pacotes reexibe `NU1010` na `BrokenSolution` com `project.assets.json` existente.
- [ ] `docs/specs/03-fase-1a-polimento.md` abre em modo Dividido, com tabelas, listas de tarefa e
      blocos de código renderizados; editar o texto atualiza a pré-visualização ao vivo.
- [ ] Clicar num link relativo para outro `.md` (ex.: `backlog.md`) abre o arquivo na IDE.

## Fora de escopo

Terminal integrado, SSH, importação e presets de keymap, editor de atalhos, painel de testes,
debugger, build/run pela UI, git, decompilação, command palette, find usages, semantic tokens,
tema claro. Ver [`backlog.md`](backlog.md).

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes e commit.

1. **Início e fechar solução** (E2), com teste de regressão do comportamento ao iniciar.
2. **Menu nativo** gerado do registro de comandos + teste de cobertura de comandos (E1).
3. **Barra lateral** e persistência de layout (E3).
4. **Configurações acessíveis e indentação transparente** (E1).
5. **Erros no explorer e nas abas** + pluralização (E4).
6. **Aplicador genérico de `WorkspaceEdit`** (base para E5 e E6), com testes.
7. **Formatação** (E5).
8. **Ações rápidas** (E6).
9. **Rename** (E6).
10. **Pendências do relatório** (E7).
11. **Visualizador de Markdown** (E8).
12. **Relatório** em `docs/reports/fase-1a.md`: o que foi feito, divergências, recomendações.
