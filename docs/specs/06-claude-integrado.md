# 06 — Claude integrado

Conversar com o Claude Code dentro da IDE, com a assinatura de quem a usa. Antecipa a parte de IA da
Fase 4. Corre em paralelo às fases 1C e 1B, na branch `feat/claude-integrado`.

Decisões: [ADR-0015](../adr/0015-claude-code-como-processo.md) (processo, permissões e MCP). O terminal é
o da Fase 1C ([ADR-0014](../adr/0014-terminal-porta-pty-xtermsharp.md)). Protocolo observado: [`docs/reports/claude-spike.md`](../reports/claude-spike.md).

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
4. **Claude no terminal:** o Claude Code interativo numa aba do terminal integrado da Fase 1C.

## Painel e revisão (etapa 2)

| Ação | Atalho |
| --- | --- |
| Mostrar ou esconder o painel (também no × do cabeçalho) | `Mod+Shift+L` |
| Perguntar sobre a seleção | `Mod+I` |
| Enviar / parar | `Enter` / `Esc`, na caixa de mensagem |
| Aceitar / rejeitar a edição em revisão | `Mod+Enter` / `Esc` |

- **Contexto:** o arquivo aberto e a seleção vão junto da mensagem, como etiquetas que dá para remover.
- **Revisão:** o diff ocupa a aba, somente leitura; o buffer, o desfazer e o servidor de linguagem não ficam
  sabendo dele. Uma edição por vez, as demais em fila. "Pedir ajuste" recusa levando um comentário.
- **Depois de gravar:** a IDE compara as abas com o disco ao fim de cada ferramenta que pode alterar
  arquivos (cobre hooks e comandos) e traz a mudança num único desfazer. Aba com alteração não salva não é
  tocada: aparece a escolha entre o texto do disco e o do editor.
- **Aprovação automática** vale só para arquivo comum da solução. Caminho fora dela ou com segmento iniciado
  por ponto (`.claude`, `.git`, `.mcp.json`) sempre passa pela revisão, porque pode virar comando executado.
- **Mensagem durante uma resposta** entra na fila. Se o processo cair, o que estava na fila volta à caixa.
- **Guardado por solução**, no diretório de dados do usuário: a confiança na pasta e as 10 últimas conversas,
  só com o que aparece na tela. A conversa em si é do Claude Code, retomada com `--resume`.

## Roslyn como contexto (etapa 3)

| Ferramenta | Recebe | Devolve |
| --- | --- | --- |
| `diagnostics` | arquivo (ou nada, para a solução) e `errorsOnly` | erros e avisos com arquivo, linha e código |
| `definition`, `references`, `implementations` | arquivo, nome e linha | `arquivo:linha: texto da linha` |
| `hover` | arquivo, nome e linha | assinatura e documentação |
| `symbols` | nome ou parte dele | tipo, nome e local |

- **Só leitura e pré-autorizadas:** o Claude as usa sem perguntar.
- **Nome e linha, não coluna:** a IDE acha a ocorrência mais próxima da linha dita, no texto do editor ou, com
  o arquivo fechado, no do disco. Se ela cair num comentário, tenta as seguintes.
- **`diagnostics` espera a análise:** meio segundo para uma gravação chegar ao servidor, e então silêncio por
  mais tempo que a análise mais longa já vista (no mínimo 1 s, e nunca antes do primeiro resultado). Passados 20 s, responde avisando que o
  resultado pode estar desatualizado.
- **Resultados parciais no pull de workspace:** o Roslyn calcula no começo da rodada e só a fecha na mudança
  seguinte. Sem `partialResultToken`, um arquivo fechado alterado no disco ficava com o erro antigo no
  painel até outra mudança.
- **Corrigir com Claude** (`claude.fixProblem`): em cada linha do painel Problemas, no `Alt+Enter` e no menu
  Claude, para o erro ou aviso na linha do cursor.

## Claude no terminal (etapa 4)

O terminal é o da Fase 1C; esta etapa só o liga ao Claude.

