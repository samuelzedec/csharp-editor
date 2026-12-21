# 04 — Fase 1C: Terminal integrado e ajustes de layout

## Objetivo

Não precisar mais do terminal externo: um terminal integrado no painel inferior, com abas e
divisões, como no Rider e no VS Code. Junto, os ajustes de layout pedidos pelo autor depois de usar
a Fase 1A (barra lateral e título da janela).

Origem: feedback do autor ao usar a Fase 1A, `docs/reports/fase-1a.md` e `docs/specs/backlog.md`.
Ordem do roadmap: a 1C vem **antes** da 1B (testes), por decisão do autor.
ADRs que valem para esta fase: 0001, 0002, 0008, 0009.

## Entregas

### E1 — Barra lateral e título da janela

- **Barra lateral:** no topo fica só o **Explorer**. **Problemas** e **Terminal** descem para o
  grupo de baixo da barra, onde hoje fica a engrenagem.
- **Configurações:** a engrenagem sai da barra lateral e vai para o **canto superior direito** da
  barra de título. Os outros acessos (menu, `Mod+,`, status bar, tela inicial) continuam.
- **Título da janela:** só o nome da solução ou da pasta aberta (ex.: `Lup`). Sem solução aberta,
  `Csharp.Editor`.

### E2 — Spike de PTY e emulador (decisão antes do código)

- PTY nativo: `forkpty` no macOS/Linux, ConPTY no Windows. Candidato: `Porta.Pty` (MIT, ~470 mil
  downloads).
- Emulação VT/xterm: `XtermSharp.Net.Avalonia` (0.x, poucos downloads) versus parser próprio com
  renderização própria.
- Critérios: publish NativeAOT sem warnings de trim/AOT; `zsh`/`bash` interativos com cores, `vim`
  ou `htop`, redimensionamento e saída longa (`dotnet build` de uma solução) sem travar a UI.
- Saída do spike: resultado anotado no relatório da fase e **ADR** com a escolha. Se nenhuma
  biblioteca servir, parar e propor alternativas antes de seguir.

### E3 — Painel de terminal

- Aberto pelo botão Terminal da barra lateral e por `Alt+F12` (`view.toggleTerminal`), no painel
  inferior, redimensionável. O tamanho e a visibilidade do painel ficam no estado de layout já
  persistido.
- Shell padrão do usuário (`$SHELL`; no Windows, PowerShell), diretório inicial na raiz da solução
  ou da pasta aberta.
- Fonte e cores do editor (JetBrains Mono, tema Fleet Dark), cursor, seleção, copiar e colar
  (`Mod+C`/`Mod+V` no contexto `terminalFocus`, pelo keymap), rolagem com histórico.
- Leitura do PTY fora da UI thread; a UI só desenha, em lote.
- Fechar a aba ou a solução encerra a árvore de processos do shell.
- "Abrir no terminal externo" continua no menu Ferramentas.

### E4 — Abas e divisões

- Várias abas de terminal (nova, fechar, renomear), cada uma com seu shell.
- Dividir a aba lado a lado.
- Comandos com id estável e atalhos no keymap (ex.: `terminal.new`, `terminal.split`,
  `terminal.close`), todos no menu ou com atalho (teste de cobertura existente).

### E5 — Links na saída

- Caminhos de arquivo e erros de build no formato do compilador (`Arquivo.cs(12,5)`) e
  `caminho:linha:coluna` viram links: `Mod+clique` abre no editor na posição.
- URLs `http(s)` abrem no navegador.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT, com o terminal funcionando no binário AOT.
- [ ] Barra lateral: Explorer no topo; Problemas e Terminal embaixo; engrenagem no canto superior
      direito da barra de título.
- [ ] Com a solução `Lup` aberta, o título da janela é `Lup`.
- [ ] `Alt+F12` abre o terminal na raiz da solução; `dotnet build` mostra cores e a UI não trava.
- [ ] `vim` abre, redimensionar o painel reflete no programa, e sair devolve o prompt.
- [ ] Duas abas e uma divisão rodando ao mesmo tempo; fechar uma encerra só o shell dela.
- [ ] `Mod+clique` em `Program.cs(12,5)` na saída do build abre o arquivo na linha 12, coluna 5.

## Fora de escopo

Conexões SSH salvas (vão para uma fase posterior), terminal remoto, perfis de shell configuráveis,
busca na saída do terminal, painel de testes (1B), presets de keymap (1D), debugger.
Ver [`backlog.md`](backlog.md).

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Barra lateral e título** (E1).
2. **Spike de PTY e emulador** (E2) + ADR. Parar para decisão do autor.
3. **Painel de terminal com uma aba** (E3).
4. **Abas e divisões** (E4).
5. **Links na saída** (E5).
6. **Relatório** em `docs/reports/fase-1c.md`: o que foi feito, divergências, recomendações.
