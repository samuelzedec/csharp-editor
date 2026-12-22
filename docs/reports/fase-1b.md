# Relatório — Fase 1B (Testes estilo Rider)

## Resultado

Testes estilo Rider entregues para xUnit v3 (MTP) e para xUnit v2, NUnit e MSTest (VSTest):

- projeto `Csharp.Editor.Testing`, sem UI, com clientes próprios dos dois protocolos (ADR-0017);
- painel **Testes** com árvore, filtros, detalhe e stack trace clicável;
- ícones na margem do editor, reconhecidos pelo code lens do Roslyn antes do build;
- comandos com id estável e atalhos no keymap.

Fechamento: 913 testes (unitários e integração), zero warnings, publish NativeAOT sem warnings de
trim/AOT. Nenhum pacote novo na IDE.

Etapas: [E0](#e0--suíte-confiável) · [E1](#e1--spike-do-runner) ·
[E2](#e2--descoberta-e-execução-sem-ui) · [E3](#e3--painel-testes) ·
[E4](#e4--margem-do-editor) · [E5](#e5--comandos-e-atalhos) · [critérios](#critérios-de-aceite) ·
[recomendações](#recomendações-para-as-próximas-fases)

## E0 — Suíte confiável

- **`MarkdownPreviewTests`:** o construtor da pré-visualização convertia o texto duas vezes. A
  mudança de modo já começava a conversão, e o construtor chamava outra. O teste
  `Open_ShouldRenderOnce` reproduzia na primeira tentativa. Corrigido sem mudar tempo limite.
- **`FileWatchingTests`:** não era instabilidade sob carga, era bug do produto. O Roslyn calcula os
  diagnostics do workspace, segura o request até a próxima mudança e só então responde. Sem
  `partialResultToken`, um arquivo criado depois de a solução carregar nunca chegava ao painel. O
  teste só passava quando o arquivo era criado, por acaso, durante o restore. A `main` trouxe os
  resultados parciais pela spec do Claude integrado. Esta fase acrescentou:
  - o refresh que chega no intervalo entre rodadas começa a próxima na hora;
  - o teste passou a criar o arquivo depois do restore e da recarga que vem em seguida.

  Decisão em [ADR-0016](../adr/0016-diagnostics-workspace-resultados-parciais.md).
- **`BuildHost` órfãos:** o servidor saía sozinho depois do `exit`, e os `BuildHost` do MSBuild
  ficavam com o pid 1 como pai. Agora a árvore inteira é encerrada logo depois da resposta ao
  `shutdown`. Na suíte de integração, com 14 sessões e 18 `BuildHost`, sobrou 1. Ele nasceu entre a
  resposta e o encerramento, uma corrida que o .NET não deixa fechar sem grupo de processos.

## E1 — Spike do runner

Protótipos fora do repositório, macOS arm64, SDK 11.0.100. Alvos:
- `Sample.Tests`, com xUnit v3 4.0.4 sobre MTP 2.5.3, mais testes do spike;
- três projetos mínimos com VSTest: xUnit 2.9.3 + `xunit.runner.visualstudio` 4.0.2, NUnit 5.0.0 +
  `NUnit3TestAdapter` 6.4.0, e MSTest 4.5.3;
- todos com `Microsoft.NET.Test.Sdk` 18.13.0;
- cada projeto com testes que passam, falham, são ignorados, um parametrizado e um lento (20 s).

### Microsoft.Testing.Platform — modo servidor

O executável de teste é iniciado com `--server jsonrpc --client-host 127.0.0.1 --client-port N
--no-banner`. Nós escutamos e ele conecta. O transporte é JSON-RPC com cabeçalho `Content-Length`,
o mesmo enquadramento do LSP. O protocolo é documentado no repositório `microsoft/testfx` (versão
1.0.0), e o próprio `roslyn-language-server` 5.13 embute um cliente dele.

| Critério | Resultado |
| --- | --- |
| Descobrir | `testing/discoverTests`: 7 testes em 63 ms. Cada caso de `Theory` vira um nó, com `uid` estável, nome, arquivo e linha |
| Executar | `testing/runTests`: estados `passed`, `failed`, `skipped` e `in-progress`, duração, mensagem do assert, stack trace, motivo do skip |
| Executar um só | `tests: [nó]`: só ele, em 124 ms |
| Cancelar | `$/cancelRequest`: resposta em 18 ms, com o teste lento interrompido |
| Saída | `Console.WriteLine` do teste sai no stdout do processo, não no nó |

O servidor anuncia `experimental_multiRequestSupport: false`, então cada pedido precisa de um
processo novo. O custo é de uns 80 ms para conectar.

### VSTest — `vstest.console` em modo de design

Via `Microsoft.TestPlatform.TranslationLayer` 18.13.0 e o `vstest.console.dll` do SDK.

| Critério | xUnit v2 | NUnit | MSTest |
| --- | --- | --- | --- |
| Descobrir (com arquivo e linha) | 6 em 310 ms | 6 em 294 ms | 6 em 265 ms |
| Casos parametrizados separados | sim | sim | sim |
| Estados, duração, erro, stack | sim | sim | sim |
| Executar um só | sim (193 ms) | — | — |
| Cancelar (`CancelTestRun`) | só no fim do teste em andamento (20 s) | idem | idem |

- `CancelTestRun` não interrompe o teste que já está rodando. `AbortTestRun` encerra o test host e
  é o caminho para o botão de parar.
- **AOT:** o `TranslationLayer` gera 3 IL2026 e warnings de trim e AOT nos assemblies dele
  (IL2104/IL3053). Não pode entrar no processo da App.
- O log do `vstest.console` mostra o protocolo por baixo:
  - mensagens JSON `{"MessageType", "Version", "Payload"}` em TCP de loopback, e o `vstest.console`
    conecta na porta aberta pelo cliente;
  - a versão é negociada com `ProtocolVersion`;
  - `TestDiscovery.Start/Completed`, `TestExecution.StartWithTests`, `StatsChange`, `Completed` e
    `Cancel`.

  O protocolo é aberto (código em `microsoft/vstest`), mas não tem documentação pública como contrato.

### Outros caminhos

- **`textDocument/runTests` do Roslyn** (existe no 5.13): compila com `dotnet build` e roda por MTP
  ou VSTest. Ele não tem pedido só de descoberta e devolve o resultado como texto, com apenas os
  totais estruturados. Não alimenta árvore, ícones na margem nem "executar os que falharam".
- **`dotnet test` + TRX:** `--list-tests` dá só nomes, sem nome completo, arquivo ou linha. O TRX só
  chega no fim, sem progresso. Serve no máximo de último recurso.

### Conclusão

MTP e VSTest atendem os critérios por protocolo próprio, os dois em JSON sobre TCP de loopback e
fora do processo da UI, porque o processo de teste é sempre separado. A escolha e onde o código
fica estão na [ADR-0017](../adr/0017-runner-de-testes.md) (aceita).

## E2 — Descoberta e execução (sem UI)

Projeto novo `Csharp.Editor.Testing` (sem UI, `IsAotCompatible`), com os contratos em
`Core/Testing` (`ITestRunner`, `DiscoveredTest`, `TestCaseResult`, `TestTree`).

- **Projetos de teste:** a lista vem do `dotnet sln list` e cada projeto é classificado pelo
  `dotnet msbuild -getProperty`: `IsTestingPlatformApplication` dá MTP e `IsTestProject` dá VSTest.
  O build é `dotnet build` da solução, com progresso por projeto.
- **MTP:** cliente do modo servidor sobre o nosso `JsonRpcConnection`, um processo por pedido. O
  cancelamento sai como `$/cancelRequest`. Como a resposta pode chegar antes das últimas
  notificações (cada uma tem a sua fila), o cliente espera o aviso de fim (`changes: null`).
- **VSTest:** cliente próprio do modo de design, sem o `TranslationLayer`:
  - o caminho do console vem do MSBuild (`VSTestConsolePath`), porque cada `global.json` pode fixar
    outro SDK;
  - o enquadramento é o do `BinaryWriter.Write(string)`: tamanho em inteiro de 7 bits e depois o
    UTF-8;
  - a versão é negociada (7);
  - o cancelamento usa `TestExecution.Abort`, que derruba o test host. O `Cancel` esperaria o teste
    em andamento, e o teste de 10 s mostrou isso.
- **Nomes:** xUnit v2 e v3 põem o tipo na frente do nome exibido, e o cliente tira. Tipo e método
  vêm de `location.type`/`location.method` (MTP), de `TestCase.ManagedType`/`ManagedMethod` (xUnit e
  MSTest) ou de `NUnit.ClassName`/`MethodName`. Um teste é caso de `Theory` quando o método tem
  parâmetros ou o nome exibido traz argumentos (`Casos(1,1,2)`, `Casos (1,1,2)`).
- **Sessão (`TestSession`):**
  - executa tudo, uma seleção, os que falharam ou um teste;
  - faz uma operação por vez e tem `Cancel()`;
  - cada execução compila e descobre de novo os projetos que vão rodar, para os ids e os `TestCase`
    do VSTest não ficarem velhos;
  - os resultados saem em lote a cada 100 ms, só o último de cada teste;
  - o que não recebeu resultado fica como não executado, e o que estava rodando quando a execução
    foi cancelada fica como cancelado.

Testes de integração contra `samples/TestSolution`, nos quatro projetos:

- 7 testes descobertos, com os 2 casos separados;
- totais do `EXPECTED.md` (20 passam, 4 falham e 4 são ignorados no total);
- executar um teste e executar os que falharam;
- cancelamento em menos de 5 s com o teste de 10 s rodando.

Contra `samples/SampleSolution`: 2 testes descobertos e passando.

Divergências e achados:

- **Links simbólicos:** com `/var` × `/private/var` no macOS, o MSBuild compilava o mesmo projeto
  duas vezes e tirava a referência de projeto do `deps.json`, e os testes não achavam a `Calc.dll`.
  Agora os caminhos são resolvidos antes de chamar o MSBuild.
- **Carga na suíte:** quatro classes compilando a `TestSolution` ao mesmo tempo deixavam instáveis
  os testes sensíveis a tempo (o de 1,5 MB do terminal). Elas agora rodam numa coleção só, com um
  build compartilhado.
- **Corrida no terminal (Fase 1C, corrigida com aprovação):** o teste do PTY "avisar a saída do
  shell" falhava sob carga, por dois motivos:
  - ele assinava `Exited` depois do `StartAsync`, e um `exit 7` rápido disparava antes da
    assinatura. A App assina do mesmo jeito (`TerminalInstanceViewModel`);
  - o fim da leitura do PTY chegava antes de o processo ser recolhido, e o aviso saía sem código.

  Agora quem assina tarde recebe o aviso na hora, e o fim da leitura espera até 2 s pelo código.

- **Teste de desempenho do terminal:** o de 1,5 MB mede o tempo três vezes e fica com o melhor,
  com o mesmo limite de 500 ms. Sob a carga da suíte inteira uma medida isolada passava do limite
  em cerca de 1 rodada a cada 5.

## E3 — Painel Testes

A App passa a referenciar `Csharp.Editor.Testing` e usa a sessão pela interface pública
`ITestSession`, o que deixa os testes do painel com uma sessão falsa.

- **Onde fica:** botão **Testes** na barra lateral (grupo de baixo), item em Exibir e comando
  `view.toggleTests`. Divide o painel de baixo com Problemas e Terminal: abrir um fecha os outros.
  A visibilidade não é salva no layout, porque abrir o painel compila.
- **Quando descobre:** na primeira vez que o painel abre, ou depois de trocar de solução. Abrir uma
  solução sem abrir o painel não compila nada. Executar com o painel fechado abre o painel, e a
  própria execução descobre.
- **Árvore:** lista plana virtualizada com indentação, de projeto até caso. Cada nó mostra:
  - o estado agregado, com prioridade falhou > rodando > cancelado > não rodou > ignorado > passou;
  - a contagem passou/total;
  - a duração somada.

  Os resultados chegam em lote e atualizam as linhas que já estão na lista. A lista só é remontada
  quando a estrutura muda (descoberta, filtro, recolher), e mesmo assim só no trecho que mudou.
- **Busca e filtros:** busca no nome e no nome completo; filtros por estado (Passou, Falhou,
  Ignorado, Não executado) e por trait (`Nome=Valor`, como `Category=Success`). Com filtro ativo a
  árvore expande até os testes encontrados.
- **Detalhe:** estado com a duração, mensagem, stack trace e saída padrão. Linhas
  `at … in /caminho:line N` (e a forma em pt-br) com caminho absoluto viram link e abrem o arquivo
  no editor, pelo comando `tests.openLocation`.
- **Barra:** executar tudo, selecionados (a seleção pode ter várias linhas), os que falharam,
  repetir a última execução e cancelar. São os comandos `tests.runAll`, `tests.runSelected`,
  `tests.runFailed`, `tests.rerunLast` e `tests.cancel`, também no menu **Testes**. Os atalhos
  ficam para a E5.
- **Threads:** as chamadas à sessão saem da UI thread por `Task.Run`, e os eventos dela voltam por
  `IUiDispatcher.Post`.

Testes unitários (32): montagem e agregação da árvore, recolher e expandir, busca, filtros de estado
e de trait, detalhe com stack trace clicável, executar selecionados e repetir, executar os que
falharam, cancelar, erro de descoberta no aviso, progresso do build, fechar a solução, o leitor de
stack trace, a contagem e os comandos no shell.

Smoke com a `SampleSolution` (build de Debug): o painel compilou, descobriu e executou os 2 testes,
com ícones, contagem 2/2, durações e o resumo "2 testes · 2 passaram". O AOT continua sem warnings
de IL, agora com o `Testing` dentro do binário. O binário AOT em si não foi aberto nesta etapa (ver
[o binário AOT](#binário-aot-morto-ao-abrir)).

Limitação do smoke: a ferramenta de clique não alcança o executável de Debug (não é um bundle).
Por isso o painel foi aberto por uma chamada temporária ao comando `tests.runAll`, fora do commit.
O detalhe e os links do stack trace foram verificados só pelos testes unitários.

## E4 — Margem do editor

- **Pista antes do build:** vem do `textDocument/codeLens` do `roslyn-language-server`. Um spike
  contra o servidor real mostrou que ele já marca os testes pela semântica nos três frameworks: uma
  lente `dotnet.test.run` por método de teste e uma por classe, e nada na propriedade `TestContext`
  do MSTest. O cliente fica só com as lentes `dotnet.test.run` sem depurador, comparando pelo comando
  e não pelo título, que vem traduzido. As lentes de referências nunca são resolvidas. O
  `documentSymbol` foi descartado porque não traz atributos e obrigaria a ler `[Fact]` e companhia
  no texto.
- **Marcadores:** pedidos ao abrir uma aba C#, depois de cada edição (com espera de 500 ms) e quando
  o servidor termina de carregar os projetos. A resposta de uma versão velha do documento é
  descartada.
  - Cada marcador fica preso à linha por uma âncora do AvaloniaEdit.
  - Classe é a lente com `class`, `record` ou `struct` antes do nome; método é o resto, da classe
    acima.
- **Ligação com o runner:** um marcador se liga aos testes descobertos pelo método, pela classe
  (nome simples, sem `Externa+` nem aridade genérica) e pelo arquivo. Quando o runner não informa
  o arquivo, usa o namespace do arquivo. O ícone mostra o estado agregado, na cor do resultado, com
  um selo quando passou ou falhou, e atualiza a cada lote de resultados.
- **Menu:** clicar no ícone abre **Executar** (comando `tests.runMarker`) e **Depurar**
  desabilitado, com a dica "Disponível na Fase 1E". Antes da primeira descoberta, executar descobre
  primeiro e só então procura os testes do marcador. Sem nenhum, avisa no painel.
- **Teste do cursor:** comando `tests.runAtCursor`, com atalho `Ctrl+Shift+R` só no editor (o "Run"
  do Rider no macOS; livre no keymap). Roda o método de teste mais próximo acima do cursor e, sem
  método, a classe. Limite: a lente marca só o identificador, então um método comum logo abaixo de
  um teste conta como esse teste.

Testes:

- unitários: montar marcadores, seguir a âncora, ligar aos testes (arquivo, namespace, nome
  simples), estado agregado, executar o marcador antes da descoberta, marcador sem testes, o
  serviço (abrir, editar, descartar versão velha, resultado nos marcadores) e o teste do cursor;
- integração: o code lens contra a `TestSolution` real nos três frameworks.

Smoke com a `SampleSolution` (build de Debug, com abertura do arquivo e "executar todos" por
chamada temporária, fora do commit): os marcadores apareceram antes do build e ficaram verdes com o
selo depois da execução. O menu do clique não foi visto na tela, pelo mesmo limite da E3. AOT sem
warnings de IL.

Achados:

- O enumerador de linhas do `TextDocument` (`document.Lines`) confere a thread de UI global do
  Avalonia, e não a thread dona do documento. Nos testes isso derrubava o processo. O código lê as
  linhas por número.
- Instáveis sob a carga da suíte inteira, fora desta etapa: dois testes do Claude
  (`ClaudeSessionTests`: ordem dos eventos de contexto e retomar a sessão depois de uma queda) e um
  da recarga da árvore do explorer. Cada um falhou uma vez em algumas rodadas.

## E5 — Comandos e atalhos

Os ids já existiam desde a E3 e a E4, todos no menu **Testes**, em **Exibir** ou com atalho. A etapa
pôs os atalhos no keymap padrão, no estilo Rider (`Mod` = `Cmd` no macOS e `Ctrl` nos demais):

| Comando | Atalho | Contexto |
| --- | --- | --- |
| `view.toggleTests` | `Mod+8` | global |
| `tests.runAtCursor` | `Ctrl+Shift+R` | editor |
| `tests.runSelected` | `Ctrl+Shift+R` | árvore do painel (`testsFocus`, novo) |
| `tests.runAll` | `Mod+Alt+R` | global |
| `tests.runFailed` | `Mod+Alt+Shift+R` | global |
| `tests.rerunLast` | `Shift+F10` | global |
| `tests.cancel` | `Mod+F2` | global |

- **Sem roubar teclas do terminal:** o roteador aplica atalho global antes de a tecla chegar ao
  shell, então `Ctrl` com letra (`Ctrl+R`, `Ctrl+U`, `Ctrl+L`) ficou de fora. `Ctrl+Shift+R` só
  vale no editor e no painel.
- **Dicas dos botões** da barra do painel mostram o título do comando e o atalho efetivo, como a
  barra lateral.

Testes: cada comando de testes tem atalho, sem tecla repetida no mesmo contexto; `Ctrl+Shift+R`
resolve conforme o foco e não age no terminal; as dicas trazem o atalho.

## Binário AOT morto ao abrir

Pendência da 1C, resolvida no fim da fase. O binário morria com SIGKILL antes de rodar código. A
suposição anterior, "bloqueio pelo nome por algum agente", estava errada: no shell do autor `log` é
uma função, e `log show` não mostrava nada. Com `/usr/bin/log` a causa aparece:

- o `syspolicyd` do macOS 27 trata um executável solto com nome terminado em `.App` como pacote,
  não consegue registrá-lo para proteção (erro 45) e o encerra por "Gatekeeper rejection";
- um programa C de uma linha roda como `probe` e morre como `Probe.App`; assinar de novo não muda;
- o executável de Debug só escapava no caminho original, provavelmente por uma avaliação antiga.

Correção ([ADR-0019](../adr/0019-pacote-app-no-macos.md)): no macOS o publish monta
`Csharp Editor.app`. O binário AOT abriu a `SampleSolution` dentro do pacote: janela em 438 ms,
projetos em 406 ms e 178 MB com a solução aberta.

Aberto pelo Finder, apareceram mais dois problemas, os dois corrigidos:

- **Queda ao abrir:** os logs iam para `logs/` na pasta de trabalho, que pelo Finder é `/`. Agora,
  quando ela não aceita escrita, vão para `~/Library/Logs/Csharp.Editor`.
- **Solução não carregava:** pelo Finder o `PATH` é mínimo e o `dotnet` não é achado. O app passou a
  adotar o ambiente do shell de login ([ADR-0020](../adr/0020-ambiente-do-shell-de-login.md)). Com
  `PATH` mínimo, sem `TERM` e pasta de trabalho `/`, o binário AOT carregou a `SampleSolution`. O autor
  abriu o pacote pelo Finder e confirmou que funciona.

## Critérios de aceite

Legenda: **auto** = coberto por teste automatizado; **smoke** = visto na tela pelo Claude num build de
Debug; **pendente** = falta conferir na tela.

| Critério | Situação |
| --- | --- |
| format, build e test verdes, zero warnings; os dois testes instáveis da 1C corrigidos | auto (913 testes no fechamento; E0 corrigiu os dois) |
| Publish NativeAOT sem warnings de trim/AOT | auto (sem `IL*`) + smoke (o binário AOT abre a `SampleSolution` dentro do pacote `.app`, ADR-0019) |
| Árvore da `SampleSolution` com casos de `Theory` como filhos e nomes pelo `DisplayName` | auto (integração contra `TestSolution`, unitários da árvore) + smoke |
| Executar tudo mostra passou/falhou/ignorado com duração; UI não trava | auto + smoke (2 testes, durações, resumo) |
| Falha mostra mensagem e stack trace; clicar na linha abre o arquivo na posição | auto + **pendente** (na tela) |
| Ícone na margem executa o teste do método e mostra o último resultado | auto + smoke (ícones antes do build, verdes depois) + **pendente** (menu do clique na tela) |
| Executar falhados roda só os que falharam; cancelar interrompe | auto (integração: cancelamento em menos de 5 s) |
| Os mesmos fluxos com xUnit v3 (MTP) e pelo menos um framework em VSTest | auto (xUnit v2, NUnit e MSTest em VSTest) |

## Divergências em relação à spec

- **Clientes próprios de MTP e VSTest** (ADR-0017), sem `Microsoft.TestPlatform.TranslationLayer`.
- **Pista da margem pelo code lens do Roslyn**, sem ler atributos no texto. Limite: a lente marca só
  o identificador, então o teste do cursor usa o método de teste mais próximo acima.
- **Visibilidade do painel não é salva**, porque abrir o painel compila a solução.

## ADRs da fase

- **ADR-0016** (Aceita): diagnostics do workspace com resultados parciais.
- **ADR-0017** (Aceita): runner de testes com clientes próprios de MTP e VSTest.
- **ADR-0019** (Aceita): publicar a IDE como pacote `.app` no macOS.
- **ADR-0020** (Aceita): adotar o ambiente do shell de login ao abrir fora do terminal.

## Pacotes adicionados

Nenhum na IDE. As amostras em `samples/TestSolution` usam os pacotes dos próprios frameworks.

## Pendências

1. **Queda do app em Debug** de 2026-12-21 18:34. Deixada para o fim por decisão do autor.
2. **Conferência na tela:** links do stack trace e menu do ícone da margem (a ferramenta de clique
   não alcança o executável de Debug).
3. **Windows e Linux:** nada rodado fora do macOS arm64.
4. **Testes instáveis sob a carga da suíte inteira, de fora da 1B:** dois do Claude
   (`ClaudeSessionTests`: ordem dos eventos de contexto; retomar depois de uma queda) e um da recarga
   da árvore do explorer.

## Recomendações para as próximas fases

1. **Erros de build e de restore do painel Testes em Problemas.** Hoje um erro como `NU1903`
   (pacote com vulnerabilidade, tratado como erro) aparece só no aviso do painel. Problemas mostra o
   que o Roslyn publica e os `NU*` do restore que o próprio servidor faz (ADR-0012); o build do
   runner é outro processo.
2. **Fase 1E:** **Depurar** no menu da margem e no painel, com o netcoredbg.
3. **Corrigir os testes instáveis** listados acima antes de a suíte crescer.