- **Abrir Claude no terminal** (`claude.openInTerminal`, menu Claude): abre uma aba "Claude" com o shell de
  login na raiz da solução e digita nela o comando do Claude Code, com o mesmo executável que o painel usa
  (entre as aspas do shell) ou, sem ele, o `claude` do PATH. O shell continua aberto quando o Claude sai, e
  reiniciar a aba não repete o comando.
- **Para entrar na conta:** quando o painel avisa que o Claude Code não está conectado, o aviso traz o botão
  "Abrir no terminal".
- Serve também para o que o painel não cobre (comandos `/`, configuração do Claude Code). Lá a revisão no
  editor não vale: o Claude do terminal grava direto no disco, e a IDE traz a mudança como qualquer outra
  alteração externa.

## Contas, abas, modelo e uso (ADR-0018)

- **Contas:** o painel lista o `claude` e os scripts `claude-*` ao lado dele ou no PATH, mais os comandos
  em Configurações → Claude → Outras contas. Cada um vale como conta se responder ao `auth status`. O
  seletor no cabeçalho mostra a organização ("Pessoal" na conta pessoal) e o plano, com comando e e-mail na
  lista. Só aparece com mais de uma conta. Numa aba vazia, a troca vale para ela; numa conversa já
  começada, a conta escolhida abre numa aba nova. Uma conversa do histórico volta na conta dela.
- **Abas:** cada conversa é uma aba com processo, servidor MCP e aprovação próprios; o processo só nasce na
  primeira mensagem. As edições propostas entram numa fila só no editor, marcadas com a conversa de origem
  quando há mais de uma aba. As abas abertas e a aba à vista ficam guardadas por solução. Fechar a aba
  guarda a conversa no histórico e encerra o processo. Comandos `claude.newSession` (`Mod+T`),
  `claude.closeConversation` (`Mod+W`), `claude.nextConversation` (`Ctrl+Tab`) e
  `claude.previousConversation` (`Ctrl+Shift+Tab`), com os atalhos valendo na caixa de mensagem.
- **Modelo e effort:** dois seletores no rodapé da caixa de mensagem, com a lista que o próprio Claude Code
  informa ao abrir o processo (guardada por conta). Antes disso, a lista mínima é Padrão, Opus, Sonnet e
  Haiku. A troca vale a partir da próxima mensagem, sem reiniciar a conversa, e a escolha vira o padrão das
  abas novas da solução. O esforço some quando o modelo não tem níveis.
- **Uso:** a borda de cima da caixa de mensagem mede a janela de contexto (roxa, âmbar a partir de 70%,
  vermelha a partir de 90%), com o percentual num selo à direita. A ocupação vem do `get_context_usage`,
  pedido ao abrir o processo e depois de cada resposta. Clicar nela mostra os tokens por categoria (só o que
  está na janela: espaço livre, reserva da compactação e ferramentas adiadas ficam de fora), onde o Claude
  compacta sozinho, as janelas de 5 horas e semanal com o horário de renovação e os tokens lidos e
  escritos na última resposta. Os limites são da conta: aparecem em todas as abas dela, e abaixo da caixa
  fica a janela mais usada.

## Regras

- A IDE não toca em login, token ou configuração do Claude Code. Sem conta conectada, ela instrui a rodar
  o comando da conta no terminal.
- Nada que o Claude do painel grava pelas ferramentas de arquivo deixa de passar pela IDE (o do terminal
  grava direto). Aprovação automática é escolha do
  usuário, desligada por padrão e válida só para a sessão.
- Antes da primeira conversa em cada solução, a IDE pergunta se a pasta é confiável.
- Se a sessão estiver usando chave de API em vez da assinatura, a IDE avisa.
- Alteração não salva do usuário nunca é sobrescrita em silêncio.

## Testes

- Unitários com fluxos em memória e linhas no formato gravado do CLI.
- Contra o `claude` real só com `CSHARP_EDITOR_CLAUDE_TESTS=1`, porque consomem a assinatura.

## Fora de escopo

SSH no terminal, outros agentes e ACP, aceitar só parte de uma edição, imagens no chat, inspeções da
Fase 3 e distribuição a terceiros.
