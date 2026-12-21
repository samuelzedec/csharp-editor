# ADR-0014 — Terminal integrado com Porta.Pty e XtermSharp.Net.Avalonia

- **Status:** Proposta
- **Data:** 2026-12-21

## Contexto
A Fase 1C pede um terminal integrado (PTY nativo, emulação VT/xterm, abas e divisões) que funcione
no binário NativeAOT e não trave a UI. O spike da Etapa 2 testou as duas bibliotecas MIT do
levantamento numa app Avalonia 12 publicada em NativeAOT (resultados em
`docs/reports/fase-1c.md`). O PTY e a renderização passaram; o motor de emulação tem um bug que
desliga a quebra de linha depois de qualquer programa que use a tela alternativa (`vim`, `less`).

## Decisão
- **PTY:** `Porta.Pty` 2.2.6 (MIT). Marcado como trimmable e compatível com AOT, com
  `libporta_pty` nativa para macOS/Linux e ConPTY no Windows.
- **Emulação e controle:** `XtermSharp.Net` e `XtermSharp.Net.Avalonia` 0.2.9 (MIT; o motor é um
  port do XtermSharp/xterm.js, mirando Avalonia 12.2.2), atrás de uma interface nossa, para que a
  troca não vaze para o resto da App.
- **Bug do DECAWM:** contornado no nosso transporte (depois de sair da tela alternativa ou de um
  reset, reativar a quebra de linha com `ESC[?7h`), com teste de regressão que mostra quando a
  correção chegar ao pacote. A correção (duas linhas em `Terminal.RestoreCursor`) é enviada
  ao autor do pacote.
- O tamanho do terminal é avisado ao PTY no momento do `Attach` e a cada redimensionamento; o shell
  só abre depois do primeiro layout, com o tamanho real.

## Alternativas consideradas
- Emulador e renderização próprios: controle total, mas é o maior pedaço da fase (parser VT,
  buffers, reflow, seleção, mouse) e o motor testado já cobre isso.
- Copiar o código do motor para o repositório (fork MIT) com a correção: fica como plano B se o
  pacote não for corrigido ou for abandonado. Hoje aumentaria a manutenção sem necessidade.
- `Porta.Pty` + `XtermSharp.Net` sem a camada Avalonia, com renderização própria: só se a camada de
  controle não se adaptar ao tema ou aos atalhos.

## Consequências
- Dependência de um pacote muito novo (repositório criado em 2026-12-09, um mantenedor, versão
  0.x). Mitigado pela interface própria, pelos testes de regressão e pelo plano B do fork.
- `XtermSharp.Net.Avalonia` não se declara compatível com AOT, mas o publish do spike não gerou
  nenhum warning de trim/AOT. A verificação AOT de cada etapa continua obrigatória.
- Limitações conhecidas: truecolor é aproximado pela paleta de 256 cores; ideogramas (CJK) sem
  fonte de reserva aparecem como quadrados.
- Windows (ConPTY) e Linux não foram testados no spike (só macOS arm64). Testar antes de fechar a fase.
