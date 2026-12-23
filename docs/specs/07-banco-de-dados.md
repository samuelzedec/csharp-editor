# 07 — Banco de dados

## Objetivo

Ver e consultar o banco sem sair da IDE: conexões, objetos, dados de uma tabela, console SQL com
transação, plano de execução e o Claude enxergando o schema. O modelo é o OraView (cliente Oracle do
autor, em Tauri/Rust), mas aqui para mais de um banco e para Windows, macOS e Linux.

Trilha paralela, a pedido do autor, como o [Claude integrado](06-claude-integrado.md). ADRs que valem:
0001, 0005, 0008, 0009, 0015, [0019](../adr/0021-servidor-de-dados-dotnet.md),
[0020](../adr/0022-abas-nao-textuais-no-workspace.md), [0021](../adr/0023-cofre-de-senhas-por-sistema.md)
e [0022](../adr/0024-o-que-o-claude-ve-do-banco.md).

## Desenho

```
App (Avalonia, AOT) ── JSON-RPC, uma mensagem por linha, stdio ──► Csharp.Editor.Data.Server (.NET, JIT)
  Features/Database (painel, abas, console)                        sessões, catálogo, consultas, plano
  Ferramentas MCP do Claude ─► cliente de dados                     Oracle.ManagedDataAccess.Core | Npgsql
```

- **`Csharp.Editor.Data`:** abstração de banco (`IDatabaseEngine`: capacidades, dialeto, catálogo,
  plano, connection string) e os adaptadores Oracle e PostgreSQL. Sessões, limites e políticas.
- **`Csharp.Editor.Data.Server`:** executável que expõe o `Data` em JSON-RPC sobre stdio.
- **`Csharp.Editor.Protocol/Data`:** contrato (métodos, DTOs source-generated) e o cliente que a App usa.
- Dependências: `App → Protocol → Core`, `Data.Server → Data → Core`, `Data.Server → Protocol`.

## Entregas

### E0 — Spike e documentos
Drivers gerenciados em `net11.0`, contra PostgreSQL em container e contra o Oracle da empresa (só
leitura): conectar, cancelar, `SET TRANSACTION READ ONLY`, plano nos dois bancos, `GENERIC_PLAN` com
parâmetros no PostgreSQL 16+, LOB parcial e tempo de subida. Resultado em
[`banco-spike.md`](../reports/banco-spike.md). Se o driver gerenciado da Oracle não conectar no
ambiente da empresa, a fase para e volta para discussão.

### E1 — Servidor de dados e protocolo
- Métodos: `initialize`, `connection/test|unlock|forget`, `session/open|close`,
  `catalog/schemas|objects|table|ddl|dependencies|search`, `table/page|count`, `query/execute|fetch`,
  `value/read`, `transaction/commit|rollback|status` e `plan/explain`. Cancelar é o `$/cancelRequest`
  do JSON-RPC, que cancela o comando no banco; não há `query/cancel` à parte.
- Erros esperados (senha, SQL inválido, escrita recusada) voltam dentro da resposta, com tipo e código
  (`DataReply`); erro JSON-RPC fica para falha de protocolo.
- O console tem um cursor aberto por conexão: rodar outra instrução fecha o anterior.
- Três sessões por conexão, como no OraView: console (com a transação), catálogo e dados. Uma lentidão
  na tabela não trava o explorer.
- Limites: página de 100 a 5.000 linhas, teto de cerca de 8 MB por página, LOB e XML com só o começo
  (1.000 caracteres ou 64 bytes) e o valor inteiro por pedido.
- Política de acesso por conexão: somente leitura (recusa escrita), confirmar escrita e livre.
- Senhas no cofre do sistema (ADR-0023). Os perfis em JSON, sem segredo, são guardados pela App e
  entram na E2, junto do painel que os edita.

### E2 — Painel só leitura
- Visão **Banco de dados** na barra lateral, alternando com o Explorer: conexões com cor e banco,
  nova conexão (colar connection string preenche os campos), importar perfis do OraView e árvore
  schema → tipo → objeto, com os tipos que o banco tem.
