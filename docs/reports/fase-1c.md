# Relatório — Fase 1C (Terminal integrado)

> Em andamento. Este relatório é preenchido etapa a etapa.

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
