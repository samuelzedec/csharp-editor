# 06 — Claude integrado

Conversar com o Claude Code dentro da IDE, com a assinatura de quem a usa. Antecipa a parte de IA da
Fase 4 e o terminal da Fase 1C. Corre em paralelo à Fase 1A, na branch `feat/claude-integrado`.

Decisões: [ADR-0015](../adr/0015-claude-code-como-processo.md) (processo, permissões e MCP) e
[ADR-0014](../adr/0014-terminal-porta-pty-xtermsharp.md) (terminal). Protocolo observado: [`docs/reports/claude-spike.md`](../reports/claude-spike.md).

## Desenho

```
App (Avalonia) ── stdin/stdout, 1 JSON por linha ──► claude -p
   ▲                                                    │ inicia via --mcp-config
   └── named pipe (só o usuário atual) ◄── Csharp.Editor.App --mcp-bridge <pipe>
```

| Pasta | Conteúdo |
| --- | --- |
| `Core/Agent/` | eventos, pedidos de permissão e `IAgentSession` |
| `Protocol/Agent/` | localizar e rodar o `claude`, traduzir o `stream-json`, ponte |
| `Protocol/Agent/Mcp/` | servidor MCP da IDE e suas ferramentas |
| `App/Features/Claude/` | painel e revisão |

## Etapas

1. **Protocolo**, sem UI: conversa, permissões, interromper e retomar.
2. **Painel e diff no editor:** conversa com streaming, cartões de aprovação, perguntas e plano; toda
   edição do Claude aparece como diff na aba antes de ser gravada.
3. **Roslyn como contexto:** `diagnostics`, `definition`, `hover`, `references`, `implementations` e
   `symbols` como ferramentas somente leitura; "Corrigir com Claude" nos erros.
4. **Terminal integrado** no painel inferior.

## Regras

- A IDE não toca em login, token ou configuração do Claude Code. Sem conta conectada, ela instrui a rodar
  `claude` no terminal.
- Nada é gravado pelas ferramentas de arquivo sem passar pela IDE. Aprovação automática é escolha do
  usuário, desligada por padrão e válida só para a sessão.
- Antes da primeira conversa em cada solução, a IDE pergunta se a pasta é confiável.
- Se a sessão estiver usando chave de API em vez da assinatura, a IDE avisa.
- Alteração não salva do usuário nunca é sobrescrita em silêncio.

## Testes

- Unitários com fluxos em memória e linhas no formato gravado do CLI.
- Contra o `claude` real só com `CSHARP_EDITOR_CLAUDE_TESTS=1`, porque consomem a assinatura.

## Fora de escopo

SSH e divisões do terminal, outros agentes e ACP, aceitar só parte de uma edição, várias conversas
simultâneas, imagens no chat, inspeções da Fase 3 e distribuição a terceiros.
