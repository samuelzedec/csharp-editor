# ADR-0014 — Terminal integrado: PTY com Porta.Pty, emulador e renderização próprios

- **Status:** Aceita
- **Data:** 2026-12-21

## Contexto
A Fase 1C pede um terminal integrado (PTY nativo, emulação VT/xterm, abas e divisões) que funcione
no binário NativeAOT e não trave a UI. O spike da Etapa 2 (`docs/reports/fase-1c.md`) testou
`Porta.Pty` e `XtermSharp.Net.Avalonia` numa app Avalonia 12 publicada em NativeAOT. O PTY passou
sem ressalvas. O emulador funcionou, mas é um pacote muito novo (um mantenedor, versão 0.x) e tem um
bug que desliga a quebra de linha depois de qualquer programa com tela alternativa (`vim`, `less`).

## Decisão
- **PTY:** `Porta.Pty` 2.2.6 (MIT), marcado como trimmable e compatível com AOT, com `libporta_pty`
  nativa para macOS/Linux e ConPTY no Windows.
- **Emulador próprio**, headless e testável sem UI: decodificação UTF-8, parser de sequências no
  modelo de máquina de estados do VT500 (ESC, CSI, OSC, DCS ignorado), tela principal e alternativa,
  scrollback, atributos (16, 256 cores e truecolor), modos usados pelos shells e editores (DECAWM com
  quebra pendente, DECCKM, bracketed paste, cursor visível, regiões de rolagem), caracteres largos e
  respostas a DSR/DA. Fica num projeto novo, **`Csharp.Editor.Terminal`**, sem dependência de UI
  (`App → Terminal → Core`), com o `Porta.Pty` encapsulado ali.
- **Renderização própria** num controle Avalonia em `App/Features/Terminal`: desenha só as linhas
  visíveis, agrupando células com o mesmo estilo; fonte e cores do editor; seleção, rolagem e cursor.
- O shell só abre depois do primeiro layout, com o tamanho real, e cada redimensionamento é
  repassado ao PTY.

## Alternativas consideradas
- `XtermSharp.Net.Avalonia` 0.2.9 (MIT): funcionou no spike, mas com o bug do DECAWM, um mantenedor
  e versão 0.x. O autor preferiu não depender dele.
- PTY próprio: exigiria uma biblioteca nativa em C por plataforma (`fork` direto do .NET não é
  seguro). O `Porta.Pty` é maduro (~470 mil downloads) e passou no spike.

## Consequências
- O emulador é o maior pedaço da fase. A compatibilidade cresce por testes (sequências reais
  capturadas de `zsh`, `vim`, `less`, `htop`, `dotnet build`), não por especificação completa.
- Truecolor nativo e controle total do tema, dos atalhos (keymap) e dos links.
- Reflow de linhas ao redimensionar, mouse reporting e hyperlinks OSC 8 entram só se fizerem falta
  nos testes reais; o shell redesenha o prompt sozinho ao receber o novo tamanho.
- Windows (ConPTY) e Linux precisam ser testados antes de fechar a fase (o spike foi só macOS arm64).
- Teclado no terminal (complemento ao ADR-0009, Etapa 4): o `TerminalView` trata `OnKeyDown` como
  **entrada de texto** para o shell (setas, Enter, Ctrl+letra viram bytes do PTY), depois do
  roteador de atalhos, que continua rodando antes na fase túnel. No contexto `terminalFocus`, atalho
  global com `Ctrl+tecla` sem Shift não vale (é do programa: Ctrl+C, Ctrl+W, Ctrl+R); `Mod+C` e
  `Mod+V` do terminal só copiam e colam quando há seleção e shell, senão a tecla vai ao programa.
