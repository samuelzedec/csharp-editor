# ADR-0018 — Várias contas e conversas simultâneas do Claude

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
A ADR-0015 pôs uma conversa por vez no painel, com um processo do `claude`, um servidor MCP e um
handler de aprovação, todos únicos. Quem trabalha em empresa costuma ter mais de uma conta na máquina.
Um exemplo é o `claude-4tech`: um script que define `CLAUDE_CONFIG_DIR` e chama o mesmo `claude`. O
pedido agora é alternar a conta pela interface, ter várias conversas em abas, trocar modelo e effort, e
ver a janela de contexto e os limites do plano. Nada disso tem flag documentada no modo `-p`. O teste
com o Claude Code 2.1.355 (relatório `docs/reports/claude-spike.md`) confirmou mensagens de controle do
`stream-json` que resolvem cada ponto.

## Decisão
- **Conta é um comando.** A IDE encontra o `claude` e os executáveis `claude-*` ao lado dele e no
  `PATH`, e aceita outros comandos escolhidos pelo usuário. Cada um vale como conta se responder ao
  `auth status --json`; o nome mostrado vem da organização e do plano. A IDE continua sem ler nem
  gravar login, token ou a pasta de configuração da conta.
- **A conversa pertence à conta.** O id da sessão vive na pasta da conta, então trocar de conta numa
  conversa com mensagens abre outra aba.
- **Cada aba tem processo, servidor MCP, pipe e handler de aprovação próprios.** As ferramentas do
  Roslyn são compartilhadas. As edições propostas entram numa fila só no editor, marcadas com a aba.
- **Mensagens de controle do `stream-json`**, enviadas ao processo já aberto:
  - `initialize`: lista de modelos, com os níveis de effort de cada um, e a conta da sessão;
  - `set_model`: troca o modelo no meio da conversa;
  - `apply_flag_settings` com `effortLevel`: troca o effort. `set_effort` não existe;
  - `get_context_usage`: total, máximo e categorias da janela de contexto, pedido ao fim de cada turno.
- O evento `rate_limit_event` já traz as janelas de 5 horas e semanal (`unifiedWindows`), lidas no
  mesmo mapeador.
- Modelo e effort escolhidos entram também como `--model` e `--effort` sempre que o processo
  recomeça (interrupção, queda, retomada).

## Alternativas consideradas
- Ler `CLAUDE_CONFIG_DIR` dos scripts e montar o ambiente na IDE: amarra a IDE ao formato de cada
  script e quebra quem usa outro jeito de separar contas.
- Um servidor MCP só, roteando a aprovação pela conexão: o Claude Code não diz a que sessão a conexão
  pertence. Pipes separados deixam o roteamento implícito.
- Reiniciar o processo com `--resume` a cada troca de modelo ou effort: funciona, mas recarrega a
  conversa e perde o turno em andamento. Fica como reserva se as mensagens de controle sumirem.

## Consequências
- Várias contas e conversas lado a lado, com o mesmo fluxo de revisão no editor.
- As mensagens de controle não são documentadas e podem mudar com o CLI. A leitura é tolerante: sem
  resposta, o seletor de modelo mostra só o modelo atual e o medidor de contexto some, e a conversa
  segue normal.
- Cada aba aberta é um processo do Claude Code. A IDE só inicia o processo na primeira mensagem da aba
  e o encerra ao fechá-la.