- Aba de tabela no workspace (ADR-0022): grade paginada, filtros por tipo de coluna, ordenação,
  contar linhas, chave estrangeira como link, painel de valor e as abas Colunas, Índices, Relações e
  DDL. Fonte de PL/SQL e de funções do PostgreSQL só para leitura.

Como ficou na entrega:
- A visão alterna com o Explorer no mesmo painel da esquerda (`Mod+7`). Conexões em
  `connections.json` no diretório de dados do usuário, sem senha. A senha é pedida ao conectar e vai
  ao servidor por `connection/unlock`; "lembrar" grava no cofre do sistema.
- Colar uma connection string preenche o diálogo: ADO.NET do Npgsql e do Oracle, URL `postgres://`,
  JDBC e EZConnect (`ConnectionStrings` no Core). Importar do OraView lê só o `connections.json` dele;
  vermelho com leitura e escrita vira "confirmar escrita", como lá.
- A grade é desenhada à mão (`ResultGrid`), sem reflection, e serve também ao console da E3. As setas
  movem a célula dentro dela; os atalhos vêm do keymap.
- Os atalhos ficam nos contextos `databaseFocus`, `tableFocus`, `tableFilterFocus` e `databaseGrid`:
  - `Enter` abre o item e `F5` recarrega a árvore ou a tabela;
  - `Mod+F` filtra;
  - `Mod+B` ou `F12` segue a chave estrangeira; `Mod+clique` faz o mesmo na célula;
  - `Mod+C` copia o valor;
  - `Alt+PageUp` e `Alt+PageDown` trocam de página.

Ajustes de 2026-12-23, a pedido do autor:

- **Avisos flutuantes.** Erros e avisos do painel saem num toast no canto da área do editor
  (`Features/Toasts`), nunca no meio da árvore. Aviso some em 6 segundos e erro em 12; com o ponteiro em
  cima, fica. Um grupo ou conexão que falhou ao listar continua fechado, e abrir de novo tenta outra vez.
- **Estados da aba de tabela.** Cada seção mostra que está carregando (desde a leitura da estrutura), que
  está vazia (com "Limpar filtros" quando há filtro) ou o erro com "Tentar de novo". Ao trocar de página,
  a atual fica na tela com uma barra de progresso em cima.

### E3 — Console SQL
- Consoles `.sql` por conexão no diretório de dados do usuário, no editor de texto existente.
- Executar a instrução do cursor ou a seleção, o script inteiro e cancelar. Resultados na aba
  **Resultados** do painel inferior, com linhas afetadas e mensagens (`DBMS_OUTPUT`).
- Commit e rollback, transação pendente na barra de status e pergunta ao fechar com transação aberta.
- Completar tabelas, colunas, `alias.`, `schema.` e a condição de `JOIN` pelas chaves estrangeiras.
- Plano: árvore com custo, linhas e pontos de atenção.

Como ficou na entrega:
- O console é o arquivo `consoles/{perfil}/{nome}.sql` no diretório de dados do usuário, aberto no
  editor de sempre. O perfil vem da pasta, então qualquer `.sql` dali é console daquela conexão.
  Executar salva o arquivo antes. Fechar o console também salva, sem perguntar.
- Atalhos no contexto `editorFocus`, valendo só quando o arquivo ativo é um console:

  | Atalho | Ação |
  |---|---|
  | `Mod+Enter` | executa a seleção, ou a instrução do cursor |
  | `Mod+Shift+Enter` | executa o script, parando na primeira instrução que falhar |
  | `Mod+E` | mostra o plano |
  | `Mod+F2` | cancela a execução (`Esc` na grade de resultados) |

  O completar continua no `Ctrl+Space` e ao digitar.
