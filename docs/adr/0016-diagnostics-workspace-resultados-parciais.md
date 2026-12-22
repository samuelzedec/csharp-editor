# ADR-0016 — Pull de diagnostics do workspace com resultados parciais

- **Status:** Proposta
- **Data:** 2026-12-22

## Contexto
O `roslyn-language-server` responde ao `workspace/diagnostic` em três passos: calcula os resultados,
segura o request até a próxima mudança na solução e só então responde. O cliente da ADR-0012 não
mandava `partialResultToken`. Com isso, o que o servidor já tinha calculado ficava preso no long-poll.
Um arquivo criado em disco depois da solução carregada (checkout, gerador, terminal) nunca chegava ao
painel. O teste de integração `FileWatchingTests` só passava quando o arquivo era criado durante o
restore. A mesma causa apareceu na spec do Claude integrado (`06-claude-integrado.md`), que adotou os
resultados parciais. Este ADR registra a decisão, que complementa a ADR-0012.

## Decisão
- O pull de workspace manda `partialResultToken`. Os `$/progress` com esse token são aplicados na hora:
  o host os entrega ao `DiagnosticsFeature`.
- No `workspace/diagnostic/refresh`, o pull em andamento é cancelado e refeito, como faz o cliente do
  VS Code. Se o laço estiver no intervalo entre rodadas, a próxima começa na hora.
- O resto da ADR-0012 continua valendo.

## Alternativas consideradas
- Não cancelar o pull no refresh: o servidor solta o long-poll pelo mesmo evento que manda o refresh,
  mas o trace mostrou refresh sem a resposta do pull. Os dados continuariam presos.
- Fechar o pull por timeout no cliente: atrasa o painel e gera requests à toa enquanto nada muda.

## Consequências
- O painel recebe os diagnostics de arquivos fechados assim que o servidor os calcula.
- Um request cancelado pode deixar uma espera órfã no servidor e gastar o sinal de uma mudança. Os
  dados não se perdem, porque chegam por `$/progress` antes da espera.
- O token é fixo: um resultado parcial atrasado de um pull já cancelado ainda é aplicado. Ele vem de
  um instantâneo pouco mais antigo, e a rodada seguinte o corrige.
- `FileWatchingTests` cria o arquivo depois do restore e da recarga que vem em seguida, e cobre o
  caminho de ponta a ponta. Se uma versão nova do servidor mudar o long-poll, ele detecta.
