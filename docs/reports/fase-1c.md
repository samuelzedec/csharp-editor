# Relatório — Fase 1C (Terminal integrado)

## Resultado

Terminal integrado entregue: emulador VT/xterm próprio (projeto `Csharp.Editor.Terminal`, sem UI)
sobre PTY do `Porta.Pty`, renderizado pelo nosso controle no painel de baixo, com abas, divisão
lado a lado e links clicáveis para arquivos e URLs. Também mudaram a barra lateral e o título da
janela. Fechamento: 507 testes verdes (unitários e integração), zero warnings, publish NativeAOT
sem warnings de trim/AOT. A Fase 1B (testes) vem em seguida.

Etapas: [1](#etapa-1--barra-lateral-e-título) · [2](#etapa-2--spike-de-pty-e-emulador) ·
[3](#etapa-3--emulador-próprio) · [4](#etapa-4--painel-de-terminal-com-uma-aba) ·
[5](#etapa-5--abas-e-divisões) · [6](#etapa-6--links-na-saída) ·
[critérios](#critérios-de-aceite) · [recomendações](#recomendações-para-as-próximas-fases)

## Etapa 1 — Barra lateral e título

Explorer sozinho no topo da barra lateral; Problemas e Terminal embaixo; engrenagem no canto
superior direito da barra de título (à esquerda dos botões da janela no Windows/Linux). O título
da janela é só o nome da solução ou pasta, ou `Workspace` sem nada aberto.

## Etapa 2 — Spike de PTY e emulador

App Avalonia 12.2.2 mínima, fora do repositório, com `Porta.Pty` 2.2.6 e
`XtermSharp.Net.Avalonia` 0.2.9, rodando um roteiro automático (comandos digitados no PTY, capturas
da janela em PNG, timer de 10 ms medindo a maior pausa da UI). macOS arm64, `zsh`.

### Pacotes

| Pacote | Licença | AOT declarado | Observações |
| --- | --- | --- | --- |
| `Porta.Pty` 2.2.6 | MIT | sim (`IsTrimmable`, `IsAotCompatible`) | `libporta_pty` nativa (osx-x64/arm64, linux-x64/arm64); ConPTY no Windows; ~470 mil downloads |
| `XtermSharp.Net` 0.2.9 | MIT | sim | motor headless, port do XtermSharp/xterm.js; depende de `NStack.Core` 0.12.0 |
| `XtermSharp.Net.Avalonia` 0.2.9 | MIT | não declarado | `TerminalControl` (Skia), `TerminalBridge`; mira Avalonia 12.2.2; repositório criado em 2026-12-09, um mantenedor |

### Resultados (JIT e NativeAOT iguais)

| Item | Resultado |
| --- | --- |
| Publish NativeAOT | **sem warnings de trim/AOT**; executável de 18 MB + `libporta_pty.dylib` (52 KB) |
| Abrir o shell | 40–80 ms |
| Cores | ANSI, 256 cores, sublinhado e acentuação corretos; truecolor aproximado pela paleta de 256 |
| `seq 1 200000` (1,5 MB) | 200–255 ms; maior pausa da UI 25–35 ms |
| `dotnet build` | cores e saída corretas; maior pausa da UI 32–45 ms |
| `vim` (tela alternativa) | desenho correto, sair devolve o prompt |
| Redimensionar | o controle recalcula colunas/linhas e repassa ao PTY (`stty size` confere) |
| Ideogramas (`漢字`) | quadrados: sem fonte de reserva |

### Problemas encontrados

1. **Tamanho inicial (nosso, corrigido no spike):** o controle ajusta o emulador ao primeiro layout,
   antes do `Attach`, e o PTY não fica sabendo; o shell quebra as linhas numa largura diferente e o
   texto se sobrepõe. Solução: abrir o shell só depois do layout, com o tamanho real, e avisar o
   tamanho no `Attach`.
2. **Bug do motor:** depois de `ESC[?1049l` (sair do `vim`, `less`, `htop`) ou de um reset (RIS),
   a quebra automática de linha (DECAWM) fica desligada e linhas longas perdem o que passa da
   largura. Causa: `Terminal.RestoreCursor` restaura `Wraparound` de `savedWraparound`, que o
   `SaveCursor` nunca preenche (no xterm, o DECRC nem restaura o DECAWM). Reproduzido no motor
   sem UI; um `ESC[?7h` depois contorna.
3. Uma sobreposição vista ao redimensionar e digitar no mesmo instante é corrida do roteiro (o
   `zsh` ecoa antes de processar o `SIGWINCH`), não do emulador: com 1 s de espera, correto.

### Não testado

Windows (ConPTY) e Linux; digitação real pelo teclado (o roteiro escreve direto no PTY); seleção,
cópia e rolagem com o mouse. Ficam para a Etapa 3.

### Decisão

O autor preferiu não depender do `XtermSharp.Net.Avalonia`: **PTY com `Porta.Pty`, emulador e
renderização próprios** (ADR-0014, aceito). O bug do DECAWM vira caso de teste do nosso emulador.

## Etapa 3 — Emulador próprio

Projeto novo `Csharp.Editor.Terminal` (`App → Terminal → Core`, sem Avalonia; teste de arquitetura
garante). Ainda sem `Porta.Pty`, que entra com a sessão na Etapa 4.

- **Parser:** máquina de estados do VT500 sobre UTF-8 decodificado em fluxo (sequência partida entre
  leituras, byte inválido vira `U+FFFD`); OSC até 4 KB; DCS, SOS, PM e APC consumidos e ignorados.
- **Tela:** principal com histórico (buffer circular, 10 mil linhas por padrão, linhas reaproveitadas)
  e alternativa sem histórico; linha marcada como quebrada automaticamente (base para o reflow e
  para os links da E5).
- **Comandos:** movimento e salvamento do cursor, ED/EL/ECH, ICH/DCH/IL/DL, SU/SD/IND/RI/DECSTBM,
  tabulação, REP, SGR (16, 256 e truecolor, também com `:`), DECAWM com quebra pendente, DECCKM,
  DECTCEM, DECOM, IRM, `?47/1047/1048/1049`, `?2004`, modos de mouse (só os flags), DEC Special
  Graphics, título por OSC 0/2, respostas a DSR, DA e DA2, RIS e DECSTR.
- **Caracteres largos e combinantes:** largura no estilo `wcwidth`; sobrescrever metade de um
  caractere largo apaga a outra metade.
- **Redimensionar sem reflow:** mais linhas puxa do histórico; menos linhas corta primeiro as vazias
  abaixo do cursor.
- **Teclado → bytes:** setas (normal/aplicação), modificadores no parâmetro do xterm, teclas de
  edição, F1–F12, Ctrl+letra, Alt como ESC, colagem com bracketed paste (remove o terminador
  embutido no texto colado).

### Testes

71 testes novos: sequências isoladas, teclado e cinco gravações reais capturadas por PTY no macOS
(`zsh` com linha longa, `vim` abrindo e saindo, `less`, `top`, `dotnet build` com erro). Caminhos e
nome da máquina foram trocados nas gravações. O bug do spike (quebra desligada depois da tela
alternativa) tem teste próprio e também é coberto pela gravação do `vim`.

Desempenho: 1,5 MB (`seq 1 200000`) processados em blocos de 4 KB ficam abaixo do limite de 500 ms
do teste; medido em Release, só o emulador: 110–140 ms (o spike levou 200–255 ms com o emulador de
terceiros, incluindo PTY e desenho).

### Divergências

- O `htop` não está instalado na máquina de testes; a gravação usa o `top` do macOS (também curses,
  tela alternativa e região de rolagem), filtrado no processo do próprio shell.
- Correção fora do terminal: o teste de modo do Markdown (Fase 1A) falhava às vezes porque a
  gravação das configurações, disparada sem `await`, ainda escrevia quando o teste apagava a pasta.
  `SettingsService.FlushAsync` espera as gravações pendentes e o teste chama antes de conferir.

## Etapa 4 — Painel de terminal com uma aba

- **Sessão PTY** (`Csharp.Editor.Terminal/Sessions`): `Porta.Pty` 2.2.6; shell do `$SHELL` (login no
  macOS), PowerShell 7, Windows PowerShell ou `cmd` no Windows; `TERM=xterm-256color`,
  `COLORTERM=truecolor`; o ambiente do processo é herdado. Leitura e escrita em tarefas fora da UI
  thread, o emulador sob lock; respostas do emulador (DSR/DA) voltam ao shell pela fila de escrita.
  Fechar mata a árvore de processos (`Process.Kill(entireProcessTree)`) e o PTY.
- **Painel:** Problemas e Terminal dividem o painel de baixo; `Alt+F12` e o ícone `>_` da barra
  lateral alternam. O shell só abre com o painel visível e o tamanho real medido pela view; cada
  redimensionamento vai ao PTY. Shell encerrado mostra aviso com **Reiniciar** (`terminal.restart`).
  Fechar a solução ou sair encerra o shell.
- **Desenho** (`TerminalView`): só as linhas visíveis, células de mesmo estilo juntas, caracteres
  não ASCII posicionados um a um na coluna deles; cores ANSI do tema; negrito, itálico, sublinhado,
  tachado, inverso, esmaecido; cursor em bloco (vazado sem foco); seleção com o mouse e duplo clique
  por palavra; roda do mouse rola o histórico (na tela alternativa vira setas). Saída nova só agenda
  um redesenho na UI thread (vários pedidos viram um).
- **Teclado:** `terminal.copy` (`Mod+C`) e `terminal.paste` (`Mod+V`) no contexto `terminalFocus`;
  colagem com bracketed paste. `Shift+PageUp/PageDown` rola o histórico.

### Decisões (registradas no ADR-0014)

- O `TerminalView` usa `OnKeyDown` como entrada de texto do shell; o teste de arquitetura de atalhos
  ganhou essa exceção, com justificativa.
- No `terminalFocus`, atalho global com `Ctrl+tecla` sem Shift não vale (seria roubado do shell no
  Windows e no Linux, onde `Mod` é Ctrl). No macOS nada muda (`Mod` é Cmd).
- O layout salvo não guarda o terminal aberto: abrir o terminal abre um shell.

### Testes

Unitários: painel (abrir só com tamanho, redimensionar, saída do shell e reinício, falha ao abrir,
teclado, copiar e colar), comandos pelo shell da janela, regra do keymap no terminal, texto da
seleção e localização do shell. Integração (macOS/Linux): shell real com tamanho, pasta, cores e
redimensionamento conferidos por `stty size`; código de saída e processos filhos mortos ao fechar.
Visual: conferido no app pelo autor (prompt colorido, `ls` em colunas, cursor).

### Observação

Um teste antigo do Markdown (`Typing_ShouldDebounceAndRenderOffUiThread`) falhou uma vez em
paralelo com o resto da suíte e passou em todas as rodadas seguintes; fica anotado para a 1B.

## Etapa 5 — Abas e divisões

- Painel com abas (`TerminalPanelViewModel` → `TerminalTabViewModel` → `TerminalInstanceViewModel`):
  cada terminal tem o seu shell; a aba pode ser dividida uma vez, lado a lado, com divisor
  arrastável. O terminal focado é o ativo: copiar, colar, fechar e reiniciar valem para ele.
- Barra de abas com título (automático pelo shell ou pelo OSC, ou o nome dado pelo usuário), `×`
  por aba, `+` e dividir. Fechar o último terminal esconde o painel.
- Comandos: `terminal.new` (`Mod+Shift+T`), `terminal.split` (`Mod+Shift+D`), `terminal.close`
  (`Mod+Shift+W` no terminal; o `×` de cada chip fecha aquele terminal), `terminal.rename` (menu), confirmar e
  cancelar o nome com Enter/Escape (contexto `terminalRenameFocus`), `terminal.select` (clique no
  chip). Menu novo **Terminal** com novo, dividir, renomear, reiniciar e fechar.

### Ajuste depois da conferência visual

Na primeira versão o `×` fechava a aba inteira, então não dava para fechar só um lado da divisão.
Agora cada terminal tem o seu chip na barra (nome e `×`), e os chips de uma aba dividida ficam num
grupo com borda. Fechar um mantém o outro, renomear vale para o terminal focado e o botão de dividir
passou a acompanhar o estado do painel (antes ficava desabilitado).

### Divergência do plano

O plano sugeria `Cmd+T`/`Cmd+D`/`Cmd+W` no macOS e `Ctrl+Shift+…` nos demais. O keymap não tem
atalho por plataforma, e `Mod+W` no terminal roubaria o `Ctrl+W` do shell no Windows e no Linux:
ficaram `Mod+Shift+T/D/W` nas duas.

### Ajuste pedido pelo autor

Editor: o espaço entre a numeração e o código caiu de ~4 para ~2 caracteres (margem direita da
numeração 12 → 4, coluna da lâmpada 16 → 14, margem do texto 4 → 0).

## Etapa 6 — Links na saída

- `Csharp.Editor.Terminal/Links/TerminalLinkDetector`: acha URLs `http(s)`, erros no formato do
  compilador (`Arquivo.cs(12,5)`, inclusive `(l,c,l,c)` e caminho do Windows) e
  `caminho:linha[:coluna]`. Exige extensão começando por letra, para não pegar horários
  (`00:00:01.23`) nem endereços (`127.0.0.1:5000`). Tira a pontuação do fim das URLs.
- `TerminalEmulator.GetLogicalLine`: junta as linhas quebradas pela largura e diz de que célula veio
  cada caractere, então um link que passa da largura continua funcionando.
- No terminal: com `Mod` apertado (Cmd no macOS, Ctrl nos demais), o link sob o mouse fica
  sublinhado e o cursor vira mão; `Mod+clique` executa `terminal.openLink`. Arquivo só vira link se
  existir: o caminho relativo vale a partir da pasta da solução, e a checagem de disco roda fora da
  UI thread, com cache dos arquivos achados. URL vai para o navegador (só `http`/`https`).
- Testes: detector (formatos, URLs, falsos positivos, link quebrado em duas linhas, saída gravada
  de um `dotnet build` real) e o critério de aceite: `Mod+clique` em `Program.cs(12,5)` abre o
  arquivo na linha 12, coluna 5.

### Limitação

O caminho relativo é resolvido pela pasta da solução, não pela pasta atual do shell: depois de um
`cd` para outra pasta, um link relativo àquela pasta não abre. Acompanhar a pasta do shell (OSC 7)
fica para depois, se fizer falta.

### Observações da verificação

- `FileWatchingTests.SampleSolution_NewFileOnDisk_ShouldReachServer` (Fase 1A) estourou o tempo de
  90 s duas vezes com o app aberto ao lado, rodando outro servidor de linguagem. Sozinho e com o app
  fechado, passou, e a suíte inteira (507) também. Fica a anotação: esse teste é sensível a carga.
- Havia três processos `BuildHost` do Roslyn órfãos, de horas antes. Vale conferir se fechar o app
  à força (sinal, sem passar pelo `ShutdownAsync`) deixa o `BuildHost` para trás.

## Critérios de aceite

Legenda: **auto** = coberto por teste automatizado; **manual** = conferido pelo autor na tela;
**pendente** = falta a conferência na tela.

| Critério | Situação |
| --- | --- |
| format, build e test verdes, zero warnings | auto (fim de cada etapa; 507 testes no fechamento) |
| Publish NativeAOT sem warnings, terminal funcionando no binário AOT | auto (publish sem `IL*`, `libporta_pty.dylib` no pacote; o spike rodou o PTY em AOT) + **pendente** (abrir o terminal no binário AOT da IDE) |
| Explorer em cima; Problemas e Terminal embaixo; engrenagem no canto superior direito | auto (`ToolWindowsTests`) + manual |
| Com a solução `Lup` aberta, o título é `Lup` | auto (título = nome da solução, `Workspace` sem nada aberto) |
| `Alt+F12` abre o terminal na raiz da solução; `dotnet build` com cores, sem travar a UI | auto (comando, pasta inicial; gravação real de `dotnet build`) + manual (prompt na raiz e build com links clicáveis, conferidos pelo autor) |
| `vim` abre, redimensionar reflete no programa, sair devolve o prompt | auto (gravações de `vim`, `less` e `top`; integração com `stty size` depois de redimensionar) + manual (`vim` na IDE: desenho, redimensionar, sair e quebra de linha depois, conferidos pelo autor) |
| Duas abas e uma divisão ao mesmo tempo; fechar uma encerra só o shell dela | auto (`TerminalTabsTests`) + manual |
| `Mod+clique` em `Program.cs(12,5)` abre o arquivo na linha 12, coluna 5 | auto (`TerminalLinksTests`) + manual |

## Divergências em relação à spec

- **Emulador próprio em vez do `XtermSharp`** (ADR-0014): decisão do autor depois do spike. O nome
  do arquivo do ADR ainda cita o XtermSharp porque ADR não é renomeado; o conteúdo diz a decisão.
- **Atalhos `Mod+Shift+T/D/W`** em vez de `Cmd+T/D/W`: o keymap não tem atalho por plataforma e
  `Ctrl+W` é do shell no Windows e no Linux.
- **Chips por terminal na barra de abas** (pedido do autor na Etapa 5): fechar e renomear valem
  para cada lado da divisão, não para a aba inteira.
- **Fora do pedido original, a pedido do autor:** o código ficou mais perto da numeração de linhas
  no editor.

## ADRs da fase

- **ADR-0014** (novo, Aceita): PTY com `Porta.Pty`, emulador e renderização próprios; regras de
  teclado do terminal.

## Pacotes adicionados

- `Porta.Pty` 2.2.6 (MIT), com a `libporta_pty` nativa (macOS e Linux; ConPTY no Windows).

## Pendências

1. **Windows e Linux:** nada foi rodado fora do macOS arm64. Conferir ConPTY, a escolha do shell
   (PowerShell 7, Windows PowerShell, `cmd`), `Ctrl+C/V` e os atalhos `Ctrl+Shift`.
2. **Conferência na tela** pendente acima: terminal no binário AOT.
3. **Processos `BuildHost` órfãos:** apareceram três, de horas antes. Ver se fechar o app à força
   deixa o `BuildHost` do Roslyn para trás e, se deixar, encerrá-lo junto.
4. **Testes sensíveis a carga:** `FileWatchingTests.SampleSolution_NewFileOnDisk_ShouldReachServer`
   (90 s) e `MarkdownPreviewTests.Typing_ShouldDebounceAndRenderOffUiThread`. Tratar na 1B.

## Recomendações para as próximas fases

1. **Fase 1B (testes):** começar pelos dois testes instáveis acima, para a suíte ficar confiável
   antes de crescer.
2. **Fase 1E (executar e depurar):** a barra de executar/depurar no lugar da engrenagem, que desce
   para a barra lateral (pedido do autor, no backlog). O terminal integrado já serve de saída do
   `dotnet run`.
3. **Terminal, se fizer falta:** acompanhar a pasta atual do shell (OSC 7) para links relativos
   depois de `cd`; busca na saída; fonte de reserva para ideogramas; reflow ao redimensionar.

