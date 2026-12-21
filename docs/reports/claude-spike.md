# Spike — Claude Code como processo

Claude Code 2.1.353, macOS arm64, modelo Haiku, conta por assinatura. Cobre o que a documentação não
descreve, ou descreve em parte. Decisão em [ADR-0015](../adr/0015-claude-code-como-processo.md).

| # | Pergunta | Resultado |
| --- | --- | --- |
| 1 | Vários turnos no mesmo processo por `stream-json`? | Sim. Fechar o stdin encerra com código 0 |
| 2 | Aprovar, recusar com motivo e esperar o usuário? | Sim. Uma resposta depois de 330 s foi aceita |
| 3 | `ask` vence `allow` do projeto? | Sim, para `Edit` e `Write` |
| 4 | Interromper mantém a conversa? | Sim, mas o processo termina: retomar com `--resume` |
| 5 | Dá para saber se usa a assinatura? | Sim, por `apiKeySource` no `init` |

## Formatos

Entrada, uma linha por mensagem:

```json
{"type":"user","message":{"role":"user","content":[{"type":"text","text":"…"}]},"parent_tool_use_id":null}
```

Pedido de aprovação, em `tools/call` da ferramenta indicada: `{"tool_name","input","tool_use_id"}`.
A resposta é um **texto** com um destes JSON:

```json
{"behavior":"allow","updatedInput":{}}
{"behavior":"deny","message":"motivo, que chega ao Claude"}
```

- `updatedInput` leva a entrada original completa.
- `AskUserQuestion` e `ExitPlanMode` chegam pela mesma ferramenta. As respostas às perguntas vão em
  `updatedInput.answers`, por texto da pergunta. Esse retorno segue a documentação do SDK e ainda **não**
  foi exercitado contra o CLI.
- Turno interrompido: `result` com `terminal_reason: "aborted_streaming"`.
- `apiKeySource` é `"none"` na assinatura e `"ANTHROPIC_API_KEY"` quando a variável existe.
- O cliente MCP envia `server/discover` antes do `initialize`; responder "método desconhecido" basta.

## Particularidades

- O Claude trata a recusa como erro da ferramenta. O texto precisa dizer que é a decisão do usuário.
- Aberta de dentro de uma sessão do Claude Code, a IDE herda variáveis `CLAUDE*` daquela sessão; elas são
  retiradas do processo filho.
- Depois de interromper, a resposta seguinte levou cerca de 6 s, com a carga do processo novo. A IDE o
  inicia logo após a interrupção, sem esperar o próximo envio.
- **Não verificado:** Windows e Linux.
