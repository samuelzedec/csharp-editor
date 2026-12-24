# ADR-0025 — Debugger: SharpDbg no lugar do netcoredbg

- **Status:** Proposta
- **Data:** 2026-12-23

## Contexto
A ADR-0006 escolheu o netcoredbg e deixou o SharpDbg como plano B se ele limitasse. O spike da E0 da
Fase 1E ([relatório](../reports/fase-1e.md)) encontrou duas limitações. Com `runtime-async=on`, que
é o padrão deste projeto (ADR-0003), o step over num `await` para no chamador em vez da linha
seguinte (Samsung/netcoredbg#266, sem resposta). E a versão atual não tem binário para macOS x64.
O SharpDbg passou em todos os itens do spike, inclusive esse step, e traz `dbgshim` para todos os
sistemas que a IDE quer atender.

## Decisão
- **Adaptador:** usar o **SharpDbg** (MIT, C#, DAP) pelo stdio, com a versão fixada. O pacote
  `SharpDbg.Cli` entra no build como download do NuGet com versão no `Directory.Packages.props`. Os
  arquivos vão para `Contents/Resources/sharpdbg` do `.app` (ADR-0019), sem pdb, xml e o `dbgshim`
  de outros sistemas, e são assinados junto com o pacote. A IDE o executa com o `dotnet` do
  ambiente do shell de login (ADR-0020), como faz com o servidor de dados (ADR-0021).
- **Cliente DAP:** fica num projeto novo, **`Csharp.Editor.Debugging`**, sem UI e com
  `IsAotCompatible`. A dependência é `App → Debugging → Protocol → Core`, como no `Testing`; do
  `Protocol` só entra o enquadramento `Content-Length`. As mensagens DAP (`request`, `response`
  e `event` com `seq`, sem JSON-RPC) usam modelo próprio e `System.Text.Json` source-generated. O cliente segue o
  protocolo e não depende da ordem dos eventos nem do formato dos nomes de um adaptador, para que a
  troca de adaptador continue barata.
- **Depurar testes:** anexar ao processo de teste que o runner da 1B já sobe. No MTP, com
  `TESTINGPLATFORM_WAIT_ATTACH_DEBUGGER=1`; no VSTest, com `VSTEST_HOST_DEBUG=1`. O pid sai da saída
  do processo.
- A ADR-0006 passa a **Substituída por ADR-0025**. A regra "Debugger só netcoredbg" do `CLAUDE.md`
  vira "Debugger só SharpDbg; nunca vsdbg".

## Alternativas consideradas
- **netcoredbg (ADR-0006):**
  - o step sobre `await` com runtime-async não funciona, e isso quebra um critério de aceite da fase;
  - a pilha async perde o chamador;
  - a 3.2.0 não tem binário para macOS x64.
  - Só voltaria a ser opção se a #266 fosse corrigida.
- **Desligar runtime-async nos projetos depurados:** não cabe à IDE. O projeto é do usuário, e o
  .NET 11 vai para esse modo.
- **Os dois adaptadores, um por caso:** dobra a distribuição e os testes por pouco ganho. O cliente
  genérico já permite trocar depois.
- **vsdbg:** proibido pela licença.
- **SharpDbg como biblioteca dentro de um servidor próprio:** acoplaria a IDE à API interna dele. O
  CLI por DAP mantém a fronteira de processo (ADR-0001).

## Consequências
- O step sobre `await` com runtime-async funciona e a pilha async mostra o chamador.
- macOS x64, Windows e Linux saem do mesmo pacote.
- O `.app` cresce cerca de 17 MB no osx-arm64.
- O debugger exige o runtime .NET 11. É a mesma exigência do servidor de dados e do próprio uso da IDE.
- **Vigiar:**
  - projeto jovem (0.1.x, um mantenedor), então fixar a versão e atualizar só com os testes de
    integração passando;
  - breakpoints com caminho por link simbólico (issue aberta): normalizar o caminho antes de enviar;
  - breakpoint de linha com lambda para dentro dela (issue aberta).
- Os testes de integração do cliente DAP rodam contra o SharpDbg real e `samples/`, como os do Roslyn.