- **Resultados** é a terceira visão do painel de baixo, ao lado de Problemas, Terminal e Testes (`Mod+9`; o `Mod+8` é dos Testes).
  Mostra uma faixa com cada instrução da execução e, para a selecionada:
  - a grade ou as linhas alteradas;
  - as mensagens e o tempo;
  - "Mais linhas" para buscar a próxima página.
- **Transação:**
  - "Transação aberta" aparece no painel e na barra de status.
  - Confirmar e Desfazer estão no painel e no menu.
  - Fechar o console, desconectar, fechar a solução ou sair com transação aberta pergunta
    Confirmar, Desfazer ou Cancelar.
  - Conexão "confirmar escrita" mostra a instrução e pede confirmação antes de executar.
- **Completar** (portado do OraView):
  - lê o catálogo só com a conexão já aberta, sem pedir senha enquanto digita;
  - guarda o catálogo e o relê depois de uma escrita;
  - nomes sem aspas seguem a caixa do banco (maiúsculas no Oracle, minúsculas no PostgreSQL) e a inserção
    segue a caixa digitada.
- **Plano:** uma aba por conexão, trocada a cada plano. Mostra a árvore achatada com custo e linhas, os
  pontos de atenção do servidor e o detalhe inteiro do passo escolhido.
- **Extensões do editor** (área do Samuel, pequenas e isoladas):
  - `IDocumentCompletion`, para completar arquivos fora do C#;
  - `BeforeClose`, para o console resolver a transação antes de fechar.

### E4 — O Claude conhece o banco
Ferramentas MCP `db_connections`, `db_find_objects`, `db_describe_table`, `db_query` e `db_explain`,
limitadas pelo que cada conexão permite (ADR-0024). Consultas rodam em transação somente leitura,
com teto de linhas e valores cortados.

Como ficou na entrega:
- As ferramentas ficam na App (`Features/Database/Agent`), registradas como `IMcpTool` ao lado das de
  código. Elas usam só as conexões **já abertas** no painel: nenhuma ferramenta conecta nem pede
  senha. Conexão fechada responde pedindo ao usuário para conectar.
- Conexão com "Nada" não aparece em `db_connections` e responde como inexistente nas outras.
  Host, usuário, senha e connection string nunca entram no texto devolvido.
- `db_describe_table` aceita `tabela` ou `schema.tabela`. Se o nome digitado não existir, tenta como
  o banco guarda (maiúsculo no Oracle, minúsculo no PostgreSQL).
- `db_query` passa pela ferramenta de aprovação: o cartão "Consultar {conexão}?" mostra o SQL exato.
  "Permitir sempre nesta conversa" vale para as próximas consultas à **mesma conexão**. Conexão só de
  estrutura ou fechada é recusada sem cartão, e a ferramenta confere de novo ao rodar.
- No servidor, `query/inspect` roda na sessão de dados (nunca na do console, que guarda a transação
  do usuário):
  - aceita uma instrução só, classificada como leitura;
  - abre transação, `SET TRANSACTION READ ONLY`, lê até 50 linhas e sempre faz rollback;
  - não guarda os valores inteiros.
  
  O que o classificador deixa passar e escreve (uma função que faz `UPDATE`) é barrado pela
  transação somente leitura e volta como `WriteRefused`.
- Cada valor vai ao Claude com até 200 caracteres, numa linha, com `NULL` explícito.
- A caixa de mensagem mostra uma etiqueta com a conexão da aba ativa (console, tabela ou plano),
  removível como a de arquivo. Com ela, a mensagem leva o nome da conexão para o Claude usar nas
  ferramentas.
- As instruções do Claude na IDE pedem para usar as ferramentas `db_*` em vez de clientes de linha
  de comando e para nunca pedir senha ou connection string.

### E5 — Ponte com o C#
- Connection strings dos `appsettings*.json` dos projetos viram sugestão de conexão; a senha vai
  para o cofre.
- No SQL dentro de uma string do C#, "Abrir tabela" e "Ver plano", com `@p` e `:p` tratados.
- `samples/DataSolution`, isolada, para os testes.

