# Relatório — Fase 1D (Atalhos e barra lateral)

Spec: [`07-fase-1d-atalhos.md`](../specs/07-fase-1d-atalhos.md).

## Resultado

Atalhos configuráveis de ponta a ponta e barra lateral reordenável:

- `keymap.json` do usuário por cima de um preset, com recarga ao salvar;
- presets Rider, VS Code e Visual Studio, com variante de macOS;
- importação de keymaps do VS Code, Rider/IntelliJ e Visual Studio, com relatório antes de aplicar;
- editor de atalhos nas configurações, com busca pela tecla e conflitos;
- command palette, Search Everywhere com Shift duplo e arquivos recentes;
- ícones da barra lateral arrastáveis, com a ordem salva.

Fechamento: 1352 testes (1266 unitários e 79 de integração passando, 7 de integração pulados), zero
warnings, publish NativeAOT sem warnings de trim/AOT. Nenhum pacote novo e nenhum ADR novo: tudo
cabe no ADR-0009.

Etapas: [E1](#e1--keymap-do-usuário) · [E2](#e2--presets) · [E3](#e3--importar-keymap) ·
[E4](#e4--editor-de-atalhos) · [E5](#e5--command-palette-search-everywhere-e-arquivos-recentes) ·
[E6](#e6--barra-lateral-reordenável) · [critérios](#critérios-de-aceite) ·
[recomendações](#recomendações-para-as-próximas-fases)

## E1 — Keymap do usuário

- **Arquivo:** `keymap.json` no diretório de dados do usuário, em formato próprio (ADR-0009, não o do
  VS Code): `preset`, `add` (tecla, comando, contexto) e `remove` (por comando; com `key`, só aquele
  atalho; com `when`, só naquele contexto). Aceita comentários e vírgula sobrando, porque é editado à
  mão.
- **Composição:** preset, menos as remoções, mais os acréscimos. Os atalhos do usuário vêm à frente,
  para serem os mostrados no menu e nas dicas. Tecla inválida, comando desconhecido e remoção que não
  acha nada são ignorados e listados; o resto do keymap continua valendo. JSON quebrado deixa só o
  preset, com aviso. Só existe o preset `rider` nesta etapa; nome desconhecido cai nele, com aviso.
- **Recarga:** o arquivo é vigiado e o keymap é recomposto fora da thread de UI 300 ms depois da
  última mudança. Menu, dicas da barra lateral e do painel Testes e o roteador de teclas passam a usar
  o keymap novo na hora. Os atalhos ignorados aparecem no aviso do editor (e na tela inicial, sem
  solução aberta) e, com detalhe, no log.
- **Comando `keymap.openUserFile`** ("Abrir keymap do usuário", no menu do app no macOS e em Arquivo
  nos demais): abre o `keymap.json` no editor, criando-o com um modelo comentado quando não existe.
  Precisa de solução aberta, porque o editor só aparece com uma.

Testes: composição (acrescentar, remover por comando, por tecla e por contexto; entradas inválidas),
arquivo ausente, JSON quebrado, preset desconhecido, recarga ao salvar, modelo criado uma vez só e o
fluxo no shell (abrir pelo comando, salvar, dicas e aviso atualizados).

Smoke no binário AOT com um `keymap.json` de rascunho: comentário e vírgula sobrando aceitos, comando
inexistente ignorado com aviso no log, remoção aplicada; salvar o arquivo com o app aberto recompôs
o keymap em menos de um segundo. Suíte completa: 926 testes; AOT sem warnings de IL.

## E2 — Presets

- **Arquivos:** `common.json` (igual em todos: Enter e Esc por contexto, salvar, desfazer, área de
  transferência, terminal e Claude) mais um arquivo por preset: `rider.json` (o keymap padrão de
  antes, sem nenhuma tecla mudada), `vscode.json` e `visualstudio.json`. Os atalhos do preset vêm à
  frente dos comuns.
- **Variante de macOS:** cada atalho pode ter `mac` ao lado de `key`. Sem tecla para o sistema, o
  atalho não existe nele (ex.: sair no VS Code só tem atalho no macOS). O Visual Studio não tem versão
  para Mac, e lá `Mod` vira `Cmd`. O mesmo campo vale no `keymap.json` do usuário.
- **Fonte das teclas:** só entrou atalho confirmado na documentação oficial, lida em 2026-12-22:
  - VS Code: `code.visualstudio.com/docs/reference/default-keybindings`. A página não lista testes,
    renomear e apagar no explorer, novo e dividir terminal, nem abrir pasta; esses ficaram sem atalho.
  - Visual Studio (perfil Geral): `learn.microsoft.com/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio`.
    Sem atalho confirmado: abrir pasta, configurações, terminal, renomear no Solution Explorer,
    executar falhados e selecionados.
- **Tecla nova:** `\` (`Backslash`), para o `Ctrl+\, E` da Lista de Erros do Visual Studio.
- **Escolher:** seção **Atalhos** nas configurações, com o preset e o caminho do `keymap.json`. A
  escolha grava só o campo `preset` do arquivo, editando o texto para não perder comentários, e vale na
  hora. O seletor relê o preset ao abrir, porque o arquivo pode ter mudado à mão.
- **Conflitos:** atalho do usuário com a mesma tecla e o mesmo contexto de outro comando do preset
  continua valendo (o do usuário vem antes) e aparece no aviso como conflito. O aviso do keymap passou
  a dizer "aviso(s)", porque não lista só atalhos ignorados.

Testes: cada preset nos dois sistemas (tecla válida, só comandos existentes, sem tecla repetida no
mesmo contexto), teclas documentadas inclusive acordes e variante de macOS, `Ctrl+C` no terminal
continua do terminal, conflito avisado, edição do preset no texto e troca pelas configurações que
sobrevive a reabrir.

Smoke no binário AOT: `keymap.json` com preset `vscode` carregou 46 atalhos; trocado para
`visualstudio` com o app aberto, recompôs com 50, sem problemas. A seção Atalhos não foi vista na
tela (a ferramenta de clique não alcança a IDE). Suíte completa: 938 testes; AOT sem warnings de IL.

## E3 — Importar keymap

- **Comando `keymap.import` ("Importar keymap…")**, no menu ao lado de "Abrir keymap do usuário". Não
  precisa de solução aberta.
  1. Lista as IDEs encontradas, só para leitura: o `keybindings.json` do VS Code e os produtos da
     JetBrains com `keymaps/*.xml` (`~/Library/Application Support`, `%APPDATA%` ou `~/.config`).
     Também aceita escolher um arquivo.
  2. Mostra o relatório: conflitos, mapeados, não mapeados, ignorados e reservados pelo sistema.
  3. Só grava se você aplicar. O `keymap.json` anterior vai para `keymap.json.bak`, e o novo traz o
     preset de partida e só as diferenças dele. Cancelar não muda nada.
- **Formatos** (`Features/Commands/Import`; só o .NET, sem pacote novo):
  - **VS Code:** JSON com comentários e vírgula sobrando, acordes e remoções `-comando`. O `when` só
    é mapeado quando é uma expressão com `&&` que cita um foco que temos (`editorTextFocus`,
    `terminalFocus`, `filesExplorerFocus`…). Com `||`, parênteses ou sem foco conhecido, vai para
    "não mapeados".
  - **Rider/IntelliJ:** keymap `.xml` (os outros `.xml` da mesma pasta servem de pais), `.zip` do
    Export Settings (`keymaps/*.xml` e o keymap ativo de `options/keymap.xml`) ou a pasta do produto.
    A cadeia de pais é seguida até um keymap embutido. O embutido define o preset (`VSCode*` → VS
    Code, `Visual Studio*` → Visual Studio, os demais → Rider) e o sistema (`Mac OS X`, `OSX`,
    `macOS` ou uso de `meta`). Cada `<action>` substitui todos os atalhos do comando, e `<action>`
    vazia deixa o comando sem atalho. Atalhos de mouse e gestos são ignorados.
  - **Visual Studio:** `.vssettings` (`Shortcut`/`RemoveShortcut`, acordes `Ctrl+K, Ctrl+D`, nomes
    como `Bkspce` e `PgUp`). Escopos `Global`, `Text Editor` e `Solution Explorer`; os outros vão
    para "não mapeados".
- **Tabelas de ações:** só ids conferidos na fonte, em 2026-12-22:
  - VS Code: a página de atalhos padrão;
  - Rider: o `$default.xml` do intellij-community;
  - Visual Studio: a página do learn.microsoft.com.

  Ficaram de fora, por não ter id confirmado ou por ter sentido diferente aqui: `Rerun`, `Stop` e
  `RunClass` do IntelliJ (são da configuração de execução, não dos testes); testes, terminal novo e
  dividido e abrir pasta do VS Code; `Tools.Options` e `View.Terminal` do Visual Studio. Command
  palette, Quick Open e Search Everywhere entram quando os comandos existirem (E5).
- **Sem contexto na origem:** vale o contexto do comando no preset; por exemplo, comentar continua
  só no editor.
- **Ctrl → Cmd:** keymap de Windows/Linux importado no macOS mostra a opção já marcada, e o relatório
  muda na hora ao alternar. No macOS, `Cmd+Q` (exceto para sair), `Cmd+H`, `Cmd+Tab`, `Cmd+Space` e
  `Ctrl+←/→` nunca são aplicados.
- **XML:** lido sem DTD. Do `.zip` só se leem as entradas de keymap, até 4 MB cada.

Testes: fixtures em `tests/…/Commands/Import/Fixtures`:
- `keybindings.json` de Windows;
- `.xml` do Rider com pai do usuário e o `.zip` de Export Settings com três keymaps e o ativo;
- `.vssettings`.

Cobrem o resultado esperado de cada formato, a conversão Ctrl → Cmd e os reservados, o preset pelo
pai embutido, arquivo inválido, a detecção das IDEs, a gravação com `.bak` e o comando de ponta a
ponta (aplicar e cancelar). Suíte completa: 956 testes; AOT sem warnings de IL. As duas janelas
(origem e relatório) não foram vistas na tela.

## E4 — Editor de atalhos

- **Seção Atalhos:** abaixo do preset fica a lista de todos os comandos registrados, cada um com
  título, atalhos efetivos e contexto ("⌘S · Editor"). O id aparece no tooltip e no detalhe. Um `•`
  marca comando alterado por você, e um `⚠`, comando em conflito.
- **Busca:** por texto (título, id ou tecla escrita) e pela tecla pressionada, no campo "Buscar pela
  tecla", que mostra os comandos cujo atalho começa por ela. Há também o filtro "Só conflitos".
- **Detalhe do comando:** cada atalho aparece com a origem (preset, seu ou removido) e o conflito,
  quando há.
  - **Remover:** tira o atalho. Se era seu, sai do `add`; se era do preset, entra no `remove`.
  - **Restaurar:** volta um atalho do preset que você tinha removido, inclusive por um `remove` sem
    tecla; os outros continuam removidos.
  - **Acrescentar:** grava uma tecla, ou duas com "Acorde", e você escolhe o contexto. O padrão é o
    contexto do comando no preset.
  - **Restaurar o preset:** apaga todas as suas sobrescritas do comando.
- **Conflito ao acrescentar:** mesma tecla num contexto que vale junto (igual, ou um deles global),
  ou uma tecla que é começo do acorde da outra. Aparece "Manter os dois (vale o de contexto mais
  específico)", "Substituir" (tira a tecla do outro comando, do jeito certo para a origem dela) e
  "Cancelar", que não grava nada.
- **Conflito na lista:** mesma tecla no mesmo contexto, ou começo de acorde em contextos que valem
  juntos. Global contra contexto específico não conta (o específico vence por regra), senão `Mod+C`
  copiar e `Mod+C` do terminal apareceriam como conflito. Novo teste: nenhum dos três presets tem
  conflito, nos dois sistemas.
- **Gravação:** vai para as sobrescritas (E1) e vale na hora. O `keymap.json` é regravado com um
  atalho por linha: os comentários do topo ficam, os de dentro das listas se perdem (combinado no
  plano). As teclas são escritas com `Mod`, para o arquivo servir nos dois sistemas.
- **Corrigido junto:** as strings saíam com `+` escapado (`Mod\u002BK`), inclusive no `keymap.json`
  importado da E3. Agora só aspas, barra invertida e controle são escapados, e lista vazia sai `[]`.
- **Gravador de tecla** (`ShortcutRecorder`): usa `KeyDown` só para capturar a tecla (Tab e Esc
  inclusive) e não roda nenhuma ação. Entrou na lista de exceções do teste de arquitetura do
  ADR-0009, com a justificativa, como o `TerminalView`. O roteador de atalhos fica só na janela
  principal, então nada dispara enquanto se grava.

Testes: listagem, busca por texto e por tecla, acorde que persiste ao reabrir, conflito (cancelar,
manter os dois e substituir), remover/restaurar/restaurar preset, restaurar com `remove` sem tecla,
cabeçalho preservado, conflitos de acorde e de contexto, ida e volta da tecla no texto do keymap e o
escape das strings. Suíte completa: 981 testes. Uma rodada teve `ErrorUnderlineFlowTests` (debounce)
falhando sob carga; passou isolado cinco vezes e na rodada seguinte. Entra na lista de testes
instáveis com os da 1B. AOT sem warnings de IL, e o bundle sobe com o keymap carregado.

Não visto na tela: a seção nova e o gravador. Ponto a conferir no macOS: teclas que também são
atalho do menu nativo (ex.: `Cmd+W`, `Cmd+,`) podem ser consumidas pelo menu antes de chegar ao
gravador.

## E5 — Command palette, Search Everywhere e arquivos recentes

- **Janela flutuante única** (`Features/Search/QuickPickView`), no topo do workbench. As teclas vêm
  do keymap no contexto novo `quickPick`, em `common.json` e editáveis no editor de atalhos: ↑/↓
  navegam, Enter abre, Esc fecha, Tab/Shift+Tab trocam de aba. O clique abre o item, e perder o foco
  fecha a janela.
- **Command palette** (`commands.palette`, "Mostrar todas as ações…"):
  - Busca aproximada pelo título (`FuzzyMatch`): letras em ordem, com bônus para início, começo de
    palavra e letras seguidas. O id também casa, com peso menor.
  - Mostra o atalho efetivo. Ação indisponível aparece apagada e não executa.
  - Os 10 últimos comandos usados ficam no topo com a busca vazia e ganham bônus com busca.
  - Comandos internos da busca e os que só funcionam com parâmetro (selecionar terminal, marcador de
    teste…) não aparecem.
- **Search Everywhere** (`search.everywhere`; também `search.files` e `search.symbols`, que abrem já
  na aba, para o `Ctrl+P` e o `Ctrl+T` do VS Code):
  - **Arquivos:** a raiz da solução que o explorer mostra, mais as pastas de projeto fora dela, sem
    as pastas que o explorer ignora. Índice montado fora da UI thread ao abrir, com limite de 50 mil.
  - **Símbolos:** `workspace/symbol` pelo cliente LSP que já existia. A cada tecla o pedido anterior é
    cancelado (debounce de 150 ms), e resultado de geração velha é descartado.
  - **Tudo:** arquivos, símbolos e ações, até 15 de cada.
- **Shift duplo:**
  - O `KeyboardRouter` também ouve o `KeyUp` e usa o `DoubleShiftDetector`: dois toques de Shift
    sozinho, sem outra tecla no meio, com até 400 ms entre eles.
  - Vira a tecla especial `DoubleShift` do keymap (mostrada `⇧⇧`): pode ser removida ou trocada,
    mas não gravada pelo gravador do editor, que ignora modificador sozinho.
  - Não dispara no terminal.
  - O roteador deixou de resolver teclas que são só modificador.
- **Arquivos recentes** (`files.recent`): os últimos 50 por solução, com o arquivo atual por último,
  na mesma janela e com busca. Fica em `search-history.json` junto com os comandos recentes, e é
  gravado a cada troca de aba ativa.
- **Atalhos:**

  | Preset | Palette | Search Everywhere | Recentes |
  | --- | --- | --- | --- |
  | Rider | `Mod+Shift+P` | `DoubleShift` | `Mod+E` |
  | VS Code | `Ctrl+Shift+P`/`⇧⌘P` | `Ctrl+P`/`⌘P` (Arquivos) e `Ctrl+T`/`⌘T` (Símbolos) | — |
  | Visual Studio | `Ctrl+Q` (no Mac `⇧⌘P`, porque `⌘Q` é sair) | `Ctrl+,` | — |

  Novo menu **Navegar** com os cinco comandos. Os importadores ganharam `showCommands`, `quickOpen`,
  `showAllSymbols` (VS Code), `GotoAction`, `SearchEverywhere`, `RecentFiles` (IntelliJ) e
  `Edit.GoToAll`, `Window.QuickLaunch` (Visual Studio).

Testes: busca aproximada, Shift duplo (vale, espaçado demais, outra tecla no meio), palette (atalho,
indisponível, recentes no topo, não executa indisponível), arquivos sem pastas ignoradas, símbolos
com cancelamento do pedido anterior e abertura na posição, aba Tudo e troca de aba, recentes por
solução com o atual por último, e `DoubleShift` no texto do keymap. A fixture do VS Code trocou
`showAllSymbols` (agora mapeado) por `gotoLine` como ação sem equivalente.

Suíte completa: 997 testes. Uma rodada teve `FileWatchingTests` (integração, servidor real) com
timeout; passou na seguinte e entra na lista de instáveis. AOT sem warnings de IL; o bundle sobe com a
SampleSolution e 73 atalhos. A janela não foi vista na tela.

## E6 — Barra lateral reordenável

- **Ordem** (`SideBarOrder`): ids de comando dos grupos de cima e de baixo, salvos em `layout.json`
  (`sideBarTop` e `sideBarBottom`). A ordem padrão grava `null`, para uma ferramenta nova cair no lugar
  padrão dela. Ao abrir, id desconhecido ou repetido é descartado e a ferramenta que falta entra no
  fim do grupo padrão.
- **Arrastar** (`SideBarDragController`, na view): depois de 5 px o clique vira arrasto. O ponteiro
  passa para a barra, então o botão não dispara. Uma linha na cor de destaque mostra a fenda. O grupo
  é escolhido pela metade do vão entre os dois, e grupo vazio aceita ícone. O ícone arrastado fica
  apagado.
- **Esc cancela pelo keymap:** durante o arrasto a barra recebe o foco no contexto novo `sideBar`, e
  `Esc` executa `view.sideBar.cancelDrag`, que só fica disponível nesse momento. Não há `KeyDown` em
  controle. O foco volta para onde estava ao soltar ou cancelar.
- **Restaurar ordem padrão:** menu de contexto da barra, pelo comando
  `view.sideBar.resetOrder`, que também aparece na palette.
- **Ferramentas do módulo de banco:** chegaram da `main` durante a etapa (Banco em cima, depois do
  Explorer; Resultados embaixo, antes do Claude) e entraram na ordem padrão.
  - Os ícones delas só existem quando o servidor de dados existe, mas a ordem salva guarda todas.
  - A fenda que a view calcula conta só os ícones visíveis. O view model converte para a posição na
    ordem completa: soltar no fim fica depois do último ícone visível.

Testes: ordem padrão, correção da ordem salva, mover dentro do grupo (subindo e descendo), entre
grupos e para grupo vazio, id desconhecido, soltar e gravar, soltar sem arrasto e depois do `Esc`,
soltar no fim com ferramenta sem ícone, restaurar o padrão e ida e volta pelo `layout.json`. O arrasto
em si (ponteiro e indicador) não tem teste automático nem foi visto na tela.

## Critérios de aceite

Legenda: **auto** = coberto por teste automatizado; **smoke** = conferido no binário AOT sem olhar a
tela (log e arquivos); **pendente** = falta conferir na tela.

| Critério | Situação |
| --- | --- |
| format, build e test verdes, zero warnings | auto (1352 testes no fechamento) |
| Publish NativeAOT sem warnings de trim/AOT | auto (sem `IL*`) + smoke (o pacote `.app` sobe com 73 atalhos e nenhum problema no keymap) |
| Trocar para o preset VS Code muda os atalhos na hora (menu, tooltips e roteador) e sobrevive a reabrir | auto + smoke (troca com o app aberto recompôs o keymap) + **pendente** (seção Atalhos na tela) |
| Importar `keybindings.json`, keymap do Rider e `.vssettings` reais mostra o relatório; aplicar funciona e cancelar não muda nada | auto (fixtures dos três formatos, comando de ponta a ponta) + **pendente** (arquivos reais do autor e as duas janelas na tela) |
| O editor de atalhos acha o comando pela tecla e aponta conflito ao gravar tecla já usada no mesmo contexto | auto + **pendente** (na tela) |
| `Mod+Shift+P` executa qualquer comando pelo título; Shift duplo acha arquivo, classe e ação sem travar a UI | auto (palette, abas, símbolos cancelados a cada tecla) + **pendente** (na tela) |
| Arrastar o Terminal para cima de Problemas muda a ordem, que se mantém ao reabrir | auto (ordem, gravação e ida e volta pelo `layout.json`) + **pendente** (o arrasto com o mouse) |
| Nenhum atalho novo rouba tecla do terminal | auto (`KeymapTerminalTests` e a regra do `Keymap.Resolve`, que no terminal ignora atalho global de tecla de controle do programa; o Shift duplo não dispara no terminal) |

## Divergências em relação à spec

- **Comentários dentro das listas do `keymap.json` se perdem** quando o editor de atalhos regrava o
  arquivo; os do topo ficam. Combinado no plano da E4.
- **Presets só com teclas documentadas.** Comando sem atalho confirmado na documentação oficial
  ficou sem tecla no preset VS Code ou Visual Studio, em vez de uma tecla adivinhada (lista na E2).
- **Visual Studio no macOS:** o produto não existe para Mac, então o preset usa `Mod` = `Cmd`. A
  palette fica em `⇧⌘P`, porque `⌘Q` é sair.
- **Shift duplo** (`DoubleShift`) pode ser removido ou trocado no editor de atalhos, mas não gravado
  pelo gravador, que ignora modificador sozinho.
- **Exceção ao ADR-0009:** o `ShortcutRecorder` usa `KeyDown` só para capturar a tecla. Está na lista
  do teste de arquitetura com a justificativa.
- **Barra lateral com as ferramentas do banco:** o módulo de banco chegou da `main` durante a E6.
  Banco e Resultados entraram na ordem padrão, e a ordem salva guarda as duas mesmo quando os ícones
  não aparecem.

## ADRs da fase

Nenhum novo. A fase segue o ADR-0009 (comandos e keymaps).

## Pacotes adicionados

Nenhum. Os importadores usam só o .NET (`JsonDocument`, `XDocument` sem DTD, `ZipArchive`).

## Pendências

1. **Conferência na tela** de tudo que tem interface: a seção Atalhos e o gravador, as janelas de
   importação, a janela flutuante de busca e o arrasto da barra lateral. A ferramenta de clique não
   alcança a IDE nesta máquina.
2. **Menu nativo do macOS × gravador:** teclas que também são atalho do menu (`Cmd+W`, `Cmd+,`) podem
   ser consumidas pelo menu antes de chegar ao gravador.
3. **Importar arquivos reais** do autor (os testes usam fixtures escritas à mão).
4. **Queda do app em Debug** de 2026-12-21 18:34. Deixada para depois por decisão do autor.
5. **Testes instáveis sob a carga da suíte inteira:** `ErrorUnderlineFlowTests` (debounce),
   `FileWatchingTests` (integração, timeout), os dois do `ClaudeSessionTests` e a recarga do explorer.
   Todos passaram isolados e na rodada seguinte.
6. **Windows e Linux:** nada rodado fora do macOS arm64. As variantes de tecla por sistema têm teste,
   mas o roteador e o Shift duplo não foram vistos lá.

## Recomendações para as próximas fases

1. **Fase 1E (executar e depurar):** registrar os comandos novos com id estável desde o começo e pôr
   as teclas nos três presets e nas tabelas dos importadores, com os ids de ação conferidos na fonte de
   cada IDE como na E3.
2. **Corrigir os testes instáveis** antes de a suíte crescer de novo: a suíte passou de 997 para 1352
   testes com o módulo de banco.
3. **Uma rodada de conferência na tela** com o autor ao fim da 1E, cobrindo as pendências acima.
