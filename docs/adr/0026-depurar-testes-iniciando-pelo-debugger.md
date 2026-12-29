# ADR-0026 — Depurar testes iniciando o processo pelo debugger, sem attach

- **Status:** Aceita
- **Data:** 2026-12-29

## Contexto
A Fase 1E pede "Depurar teste" pela margem e pelo painel Testes, para MTP e VSTest. O plano era anexar o
debugger ao processo de teste já rodando. O SharpDbg 0.1.22 (ADR-0025) não anexa a um processo já rodando no
macOS: o `attach` usa `RegisterForRuntimeStartup` e falha com "Value does not fall within the expected
range", tanto com o processo no PTY quanto num processo comum. A depuração normal funciona porque o
processo nasce pelo `runInTerminal`, já esperando o debugger.

## Decisão
O processo de teste é iniciado pelo debugger, pelo mesmo `runInTerminal` da depuração normal:
- O runner recebe um `ITestHostLauncher` (Core). Para depurar, ele não inicia o processo: pede ao launcher,
  que devolve o pid. O painel Depurar é o launcher: abre uma sessão do SharpDbg cujo `DebugLaunch.Command`
  substitui, no terminal, o comando que o SharpDbg pediria.
- **MTP:** o processo em modo servidor (`dotnet exec testes.dll --server jsonrpc …`) nasce pelo debugger e
  conecta na nossa porta como sempre; os resultados chegam ao painel Testes e as paradas ao painel Depurar.
- **VSTest:** recusado com o erro `testing.debug-unsupported`. O `vstest.console` (SDK 11) sempre inicia o
  test host sozinho e pede para a IDE anexar (`EditorAttachDebugger`/`EditorAttachDebugger2`), em todas as
  versões de protocolo testadas (2 a 7); nunca pede o `CustomTestHostLaunch`.
- Um projeto por vez: com testes de vários projetos, só o primeiro na ordem da solução é depurado.
- O `DebugSession.AttachAsync`, sem uso e sem funcionar com o SharpDbg, sai do código.

## Alternativas consideradas
- Anexar ao processo de teste — o SharpDbg não anexa a processo já rodando.
- Pedir o test host à IDE pelo `CustomTestHostLaunch` do VSTest — o `vstest.console` atual não usa esse
  caminho para depurar.
- Suspender o test host do VSTest pela porta de diagnóstico e anexar na partida — exige ambiente no
  `vstest.console` (que também ficaria suspenso) e retomar o runtime por fora do SharpDbg; frágil.
- Rodar o VSTest sem o `vstest.console` — reimplementar o host de testes; fora de escopo.

## Consequências
- Testes MTP (xUnit v3 e outros no Microsoft.Testing.Platform) são depurados pela margem, pelo menu e
  pelo painel Testes, com teste de integração contra o SharpDbg real.
- O critério de aceite "depurar um teste em VSTest" fica pendente até o SharpDbg anexar a processo
  rodando; a IDE avisa em vez de rodar o teste sem depurar.
- Vigiar novas versões do SharpDbg: com attach funcionando, o VSTest passa a responder o
  `EditorAttachDebugger2` com um `attach`.
