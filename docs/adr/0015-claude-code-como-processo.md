# ADR-0015 — Claude Code como processo, com aprovação por MCP

- **Status:** Aceita
- **Data:** 2026-12-21

## Contexto
Queremos conversar com o Claude Code dentro da IDE usando a assinatura de quem a usa, com revisão das
edições no editor e com a análise do Roslyn como contexto. A UI não pode hospedar trabalho pesado
(ADR-0001) nem depender de runtime extra (NativeAOT, ADR-0002). A IDE não pode oferecer login do Claude,
guardar token nem intermediar a conta.

## Decisão
- A IDE roda o `claude` **já instalado e conectado pelo usuário**, em modo de conversa contínua:
  `claude -p --input-format stream-json --output-format stream-json`. Nunca lê nem grava credencial e
  nunca altera o binário.
- O pedido de aprovação chega por `--permission-prompt-tool`, uma ferramenta de um **servidor MCP que
  roda na IDE**. O CLI só inicia servidores MCP como processo filho, então ele inicia o executável da
  própria IDE com `--mcp-bridge <pipe>`, que apenas copia bytes para um named pipe restrito ao usuário
  atual e com nome aleatório. Sem porta de rede.
- `--settings` leva `permissions.ask: ["Edit"]`. `ask` vence `allow` do usuário e do projeto, então toda
  gravação feita pelas ferramentas de arquivo passa pela revisão. Arquivo alterado por `Bash` não passa
  pelo diff: o que se aprova ali é o comando.
- Interromper é `SIGINT` no Unix e encerrar o processo no Windows. Nos dois casos o processo termina e a
  conversa volta com `--resume`.
- `JsonRpcConnection` passa a aceitar o framing por linha, além de `Content-Length`. O LSP não muda.

## Alternativas consideradas
- **Só um terminal com o `claude` dentro** — simples, mas sem diff no editor nem contexto da IDE. Entra
  como complemento (etapa 4).
- **Agent SDK** — só TypeScript e Python; exigiria um segundo runtime na distribuição.
- **ACP** — adaptador de terceiros entre a IDE e o CLI, com mais uma peça para acompanhar.
- **API da Anthropic direto** — cobrança por uso, fora da assinatura, e reescreveria o agente inteiro.
- **MCP por HTTP local** — abre porta acessível a outros processos e exigiria autenticação própria.

## Consequências
- O agente, as ferramentas e o login continuam sendo do Claude Code; a IDE cuida da experiência.
- O `stream-json` pode mudar com o CLI: a leitura ignora o que não conhece, a versão vai para o log e
  `CSHARP_EDITOR_LSP_TRACE` grava também o `claude-trace.log`.
- `claude -p` roda hooks e servidores MCP do projeto sem perguntar. A IDE precisa pedir confiança na
  pasta antes de iniciar a primeira conversa.
- **Uso pessoal.** Uma UI própria sobre `claude -p` com assinatura não é tratada de forma explícita nas
  regras de uso. Reavaliar antes de distribuir a IDE a terceiros.