Como ficou na entrega:
- **Connection strings da solução.**
  - Ao abrir a solução, a App procura `appsettings*.json` sob a raiz, fora de `bin`, `obj`, pastas
    ocultas e `node_modules`. Lê só a seção `ConnectionStrings` (JSON com comentário e vírgula
    sobrando é aceito).
  - Só entram as que o parser reconhece como Oracle ou PostgreSQL e que têm host e banco, então
    `localhost:6379` fica de fora.
  - No painel, a seção "Na solução" lista as que ainda não viraram conexão. "Criar conexão" abre o
    diálogo preenchido com o nome da chave.
  - A senha vai ao cofre ao salvar, como na conexão nova. O texto com senha fica só em memória
    enquanto a solução está aberta.
- **SQL em string do C#.**
  - `CodeSql` (Core) acha o literal sob o cursor sem o Roslyn: string comum, verbatim, raw e
    interpolada (`$`, `$$`). Pula comentários e caracteres, e cada buraco `{…}` vira `@p1`, `@p2`….
  - Concatenação (`"a" + "b"`) não é juntada.
  - Os parâmetros viram a sintaxe do banco:
    - **PostgreSQL:** `$1`, `$2`…, o mesmo nome com o mesmo número;
    - **Oracle:** `:nome`.
    
    `::` e `tabela@dblink` ficam como estão.
  - O plano do PostgreSQL com parâmetros usa `PREPARE` com plano genérico, que já existia (E1), e
    por isso não depende do `GENERIC_PLAN` do 16+.
- **Comandos.**
  - `database.openTableInCode` e `database.explainInCode` ficam no menu **Banco de dados**.
    `Mod+Alt+E` no editor C# vê o plano (o `Mod+E` ali é Arquivos recentes, da Fase 1D).
  - No menu de ações rápidas (Alt+Enter), "Abrir a tabela do SQL" e "Ver o plano do SQL" aparecem
    depois das ações do Roslyn quando o cursor está numa string com SQL. O editor não tem menu de
    botão direito; o Alt+Enter faz esse papel, como no Rider.
  - A conexão vem das abertas, ou de todas se nenhuma estiver aberta. Com mais de uma, a IDE
    pergunta. Conecta se precisar, e pode pedir a senha, porque foi a pessoa que pediu.
  - "Abrir tabela" usa a primeira tabela depois de `FROM`, `JOIN`, `UPDATE` ou `INTO`, no schema
    escrito ou no padrão da conexão. View e afins são reconhecidas pelo catálogo.
- **Extensão no editor (área do Samuel).** `EditorWorkspaceViewModel.QuickCommands` deixa outra
  feature somar comandos ao menu de ações rápidas (`QuickActionsMenu.Commands`).
- **Amostra.** `samples/DataSolution` (Dapper 2.1.100, Npgsql) traz consultas nas tabelas `customer`
  e `orders` do schema dos testes de integração, e connection strings de exemplo com senha de
  desenvolvimento.

## Comandos e atalhos

Toda ação é um comando (ADR-0009), no menu **Banco de dados**. Atalhos de partida, no contexto do
console: Mod+Enter executa, Mod+Shift+Enter executa o script, Mod+E mostra o plano, Mod+F2 cancela.

## Fora de escopo

Editar dados na grade, exportar, compilar ou editar PL/SQL e funções, SQL Server, MySQL e SQLite (a
abstração prevê, mas ficam para depois), túnel SSH, diagrama ER, ferramentas de performance além do
plano e compartilhar perfis.

## Verificação

- Format, build, unit e integração por entrega; publish AOT da App sem warnings de trim/AOT; build
  `win-x64` do código específico de Windows.
- Integração contra PostgreSQL em container (pulada sem Docker) e contra Oracle só com
  `CSHARP_EDITOR_ORACLE_TESTS` apontando uma conexão, sempre em somente leitura.
- Capturas headless de cada tela e uso real em JIT contra PostgreSQL local e o Oracle da empresa.
